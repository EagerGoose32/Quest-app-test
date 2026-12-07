'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');

const subs = require('../src/subtitles');
const { parseRange } = require('../src/http-util');
const pb = require('../src/playback');

test('parseTimestamp handles SRT, VTT and ASS styles', () => {
  assert.equal(subs.parseTimestamp('00:01:02,345'), 62.345);
  assert.equal(subs.parseTimestamp('01:02.5'), 62.5);
  assert.equal(subs.parseTimestamp('0:00:03.25'), 3.25);
  assert.ok(Number.isNaN(subs.parseTimestamp('nope')));
});

test('SRT parsing keeps italics, converts font colour, escapes stray brackets', () => {
  const srt = '﻿1\r\n00:00:01,000 --> 00:00:02,500\r\n<i>Hello</i> <font color="#ff0000">red</font>\r\nline 2 <3\r\n\r\n' +
    '2\r\n00:00:03,000 --> 00:00:04,000 X1:10\r\n{\\an8}Top text\r\n';
  const cues = subs.parseSrt(subs.decodeSubtitleBuffer(Buffer.from(srt)));
  assert.equal(cues.length, 2);
  assert.deepEqual(cues[0], { s: 1, e: 2.5, t: '<i>Hello</i> <color=#ff0000>red</color>\nline 2 ‹3' });
  assert.equal(cues[1].t, 'Top text');
});

test('nested <font> tags only close colours they opened (ffmpeg ASS->SRT output)', () => {
  assert.equal(subs.htmlishToTmp('<font size="20">Hola, <i>mundo</i></font>'), 'Hola, <i>mundo</i>');
  assert.equal(
    subs.htmlishToTmp('<font face="Arial"><font color="#00ff00">green</font> plain</font>'),
    '<color=#00ff00>green</color> plain'
  );
});

test('VTT parsing skips header/NOTE blocks and strips voice/class tags', () => {
  const vtt = 'WEBVTT\n\nNOTE a comment\n\nintro\n00:01.000 --> 00:02.000 align:start\n<v Bob>Hi <c.yellow>there</c>\n\n00:00:03.000 --> 00:00:04.000\n<b>Bold</b> &amp; done\n';
  const cues = subs.parseVtt(vtt);
  assert.deepEqual(cues, [
    { s: 1, e: 2, t: 'Hi there' },
    { s: 3, e: 4, t: '<b>Bold</b> & done' },
  ]);
});

test('ASS parsing handles commas in text, \\N, italics, drawings and merges same-time lines', () => {
  const ass = [
    '[Script Info]', 'Title: x', '', '[V4+ Styles]', 'Format: Name, Fontname', 'Style: Default,Arial', '',
    '[Events]',
    'Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text',
    'Dialogue: 0,0:00:01.00,0:00:02.50,Default,,0,0,0,,Hello, world\\Nsecond {\\i1}line{\\i0}',
    'Dialogue: 0,0:00:01.00,0:00:02.50,Default,,0,0,0,,{\\pos(10,10)}Sign text',
    'Dialogue: 0,0:00:03.00,0:00:04.00,Default,,0,0,0,,{\\p1}m 0 0 l 100 0 100 100',
    'Comment: 0,0:00:05.00,0:00:06.00,Default,,0,0,0,,ignored',
  ].join('\n');
  const cues = subs.parseAss(ass);
  assert.equal(cues.length, 1);
  assert.equal(cues[0].s, 1);
  assert.equal(cues[0].e, 2.5);
  assert.equal(cues[0].t, 'Hello, world\nsecond <i>line</i>\nSign text');
});

test('decodeSubtitleBuffer handles UTF-16 and Windows-1252', () => {
  const u16 = Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from('héllo', 'utf16le')]);
  assert.equal(subs.decodeSubtitleBuffer(u16), 'héllo');
  const cp1252 = Buffer.from([0x63, 0x61, 0x66, 0xe9]); // "café" in cp1252
  assert.equal(subs.decodeSubtitleBuffer(cp1252), 'café');
});

test('parseRange', () => {
  assert.deepEqual(parseRange('bytes=0-99', 1000), { start: 0, end: 99 });
  assert.deepEqual(parseRange('bytes=900-', 1000), { start: 900, end: 999 });
  assert.deepEqual(parseRange('bytes=-100', 1000), { start: 900, end: 999 });
  assert.deepEqual(parseRange('bytes=0-5000', 1000), { start: 0, end: 999 });
  assert.equal(parseRange('bytes=1000-', 1000), 'invalid');
  assert.equal(parseRange(undefined, 1000), null);
  assert.equal(parseRange('bytes=0-1,5-6', 1000), null);
});

const v = (o) => ({ index: 0, codec_type: 'video', codec_name: 'h264', profile: 'High', pix_fmt: 'yuv420p', width: 1920, height: 1080, ...o });
const a = (o) => ({ index: 1, codec_type: 'audio', codec_name: 'aac', channels: 2, ...o });
const item = (ext) => ({ ext });
const prefs = ['en', 'eng'];

test('MKV with H.264 + AAC direct-plays', () => {
  const d = pb.decideVideoPlayback(item('mkv'), { format: { duration: '10' }, streams: [v(), a()] }, prefs);
  assert.equal(d.mode, 'direct');
});

test('MKV with DTS/AC3 audio is remuxed (video copied)', () => {
  const d = pb.decideVideoPlayback(item('mkv'), { format: {}, streams: [v(), a({ codec_name: 'dts', channels: 6 })] }, prefs);
  assert.equal(d.mode, 'remux');
  const args = pb.compatVideoArgs('in.mkv', 'out.mp4', d);
  assert.ok(args.includes('copy'));
  assert.deepEqual(args.slice(args.indexOf('-c:a'), args.indexOf('-c:a') + 4), ['-c:a', 'aac', '-b:a', '256k']);
});

test('10-bit H.264 (Hi10P) is transcoded', () => {
  const d = pb.decideVideoPlayback(item('mkv'), { format: {}, streams: [v({ profile: 'High 10', pix_fmt: 'yuv420p10le' }), a()] }, prefs);
  assert.equal(d.mode, 'transcode');
});

test('10-bit HEVC direct-plays, HEVC remux gets hvc1 tag', () => {
  const s = [v({ codec_name: 'hevc', profile: 'Main 10', pix_fmt: 'yuv420p10le' }), a({ codec_name: 'eac3' })];
  const d = pb.decideVideoPlayback(item('mkv'), { format: {}, streams: s }, prefs);
  assert.equal(d.mode, 'remux');
  assert.ok(pb.compatVideoArgs('i', 'o', d).includes('hvc1'));
});

test('English audio that is not the first track forces a remux to pick it', () => {
  const s = [v(), a({ index: 1, tags: { language: 'jpn' }, disposition: { default: 1 } }), a({ index: 2, tags: { language: 'eng' } })];
  const d = pb.decideVideoPlayback(item('mkv'), { format: {}, streams: s }, prefs);
  assert.equal(d.audioStream.index, 2);
  assert.equal(d.mode, 'remux');
});

test('force flags escalate and missing ffmpeg is reported', () => {
  const probe = { format: {}, streams: [v(), a()] };
  assert.equal(pb.decideVideoPlayback(item('mp4'), probe, prefs, { force: 1 }).mode, 'remux');
  assert.equal(pb.decideVideoPlayback(item('mp4'), probe, prefs, { force: 2 }).mode, 'transcode');
  assert.equal(pb.decideVideoPlayback(item('avi'), probe, prefs, { hasFfmpeg: false }).mode, 'unavailable');
  assert.equal(pb.decideVideoPlayback(item('mkv'), null, prefs, { hasFfmpeg: false }).mode, 'direct');
});

test('audio decisions: mp3/wav/vorbis direct, flac/m4a/opus -> wav', () => {
  assert.equal(pb.decideAudioPlayback(item('mp3'), null).audioType, 'MPEG');
  assert.equal(pb.decideAudioPlayback(item('flac'), null).mode, 'wav');
  assert.equal(pb.decideAudioPlayback(item('m4a'), null).mode, 'wav');
  assert.equal(pb.decideAudioPlayback(item('ogg'), { streams: [{ codec_type: 'audio', codec_name: 'opus' }] }).mode, 'wav');
  assert.equal(pb.decideAudioPlayback(item('flac'), null, { hasFfmpeg: false }).mode, 'unavailable');
});

test('subtitle default: forced English wins; foreign audio picks full English; English audio = off', () => {
  const sc = [{ absPath: '/x/movie.en.srt', format: 'srt', tags: ['en'] }];
  const embedded = {
    streams: [
      { index: 3, codec_type: 'subtitle', codec_name: 'subrip', tags: { language: 'eng', title: 'Forced' }, disposition: { forced: 1 } },
      { index: 4, codec_type: 'subtitle', codec_name: 'hdmv_pgs_subtitle', tags: { language: 'eng' } },
    ],
  };
  const r1 = pb.listSubtitles(sc, embedded, prefs, { tags: { language: 'eng' } });
  assert.equal(r1.tracks.length, 3);
  assert.equal(r1.tracks[r1.defaultIndex].forced, true);
  assert.equal(r1.tracks[2].supported, false);

  const r2 = pb.listSubtitles(sc, { streams: [] }, prefs, { tags: { language: 'jpn' } });
  assert.equal(r2.defaultIndex, 0);

  const r3 = pb.listSubtitles(sc, { streams: [] }, prefs, { tags: { language: 'eng' } });
  assert.equal(r3.defaultIndex, -1);
});
