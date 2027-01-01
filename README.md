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

Match the markings on your board. On the **black MiniProgrammer shown here**, hold the USB plug to the left and choose **one** connection.

- **A · Socket or clip adapter** — Use the left four columns marked **25xx**. Pin 1 is the fourth hole from the left in the top row. Match it to the adapter's pin 1 and the dot on the flash.
- **B · Jumper wires** — Use the lower yellow SPI header. The numbers below the signal names are **flash pins**. Leave **5 V** disconnected.

![Black CH341A with USB left. The 25xx socket uses the left four columns, 4 3 2 1 above 5 6 7 8. The lower header connects CLK to 6, CS to 1, MOSI to 5, MISO to 2, GND to 4 and 3.3 V to 8. Skip 5 V.](docs/ch341a-programmer.svg)

**Flash chip, top view** · For jumper wires, check the [pull-ups on pins 3 and 7](docs/Programmer.md#flash-pin-table) before connecting USB.

![CH341A wiring for an eight-pin W25Q128JV seen from above. Pin 1 goes to CS0, 2 to MISO, 4 to GND, 5 to MOSI, 6 to SCK and 8 to 3.3 V. Pins 3 and 7 each need a pull-up to 3.3 V.](docs/ch341a-wiring.svg)

## Write a chip

1. Plug in the programmer. Install the [WCH SPI driver](https://www.wch-ic.com/downloads/CH341PAR_ZIP.html) if needed.
2. Choose **Detect chip**. Continue only if you see `EF4018` (16 MiB), then **Save backup**.
3. Replace any unwanted test tones. **Flash & verify erases the entire chip.** Wait for **Programmed and verified** before unplugging USB.

This is an alpha release. Writing and verification have been tested in simulation only.

## Contribute

[Report a bug](https://github.com/boikonur/DroidPubChipMaker/issues/new) or [fork the project](https://github.com/boikonur/DroidPubChipMaker/fork) with all branches. Branch from `dev`, [build and test](docs/Build.md), then open a pull request against `dev` describing the change and how you tested it.
