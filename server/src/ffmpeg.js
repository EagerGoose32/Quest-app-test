'use strict';
// Thin wrappers around ffprobe/ffmpeg: availability check + cached probing.

const { spawn } = require('child_process');

function run(cmd, args, { timeoutMs = 30000 } = {}) {
  return new Promise((resolve, reject) => {
    let child;
    try {
      child = spawn(cmd, args, { windowsHide: true });
    } catch (err) {
      reject(err);
      return;
    }
    const out = [];
    const err = [];
    const timer = setTimeout(() => child.kill('SIGKILL'), timeoutMs);
    child.stdout.on('data', (d) => out.push(d));
    child.stderr.on('data', (d) => err.push(d));
    child.on('error', (e) => {
      clearTimeout(timer);
      reject(e);
    });
    child.on('close', (code) => {
      clearTimeout(timer);
      resolve({ code, stdout: Buffer.concat(out), stderr: Buffer.concat(err).toString('utf8') });
    });
  });
}

class FFmpeg {
  constructor(cfg) {
    this.ffmpegPath = cfg.ffmpegPath;
    this.ffprobePath = cfg.ffprobePath;
    this.hasFfmpeg = false;
    this.hasFfprobe = false;
    this._probeCache = new Map();
  }

  async detect() {
    const ok = async (bin) => {
      try {
        const r = await run(bin, ['-hide_banner', '-version'], { timeoutMs: 10000 });
        return r.code === 0;
      } catch {
        return false;
      }
    };
    [this.hasFfmpeg, this.hasFfprobe] = await Promise.all([ok(this.ffmpegPath), ok(this.ffprobePath)]);
    return { ffmpeg: this.hasFfmpeg, ffprobe: this.hasFfprobe };
  }

  /** ffprobe a file (cached by path+size+mtime). Returns null when ffprobe is unavailable or fails. */
  async probe(item) {
    if (!this.hasFfprobe) return null;
    const key = `${item.absPath}|${item.size}|${item.mtimeMs}`;
    if (this._probeCache.has(key)) return this._probeCache.get(key);
    const p = (async () => {
      const r = await run(this.ffprobePath, [
        '-v', 'error', '-print_format', 'json', '-show_format', '-show_streams', item.absPath,
      ]);
      if (r.code !== 0) {
        console.warn(`[ffprobe] failed for ${item.absPath}: ${r.stderr.trim().split('\n').pop()}`);
        return null;
      }
      try {
        return JSON.parse(r.stdout.toString('utf8'));
      } catch {
        return null;
      }
    })();
    this._probeCache.set(key, p);
    const result = await p;
    if (!result) this._probeCache.delete(key);
    return result;
  }
}

module.exports = { FFmpeg, run };
