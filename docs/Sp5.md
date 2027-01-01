# Built-in SP5 audio

The Windows app can encode custom recordings with no G+ installation. When a supported G+ encoder is present, the app uses it by default. To try the experimental encoder, select **Flash chip → Advanced → Use the built-in SP5 encoder** with a project open. For a test with no USB hardware, choose **Export BIN**. The app preserves any pre-encoded starter tracks and portable clips.

## Try a single recording

Start with a mono 12 kHz, 16-bit PCM WAV. The editor can prepare one through **Export audio**. Open PowerShell beside `ChipAudio.exe` and provide fresh output paths.

```powershell
.\ChipAudio.exe --builtin ".\sound.wav" ".\test.sp5"
.\ChipAudio.exe --decode ".\test.sp5" ".\preview.wav"
```

Listen to `preview.wav` alongside the source to judge compression. The audio helper refuses to overwrite a file. It accepts up to 180 seconds of audio. A WAV export drops all control commands, so keep the original SP5 for effects. No hardware is needed.

## Observed file layout

These observations apply to the A3400Pro 5-bit variant used by the local examples. Offsets start at zero. Multi-byte integers use little-endian order.

| Offset or record | Meaning |
| --- | --- |
| 0–47 | Fixed Generalplus header identifying mono 12 kHz audio and the 42,000 bit/s frame rate |
| 48 | Block type 2 |
| 49–51 | Three-byte length measured from offset 48, including the block prefix and alignment |
| 52 onward | Audio records. Optional cues follow the declared audio boundary. |
| Low three bits 1–7 | Full frame with one header and 20 payload bytes, representing 32 samples |
| `08`, `10` | Silent sample count in one or two bytes. Decoding resets the two-sample predictor history. |
| `18` | Final sample count from 1 through 31, 20 payload bytes and a zero trailer |
| `20`, `28`, `30`, `38` | Cyclic markers linking the audio frame to a group of accessory commands |

The parser reads only at known record boundaries. An identical byte in compressed data is part of the audio. The audio block and the cue section use even byte lengths. The decoder checks marker order, command counts, the final `F1 00` and padding before writing WAV audio. Portable custom sounds accept only plain audio frames.

## Audio frame model

Isolated PCM pulses at successive sample positions revealed the packing order. Each five-byte group contains eight signed five-bit symbols from −16 to 15. The first header byte selects a predictor in the low three bits and a scale in the high five. The decoder adds the scaled symbol to the predicted sample, wraps to signed 16 bits and advances its state.

For previous samples `a` (most recent) and `b`, shifts are signed arithmetic shifts.

| Mode | Prediction |
| --- | --- |
| 1 | `0` |
| 2 | `a` |
| 3 | `a - (b >> 1)` |
| 4 | `2*a - b` |
| 5 | `a >> 1` |
| 6 | `(a >> 1) - b` |
| 7 | `b >> 1` |

For levels 16–31 the residual equals `symbol * (level - 15) * 128`. For lower levels, the implementation interpolates measured even-symbol values with corrections for integer rounding. Controlled decoder responses across every symbol and header combination provide the calibration.

The built-in encoder tries each predictor and scale. It chooses the nearest representable residual, feeds the reconstructed sample into the next prediction and minimizes total squared error. It avoids wrapping at the signed PCM limits. A short tail and the preceding full frame share a header, so the encoder optimizes them together. For clips shorter than 32 samples, the inferred initial mode 1 and level 0 limit the available amplitude. Use at least one full frame for meaningful audio.

The G+ encoder makes different choices using its own lookahead. Both encoders can represent the same recording with different bytes. The app keeps the corresponding conversion caches separate. Use **Project → Save portable copy** to keep the exact version of a conversion.

## What the tests established

The following results came from the local reference set and generated test data on Windows. The command `.\build.ps1 -Test` runs the offline tests. With the optional reference codec available it also checks the frame decoder against the installed G+ decoder. Source-only builds use generated sounds.

| Check | Result |
| --- | --- |
| Decoder compared with G+ on expanded frames | 4,115,712 sample values matched, including synthetic vectors, encoded outputs and local references |
| Predictor and scale combinations | All 224, with all 32 symbols rotated through sample positions |
| Short inputs and signal extremes | 1,040 cases, including lengths 1–130 and both signed limits |
| SP5 files decoded to WAV | All 54 retained the correct duration, totaling 1,900,087 samples |
| Signal-to-error ratio on 49 plain tracks | Built-in 36.84 dB and reference 34.32 dB over 1,719,861 samples |
| Optional G+ encoding path | All 24 original BB-8 encodes remained byte-identical |
| Rebuilt accessory streams | 343 marker positions and 1,740 cue bytes matched across five local examples with either encoder |

The decoder comparison expands partial frames and silent sections before calling the G+ frame API. This tests the frame mathematics. Container handling is inferred from sample counts, observed files and short-input tests. The signal-to-error measurement compares energy over the full set and cannot establish how each recording sounds on a droid.

The separate GEAX development tools cover two paired fades and one specific alert. With G+ handling the audio, all five example SP5 files matched byte for byte. With the built-in encoder the audio changed while the event bytes and their positions matched. The same examples informed the format analysis. The editor preserves existing lighting tracks and does not create arbitrary lighting curves. Hardware programming and playback of newly encoded sounds still need a live test.
