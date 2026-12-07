'use strict';
// Decides how each file reaches the headset:
//   direct    – the Quest's own decoders handle it, stream the original file untouched
//   remux     – video is fine, but audio/container isn't: copy the video stream bit-for-bit,
//               convert only the audio to AAC stereo, wrap it in MP4 (fast, no quality loss)
//   transcode – video codec/profile the Quest can't decode (e.g. 10-bit H.264): re-encode to H.264
// For music, Unity can decode MP3 / Ogg Vorbis / WAV itself; everything else (FLAC, M4A/AAC/ALAC,
// Opus, WMA, ...) is converted to lossless 16-bit PCM WAV.

// ---------- language helpers ----------

const LANG_NAMES = {
  en: 'English', eng: 'English', es: 'Spanish', spa: 'Spanish', fr: 'French', fre: 'French', fra: 'French',
  de: 'German', ger: 'German', deu: 'German', it: 'Italian', ita: 'Italian', pt: 'Portuguese', por: 'Portuguese',
  'pt-br': 'Portuguese (BR)', ptbr: 'Portuguese (BR)', nl: 'Dutch', dut: 'Dutch', nld: 'Dutch',
  sv: 'Swedish', swe: 'Swedish', no: 'Norwegian', nor: 'Norwegian', nob: 'Norwegian', da: 'Danish', dan: 'Danish',
  fi: 'Finnish', fin: 'Finnish', pl: 'Polish', pol: 'Polish', cs: 'Czech', cze: 'Czech', ces: 'Czech',
  ru: 'Russian', rus: 'Russian', uk: 'Ukrainian', ukr: 'Ukrainian', el: 'Greek', gre: 'Greek', ell: 'Greek',
  tr: 'Turkish', tur: 'Turkish', ar: 'Arabic', ara: 'Arabic', he: 'Hebrew', heb: 'Hebrew', hi: 'Hindi', hin: 'Hindi',
  ja: 'Japanese', jpn: 'Japanese', ko: 'Korean', kor: 'Korean', zh: 'Chinese', chi: 'Chinese', zho: 'Chinese',
  hu: 'Hungarian', hun: 'Hungarian', ro: 'Romanian', rum: 'Romanian', ron: 'Romanian', th: 'Thai', tha: 'Thai',
  vi: 'Vietnamese', vie: 'Vietnamese', id: 'Indonesian', ind: 'Indonesian', ms: 'Malay', may: 'Malay',
  bg: 'Bulgarian', bul: 'Bulgarian', hr: 'Croatian', hrv: 'Croatian', sr: 'Serbian', srp: 'Serbian',
  sk: 'Slovak', slo: 'Slovak', slk: 'Slovak', sl: 'Slovenian', slv: 'Slovenian', ca: 'Catalan', cat: 'Catalan',
};

// ISO 639-1 <-> 639-2 pairs so "en" in config matches "eng" in a file.
const LANG_EQUIV = [
  ['en', 'eng'], ['es', 'spa'], ['fr', 'fre', 'fra'], ['de', 'ger', 'deu'], ['it', 'ita'], ['pt', 'por'],
  ['nl', 'dut', 'nld'], ['sv', 'swe'], ['no', 'nor', 'nob'], ['da', 'dan'], ['fi', 'fin'], ['pl', 'pol'],
  ['cs', 'cze', 'ces'], ['ru', 'rus'], ['uk', 'ukr'], ['el', 'gre', 'ell'], ['tr', 'tur'], ['ar', 'ara'],
  ['he', 'heb'], ['hi', 'hin'], ['ja', 'jpn'], ['ko', 'kor'], ['zh', 'chi', 'zho'], ['hu', 'hun'],
  ['ro', 'rum', 'ron'], ['th', 'tha'], ['vi', 'vie'],
];

function normLang(l) {
  return String(l || '').toLowerCase().replace(/_/g, '-');
}

function langMatches(lang, preferred) {
  const l = normLang(lang);
  if (!l || l === 'und') return false;
  for (const p of preferred) {
    const pn = normLang(p);
    if (l === pn) return true;
    const group = LANG_EQUIV.find((g) => g.includes(pn));
    if (group && group.includes(l)) return true;
  }
  return false;
}

function langName(code) {
  const c = normLang(code);
  return LANG_NAMES[c] || (c && c !== 'und' ? c.toUpperCase() : '');
}

// ---------- codec capability tables ----------

const DIRECT_VIDEO_EXT = new Set(['mp4', 'm4v', 'mkv', 'webm', 'mov']);
const OK_VIDEO_CODECS = new Set(['h264', 'hevc', 'vp8', 'vp9', 'av1']);
const OK_AUDIO_CODECS = new Set(['aac', 'mp3', 'opus', 'vorbis', 'flac']);
const TEXT_SUB_CODECS = new Set(['subrip', 'srt', 'ass', 'ssa', 'webvtt', 'mov_text', 'text']);
const IMAGE_SUB_CODECS = new Set(['hdmv_pgs_subtitle', 'dvd_subtitle', 'dvb_subtitle', 'xsub', 'dvb_teletext']);

const UNITY_DIRECT_AUDIO = { mp3: 'MPEG', wav: 'WAV', ogg: 'OGGVORBIS', oga: 'OGGVORBIS' };

function videoCodecProblem(v) {
  if (!v) return 'no video stream';
  const codec = (v.codec_name || '').toLowerCase();
  if (!OK_VIDEO_CODECS.has(codec)) return `video codec ${codec || 'unknown'} isn't supported by the Quest`;
  const pix = (v.pix_fmt || '').toLowerCase();
  const profile = (v.profile || '').toLowerCase();
  if (codec === 'h264') {
    if (/high 10|high 4:2:2|high 4:4:4/.test(profile) || (pix && !/^yuvj?420p$/.test(pix))) {
      return `H.264 ${v.profile || pix} (10-bit/4:4:4) has no hardware decoder on the Quest`;
    }
  } else if (pix && !/^yuvj?420p(10le)?$/.test(pix)) {
    return `pixel format ${pix} isn't supported`;
  }
  return null;
}

function pickAudioStream(audioStreams, preferred) {
  if (!audioStreams.length) return null;
  const notCommentary = audioStreams.filter((s) => !/commentary/i.test(s.tags?.title || ''));
  const pool = notCommentary.length ? notCommentary : audioStreams;
  const isDefault = (s) => s.disposition?.default === 1;
  const pref = pool.filter((s) => langMatches(s.tags?.language, preferred));
  return pref.find(isDefault) || pref[0] || pool.find(isDefault) || pool[0];
}

/**
 * @returns {{mode:'direct'|'remux'|'transcode'|'unavailable', reason:string, audioStream:object|null,
 *            videoStream:object|null, duration:number, width:number, height:number}}
 */
function decideVideoPlayback(item, probe, preferred, { force = 0, hasFfmpeg = true } = {}) {
  const ext = item.ext.toLowerCase();
  if (!probe) {
    // No ffprobe: guess from the extension and let the headset try.
    if (DIRECT_VIDEO_EXT.has(ext) && force === 0) {
      return { mode: 'direct', reason: 'not probed (ffprobe missing)', audioStream: null, videoStream: null, duration: 0, width: 0, height: 0 };
    }
    return {
      mode: 'unavailable',
      reason: hasFfmpeg ? 'could not read this file' : 'install ffmpeg on the laptop to play this format',
      audioStream: null, videoStream: null, duration: 0, width: 0, height: 0,
    };
  }

  const streams = probe.streams || [];
  const video = streams.find((s) => s.codec_type === 'video' && s.disposition?.attached_pic !== 1);
  const audios = streams.filter((s) => s.codec_type === 'audio');
  const audio = pickAudioStream(audios, preferred);
  const duration = Number(probe.format?.duration) || Number(video?.duration) || 0;
  const base = {
    audioStream: audio || null,
    videoStream: video || null,
    duration,
    width: video?.width || 0,
    height: video?.height || 0,
  };

  const vProblem = videoCodecProblem(video);
  const problems = [];
  if (!DIRECT_VIDEO_EXT.has(ext)) problems.push(`.${ext} container`);
  if (audio && !OK_AUDIO_CODECS.has((audio.codec_name || '').toLowerCase())) {
    problems.push(`${(audio.codec_name || 'unknown').toUpperCase()} audio`);
  }
  if (audio && audios.length > 1 && audio !== audios[0]) {
    problems.push(`preferred audio is track ${audios.indexOf(audio) + 1}`);
  }

  let mode;
  let reason;
  if (!video) {
    mode = 'unavailable';
    reason = 'no video stream';
  } else if (vProblem || force >= 2) {
    mode = 'transcode';
    reason = vProblem || 'forced re-encode after playback failure';
  } else if (problems.length || force === 1) {
    mode = 'remux';
    reason = problems.length ? problems.join(', ') : 'forced remux after playback failure';
  } else {
    mode = 'direct';
    reason = 'Quest can decode this natively';
  }
  if ((mode === 'remux' || mode === 'transcode') && !hasFfmpeg) {
    return { ...base, mode: 'unavailable', reason: `${reason} — install ffmpeg on the laptop to fix` };
  }
  return { ...base, mode, reason };
}

function decideAudioPlayback(item, probe, { hasFfmpeg = true } = {}) {
  const ext = item.ext.toLowerCase();
  let audioType = UNITY_DIRECT_AUDIO[ext];
  if (audioType === 'OGGVORBIS' && probe) {
    const a = (probe.streams || []).find((s) => s.codec_type === 'audio');
    if (a && a.codec_name !== 'vorbis') audioType = undefined; // e.g. Opus inside .ogg
  }
  if (audioType) return { mode: 'direct', audioType, reason: 'Unity decodes this natively' };
  if (!hasFfmpeg) return { mode: 'unavailable', audioType: null, reason: `install ffmpeg on the laptop to play .${ext}` };
  return { mode: 'wav', audioType: 'WAV', reason: `.${ext} converted to lossless WAV` };
}

// ---------- ffmpeg argument builders ----------

function compatVideoArgs(input, output, decision) {
  const { mode, videoStream, audioStream } = decision;
  const args = ['-hide_banner', '-nostdin', '-y', '-v', 'error', '-progress', 'pipe:1', '-i', input,
    '-map', `0:${videoStream.index}`];
  if (mode === 'transcode') {
    args.push('-c:v', 'libx264', '-preset', 'veryfast', '-crf', '20', '-pix_fmt', 'yuv420p',
      '-profile:v', 'high', '-vf', "scale='min(3840,iw)':-2");
  } else {
    args.push('-c:v', 'copy');
    if ((videoStream.codec_name || '') === 'hevc') args.push('-tag:v', 'hvc1');
  }
  if (audioStream) {
    args.push('-map', `0:${audioStream.index}`);
    if ((audioStream.codec_name || '') === 'aac' && (audioStream.channels || 2) <= 2) {
      args.push('-c:a', 'copy');
    } else {
      args.push('-c:a', 'aac', '-b:a', '256k', '-ac', '2');
    }
  }
  args.push('-sn', '-dn', '-map_chapters', '-1', '-movflags', '+faststart', '-f', 'mp4', output);
  return args;
}

function wavArgs(input, output, probe) {
  const a = probe ? (probe.streams || []).find((s) => s.codec_type === 'audio') : null;
  const args = ['-hide_banner', '-nostdin', '-y', '-v', 'error', '-progress', 'pipe:1', '-i', input,
    '-map', '0:a:0', '-vn', '-c:a', 'pcm_s16le'];
  if (!a || Number(a.sample_rate) > 48000) args.push('-ar', '48000');
  if (!a || (a.channels || 2) > 2) args.push('-ac', '2');
  args.push('-map_metadata', '-1', '-f', 'wav', output);
  return args;
}

function subtitleExtractArgs(input, output, streamIndex) {
  // -copyts keeps the container's own timeline; the caller then aligns it to the first video frame.
  return ['-hide_banner', '-nostdin', '-y', '-v', 'error', '-copyts', '-i', input,
    '-map', `0:${streamIndex}`, '-c:s', 'srt', '-f', 'srt', output];
}

// ---------- subtitle track listing ----------

function describeSidecar(sc, preferred) {
  const tags = sc.tags.map((t) => t.toLowerCase());
  const lang = tags.find((t) => LANG_NAMES[t]) || '';
  const forced = tags.includes('forced');
  const sdh = tags.includes('sdh') || tags.includes('cc') || tags.includes('hi');
  let label = langName(lang) || sc.tags.join(' ') || 'External';
  if (sdh) label += ' (SDH)';
  if (forced) label += ' [Forced]';
  return {
    source: 'external', format: sc.format, lang, forced, sdh, supported: true,
    label: `${label} · ${sc.format.toUpperCase()}`, absPath: sc.absPath, preferredLang: langMatches(lang, preferred),
  };
}

function describeEmbedded(s, preferred) {
  const codec = (s.codec_name || '').toLowerCase();
  const lang = s.tags?.language || '';
  const title = s.tags?.title || '';
  const forced = s.disposition?.forced === 1 || /forced/i.test(title);
  const sdh = s.disposition?.hearing_impaired === 1 || /\b(sdh|cc)\b/i.test(title);
  const supported = TEXT_SUB_CODECS.has(codec);
  let label = langName(lang) || 'Unknown';
  if (title && !new RegExp(`^${label}$`, 'i').test(title)) label += ` - ${title}`;
  else {
    if (sdh) label += ' (SDH)';
    if (forced) label += ' [Forced]';
  }
  label += supported ? ' · embedded' : ' · image-based, not supported';
  return {
    source: 'embedded', format: codec, lang, forced, sdh, supported, label,
    streamIndex: s.index, isDefaultStream: s.disposition?.default === 1, preferredLang: langMatches(lang, preferred),
  };
}

/**
 * Builds the subtitle list and picks a sensible default:
 *  - a forced track in your language (signs/foreign dialogue) if there is one
 *  - otherwise, if the audio isn't in your language, a full track in your language
 *  - otherwise subtitles off
 */
function listSubtitles(sidecars, probe, preferred, audioStream) {
  const list = [
    ...sidecars.map((sc) => describeSidecar(sc, preferred)),
    ...((probe?.streams || []).filter((s) => s.codec_type === 'subtitle').map((s) => describeEmbedded(s, preferred))),
  ];
  list.forEach((t, i) => {
    t.index = i;
  });
  const usable = list.filter((t) => t.supported);
  const audioLang = audioStream?.tags?.language;
  const audioIsPreferred = !audioLang || audioLang === 'und' || langMatches(audioLang, preferred);
  let def =
    usable.find((t) => t.forced && t.preferredLang) ||
    (!audioIsPreferred ? usable.find((t) => t.preferredLang && !t.forced && !t.sdh) || usable.find((t) => t.preferredLang && !t.forced) : null);
  return { tracks: list, defaultIndex: def ? def.index : -1 };
}

module.exports = {
  decideVideoPlayback,
  decideAudioPlayback,
  compatVideoArgs,
  wavArgs,
  subtitleExtractArgs,
  listSubtitles,
  pickAudioStream,
  langMatches,
  langName,
  TEXT_SUB_CODECS,
  IMAGE_SUB_CODECS,
};
