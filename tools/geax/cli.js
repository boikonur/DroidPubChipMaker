'use strict';
const fs = require('fs');
const path = require('path');
const {execFileSync} = require('child_process');
const {parseGeax, classify} = require('./geax');
const {readSp5} = require('./sp5');
const {emit, fromWav} = require('./events');

const root = path.resolve(__dirname, '../..');
const worker = path.join(root, 'dist', 'DroidPub - Chip Maker', 'ChipAudio.exe');
const usage = [
  'DroidPub - Chip Maker | Experimental GEAX tools',
  '  node tools/geax/cli.js test',
  '  node tools/geax/cli.js inspect <input.geax|input.sp5> [--json]',
  '  node tools/geax/cli.js encode <input.geax> <new-output.sp5>',
  '  node tools/geax/cli.js preset <blaster|thrusters> <input.wav> <new-output.sp5>',
  '  node tools/geax/cli.js verify [media-directory] [--events-only]',
  '  node tools/geax/cli.js durations [media-directory]',
  '',
  'Only encode, preset and verify call the local ChipAudio worker.',
  'Inputs and existing outputs are preserved. No hardware operations.'
].join('\n');

function read(file) {
  const stat = fs.statSync(file);
  if (!stat.isFile() || stat.size > (16 << 20)) throw new Error('Expected a file of at most 16 MiB');
  return fs.readFileSync(file);
}

function encodeAudio(wav) {
  if (!fs.existsSync(worker)) throw new Error('Build ChipAudio.exe first. See docs/Build.md');
  const dir = fs.mkdtempSync(path.join(__dirname, '.tmp-'));
  const input = path.join(dir, 'source.wav'), output = path.join(dir, 'plain.sp5');
  try {
    fs.writeFileSync(input, wav, {flag: 'wx'});
    execFileSync(worker, [input, output], {windowsHide: true, stdio: 'pipe', timeout: 60000});
    return read(output);
  } finally {
    for (const file of [input, output]) if (fs.existsSync(file)) fs.unlinkSync(file);
    fs.rmdirSync(dir);
  }
}

function inspect(file, json) {
  const ext = path.extname(file).toLowerCase();
  if (ext === '.sp5') {
    const sp5 = readSp5(read(file));
    if (json) return console.log(JSON.stringify(sp5, null, 2));
    console.log(sp5.samples, 'samples at 12 kHz,', sp5.frames, 'full frames,',
      sp5.silences.length, 'silence runs,', sp5.cues.length, 'cue groups');
    for (const run of sp5.silences) console.log('Silence at sample', run.sample, 'for', run.count, 'samples');
    const hex = byte => byte.toString(16).padStart(2, '0').toUpperCase();
    if (sp5.cues.length) console.log('  Sample   Time (ms)   Commands and values (hex)');
    for (const {sample, seconds, ops} of sp5.cues) {
      console.log(String(sample).padStart(8), (seconds * 1000).toFixed(3).padStart(11), ' ',
        ops.map(pair => pair.map(hex).join(' ')).join('  '));
    }
  } else if (ext === '.geax') {
    const g = parseGeax(read(file));
    const data = {samples: g.samples, labels: g.labels, channels: Object.fromEntries(g.io), preset: null};
    try { data.preset = classify(g); }
    catch (error) { data.reason = error.message; }
    if (json) return console.log(JSON.stringify(data, null, 2));
    console.log(g.samples, 'samples at 12 kHz. Preset:', data.preset || 'unsupported (' + data.reason + ')');
    console.log('Labels:', g.labels.join(', '));
    for (const [channel, records] of g.io) {
      for (const r of records) {
        console.log('Channel', channel, 'samples', r.start, 'to', r.end, 'range', r.from, 'to', r.to,
          'level', r.v1 === null ? r.v0 : r.v0 + ' to ' + r.v1);
      }
    }
  } else throw new Error('Inspect expects a .sp5 or .geax file');
}

function encode(input, output, preset) {
  const extension = preset === undefined ? '.geax' : '.wav';
  if (path.extname(input).toLowerCase() !== extension || !/\.sp5$/i.test(output)) {
    throw new Error('Expected a ' + extension + ' input and a new .sp5 output');
  }
  if (fs.existsSync(output)) throw new Error('Output already exists. Choose a new .sp5 path');
  const result = preset === undefined ? emit(parseGeax(read(input)), encodeAudio)
    : fromWav(preset, read(input), encodeAudio);
  fs.writeFileSync(output, result.bytes, {flag: 'wx'});
  console.log('Wrote', output, result.bytes.length, 'bytes,', result.preset, result.groups.length,
    'cue groups. Experimental output, playback unverified.');
}

function verify(media, eventsOnly) {
  let matches = 0, events = 0, timing = 0, eventSize = 0, size = 0;
  const ids = [47, 48, 49, 50, 53];
  for (const id of ids) {
    const g = parseGeax(read(path.join(media, 'geax', id + '.geax')));
    const result = emit(g, encodeAudio);
    // The encoder has no access to the expected cue stream or reference audio.
    const expected = read(path.join(media, 'sp5', id + '.sp5'));
    const parsed = readSp5(expected);
    const actual = readSp5(result.bytes);
    const tail = expected.subarray(48 + expected.readUIntLE(49, 3));
    const sameEvents = tail.equals(result.events);
    const sameTiming = parsed.samples === actual.samples && parsed.cues.length === actual.cues.length &&
      parsed.cues.every((cue, n) => cue.sample === actual.cues[n].sample);
    const sameFile = expected.equals(result.bytes);
    console.log(id, result.preset, g.samples, 'samples,', parsed.cues.length, 'cue times', sameTiming ? 'MATCH' : 'DIFF',
      result.events.length, 'event bytes', sameEvents ? 'MATCH' : 'DIFF',
      result.bytes.length, 'whole bytes', sameFile ? 'MATCH' : 'DIFF');
    if (sameFile) matches++;
    if (sameEvents) events++;
    if (sameTiming) timing++;
    eventSize += tail.length;
    size += expected.length;
  }
  console.log('Events:', events + '/' + ids.length, 'matches across', eventSize, 'reference bytes.');
  console.log('Marker times and durations:', timing + '/' + ids.length, 'matches.');
  console.log('Whole SP5s:', matches + '/' + ids.length, 'matches across', size, 'reference bytes.');
  if (eventsOnly) console.log('Checking event bytes, marker times and duration only. Audio differences are allowed.');
  if (events !== ids.length || timing !== ids.length || (!eventsOnly && matches !== ids.length)) {
    process.exitCode = 1;
  }
}

function durations(media) {
  let samples = 0, frames = 0, groups = 0;
  for (let id = 0; id < 54; id++) {
    const wav = read(path.join(media, 'wav', id + '.wav'));
    const sp5 = readSp5(read(path.join(media, 'sp5', id + '.sp5')));
    if (wav.length < 44 || wav.toString('latin1', 0, 4) !== 'RIFF' ||
        wav.toString('latin1', 8, 12) !== 'WAVE' || wav.readUInt32LE(24) !== 12000 ||
        wav.readUInt16LE(22) !== 1 || wav.readUInt16LE(34) !== 16 ||
        wav.toString('latin1', 36, 40) !== 'data' || wav.readUInt32LE(40) !== 2 * sp5.samples ||
        wav.length < 44 + 2 * sp5.samples) throw new Error('Unexpected WAV or duration mismatch for ' + id);
    samples += sp5.samples;
    frames += sp5.frames;
    groups += sp5.cues.length;
  }
  console.log('All 54 sample counts match.', samples, 'samples,', frames, 'full frames,', groups, 'cue groups.');
}

function main([command, ...args]) {
  if (!command || command === '--help' || command === 'help') return console.log(usage);
  if (command === 'test' && !args.length) return require('./test')();
  if (command === 'inspect' && (args.length === 1 || (args.length === 2 && args[1] === '--json'))) {
    return inspect(args[0], args.length === 2);
  }
  if (command === 'encode' && args.length === 2) return encode(...args);
  if (command === 'preset' && args.length === 3) return encode(args[1], args[2], args[0]);
  const eventsOnly = command === 'verify' && args[args.length - 1] === '--events-only';
  if (eventsOnly) args.pop();
  const media = args[0] || path.join(root, 'media');
  if (command === 'verify' && args.length <= 1) return verify(media, eventsOnly);
  if (command === 'durations' && args.length <= 1) return durations(media);
  throw new Error(usage);
}

try { main(process.argv.slice(2)); }
catch (error) {
  console.error(process.argv[2] === 'test' ? error.stack : 'GEAX: ' + error.message);
  process.exitCode = 1;
}
