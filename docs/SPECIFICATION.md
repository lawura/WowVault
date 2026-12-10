# WoW Vault specification

Describes WoW Vault **2.1.1**: what the app must do, how it is built, and how the project is run. For installing and using it, see the [README](../README.md).

When a change alters behaviour described here, update this file in the same commit.

---

## 1. Purpose and scope

World of Warcraft settings (keybindings, macros, UI layouts, addon settings) can be lost to a patch, a new game mode or a server sync. WoW Vault keeps dated zip copies of them and puts them back.

**In scope**

- Backing up and restoring the `WTF` and `Interface` folders of every installed game version.
- Manual and scheduled backups, listing and deleting them.

**Out of scope, by design**

| Not done | Reason |
|---|---|
| Touching the game's executables, memory or network traffic | The app only copies folders a player could copy by hand |
| Cloud storage, accounts, telemetry | Privacy |
| Downloading or installing its own updates | A self-replacing unsigned exe looks like malware to antivirus programs |
| Deleting old backups automatically | Backups are never removed without the user asking |
| Changing the game's server-sync settings | The app shows the chat commands; the player decides |
| Administrator rights | Not needed |

## 2. Platform

- Windows 10 or 11, 64-bit.
- .NET Framework 4.8 (part of Windows).
- Microsoft Edge WebView2 Runtime, for the window only. Without it the app shows a message, and backups still work from the tray menu.

## 3. Terms

| Term | Meaning |
|---|---|
| Install folder | The World of Warcraft folder that holds the game version folders |
| Game version | A sub-folder named `_name_`, e.g. `_retail_`, `_classic_era_`, `_xptr_` |
| Content | `WTF`, `Interface` or both, chosen per game version |
| Backup | One zip of one game version |
| Safety backup | The `before-restore` backup made automatically before a restore |

## 4. Functional requirements

### 4.1 Process and tray

- **APP-1** Only one copy runs per Windows session. Starting it again opens the running copy's window.
- **APP-2** A normal start shows the tray icon and opens the window.
- **APP-3** A start with `--startup` waits 20 seconds, then shows the tray icon only.
- **APP-4** Left-clicking the tray icon opens the window. Its right-click menu has *Open WoW Vault*, *Back up now* and *Exit*.
- **APP-5** Closing the window leaves the app in the tray. Only *Exit* (or `--exit`) ends it.
- **APP-6** *Exit* during a backup or restore asks for confirmation. `--exit` does not ask.
- **APP-7** The window and its browser engine are released when the window closes.

| Command line | Effect |
|---|---|
| `--startup` | Delayed start, tray only |
| `--exit` | Closes the running copy |
| `--write-icon <path>` | Writes the app icon as an `.ico` file |

### 4.2 Finding the game

- **DET-1** On first run, the install folder is the first of these that contains at least one `_name_` folder:
  1. Battle.net's uninstall entry for World of Warcraft (`InstallLocation`).
  2. Blizzard's `InstallPath` registry value. Private-server clients often overwrite it, which is why it is second.
  3. Common folders on drives C: to G:.

  If none matches, `C:\Program Files (x86)\World of Warcraft` is shown.
- **DET-2** Every `_name_` folder is listed as a game version, Retail first.
- **DET-3** If the user picks a version folder (such as `_retail_`), its parent is used.
- **DET-4** Default selection: WTF of Retail. Without Retail, WTF of every version found.

### 4.3 Backup

- **BAK-1** One zip per selected game version. A selected folder that doesn't exist is left out of the zip and its name; a version with nothing to back up is skipped and reported.
- **BAK-2** Backups are allowed while the game is running. Files that can't be opened are skipped and counted in the result.
- **BAK-3** A zip is written as `*.partial` and renamed when complete, so an unfinished file is never listed.
- **BAK-4** A backup is refused unless the backup drive has the uncompressed size plus 1 GB free. The check is skipped where free space can't be read (network paths).
- **BAK-5** Only one backup or restore runs at a time.
- **BAK-6** The default backup folder is `WoW Backups` at the root of the game's drive, or in Documents if the game is on the system drive.

### 4.4 Automatic backup

- **AUTO-1** On by default, weekly. Choices: daily, weekly, monthly.
- **AUTO-2** Checked at start and then every minute. The first one is due immediately.
- **AUTO-3** While any WoW process is running, a due backup waits, because the game writes settings when it exits.
- **AUTO-4** Automatic backups are named `auto` and announced with a tray notification.
- **AUTO-5** The schedule advances only when every selected version succeeded.
- **AUTO-6** After a failure the app retries hourly, only for the versions that don't have their zip yet. The failure is shown once and logged every time. Changing the folders or the version selection retries at once. This retry state is not kept across a restart of the app.

### 4.5 Restore

- **RST-1** Refused while the game is running. This is checked again after the safety backup.
- **RST-2** Asks for confirmation.
- **RST-3** First makes a safety backup of the folders about to be replaced.
- **RST-4** Needs the unpacked size plus 1 GB free on the game drive.
- **RST-5** Each folder in the zip (`WTF`, `Interface`) is replaced as a whole. The current folder is renamed to `*.wowvault-old`, put back if extraction fails, and deleted once it succeeds.
- **RST-6** Zip entries that would extract outside the game version folder are ignored.
- **RST-7** A backup goes back into the game version named in its file name.

### 4.6 Managing backups

- **MAN-1** The list shows every file in the backup folder that matches the naming rule, newest first, with version, date, contents, name and size.
- **MAN-2** The list can be filtered by game version.
- **MAN-3** Single and multi-select delete, both with confirmation. Only listed backup files can be deleted.
- **MAN-4** A backup can be shown in Explorer, and the backup folder opened.
- **MAN-5** The status header warns when the newest backup is older than 1.5 times the schedule (31 days if automatic backups are off). Free space is highlighted below 5 GB.

### 4.7 Update notices

- **UPD-1** Optional, on by default. First check about a minute after start, then once the last one is 24 hours old.
- **UPD-2** `GET https://api.github.com/repos/lawura/WowVault/releases/latest`. The release tag, with or without a leading `v`, is compared with the app's version.
- **UPD-3** A newer release shows a banner in the window, and one tray notification per version if the window is closed.
- **UPD-4** *Download* opens the release page in the browser. Only `https://github.com/` addresses are opened.
- **UPD-5** This is the app's only network connection.

### 4.8 Log

- **LOG-1** Records starts, backups, restores, deletions, setting changes of note and errors.
- **LOG-2** Settings shows its size, opens it, and deletes it after confirmation.
- **LOG-3** Entries older than the chosen age are removed hourly: never, 1 week, 1 month (default), 3 months, 6 months, 1 year.
- **LOG-4** Above 512 KB the log is deleted and started again, whatever the clean-up setting.

## 5. Data

### 5.1 Backup file name

```
WoW_<version>_<yyyy-MM-dd_HH-mm-ss>_<WTF|Interface|WTF+Interface>[_<name>].zip
```

- Dates use the invariant culture, so they read the same in every region.
- `<name>` is optional, at most 60 characters, with invalid file-name characters replaced by `-`. `auto` and `before-restore` are used by the app.
- Names without `<version>` (from 1.0) are treated as Retail.
- Inside the zip, paths start with `WTF/` or `Interface/`.

The file name is the only record of a backup. There is no index or database, so backups can be copied or moved freely.

### 5.2 Settings: `HKCU\Software\WowVault`

| Value | Content | Default |
|---|---|---|
| `AutoBackup` | 0 or 1 | 1 |
| `Period` | `Daily`, `Weekly`, `Monthly` | `Weekly` |
| `InstallPath` | Install folder | detected |
| `Versions` | e.g. `retail=WTF;classic_era=Both`; unlisted versions are skipped | see DET-4 |
| `BackupPath` | Backup folder | see BAK-6 |
| `LastAuto` | Time of the last automatic backup (.NET ticks) | empty |
| `CheckUpdates` | 0 or 1 | 1 |
| `LastUpdateCheck` | .NET ticks | empty |
| `NotifiedVersion` | Last version announced in the tray | empty |
| `LogDays` | Days to keep log entries, 0 = forever | 30 |

*Run on startup* is the `WowVault` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. It is written only when the user changes the switch.

Settings from 1.x (`WowPath`, `Flavors`, `Content`) are converted on load and removed on the next save.

### 5.3 Other files: `%LOCALAPPDATA%\WowVault\`

`log.txt` and the `WebView2` browser profile. An `app` folder left by 2.0.x is deleted at start.

## 6. Architecture

```
 Tray icon ──> TrayApp (timers, one worker thread per operation)
                 │            │               │
                 │            ├─ Vault ───────┼──> zip files, game folders
                 │            ├─ Settings ────┼──> registry
                 │            └─ Updater ─────┼──> GitHub releases API
                 │
                 └─ WebWindow (WinForms + WebView2) <── JSON ──> ui/ (HTML, CSS, JS)
```

| File | Contents |
|---|---|
| `WowVault.cs` | `Program`, `Log`, `Settings`, `Vault` (backup engine), `TrayApp`, `AppIcon` |
| `WebWindow.cs` | The window, page commands, state sent to the page, folder picker |
| `Updater.cs` | Update check |
| `ui/` | The interface |
| `WowVault.manifest` | Runs as the normal user, DPI-aware |

Other processes reach the running copy through the named events `Local\WowVault.Show` and `Local\WowVault.Exit`; the mutex `Local\WowVault` enforces one copy.

### 6.1 Page and app messages

The app decides; the page only displays and asks. The page gets a complete `state` snapshot rather than partial updates.

| Direction | Messages |
|---|---|
| Page to app (`cmd`) | `ready`, `refresh`, `drag`, `minimize`, `close`, `backup`, `restore`, `delete`, `openFolder`, `showFile`, `openLog`, `browse`, `clearLog`, `checkUpdates`, `openReleases`, `set` |
| App to page (`type`) | `state`, `op` (start, progress, done), `alert`, `toast` |

### 6.2 Security rules

- The UI is embedded in the exe and served from memory at `https://app.wowvault/`. Nothing is unpacked at runtime.
- Navigation away from that host and new windows are blocked.
- Developer tools are off unless the environment variable `WOWVAULT_DEVTOOLS` is `1`.
- Text from file names or release notes is HTML-escaped before display.
- Restore and delete accept only paths that are in the current backup list.

## 7. Quality requirements

- No data loss from a failed operation: partial zips are removed, a failed folder replacement is rolled back.
- The interface stays responsive during backups and shows progress.
- Memory use in the tray stays small (about 2 MB resident with the window closed).
- Destructive actions are confirmed.
- No personal information in the repository or releases.

## 8. Project

### 8.1 Building

| Way | Command | Output | Use |
|---|---|---|---|
| Script | `powershell -ExecutionPolicy Bypass -File build.ps1` | `bin\` | Building without Visual Studio |
| Script | same, with `-Release` | `dist\` zip and `SHA256SUMS.txt` | **Releases** |
| Visual Studio | open `WowVault.slnx` | `bin\<configuration>\net48\` | Development and debugging |

- The code is limited to **C# 5**, because `build.ps1` uses the compiler included in Windows.
- The only dependency is the NuGet package `Microsoft.Web.WebView2`. Its version is set in both `build.ps1` (with a SHA-256) and `WowVault.csproj`; change them together.
- `build.ps1` compiles every `.cs` file in the repository root and embeds every file in `ui\`.

### 8.2 Versioning and release

1. Set the version in `WowVault.cs` (`Program.Version` and the three assembly version attributes) and in `WowVault.manifest`. `build.ps1` refuses to build if they disagree.
2. Update the README and this file.
3. Test (8.3).
4. Run `build.ps1 -Release`.
5. Commit and push.
6. Create a GitHub release tagged `vX.Y.Z` and attach the zip and `SHA256SUMS.txt`. Installed copies find it within a day.

The zip holds `WowVault.exe`, the three WebView2 DLLs, `README.md`, `LICENSE` and `THIRD-PARTY-NOTICES.md`. Releases are not code-signed.

### 8.3 Testing

There are no automated tests. Before a release, check by hand:

- First run with no settings: install and backup folders are detected.
- Backup with the game closed and with it running.
- Restore, then restore the safety backup to undo it.
- Restore is refused while the game runs.
- Single and multi-select delete.
- Close to tray, reopen, start a second copy, exit from the tray.
- Run on startup after signing in again.
- A region that doesn't use `:` as the time separator shows correct dates.

### 8.4 Licence

MIT, "WoW Vault contributors". The WebView2 SDK DLLs are redistributed under Microsoft's BSD-style licence. WoW Vault is a fan-made tool, not affiliated with Blizzard Entertainment.

## 9. Known limitations

| ID | Limitation |
|---|---|
| L1 | Restoring WTF and Interface together is not one transaction: if the second folder fails, the first stays restored. The safety backup covers this. |
| L2 | If the app is killed during a restore, the previous folder remains as `*.wowvault-old`, and the next restore deletes it. The safety backup from the first attempt still has its contents. |
| L3 | A file that is locked during the safety backup is left out of it without a warning. |
| L4 | "Game is running" is judged by process name, so any WoW client counts, including one from another install. |
| L5 | Keybindings, macros and Edit Mode layouts restored locally can be overwritten by the game's server sync. |

## 10. Possible future work

Not committed to.

- A limit on how many automatic backups to keep.
- Handling of server sync as part of a restore.
