// WoW Vault - update notifications.
// Once a day (if enabled) the app asks GitHub for the project's latest release:
//   GET https://api.github.com/repos/<Repo>/releases/latest
// If its tag (vX.Y.Z) is newer than this version, the window shows a banner whose "Download" button opens the
// release page in the browser. The app never downloads or installs anything by itself.
using System;
using System.Collections.Generic;
using System.Net;
using System.Web.Script.Serialization;

namespace WowVault
{
    class UpdateInfo
    {
        public Version Version;
        public string Tag, Title, Notes, PageUrl;
    }

    static class Updater
    {
        public const string Repo = "lawura/WowVault";
        public static string ReleasesPage { get { return "https://github.com/" + Repo + "/releases"; } }

        public static Version Current { get { return new Version(Program.Version); } }

        // Returns the newer release, or null when up to date. Throws on network / API errors.
        public static UpdateInfo Check()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2 on .NET Framework 4.x
            string json;
            using (var wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "WowVault/" + Program.Version; // GitHub's API requires one
                wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
            }
            var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string tag = Get(r, "tag_name");
            Version v;
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out v)) throw new Exception("Unexpected release tag: " + tag);
            if (v <= Current) return null;
            string page = Get(r, "html_url");
            return new UpdateInfo
            {
                Version = v, Tag = tag, Title = Get(r, "name"), Notes = Get(r, "body"),
                PageUrl = page.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase) ? page : ReleasesPage,
            };
        }

        static string Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
        }
    }
}
