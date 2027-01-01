// Experimental event generator. The caller supplies a plain WAV-to-SP5 audio encoder.
'use strict';
const assert = require('assert');
const {classify, readPcm} = require('./geax');
const {readSp5} = require('./sp5');

function plan(preset, samples, lastFull) {
  const step = 400, last = samples - 1;
  assert(lastFull >= 0 && lastFull < Math.floor(samples / 32), 'No active full audio frame');
  // One alert example. Pulse times and level have no general GEAX mapping yet.
  if (preset === 'alert') {
    const off = Math.floor(last / step) - 2;
    assert(off > 1 && Math.floor(off * step / 32) < lastFull, 'Alert too short');
    return [
      {frame: 0, ops: [0x50, 4, 0xf0, 0]},
      {frame: Math.floor(step / 32), ops: [0x90, 4]},
      {frame: Math.floor(off * step / 32), ops: [0x90, 0]},
      {frame: lastFull, ops: [0xf1, 0]}
    ];
  }
  assert(preset === 'blaster' || preset === 'thrusters', 'Unsupported preset');
  const mode = preset === 'blaster' ? 3 : 13;
  const groups = [];
  let previous;
  for (let sample = 0; sample <= last; sample += step) {
    const level = Math.floor(255 * (last - sample) / last);
    if (level === previous) continue;
    const frame = Math.min(Math.floor(sample / 32), lastFull);
    const ops = sample === 0 ? [0x53, mode, 0x54, mode, 0xf0, 0] : [];
    ops.push(0x83, level, 0x84, level);
    if (sample === 0 && mode === 13) ops.push(0x93, 96, 0x94, 96);
    const prior = groups[groups.length - 1];
    if (prior && prior.frame === frame) prior.ops.push(...ops);
    else groups.push({frame, ops});
    previous = level;
  }
  const final = groups[groups.length - 1];
  if (final.frame === lastFull) final.ops.push(0xf1, 0);
  else groups.push({frame: lastFull, ops: [0xf1, 0]});
  return groups;
}

function serialize(groups) {
  const events = [], markers = new Map();
  let last = -1;
  groups.forEach(({frame, ops}, i) => {
    assert(frame > last && ops.length % 2 === 0 && ops.length >= 2 && ops.length <= 126,
      'Unsupported cue group size or order');
    markers.set(frame, 0x20 | ((i % 4) << 3));
    events.push(((ops.length / 2) << 2) | (i % 4), ...ops);
    last = frame;
  });
  if (events.length % 2) events.push(0);
  return {events: Buffer.from(events), markers};
}

function emit(geax, encode) {
  return render(classify(geax), geax, encode);
}

function fromWav(preset, input, encode) {
  assert(preset === 'blaster' || preset === 'thrusters', 'Choose blaster or thrusters');
  return render(preset, readPcm(input), encode);
}

function render(preset, {wav, samples}, encode) {
  const full = Math.floor(samples / 32), tail = samples % 32;
  const quiet = new Uint8Array(full);
  let lastFull = -1, runs = 0;
  for (let i = 0; i < full; i++) {
    let peak = 0;
    for (let k = 0; k < 32; k++) peak = Math.max(peak, Math.abs(wav.readInt16LE(44 + 64 * i + 2 * k)));
    // Reference evidence only bounds this cutoff between 14 and 17.
    if (peak < 16) {
      quiet[i] = 1;
      if (!quiet[i - 1]) runs++;
    } else lastFull = i;
  }
  // Each transition out of a quiet run can start another worker process.
  assert(runs <= 32, 'More than 32 quiet runs in one clip are unsupported');
  const groups = plan(preset, samples, lastFull);
  const {markers, events} = serialize(groups);
  const chunks = [];
  let start, encoded;
  function reset(i) {
    // Reinitialize prediction at the end of each run, preserving future lookahead.
    const suffix = i === 0 ? wav : Buffer.concat([wav.subarray(0, 44), wav.subarray(44 + 64 * i)]);
    suffix.writeUInt32LE(suffix.length - 8, 4);
    suffix.writeUInt32LE(suffix.length - 44, 40);
    encoded = encode(suffix);
    const plain = readSp5(encoded);
    assert(plain.samples === samples - 32 * i && !plain.silences.length && !plain.cues.length,
      'Expected a plain SP5 for the requested PCM audio');
    start = i;
  }
  reset(0);
  const header = Buffer.from(encoded.subarray(0, 52));
  for (let i = 0; i < full;) {
    if (markers.has(i)) chunks.push(Buffer.from([markers.get(i)]));
    if (quiet[i]) {
      let j = i + 1;
      while (j < full && quiet[j] && !markers.has(j) && j - i < 2047) j++;
      const count = (j - i) * 32;
      chunks.push(count < 256 ? Buffer.from([8, count]) : Buffer.from([16, count & 255, count >> 8]));
      i = j;
      continue;
    }
    if (i > 0 && quiet[i - 1]) reset(i);
    const pos = 52 + (i - start) * 21;
    chunks.push(encoded.subarray(pos, pos + 21));
    i++;
  }
  if (tail) {
    if (quiet[full - 1]) reset(full);
    const p = 52 + (full - start) * 21;
    assert(encoded[p] === 0x18 && encoded[p + 1] === tail && p + 23 <= encoded.length,
      'Inconsistent final frame');
    chunks.push(encoded.subarray(p, p + 23));
  }
  let body = Buffer.concat(chunks);
  if (body.length % 2) body = Buffer.concat([body, Buffer.alloc(1)]);
  header.writeUIntLE(body.length + 4, 49, 3);
  const bytes = Buffer.concat([header, body, events]);
  const check = readSp5(bytes);
  assert(check.samples === samples && check.cues.length === groups.length &&
    check.cues.every((cue, i) => cue.sample === groups[i].frame * 32), 'Emitted SP5 failed timing checks');
  return {preset, groups, events, bytes};
}

module.exports = {emit, fromWav};
