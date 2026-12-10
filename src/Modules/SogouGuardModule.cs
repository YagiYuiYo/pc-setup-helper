// Sogou guard: keeps four Sogou add-ons (disk cleaner, picture viewer, PDF editor, wallpaper) from installing themselves,
// and writes every install attempt to logs\sogou-install-attempts.txt. Sogou Pinyin itself is not touched.
// Files already in the add-ons' folders are only removed when the user asks, and then go to the Recycle Bin.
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
        public override string Summary { get { return "Stops four Sogou add-ons (disk cleaner, picture viewer, PDF editor, wallpaper) from installing themselves and records every attempt. Sogou Pinyin itself keeps working."; } }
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
            try { LockAll(); } catch (Exception ex) { Log.Error(Id, "lock", ex); }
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
            App.OnUi(() => App.RaiseStatusChanged());   // silent: no pop-up; see the Report button on the page
        }

        // ---- report ----
        static readonly Regex LogLine = new Regex(@"^(\d{4}-\d{2}-\d{2}) (\d{2}:\d{2}:\d{2})\s+#\d+\s+(.*)$");

        /// <summary>Groups the attempt log into a short plain-text report: totals, per source, per day.</summary>
        public string BuildReport()
        {
            string[] lines;
            try { lines = File.Exists(LogFile) ? File.ReadAllLines(LogFile, Encoding.UTF8) : new string[0]; } catch (Exception ex) { return "The log could not be read: " + ex.Message; }
            var bySource = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var byDay = new SortedDictionary<string, int>();
            var firstSeen = new Dictionary<string, string>(); var lastSeen = new Dictionary<string, string>();
            int total = 0;
            foreach (var raw in lines)
            {
                var m = LogLine.Match(raw.Trim('\uFEFF', ' '));
                if (!m.Success) continue;
                total++;
                string day = m.Groups[1].Value, when = day + " " + m.Groups[2].Value, src = Source(m.Groups[3].Value);
                int n; bySource[src] = bySource.TryGetValue(src, out n) ? n + 1 : 1;
                byDay[day] = byDay.TryGetValue(day, out n) ? n + 1 : 1;
                if (!firstSeen.ContainsKey(src)) firstSeen[src] = when;
                lastSeen[src] = when;
            }
            var sb = new StringBuilder();
            sb.AppendLine("Sogou guard report  -  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine();
            if (total == 0) { sb.AppendLine("No attempts recorded."); return sb.ToString(); }
            sb.AppendLine("Total attempts recorded: " + total + "  (" + byDay.Count + " day" + (byDay.Count == 1 ? "" : "s") + ")");
            sb.AppendLine();
            sb.AppendLine("By source");
            foreach (var kv in bySource)
                sb.AppendLine("  " + kv.Value.ToString().PadLeft(4) + "  " + kv.Key + "\r\n        first " + firstSeen[kv.Key] + ", last " + lastSeen[kv.Key]);
            sb.AppendLine();
            sb.AppendLine("By day (newest first)");
            var days = new List<string>(byDay.Keys); days.Reverse();
            foreach (var d in days) sb.AppendLine("  " + d + "  " + byDay[d]);
            sb.AppendLine();
            sb.AppendLine("These are only recorded, not blocked. Sogou Pinyin itself is not touched.");
            return sb.ToString();
        }

        // "process started: SGBizLauncher  "...exe" -lappid=tabexpupdate" -> "SGBizLauncher -lappid=tabexpupdate"
        static string Source(string what)
        {
            const string ps = "process started: ";
            if (!what.StartsWith(ps)) { int c = what.IndexOf(':'); return c > 0 ? what.Substring(0, c) : what; }
            string rest = what.Substring(ps.Length);
            int sp = rest.IndexOf(' '); string name = sp < 0 ? rest : rest.Substring(0, sp);
            var arg = Regex.Match(rest, @"-lappid=\S+");
            return arg.Success ? name + " " + arg.Value : name;
        }

        void ShowReport()
        {
            using (var f = new Form { Text = "Sogou guard report", Width = 640, Height = 520, StartPosition = FormStartPosition.CenterScreen, ShowIcon = false, MinimizeBox = false })
            {
                var tb = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
                                       Font = new System.Drawing.Font("Consolas", 10f), BackColor = Theme.Page, Text = BuildReport() };
                tb.Select(0, 0);
                f.Controls.Add(tb);
                f.ShowDialog();
            }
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

        /// <summary>Locks every place that is empty or missing. A folder with files in it is left as it is.</summary>
        public void LockAll() { foreach (var f in LockedFolders) if (LockState(f) != "has files") Lock(f); }

        public static void Lock(string f)
        {
            if (LockState(f) == "locked") return;
            Directory.CreateDirectory(f);
            Icacls("\"" + f + "\" /deny *S-1-1-0:(OI)(CI)(W,D,DC)");
            Log.Info("sogouguard", "locked " + f + " -> " + LockState(f));
        }

        /// <summary>Lifts the locks and removes the empty folders that held them. Folders with files stay.</summary>
        public static void UnlockAll() { foreach (var f in LockedFolders) Unlock(f); Log.Info("sogouguard", "all locks removed"); }

        public static void Unlock(string f)
        {
            if (LockState(f) != "locked") return;
            Icacls("\"" + f + "\" /remove:d *S-1-1-0");
            try { if (Directory.GetFileSystemEntries(f).Length == 0) Directory.Delete(f); } catch (Exception ex) { Log.Error("sogouguard", "unlock " + f, ex); }
        }

        static List<string> WithFiles() { var l = new List<string>(); foreach (var f in LockedFolders) if (LockState(f) == "has files") l.Add(f); return l; }

        /// <summary>Asks, then moves the add-ons' files to the Recycle Bin and locks their folders.</summary>
        void ClearAndLock()
        {
            var found = WithFiles();
            if (found.Count == 0) { LockAll(); MessageBox.Show("None of these folders has files in it. All of them are locked.", App.Name); return; }
            if (MessageBox.Show("Move these folders and everything in them to the Recycle Bin, then lock them?\r\n\r\n" + string.Join("\r\n", found.ToArray()) +
                                "\r\n\r\nThe add-ons they belong to will stop working. Choose No if you use one of them or keep files there.", App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var left = new List<string>();
            foreach (var f in found)
            {
                try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); Log.Info(Id, "moved to the Recycle Bin: " + f); Lock(f); }
                catch (Exception ex) { Log.Error(Id, "clear " + f, ex); left.Add(f); }
            }
            if (left.Count > 0) MessageBox.Show("Still in use, so not cleared:\r\n\r\n" + string.Join("\r\n", left.ToArray()) + "\r\n\r\nRestart the PC and try again.", App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public override string Status { get { return Enabled ? "Watching. Install attempts recorded: " + attempts : "Off"; } }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Block the add-ons and record attempts", "Puts an empty, locked folder in each place listed below and checks every 5 seconds for the add-ons' programs. Attempts are recorded without pop-ups. Switching this off stops the watching; the locks stay until you press Remove all locks.", Enabled, v => Enabled = v);
            p.Live(() => "Attempts recorded so far: " + attempts, () => attempts > 0 ? Theme.Warn : Theme.Good);
            p.Buttons("Report", (Action)ShowReport,
                      "Open attempt log", (Action)(() => { if (!File.Exists(LogFile)) File.WriteAllText(LogFile, ""); Process.Start("notepad.exe", "\"" + LogFile + "\""); }));

            p.Section("Blocked install locations");
            var lv = p.Table(new[] { "Folder", "State" }, new[] { 620, 160 }, 230);
            Action fill = () =>
            {
                lv.Items.Clear();
                foreach (var f in LockedFolders)
                {
                    string st = LockState(f);
                    var it = new ListViewItem(new[] { f, st });
                    it.ForeColor = st == "locked" ? Theme.Good : Enabled ? Theme.Bad : Theme.Muted; lv.Items.Add(it);
                }
            };
            fill(); bool shownFor = Enabled;
            App.StatusChanged += () => App.OnUi(() => { if (!lv.IsDisposed && shownFor != Enabled) { shownFor = Enabled; fill(); } });
            p.Buttons("Check again", fill, "Lock all empty ones", (Action)(() => { LockAll(); fill(); }), "Clear and lock...", (Action)(() => { ClearAndLock(); fill(); }),
                      "Remove all locks", (Action)(() =>
                      {
                          if (Enabled) { MessageBox.Show("Switch the guard off first (at the top of this page); while it is on it puts the locks back.", App.Name); return; }
                          UnlockAll(); fill();
                      }));
            p.Note("Each location is an empty folder that nobody may write into or delete, so the add-on installers cannot recreate it. " +
                   "A place that shows 'has files' already holds an add-on and is left alone until you press Clear and lock; its files then go to the Recycle Bin.");

            p.Section("What is blocked");
            p.Note("磁盘管理 disk cleaner (kdiskmgr_sogou), 看图 picture viewer (kfastpic_sogou), PDF编辑转换器 PDF editor (sogoupdf, fastpdf_sogou) and wallpaper (kwallpaper_sogou).");
            return p.Panel;
        }
    }
}
