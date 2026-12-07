'use strict';
// Subtitle parsers: SRT, WebVTT and ASS/SSA -> [{ s, e, t }] (seconds, seconds, TextMeshPro rich text).
// The headset only ever receives this simple cue list, so it doesn't need to know any subtitle format.

/** Decodes subtitle bytes: UTF-8 (with/without BOM), UTF-16 LE/BE, falling back to Windows-1252. */
function decodeSubtitleBuffer(buf) {
  if (buf.length >= 2 && buf[0] === 0xff && buf[1] === 0xfe) return buf.slice(2).toString('utf16le');
  if (buf.length >= 2 && buf[0] === 0xfe && buf[1] === 0xff) {
    const swapped = Buffer.from(buf.slice(2));
    swapped.swap16();
    return swapped.toString('utf16le');
  }
  if (buf.length >= 3 && buf[0] === 0xef && buf[1] === 0xbb && buf[2] === 0xbf) return buf.slice(3).toString('utf8');
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(buf);
  } catch {
    return new TextDecoder('windows-1252').decode(buf);
  }
}

function parseTimestamp(str) {
  // Accepts HH:MM:SS,mmm  HH:MM:SS.mmm  MM:SS.mmm  H:MM:SS.cc
  const m = String(str).trim().match(/^(?:(\d+):)?(\d{1,2}):(\d{1,2})(?:[.,](\d{1,3}))?$/);
  if (!m) return NaN;
  const h = Number(m[1] || 0);
  const min = Number(m[2]);
  const sec = Number(m[3]);
  const frac = m[4] ? Number(m[4].padEnd(3, '0')) / 1000 : 0;
  return h * 3600 + min * 60 + sec + frac;
}

function escapeTmp(text) {
  // Stop stray '<' in dialogue being read as a TMP tag; real tags are re-inserted after.
  return text.replace(/</g, '‹').replace(/>/g, '›');
}

/** Converts SRT/VTT inline markup to TextMeshPro rich text (keeps italics/bold/underline/colour). */
function htmlishToTmp(text) {
  const keep = [];
  const stash = (tag) => {
    keep.push(tag);
    return `\u0000${keep.length - 1}\u0000`;
  };
  // <font> tags nest: only emit </color> for the ones that actually opened a colour.
  const fontStack = [];
  let t = text
    .replace(/<\s*(\/?)\s*([ibu])\s*>/gi, (_, close, tag) => stash(`<${close}${tag.toLowerCase()}>`))
    .replace(/<\s*(\/?)\s*font\b([^>]*)>/gi, (_, close, attrs) => {
      if (close) return fontStack.pop() ? stash('</color>') : '';
      const m = attrs.match(/color\s*=\s*["']?(#?[0-9a-z]+)["']?/i);
      fontStack.push(!!m);
      return m ? stash(`<color=${m[1].startsWith('#') ? m[1] : `#${m[1]}`}>`) : '';
    })
    .replace(/<[^>]*>/g, '') // drop any other tags (<c.yellow>, <v Bob>, <00:00:01.000>, <ruby>, ...)
    .replace(/\{\\an?\d+\}/g, ''); // SRT files sometimes carry ASS position codes
  t = escapeTmp(t);
  t = t.replace(/\u0000(\d+)\u0000/g, (_, i) => keep[Number(i)]);
  return decodeEntities(t);
}

function decodeEntities(t) {
  return t
    .replace(/&amp;/g, '&')
    .replace(/&lt;/g, '‹')
    .replace(/&gt;/g, '›')
    .replace(/&nbsp;/g, ' ')
    .replace(/&lrm;|&rlm;/g, '');
}

function finish(cues) {
  return cues
    .filter((c) => Number.isFinite(c.s) && Number.isFinite(c.e) && c.e > c.s && c.t.trim())
    .map((c) => ({ s: Math.round(c.s * 1000) / 1000, e: Math.round(c.e * 1000) / 1000, t: c.t.trim() }))
    .sort((a, b) => a.s - b.s || a.e - b.e);
}

function parseSrt(text) {
  const cues = [];
  const blocks = text.replace(/\r\n?/g, '\n').split(/\n\s*\n/);
  for (const block of blocks) {
    const lines = block.split('\n').filter((l, i, arr) => !(i === 0 && l.trim() === '' && arr.length > 1));
    const idx = lines.findIndex((l) => l.includes('-->'));
    if (idx < 0) continue;
    const [a, b] = lines[idx].split('-->');
    const s = parseTimestamp(a);
    const e = parseTimestamp((b || '').trim().split(/\s+/)[0]);
    const body = lines.slice(idx + 1).join('\n');
    cues.push({ s, e, t: htmlishToTmp(body) });
  }
  return finish(cues);
}

function parseVtt(text) {
  const cues = [];
  const blocks = text.replace(/\r\n?/g, '\n').split(/\n\s*\n/);
  for (const block of blocks) {
    const lines = block.split('\n');
    if (/^(WEBVTT|NOTE|STYLE|REGION)\b/.test(lines[0].trim())) continue;
    const idx = lines.findIndex((l) => l.includes('-->'));
    if (idx < 0) continue;
    const [a, rest] = lines[idx].split('-->');
    const s = parseTimestamp(a);
    const e = parseTimestamp((rest || '').trim().split(/\s+/)[0]);
    cues.push({ s, e, t: htmlishToTmp(lines.slice(idx + 1).join('\n')) });
  }
  return finish(cues);
}

function assTextToTmp(raw) {
  // Skip vector drawings ({\p1}...)
  if (/\{[^}]*\\p[1-9][^}]*\}/.test(raw)) return '';
  let italic = false;
  let bold = false;
  let out = '';
  const parts = raw.split(/(\{[^}]*\})/);
  for (const part of parts) {
    if (part.startsWith('{') && part.endsWith('}')) {
      const iMatch = part.match(/\\i([01])(?![a-z])/);
      if (iMatch) {
        const on = iMatch[1] === '1';
        if (on !== italic) out += on ? '<i>' : '</i>';
        italic = on;
      }
      const bMatch = part.match(/\\b([01])(?![a-z0-9])/);
      if (bMatch) {
        const on = bMatch[1] === '1';
        if (on !== bold) out += on ? '<b>' : '</b>';
        bold = on;
      }
      continue;
    }
    out += escapeTmp(part.replace(/\\[Nn]/g, '\n').replace(/\\h/g, ' '));
  }
  if (italic) out += '</i>';
  if (bold) out += '</b>';
  return out;
}

function parseAss(text) {
  const cues = [];
  const lines = text.replace(/\r\n?/g, '\n').split('\n');
  let inEvents = false;
  let format = null;
  for (const line of lines) {
    const trimmed = line.trim();
    if (/^\[.*\]$/.test(trimmed)) {
      inEvents = /^\[events\]$/i.test(trimmed);
      continue;
    }
    if (!inEvents) continue;
    if (/^format\s*:/i.test(trimmed)) {
      format = trimmed.replace(/^format\s*:/i, '').split(',').map((f) => f.trim().toLowerCase());
      continue;
    }
    if (!/^dialogue\s*:/i.test(trimmed)) continue;
    const fmt = format || ['layer', 'start', 'end', 'style', 'name', 'marginl', 'marginr', 'marginv', 'effect', 'text'];
    const body = trimmed.replace(/^dialogue\s*:\s*/i, '');
    const fields = [];
    let restStart = 0;
    for (let i = 0; i < fmt.length - 1; i++) {
      const comma = body.indexOf(',', restStart);
      if (comma < 0) break;
      fields.push(body.slice(restStart, comma));
      restStart = comma + 1;
    }
    fields.push(body.slice(restStart));
    const get = (name) => fields[fmt.indexOf(name)];
    const s = parseTimestamp(get('start'));
    const e = parseTimestamp(get('end'));
    const t = assTextToTmp(get('text') || '');
    cues.push({ s, e, t });
  }
  // ASS often splits one moment into several overlapping lines with identical timing: merge them.
  const merged = [];
  for (const c of finish(cues)) {
    const prev = merged[merged.length - 1];
    if (prev && prev.s === c.s && prev.e === c.e) {
      if (!prev.t.split('\n').includes(c.t)) prev.t += `\n${c.t}`;
    } else {
      merged.push({ ...c });
    }
  }
  return merged;
}

function parseSubtitles(text, format) {
  const f = String(format || '').toLowerCase();
  if (f === 'vtt' || f === 'webvtt' || /^\s*WEBVTT/.test(text)) return parseVtt(text);
  if (f === 'ass' || f === 'ssa' || /^\s*\[Script Info\]/i.test(text)) return parseAss(text);
  return parseSrt(text);
}

module.exports = {
  decodeSubtitleBuffer,
  parseTimestamp,
  parseSrt,
  parseVtt,
  parseAss,
  parseSubtitles,
  htmlishToTmp,
};
