// Sogou guard: keeps the removed Sogou add-ons (disk cleaner, picture viewer, PDF editor, wallpaper) from coming back,
// and writes every install attempt to logs\sogou-install-attempts.txt. Sogou Pinyin itself is not touched.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KPSH
{
    public class SogouGuardModule : ModuleBase
    {
        public override string Id { get { return "sogouguard"; } }
        public override string Title { get { return "Sogou guard"; } }
        public override string Summary { get { return "Blocks the four removed Sogou add-ons from reinstalling and records every attempt as evidence."; } }
        public override string Glyph { get { return ""; } }

        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        static readonly string ProgData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static readonly string[] LockedFolders = {
            Path.Combine(Local, "kdiskmgr_sogou"), Path.Combine(Local, "kfastpic_sogou"), Path.Combine(Local, "sogoupdf"),
            Path.Combine(Local, "fastpdf_sogou"), Path.Combine(Local, "kwallpaper_sogou"), Path.Combine(Roaming, "kwallpaper_sogou"),
            Path.Combine(ProgData, "fastpdf"), Path.Combine(ProgData, "kwallpaper_sogou") };
        // New top-level folders with names like these are reported (Sogou Pinyin's own folders are excluded).
        static readonly Regex Suspicious = new Regex(@"(?i)(_sogou$|^sogoupdf|^fastpdf|^kingsoft|^kwallpaper|^kfastpic|^kdiskmgr|wallpaper_sogou)");
        static readonly Regex OwnIme = new Regex(@"(?i)^(SogouPY|SogouPY\.users|SogouInput)$");
        static readonly string[] WatchedProcesses = { "SGBizLauncher", "SGDownload", "SGWizard", "PinyinUp", "pdfsdk", "kdiskcleancore", "kpic", "fastpdf", "knupdate" };

        string LogFile { get { return Path.Combine(Paths.LogDir, "sogou-install-attempts.txt"); } }
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Timer poll = new Timer();
        readonly HashSet<int> seenPids = new HashSet<int>();
        readonly HashSet<string> filesReported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> knownUninstall;
        int attempts;

        protected override void OnInit()
        {
            attempts = CountExisting();
            poll.Interval = 5000; poll.Tick += delegate { Poll(); };
        }

        protected override void OnEnable()
        {
            FinishPendingCleanup();
            foreach (var f in LockedFolders) if (LockState(f) == "has files") filesReported.Add(f);   // known leftovers: not an attempt
            knownUninstall = UninstallEntries();
            foreach (var root in new[] { Local, Roaming, ProgData })
            {
                try
                {
                    var w = new FileSystemWatcher(root) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName };
                    w.Created += (s, e) => OnCreated(e.FullPath, e.Name);
                    w.Renamed += (s, e) => OnCreated(e.FullPath, e.Name);
                    w.EnableRaisingEvents = true; watchers.Add(w);
                }
                catch (Exception ex) { Log.Error(Id, "watch " + root, ex); }
            }
            foreach (var pr in Process.GetProcesses()) { try { seenPids.Add(pr.Id); } catch { } }
            poll.Start();
        }

        protected override void OnDisable()
        {
            poll.Stop();
            foreach (var w in watchers) { w.EnableRaisingEvents = false; w.Dispose(); }
            watchers.Clear();
        }

        public override void Shutdown() { OnDisable(); }

        void Record(string what)
        {
            attempts++;
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  #" + attempts + "  " + what;
            try { File.AppendAllText(LogFile, line + "\r\n", Encoding.UTF8); } catch { }
            Log.Info(Id, what);
            App.OnUi(() => { App.Notify("Sogou install attempt blocked/recorded (#" + attempts + ")."); App.RaiseStatusChanged(); });
        }

        int CountExisting()
        {
            try { return File.Exists(LogFile) ? File.ReadAllLines(LogFile).Length : 0; } catch { return 0; }
        }

        void OnCreated(string full, string name)
        {
            if (OwnIme.IsMatch(name) || !Suspicious.IsMatch(name)) return;
            Record("new folder/file appeared: " + full);
        }

        void Poll()
        {
            // 1. processes that push or run add-ons
            foreach (var pr in Process.GetProcesses())
            {
                int id; try { id = pr.Id; } catch { continue; }
                if (seenPids.Contains(id)) continue;
                seenPids.Add(id);
                string name; try { name = pr.ProcessName; } catch { continue; }
                foreach (var w in WatchedProcesses)
                    if (string.Equals(name, w, StringComparison.OrdinalIgnoreCase))
                    {
                        Record("process started: " + name + "  " + CommandLine(id));
                        break;
                    }
            }
            // 2. a locked folder that lost its lock or got content
            foreach (var f in LockedFolders)
            {
                try
                {
                    bool has = Directory.Exists(f) && Directory.GetFileSystemEntries(f).Length > 0;
                    if (has && filesReported.Add(f)) Record("files appeared inside blocked folder " + f);
                    else if (!has) filesReported.Remove(f);
                }
                catch { }
            }
            // 3. new Sogou-published programs in the installed-programs list (checked every minute)
            if (DateTime.Now.Second < 5)
            {
                var now = UninstallEntries();
                foreach (var e in now) if (!knownUninstall.Contains(e)) Record("new installed program registered: " + e);
                knownUninstall = now;
            }
        }

        static string CommandLine(int pid)
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
                    foreach (System.Management.ManagementObject o in s.Get()) return Convert.ToString(o["CommandLine"]);
            }
            catch { }
            return "";
        }

        static HashSet<string> UninstallEntries()
        {
            var set = new HashSet<string>();
            var roots = new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine };
            foreach (var root in roots)
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                    using (var k = root.OpenSubKey(path))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                            using (var e = k.OpenSubKey(sub))
                            {
                                string pub = e == null ? "" : Convert.ToString(e.GetValue("Publisher"));
                                string dn = e == null ? "" : Convert.ToString(e.GetValue("DisplayName"));
                                if (pub.IndexOf("sogou", StringComparison.OrdinalIgnoreCase) >= 0 || sub.IndexOf("sogou", StringComparison.OrdinalIgnoreCase) >= 0)
                                    set.Add(dn + " [" + sub + "]");
                            }
                    }
            return set;
        }

        // ---- folder locks ----
        public static string LockState(string f)
        {
            try
            {
                if (!Directory.Exists(f)) return "missing";
                if (Directory.GetFileSystemEntries(f).Length > 0) return "has files";
                string probe = Path.Combine(f, "probe.tmp");
                try { File.WriteAllText(probe, ""); File.Delete(probe); return "NOT locked"; } catch { return "locked"; }
            }
            catch { return "locked"; }
        }

        static void Icacls(string args)
        {
            var psi = new ProcessStartInfo("icacls.exe", args) { CreateNoWindow = true, UseShellExecute = false };
            using (var p = Process.Start(psi)) p.WaitForExit(15000);
        }

        public void LockAll()
        {
            foreach (var f in LockedFolders)
            {
                string st = LockState(f);
                if (st == "locked") continue;
                if (st == "has files") { try { Directory.Delete(f, true); } catch { Log.Info(Id, "still in use, will retry at next start: " + f); continue; } }
                Directory.CreateDirectory(f);
                Icacls("\"" + f + "\" /deny *S-1-1-0:(OI)(CI)(W,D,DC)");
                Log.Info(Id, "locked " + f + " -> " + LockState(f));
            }
        }

        public static void UnlockAll()
        {
            foreach (var f in LockedFolders) if (Directory.Exists(f)) Icacls("\"" + f + "\" /remove:d *S-1-1-0");
            Log.Info("sogouguard", "all locks removed");
        }

        // The PDF add-on left one menu file loaded in Explorer; it can be deleted after a restart.
        void FinishPendingCleanup()
        {
            try { LockAll(); } catch (Exception ex) { Log.Error(Id, "lock", ex); }
        }

        public override string Status { get { return Enabled ? "Watching. Install attempts recorded: " + attempts : "Off"; } }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Watch and record install attempts", "Checks for the add-ons' programs, new folders and new Sogou-published programs every 5 seconds.", Enabled, v => Enabled = v);
            p.Live(() => "Attempts recorded so far: " + attempts, () => attempts > 0 ? Theme.Warn : Theme.Good);

            p.Section("Blocked install locations");
            var lv = p.Table(new[] { "Folder", "State" }, new[] { 620, 160 }, 230);
            Action fill = () =>
            {
                lv.Items.Clear();
                foreach (var f in LockedFolders)
                {
                    string st = LockState(f);
                    var it = new ListViewItem(new[] { f, st });
                    it.ForeColor = st == "locked" ? Theme.Good : Theme.Bad; lv.Items.Add(it);
                }
            };
            fill();
            p.Buttons("Re-check", fill, "Re-lock all", (Action)(() => { LockAll(); fill(); }),
                      "Open attempt log", (Action)(() => { if (!File.Exists(LogFile)) File.WriteAllText(LogFile, ""); Process.Start("notepad.exe", "\"" + LogFile + "\""); }));
            p.Note("Each location is an empty folder that nobody may write into or delete, so the add-on installers cannot recreate it. " +
                   "Sogou Pinyin keeps working normally. 'sogoupdf' may show 'has files' until the next restart (one menu file was still loaded in Explorer); the app finishes it automatically at start.");

            p.Section("Removed on 7 Dec 2026");
            p.Note("磁盘管理 disk cleaner (kdiskmgr_sogou), 看图 picture viewer (kfastpic_sogou), PDF编辑转换器 PDF editor (sogoupdf + fastpdf_sogou), wallpaper (kwallpaper_sogou), and leftovers in ProgramData. About 1.4 GB freed. " +
                   "Official complaint contacts: ts@sogou-inc.com, IMETS@tencent.com, jiufen@sogou-inc.com (personal-information protection).");
            return p.Panel;
        }
    }
}
