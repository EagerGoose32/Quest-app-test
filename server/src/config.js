'use strict';
// Loads server/config.json (creating it from config.example.json on first run)
// and expands ~ and %ENV_VARS% in folder paths so Windows paths "just work".

const fs = require('fs');
const os = require('os');
const path = require('path');

const SERVER_DIR = path.resolve(__dirname, '..');

const DEFAULTS = {
  host: '127.0.0.1',
  port: 8080,
  videoDirs: ['~/Videos'],
  musicDirs: ['~/Music'],
  ffmpegPath: 'ffmpeg',
  ffprobePath: 'ffprobe',
  cacheDir: './cache',
  preferredLanguages: ['en', 'eng'],
  maxHeavyJobs: 1,
};

function expandPath(p, baseDir = SERVER_DIR) {
  let out = String(p).trim();
  if (out === '~' || out.startsWith('~/') || out.startsWith('~\\')) {
    out = path.join(os.homedir(), out.slice(1));
  }
  out = out.replace(/%([^%]+)%/g, (m, name) => process.env[name] ?? m);
  out = out.replace(/\$\{([^}]+)\}/g, (m, name) => process.env[name] ?? m);
  return path.resolve(baseDir, out);
}

function loadConfig(configPath) {
  const file = configPath
    ? path.resolve(configPath)
    : path.join(SERVER_DIR, 'config.json');

  if (!fs.existsSync(file) && !configPath) {
    const example = path.join(SERVER_DIR, 'config.example.json');
    if (fs.existsSync(example)) {
      fs.copyFileSync(example, file);
      console.log(`[config] Created ${file} from config.example.json — edit it to point at your media folders.`);
    }
  }

  let user = {};
  if (fs.existsSync(file)) {
    try {
      user = JSON.parse(fs.readFileSync(file, 'utf8'));
    } catch (err) {
      throw new Error(
        `Could not parse ${file}: ${err.message}\n` +
        'Tip: in JSON, Windows paths need doubled backslashes ("D:\\\\Movies") or forward slashes ("D:/Movies").'
      );
    }
  }

  const cfg = { ...DEFAULTS, ...user };
  const baseDir = path.dirname(file);
  cfg.configFile = file;
  cfg.videoDirs = (cfg.videoDirs || []).map((d) => expandPath(d, baseDir));
  cfg.musicDirs = (cfg.musicDirs || []).map((d) => expandPath(d, baseDir));
  cfg.cacheDir = expandPath(cfg.cacheDir, baseDir);
  cfg.preferredLanguages = (cfg.preferredLanguages || []).map((l) => String(l).toLowerCase());
  cfg.port = Number(cfg.port) || DEFAULTS.port;
  cfg.maxHeavyJobs = Math.max(1, Number(cfg.maxHeavyJobs) || 1);
  return cfg;
}

module.exports = { loadConfig, expandPath, DEFAULTS, SERVER_DIR };
