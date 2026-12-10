<div align="center" markdown="1">

<img src="docs/logo.svg" width="96" alt="WoW Vault logo">

# WoW Vault

## WoW UI and settings backup and restore

**Never lose your keybindings, UI layout or addon settings to a patch, a new game mode or a bad sync.**

A free WoW backup tool: a small Windows tray app that backs up and restores your World of Warcraft UI, settings and addons.

### [⬇ Download the latest version](https://github.com/lawura/WowVault/releases/latest)

Free and open source · Windows 10 and 11 · everything stays on your PC

<img src="docs/screenshot-backups.png" width="800" alt="The WoW Vault window showing a list of backups">

</div>

## What it does

- **One-click backups.** Back up the `WTF` folder (settings, keybindings, macros, addon settings) and/or the `Interface` folder (your addons), as zip files.
- **Every game version.** Retail, Classic, Classic Era, Beta, PTR… Every `_name_` folder in your WoW install is listed. Pick WTF and/or Interface per version.
- **Automatic backups** every day, week or month. If the game is open when one is due, it waits until you close WoW, because the game saves your settings when it exits.
- **Safe restores.** A restore is refused while WoW is running, and your current folders are backed up first (as `before-restore`), so you can always undo it.
- **Disk space check.** A backup or restore is refused if it could fill the drive.
- **Update notices.** Tells you when a new version is out (you download it yourself).
- Lives in the tray and uses about 2 MB of memory while its window is closed.

## Download and install

1. Download `WowVault-<version>.zip` from the [**latest release**](https://github.com/lawura/WowVault/releases/latest).
2. Unzip **everything** into a folder of your own, for example `%LOCALAPPDATA%\Programs\WowVault\`. `WowVault.exe` needs the three Microsoft WebView2 DLLs next to it.
3. Double-click `WowVault.exe`. The window opens and the WoW Vault icon (a gold W with a white V) appears in the tray.
4. Open **Settings** and check:
   - **World of Warcraft install folder**: the folder that holds `_retail_`, `_classic_` and so on (usually detected).
   - **What to back up**: switch on WTF and/or Interface for each game version you play.
   - **Backup folder**: where the zips go. By default this is `WoW Backups` at the root of your game drive, or in Documents if the game is on C:.
   - **Run on startup**, if you want it to start with Windows.

> **"Windows protected your PC"?** The exe isn't code-signed (that costs money every year), so SmartScreen warns about it. Click **More info → Run anyway**. You can check that your download matches the release by comparing its SHA-256 with `SHA256SUMS.txt` on the release page (`Get-FileHash WowVault.exe` in PowerShell), or build the exe yourself from this code (see below).
>
> **Antivirus warning?** Some antivirus programs (Avast/AVG in particular) flag new, unsigned programs by their behaviour rather than by any known threat, for example as `IDP.*` or "suspicious". That's a false positive: all of WoW Vault's code is in this repository. You can add an exception for the WoW Vault folder, or report it to your antivirus as a false positive.

**Requirements:** Windows 10 or 11 (64-bit). The window uses Microsoft Edge WebView2, which comes with Windows 11 and nearly every Windows 10 PC. If it's missing, install the free [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) from Microsoft.

## Using it

- **Left-click** the tray icon to open the window. **Right-click** it for *Back up now* and *Exit*. Closing the window keeps WoW Vault in the tray.
- **Back up now:** type an optional name first (for example *before patch*). Each selected game version gets its own zip:
  `WoW_retail_2026-12-04_20-31-05_WTF_before-patch.zip`
- **Restore:** close the game, then click *Restore* on a backup. It goes back into the folder of the game version it came from.
- **Delete:** use the bin icon, or tick several backups and click *Delete selected*.
- Old backups are never deleted automatically, so clean up now and then, especially if you back up the large Interface folder.
- **Log:** WoW Vault keeps a small log of what it did. *Settings → Log* shows its size, lets you delete it, and cleans out old entries automatically (default: keep 1 month).

### Updating

When a new version is out, a banner appears in the window (and once in the tray). Click **Download** to open the release page, then:

1. Download the new `WowVault-<version>.zip`.
2. Right-click the tray icon and choose **Exit**.
3. Unzip the new files over your current WoW Vault folder, replacing the old ones.
4. Start `WowVault.exe` again. Your settings and backups stay as they were.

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

## Privacy

No accounts, no telemetry. WoW Vault reads and writes only your WoW folders, your backup folder and its own settings and log.

The only connection WoW Vault makes is the optional update check. Once a day it asks GitHub's public API (`api.github.com/repos/lawura/WowVault/releases/latest`) for the latest version number. That request sends nothing about you or your PC beyond what any web request carries (your IP address, and "WowVault/<version>" as the user agent). It never downloads or installs anything by itself. You can switch the check off under *Settings → Check for updates automatically*.

## Where it keeps things

| What | Where |
|---|---|
| Backups | your backup folder, as `WoW_<version>_<date>_<contents>[_name].zip` |
| Settings | registry: `HKEY_CURRENT_USER\Software\WowVault` |
| Run on startup | registry: `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, value `WowVault` |
| Log and WebView2 cache | `%LOCALAPPDATA%\WowVault\` |

**To uninstall:** switch off *Run on startup*, right-click the tray icon and choose **Exit**, then delete the WoW Vault folder and `%LOCALAPPDATA%\WowVault`. Your backups stay where they are.

## Building from source

No Visual Studio needed: `build.ps1` uses the C# compiler that Windows already includes. If you prefer Visual Studio (2022 17.14 or newer), open `WowVault.slnx`; its output goes to `bin\Debug\net48\` or `bin\Release\net48\`. Release zips are made with `build.ps1`.

```powershell
git clone https://github.com/lawura/WowVault.git
cd WowVault
powershell -ExecutionPolicy Bypass -File build.ps1            # -> bin\WowVault.exe + WebView2 DLLs
powershell -ExecutionPolicy Bypass -File build.ps1 -Release   # -> also dist\WowVault-<version>.zip + SHA256SUMS.txt
```

On the first build, `build.ps1` downloads Microsoft's WebView2 SDK (NuGet package `Microsoft.Web.WebView2`, pinned version, checksum verified) into `lib\`, and copies its three DLLs next to the exe. The `ui\` files are embedded in the exe and served to the window from memory; nothing is unpacked at runtime.

| File | What it is |
|---|---|
| `WowVault.cs` | backup engine (zip, restore, disk-space check), settings, log, tray icon, automatic backups |
| `WebWindow.cs` | the window: hosts the HTML UI in WebView2 and handles its commands |
| `Updater.cs` | the daily "is there a newer release?" check |
| `ui/` | the interface: `index.html`, `app.css`, `app.js` |
| `WowVault.manifest` | Windows manifest: runs as a normal user (never asks for admin rights), DPI-aware |
| `build.ps1` | build and release script |
| `WowVault.slnx`, `WowVault.csproj` | Visual Studio solution and project |
| [`docs/SPECIFICATION.md`](docs/SPECIFICATION.md) | what the app must do, how it is built and released, known limitations |

## Licence

[MIT](LICENSE). Use, change and share it freely. The release zip includes the Microsoft WebView2 SDK DLLs, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

WoW Vault is a fan-made tool. It isn't affiliated with or endorsed by Blizzard Entertainment. World of Warcraft is a trademark of Blizzard Entertainment, Inc. WoW Vault doesn't touch the game itself, only the settings and addon folders that you can copy by hand.
