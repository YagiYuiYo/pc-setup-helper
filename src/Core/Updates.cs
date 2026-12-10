// Looks for a newer published version on GitHub, tells the user once, and downloads the installer when asked.
// Asks GitHub's public "latest release" address; nothing about the user or the PC is sent. Drafts and pre-releases never show up there.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using KPSH.Storage;

namespace KPSH
{
    /// <summary>A published version, as GitHub describes it.</summary>
    public class ReleaseInfo
    {
        public string Version, Page, SetupName, SetupUrl, Sha256;
        public long Size;
        /// <summary>False when the installer is missing or has no checksum: then only the web page is offered.</summary>
        public bool CanInstall { get { return SetupUrl != null && Sha256 != null; } }

        /// <summary>Reads GitHub's answer. Null if it is not a published version of this app.</summary>
        public static ReleaseInfo Parse(string json)
        {
            var d = Json.Parse(json) as Dictionary<string, object>; if (d == null) return null;
            if (True(d, "draft") || True(d, "prerelease")) return null;
            var v = Regex.Match(Str(d, "tag_name"), @"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$"); if (!v.Success) return null;
            string page = Str(d, "html_url"); if (!page.StartsWith(AppInfo.RepoUrl + "/releases/", StringComparison.OrdinalIgnoreCase)) return null;
            var r = new ReleaseInfo { Version = v.Groups[1].Value, Page = page };
            object list; d.TryGetValue("assets", out list);
            foreach (var o in (list as object[]) ?? new object[0])
            {
                var a = o as Dictionary<string, object>; if (a == null) continue;
                string name = Str(a, "name"), url = Str(a, "browser_download_url"); var sum = Regex.Match(Str(a, "digest"), "^sha256:([0-9a-fA-F]{64})$");
                // only an installer from this project's own releases, and only with a checksum to test it against
                if (!Regex.IsMatch(name, @"^PC-Setup-Helper-Setup-[0-9.]+\.exe$") || !url.StartsWith(AppInfo.RepoUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase) || !sum.Success) continue;
                r.SetupName = name; r.SetupUrl = url; r.Sha256 = sum.Groups[1].Value.ToLowerInvariant(); long.TryParse(Str(a, "size"), out r.Size);
            }
            return r;
        }

        static string Str(Dictionary<string, object> d, string key) { object o; return d.TryGetValue(key, out o) && o != null ? Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static bool True(Dictionary<string, object> d, string key) { object o; return d.TryGetValue(key, out o) && o is bool && (bool)o; }
    }

    public static class Updates
    {
        public const string LatestUrl = "https://api.github.com/repos/YagiYuiYo/pc-setup-helper/releases/latest";
        const int MaxSetup = 100 * 1024 * 1024;

        /// <summary>The newer version found, or null.</summary>
        public static ReleaseInfo Available { get; private set; }
        public static string StatusText = "Not checked yet.";
        public static bool Busy { get; private set; }
        public static bool Failed { get; private set; }
        static System.Windows.Forms.Timer timer;

        public static bool Automatic
        {
            get { return Settings.GetBool("updates.auto", true); }
            set { Settings.Set("updates.auto", value); if (value) Check(null); }
        }

        static string Folder { get { return Path.Combine(Paths.DataDir, "update"); } }

        /// <summary>First check a minute after the start, then once a day. The development copy only checks when asked.</summary>
        public static void Start()
        {
            timer = new System.Windows.Forms.Timer { Interval = 60 * 1000 };
            timer.Tick += delegate
            {
                timer.Interval = 24 * 60 * 60 * 1000;
                if (!Busy) try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch { }   // the installer of the last update
                if (Automatic && !Paths.IsDevCopy) Check(null);
            };
            timer.Start();
        }

        /// <summary>Checks in the background; done (may be null) runs on the UI thread.</summary>
        public static void Check(Action done)
        {
            if (Busy) return;
            Busy = true; Failed = false; StatusText = "Checking...";
            Background(() =>
            {
                string error; var r = Fetch(LatestUrl, out error);
                App.OnUi(() =>
                {
                    Busy = false; Failed = error != null;
                    bool newer = r != null && IsNewer(r.Version, AppInfo.Version);
                    if (error == null) Available = newer ? r : null;
                    StatusText = error != null ? "Could not check: " + error : newer ? "Version " + r.Version + " is available. You have " + AppInfo.Version + "." : "You have the latest version (checked " + DateTime.Now.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ").";
                    Log.Info("updates", StatusText);
                    if (error == null && ShouldTell(r, AppInfo.Version, Settings.Get("updates.told", "")))
                    {
                        Settings.Set("updates.told", r.Version);   // written first: once per version, even if the app is closed now
                        App.Notify("Version " + r.Version + " is available. Click here to see it.", App.OpenAbout);
                    }
                    if (done != null) done();
                });
            });
        }

        /// <summary>One notice per version: not again for the one the user has been told about.</summary>
        public static bool ShouldTell(ReleaseInfo r, string current, string told) { return r != null && IsNewer(r.Version, current) && r.Version != told; }

        /// <summary>Compares x.y.z by number (1.10.0 is newer than 1.9.0). Anything else is never newer.</summary>
        public static bool IsNewer(string candidate, string current)
        {
            Version a, b;
            return System.Version.TryParse(candidate ?? "", out a) && System.Version.TryParse(current ?? "", out b) && a > b;
        }

        /// <summary>The latest published version, or null with the reason in error.</summary>
        public static ReleaseInfo Fetch(string url, out string error)
        {
            error = null;
            try
            {
                using (var rs = (HttpWebResponse)Request(url, "application/vnd.github+json").GetResponse())
                using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
                {
                    var r = ReleaseInfo.Parse(rd.ReadToEnd());
                    if (r == null) error = "GitHub's answer was not understood.";
                    return r;
                }
            }
            catch (WebException ex)
            {
                var rs = ex.Response as HttpWebResponse;
                error = rs == null ? "no connection to GitHub (" + ex.Status + ")." : rs.StatusCode == HttpStatusCode.NotFound ? "no published version was found on GitHub." : "GitHub refused it (code " + (int)rs.StatusCode + ").";
            }
            catch (Exception ex) { error = ex.Message; }
            return null;
        }

        /// <summary>Downloads the installer, checks it and starts it. The installer asks before it closes the app or changes anything.</summary>
        public static void Install()
        {
            var r = Available; if (Busy || r == null || !r.CanInstall || Paths.IsDevCopy) return;
            Busy = true; Failed = false; StatusText = "Downloading version " + r.Version + "...";
            Background(() =>
            {
                string file = Path.Combine(Folder, r.SetupName), error = Download(r.SetupUrl, r.Sha256, file);
                App.OnUi(() =>
                {
                    Busy = false;
                    if (error == null) try { Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Folder }); } catch (Exception ex) { error = ex.Message; }
                    Failed = error != null;
                    StatusText = error != null ? "Not updated: " + error : "The installer for version " + r.Version + " is open. Follow its steps.";
                    Log.Info("updates", StatusText);
                });
            });
        }

        /// <summary>Null when the file arrived and matches the checksum, otherwise why not; a file that does not match is deleted.</summary>
        public static string Download(string url, string sha256, string file)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string sum;
                using (var rs = Request(url, "application/octet-stream").GetResponse()) using (var s = rs.GetResponseStream()) using (var h = SHA256.Create())
                {
                    using (var f = File.Create(file))
                    {
                        var buf = new byte[81920]; int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (f.Length + n > MaxSetup) throw new InvalidDataException("the download is far too large.");
                            f.Write(buf, 0, n);
                        }
                    }
                    using (var f = File.OpenRead(file)) sum = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "");
                }
                if (sum.Equals(sha256, StringComparison.OrdinalIgnoreCase)) return null;
                File.Delete(file); return "the downloaded file is damaged or was changed. It has been deleted.";
            }
            catch (WebException ex) { Remove(file); return "the download failed (" + ex.Status + ")."; }
            catch (Exception ex) { Remove(file); return ex.Message; }
        }

        static void Remove(string file) { try { File.Delete(file); } catch { } }

        static HttpWebRequest Request(string url, string accept)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;   // an exe built with plain csc starts with old TLS defaults
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = "PC-Setup-Helper"; rq.Accept = accept; rq.Timeout = 20000; rq.ReadWriteTimeout = 30000;
            return rq;
        }

        static void Background(ThreadStart work) { new Thread(work) { IsBackground = true, Name = "updates" }.Start(); }
    }
}
