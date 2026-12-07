'use strict';
// HTTP API used by the Quest app. All ids are opaque hashes produced by the library scan.
//
//   GET  /api/health                      server + ffmpeg status
//   GET  /api/library[?refresh=1]         { videos[], tracks[] }
//   GET  /api/video/:id                   details: playback mode, subtitle tracks
//   GET  /api/video/:id/prepare[?force=N] { state, progress, url } (starts remux/transcode if needed)
//   GET  /api/video/:id/subtitles/:n      { state, cues[] }  (extracts embedded tracks on demand)
//   GET  /api/track/:id/prepare           { state, progress, url, audioType } (FLAC/M4A -> WAV)
//   GET  /media/:id                       original file (Range supported)
//   GET  /media/:id/compat/:mode          converted MP4 from the cache
//   GET  /media/:id/audio.wav             converted WAV from the cache

const fs = require('fs');
const path = require('path');
const http = require('http');
const crypto = require('crypto');

const { Library, findSidecarSubtitles } = require('./library');
const { FFmpeg } = require('./ffmpeg');
const { JobManager } = require('./jobs');
const playback = require('./playback');
const { decodeSubtitleBuffer, parseSubtitles } = require('./subtitles');
const { serveFile, sendJson } = require('./http-util');

const VERSION = '1.0.0';

function signature(item) {
  return crypto
    .createHash('sha1')
    .update(`${item.absPath}|${item.size}|${item.mtimeMs}`)
    .digest('hex')
    .slice(0, 20);
}

class MediaServer {
  constructor(cfg) {
    this.cfg = cfg;
    this.library = new Library(cfg);
    this.ff = new FFmpeg(cfg);
    this.jobs = new JobManager(cfg.ffmpegPath, { maxHeavy: cfg.maxHeavyJobs, maxLight: 2 });
    this.server = null;
  }

  async init() {
    const tools = await this.ff.detect();
    if (!tools.ffmpeg || !tools.ffprobe) {
      console.warn(
        '[ffmpeg] ffmpeg/ffprobe not found. Direct-play files still work, but incompatible MKVs, FLAC/M4A ' +
        'and embedded subtitles need ffmpeg. On Windows: winget install Gyan.FFmpeg (then restart the terminal).'
      );
    }
    await fs.promises.mkdir(this.cfg.cacheDir, { recursive: true });
    await this.library.scan();
  }

  cachePath(item, suffix) {
    return path.join(this.cfg.cacheDir, `${signature(item)}.${suffix}`);
  }

  // ---------------- video ----------------

  async videoInfo(item, force = 0) {
    const probe = await this.ff.probe(item);
    const decision = playback.decideVideoPlayback(item, probe, this.cfg.preferredLanguages, {
      force,
      hasFfmpeg: this.ff.hasFfmpeg,
    });
    return { probe, decision };
  }

  async subtitleTracks(item, probe, decision) {
    const sidecars = await findSidecarSubtitles(item.absPath);
    return playback.listSubtitles(sidecars, probe, this.cfg.preferredLanguages, decision.audioStream);
  }

  async handleVideoDetails(item) {
    const { probe, decision } = await this.videoInfo(item);
    const subs = await this.subtitleTracks(item, probe, decision);
    return {
      id: item.id,
      title: item.title,
      ext: item.ext,
      duration: decision.duration,
      width: decision.width,
      height: decision.height,
      mode: decision.mode,
      reason: decision.reason,
      subtitles: subs.tracks.map((t) => ({
        index: t.index, label: t.label, lang: t.lang || '', format: t.format, source: t.source,
        supported: t.supported, forced: !!t.forced,
      })),
      defaultSubtitle: subs.defaultIndex,
    };
  }

  /** Starts (or reports) whatever conversion this video needs and returns where to stream it from. */
  async prepareVideo(item, force) {
    const { decision } = await this.videoInfo(item, force);
    const base = { mode: decision.mode, reason: decision.reason, progress: 0, error: '', url: '' };
    if (decision.mode === 'direct') return { ...base, state: 'ready', progress: 1, url: `/media/${item.id}` };
    if (decision.mode === 'unavailable') return { ...base, state: 'error', error: decision.reason };

    const out = this.cachePath(item, `${decision.mode}.mp4`);
    const job = this.jobs.ensure(out, (part) => playback.compatVideoArgs(item.absPath, part, decision), {
      durationSec: decision.duration,
      kind: 'heavy',
      label: `${decision.mode} "${item.title}" (${decision.reason})`,
    });
    const st = this.jobs.status(job);
    return {
      ...base,
      state: st.state,
      progress: st.progress,
      error: st.error || '',
      url: st.state === 'ready' ? `/media/${item.id}/compat/${decision.mode}` : '',
    };
  }

  async getSubtitleCues(item, n) {
    const { probe, decision } = await this.videoInfo(item);
    const { tracks } = await this.subtitleTracks(item, probe, decision);
    const track = tracks[n];
    if (!track) return { status: 404, body: { state: 'error', error: 'no such subtitle track', cues: [] } };
    if (!track.supported) {
      return { status: 422, body: { state: 'error', error: 'image-based subtitles (PGS/VobSub) are not supported yet', cues: [] } };
    }

    let file;
    let format;
    if (track.source === 'external') {
      file = track.absPath;
      format = track.format;
    } else {
      if (!this.ff.hasFfmpeg) {
        return { status: 503, body: { state: 'error', error: 'install ffmpeg on the laptop for embedded subtitles', cues: [] } };
      }
      file = this.cachePath(item, `s${track.streamIndex}.srt`);
      format = 'srt';
      const job = this.jobs.ensure(file, (part) => playback.subtitleExtractArgs(item.absPath, part, track.streamIndex), {
        kind: 'light',
        label: `extract subtitles #${track.streamIndex} from "${item.title}"`,
      });
      if (job.state !== 'ready') {
        const st = this.jobs.status(job);
        return { status: st.state === 'error' ? 500 : 202, body: { state: st.state, error: st.error || '', cues: [] } };
      }
    }
    const buf = await fs.promises.readFile(file);
    let cues = parseSubtitles(decodeSubtitleBuffer(buf), format);
    if (track.source === 'embedded') {
      // Player time 0 == first video frame, so shift by the video stream's start time
      // (matters for .ts/.m2ts rips that start at e.g. 1.4 s).
      const videoStart = Number(decision.videoStream?.start_time) || 0;
      if (videoStart) {
        cues = cues
          .map((c) => ({ s: Math.round((c.s - videoStart) * 1000) / 1000, e: Math.round((c.e - videoStart) * 1000) / 1000, t: c.t }))
          .filter((c) => c.e > 0);
      }
    }
    return { status: 200, body: { state: 'ready', error: '', cues } };
  }

  // ---------------- music ----------------

  async prepareTrack(item) {
    const probe = await this.ff.probe(item);
    const decision = playback.decideAudioPlayback(item, probe, { hasFfmpeg: this.ff.hasFfmpeg });
    const base = { mode: decision.mode, reason: decision.reason, audioType: decision.audioType || '', progress: 0, error: '', url: '' };
    if (decision.mode === 'direct') return { ...base, state: 'ready', progress: 1, url: `/media/${item.id}` };
    if (decision.mode === 'unavailable') return { ...base, state: 'error', error: decision.reason };
    const out = this.cachePath(item, 'wav');
    const job = this.jobs.ensure(out, (part) => playback.wavArgs(item.absPath, part, probe), {
      durationSec: Number(probe?.format?.duration) || 0,
      kind: 'light',
      label: `wav "${item.title}"`,
    });
    const st = this.jobs.status(job);
    return { ...base, state: st.state, progress: st.progress, error: st.error || '', url: st.state === 'ready' ? `/media/${item.id}/audio.wav` : '' };
  }

  // ---------------- HTTP ----------------

  async handle(req, res) {
    const url = new URL(req.url, 'http://localhost');
    const parts = url.pathname.split('/').filter(Boolean).map(decodeURIComponent);
    const isGet = req.method === 'GET' || req.method === 'HEAD';
    if (!isGet) return sendJson(res, 405, { error: 'method not allowed' });

    const lookup = (id, kind) => {
      const item = this.library.get(id);
      return item && (!kind || item.kind === kind) ? item : null;
    };

    // /api/...
    if (parts[0] === 'api') {
      if (parts[1] === 'health' && parts.length === 2) {
        return sendJson(res, 200, {
          ok: true, version: VERSION, ffmpeg: this.ff.hasFfmpeg, ffprobe: this.ff.hasFfprobe,
          videos: this.library.videos.length, tracks: this.library.tracks.length,
        });
      }
      if (parts[1] === 'library' && parts.length === 2) {
        if (url.searchParams.get('refresh') === '1') await this.library.scan();
        return sendJson(res, 200, this.library.toJSON());
      }
      if (parts[1] === 'video' && parts[2]) {
        const item = lookup(parts[2], 'video');
        if (!item) return sendJson(res, 404, { error: 'unknown video id (try refreshing the library)' });
        if (parts.length === 3) return sendJson(res, 200, await this.handleVideoDetails(item));
        if (parts[3] === 'prepare' && parts.length === 4) {
          const force = Math.max(0, Math.min(2, Number(url.searchParams.get('force')) || 0));
          return sendJson(res, 200, await this.prepareVideo(item, force));
        }
        if (parts[3] === 'subtitles' && parts.length === 5) {
          const n = Number(parts[4]);
          if (!Number.isInteger(n) || n < 0) return sendJson(res, 400, { error: 'bad subtitle index' });
          const r = await this.getSubtitleCues(item, n);
          return sendJson(res, r.status, r.body);
        }
      }
      if (parts[1] === 'track' && parts[2] && parts[3] === 'prepare' && parts.length === 4) {
        const item = lookup(parts[2], 'audio');
        if (!item) return sendJson(res, 404, { error: 'unknown track id (try refreshing the library)' });
        return sendJson(res, 200, await this.prepareTrack(item));
      }
      return sendJson(res, 404, { error: 'not found' });
    }

    // /media/...
    if (parts[0] === 'media' && parts[1]) {
      const item = lookup(parts[1]);
      if (!item) return sendJson(res, 404, { error: 'unknown media id' });
      if (parts.length === 2) return serveFile(req, res, item.absPath);
      if (parts[2] === 'compat' && (parts[3] === 'remux' || parts[3] === 'transcode') && parts.length === 4) {
        const file = this.cachePath(item, `${parts[3]}.mp4`);
        if (!fs.existsSync(file)) return sendJson(res, 409, { error: 'not prepared yet' });
        return serveFile(req, res, file, 'video/mp4');
      }
      if (parts[2] === 'audio.wav' && parts.length === 3) {
        const file = this.cachePath(item, 'wav');
        if (!fs.existsSync(file)) return sendJson(res, 409, { error: 'not prepared yet' });
        return serveFile(req, res, file, 'audio/wav');
      }
    }

    if (parts.length === 0) {
      res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8' });
      return res.end(
        `Quest Media Center server ${VERSION}\n` +
        `${this.library.videos.length} videos, ${this.library.tracks.length} tracks\n` +
        `ffmpeg: ${this.ff.hasFfmpeg ? 'yes' : 'NO'}\n`
      );
    }
    return sendJson(res, 404, { error: 'not found' });
  }

  listen() {
    this.server = http.createServer((req, res) => {
      const t0 = Date.now();
      res.on('finish', () => {
        if (!req.url.startsWith('/api/health') && !/prepare|subtitles/.test(req.url)) {
          console.log(`${req.method} ${req.url} -> ${res.statusCode} (${Date.now() - t0} ms)`);
        }
      });
      this.handle(req, res).catch((err) => {
        console.error(`[http] ${req.method} ${req.url}:`, err);
        if (!res.headersSent) sendJson(res, 500, { error: err.message });
        else res.destroy();
      });
    });
    return new Promise((resolve, reject) => {
      this.server.once('error', reject);
      this.server.listen(this.cfg.port, this.cfg.host, () => resolve(this.server.address()));
    });
  }

  close() {
    return new Promise((resolve) => (this.server ? this.server.close(() => resolve()) : resolve()));
  }

  /** CLI: convert everything that needs it ahead of time (e.g. overnight). */
  async prepareAll() {
    let n = 0;
    for (const item of this.library.videos) {
      const { decision } = await this.videoInfo(item);
      if (decision.mode !== 'remux' && decision.mode !== 'transcode') continue;
      n++;
      process.stdout.write(`[${decision.mode}] ${item.dir}/${item.title} ... `);
      const out = this.cachePath(item, `${decision.mode}.mp4`);
      const job = this.jobs.ensure(out, (part) => playback.compatVideoArgs(item.absPath, part, decision), {
        durationSec: decision.duration, kind: 'heavy',
      });
      await this.jobs.wait(job);
      console.log(job.state === 'ready' ? 'ok' : `FAILED: ${job.error}`);
    }
    for (const item of this.library.tracks) {
      const res = await this.prepareTrack(item);
      if (res.mode !== 'wav' || res.state === 'ready') continue;
      n++;
      const job = this.jobs.jobs.get(this.cachePath(item, 'wav'));
      if (job) await this.jobs.wait(job);
      console.log(`[wav] ${item.dir}/${item.title} ${job && job.state === 'ready' ? 'ok' : 'FAILED'}`);
    }
    console.log(n ? `Prepared ${n} file(s).` : 'Nothing to prepare — everything direct-plays or is already cached.');
  }
}

module.exports = { MediaServer, VERSION };
