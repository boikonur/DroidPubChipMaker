# Build and test on Windows

Use PowerShell 7, Node.js 16 or newer, the x86 .NET Framework 4.8 compiler, and the Microsoft Edge WebView2 Runtime. The Windows host and codec worker are x86 to match the native DLLs. No npm packages or Visual Studio solution are required.

For a source checkout, run this command from the repository root.

```powershell
.\build.ps1 -Test -UiCheck
```

For USB access, launch `dist\DroidPub - Chip Maker\DroidPub - Chip Maker.exe` directly in Windows File Explorer. A restricted workspace can build and run the offline tests while blocking access to the programmer.

The first build downloads the pinned Microsoft.Web.WebView2 SDK from NuGet and checks its SHA-256. For offline development, put the two managed WebView2 DLLs, the x86 loader, `LICENSE.txt` and `NOTICE.txt` from the same package in `vendor`. See the filenames in [build.ps1](../build.ps1). The SDK's license and notices apply to those components.

## What gets tested

- `-Test` checks project validation, quick saves, conflicting edits, and automatic chip preparation using mock dialogs. It also runs the CH341A simulator. The simulator checks a full 16 MiB address space with no physical device. The built-in encoder works on a clean checkout. FFmpeg and G+ reference checks depend on the corresponding optional software and fixtures.
- `-UiCheck` opens the native WebView2 host in test mode. It checks all three steps, the Project menu, bank assignments, undo and redo, trim, omitted recordings, preview switching and the disabled hardware buttons. The test process cannot invoke hardware commands. Look under `.build\ui-*` for the screenshots.

## Package the Windows ZIP

Run `.\distribute.ps1` from the repository root. It builds with generated tones, checks the extracted files and tests the app offline. Find the ZIP in `dist`.

## Bring a starter pack

The simplest way to try custom sounds is **Add sounds → Browse files**. A starter pack is only needed to change which sounds ship with a local build.

Use the folder layout below. Do not mix recordings from different packs. Each `.sp5` takes priority over re-encoding its corresponding WAV. A fresh clone with no pack generates test signals. Changing the pack changes its identifier, so projects from a different pack are rejected.

| Input | Purpose |
| --- | --- |
| `library.json` | Labels, categories and cue descriptions for 54 positions |
| `media/wav/0.wav` through `53.wav` | 12 kHz mono 16-bit PCM, 44-byte WAV headers |
| `media/sp5/0.sp5` through `53.sp5` | Matching SP5 tracks, optional for plain audio. Keep the originals to preserve embedded light cues. |
| `ui/mark.svg` and `DroidPub.ico` | Editor and guide logo, and the icon embedded in the Windows executables. |
| `ui/bb.png` and `ui/rc.png` | Optional body previews. The repository includes vector alternatives. |

## Where to make changes

| File | Responsibility |
| --- | --- |
| [SetupCheck.cs](../SetupCheck.cs) | Standalone checks for Windows, media, converters and WCH components without opening USB |
| [Desktop.cs](../Desktop.cs) | WinForms host, local-only WebView2 page, native file dialogs and final erase confirmation |
| [ui/editor.js](../ui/editor.js) | Bank layout, event selection, drag and drop, playback and undo |
| [ui/desktop.js](../ui/desktop.js) | Project messages, waveform edits, imports and programmer controls |
| [Project.cs](../Project.cs) | Project schema, validation, storage and image assembly |
| [Audio.cs](../Audio.cs) and [Sp5.cs](../Sp5.cs) | FFmpeg import, cache, SP5 files and optional G+ conversion |
| [ManagedSp5.cs](../ManagedSp5.cs) | Experimental built-in audio codec. See [SP5 notes](Sp5.md) and [command-line examples](Audio.md#convert-a-file-from-powershell). |
| [GEAX tools](../tools/geax/README.md) | Developer utilities for inspecting timed accessory cues and testing supported effects |
| [Rom.cs](../Rom.cs) | GP_SPIFI validation, assembly and extraction |
| [Programmer.cs](../Programmer.cs) | CH341A SPI transport, preflight, erase, write and verification |
| [tests](../tests) | CPU-only test suites and reference preparation helpers |

The editor uses a local virtual host. The build does not distribute FFmpeg, Generalplus codecs, WCH drivers or private recordings through Git. Keep these out of pull requests.

## Reusable Windows libraries

Run `./build.ps1 -LibrariesOnly` with the x86 .NET Framework compiler. Both DLLs land in `dist/DroidPub - Chip Maker` without downloading the WebView2 SDK. Compile callers for x86.

- `DroidPub.Sp5.dll` exposes `ChipMaker.Sp5.EncodeBuiltin(short[])` and `DecodeSamples(byte[])` for mono signed 16-bit PCM at 12 kHz. For WAV files use `Encode(input, output, true)` and `Decode(input, output)`.
- `DroidPub.Programmer.dll` contains `ChipMaker.Rom` and `ChipMaker.Programmer`. Use `Programmer.Run("detect", null, Console.WriteLine)` for identification. The WinUSB transport targets CH341A SPI mode with bulk endpoints 02/82. The SPI command framing tests use simulated transfers. Physical operation is unverified.
