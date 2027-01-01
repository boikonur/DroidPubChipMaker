// All inputs are generated in memory. The mock codec never produces playable audio.
'use strict';
const assert = require('assert').strict;
const {parseGeax, classify} = require('./geax');
const {readSp5} = require('./sp5');
const {emit, fromWav} = require('./events');

function u32(n) {
  const b = Buffer.alloc(4);
  b.writeUInt32LE(n);
  return b;
}

function chunk(tag, ...parts) {
  const body = Buffer.concat(parts);
  return Buffer.concat([Buffer.from(tag), u32(body.length), body, Buffer.alloc(body.length % 2)]);
}

function record(start, end, value, target, from = start, to = end) {
  const fade = target !== undefined;
  return Buffer.concat([
    Buffer.from([fade ? 36 : 34, 0, fade ? 2 : 1, 0]),
    u32(start), u32(end), u32(from), u32(to), u32(4), u32(255), u32(0),
    Buffer.from(fade ? [value, 0, target, 0] : [value, 0])
  ]);
}

function synthetic(preset = 'blaster', samples = 1601) {
  const fmt = chunk('fmt ', Buffer.from('01000100e02e0000c05d000002001000', 'hex'));
  const pcm = Buffer.alloc(samples * 2, Buffer.from([0xe8, 3]));
  const channels = Array.from({length: 112}, () => []);
  const last = samples - 1;
  let labels;
  if (preset === 'alert') {
    labels = ['u_80_4'];
    channels[16] = [record(0, 29496, 9, undefined, 29439, 29496),
      record(0, 29439, 9, undefined, 0, 1), record(1, last, 9)];
  } else {
    const mode = preset === 'thrusters' ? 13 : 3;
    labels = ['u_83_' + mode, 'u_84_' + mode];
    for (const i of [3, 4]) channels[i].push(record(1, last, 255, 0));
    if (mode === 13) for (const i of [19, 20]) channels[i].push(record(0, last, 96));
  }
  const cue = chunk('cue ', u32(labels.length), ...labels.map((_, n) =>
    Buffer.concat([u32(n + 1), u32(0), Buffer.from('data'), Buffer.alloc(12)])));
  const list = chunk('LIST', Buffer.from('adtl'), ...labels.map((s, n) =>
    chunk('labl', u32(n + 1), Buffer.from(s + '\0'))));
  const gev2 = chunk('gev2', chunk('gefm', Buffer.from([0, 2, 112, 0, 0, 0, 0, 0])),
    ...channels.map((records, n) => chunk('geio', Buffer.from([n, 0]), u32(records.length), ...records)),
    Buffer.from('gegp'), u32(12), u32(0));
  return chunk('RIFF', Buffer.from('WAVE'), fmt, chunk('data', pcm), cue, list, gev2);
}

function mockAudio(wav) {
  assert.equal(wav.readUInt32LE(4), wav.length - 8);
  assert.equal(wav.readUInt32LE(40), wav.length - 44);
  const samples = (wav.length - 44) / 2, full = Math.floor(samples / 32), tail = samples % 32;
  const length = 52 + 21 * full + (tail ? 23 : 0);
  const b = Buffer.alloc(length + (length % 2));
  b.write('GENERALPLUS', 4);
  b[22] = 33;
  b.writeUInt32LE(12000, 26);
  b.writeUInt32LE(42000, 30);
  b[48] = 2;
  b.writeUIntLE(b.length - 48, 49, 3);
  for (let i = 0; i < full; i++) {
    const pos = 52 + 21 * i;
    b[pos] = 0xff;
    // These are compressed data, even when they resemble control bytes.
    b.fill(Buffer.from([0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38, 0xf1]), pos + 1, pos + 21);
  }
  if (tail) b.set([0x18, tail], 52 + full * 21);
  return b;
}

function test() {
  const input = synthetic();
  const g = parseGeax(input);
  assert.equal(classify(g), 'blaster');
  assert.equal(g.samples, 1601);
  assert.deepEqual(readSp5(mockAudio(g.wav)), {samples: 1601, frames: 50, silences: [], cues: []});
  const result = emit(g, mockAudio);
  assert.deepEqual(fromWav('blaster', g.wav, mockAudio).bytes, result.bytes);
  assert.throws(() => fromWav('alert', g.wav, mockAudio), /Choose blaster/);
  assert.throws(() => fromWav('blaster', input, mockAudio));
  assert.throws(() => fromWav('blaster', g.wav.subarray(1), mockAudio));
  const stereo = Buffer.from(g.wav);
  stereo[22] = 2;
  assert.throws(() => fromWav('thrusters', stereo, mockAudio), /mono/);
  const parsed = readSp5(result.bytes);
  assert.deepEqual(parsed.cues.map(c => c.sample), [0, 384, 800, 1184, 1568]);
  assert.equal(result.events.toString('hex'),
    '1453035403f00083ff84ff0983bf84bf0a837f847f0b833f843f0c83008400f10000');
  assert.equal(result.bytes.length, 1164);
  assert.equal(parsed.samples, 1601);

  for (const samples of [64, 95, 1600, 1631, 36000]) {
    const thrusters = parseGeax(synthetic('thrusters', samples));
    assert.deepEqual(fromWav('thrusters', thrusters.wav, mockAudio).bytes, emit(thrusters, mockAudio).bytes);
    const sp5 = readSp5(emit(thrusters, mockAudio).bytes);
    assert.equal(sp5.samples, samples);
    assert.deepEqual(sp5.cues[0].ops, [[0x53, 13], [0x54, 13], [0xf0, 0],
      [0x83, 255], [0x84, 255], [0x93, 96], [0x94, 96]]);
    assert.equal(sp5.cues[sp5.cues.length - 1].sample, (Math.floor(samples / 32) - 1) * 32);
  }

  const alert = parseGeax(synthetic('alert', 46451));
  const pulse = readSp5(emit(alert, mockAudio).bytes);
  assert.deepEqual(pulse.cues.map(c => c.sample), [0, 384, 45600, 46400]);
  assert.deepEqual(pulse.cues.map(c => c.ops), [[[0x50, 4], [0xf0, 0]], [[0x90, 4]], [[0x90, 0]], [[0xf1, 0]]]);
  alert.io.get(16)[0].from++;
  assert.throws(() => classify(alert), /alert geometry/);

  const quiet = parseGeax(synthetic());
  for (const [frame, count] of [[2, 1], [4, 8], [49, 1]]) {
    quiet.wav.fill(0, 44 + 64 * frame, 44 + 64 * (frame + count));
  }
  const calls = [];
  const compressed = emit(quiet, wav => {
    calls.push((wav.length - 44) / 2);
    return mockAudio(wav);
  });
  assert.deepEqual(calls, [1601, 1505, 1217, 1]);
  const check = readSp5(compressed.bytes);
  assert.equal(check.samples, 1601);
  assert.deepEqual(check.silences, [{sample: 64, count: 32}, {sample: 128, count: 256},
    {sample: 1568, count: 32}]);
  assert.equal(check.cues[4].sample, 1536);

  for (const offset of [4, 24, 44 + 1601 * 2, input.indexOf('gefm') + 10,
    input.indexOf('geio') + 8, input.indexOf('gegp') + 4]) {
    const bad = Buffer.from(input);
    bad[offset] ^= 1;
    assert.throws(() => parseGeax(bad));
  }
  assert.throws(() => parseGeax(input.subarray(0, input.length - 1)));
  const eventOffset = 48 + result.bytes.readUIntLE(49, 3);
  for (const offset of [4, 22, 26, 48, 49, 52, eventOffset, result.bytes.length - 3,
    result.bytes.length - 2, result.bytes.length - 1]) {
    const bad = Buffer.from(result.bytes);
    // At offset 52, select the wrong marker ordinal. Flipping bit 0 instead
    // would create a valid regular frame with a later marker in this payload.
    bad[offset] ^= offset === 52 ? 8 : 1;
    assert.throws(() => readSp5(bad), 'Invalid SP5 at ' + offset);
  }
  g.io.get(4)[0].end--;
  assert.throws(() => emit(g, mockAudio), /synchronized/);
  const silent = parseGeax(synthetic());
  silent.wav.fill(0, 44);
  assert.throws(() => emit(silent, mockAudio), /active full audio frame/);
  console.log('GEAX self-tests passed. Checked synthetic blaster, thrusters, alert, silence, timing and malformed inputs.');
}

module.exports = test;
