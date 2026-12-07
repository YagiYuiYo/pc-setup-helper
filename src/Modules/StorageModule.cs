// Storage: where the space on every drive goes (see docs/decisions/ADR-0003). Phase 1 = read-only scan and inventory;
// phase 2 = cleanup rules (rules\storage-rules.json), space by category, drive roles and suggestions with presets.
// Nothing on this page changes the PC; "Administrator details" runs a read-only script with one UAC prompt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using KPSH.Storage;

namespace KPSH
{
    public class StorageModule : ModuleBase
    {
        public override string Id { get { return "storage"; } }
        public override string Title { get { return "Storage"; } }
        public override string Summary { get { return "Where the space on every drive goes: folders, large files, programs, games and Windows' own files. Scanning only reads; it changes nothing."; } }
        public override string Glyph { get { return ""; } }
        public override bool CanDisable { get { return false; } }

        StorageReport report;
        bool loaded, scanning;
        readonly ScanProgress progress = new ScanProgress();
        string stage = "";
        DateTime stageSince;
        /// <summary>Raised on the UI thread when a scan finishes, administrator details arrive or the suggestions change.</summary>
        public event Action Updated;

        // Phase 2: rule catalogue, what it finds on this PC, and the suggestions built from it
        RuleCatalog catalog;
        string catalogError = "";
        Detection detection;
        PathTokens tokens;
        Recommendation rec;
        bool detecting;

        string Preset { get { string v = Settings.Get("storage.preset", "balanced"); return RuleCatalog.Presets.Contains(v) ? v : "balanced"; } }
        string RolePreset { get { return Settings.Get("storage.rolePreset", "auto"); } }

        void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            report = Scanner.Load();
            if (report != null) StartDetect();
        }

        void LoadCatalog()
        {
            if (catalog != null) return;
            try
            {
                var c = RuleCatalog.Load(RuleCatalog.DefaultFile);
                var errors = c.Validate();
                if (errors.Count > 0) { catalogError = string.Join("; ", errors.ToArray()); Log.Info(Id, "rule file problems: " + catalogError); return; }
                catalog = c; catalogError = "";
            }
            catch (Exception ex) { catalogError = ex.Message; Log.Error(Id, "load rules", ex); }
        }

        /// <summary>Applies the cleanup rules to this PC on a worker thread (only reads), then rebuilds the suggestions.</summary>
        public void StartDetect()
        {
            if (detecting || report == null) return;
            LoadCatalog();
            if (catalog == null) { Raise(); return; }
            detecting = true;
            var r = report; var cat = catalog;
            var t = new Thread(() =>
            {
                Detection d = null; PathTokens k = null;
                try { k = PathTokens.ThisPc(r); d = Classifier.Detect(cat, k, r, null); }
                catch (Exception ex) { Log.Error(Id, "check rules", ex); }
                App.OnUi(() =>
                {
                    detecting = false;
                    if (d != null && r == report)
                    {
                        detection = d; tokens = k; Recommend();
                        Log.Info(Id, "rules checked: " + d.Findings.Count + " found, " + d.Skipped.Count + " skipped (protected or already linked), " + d.AdminPaths.Count + " need administrator details");
                    }
                    Raise();
                });
            }, 64 * 1024 * 1024) { IsBackground = true, Name = "storage-rules" };
            t.Start();
        }

        void Recommend()
        {
            rec = null;
            if (detection == null || report == null || catalog == null) return;
            try { rec = Recommender.Build(catalog, tokens, report, detection, RolePreset, DateTime.Now); }
            catch (Exception ex) { Log.Error(Id, "suggestions", ex); }
        }

        public override string Status
        {
            get
            {
                if (scanning) return "Scanning: " + stage;
                if (report == null) return "Not scanned yet";
                string sys = report.Space.SystemDrive;
                long[] s;
                string free = report.DriveSpace.TryGetValue(sys, out s) ? ", " + sys + " " + Fmt.Bytes(s[1]) + " free" : "";
                return "Scanned " + report.ScannedAt.ToString("d MMM HH:mm") + free;
            }
        }

        // ---------- actions ----------
        public void StartScan()
        {
            if (scanning) return;
            scanning = true; progress.Cancel = false; progress.Files = 0; progress.Bytes = 0; stage = "starting"; stageSince = DateTime.Now;
            Log.Info(Id, "scan started");
            var t = new Thread(() =>
            {
                StorageReport r = null;
                try { r = Scanner.Run(progress, s => { stage = s; }); }
                catch (Exception ex) { Log.Error(Id, "scan", ex); }
                App.OnUi(() =>
                {
                    scanning = false;
                    if (r != null && !progress.Cancel)
                    {
                        report = r; loaded = true; Scanner.Save(r);
                        Log.Info(Id, "scan done in " + (r.DurationMs / 1000) + " s: " + r.Drives.Count + " drives, " + r.Programs.Count + " programs, " + r.Games.Count + " games");
                        detection = null; rec = null; StartDetect();
                    }
                    else Log.Info(Id, "scan cancelled");
                    Raise();
                });
            }, 64 * 1024 * 1024) { IsBackground = true, Name = "storage-scan" };
            t.Start();
            App.RaiseStatusChanged();
        }

        public void CancelScan() { if (scanning) progress.Cancel = true; }

        /// <summary>Runs the read-only administrator script with one UAC prompt, then reads its result.</summary>
        public void CollectAdminDetails(Label status)
        {
            string ps1 = Path.Combine(Paths.ScriptDir, "storage-admin-details.ps1");
            string outFile = Inventory.AdminFile;
            // rule folders a normal user cannot read: the script measures them (it only reads)
            string pathsFile = Path.Combine(Paths.DataDir, "storage-admin-paths.txt");
            try { File.WriteAllLines(pathsFile, detection != null ? detection.AdminPaths.Distinct().ToArray() : new string[0], new System.Text.UTF8Encoding(false)); }
            catch (Exception ex) { Log.Error(Id, "write admin paths", ex); }
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\" -Out \"" + outFile + "\" -Paths \"" + pathsFile + "\"")
                      { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            Process proc;
            try { proc = Process.Start(psi); }
            catch (Exception ex) { Log.Error(Id, "administrator details (permission declined?)", ex); status.Text = "Not collected: administrator permission was not given."; return; }
            status.Text = "Collecting administrator details (the component-store check can take a few minutes)...";
            Log.Info(Id, "administrator details started");
            var t = new Thread(() =>
            {
                try { proc.WaitForExit(15 * 60 * 1000); } catch { }
                App.OnUi(() =>
                {
                    if (report != null) Scanner.AttachAdmin(report);
                    bool ok = File.Exists(outFile) && File.GetLastWriteTime(outFile) > DateTime.Now.AddMinutes(-20);
                    status.Text = ok ? "Administrator details collected " + DateTime.Now.ToString("HH:mm") + "." : "Administrator details could not be collected; see logs\\app.log.";
                    Log.Info(Id, ok ? "administrator details collected" : "administrator details missing");
                    Raise();
                    if (ok) StartDetect();
                });
            }) { IsBackground = true };
            t.Start();
        }

        void Raise() { var h = Updated; if (h != null) h(); App.RaiseStatusChanged(); }

        // ---------- pages ----------
        public override Control CreatePage()
        {
            EnsureLoaded();
            var tabs = new SubTabs();
            tabs.Add("Overview", () => Rebuilding(OverviewPage));
            tabs.Add("Suggestions", () => Rebuilding(SuggestionsPage));
            tabs.Add("Folders & files", () => Rebuilding(FoldersPage));
            tabs.Add("Programs & games", () => Rebuilding(ProgramsPage));
            tabs.Add("Windows space", () => Rebuilding(WindowsPage));
            return tabs;
        }

        /// <summary>A panel that can hold the keyboard focus while its page is rebuilt, so a key press never lands on another control.</summary>
        class HostPanel : Panel
        {
            public HostPanel() { SetStyle(ControlStyles.Selectable, true); TabStop = false; }
        }

        Control Rebuilding(Func<Control> build)
        {
            var host = new HostPanel { Dock = DockStyle.Fill, BackColor = Theme.Page };
            Action fill = () =>
            {
                if (host.IsDisposed) return;
                bool hadFocus = host.ContainsFocus;
                var oldScroll = host.Controls.Count > 0 && host.Controls[0] is ScrollableControl ? ((ScrollableControl)host.Controls[0]).AutoScrollPosition : Point.Empty;
                if (hadFocus) host.Focus();
                host.SuspendLayout();
                while (host.Controls.Count > 0) { var old = host.Controls[0]; host.Controls.Remove(old); old.Dispose(); }
                var c = build(); c.Dock = DockStyle.Fill; host.Controls.Add(c);
                host.ResumeLayout();
                // keep the reader where they were (AutoScrollPosition reads negative, is set positive)
                var sc = c as ScrollableControl;
                if (sc != null && oldScroll != Point.Empty) sc.AutoScrollPosition = new Point(-oldScroll.X, -oldScroll.Y);
            };
            fill();
            Action onUpdate = () => fill();
            Updated += onUpdate;
            host.Disposed += delegate { Updated -= onUpdate; };
            return host;
        }

        static ListViewItem Row(params string[] cells) { return new ListViewItem(cells); }
        static string Cap(string s) { return string.IsNullOrEmpty(s) ? "Link" : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        Control OverviewPage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Live(() =>
            {
                if (scanning)
                    return "Scanning (" + (int)(DateTime.Now - stageSince).TotalSeconds + " s): " + stage + "   -   " + progress.Files.ToString("N0") + " files, " + Fmt.Bytes(progress.Bytes);
                return report == null ? "Not scanned yet. A full scan of all drives takes a few minutes." :
                       "Last scan " + report.ScannedAt.ToString("d MMM yyyy HH:mm") + " (" + (report.DurationMs / 1000) + " s).";
            }, () => scanning ? Theme.Accent : report == null ? Theme.Muted : Theme.Good);
            Label adminStatus = null;
            p.Buttons("Scan all drives", (Action)StartScan, "Stop", (Action)CancelScan,
                      "Administrator details", (Action)(() => CollectAdminDetails(adminStatus)));
            adminStatus = p.Note(report != null && report.Admin != null ? "Administrator details from " + report.Admin.CollectedAt.ToString("d MMM HH:mm") + "." :
                                 "Administrator details (program last-run dates, disk wear, shadow copies, component store, search index, old Store app versions) need one administrator prompt. The script only reads.");

            OverviewBody(p);
            return p.Panel;
        }

        void OverviewBody(PageBuilder p)
        {
            if (report == null) { p.Note("Press 'Scan all drives' to start."); return; }

            p.Section("Drive map");
            int rows = report.Disks.Sum(d => d.Partitions.Count) + report.Disks.Count;
            var lv = p.Table(new[] { "Drive / partition", "Kind", "File system", "Size", "Used", "Free", "Used %" }, new[] { 200, 130, 110, 100, 100, 100, 90 }, 34 + rows * 21);
            lv.ShowGroups = true;
            foreach (var d in report.Disks)
            {
                string extra = d.Wear >= 0 ? ", wear " + d.Wear + " %" : "";
                if (d.PowerOnHours >= 0) extra += ", " + d.PowerOnHours.ToString("N0") + " h powered on";
                if (d.Temperature > 0) extra += ", " + d.Temperature + " C";
                var g = new ListViewGroup("Disk " + d.DeviceId + ":  " + d.Model + "  -  " + d.BusType + " " + d.MediaType + ", " + Fmt.Bytes(d.Size) + ", " + d.Health + extra);
                lv.Groups.Add(g);
                foreach (var part in d.Partitions)
                {
                    long used = part.Free >= 0 ? part.Size - part.Free : -1;
                    var it = Row(part.Letter.Length > 0 ? part.Letter + (part.Label.Length > 0 ? "  " + part.Label : "") : "(no letter)",
                                 part.Kind + (part.IsBoot ? ", Windows" : ""), part.FileSystem, Fmt.Bytes(part.Size), Fmt.Bytes(used), Fmt.Bytes(part.Free),
                                 used >= 0 && part.Size > 0 ? (100 * used / part.Size) + " %" : "-");
                    it.Group = g;
                    if (part.Size > 0 && part.Free >= 0 && part.Free < part.Size / 10) it.ForeColor = Theme.Bad;
                    else if (part.Letter.Length == 0) it.ForeColor = Theme.Muted;
                    lv.Items.Add(it);
                }
            }
            p.Note("Red = less than 10 % free. Disk wear, temperature and hours appear after 'Administrator details'.");

            p.Section("Space by type");
            var letters = report.Drives.Select(d => d.Root.Substring(0, 2)).ToList();
            var cols = new List<string> { "Type" }; cols.AddRange(letters); cols.Add("All drives");
            var widths = new List<int> { 220 }; widths.AddRange(letters.Select(l => 100)); widths.Add(110);
            var types = p.Table(cols.ToArray(), widths.ToArray(), 34 + (FileTypes.Order.Length + 1) * 21);
            var byType = new Dictionary<string, long[]>();
            foreach (var t in FileTypes.Order) byType[t] = new long[letters.Count + 1];
            for (int i = 0; i < report.Drives.Count; i++)
                foreach (var e in report.Drives[i].Extensions)
                {
                    var a = byType[FileTypes.Of(e.Ext)]; a[i] += e.Bytes; a[letters.Count] += e.Bytes;
                }
            foreach (var t in FileTypes.Order)
            {
                var cells = new List<string> { t }; cells.AddRange(byType[t].Select(Fmt.Bytes));
                types.Items.Add(Row(cells.ToArray()));
            }
            var cloud = new List<string> { "In the cloud only (not on disk)" }; cloud.AddRange(report.Drives.Select(d => Fmt.Bytes(d.CloudBytes))); cloud.Add(Fmt.Bytes(report.Drives.Sum(d => d.CloudBytes)));
            types.Items.Add(new ListViewItem(cloud.ToArray()) { ForeColor = Theme.Muted });

            string sys = report.Space.SystemDrive;
            var sd = report.Drive(sys);
            long usedSys = report.Used(sys);
            if (sd != null && usedSys > 0 && sd.Bytes > usedSys)
                p.Note("On " + sys + " the files add up to " + Fmt.Bytes(sd.Bytes) + ", more than the " + Fmt.Bytes(usedSys) + " actually used: Windows keeps one copy of many system files " +
                       "and links it from both WinSxS and System32 (hard links), so they are counted twice. Use folder totals to compare, not to add up.");
            int denied = report.Drives.Sum(d => d.Denied.Count), links = report.Drives.Sum(d => d.Links.Count);
            p.Note(denied + " folders could not be read (protected by Windows) and " + links + " links were not followed, so nothing is counted twice. See 'Folders & files'.");
        }

        // ---------- Suggestions (phase 2: look only) ----------

        static readonly string[] PresetNames = { "Minimal", "Balanced", "Aggressive" };

        static ComboBox Combo(IEnumerable<string> items, int selected)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Margin = new Padding(0, 0, 16, 0) };
            int w = 120;
            foreach (var s in items) { c.Items.Add(s); w = Math.Max(w, TextRenderer.MeasureText(s, Theme.Body).Width + 40); }
            c.Width = w;
            if (selected >= 0 && selected < c.Items.Count) c.SelectedIndex = selected;
            return c;
        }

        static Label BarLabel(string text)
        {
            return new Label { UseMnemonic = false, Text = text, Font = Theme.Body, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 6, 6, 0) };
        }

        Control SuggestionsPage()
        {
            var p = new PageBuilder();
            p.Header("Suggestions", "What could free space, and a role for each drive. This page only suggests: nothing is changed. Carrying out a plan comes in a later version, and always asks you first.");
            if (report == null) { p.Note("Scan first (Overview tab)."); return p.Panel; }
            if (catalog == null && catalogError.Length > 0)
            {
                p.Note("The rule file (rules\\storage-rules.json) has a problem, so nothing is suggested: " + catalogError).ForeColor = Theme.Bad;
                return p.Panel;
            }
            p.Live(() => detecting ? "Checking the cleanup rules..." : detection == null ? "Not checked yet." :
                         "Checked " + detection.At.ToString("d MMM HH:mm") + ": " + (rec != null ? rec.Suggestions.Count : 0) + " suggestions.",
                   () => detecting ? Theme.Accent : Theme.Good);

            // preset and role preset
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 4) };
            var preset = Combo(PresetNames, Array.IndexOf(RuleCatalog.Presets, Preset));
            preset.SelectionChangeCommitted += delegate
            {
                Settings.Set("storage.preset", RuleCatalog.Presets[preset.SelectedIndex]);
                App.OnUi(Raise);
            };
            bar.Controls.Add(BarLabel("Preset:")); bar.Controls.Add(preset);
            bar.Controls.Add(PageBuilder.MakeButton("Check again", StartDetect));
            p.Panel.Controls.Add(bar);
            if (rec == null || catalog == null) { p.Note(detecting ? "One moment..." : "No suggestions yet."); return p.Panel; }

            string presetId = Preset;
            Func<Suggestion, string> choice = s => s.Choice(presetId);
            string sys = report.Space.SystemDrive;
            var proj = Recommender.Project(rec.Suggestions, choice, false);
            long gain, free = report.DriveSpace.ContainsKey(sys) ? report.DriveSpace[sys][1] : -1;
            proj.TryGetValue(sys, out gain);
            Func<long, string> nb = b => Fmt.Bytes(b).Replace(' ', ' ');   // a size never breaks across lines
            var head = p.Note("With " + PresetNames[Array.IndexOf(RuleCatalog.Presets, presetId)] + ", " + sys + " would go from " + nb(free) + " free to about " +
                              nb(free + gain) + " free (" + nb(gain) + " freed).");
            head.Font = Theme.Bold; head.ForeColor = Theme.Text;
            var others = proj.Where(kv => !kv.Key.Equals(sys, StringComparison.OrdinalIgnoreCase) && Math.Abs(kv.Value) >= 1L << 20).OrderBy(kv => kv.Key)
                             .Select(kv => kv.Key + " " + (kv.Value > 0 ? "frees " + nb(kv.Value) : "takes " + nb(-kv.Value))).ToArray();
            if (others.Length > 0) p.Note("Other drives: " + string.Join(", ", others) + ".").ForeColor = Theme.Text;
            p.Note("Minimal: only things that are safe to remove. Balanced: also caches, Windows settings that can be changed back, and moving app data. " +
                   "Aggressive: also steps that cannot be undone (component reset base) and old installers. Uninstalling is never chosen for you.");

            // suggestions, grouped by section
            p.Section("Suggestions");
            var lv = p.Table(new[] { "Item", "Size", "Choice", "Frees", "Risk", "Where" }, new[] { 260, 95, 230, 80, 70, 300 }, 120, 5);
            lv.ShowGroups = true;
            var groups = new Dictionary<string, ListViewGroup>();
            foreach (var sec in catalog.Sections) { var g = new ListViewGroup(sec.Name); groups[sec.Id] = g; lv.Groups.Add(g); }
            int rows = 0;
            foreach (var sec in catalog.Sections)
                foreach (var s in rec.Suggestions.Where(x => x.Section == sec.Id).OrderByDescending(x => x.ReclaimOf(choice(x))).ThenByDescending(x => x.Bytes))
                {
                    var a = s.Action(choice(s));
                    long frees = s.ReclaimOf(choice(s));
                    string where = s.Path + (s.Paths.Count > 1 ? "  (" + s.Paths.Count + " folders)" : "") + (s.Target.Length > 0 ? "  ->  " + s.Target : "");
                    var it = Row(s.Title, s.NeedsAdmin ? "needs admin" : Fmt.Bytes(s.Bytes), a != null ? a.Label : "Keep",
                                 s.NeedsAdmin ? "-" : a != null && a.Kind == "manual" ? "by hand" : frees > 0 ? Fmt.Bytes(frees) : "-", Cap(s.Risk), where);
                    it.Group = groups[sec.Id]; it.Tag = s;
                    if (s.NeedsAdmin || a == null || a.Kind == "keep") it.ForeColor = Theme.Muted;
                    else if (s.Risk == "high") it.ForeColor = Theme.Bad;
                    lv.Items.Add(it); rows++;
                }
            lv.Height = Math.Min(520, 34 + rows * 21 + catalog.Sections.Count * 34);
            foreach (var g in groups.Values.Where(g => g.Items.Count == 0).ToList()) lv.Groups.Remove(g);

            var details = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = Theme.Body, Height = 170, BackColor = Theme.Card,
                                        BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 8),
                                        Text = "Select a suggestion to see why it is suggested and what each option does. Double-click to open its folder." };
            p.Full(details);
            lv.SelectedIndexChanged += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                var s = lv.SelectedItems[0].Tag as Suggestion;
                if (s != null) details.Text = Details(s, presetId);
            };
            lv.DoubleClick += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                var s = lv.SelectedItems[0].Tag as Suggestion;
                if (s == null) return;
                string path = Directory.Exists(s.Path) ? s.Path : Path.GetDirectoryName(s.Path);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
            };

            // manual steps
            var steps = Recommender.ManualSteps(rec.Suggestions, choice);
            p.Section("Steps to do by hand");
            for (int i = 0; i < steps.Count; i++) p.Note((i + 1) + ".  " + steps[i]).ForeColor = Theme.Text;

            // space by category
            p.Section("Space by category");
            var letters = rec.Categories.Keys.OrderBy(x => x).ToList();
            var cols = new List<string> { "Category" }; cols.AddRange(letters); cols.Add("All drives");
            var widths = new List<int> { 220 }; widths.AddRange(letters.Select(l => 100)); widths.Add(110);
            var ct = p.Table(cols.ToArray(), widths.ToArray(), 34 + catalog.Categories.Count * 21, 0);
            foreach (var c in catalog.Categories)
            {
                var cells = new List<string> { c.Name };
                long all = 0;
                foreach (var l in letters) { long v; rec.Categories[l].TryGetValue(c.Id, out v); all += v; cells.Add(Fmt.Bytes(v)); }
                cells.Add(Fmt.Bytes(all));
                ct.Items.Add(Row(cells.ToArray()));
            }
            p.Note("Each drive adds up to the space Windows reports as used. Files counted twice through hard links (WinSxS) are taken off 'Windows'; " +
                   "space the scan could not see (protected folders, file-system data) is under 'Other'.");

            // drive roles
            p.Section("Drive roles");
            var rbar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 4) };
            var rp = Combo(catalog.RolePresets.Select(x => x.Name), catalog.RolePresets.FindIndex(x => x.Id == RolePreset));
            if (rp.SelectedIndex < 0 && rp.Items.Count > 0) rp.SelectedIndex = 0;
            rp.SelectionChangeCommitted += delegate
            {
                Settings.Set("storage.rolePreset", catalog.RolePresets[rp.SelectedIndex].Id);
                App.OnUi(() => { Recommend(); Raise(); });
            };
            rbar.Controls.Add(BarLabel("Roles:")); rbar.Controls.Add(rp);
            p.Panel.Controls.Add(rbar);
            var rt = p.Table(new[] { "Drive", "Role", "Free", "Disk" }, new[] { 60, 300, 90, 300 }, 34 + rec.Roles.Count * 21, 3);
            foreach (var r in rec.Roles)
            {
                var it = Row(r.Letter, r.RoleName, Fmt.Bytes(r.Free), r.Disk);
                if (r.Warning.Length > 0) it.ForeColor = Theme.Bad;
                rt.Items.Add(it);
            }
            foreach (var r in rec.Roles)
            {
                p.Note(r.Letter + "  " + r.Reason).ForeColor = Theme.Text;
                if (r.Warning.Length > 0) p.Note(r.Letter + "  " + r.Warning).ForeColor = Theme.Bad;
            }
            foreach (var n in rec.Notes) p.Note(n);
            return p.Panel;
        }

        string Details(Suggestion s, string presetId)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(s.Title + "  (" + (s.NeedsAdmin ? "size needs administrator details" : Fmt.Bytes(s.Bytes)) + ", risk: " + s.Risk + ")");
            sb.AppendLine(s.Why);
            if (s.Note.Length > 0) sb.AppendLine(s.Note);
            sb.AppendLine();
            sb.AppendLine("Where: " + s.Path);
            foreach (var x in s.Paths.Take(12)) if (x != s.Path) sb.AppendLine("   " + x);
            if (s.Paths.Count > 12) sb.AppendLine("   ... and " + (s.Paths.Count - 12) + " more");
            if (s.Target.Length > 0) sb.AppendLine("Would move to: " + s.Target + " (a junction at the old place points there)");
            sb.AppendLine();
            sb.AppendLine("Options (" + PresetNames[Array.IndexOf(RuleCatalog.Presets, presetId)] + " picks: " + (s.Action(s.Choice(presetId)) ?? s.Actions[0]).Label + "):");
            foreach (var a in s.Actions)
            {
                long f = s.ReclaimOf(a.Id);
                sb.AppendLine("  - " + a.Label + (a.Kind == "keep" ? "" : a.Kind == "manual" ? " (you do this yourself)" :
                              " (frees " + Fmt.Bytes(f) + "; " + (a.Reversible ? "can be undone" : "cannot be undone") + ")") + (a.Note.Length > 0 ? ". " + a.Note : ""));
            }
            if (s.Processes.Count > 0) sb.AppendLine("Close first: " + string.Join(", ", s.Processes.ToArray()));
            if (s.Manual.Length > 0) sb.AppendLine("By hand: " + s.Manual);
            return sb.ToString().TrimEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        Control FoldersPage()
        {
            var p = new PageBuilder();
            p.Header("Folders & files", "Largest folders and files on each drive. Double-click a row to open it in File Explorer.");
            if (report == null || report.Drives.Count == 0) { p.Note("Scan first (Overview tab)."); return p.Panel; }
            var pick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Width = 220, Margin = new Padding(0, 4, 0, 8) };
            foreach (var d in report.Drives) pick.Items.Add(d.Root.Substring(0, 2) + "   (" + Fmt.Bytes(d.Bytes) + " in " + d.Files.ToString("N0") + " files)");
            p.Panel.Controls.Add(pick);

            p.Section("Largest folders");
            var folders = p.Table(new[] { "Folder", "Size", "Cloud only", "Files", "Last change" }, new[] { 560, 80, 90, 80, 100 }, 360, 0);
            p.Section("Large files (500 MB and more)");
            var files = p.Table(new[] { "File", "Size", "Last change" }, new[] { 660, 80, 100 }, 240, 0);
            p.Section("Not counted");
            var other = p.Table(new[] { "Path", "Why" }, new[] { 620, 200 }, 180, 0);

            Action fill = () =>
            {
                var d = report.Drives[Math.Max(0, pick.SelectedIndex)];
                folders.BeginUpdate(); folders.Items.Clear();
                foreach (var f in d.FolderStats.Where(f => f.Depth > 0).Take(400))
                    folders.Items.Add(new ListViewItem(new[] { new string(' ', (f.Depth - 1) * 3) + f.Path, Fmt.Bytes(f.Bytes), f.CloudBytes > 0 ? Fmt.Bytes(f.CloudBytes) : "", f.Files.ToString("N0"), Fmt.Date(f.LastWrite) }) { Tag = f.Path });
                folders.EndUpdate();
                files.BeginUpdate(); files.Items.Clear();
                foreach (var f in d.BigFiles) files.Items.Add(new ListViewItem(new[] { f.Path, Fmt.Bytes(f.Bytes), Fmt.Date(f.LastWrite) }) { Tag = Path.GetDirectoryName(f.Path) });
                files.EndUpdate();
                other.BeginUpdate(); other.Items.Clear();
                foreach (var l in d.Links.Take(300)) other.Items.Add(new ListViewItem(new[] { l.Path, Cap(l.Kind) }) { Tag = Path.GetDirectoryName(l.Path) });
                foreach (var x in d.Denied.Take(300)) other.Items.Add(new ListViewItem(new[] { x, "Access denied" }) { ForeColor = Theme.Muted });
                other.EndUpdate();
            };
            pick.SelectedIndexChanged += delegate { fill(); };
            pick.SelectedIndex = 0;
            foreach (var lv in new[] { folders, files, other })
            {
                var v = lv;
                v.DoubleClick += delegate
                {
                    if (v.SelectedItems.Count == 0) return;
                    var path = v.SelectedItems[0].Tag as string;
                    if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
                };
            }
            p.Note("Folders are listed four levels deep on the system drive and three elsewhere, largest first; deeper folders are included in their parents' sizes. " +
                   "'Cloud only' is OneDrive (or similar) content that is not stored on this PC and was not downloaded by the scan. 'Not counted' lists links, which the scan does not follow so nothing is counted twice, and folders Windows would not let it read.");
            return p.Panel;
        }

        Control ProgramsPage()
        {
            var p = new PageBuilder();
            p.Header("Programs & games", "Installed programs with their real folder size, Store apps, and Steam / Epic games.");
            if (report == null) { p.Note("Scan first (Overview tab)."); return p.Panel; }
            bool prefetch = report.Admin != null && report.Admin.Prefetch.Count > 0;

            p.Section("Programs (" + report.Programs.Count + ")");
            var lv = p.Table(new[] { "Program", "Publisher", "Size", "Folder", "Last run", "Installed" }, new[] { 240, 150, 80, 330, 90, 90 }, 380, 3);
            foreach (var g in report.Programs.OrderByDescending(x => x.Bytes))
            {
                string inst = g.InstallDate != null && g.InstallDate.Length == 8 ? g.InstallDate.Substring(0, 4) + "-" + g.InstallDate.Substring(4, 2) + "-" + g.InstallDate.Substring(6) : "-";
                var it = new ListViewItem(new[] { g.Name, g.Publisher ?? "", g.Bytes >= 0 ? Fmt.Bytes(g.Bytes) : (g.RegistrySizeKb > 0 ? "~" + Fmt.Bytes(g.RegistrySizeKb * 1024) : "-"),
                                                  g.Location.Length > 0 ? g.Location : "(not found)", prefetch ? Fmt.Date(g.LastRun) : "needs admin", inst });
                if (g.Location.Length == 0) it.ForeColor = Theme.Muted;
                lv.Items.Add(it);
            }
            p.Note("Size is measured on disk; '~' means only the installer's own estimate was available. 'Last run' comes from Windows' Prefetch records " +
                   (prefetch ? "(they cover roughly the last few months; '-' = no record in that time)." : "and needs 'Administrator details' on the Overview tab."));

            p.Section("Store apps (" + report.StoreApps.Count + ")");
            var sa = p.Table(new[] { "App", "Version", "Size", "Folder" }, new[] { 260, 150, 80, 460 }, 220);
            foreach (var a in report.StoreApps.OrderByDescending(x => x.Bytes))
                sa.Items.Add(Row(a.Name, a.Version, Fmt.Bytes(a.Bytes), a.Location ?? ""));

            p.Section("Games (" + report.Games.Count + ")");
            var gl = p.Table(new[] { "Game", "Store", "Size", "Last played", "Folder" }, new[] { 260, 70, 80, 100, 460 }, 220);
            foreach (var g in report.Games.OrderByDescending(x => x.Bytes))
                gl.Items.Add(Row(g.Name, g.Store, Fmt.Bytes(g.Bytes), Fmt.Date(g.LastPlayed), g.Folder ?? ""));
            if (report.Games.Count == 0) p.Note("No Steam or Epic library found.");
            return p.Panel;
        }

        Control WindowsPage()
        {
            var p = new PageBuilder();
            p.Header("Windows space", "Space Windows keeps for itself: page file, hibernation, reserved storage, restore points and the component store.");
            if (report == null) { p.Note("Scan first (Overview tab)."); return p.Panel; }
            var s = report.Space;
            var lv = p.Table(new[] { "Item", "Value" }, new[] { 260, 640 }, 40 + 16 * 22);
            Func<int, string> onOff = v => v == 1 ? "On" : v == 0 ? "Off" : "Unknown";
            lv.Items.Add(Row("Page file", s.PagefileAutomatic ? "Managed by Windows" : "Set by hand: " + string.Join("; ", s.PagingFiles.ToArray())));
            foreach (var u in s.PagefileUsage) lv.Items.Add(Row("   in use", u));
            lv.Items.Add(Row("pagefile.sys on " + s.SystemDrive, Fmt.Bytes(s.PagefileBytes)));
            lv.Items.Add(Row("swapfile.sys on " + s.SystemDrive, Fmt.Bytes(s.SwapfileBytes)));
            lv.Items.Add(Row("Hibernation", onOff(s.HibernateEnabled) + (s.HiberFileType == 1 ? " (reduced: Fast Startup only)" : s.HiberFileType == 2 ? " (full)" : "")));
            lv.Items.Add(Row("hiberfil.sys", Fmt.Bytes(s.HiberfilBytes)));
            lv.Items.Add(Row("Fast Startup", onOff(s.FastStartup)));
            lv.Items.Add(Row("MEMORY.DMP (crash dump)", s.MemoryDumpBytes >= 0 ? Fmt.Bytes(s.MemoryDumpBytes) : "none"));
            foreach (var kv in s.ShellFolders) lv.Items.Add(Row(kv.Key + " folder", kv.Value));
            foreach (var f in s.OneDriveFolders) lv.Items.Add(Row("OneDrive folder", f));

            var a = report.Admin;
            p.Section("Administrator details");
            if (a == null) p.Note("Not collected yet: press 'Administrator details' on the Overview tab (one administrator prompt; the script only reads).");
            else
            {
                p.Note("Collected " + a.CollectedAt.ToString("d MMM yyyy HH:mm") + ".");
                Block(p, "Reserved storage", a.ReservedStorage);
                Block(p, "Restore points and shadow copies", a.ShadowStorage);
                Block(p, "Component store (WinSxS)", a.ComponentStore);
            }
            Block(p, "Sleep states (powercfg /a)", s.PowercfgA);
            return p.Panel;
        }

        static void Block(PageBuilder p, string title, string text)
        {
            p.Section(title);
            var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0 && !l.StartsWith("Deployment Image") && !l.StartsWith("Version:") && !l.StartsWith("Image Version")).ToArray();
            var tb = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new System.Drawing.Font("Consolas", 9.5f), BackColor = Theme.Card,
                                   Text = lines.Length == 0 ? "(no output)" : string.Join("\r\n", lines), Height = Math.Min(260, 24 + lines.Length * 17), WordWrap = true };
            p.Full(tb);
        }
    }
}
