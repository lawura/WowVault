# WoW Vault

A small Windows tray app that backs up and restores your **World of Warcraft** settings and addons, so a game patch, a new game mode or a bad sync can't wipe your keybindings, UI layout and addon settings.

![WoW Vault](docs/screenshot-backups.png)

- **One-click backups.** Back up the `WTF` folder (settings, keybindings, macros, addon settings) and/or the `Interface` folder (your addons), as zip files.
- **Every game version.** Retail, Classic, Classic Era, Beta, PTR… Every `_name_` folder in your WoW install is listed. Pick WTF and/or Interface per version.
- **Automatic backups** every day, week or month. If the game is open when one is due, it waits until you close WoW, because the game saves your settings when it exits.
- **Safe restores.** A restore is refused while WoW is running, and your current folders are backed up first (as `before-restore`), so you can always undo it.
- **Disk space check.** A backup or restore is refused if it could fill the drive.
- Lives in the tray and uses about 2 MB of memory while its window is closed.

Free and open source under the [MIT licence](LICENSE). No accounts, no internet connection, no telemetry. It only reads and writes your WoW folders and your backup folder.

## Download and install

1. Go to [**Releases**](../../releases) and download `WowVault-<version>.zip` from the latest release.
2. Unzip it and put `WowVault.exe` in a folder of your own, for example `%LOCALAPPDATA%\Programs\WowVault\`.
3. Double-click `WowVault.exe`. The window opens and a gold **W** appears in the tray.
4. Open **Settings** and check:
   - **World of Warcraft install folder**: the folder that holds `_retail_`, `_classic_` and so on (usually detected).
   - **What to back up**: switch on WTF and/or Interface for each game version you play.
   - **Backup folder**: where the zips go. By default this is `WoW Backups` at the root of your game drive, or in Documents if the game is on C:.
   - **Run on startup**, if you want it to start with Windows.

> **"Windows protected your PC"?** The exe isn't code-signed (that costs money every year), so SmartScreen warns about it. Click **More info → Run anyway**. You can check that your download matches the release by comparing its SHA-256 with `SHA256SUMS.txt` on the release page (`Get-FileHash WowVault.exe` in PowerShell), or build the exe yourself from this code (see below).

**Requirements:** Windows 10 or 11 (64-bit). The window uses Microsoft Edge WebView2, which comes with Windows 11 and nearly every Windows 10 PC. If it's missing, install the free [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) from Microsoft.

## Using it

- **Left-click** the tray icon to open the window. **Right-click** it for *Back up now* and *Exit*. Closing the window keeps WoW Vault in the tray.
- **Back up now:** type an optional name first (for example *before patch*). Each selected game version gets its own zip:
  `WoW_retail_2026-12-04_20-31-05_WTF_before-patch.zip`
- **Restore:** close the game, then click *Restore* on a backup. It goes back into the folder of the game version it came from.
- **Delete:** use the bin icon, or tick several backups and click *Delete selected*.
- Old backups are never deleted automatically, so clean up now and then, especially if you back up the large Interface folder.

### Settings reset after a restore?

Keybindings, macros and Edit Mode layouts are also stored on Blizzard's servers, and the game may load the server's copy when you log in. To keep your local settings, type these in the game's chat box once (also listed under *Help & About* in the app):

```
/console synchronizeBindings 0
/console synchronizeMacros 0
/console synchronizeSettings 0
/console synchronizeConfig 0
/console synchronizeChatFrames 0
```

Use `1` instead of `0` to turn syncing back on. With syncing off, your settings stay on that PC only.

## Where it keeps things

| What | Where |
|---|---|
| Backups | your backup folder, as `WoW_<version>_<date>_<contents>[_name].zip` |
| Settings | registry: `HKEY_CURRENT_USER\Software\WowVault` |
| Run on startup | registry: `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, value `WowVault` |
| Log, unpacked UI files, WebView2 cache | `%LOCALAPPDATA%\WowVault\` |

**To uninstall:** switch off *Run on startup*, right-click the tray icon and choose **Exit**, then delete the exe and `%LOCALAPPDATA%\WowVault`. Your backups stay where they are.

## Building from source

No Visual Studio needed. Windows already includes the C# compiler that this uses.

```powershell
git clone https://github.com/lawura/WowVault.git
cd WowVault
powershell -ExecutionPolicy Bypass -File build.ps1            # -> WowVault.exe
powershell -ExecutionPolicy Bypass -File build.ps1 -Release   # -> also dist\WowVault-<version>.zip + SHA256SUMS.txt
```

On the first build, `build.ps1` downloads Microsoft's WebView2 SDK (NuGet package `Microsoft.Web.WebView2`, pinned version, checksum verified) into `lib\`. It then embeds those DLLs and the `ui\` files into the exe.

| File | What it is |
|---|---|
| `WowVault.cs` | backup engine (zip, restore, disk-space check), settings, tray icon, automatic backups |
| `WebWindow.cs` | the window: hosts the HTML UI in WebView2 and handles its commands |
| `ui/` | the interface: `index.html`, `app.css`, `app.js` |
| `build.ps1` | build script |

## Licence

[MIT](LICENSE). Use, change and share it freely. The release exe includes the Microsoft WebView2 SDK, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

WoW Vault is a fan-made tool. It isn't affiliated with or endorsed by Blizzard Entertainment. World of Warcraft is a trademark of Blizzard Entertainment, Inc. WoW Vault doesn't touch the game itself, only the settings and addon folders that you can copy by hand.
