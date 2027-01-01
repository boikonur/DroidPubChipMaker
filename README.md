# DroidPub Chip Maker

Give your Droid Depot BB or R/C droid a new startup sound, sleep sound or remote response. You can listen and edit without a programmer.

**[Download for Windows 10 and 11](https://github.com/boikonur/DroidPubChipMaker/releases/download/v0.3.1-alpha.5/DroidPub-Chip-Maker-0.3.1-alpha.5-Windows.zip)** · [Release notes](https://github.com/boikonur/DroidPubChipMaker/releases)

![The Activation event selected in DroidPub, with the assigned clip in the middle and replacement sounds on the right](docs/activation.png)

## Try a sound

1. Right-click the ZIP, choose **Extract All**, then open **DroidPub - Chip Maker.exe**.
2. In **Add sounds**, pick **BB-8** or **R2** and drag in a recording.
3. In **Assign events**, select **Activation** and click **Use** beside your recording. Click **Play activation** to hear it. Save with **Ctrl+S**.

If the app won't open, run **CheckSetup.exe**. It tells you if you need to install the [.NET Framework 4.8 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) or [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download). The audio encoder is included.

## Connect the CH341A

Unplug USB and remove the personality chip from the droid. Use **3.3 V for both power and SPI signals**. Some black CH341A boards send 5 V signals even with 3.3 V at the power pin. If you cannot confirm both voltages, stop.

With the **USB plug on the left**, use the lower yellow row on the black CH341A shown here. Leave the socket empty. Match the signal names to your board's labels before wiring.

![CH341A to W25Q128JV, top view. Follow CLK to pin 6, CS to 1, MOSI to 5, MISO to 2, GND to 4 and 3.3 V to 8. Leave 5 V open. Pins 3 and 7 each need a pull-up to 3.3 V.](docs/ch341a-wiring.svg)

The dot marks **pin 1** at the top right of the flash. Only the red dots join wires. [Check the pull-ups on pins 3 and 7](docs/Programmer.md#flash-pin-table) before connecting USB.

**Using a clip or socket adapter?** Follow the [25xx socket photo](docs/ch341a-programmer.svg) instead of the jumper wires.

## Write a chip

1. Plug in the programmer. Install the [WCH SPI driver](https://www.wch-ic.com/downloads/CH341PAR_ZIP.html) if needed.
2. Choose **Detect chip**. Continue only if you see `EF4018` (16 MiB), then **Save backup**.
3. Replace any unwanted test tones. **Flash & verify erases the entire chip.** Wait for **Programmed and verified** before unplugging USB.

This is an alpha release. Writing and verification have been tested in simulation only.

## Contribute

[Report a bug](https://github.com/boikonur/DroidPubChipMaker/issues/new) or [fork the project](https://github.com/boikonur/DroidPubChipMaker/fork) with all branches. Branch from `dev`, [build and test](docs/Build.md), then open a pull request against `dev` describing the change and how you tested it.
