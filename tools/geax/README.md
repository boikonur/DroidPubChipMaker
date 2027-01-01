# Inspect G+ cues and rebuild accessory tracks

These experimental command-line tools read GEAX source channels, show timed SP5 commands and rebuild three observed accessory patterns. They work offline and never access a programmer. They do not update a DroidPub project or a chip.

## Try it without any recordings

Use Node.js 16 or newer. Run commands from the repository root. No npm install is needed.

```powershell
node tools/geax/cli.js test
node tools/geax/cli.js --help
```

The self-tests generate mono PCM, GEAX channels and mock audio frames entirely in memory. They check blaster and thruster fades, one alert, short and long silence runs, partial frames, marker order, event bytes, unsupported curves and damaged inputs. No build, vendor codec or private media is required. Mock audio is only for structural tests.

## Inspect your files

Replace the example paths with your own trusted files. Both commands also work on machines without G+ or ChipAudio.

```powershell
node tools/geax/cli.js inspect media/geax/47.geax
node tools/geax/cli.js inspect media/sp5/47.sp5 --json
```

For GEAX, inspect lists labels, active channels, sample ranges, levels and the recognized preset. The times in these records describe source data. The inferred fade uses the whole recording, including when a blaster record ends early. For SP5, inspect shows exact sample positions, times in milliseconds and hexadecimal commands. Add `--json` to either command for numeric fields, including SP5 cue times in seconds. A structurally readable GEAX can still have an unsupported preset.

## Add cues to your recording

Build the Windows app first. Export a recording from the editor as **12 kHz WAV**. The preset command expects that 44-byte WAV header and mono 16-bit PCM, from 64 samples to three minutes. The built-in encoder can run without G+. No GEAX file is required.

```powershell
node tools/geax/cli.js preset blaster sound.wav my-blaster.sp5
node tools/geax/cli.js preset thrusters sound.wav my-thrusters.sp5
node tools/geax/cli.js inspect my-thrusters.sp5
& '.\dist\DroidPub - Chip Maker\ChipAudio.exe' --decode my-thrusters.sp5 preview.wav
```

Each preset generates synchronized fades across the recording. Thrusters also set the two extra channels. The WAV preview lets you check the audio. The result is a standalone SP5 for inspection, with no change to the editor or chip. New lighting sequences have yet to be verified on a droid. The single alert example does not provide enough information to generate a general alert preset.

## Rebuild one track

Build the Windows app using [the build instructions](../../docs/Build.md) to create `dist/DroidPub - Chip Maker/ChipAudio.exe`. The command below uses that worker to encode the embedded audio and generates the event stream separately in JavaScript. It creates a new file and refuses to replace an existing one.

```powershell
node tools/geax/cli.js encode media/geax/47.geax my-blaster.sp5
node tools/geax/cli.js inspect my-blaster.sp5
```

The worker can use the built-in encoder without a G+ installation. For a byte-for-byte reference comparison, use the supported G+ audio codec. The built-in encoder produces different compressed audio. The tool creates temporary input and output files under its own folder and removes them after encoding.

Supported GEAX files use 12 kHz mono 16-bit PCM, 64 samples to three minutes, 112 channels, and one of the following patterns.

| Pattern | Recognized input |
|---|---|
| Blaster | `u_83_3` and `u_84_3`, matched 255-to-zero fades on channels 3 and 4 |
| Thrusters | `u_83_13` and `u_84_13`, matched full-length fades plus level 96 on channels 19 and 20 |
| Alert | `u_80_4`, only the observed channel 16 geometry and duration |

The tool rejects unsupported layouts, an entirely quiet recording, more than 32 quiet runs or more than 63 commands at a single marker. The audio parser checks structural consistency only. Playback on a droid remains untested.

## Compare against local originals

These checks require private media. No recordings are distributed with the tools. `durations` expects numbered WAV and SP5 files 0 through 53. `verify` expects only the five numbered GEAX and SP5 pairs below. Each command accepts a different media directory in place of `media`, containing the relevant `wav`, `geax` and `sp5` subfolders.

```powershell
node tools/geax/cli.js durations media
node tools/geax/cli.js verify media
```

The default comparison fails on any changed file byte. To check marker positions, durations and all event bytes while allowing different compressed audio, run this in PowerShell.

```powershell
$previous = $env:DROIDPUB_ENCODER
try {
    $env:DROIDPUB_ENCODER = 'builtin'
    node tools/geax/cli.js verify media --events-only
} finally {
    $env:DROIDPUB_ENCODER = $previous
}
```

Both encoders matched all 343 marker positions and all 1,740 event bytes on the five local pairs. The supported G+ codec additionally matched every compressed audio byte. The built-in codec differed on all five audio payloads. The same examples informed the rules, so independent exports are still needed.

| Reference | Preset | PCM samples | Synchronization groups | Event bytes including padding | Complete SP5 bytes |
|---|---|---:|---:|---:|---:|
| 47 | Blaster | 10,313 | 27 | 140 | 7,004 |
| 48 | Blaster | 18,012 | 46 | 238 | 11,978 |
| 49 | Thrusters | 74,352 | 187 | 944 | 49,990 |
| 50 | Thrusters | 31,098 | 79 | 404 | 20,950 |
| 53 | Alert | 46,451 | 4 | 14 | 30,564 |

## What was observed

- GEAX has RIFF/WAVE PCM followed by cue labels, then a gev2 chunk containing gefm, 112 geio channels and gegp. The final gegp in these samples includes the eight-byte header in its reported size.
- SP5 stores a 24-bit little-endian length at offset 49, measured from byte 48. Audio begins at 52 and includes synchronization markers and optional alignment. The event section begins immediately after the declared audio block.
- A full frame consists of 32 samples and takes 21 bytes. All 59,345 full-frame headers in the 54-file duration check have at least one set bit in the low three positions. Step over the entire frame to avoid interpreting arbitrary payload bytes as commands.
- At a frame boundary, `08` (hex) carries a one-byte silent sample count. `10` carries a two-byte little-endian count. `18` carries a partial count followed by 20 compressed bytes and a zero, with padding as needed.
- Marker bytes 20, 28, 30 and 38 (hex) cycle at successive event groups. A marker precedes the audio frame where that cue group takes effect. At the end of the audio, each cue group begins with one byte. Its top six bits are the number of two-byte commands and the low two are the group ordinal modulo four. Advance time by audio samples, never by group ordinal.
- For the four paired fades, frame selection at step i is floor(400 x i / 32), clamped to the last active full frame. Values for channels 3 and 4 match floor(255 x (N - 1 - 400 x i) / (N - 1)), where N is the number of mono PCM samples. That is a nominal 30 updates per second with times quantized to 32-sample frames. Initial commands select mode 3 or 13 and start the stream. Mode 13 additionally sets channels 19 and 20 to 96. F1 00 ends the final group. Pad the event section to even length.
- Clip 48 has silence at samples 17,632-17,663 and 17,728-17,983. Resetting audio compression after each run accounts for the byte differences relative to a plain WAV encoding. The exact silence threshold is unconfirmed. The observed quiet runs peak at 14 and adjacent active frames reach at least 17, so this prototype tests peak below 16.
- Alert 53 is a single empirical pattern. The inferred command times and level have only one example. The blaster pair likewise does not establish a general interpretation of every geio record's start and end fields. The prototype explicitly handles observed preset forms only.

## Next validation

Create independent reference exports for a half-second, one-second and long fade, 15/16/17-peak quiet frames, a changed alert width, and nonmatching left/right channels. Compare reconstructed command groups, audio-frame placement and complete SP5 lengths before considering hardware playback. The prototype must stay experimental for new curves until those checks pass.
