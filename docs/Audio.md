# 1. Add sounds

1. Under **Sound profile**, keep **BB-8** (24 sounds) or select **R2** (23 sounds). Each profile assigns sounds to events. The preview buttons only change which droid body you see. The Windows ZIP uses test tones. Replace any tones you do not want on the chip.
2. Select **Browse files** to pick recordings, use **Choose folder** for a collection or drop audio files into the app. Listen to a clip. **Edit clip** lets you trim a copy, adjust the gain and fade the edges.
3. Go to [Assign events](Banks.md) and choose when the droid should play each new recording. Adding a clip to **My sounds** alone leaves it unused.

**Project → Save** stores your imported recordings in the editable project. The app converts assigned sounds automatically when you [flash the chip](Programmer.md). You can skip all exports.

Keep each recording within **3 minutes and 64 MB**. WebView2 can import supported formats without FFmpeg. Try a WAV first. For broader support, put a trusted `ffmpeg.exe` under `tools` beside the app or on Windows `PATH`. Restart the editor and use **Browse files** for WAV, MP3, FLAC, M4A, AAC, Opus or OGG. Drag and drop and **Choose folder** use WebView2.

## Take your project to another PC

**Project → Save portable copy** embeds SP5 versions of all custom clips, even unused ones. Use it to keep the exact conversions when moving between PCs with different encoders. Extract the **same ZIP** on the second PC so the starter sounds match, then open the portable `.dchip`. The app converts new or edited recordings automatically. See [Windows setup](Dependencies.md) for details.

## Optional exports

Use **Export audio** for one sound or **Export BIN** under **Advanced** for the whole chip.

| Output | What it contains | When to use it |
| --- | --- | --- |
| **12 kHz WAV** | One uncompressed mono, 16-bit PCM recording at 12,000 samples per second | Listen, edit or reuse the audio |
| **Generalplus SP5** | One A3400Pro 5-bit track with a Generalplus header, encoded at 12 kHz | Save a converted track or retain the cues of an original effect |
| **BIN** | The finished chip image with sound banks, encoded audio and any preserved cues | Keep a copy to program another chip later |

**Keep the original effect assigned to retain its light cues.** Edited copies, replacement recordings and WAV exports carry audio only. Assigning a recording to an accessory slot does not create light cues. The editor previews sound only. Accessory behavior depends on the droid hardware.

## Which encoder runs?

Both ZIPs include converted starter tracks and a built-in SP5 encoder. The editor reuses starter tracks and conversions embedded in portable projects. For new conversions it first looks for the tested `Algorithms\A34Pro.dll` version 4.0.1.1 in a standard installation of **G+ Gadget 1.2.0** or **G+Eventor 2.3.2**. You can leave both programs closed. If the supported encoder is absent, Chip Maker uses the experimental built-in encoder automatically.

The encoders can produce different bytes from the same recording, so each has a separate cache. On a PC with G+, open **Flash chip → Advanced** with the current project selected. Check **Use the built-in SP5 encoder** for this session. Uncheck it to return to G+. You can change this setting without connecting a chip. Use **Export audio** to test a recording or **Export BIN** to prepare a whole project.

To start with the built-in encoder from PowerShell, run these commands from the app folder. The setting applies to this PowerShell session and programs launched from it.

```powershell
$env:DROIDPUB_ENCODER = 'builtin'
& '.\DroidPub - Chip Maker.exe'
```

See the [SP5 format and validation notes](Sp5.md) for test results and limitations. The [GEAX developer tools](../tools/geax/README.md) cover a limited set of accessory effects separately.

## Convert a file from PowerShell

Open PowerShell in the folder containing `ChipAudio.exe`. To encode a recording, supply a 12 kHz mono 16-bit PCM WAV. For other source formats, first use **Export audio** then **12 kHz WAV** in the editor. Each command needs a new output filename in an existing folder.

```powershell
# Use the default encoder.
.\ChipAudio.exe ".\My sound.wav" ".\My sound.sp5"

# Use the built-in encoder for this recording.
.\ChipAudio.exe --builtin ".\My sound.wav" ".\Built-in.sp5"

# Decode an SP5 track to WAV. A WAV export omits accessory cues.
.\ChipAudio.exe --decode ".\Built-in.sp5" ".\Preview.wav"
$LASTEXITCODE
```

Open `Preview.wav` in your audio player to hear the result. SP5 compression is lossy, so keep the original WAV for editing. The decoder accepts 12 kHz five-bit SP5 audio up to three minutes long, including the observed silence and accessory records. WAV output contains audio only. Keep the original SP5 if you need the light cues. The helper refuses to overwrite an existing file and returns `0` on success or `1` with an error message.
