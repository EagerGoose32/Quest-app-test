'use strict';
// Scans the configured video/music folders into a flat list of items.
// Every item gets an opaque id (hash of its absolute path) so the headset never
// sends file paths to the server — only ids that map to files we found ourselves.

const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const VIDEO_EXT = new Set([
  '.mp4', '.m4v', '.mkv', '.webm', '.mov', '.avi', '.wmv', '.flv',
  '.ts', '.m2ts', '.mts', '.mpg', '.mpeg', '.3gp', '.ogv',
]);
const AUDIO_EXT = new Set([
  '.mp3', '.flac', '.m4a', '.aac', '.ogg', '.oga', '.opus', '.wav',
  '.wma', '.aiff', '.aif', '.ape', '.wv', '.alac', '.mka',
]);
const SUB_EXT = new Set(['.srt', '.vtt', '.ass', '.ssa']);

const MAX_DEPTH = 12;
const naturalCompare = (a, b) =>
  a.localeCompare(b, undefined, { numeric: true, sensitivity: 'base' });

function makeId(absPath) {
  return crypto.createHash('sha1').update(path.resolve(absPath).toLowerCase()).digest('hex').slice(0, 16);
}

function prettyTitle(fileName) {
  const base = fileName.replace(/\.[^.]+$/, '');
  return base.replace(/[._]+/g, ' ').replace(/\s+/g, ' ').trim() || base;
}

function shouldSkip(name) {
  return (
    name.startsWith('.') ||
    name.startsWith('$') ||
    name === 'System Volume Information' ||
    name.toLowerCase() === 'node_modules'
  );
}

async function walk(dir, depth, onFile) {
  if (depth > MAX_DEPTH) return;
  let entries;
  try {
    entries = await fs.promises.readdir(dir, { withFileTypes: true });
  } catch {
    return; // unreadable folder: skip silently
  }
  for (const ent of entries) {
    if (shouldSkip(ent.name)) continue;
    const full = path.join(dir, ent.name);
    if (ent.isDirectory()) {
      await walk(full, depth + 1, onFile);
    } else if (ent.isFile()) {
      await onFile(full);
    }
  }
}

function rootLabels(roots) {
  const seen = new Map();
  return roots.map((r) => {
    let label = path.basename(r) || r.replace(/[\\/:]+/g, ' ').trim() || 'Media';
    const n = (seen.get(label) || 0) + 1;
    seen.set(label, n);
    if (n > 1) label = `${label} (${n})`;
    return label;
  });
}

async function scanRoots(roots, extSet, kind) {
  const items = [];
  const labels = rootLabels(roots);
  for (let i = 0; i < roots.length; i++) {
    const root = roots[i];
    const label = labels[i];
    if (!fs.existsSync(root)) {
      console.warn(`[library] ${kind} folder not found: ${root}`);
      continue;
    }
    await walk(root, 0, async (full) => {
      const ext = path.extname(full).toLowerCase();
      if (!extSet.has(ext)) return;
      let st;
      try {
        st = await fs.promises.stat(full);
      } catch {
        return;
      }
      const relDir = path.relative(root, path.dirname(full));
      const segs = relDir ? relDir.split(path.sep).filter(Boolean) : [];
      items.push({
        id: makeId(full),
        kind,
        title: prettyTitle(path.basename(full)),
        fileName: path.basename(full),
        dir: [label, ...segs].join('/'),
        ext: ext.slice(1),
        size: st.size,
        mtimeMs: st.mtimeMs,
        absPath: full,
      });
    });
  }
  items.sort((a, b) => naturalCompare(a.dir, b.dir) || naturalCompare(a.fileName, b.fileName));
  return items;
}

class Library {
  constructor(cfg) {
    this.cfg = cfg;
    this.videos = [];
    this.tracks = [];
    this.byId = new Map();
    this.scannedAt = 0;
    this._scanning = null;
  }

  async scan() {
    if (this._scanning) return this._scanning;
    this._scanning = (async () => {
      const t0 = Date.now();
      const [videos, tracks] = await Promise.all([
        scanRoots(this.cfg.videoDirs, VIDEO_EXT, 'video'),
        scanRoots(this.cfg.musicDirs, AUDIO_EXT, 'audio'),
      ]);
      const byId = new Map();
      for (const it of [...videos, ...tracks]) byId.set(it.id, it);
      this.videos = videos;
      this.tracks = tracks;
      this.byId = byId;
      this.scannedAt = Date.now();
      console.log(`[library] ${videos.length} videos, ${tracks.length} tracks (${Date.now() - t0} ms)`);
    })().finally(() => {
      this._scanning = null;
    });
    return this._scanning;
  }

  get(id) {
    return this.byId.get(id);
  }

  toJSON() {
    const pub = ({ id, title, dir, ext, size }) => ({ id, title, dir, ext, size });
    return {
      scannedAt: this.scannedAt,
      videos: this.videos.map(pub),
      tracks: this.tracks.map(pub),
    };
  }
}

/** Finds sidecar subtitle files for a video: same folder, or a Subs/Subtitles subfolder. */
async function findSidecarSubtitles(videoPath) {
  const dir = path.dirname(videoPath);
  const base = path.basename(videoPath, path.extname(videoPath));
  const baseLower = base.toLowerCase();
  const found = [];

  const consider = (full, requirePrefix) => {
    const ext = path.extname(full).toLowerCase();
    if (!SUB_EXT.has(ext)) return;
    const name = path.basename(full, ext);
    if (requirePrefix && !name.toLowerCase().startsWith(baseLower)) return;
    const tagPart = name.slice(requirePrefix ? base.length : 0);
    found.push({ absPath: full, format: ext.slice(1), tags: tagPart.split(/[._\-\s]+/).filter(Boolean) });
  };

  const readDir = async (d) => {
    try {
      return await fs.promises.readdir(d, { withFileTypes: true });
    } catch {
      return [];
    }
  };

  const top = await readDir(dir);
  for (const ent of top) {
    if (ent.isFile()) consider(path.join(dir, ent.name), true);
  }
  // Common release layouts: Subs/*.srt, Subs/<VideoName>/*.srt
  for (const ent of top) {
    if (!ent.isDirectory() || !/^(subs?|subtitles?)$/i.test(ent.name)) continue;
    const subDir = path.join(dir, ent.name);
    const inner = await readDir(subDir);
    // Only take loose files in Subs/ when this video is alone in its folder
    // (otherwise we can't tell which video they belong to).
    const videosHere = top.filter((e) => e.isFile() && VIDEO_EXT.has(path.extname(e.name).toLowerCase())).length;
    for (const e of inner) {
      const full = path.join(subDir, e.name);
      if (e.isFile()) consider(full, videosHere > 1);
      else if (e.isDirectory() && e.name.toLowerCase() === baseLower) {
        for (const e2 of await readDir(full)) if (e2.isFile()) consider(path.join(full, e2.name), false);
      }
    }
  }
  found.sort((a, b) => naturalCompare(a.absPath, b.absPath));
  return found;
}

module.exports = {
  Library,
  findSidecarSubtitles,
  makeId,
  prettyTitle,
  VIDEO_EXT,
  AUDIO_EXT,
  SUB_EXT,
  naturalCompare,
};
