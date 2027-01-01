# DroidPub - Chip Maker · Windows setup

Extract the entire ZIP into its own folder. Open **CheckSetup.exe** to check this PC or choose **Project → Check setup** in the editor. This check runs locally and leaves the USB programmer and chip untouched. Use **Detect chip** in step 3 to check the connection.

## Dependency matrix

Every editor task uses Windows 10 or 11, .NET Framework 4.8 and the Microsoft Edge WebView2 Runtime. A dash means you can skip that component.

| Feature | FFmpeg | G+ encoder | CH341A + driver |
| --- | --- | --- | --- |
| Listen, edit and save | — | — | — |
| Import supported audio | Optional | — | — |
| Build with starter or portable tracks | — | — | — |
| Encode a new or edited clip | — | Optional | — |
| Detect a chip or save a backup | — | — | Required |
| Flash or verify a finished BIN | — | — | Required |
| Flash a project with unconverted audio | — | Optional | Required |

## What do I need?

| What you want to do | What you need |
| --- | --- |
| Open the editor, play sounds and save projects | Windows 10 or 11, .NET Framework 4.8 and Microsoft Edge WebView2 Runtime. Keep the ZIP's DLLs, `ui` and `media` beside the app. |
| Import or trim a recording | WebView2 handles supported formats. For other files, use **Browse files** with optional FFmpeg. |
| Prepare a chip from the included sounds | The Windows ZIP already contains the converted starter tracks. No G+ installation is needed. |
| Use an existing portable project | Open the portable project with its embedded custom tracks in a copy of the app with the **same starter pack**. No G+ installation is needed to reuse those tracks. |
| Convert a new or edited sound for a chip | Keep `ChipAudio.exe` beside the editor. It uses a supported G+ encoder when available and the experimental built-in SP5 encoder otherwise. |
| Detect, back up, verify or write a chip | A CH341A in SPI mode with either WinUSB (experimental) or the WCH parallel/SPI driver and 32-bit `CH341DLL.DLL`. Use a 16 MiB Winbond chip with ID `EF4018`. |
| Program a ready-made BIN | The editor and programmer requirements above. A supported BIN contains all the encoded tracks. |

**Before connecting USB**, check pin 1, 3.3 V power and 3.3 V signal levels. Disconnect other power sources from the chip. Software cannot confirm the voltage. Close other programmer apps. Launch **DroidPub - Chip Maker.exe** directly from Windows File Explorer for USB access.

## Moving a project to another PC

1. On the first PC, choose **Project → Save portable copy**. This includes converted SP5 audio for every custom recording, even unused ones. It preserves those exact bytes if the other PC uses a different encoder.
2. On the other PC, extract the same ZIP to match the starter pack. Open the portable `.dchip` through **Project → Open**. You can rearrange the sounds and flash them without converting them again.
3. New recordings and edits need encoding when you prepare them for the chip. To carry only the finished result, use **Advanced → Export BIN**. Open it with **Open BIN** on the other PC. Keep the project for future edits.

Portable copies contain your recordings. The starter pack stays in the app folder. Keep the original ZIP for older projects because even a change in how the test tones are encoded can change the pack ID.

## If a check reports a missing component

- **WebView2 or .NET** — Install the Microsoft Edge WebView2 Runtime or .NET Framework 4.8 as indicated, then reopen the app.
- **FFmpeg** — Try importing a WAV first. For more formats, download a [Windows build of FFmpeg](https://ffmpeg.org/download.html#build-windows) and put `ffmpeg.exe` in the app's `tools` folder or on Windows `PATH`. Restart the editor and use **Browse files**. Drag and drop and **Choose folder** use WebView2.
- **G+ encoder** — No installation is needed for built-in conversion. To reproduce an existing G+ workflow, use G+ Gadget 1.2.0 or G+Eventor 2.3.2 in its standard location with the tested 32-bit `Algorithms\A34Pro.dll` version 4.0.1.1. You can leave the G+ program closed.
- **USB** - Connect a single CH341A. The app detects an existing WinUSB binding (experimental, USB ID 1A86:5512) or uses the WCH parallel/SPI driver with its 32-bit DLL. It never switches drivers. If neither driver is available, you can still build a BIN and save it for another PC.
