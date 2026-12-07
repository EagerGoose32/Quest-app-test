'use strict';
// End-to-end: generates real media with ffmpeg (MKV with AC3 + embedded subs, Hi10P MKV,
// FLAC, M4A, MP3), starts the server and exercises the API the headset uses.
// Skipped automatically when ffmpeg isn't installed.

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('fs');
const os = require('os');
const path = require('path');
const http = require('http');
const { spawnSync } = require('child_process');

const { MediaServer } = require('../src/app');

const hasFfmpeg = spawnSync('ffmpeg', ['-version']).status === 0 && spawnSync('ffprobe', ['-version']).status === 0;

function ff(args) {
  const r = spawnSync('ffmpeg', ['-hide_banner', '-v', 'error', '-y', ...args]);
  if (r.status !== 0) throw new Error(r.stderr.toString());
}

function probeCodecs(file) {
  const r = spawnSync('ffprobe', ['-v', 'error', '-show_entries', 'stream=codec_name,codec_type', '-of', 'json', file]);
  return JSON.parse(r.stdout.toString()).streams.map((s) => `${s.codec_type}:${s.codec_name}`);
}

function get(port, p, headers = {}) {
  return new Promise((resolve, reject) => {
    http
      .get({ host: '127.0.0.1', port, path: p, headers }, (res) => {
        const chunks = [];
        res.on('data', (c) => chunks.push(c));
        res.on('end', () => {
          const body = Buffer.concat(chunks);
          let json = null;
          if ((res.headers['content-type'] || '').includes('json')) json = JSON.parse(body.toString());
          resolve({ status: res.statusCode, headers: res.headers, body, json });
        });
      })
      .on('error', reject);
  });
}

async function poll(port, p, timeoutMs = 60000) {
  const t0 = Date.now();
  for (;;) {
    const r = await get(port, p);
    const st = r.json && r.json.state;
    if (st === 'ready' || st === 'error' || Date.now() - t0 > timeoutMs) return r;
    await new Promise((res) => setTimeout(res, 200));
  }
}

test('end-to-end media server', { skip: !hasFfmpeg && 'ffmpeg not installed' }, async (t) => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'qmc-'));
  const vids = path.join(root, 'Videos');
  const music = path.join(root, 'Music', 'Some Artist', 'Some Album');
  fs.mkdirSync(path.join(vids, 'Movie A'), { recursive: true });
  fs.mkdirSync(path.join(vids, 'Movie B'), { recursive: true });
  fs.mkdirSync(music, { recursive: true });

  const srtA = '1\n00:00:00,500 --> 00:00:01,500\nHello from sidecar\n';
  const srtEmb = path.join(root, 'emb.srt');
  fs.writeFileSync(srtEmb, '1\n00:00:00,200 --> 00:00:01,200\n<i>Embedded English</i>\n');
  const assEmb = path.join(root, 'emb.ass');
  fs.writeFileSync(assEmb, [
    '[Script Info]', 'ScriptType: v4.00+', '', '[V4+ Styles]',
    'Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding',
    'Style: Default,Arial,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,2,10,10,10,1',
    '', '[Events]', 'Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text',
    'Dialogue: 0,0:00:00.50,0:00:01.50,Default,,0,0,0,,Hola, {\\i1}mundo{\\i0}',
  ].join('\n'));

  const src = ['-f', 'lavfi', '-i', 'testsrc=size=320x240:rate=24:duration=2', '-f', 'lavfi', '-i', 'sine=frequency=440:duration=2'];
  // A: plain MP4 (direct) + sidecar subtitles
  ff([...src, '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-shortest', path.join(vids, 'Movie A', 'Movie.A.2020.mp4')]);
  fs.writeFileSync(path.join(vids, 'Movie A', 'Movie.A.2020.en.srt'), srtA);
  // B: MKV with AC3 5.1 audio + embedded SRT (eng) and ASS (spa) -> remux
  ff([...src, '-i', srtEmb, '-i', assEmb, '-map', '0:v', '-map', '1:a', '-map', '2:s', '-map', '3:s',
    '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'ac3', '-ac', '6', '-c:s:0', 'srt', '-c:s:1', 'ass',
    '-metadata:s:s:0', 'language=eng', '-metadata:s:s:1', 'language=spa', // no -shortest: it truncates the 2nd sub stream
    path.join(vids, 'Movie B', 'movie_b.mkv')]);
  // C: MKV with H.264 + AAC -> direct
  ff([...src, '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-shortest', path.join(vids, 'direct.mkv')]);
  // D: Hi10P MKV -> transcode (only if this libx264 build supports 10-bit)
  let hi10 = true;
  try {
    ff([...src, '-c:v', 'libx264', '-pix_fmt', 'yuv420p10le', '-c:a', 'aac', '-shortest', path.join(vids, 'hi10p.mkv')]);
  } catch {
    hi10 = false;
  }
  // Music
  const tone = ['-f', 'lavfi', '-i', 'sine=frequency=330:duration=2'];
  ff([...tone, '-ar', '96000', '-sample_fmt', 's32', path.join(music, '01 - Lossless.flac')]);
  ff([...tone, '-c:a', 'aac', path.join(music, '02 - Apple.m4a')]);
  ff([...tone, '-c:a', 'libmp3lame', path.join(music, '10 - Classic.mp3')]);

  const cfg = {
    host: '127.0.0.1', port: 0, videoDirs: [vids], musicDirs: [path.join(root, 'Music')],
    ffmpegPath: 'ffmpeg', ffprobePath: 'ffprobe', cacheDir: path.join(root, 'cache'),
    preferredLanguages: ['en', 'eng'], maxHeavyJobs: 1,
  };
  const app = new MediaServer(cfg);
  const origLog = console.log;
  console.log = () => {};
  await app.init();
  const { port } = await app.listen();
  t.after(async () => {
    console.log = origLog;
    await app.close();
    fs.rmSync(root, { recursive: true, force: true });
  });

  const health = await get(port, '/api/health');
  assert.equal(health.json.ok, true);
  assert.equal(health.json.ffmpeg, true);

  const lib = (await get(port, '/api/library')).json;
  const byName = (n) => lib.videos.find((x) => x.title.includes(n));
  assert.equal(lib.videos.length, hi10 ? 4 : 3);
  assert.deepEqual(lib.tracks.map((x) => x.title), ['01 - Lossless', '02 - Apple', '10 - Classic']);
  assert.equal(lib.tracks[0].dir, 'Music/Some Artist/Some Album');
  assert.equal(byName('Movie A 2020').dir, 'Videos/Movie A');

  // --- Movie A: direct + sidecar subtitle
  const a = byName('Movie A 2020');
  const aInfo = (await get(port, `/api/video/${a.id}`)).json;
  assert.equal(aInfo.mode, 'direct');
  assert.equal(aInfo.subtitles.length, 1);
  assert.equal(aInfo.subtitles[0].label, 'English · SRT');
  const aSubs = (await get(port, `/api/video/${a.id}/subtitles/0`)).json;
  assert.deepEqual(aSubs.cues, [{ s: 0.5, e: 1.5, t: 'Hello from sidecar' }]);
  const aPrep = (await get(port, `/api/video/${a.id}/prepare`)).json;
  assert.equal(aPrep.url, `/media/${a.id}`);
  const range = await get(port, aPrep.url, { Range: 'bytes=0-99' });
  assert.equal(range.status, 206);
  assert.equal(range.body.length, 100);
  assert.match(range.headers['content-range'], /^bytes 0-99\/\d+$/);
  assert.equal(range.headers['content-type'], 'video/mp4');

  // --- Direct MKV
  const c = byName('direct');
  assert.equal((await get(port, `/api/video/${c.id}`)).json.mode, 'direct');
  const cHead = await get(port, `/media/${c.id}`, { Range: 'bytes=10-19' });
  assert.equal(cHead.headers['content-type'], 'video/x-matroska');
  // direct playback failed on the headset -> client asks for force=1 -> remux
  const cForced = (await poll(port, `/api/video/${c.id}/prepare?force=1`)).json;
  assert.equal(cForced.mode, 'remux');
  assert.equal(cForced.state, 'ready');

  // --- Movie B: AC3 MKV -> remux; embedded subtitle extraction
  const b = byName('movie b');
  const bInfo = (await get(port, `/api/video/${b.id}`)).json;
  assert.equal(bInfo.mode, 'remux');
  assert.match(bInfo.reason, /AC3/);
  assert.equal(bInfo.subtitles.length, 2);
  assert.equal(bInfo.subtitles[0].source, 'embedded');
  const bPrep = (await poll(port, `/api/video/${b.id}/prepare`)).json;
  assert.equal(bPrep.state, 'ready', bPrep.error);
  const remuxed = path.join(cfg.cacheDir, fs.readdirSync(cfg.cacheDir).find((f) => f.endsWith('remux.mp4') && fs.statSync(path.join(cfg.cacheDir, f)).size > 0 && probeCodecs(path.join(cfg.cacheDir, f)).includes('audio:aac')));
  assert.deepEqual(probeCodecs(remuxed).sort(), ['audio:aac', 'video:h264']);
  const bFile = await get(port, bPrep.url, { Range: 'bytes=0-' });
  assert.equal(bFile.status, 206);
  assert.equal(bFile.headers['content-type'], 'video/mp4');

  const engSubs = (await poll(port, `/api/video/${b.id}/subtitles/0`)).json;
  assert.equal(engSubs.state, 'ready', engSubs.error);
  assert.deepEqual(engSubs.cues, [{ s: 0.2, e: 1.2, t: '<i>Embedded English</i>' }]);
  const spaSubs = (await poll(port, `/api/video/${b.id}/subtitles/1`)).json;
  assert.equal(spaSubs.state, 'ready', JSON.stringify(spaSubs));
  assert.equal(spaSubs.cues[0].t, 'Hola, <i>mundo</i>');

  // --- Hi10P -> transcode to 8-bit H.264
  if (hi10) {
    const d = byName('hi10p');
    const dInfo = (await get(port, `/api/video/${d.id}`)).json;
    assert.equal(dInfo.mode, 'transcode');
    const dPrep = (await poll(port, `/api/video/${d.id}/prepare`)).json;
    assert.equal(dPrep.state, 'ready', dPrep.error);
  }

  // --- Music: FLAC/M4A -> WAV, MP3 direct
  const [flac, m4a, mp3] = lib.tracks;
  const flacPrep = (await poll(port, `/api/track/${flac.id}/prepare`)).json;
  assert.equal(flacPrep.state, 'ready', flacPrep.error);
  assert.equal(flacPrep.audioType, 'WAV');
  const wav = await get(port, flacPrep.url);
  assert.equal(wav.status, 200);
  assert.equal(wav.body.slice(0, 4).toString(), 'RIFF');
  assert.equal(wav.body.readUInt32LE(24), 48000); // 96 kHz FLAC resampled for the Quest
  assert.equal(wav.body.readUInt16LE(34), 16);
  const m4aPrep = (await poll(port, `/api/track/${m4a.id}/prepare`)).json;
  assert.equal(m4aPrep.state, 'ready', m4aPrep.error);
  const mp3Prep = (await get(port, `/api/track/${mp3.id}/prepare`)).json;
  assert.equal(mp3Prep.audioType, 'MPEG');
  assert.equal(mp3Prep.url, `/media/${mp3.id}`);

  // --- Safety: unknown ids / path tricks never reach the filesystem
  assert.equal((await get(port, '/media/..%2F..%2Fetc%2Fpasswd')).status, 404);
  assert.equal((await get(port, '/media/deadbeef')).status, 404);
  assert.equal((await get(port, `/media/${a.id}/compat/remux`)).status, 409);
});
