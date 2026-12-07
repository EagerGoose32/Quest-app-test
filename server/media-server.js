#!/usr/bin/env node
'use strict';
// Quest Media Center — laptop-side server.
//   node media-server.js                 start serving (default http://127.0.0.1:8080)
//   node media-server.js --prepare-all   pre-convert everything that can't direct-play, then exit
//   node media-server.js --config <file> use a different config file

const { loadConfig } = require('./src/config');
const { MediaServer } = require('./src/app');

function argValue(flag) {
  const i = process.argv.indexOf(flag);
  return i >= 0 ? process.argv[i + 1] : undefined;
}

async function main() {
  const cfg = loadConfig(argValue('--config'));
  console.log(`[config] ${cfg.configFile}`);
  console.log(`[config] videos: ${cfg.videoDirs.join(', ') || '(none)'}`);
  console.log(`[config] music:  ${cfg.musicDirs.join(', ') || '(none)'}`);
  console.log(`[config] cache:  ${cfg.cacheDir}`);

  const app = new MediaServer(cfg);
  await app.init();

  if (process.argv.includes('--prepare-all')) {
    await app.prepareAll();
    return;
  }

  const addr = await app.listen();
  console.log(`\nQuest Media Center server running on http://${addr.address}:${addr.port}`);
  console.log('With the Quest plugged in, make sure "adb reverse tcp:8080 tcp:8080" has been run');
  console.log('(scripts\\start-media-center.bat does this for you). Ctrl+C to stop.\n');

  const shutdown = () => app.close().then(() => process.exit(0));
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
}

main().catch((err) => {
  console.error(err.message || err);
  process.exit(1);
});
