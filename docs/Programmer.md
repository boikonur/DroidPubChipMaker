# 3. Flash chip

After [adding sounds](Audio.md) and [assigning events](Banks.md), choose **Flash chip**. Select the affiliation and whether to include blaster and thruster tracks. The app prepares the chip data from the current project automatically. If a custom clip is left out, select **Review custom sounds** to assign it in step 2. A disabled accessory can also leave out an assigned clip.

## Before connecting

Use **Project → Check setup** to check the [Windows software and WCH driver](Dependencies.md) without accessing USB. Only **Detect chip** confirms that the app can reach the chip.

- Launch **DroidPub - Chip Maker.exe** directly in Windows File Explorer. A restricted workspace can block USB access.
- Use one CH341A in SPI mode with a Winbond W25Q128-family chip that reports `EF4018` (16 MiB). The app uses CS0 and accepts only this ID.
- With USB disconnected, check pin 1 against the socket or adapter marking. Confirm **3.3 V power and signal levels** for the chip. The app cannot measure or set voltage. Keep the chip disconnected from any other power source.
- Connect USB and close other programmer apps. Use the existing WCH parallel/SPI driver with the 32-bit `CH341DLL.DLL` or an existing WinUSB binding (experimental). WinUSB has only been tested in simulation. Keep a working driver in place.

## Write your project

1. Click **Detect chip**. Look for `EF4018` and 16 MiB. Detect again if you change chips or encounter an error.
2. If you want a copy of the old contents, click **Save backup** and choose a new filename. Backups are optional. A raw backup may contain data this app cannot reopen.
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

The Windows app detected a real Winbond EF4018 twice when opened directly from Windows. The [SPI simulator](../tests/ProgrammerTests.cs) passed 35 checks covering programming, backup, readback and error handling. A live erase, write, full-chip verification and droid playback are still untested.
