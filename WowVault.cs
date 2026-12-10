// WoW Vault - tray app that backs up and restores World of Warcraft WTF / Interface folders.
// Build with build.ps1. Command line: --startup (delayed start, tray only), --exit (close the running copy),
// --write-icon <path> (write the app icon as .ico)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// File properties shown in Explorer (keep the version in step with Program.Version; build.ps1 checks it)
[assembly: System.Reflection.AssemblyTitle("WoW Vault")]
[assembly: System.Reflection.AssemblyDescription("Backs up and restores World of Warcraft settings and addons")]
[assembly: System.Reflection.AssemblyProduct("WoW Vault")]
[assembly: System.Reflection.AssemblyCompany("WoW Vault contributors")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 WoW Vault contributors. MIT licence.")]
[assembly: System.Reflection.AssemblyVersion("2.1.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.1.1.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("2.1.1")]

namespace WowVault
{
    static class Program
    {
        public const string AppName = "WoW Vault";
        public const string Id = "WowVault";
        public const string Version = "2.1.1";

        // Versions up to 2.0.x unpacked their files to %LOCALAPPDATA%\WowVault\app; no longer needed
        static void RemoveOldUnpackedFiles()
        {
            try
            {
                string dir = Path.Combine(Log.Dir, "app");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--write-icon") { AppIcon.WriteIco(args[1]); return; }
            if (args.Length >= 1 && args[0] == "--exit") { Signal("Exit"); return; }

            bool created;
            Mutex mutex;
            try { mutex = new Mutex(true, "Local\\" + Id, out created); }
            catch (UnauthorizedAccessException) { return; }
            if (!created) { Signal("Show"); return; }
            try
            {
                Application.EnableVisualStyles(); // DPI awareness comes from WowVault.manifest
                Application.SetCompatibleTextRenderingDefault(false);
                Log.Write("Started v" + Version + (args.Contains("--startup") ? " (startup)" : ""));
                RemoveOldUnpackedFiles();
                Application.Run(new TrayApp(args.Contains("--startup")));
            }
            finally { mutex.ReleaseMutex(); mutex.Dispose(); }
        }

        static void Signal(string name)
        {
            try
            {
                EventWaitHandle h;
                if (EventWaitHandle.TryOpenExisting("Local\\" + Id + "." + name, out h)) { h.Set(); h.Dispose(); }
            }
            catch { }
        }
    }

    static class Log
    {
        static readonly object Lock = new object();
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Id); }
        }
        public static string FilePath
        {
            get { return Path.Combine(Dir, "log.txt"); }
        }

        const string Stamp = "yyyy-MM-dd HH:mm:ss";

        public static void Write(string msg)
        {
            try
            {
                lock (Lock)
                {
                    Directory.CreateDirectory(Dir);
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 512 * 1024) File.Delete(FilePath); // hard cap, whatever the clean-up setting
                    File.AppendAllText(FilePath, DateTime.Now.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + "  " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        public static long Size()
        {
            try { var fi = new FileInfo(FilePath); return fi.Exists ? fi.Length : 0; } catch { return 0; }
        }

        public static void Clear()
        {
            lock (Lock)
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            Write("Log cleared");
        }

        // Removes entries older than the given number of days (0 = keep everything).
        // Lines without a timestamp stay with the entry they belong to.
        public static void Trim(int days)
        {
            if (days <= 0) return;
            try
            {
                int removed = 0;
                lock (Lock)
                {
                    if (!File.Exists(FilePath)) return;
                    DateTime cutoff = DateTime.Now.AddDays(-days);
                    var keep = new List<string>();
                    bool keeping = true;
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        DateTime t;
                        if (line.Length >= Stamp.Length &&
                            DateTime.TryParseExact(line.Substring(0, Stamp.Length), Stamp, System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.None, out t))
                            keeping = t >= cutoff;
                        if (keeping) keep.Add(line); else removed++;
                    }
                    if (removed > 0) File.WriteAllLines(FilePath, keep);
                }
                if (removed > 0) Write("Log clean-up: removed " + removed + " line(s) older than " + days + " days");
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- settings

    enum Content { WTF, Interface, Both }
    enum Period { Daily, Weekly, Monthly }

    class Settings
    {
        const string Key = @"Software\WowVault";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public bool AutoBackup = true;
        public Period Period = Period.Weekly;
        public string InstallPath;    // e.g. D:\World of Warcraft (holds _retail_, _classic_, ...)
        // what to back up per game version, e.g. retail -> WTF, classic_era -> Both; versions not listed are skipped
        public Dictionary<string, Content> Versions = new Dictionary<string, Content>(StringComparer.OrdinalIgnoreCase);
        public string BackupPath;

        public Settings()
        {
            InstallPath = DefaultInstallPath();
            BackupPath = DefaultBackupPath(InstallPath);
            DefaultVersions(null);
        }

        // WTF of the given version, else Retail, else every version found
        public void DefaultVersions(string prefer)
        {
            List<string> found = Vault.FindFlavors(InstallPath);
            Versions.Clear();
            if (prefer != null && found.Contains(prefer)) Versions[prefer] = Content.WTF;
            else if (found.Contains("retail")) Versions["retail"] = Content.WTF;
            else foreach (string f in found) Versions[f] = Content.WTF;
        }

        // "retail=WTF;classic_era=Both"
        static Dictionary<string, Content> ParseVersions(string text)
        {
            var d = new Dictionary<string, Content>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = part.Split('=');
                Content c;
                if (kv.Length == 2 && kv[0].Trim().Length > 0 && Enum.TryParse(kv[1].Trim(), out c)) d[kv[0].Trim()] = c;
            }
            return d;
        }

        // D:\World of Warcraft\_retail_ -> D:\World of Warcraft
        public static string InstallFromVersionFolder(string path, out string flavor)
        {
            flavor = null;
            path = path.TrimEnd('\\');
            Match m = Regex.Match(Path.GetFileName(path) ?? "", "^_(.+)_$");
            if (!m.Success) return path;
            flavor = m.Groups[1].Value;
            return Path.GetDirectoryName(path);
        }

        // "WoW Backups" at the root of the game's drive, or in Documents when the game is on the system drive
        static string DefaultBackupPath(string wowPath)
        {
            try
            {
                string root = Path.GetPathRoot(wowPath);
                string sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                if (!string.IsNullOrEmpty(root) && Directory.Exists(root) &&
                    !root.Equals(sys, StringComparison.OrdinalIgnoreCase))
                    return Path.Combine(root, "WoW Backups");
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WoW Backups");
        }
        public DateTime LastAuto = DateTime.MinValue;
        public bool CheckUpdates = true;
        public DateTime LastUpdateCheck = DateTime.MinValue;
        public string NotifiedVersion = "";   // last version announced in a tray balloon (once per version)
        public int LogDays = 30;              // log entries older than this are removed; 0 = keep

        // Finds the Battle.net install (the folder holding _retail_, _classic_, ...). Candidates in order:
        //  1. Battle.net's uninstall entry "World of Warcraft" (InstallLocation) - the most reliable;
        //  2. HKLM\...\Blizzard Entertainment\World of Warcraft\InstallPath - private-server clients
        //     (e.g. 3.3.5a) often overwrite this one, so it only counts if it holds version folders;
        //  3. common install folders.
        // The first candidate that contains at least one _name_ folder wins.
        static string DefaultInstallPath()
        {
            var candidates = new List<string>();
            foreach (string key in new[] {
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\World of Warcraft",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\World of Warcraft" })
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(key))
                        if (k != null) candidates.Add(k.GetValue("InstallLocation") as string);
                }
                catch { }
            }
            foreach (string key in new[] {
                @"SOFTWARE\WOW6432Node\Blizzard Entertainment\World of Warcraft",
                @"SOFTWARE\Blizzard Entertainment\World of Warcraft" })
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(key))
                        if (k != null) candidates.Add(k.GetValue("InstallPath") as string);
                }
                catch { }
            }
            foreach (string drive in new[] { "C", "D", "E", "F", "G" })
                foreach (string dir in new[] { @":\World of Warcraft", @":\Program Files (x86)\World of Warcraft",
                                               @":\Program Files\World of Warcraft", @":\Games\World of Warcraft" })
                    candidates.Add(drive + dir);

            foreach (string c in candidates)
            {
                if (string.IsNullOrEmpty(c)) continue;
                try
                {
                    string flavor;
                    string p = InstallFromVersionFolder(c.TrimEnd('\\'), out flavor); // a _retail_ path -> its parent
                    if (Directory.Exists(p) && Vault.FindFlavors(p).Count > 0) return p;
                }
                catch { }
            }
            return @"C:\Program Files (x86)\World of Warcraft";
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    if (k == null) return s;
                    s.AutoBackup = Convert.ToInt32(k.GetValue("AutoBackup", 1)) != 0;
                    Enum.TryParse(Convert.ToString(k.GetValue("Period", "Weekly")), out s.Period);
                    string install = k.GetValue("InstallPath") as string;
                    string versions = k.GetValue("Versions") as string;
                    // older settings: one Content for all, plus Flavors (v1.1) or WowPath (v1.0)
                    Content legacy;
                    if (!Enum.TryParse(Convert.ToString(k.GetValue("Content", "WTF")), out legacy)) legacy = Content.WTF;
                    string flavors = k.GetValue("Flavors") as string;
                    string oldWow = k.GetValue("WowPath") as string;
                    if (install == null && oldWow != null)
                    {
                        string flavor;
                        install = InstallFromVersionFolder(oldWow, out flavor);
                        if (flavors == null && flavor != null) flavors = flavor;
                    }
                    if (install != null) s.InstallPath = install;
                    if (versions != null) s.Versions = ParseVersions(versions);
                    else if (flavors != null)
                    {
                        s.Versions.Clear();
                        foreach (string f in flavors.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                            s.Versions[f.Trim()] = legacy;
                    }
                    else if (install != null) s.DefaultVersions(null);
                    s.BackupPath = Convert.ToString(k.GetValue("BackupPath", s.BackupPath));
                    long ticks;
                    if (long.TryParse(Convert.ToString(k.GetValue("LastAuto", "")), out ticks)) s.LastAuto = new DateTime(ticks);
                    s.CheckUpdates = Convert.ToInt32(k.GetValue("CheckUpdates", 1)) != 0;
                    if (long.TryParse(Convert.ToString(k.GetValue("LastUpdateCheck", "")), out ticks)) s.LastUpdateCheck = new DateTime(ticks);
                    s.NotifiedVersion = Convert.ToString(k.GetValue("NotifiedVersion", ""));
                    s.LogDays = Math.Max(0, Convert.ToInt32(k.GetValue("LogDays", 30)));
                }
            }
            catch (Exception ex) { Log.Write("Settings load failed: " + ex.Message); }
            return s;
        }

        public void Save()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    k.SetValue("AutoBackup", AutoBackup ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Period", Period.ToString());
                    k.SetValue("InstallPath", InstallPath);
                    k.SetValue("Versions", string.Join(";", Versions.Select(v => v.Key + "=" + v.Value)));
                    k.DeleteValue("WowPath", false);
                    k.DeleteValue("Flavors", false);
                    k.DeleteValue("Content", false);
                    k.SetValue("BackupPath", BackupPath);
                    k.SetValue("LastAuto", LastAuto == DateTime.MinValue ? "" : LastAuto.Ticks.ToString());
                    k.SetValue("CheckUpdates", CheckUpdates ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("LastUpdateCheck", LastUpdateCheck == DateTime.MinValue ? "" : LastUpdateCheck.Ticks.ToString());
                    k.SetValue("NotifiedVersion", NotifiedVersion ?? "");
                    k.SetValue("LogDays", LogDays, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Log.Write("Settings save failed: " + ex.Message); }
        }

        public static bool RunOnStartup
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Program.Id) != null; }
                catch { return false; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Program.Id, "\"" + Application.ExecutablePath + "\" --startup");
                    else k.DeleteValue(Program.Id, false);
                }
            }
        }

        public DateTime NextAutoDue()
        {
            if (LastAuto == DateTime.MinValue) return DateTime.MinValue;
            switch (Period)
            {
                case Period.Daily: return LastAuto.AddDays(1);
                case Period.Monthly: return LastAuto.AddMonths(1);
                default: return LastAuto.AddDays(7);
            }
        }
    }

    // ---------------------------------------------------------------- backup engine

    class BackupInfo
    {
        public string Path;
        public string Flavor;
        public DateTime Date;
        public Content Content;
        public string Name;
        public long Size;
    }

    delegate void ProgressFn(long done, long total);

    static class Vault
    {
        static readonly Regex NameRx = new Regex(
            @"^WoW_(?:(.+?)_)?(\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})_(WTF\+Interface|WTF|Interface)(?:_(.+))?\.zip$",
            RegexOptions.IgnoreCase);

        // Version folders in the install folder: _retail_, _classic_, _classic_era_, _beta_, _xptr_, ...
        public static List<string> FindFlavors(string installPath)
        {
            var found = new List<string>();
            try
            {
                if (!Directory.Exists(installPath)) return found;
                foreach (string d in Directory.GetDirectories(installPath))
                {
                    Match m = Regex.Match(System.IO.Path.GetFileName(d), "^_(.+)_$");
                    if (m.Success) found.Add(m.Groups[1].Value);
                }
            }
            catch { }
            return found.OrderBy(f => f == "retail" ? 0 : 1).ThenBy(f => f).ToList();
        }

        public static string FlavorDir(string installPath, string flavor)
        {
            return System.IO.Path.Combine(installPath, "_" + flavor + "_");
        }

        public static string FlavorName(string flavor)
        {
            switch (flavor.ToLowerInvariant())
            {
                case "retail": return "Retail";
                case "ptr": return "PTR";
                case "xptr": return "PTR 2";
                case "beta": return "Beta";
                case "classic": return "Classic";
                case "classic_era": return "Classic Era";
                case "classic_ptr": return "Classic PTR";
                case "classic_beta": return "Classic Beta";
                case "classic_era_ptr": return "Classic Era PTR";
            }
            var sb = new StringBuilder();
            foreach (string w in flavor.Split('_'))
                if (w.Length > 0) sb.Append(sb.Length > 0 ? " " : "").Append(char.ToUpperInvariant(w[0])).Append(w.Substring(1));
            return sb.ToString();
        }

        static readonly string[] GameProcesses = { "Wow", "WowB", "WowT", "Wow-64", "WowClassic", "WowClassicB", "WowClassicT" };

        public static string Tag(Content c) { return c == Content.Both ? "WTF+Interface" : c.ToString(); }

        public static string Describe(Content c) { return c == Content.Both ? "WTF + Interface" : c.ToString(); }

        public static string[] Folders(Content c)
        {
            if (c == Content.WTF) return new[] { "WTF" };
            if (c == Content.Interface) return new[] { "Interface" };
            return new[] { "WTF", "Interface" };
        }

        public static string CleanName(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char ch in s.Trim())
                sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0 ? '-' : ch);
            string r = sb.ToString().Trim().TrimEnd('.');
            return r.Length > 60 ? r.Substring(0, 60).Trim() : r;
        }

        public static bool WowRunning()
        {
            foreach (string n in GameProcesses)
            {
                Process[] ps = Process.GetProcessesByName(n);
                bool any = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                if (any) return true;
            }
            return false;
        }

        public static List<BackupInfo> List(string dir)
        {
            var list = new List<BackupInfo>();
            if (!Directory.Exists(dir)) return list;
            foreach (string f in Directory.GetFiles(dir, "WoW_*.zip"))
            {
                Match m = NameRx.Match(System.IO.Path.GetFileName(f));
                if (!m.Success) continue;
                DateTime d;
                if (!DateTime.TryParseExact(m.Groups[2].Value, "yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out d)) continue;
                string tag = m.Groups[3].Value.ToUpperInvariant();
                var b = new BackupInfo
                {
                    Path = f,
                    Flavor = m.Groups[1].Success ? m.Groups[1].Value : "retail", // v1.0 names had no version
                    Date = d,
                    Content = tag == "WTF" ? Content.WTF : tag == "INTERFACE" ? Content.Interface : Content.Both,
                    Name = m.Groups[4].Success ? m.Groups[4].Value : "",
                };
                try { b.Size = new FileInfo(f).Length; } catch { }
                list.Add(b);
            }
            return list.OrderByDescending(b => b.Date).ToList();
        }

        // Zips the chosen folders. Files the game holds open are read with sharing, locked ones are skipped.
        // Returns the backup path, or null when allowEmpty and there was nothing to back up.
        public static string Create(string wowPath, string flavor, string backupDir, Content c, string name, ProgressFn progress,
                                    bool allowEmpty, out int skipped)
        {
            skipped = 0;
            var files = new List<KeyValuePair<string, string>>(); // entry name, source path
            long total = 0;
            foreach (string folder in Folders(c))
            {
                string root = System.IO.Path.Combine(wowPath, folder);
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    files.Add(new KeyValuePair<string, string>(
                        folder + "/" + file.Substring(root.Length + 1).Replace('\\', '/'), file));
                    try { total += new FileInfo(file).Length; } catch { }
                }
            }
            if (files.Count == 0)
            {
                if (allowEmpty) return null;
                throw new Exception("Nothing to back up: there is no " + Describe(c) + " folder in " + wowPath);
            }

            Directory.CreateDirectory(backupDir);
            EnsureSpace(backupDir, total + Reserve, "back up " + Describe(c) + " (" + Size(total) + " before compression)");
            name = CleanName(name);
            string fileName = "WoW_" + flavor + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + "_" + Tag(c)
                              + (name.Length > 0 ? "_" + name : "") + ".zip";
            string final = System.IO.Path.Combine(backupDir, fileName);
            string tmp = final + ".partial";
            long done = 0;
            var tick = Stopwatch.StartNew();
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    var buf = new byte[1 << 16];
                    foreach (var kv in files)
                    {
                        FileStream src;
                        try { src = new FileStream(kv.Value, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                        catch (IOException) { skipped++; continue; }
                        catch (UnauthorizedAccessException) { skipped++; continue; }
                        using (src)
                        {
                            ZipArchiveEntry e = zip.CreateEntry(kv.Key, CompressionLevel.Fastest);
                            try { e.LastWriteTime = File.GetLastWriteTime(kv.Value); } catch { }
                            using (Stream dst = e.Open())
                            {
                                int n;
                                while ((n = src.Read(buf, 0, buf.Length)) > 0) { dst.Write(buf, 0, n); done += n; }
                            }
                        }
                        if (progress != null && tick.ElapsedMilliseconds > 150) { tick.Restart(); progress(done, total); }
                    }
                }
                File.Move(tmp, final);
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }
            return final;
        }

        // Replaces each top-level folder found in the zip (WTF / Interface). The current folder is moved aside
        // first and put back if extraction fails.
        public static void Restore(string zipPath, string wowPath, ProgressFn progress)
        {
            string wowFull = System.IO.Path.GetFullPath(wowPath).TrimEnd('\\') + "\\";
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                var tops = zip.Entries
                    .Select(e => e.FullName.Split('/')[0])
                    .Where(t => t.Equals("WTF", StringComparison.OrdinalIgnoreCase) || t.Equals("Interface", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (tops.Count == 0) throw new Exception("This backup has no WTF or Interface folder in it.");

                long total = zip.Entries.Sum(e => e.Length), done = 0;
                // the old folder stays on disk until the new one is fully extracted
                EnsureSpace(wowPath, total + Reserve, "restore this backup (" + Size(total) + " unpacked)");
                var tick = Stopwatch.StartNew();
                foreach (string top in tops)
                {
                    string target = System.IO.Path.Combine(wowPath, top);
                    string old = target + ".wowvault-old";
                    if (Directory.Exists(old)) DeleteDir(old);
                    bool moved = false;
                    if (Directory.Exists(target))
                    {
                        try { Directory.Move(target, old); }
                        catch (IOException ex)
                        {
                            throw new IOException("Couldn't move the current " + top + " folder aside (" + ex.Message +
                                                  ")\nIs a file in it open in another program or an Explorer window?");
                        }
                        moved = true;
                    }
                    try
                    {
                        Directory.CreateDirectory(target);
                        foreach (ZipArchiveEntry e in zip.Entries)
                        {
                            if (!e.FullName.StartsWith(top + "/", StringComparison.OrdinalIgnoreCase)) continue;
                            string dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(wowPath, e.FullName.Replace('/', '\\')));
                            if (!dest.StartsWith(wowFull, StringComparison.OrdinalIgnoreCase)) continue;
                            if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(dest); continue; }
                            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                            e.ExtractToFile(dest, true);
                            done += e.Length;
                            if (progress != null && tick.ElapsedMilliseconds > 150) { tick.Restart(); progress(done, total); }
                        }
                    }
                    catch
                    {
                        try
                        {
                            if (Directory.Exists(target)) DeleteDir(target);
                            if (moved) Directory.Move(old, target);
                        }
                        catch (Exception ex2) { Log.Write("Rollback failed: " + ex2.Message); }
                        throw;
                    }
                    if (moved)
                    {
                        try { DeleteDir(old); }
                        catch (Exception ex) { Log.Write("Couldn't delete " + old + ": " + ex.Message); }
                    }
                }
            }
        }

        const long Reserve = 1L << 30; // keep at least 1 GB free

        // Free bytes on the drive holding path, or -1 if unknown (network paths etc.)
        public static long FreeSpace(string path)
        {
            try
            {
                string root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\")) return -1;
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch { return -1; }
        }

        static void EnsureSpace(string path, long needed, string what)
        {
            long free = FreeSpace(path);
            if (free >= 0 && free < needed)
                throw new IOException("Not enough disk space to " + what + ".\n" +
                                      "Free on " + System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)) + ": " + Size(free) +
                                      ", needed: about " + Size(needed) + " (including 1 GB kept free).\n" +
                                      "Delete some old backups or pick another backup folder in Settings.");
        }

        static void DeleteDir(string dir)
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }

        public static string Size(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.00") + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.0") + " MB";
            return Math.Max(1, bytes / 1024) + " KB";
        }
    }

    // ---------------------------------------------------------------- tray app

    class TrayApp : ApplicationContext
    {
        public readonly Settings Settings = Settings.Load();
        readonly Control ui = new Control();
        NotifyIcon tray;
        WebWindow form;
        System.Windows.Forms.Timer autoTimer;
        EventWaitHandle showEvent, exitEvent;
        public bool Busy { get; private set; }
        public string CurrentStage { get; private set; }   // of the running operation, for a window opened mid-way
        public int CurrentPct { get; private set; }
        public UpdateInfo Update { get; private set; }      // newer release found on GitHub, if any
        System.Windows.Forms.Timer updateTimer;
        bool checking;
        // after a failed automatic backup: when to try again, which versions already have their zip, and the
        // settings that applied (changing them retries at once and reports a new failure)
        DateTime autoRetryAfter = DateTime.MinValue;
        readonly HashSet<string> autoDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool autoFailed;
        string autoSetup;

        public TrayApp(bool startup)
        {
            ui.CreateControl();
            IntPtr force = ui.Handle; // BeginInvoke target from worker threads

            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + Program.Id + ".Show");
            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + Program.Id + ".Exit");
            var t = new Thread(WaitForSignals) { IsBackground = true };
            t.Start();

            if (startup)
            {
                var delay = new System.Windows.Forms.Timer { Interval = 20000 };
                delay.Tick += (s, e) => { delay.Stop(); delay.Dispose(); EnsureStarted(); };
                delay.Start();
            }
            else
            {
                EnsureStarted();
                ShowMain();
            }
        }

        void WaitForSignals()
        {
            var handles = new WaitHandle[] { showEvent, exitEvent };
            while (true)
            {
                int i = WaitHandle.WaitAny(handles);
                if (i == 0) ui.BeginInvoke(new Action(ShowMain));
                else { ui.BeginInvoke(new Action(() => ExitApp(false))); return; }
            }
        }

        void EnsureStarted()
        {
            if (tray != null) return;
            var menu = new ContextMenuStrip();
            var open = menu.Items.Add("Open " + Program.AppName, null, (s, e) => ShowMain());
            open.Font = new Font(open.Font, FontStyle.Bold);
            menu.Items.Add("Back up now", null, (s, e) => BackupNow("", form == null || !form.Visible));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitApp(true));

            int sz = SystemInformation.SmallIconSize.Width;
            tray = new NotifyIcon
            {
                Icon = AppIcon.MakeIcon(sz),
                Text = Program.AppName,
                ContextMenuStrip = menu,
                Visible = true,
            };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
            tray.BalloonTipClicked += (s, e) => ShowMain();

            autoTimer = new System.Windows.Forms.Timer { Interval = 60000 };
            autoTimer.Tick += (s, e) => CheckAutoBackup();
            autoTimer.Start();
            CheckAutoBackup();

            // update check: 1 minute after start, then whenever the last check is a day old
            updateTimer = new System.Windows.Forms.Timer { Interval = 60000 };
            Log.Trim(Settings.LogDays);
            updateTimer.Tick += (s, e) =>
            {
                updateTimer.Interval = 3600000;
                Log.Trim(Settings.LogDays); // hourly; cheap, the log is capped at 512 KB
                if (Settings.CheckUpdates && DateTime.Now - Settings.LastUpdateCheck >= TimeSpan.FromHours(24)) CheckForUpdates(false);
            };
            updateTimer.Start();
        }

        // Asks GitHub for the latest release. manual = from the "Check for updates" button (always reports a result).
        public void CheckForUpdates(bool manual)
        {
            if (checking) return;
            checking = true;
            var th = new Thread(() =>
            {
                UpdateInfo info = null;
                Exception error = null;
                try { info = Updater.Check(); } catch (Exception ex) { error = ex; }
                ui.BeginInvoke(new Action(() =>
                {
                    checking = false;
                    if (error != null) Log.Write("Update check failed: " + error.Message);
                    else
                    {
                        Update = info;
                        Settings.LastUpdateCheck = DateTime.Now;
                        if (info != null && info.Version.ToString() != Settings.NotifiedVersion)
                        {
                            Log.Write("Update available: " + info.Version);
                            Settings.NotifiedVersion = info.Version.ToString();
                            if (form == null || !form.Visible)
                                Notify(Program.AppName + " " + info.Version + " is available. Click here for details.", false);
                        }
                        Settings.Save();
                    }
                    if (form != null)
                    {
                        form.SendState();
                        if (manual) form.UpdateCheckDone(info, error);
                    }
                }));
            });
            th.IsBackground = true;
            th.Start();
        }

        public void ShowMain()
        {
            EnsureStarted();
            if (form == null || form.IsDisposed)
            {
                // created on demand and disposed on close, so the browser engine only runs while the window is open
                var w = new WebWindow(this);
                w.FormClosed += (s, e) =>
                {
                    if (form == w) form = null;
                    w.Dispose();
                    GC.Collect();
                };
                form = w;
            }
            form.ShowFromTray();
        }

        void ExitApp(bool ask)
        {
            if (Busy && ask &&
                MessageBox.Show("A backup or restore is still running. Exit anyway?\nThe unfinished operation will be lost.",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            Log.Write("Exit");
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (form != null) form.Close();
            ExitThread();
        }

        public void Notify(string text, bool error)
        {
            if (tray != null)
                tray.ShowBalloonTip(6000, Program.AppName, text, error ? ToolTipIcon.Error : ToolTipIcon.Info);
        }

        void CheckAutoBackup()
        {
            if (!Settings.AutoBackup || Busy) return;
            if (DateTime.Now < Settings.NextAutoDue()) return;
            string setup = Settings.InstallPath + "|" + Settings.BackupPath + "|" +
                           string.Join(";", Settings.Versions.Select(v => v.Key + "=" + v.Value));
            if (setup != autoSetup) { autoSetup = setup; ResetAutoRetry(); }
            if (DateTime.Now < autoRetryAfter) return;
            if (Vault.WowRunning()) return; // the game saves its settings on exit, so wait for it to close
            bool repeat = autoFailed; // only the first failure is shown to the user; every one is logged
            RunBackups("Automatic backup", "auto",
                () => { ResetAutoRetry(); Settings.LastAuto = DateTime.Now; Settings.Save(); }, true,
                () => { autoFailed = true; autoRetryAfter = DateTime.Now.AddHours(1); }, autoDone, repeat);
        }

        void ResetAutoRetry()
        {
            autoFailed = false;
            autoRetryAfter = DateTime.MinValue;
            autoDone.Clear();
        }

        public void BackupNow(string name, bool notify)
        {
            RunBackups("Backup", name, null, notify, null, null, false);
        }

        // One zip per selected game version. Versions in "done" are skipped and new ones added to it, so that a
        // retry doesn't repeat them. "quiet" logs a failure without showing it.
        void RunBackups(string label, string name, Action onSuccess, bool notify,
                        Action onFailure, HashSet<string> done, bool quiet)
        {
            string install = Settings.InstallPath, dir = Settings.BackupPath;
            List<string> found = Vault.FindFlavors(install);
            List<string> flavors = found.Where(f => Settings.Versions.ContainsKey(f)).ToList();
            var contents = flavors.ToDictionary(f => f, f => Settings.Versions[f]);
            if (flavors.Count == 0)
            {
                string msg = Settings.Versions.Count == 0
                    ? "No game versions are selected. Pick them in Settings."
                    : "None of the selected game versions were found in " + install + ".";
                if (!quiet)
                {
                    if (form != null && form.Visible) form.OperationFinished(label, null, new Exception(msg));
                    else Notify(label + " failed: " + msg, true);
                }
                Log.Write(label + " not started: " + msg);
                if (onFailure != null) onFailure();
                return;
            }
            if (done != null) flavors.RemoveAll(done.Contains);
            RunOperation(label, op =>
            {
                var made = new List<string>();
                var notes = new List<string>();
                for (int i = 0; i < flavors.Count; i++)
                {
                    string f = flavors[i];
                    op.Stage = label + ": " + Vault.FlavorName(f) + (flavors.Count > 1 ? " (" + (i + 1) + "/" + flavors.Count + ")" : ""); op.Progress(0, 0);
                    // only name the zip after folders that actually exist
                    string gameDir = Vault.FlavorDir(install, f);
                    Content wanted = contents[f];
                    bool wtf = wanted != Content.Interface && Directory.Exists(Path.Combine(gameDir, "WTF"));
                    bool iface = wanted != Content.WTF && Directory.Exists(Path.Combine(gameDir, "Interface"));
                    if (!wtf && !iface) { notes.Add(Vault.FlavorName(f) + ": no " + Vault.Describe(wanted) + " folder, skipped"); continue; }
                    Content c = wtf && iface ? Content.Both : wtf ? Content.WTF : Content.Interface;
                    int skipped;
                    string path = Vault.Create(gameDir, f, dir, c, name, op.Progress, true, out skipped);
                    if (path == null) { notes.Add(Vault.FlavorName(f) + ": nothing to back up"); continue; }
                    made.Add(Path.GetFileName(path));
                    if (done != null) done.Add(f);
                    if (skipped > 0) notes.Add(Vault.FlavorName(f) + ": " + skipped + " locked file(s) skipped");
                }
                if (made.Count == 0 && (done == null || done.Count == 0)) throw new Exception("Nothing to back up. " + string.Join("; ", notes));
                return (made.Count == 1 ? label + " created: " + made[0] : label + ": created " + made.Count + " backups")
                       + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")" : "");
            }, onSuccess, notify, onFailure, quiet);
        }

        public void Restore(BackupInfo b)
        {
            string gameDir = Vault.FlavorDir(Settings.InstallPath, b.Flavor), dir = Settings.BackupPath;
            RunOperation("Restoring", op =>
            {
                int skipped;
                op.Stage = "Saving the current " + Vault.FlavorName(b.Flavor) + " folders"; op.Progress(0, 0);
                string safety = Vault.Create(gameDir, b.Flavor, dir, b.Content, "before-restore", op.Progress, true, out skipped);
                if (Vault.WowRunning()) throw new Exception("World of Warcraft was started. Restore cancelled; nothing was changed.");
                op.Stage = "Restoring " + Vault.FlavorName(b.Flavor); op.Progress(0, 0);
                Vault.Restore(b.Path, gameDir, op.Progress);
                return "Restored the " + Vault.FlavorName(b.Flavor) + " backup from " + b.Date.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "." +
                       (safety != null ? " Your previous folders were saved as " + Path.GetFileName(safety) : "");
            }, null, false, null, false);
        }

        public class Op
        {
            public volatile string Stage;
            public ProgressFn Progress;
        }

        void RunOperation(string label, Func<Op, string> work, Action onSuccess, bool notify, Action onFailure, bool quiet)
        {
            if (Busy) { Notify("Another backup or restore is still running.", true); return; }
            Busy = true;
            CurrentStage = label;
            CurrentPct = 0;
            if (form != null) form.OperationStarted(label);
            Log.Write(label + " started");
            var op = new Op { Stage = label };
            op.Progress = (done, total) =>
            {
                string stage = op.Stage;
                int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : 0;
                ui.BeginInvoke(new Action(() =>
                {
                    CurrentStage = stage;
                    CurrentPct = pct;
                    if (form != null) form.OperationProgress(stage, pct);
                }));
            };
            var th = new Thread(() =>
            {
                string result = null;
                Exception error = null;
                try
                {
                    result = work(op);
                }
                catch (Exception ex) { error = ex; }
                ui.BeginInvoke(new Action(() =>
                {
                    Busy = false;
                    CurrentStage = null;
                    Log.Write(error == null ? result : label + " FAILED: " + error.Message);
                    if (error == null && onSuccess != null) onSuccess();
                    if (error != null && onFailure != null) onFailure();
                    bool show = error == null || !quiet;
                    if (form != null) form.OperationFinished(label, result, error, show);
                    if (notify && show) Notify(error == null ? result : label + " failed: " + error.Message, error != null);
                }));
            });
            th.IsBackground = true;
            th.Start();
        }
    }

    // ---------------------------------------------------------------- icon

    static class AppIcon
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static readonly Color Navy = Color.FromArgb(0x0C, 0x18, 0x45);
        static readonly Color Gold = Color.FromArgb(0xEC, 0x9A, 0x26);
        static readonly Color White = Color.FromArgb(0xF6, 0xF2, 0xEA);

        // The logo: a gold W with a white V on a rounded navy square. Small icons have their own drawing on a
        // 16-unit grid; the same shapes are in ui/index.html.
        public static Bitmap Draw(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality; // keeps whole units on whole pixels
                g.Clear(Color.Transparent);
                if (size < 32) DrawSmall(g, size);
                else DrawLarge(g, size);
            }
            return bmp;
        }

        static void DrawSmall(Graphics g, int size)
        {
            g.ScaleTransform(size / 16f, size / 16f);
            using (GraphicsPath back = RoundRect(new RectangleF(0, 0, 16, 16), 4))
            using (var navy = new SolidBrush(Navy)) g.FillPath(navy, back);
            using (var gold = new SolidBrush(Gold))
            {
                Fill(g, gold, 0.5f,4, 2.7f,4, 6.06f,12, 3.86f,12);
                Fill(g, gold, 15.5f,4, 13.3f,4, 9.94f,12, 12.14f,12);
                if (size >= 24) Fill(g, gold, 8,3.3f, 8.85f,4.7f, 8,6.1f, 7.15f,4.7f); // diamond
            }
            using (var white = new SolidBrush(White))
                Fill(g, white, 4,4, 6.4f,4, 8,7.8f, 9.6f,4, 12,4, 8,13.5f);
        }

        static void DrawLarge(Graphics g, int size)
        {
            g.ScaleTransform(size / 680f, size / 680f);
            g.TranslateTransform(-281, -183);
            using (GraphicsPath back = RoundRect(new RectangleF(281, 183, 680, 680), 170))
            using (var navy = new SolidBrush(Navy)) g.FillPath(navy, back);
            using (var gold = new SolidBrush(Gold))
                Fill(g, gold, 333,348, 428,348, 517.3f,560.8f, 621,314, 724.7f,560.8f, 814,348, 909,348,
                              756,713, 706,713, 621,510.6f, 536,713, 486,713);
            var v = Points(482,415, 566,415, 621,546, 676,415, 760,415, 621,746);
            using (var gap = new Pen(Navy, 47.9f) { LineJoin = LineJoin.Miter }) g.DrawPolygon(gap, v);
            using (var white = new SolidBrush(White)) g.FillPolygon(white, v);
        }

        static PointF[] Points(params float[] xy)
        {
            var p = new PointF[xy.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new PointF(xy[2 * i], xy[2 * i + 1]);
            return p;
        }

        static void Fill(Graphics g, Brush b, params float[] xy) { g.FillPolygon(b, Points(xy)); }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Icon MakeIcon(int size)
        {
            using (Bitmap bmp = Draw(size))
            {
                IntPtr h = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return icon;
            }
        }

        // .ico with 32-bit DIB entries (the .NET Icon class can't read PNG entries)
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
            var images = new List<byte[]>();
            foreach (int sz in sizes)
                using (Bitmap bmp = Draw(sz)) images.Add(Dib(bmp));
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] img in images) w.Write(img);
            }
        }

        static byte[] Dib(Bitmap bmp)
        {
            int s = bmp.Width;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < s; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            w.Write(new byte[((s + 31) / 32) * 4 * s]); // AND mask (unused with alpha)
            w.Flush();
            return ms.ToArray();
        }
    }
}
