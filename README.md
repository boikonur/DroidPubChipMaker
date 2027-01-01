# DroidPub Chip Maker

Give your Droid Depot BB or R/C droid a new startup sound, sleep sound or remote response. You can listen and edit without a programmer.

**[Download for Windows 10 and 11](https://github.com/boikonur/DroidPubChipMaker/releases/download/v0.3.1-alpha.5/DroidPub-Chip-Maker-0.3.1-alpha.5-Windows.zip)** · [Release notes](https://github.com/boikonur/DroidPubChipMaker/releases)

![The Activation event selected in DroidPub, with the assigned clip in the middle and replacement sounds on the right](docs/activation.png)

## Try a sound

1. Right-click the ZIP, choose **Extract All**, then open **DroidPub - Chip Maker.exe**.
2. In **Add sounds**, pick **BB-8** or **R2** and drag in a recording.
3. In **Assign events**, select **Activation** and click **Use** beside your recording. Click **Play activation** to hear it. Save with **Ctrl+S**.

If the app won't open, run **CheckSetup.exe**. It tells you if you need to install the [.NET Framework 4.8 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) or [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download). The audio encoder is included.

## Write a chip

**Flashing erases the chip.** Replace any test tones you don't want. Follow the [3.3 V wiring guide](docs/Programmer.md) for a CH341A and a supported Winbond chip. Install the [WCH SPI driver](https://www.wch-ic.com/downloads/CH341PAR_ZIP.html) if needed. Choose **Detect chip**, then **Save backup** before **Flash & verify**.

This is an alpha release. Writing and verification have been tested in simulation only.

## Contribute

[Report a bug](https://github.com/boikonur/DroidPubChipMaker/issues/new) or [fork the project](https://github.com/boikonur/DroidPubChipMaker/fork) with all branches. Branch from `dev`, [build and test](docs/Build.md), then open a pull request against `dev` describing the change and how you tested it.
