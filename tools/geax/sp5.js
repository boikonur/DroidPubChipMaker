// Timings come from control bytes at audio frame boundaries. Never scan payload bytes.
'use strict';
const assert = require('assert');

function readSp5(bytes) {
  assert(Buffer.isBuffer(bytes) && bytes.length >= 74 && bytes.length <= (16 << 20) &&
    bytes.length % 2 === 0, 'Invalid SP5 length');
  assert(bytes.toString('latin1', 4, 15) === 'GENERALPLUS' && bytes[22] === 33 &&
    bytes.readUInt32LE(26) === 12000 && bytes.readUInt32LE(30) === 42000 && bytes[48] === 2,
    'Expected 12 kHz 5-bit SP5 audio');
  const end = 48 + bytes.readUIntLE(49, 3);
  assert(end >= 52 && end <= bytes.length && end % 2 === 0, 'Invalid SP5 audio boundary');
  const markers = [], silences = [];
  let i = 52, samples = 0, frames = 0;
  while (i < end) {
    const op = bytes[i++];
    if (op & 7) {
      // A regular frame contains one control byte and 160 data bits.
      i += 20;
      samples += 32;
      frames++;
    } else if (op === 0x08 || op === 0x10) {
      const size = op === 0x08 ? 1 : 2;
      assert(i + size <= end, 'Missing silence count');
      const count = bytes.readUIntLE(i, size);
      assert(count > 0 && count % 32 === 0, 'Unsupported silence length');
      silences.push({sample: samples, count});
      samples += count;
      i += size;
    } else if (op === 0x18) {
      assert(i + 21 <= end && bytes[i] >= 1 && bytes[i] < 32, 'Invalid partial frame');
      samples += bytes[i];
      i += 21;
      assert(i < end && bytes[i++] === 0, 'Invalid partial frame trailer');
      assert(end - i <= 1, 'Unexpected data after partial frame');
    } else if (op >= 0x20 && op <= 0x38) {
      assert(op === (0x20 | ((markers.length % 4) << 3)), 'Unexpected marker sequence');
      assert(i < end && (!markers.length || samples > markers[markers.length - 1]),
        'Missing audio between markers');
      markers.push(samples);
    } else assert(op === 0 && i === end, 'Unsupported audio control');
    assert(i <= end, 'Truncated audio frame');
    assert(samples <= 2160000 && markers.length <= 67500, 'Track exceeds three minutes');
  }
  assert(samples > 0 && (!markers.length || markers[markers.length - 1] < samples),
    'Missing audio after marker');
  const cues = [];
  let stopped = false;
  for (let idx = 0; idx < markers.length; idx++) {
    assert(i < bytes.length && !stopped, 'Missing cue group');
    const header = bytes[i++], count = header >> 2;
    assert(count > 0 && (header & 3) === idx % 4 && i + count * 2 <= bytes.length, 'Invalid cue header');
    const ops = [];
    for (let k = 0; k < count; k++) {
      const cmd = bytes[i++], value = bytes[i++];
      if (cmd === 0xf1) {
        assert(k === count - 1 && value === 0, 'Invalid cue terminator');
        stopped = true;
      }
      ops.push([cmd, value]);
    }
    cues.push({sample: markers[idx], seconds: markers[idx] / 12000, ops});
  }
  assert(stopped === (markers.length > 0), 'Unterminated events');
  assert(i === bytes.length || (i + 1 === bytes.length && bytes[i] === 0), 'Unexpected trailing data');
  return {samples, frames, silences, cues};
}

module.exports = {readSp5};
