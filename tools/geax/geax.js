// Read the subset of GEAX v2 used by the accessory clips.
'use strict';
const assert = require('assert');

function readPcm(a, hasEvents = false) {
  const tag = offset => a.toString('latin1', offset, offset + 4);
  const u32 = offset => a.readUInt32LE(offset);
  const u16 = offset => a.readUInt16LE(offset);

  assert(a.length >= 44 && a.length <= (16 << 20) &&
    tag(0) === 'RIFF' && tag(8) === 'WAVE' && u32(4) + 8 === a.length, 'Invalid RIFF/WAVE length');
  assert(tag(12) === 'fmt ' && u32(16) === 16 && u16(20) === 1 && u16(22) === 1 &&
    u32(24) === 12000 && u32(28) === 24000 && u16(32) === 2 && u16(34) === 16 &&
    tag(36) === 'data', 'Expected 12 kHz mono 16-bit PCM');
  const end = 44 + u32(40), samples = u32(40) / 2;
  assert((hasEvents ? end + 12 <= a.length : end === a.length) &&
    Number.isInteger(samples) && samples >= 64 && samples <= 2160000,
    'Expected at least 64 samples and at most 180 seconds of audio');
  const wav = Buffer.from(a.subarray(0, end));
  wav.writeUInt32LE(end - 8, 4);
  return {wav, samples};
}

function parseGeax(a) {
  const {wav, samples} = readPcm(a, true);
  const end = wav.length;
  const tag = offset => a.toString('latin1', offset, offset + 4);
  const u32 = offset => a.readUInt32LE(offset);
  const u16 = offset => a.readUInt16LE(offset);
  const labels = [], io = new Map();
  let i = end;
  const count = u32(i + 8);
  assert(tag(i) === 'cue ' && count <= 112 && u32(i + 4) === 4 + 24 * count, 'Invalid cue chunk');
  i += 12;
  for (let n = 0; n < count; n++, i += 24) {
    assert(i + 24 <= a.length && u32(i) === n + 1 && tag(i + 8) === 'data' &&
      u32(i + 4) === 0 && u32(i + 12) === 0 && u32(i + 16) === 0 && u32(i + 20) === 0,
    'Unsupported cue location');
  }
  assert(tag(i) === 'LIST' && tag(i + 8) === 'adtl', 'Missing cue labels');
  const stop = i + 8 + u32(i + 4);
  assert(stop <= a.length, 'Truncated label list');
  for (i += 12; i < stop;) {
    const len = u32(i + 4);
    assert(tag(i) === 'labl' && len >= 4 && i + 8 + len <= stop &&
      u32(i + 8) === labels.length + 1 && labels.length < count, 'Invalid cue label');
    const label = a.toString('latin1', i + 12, i + 8 + len).replace(/\0+$/, '');
    assert(/^[\x20-\x7e]{1,128}$/.test(label), 'Unsupported cue label text');
    labels.push(label);
    i += 8 + len + (len % 2);
  }
  assert(i === stop && count === labels.length && tag(i) === 'gev2' && i + 8 + u32(i + 4) === a.length,
    'Inconsistent labels or missing gev2');
  i += 8;
  assert(tag(i) === 'gefm' && u32(i + 4) === 8 && u16(i + 8) === 0x0200 &&
    u16(i + 10) === 112 && u32(i + 12) === 0, 'Unknown GEAX format');
  i += 16;
  for (let slot = 0; slot < 112; slot++) {
    const len = u32(i + 4), limit = i + 8 + len;
    assert(tag(i) === 'geio' && len >= 6 && limit <= a.length, 'Invalid channel length');
    const channel = u16(i + 8), records = u32(i + 10), active = [];
    assert(channel === slot && records <= 10000, 'Invalid channel index or record count');
    i += 14;
    for (let n = 0; n < records; n++) {
      const size = u16(i), type = u16(i + 2);
      assert(((size === 34 && type === 1) || (size === 36 && type === 2)) && i + size <= limit,
        'Unknown or truncated channel record');
      const rec = {
        type, start: u32(i + 4), end: u32(i + 8), from: u32(i + 12), to: u32(i + 16),
        flags: u32(i + 20), max: u32(i + 24), min: u32(i + 28),
        v0: u16(i + 32), v1: size === 36 ? u16(i + 34) : null
      };
      assert(rec.start <= rec.end && rec.end < samples && rec.from <= rec.to && rec.to < samples,
        'Channel time outside clip');
      if (rec.flags === 4) active.push(rec);
      else assert(rec.flags === 0 && rec.type === 1 && rec.v0 === 0, 'Unknown channel flags');
      i += size;
    }
    assert(i === limit, 'Inconsistent channel record count');
    if (active.length) io.set(channel, active);
  }
  // The final gegp in the supplied files reports its total size including the header.
  assert(tag(i) === 'gegp' && u32(i + 4) === 12 && a.length - i === 12 && u32(i + 8) === 0,
    'Unsupported gegp layout');
  return {labels, io, wav, samples};
}

function classify({labels, io, samples}) {
  const keys = Array.from(io.keys()).join(',');
  const last = samples - 1;
  for (const records of io.values()) {
    assert(records.every(r => r.min === 0 && r.max === 255), 'Expected 8-bit levels');
  }
  if (labels.length === 1 && labels[0] === 'u_80_4' && keys === '16') {
    // Only one reference alert. Reject any change in geometry until more examples exist.
    const r = io.get(16);
    assert(r.length === 3 && r.every(v => v.type === 1 && v.v0 === 9) &&
      r[0].start === 0 && r[0].end === r[0].to && r[0].from === r[1].end &&
      r[1].start === 0 && r[1].from === 0 && r[1].to === 1 &&
      r[2].start === 1 && r[2].from === 1 && r[2].end === last && r[2].to === last &&
      r[0].from === 29439 && r[0].to === 29496 && last === 46450, 'Unsupported alert geometry');
    return 'alert';
  }
  const name = labels.join(',');
  const mode = name === 'u_83_3,u_84_3' ? 3 : name === 'u_83_13,u_84_13' ? 13 : null;
  assert(labels.length === 2 && mode && keys === (mode === 3 ? '3,4' : '3,4,19,20'),
    'Unsupported channel arrangement');
  const pair = io.get(3);
  assert(pair.length === 1 && io.get(4).length === 1 && pair[0].end === io.get(4)[0].end,
    'Expected synchronized fades on channels 3 and 4');
  for (const ch of [3, 4]) {
    const r = io.get(ch)[0];
    assert(r.type === 2 && r.start === 1 && r.from === 1 && r.to === r.end && r.end > 1 &&
      (mode === 3 || r.end === last) && r.v0 === 255 && r.v1 === 0, 'Expected paired 255-to-zero fades');
  }
  if (mode === 13) {
    for (const ch of [19, 20]) {
      const [r, ...extra] = io.get(ch);
      assert(!extra.length && r.type === 1 && r.start === 0 && r.from === 0 &&
        r.end === last && r.to === last && r.v0 === 96, 'Unsupported thruster level or duration');
    }
  }
  return mode === 3 ? 'blaster' : 'thrusters';
}

module.exports = {parseGeax, classify, readPcm};
