// WoW Vault - main window: a borderless WinForms window hosting the HTML UI (ui/*) in WebView2.
// The page talks to this class with JSON messages (see OnMessage / SendState).
// The window and its browser engine are disposed when closed, so the tray app stays light.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WowVault
{
    class WebWindow : Form
    {
        const string Host = "app.wowvault";

        readonly TrayApp app;
        readonly Settings s;
        readonly WebView2 web;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        bool pageReady;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        public WebWindow(TrayApp app)
        {
            this.app = app;
            s = app.Settings;
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = Program.AppName;
            Icon = AppIcon.MakeIcon(32);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size((int)(1000 * scale), (int)(680 * scale));
            BackColor = Color.FromArgb(22, 24, 29);
            MaximizeBox = false;

            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
            Controls.Add(web);
            Load += (o, e) => InitWeb();
        }

        // minimise box + system menu let the taskbar button minimise/restore a borderless window; drop shadow for depth
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x00020000 | 0x00080000; // WS_MINIMIZEBOX | WS_SYSMENU
                cp.ClassStyle |= 0x00020000;         // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { } // Windows 11 rounded corners
        }

        async void InitWeb()
        {
            try
            {
                // WebView2Loader.dll and the two WebView2 assemblies sit next to WowVault.exe
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Log.Dir, "WebView2"), null);
                await web.EnsureCoreWebView2Async(env);
                CoreWebView2 cw = web.CoreWebView2;
                cw.Settings.AreDefaultContextMenusEnabled = false;
                cw.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("WOWVAULT_DEVTOOLS") == "1";
                cw.Settings.IsStatusBarEnabled = false;
                cw.Settings.IsZoomControlEnabled = false;
                cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
                cw.Settings.IsGeneralAutofillEnabled = false;
                cw.Settings.IsPasswordAutosaveEnabled = false;
                // the page's files (ui/*) are embedded in the exe and served from memory, never written to disk
                cw.AddWebResourceRequestedFilter("https://" + Host + "/*", CoreWebView2WebResourceContext.All);
                cw.WebResourceRequested += (o, e) => e.Response = ServeEmbedded(env, e.Request.Uri);
                cw.NewWindowRequested += (o, e) => e.Handled = true;
                cw.NavigationStarting += (o, e) =>
                {
                    if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
                };
                cw.WebMessageReceived += OnMessage;
                cw.Navigate("https://" + Host + "/index.html");
            }
            catch (Exception ex)
            {
                Log.Write("WebView2 failed: " + ex);
                MessageBox.Show("The window couldn't be shown because Microsoft Edge WebView2 isn't available:\n\n" + ex.Message +
                                "\n\nInstall the \"WebView2 Runtime\" from Microsoft, then try again. Backups keep working from the tray menu.",
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }
        }

        static readonly Dictionary<string, string> MimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=utf-8" }, { ".css", "text/css; charset=utf-8" },
            { ".js", "text/javascript; charset=utf-8" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" },
        };

        static CoreWebView2WebResourceResponse ServeEmbedded(CoreWebView2Environment env, string uri)
        {
            string path = new Uri(uri).AbsolutePath.TrimStart('/');
            if (path.Length == 0) path = "index.html";
            Stream res = path.Contains("..") ? null
                : System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + path);
            if (res == null) return env.CreateWebResourceResponse(null, 404, "Not Found", "");
            var mem = new MemoryStream();
            using (res) res.CopyTo(mem);
            mem.Position = 0;
            string mime;
            if (!MimeTypes.TryGetValue(Path.GetExtension(path), out mime)) mime = "application/octet-stream";
            return env.CreateWebResourceResponse(mem, 200, "OK", "Content-Type: " + mime + "\r\nCache-Control: no-store");
        }

        public void ShowFromTray()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            SendState();
        }

        // ---------------------------------------------------------------- page -> app

        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            Dictionary<string, object> m;
            try { m = json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); }
            catch { return; }
            string cmd = Str(m, "cmd");
            try
            {
                switch (cmd)
                {
                    case "ready":
                        pageReady = true;
                        SendState();
                        break;
                    case "refresh": SendState(); break;
                    case "drag":
                        ReleaseCapture();
                        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
                        break;
                    case "minimize": WindowState = FormWindowState.Minimized; break;
                    case "close": Close(); break;
                    case "backup":
                        if (app.Busy) return;
                        app.BackupNow(Vault.CleanName(Str(m, "name")), false);
                        break;
                    case "restore": DoRestore(Str(m, "path")); break;
                    case "delete": DoDelete(m); break;
                    case "openFolder": OpenInExplorer(s.BackupPath, false); break;
                    case "showFile": OpenInExplorer(Str(m, "path"), true); break;
                    case "openLog": OpenInExplorer(Path.Combine(Log.Dir, "log.txt"), true); break;
                    case "browse": DoBrowse(Str(m, "which")); break;
                    case "clearLog":
                        Log.Clear();
                        SendState();
                        Toast("Log deleted", true);
                        break;
                    case "checkUpdates": app.CheckForUpdates(true); break;
                   case "openReleases":
                        string url = app.Update != null && app.Update.PageUrl.StartsWith("https://github.com/") ? app.Update.PageUrl : Updater.ReleasesPage;
                        Process.Start(url);
                        break;
                    case "set": DoSet(m); break;
                }
            }
            catch (Exception ex)
            {
                Log.Write("UI command '" + cmd + "' failed: " + ex.Message);
                Alert("Something went wrong", ex.Message);
            }
        }

        static string Str(Dictionary<string, object> m, string key)
        {
            object v;
            return m.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
        }

        static bool Bool(Dictionary<string, object> m, string key)
        {
            object v;
            return m.TryGetValue(key, out v) && v is bool && (bool)v;
        }

        BackupInfo FindBackup(string path)
        {
            return Vault.List(s.BackupPath).FirstOrDefault(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        void DoRestore(string path)
        {
            if (app.Busy) return;
            BackupInfo b = FindBackup(path);
            if (b == null) { Alert("Backup not found", "That backup file is no longer in the backup folder."); SendState(); return; }
            if (Vault.WowRunning())
            {
                Alert("World of Warcraft is running",
                      "Close the game completely, then restore. If it kept running, it would overwrite the restored settings when it closes.");
                return;
            }
            app.Restore(b);
        }

        void DoDelete(Dictionary<string, object> m)
        {
            if (app.Busy) return;
            object raw;
            var paths = m.TryGetValue("paths", out raw) && raw is System.Collections.IEnumerable
                ? ((System.Collections.IEnumerable)raw).Cast<object>().Select(Convert.ToString).ToList()
                : new List<string>();
            // only files that are listed backups in the backup folder
            var known = new HashSet<string>(Vault.List(s.BackupPath).Select(b => b.Path), StringComparer.OrdinalIgnoreCase);
            int deleted = 0;
            var failed = new List<string>();
            foreach (string p in paths.Where(known.Contains))
            {
                try { File.Delete(p); deleted++; Log.Write("Deleted " + Path.GetFileName(p)); }
                catch (Exception ex) { failed.Add(Path.GetFileName(p) + ": " + ex.Message); }
            }
            SendState();
            if (failed.Count > 0) Alert("Some backups couldn't be deleted", string.Join("\n", failed));
            else Toast("Deleted " + deleted + (deleted == 1 ? " backup" : " backups"), true);
        }

        void DoBrowse(string which)
        {
            bool install = which == "install";
            string start = install ? s.InstallPath : s.BackupPath;
            string picked = FolderPicker.Pick(Handle,
                install ? "Pick your World of Warcraft folder (the one with _retail_, _classic_, ...)" : "Pick where backups are saved",
                start);
            if (picked == null) return;
            if (install) SetInstallPath(picked);
            else
            {
                s.BackupPath = picked.TrimEnd('\\');
                s.Save();
                Log.Write("Backup folder: " + s.BackupPath);
            }
            SendState();
        }

        void SetInstallPath(string p)
        {
            string flavor;
            p = Settings.InstallFromVersionFolder(p.TrimEnd('\\'), out flavor); // picked _retail_ itself? use its parent
            if (p.Equals(s.InstallPath, StringComparison.OrdinalIgnoreCase)) return;
            if (Vault.FindFlavors(p).Count == 0)
                Alert("No game versions found",
                      "There are no _retail_, _classic_, ... folders in " + p + ". Pick the World of Warcraft folder that contains them.");
            s.InstallPath = p;
            s.DefaultVersions(flavor);
            s.Save();
            Log.Write("Install folder: " + p);
        }

        void DoSet(Dictionary<string, object> m)
        {
            switch (Str(m, "key"))
            {
                case "runOnStartup":
                    try { Settings.RunOnStartup = Bool(m, "value"); }
                    catch (Exception ex) { Alert("Couldn't change the startup setting", ex.Message); }
                    break;
                case "autoBackup": s.AutoBackup = Bool(m, "value"); s.Save(); break;
                case "logDays":
                    int days;
                    if (int.TryParse(Str(m, "value"), out days) && days >= 0)
                    {
                        s.LogDays = days;
                        s.Save();
                        Log.Trim(days);
                    }
                    break;
                case "checkUpdates":
                    s.CheckUpdates = Bool(m, "value");
                    s.Save();
                    if (s.CheckUpdates) app.CheckForUpdates(false);
                    break;
                case "period":
                    Period p;
                    if (Enum.TryParse(Str(m, "value"), out p)) { s.Period = p; s.Save(); }
                    break;
                case "version":
                    string id = Str(m, "id");
                    bool wtf = Bool(m, "wtf"), iface = Bool(m, "iface");
                    if (wtf && iface) s.Versions[id] = Content.Both;
                    else if (wtf) s.Versions[id] = Content.WTF;
                    else if (iface) s.Versions[id] = Content.Interface;
                    else s.Versions.Remove(id);
                    s.Save();
                    break;
            }
            SendState();
        }

        void OpenInExplorer(string path, bool select)
        {
            try
            {
                if (select && File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); }
            }
            catch (Exception ex) { Alert("Couldn't open the folder", ex.Message); }
        }

        // ---------------------------------------------------------------- app -> page

        void Post(object message)
        {
            if (!pageReady || web.CoreWebView2 == null || IsDisposed) return;
            try { web.CoreWebView2.PostWebMessageAsJson(json.Serialize(message)); } catch { }
        }

        void Alert(string title, string text)
        {
            Post(new Dictionary<string, object> { { "type", "alert" }, { "title", title }, { "text", text } });
        }

        void Toast(string text, bool ok)
        {
            Post(new Dictionary<string, object> { { "type", "toast" }, { "text", text }, { "ok", ok } });
        }

        static string Iso(DateTime d) { return d == DateTime.MinValue ? null : d.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture); }

        public void SendState()
        {
            if (!pageReady) return;
            List<BackupInfo> backups;
            try { backups = Vault.List(s.BackupPath); } catch { backups = new List<BackupInfo>(); }
            List<string> found = Vault.FindFlavors(s.InstallPath);

            var versions = found.Select(f =>
            {
                string dir = Vault.FlavorDir(s.InstallPath, f);
                Content c;
                bool sel = s.Versions.TryGetValue(f, out c);
                return new Dictionary<string, object>
                {
                    { "id", f }, { "name", Vault.FlavorName(f) },
                    { "hasWtf", Directory.Exists(Path.Combine(dir, "WTF")) },
                    { "hasUi", Directory.Exists(Path.Combine(dir, "Interface")) },
                    { "wtf", sel && c != Content.Interface }, { "iface", sel && c != Content.WTF },
                };
            }).ToList();

            var list = backups.Select(b => new Dictionary<string, object>
            {
                { "path", b.Path }, { "file", Path.GetFileName(b.Path) },
                { "flavor", b.Flavor }, { "flavorName", Vault.FlavorName(b.Flavor) },
                { "date", Iso(b.Date) }, { "content", b.Content.ToString() },
                { "name", b.Name }, { "size", b.Size }, { "sizeText", Vault.Size(b.Size) },
            }).ToList();

            long free = Vault.FreeSpace(Directory.Exists(s.BackupPath) ? s.BackupPath : (Path.GetPathRoot(s.BackupPath) ?? s.BackupPath));
            DateTime due = s.NextAutoDue();
            BackupInfo latest = backups.FirstOrDefault();

            Post(new Dictionary<string, object>
            {
                { "type", "state" },
                { "version", Program.Version },
                { "busy", app.Busy }, { "stage", app.CurrentStage }, { "pct", app.CurrentPct },
                { "settings", new Dictionary<string, object>
                    {
                        { "runOnStartup", Settings.RunOnStartup }, { "autoBackup", s.AutoBackup },
                        { "period", s.Period.ToString() }, { "installPath", s.InstallPath }, { "backupPath", s.BackupPath },
                        { "checkUpdates", s.CheckUpdates }, { "logDays", s.LogDays },
                    } },
                { "log", new Dictionary<string, object> { { "size", Log.Size() }, { "sizeText", Vault.Size(Log.Size()) } } },
                { "update", app.Update == null ? null : new Dictionary<string, object>
                    {
                        { "version", app.Update.Version.ToString() }, { "title", app.Update.Title },
                        { "notes", app.Update.Notes },
                    } },
                { "lastUpdateCheck", Iso(s.LastUpdateCheck) },
                { "versions", versions },
                { "backups", list },
                { "summary", new Dictionary<string, object>
                    {
                        { "lastBackup", latest == null ? null : Iso(latest.Date) },
                        { "lastAuto", Iso(s.LastAuto) },
                        { "nextAuto", s.AutoBackup ? (due == DateTime.MinValue ? Iso(DateTime.Now) : Iso(due)) : null },
                        { "totalText", Vault.Size(backups.Sum(b => b.Size)) },
                        { "free", free }, { "freeText", free < 0 ? null : Vault.Size(free) },
                        { "drive", Path.GetPathRoot(s.BackupPath) },
                        { "gameRunning", Vault.WowRunning() },
                    } },
            });
        }

        public void UpdateCheckDone(UpdateInfo info, Exception error)
        {
            if (error != null) Alert("Couldn't check for updates", error.Message + "\n\nYou can always find new versions at " + Updater.ReleasesPage);
            else if (info == null) Toast("You have the latest version (" + Program.Version + ")", true);
        }

        // called by TrayApp on the UI thread
        public void OperationStarted(string label)
        {
            Post(new Dictionary<string, object> { { "type", "op" }, { "state", "start" }, { "stage", label } });
        }

        public void OperationProgress(string stage, int pct)
        {
            Post(new Dictionary<string, object> { { "type", "op" }, { "state", "progress" }, { "stage", stage }, { "pct", pct } });
        }

        public void OperationFinished(string label, string result, Exception error, bool show = true)
        {
            Post(new Dictionary<string, object> { { "type", "op" }, { "state", "done" } });
            SendState();
            if (!show) return;
            if (error == null) Toast(result, true);
            else Alert(label + " failed", error.Message);
        }
    }

    // Windows' modern folder picker (IFileOpenDialog with FOS_PICKFOLDERS); falls back to the old tree dialog
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogCo { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItem item);

        public static string Pick(IntPtr owner, string title, string start)
        {
            try
            {
                var dlg = (IFileDialog)new FileOpenDialogCo();
                uint opts;
                dlg.GetOptions(out opts);
                dlg.SetOptions(opts | 0x20 | 0x40); // FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM
                dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
                {
                    try
                    {
                        Guid iid = typeof(IShellItem).GUID;
                        IShellItem folder;
                        SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out folder);
                        dlg.SetFolder(folder);
                    }
                    catch { }
                }
                if (dlg.Show(owner) != 0) return null; // cancelled
                IShellItem result;
                dlg.GetResult(out result);
                string path;
                result.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
                return path;
            }
            catch (Exception ex)
            {
                Log.Write("Folder picker fallback: " + ex.Message);
                using (var fb = new FolderBrowserDialog { Description = title, SelectedPath = start })
                    return fb.ShowDialog() == DialogResult.OK ? fb.SelectedPath : null;
            }
        }
    }
}
