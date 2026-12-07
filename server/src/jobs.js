'use strict';
// Runs ffmpeg conversions into the cache folder, one job per output file.
// Output is written to "<file>.part" and renamed when ffmpeg succeeds, so a half-finished
// file is never served. Finished files stay cached: the second play is instant.

const fs = require('fs');
const path = require('path');
const { spawn } = require('child_process');

class JobManager {
  constructor(ffmpegPath, { maxHeavy = 1, maxLight = 2 } = {}) {
    this.ffmpegPath = ffmpegPath;
    this.jobs = new Map(); // outPath -> job
    this.limits = { heavy: maxHeavy, light: maxLight };
    this.running = { heavy: 0, light: 0 };
    this.queues = { heavy: [], light: [] };
  }

  /**
   * Ensures `outPath` exists, starting an ffmpeg job if needed.
   * @param {string} outPath final output file
   * @param {(partPath:string)=>string[]} buildArgs ffmpeg args writing to partPath
   * @param {{durationSec?:number, kind?:'heavy'|'light', label?:string}} opts
   * @returns job status {state, progress, error}
   */
  ensure(outPath, buildArgs, { durationSec = 0, kind = 'heavy', label = '' } = {}) {
    const existing = this.jobs.get(outPath);
    if (existing && existing.state !== 'error') return existing;
    if (fs.existsSync(outPath)) {
      const done = { state: 'ready', progress: 1, error: null, outPath };
      this.jobs.set(outPath, done);
      return done;
    }
    const job = {
      state: 'queued', progress: 0, error: null, outPath, durationSec, kind, label, buildArgs,
      waiters: [],
    };
    this.jobs.set(outPath, job);
    this.queues[kind].push(job);
    this._pump(kind);
    return job;
  }

  /** Resolves when the job leaves queued/working. */
  wait(job) {
    if (job.state === 'ready' || job.state === 'error') return Promise.resolve(job);
    return new Promise((resolve) => job.waiters.push(resolve));
  }

  status(job) {
    return { state: job.state, progress: Math.round((job.progress || 0) * 1000) / 1000, error: job.error };
  }

  _pump(kind) {
    while (this.running[kind] < this.limits[kind] && this.queues[kind].length) {
      const job = this.queues[kind].shift();
      this.running[kind]++;
      this._run(job).finally(() => {
        this.running[kind]--;
        for (const w of job.waiters.splice(0)) w(job);
        this._pump(kind);
      });
    }
  }

  async _run(job) {
    job.state = 'working';
    const part = `${job.outPath}.part`;
    await fs.promises.mkdir(path.dirname(job.outPath), { recursive: true });
    const args = job.buildArgs(part);
    const started = Date.now();
    if (job.label) console.log(`[job] start ${job.label}`);

    await new Promise((resolve) => {
      let child;
      try {
        child = spawn(this.ffmpegPath, args, { windowsHide: true });
      } catch (err) {
        job.state = 'error';
        job.error = err.message;
        resolve();
        return;
      }
      let stderr = '';
      let buf = '';
      child.stdout.on('data', (d) => {
        buf += d.toString('utf8');
        let nl;
        while ((nl = buf.indexOf('\n')) >= 0) {
          const line = buf.slice(0, nl).trim();
          buf = buf.slice(nl + 1);
          const m = line.match(/^out_time_(?:us|ms)=(\d+)/);
          if (m && job.durationSec > 0) {
            job.progress = Math.min(0.99, Number(m[1]) / 1e6 / job.durationSec);
          }
        }
      });
      child.stderr.on('data', (d) => {
        stderr = (stderr + d.toString('utf8')).slice(-4000);
      });
      child.on('error', (err) => {
        job.state = 'error';
        job.error = `could not run ffmpeg: ${err.message}`;
        resolve();
      });
      child.on('close', async (code) => {
        if (job.state === 'error') {
          resolve();
          return;
        }
        if (code === 0) {
          try {
            await fs.promises.rename(part, job.outPath);
            job.state = 'ready';
            job.progress = 1;
            if (job.label) console.log(`[job] done  ${job.label} (${((Date.now() - started) / 1000).toFixed(1)} s)`);
          } catch (err) {
            job.state = 'error';
            job.error = err.message;
          }
        } else {
          job.state = 'error';
          job.error = stderr.trim().split('\n').slice(-3).join(' | ') || `ffmpeg exited with code ${code}`;
          console.warn(`[job] FAILED ${job.label}: ${job.error}`);
          fs.promises.rm(part, { force: true }).catch(() => {});
        }
        resolve();
      });
    });
  }
}

module.exports = { JobManager };
