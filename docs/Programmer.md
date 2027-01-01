# 3. Flash chip

After [adding sounds](Audio.md) and [assigning events](Banks.md), choose **Flash chip**. Select the affiliation and whether to include blaster and thruster tracks. The app prepares the chip data from the current project automatically. If a custom clip is left out, select **Review custom sounds** to assign it in step 2. A disabled accessory can also leave out an assigned clip.

## Before connecting

Use **Project → Check setup** to check the [Windows software and WCH driver](Dependencies.md) without accessing USB. Only **Detect chip** confirms that the app can reach the chip.

- Launch **DroidPub - Chip Maker.exe** directly in Windows File Explorer. A restricted workspace can block USB access.
- Use one CH341A in SPI mode with a Winbond W25Q128-family chip that reports `EF4018` (16 MiB). The app uses CS0 and accepts only this ID.

## Connect the flash chip

These diagrams show the **eight-pin, 3.3 V Winbond W25Q128JV**. Pin numbers refer to the legs on the flash itself. The 16-pin package and the contacts on the personality card have different layouts.

1. Remove the card from the droid. Disconnect USB and any other power before attaching or moving the chip.
2. Check the programmer's specifications for **3.3 V on VCC and the SPI signals**. Some CH341A boards still send 5 V signals with a 3.3 V supply. If you can't confirm both voltages, stop. The app cannot measure or change them.

### Programmer side

This photo shows one **black CH341A MiniProgrammer** with the USB plug on the left. Check the labels on the underside of your board. If they differ, follow your board's markings and match the signal names in the [flash pin table](#flash-pin-table).

![Top of the black CH341A with its 25xx socket numbered and the lower yellow SPI header mapped to flash pins. The two options are described below.](ch341a-programmer.svg)

**A · Socket or clip adapter** — Raise the lever. Use the four columns closest to USB, marked **25xx**. From left to right, the top row is **4 3 2 1** and the bottom row is **5 6 7 8**. Position the adapter's pin 1 in the fourth hole of the top row, then lower the lever. If using a clip, match its pin 1 to the dot on the flash. Leave the 24xx half empty.

**B · Jumper wires** — Leave the socket empty. Use the lower yellow row in the photo. The upper row is for the mode jumper and serial connections. The numbers below refer to the **flash chip**.

| Lower header, left to right | CLK | CS | MOSI | MISO | GND | 3.3 V | 5 V |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Flash pin | 6 | 1 | 5 | 2 | 4 | 8 | **Leave open** |

The pictured board has a typo. **MIOS** on the underside means **MISO** (data from the flash). Check the pull-ups on flash pins 3 and 7 below. **Never connect the 5 V pin.**

[Top photo](https://commons.wikimedia.org/wiki/File:CH341A_USB_top_view.jpg) and [underside labels](https://commons.wikimedia.org/wiki/File:CH341A_USB_bottom_view.jpg) by RAIL P (RAIL.PHOTOGRAPHY) / [CC0](https://creativecommons.org/publicdomain/zero/1.0/) / Wikimedia Commons. Pin markings added for this guide.

### Flash pin table

![Top view of the flash with pin 1 at the upper left. The table below lists all eight connections.](ch341a-wiring.svg)

| Flash pin | Flash label | CH341A connection |
| --- | --- | --- |
| 1 | /CS | CS0 (chip select) |
| 2 | DO / IO1 | MISO (data from the flash) |
| 3 | /WP / IO2 | Pull up to 3.3 V |
| 4 | GND | GND (common ground) |
| 5 | DI / IO0 | MOSI (data to the flash) |
| 6 | CLK | SCK or SCLK (clock) |
| 7 | /HOLD or /RESET / IO3 | Pull up to 3.3 V |
| 8 | VCC | 3.3 V supply |

**Pins 3 and 7** must both stay high for standard SPI. Check the adapter schematic for a path from each pin to 3.3 V. If the adapter already holds both high, no extra wires are needed. For a loose chip without pull-ups, use one 4.7 kΩ resistor from pin 3 to 3.3 V and a separate one from pin 7 to 3.3 V. Place a 100 nF ceramic capacitor close to the chip between pins 8 and 4.

Check the [Winbond datasheet, section 3](https://mm.digikey.com/Volume0/opasdata/d220001/medias/docus/7159/W25Q128JV.pdf) for the pin layout and [Libreboot's SPI guide](https://libreboot.org/docs/install/spi.html) for CH341A voltage and pull-up details.

Once the wiring is secure, connect USB and close other programmer apps. Keep a working driver in place. The app supports the WCH parallel/SPI driver with the 32-bit `CH341DLL.DLL` or an existing WinUSB binding (experimental, tested in simulation only).

## Write your project

1. Click **Detect chip**. Look for `EF4018` and 16 MiB. Detect again if you change chips or encounter an error.
2. Click **Save backup** and choose a new filename before erasing the original. A raw backup may contain data this app cannot reopen.
3. Choose **Flash & verify**. Check the source, track count and affiliation in the confirmation window. **Choosing Yes erases the entire chip.** There is no automatic backup.
4. Keep USB connected and the PC awake. Wait for **Programmed and verified**. Disconnect USB before removing the chip.

**Verify only** compares the current project with the chip without writing. Use it when you expect the sounds and settings to match. A mismatch is normal if the chip still has another project on it. Verification covers all 16,777,216 bytes, including erased space after the audio data.

## Advanced BIN files

A BIN is a ready-to-write copy of a chip image. The normal workflow handles this step for you.

- **Export BIN** saves the current project as a finished image without touching the chip. Keep a `.dchip` project if you want to edit the assignments later.
- **Open BIN** selects a file for verification or flashing. Confirm the filename before choosing **Flash BIN & verify**. The app accepts supported `GP_SPIFI` files and full 16 MiB images with erased bytes (`FF`) after the sound data.
- **Use current project** switches the source back to your sounds and events.

## If something goes wrong

| Message or symptom | What to do |
| --- | --- |
| Cannot open CH341A | Close other programmer apps. Connect only one adapter. Start Chip Maker directly in Windows File Explorer and retry **Detect chip**. Check that the WCH parallel/SPI driver is running. |
| Missing DLL or function | Check the WCH installation. The app looks in the Windows `SysWOW64` folder on 64-bit systems and `System32` on 32-bit systems. For a trusted alternate installation, set `CHIPMAKER_WCH_DLL` to the full local path of its x86 `CH341DLL.DLL` and restart the app. |
| `FFFFFF`, `000000` or unstable reads | Disconnect USB before checking alignment, contact and voltage. A different stable ID means the chip is unsupported. |
| Busy or timed out | Leave power connected and give the operation time to finish. Try **Detect chip** again before reconnecting or moving the chip. |
| Write protection | Flash stops. The app leaves protection settings unchanged. Use a compatible writable chip. |
| Invalid or changed BIN | Rebuild or reselect the intended file. Blank, damaged or unsupported backups cannot be flashed here. |
| Flash incomplete or verification failed | The chip may be blank or partially written. Note the first mismatch address if shown. Once the chip is idle, check the connection, detect again and verify against the intended project or BIN. If the mismatch persists with stable reads, flash a known-good BIN and wait for successful readback before using the chip. |

## What has been tested

The Windows app detected a real Winbond EF4018 twice when opened directly from Windows. The [SPI simulator](../tests/ProgrammerTests.cs) passed 38 checks covering programming, backup, readback and error handling. A live erase, write, full-chip verification and droid playback are still untested.
