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
        // Phase 3: the recommendation for this PC and the owner's plan (data\storage-plan.json)
        Advice advice;
        PlanState plan;
        // Phases 4 and 5: the plan as a script, its last dry run and its last real run
        bool busy, running;
        string dryRunOutput = "", dryRunWhat = "plan", dryRunSignature, runOutput = "", runWhat = "plan", runStamp = "";
        DateTime dryRunAt, runAt;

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
            rec = null; advice = null;
            if (detection == null || report == null || catalog == null) return;
            try { rec = Recommender.Build(catalog, tokens, report, detection, RolePreset, DateTime.Now); }
            catch (Exception ex) { Log.Error(Id, "suggestions", ex); }
            Advise();
        }

        public override string Status
        {
            get
            {
                if (scanning) return "Scanning: " + stage;
                if (report == null) return !loaded && System.IO.File.Exists(Scanner.ReportFile) ? "Scanned earlier. Open the page for the results." : "Not scanned yet";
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
            tabs.Add("Plan", () => Rebuilding(PlanPage));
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
            lv.ShowGroups = true; lv.AllRows = true;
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
            types.AllRows = true;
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

        // ---------- Plan (phase 3: scan, compare, choose; still changes nothing) ----------

        static readonly string[] ModeIds = { "recommended", "minimal", "balanced", "aggressive" };
        static readonly string[] ModeNames = { "Recommended for this PC", "Minimal", "Balanced", "Aggressive" };

        static ComboBox Combo(IEnumerable<string> items, int selected)
        {
            var c = new NoWheelCombo { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Margin = new Padding(0, 0, 16, 0) };
            int w = 120;
            foreach (var s in items) { c.Items.Add(s); w = Math.Max(w, TextRenderer.MeasureText(s, Theme.Body).Width + 40); }
            c.Width = w;
            if (selected >= 0 && selected < c.Items.Count) c.SelectedIndex = selected;
            return c;
        }

        /// <summary>Scrolling the page never changes a choice: the wheel goes to the page instead.</summary>
        class NoWheelCombo : ComboBox
        {
            protected override void OnMouseWheel(MouseEventArgs e) { var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; PageScroll.Wheel(this, e.Delta); }
        }
        class NoWheelNumber : NumericUpDown
        {
            protected override void OnMouseWheel(MouseEventArgs e) { var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; PageScroll.Wheel(this, e.Delta); }
        }
        class PlanGrid : DataGridView
        {
            public PlanGrid() { new WheelToPage(HorizontalScrollBar); }
            protected override void OnMouseWheel(MouseEventArgs e) { var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; PageScroll.Wheel(this, e.Delta); }
        }

        static Label BarLabel(string text)
        {
            return new Label { UseMnemonic = false, Text = text, Font = Theme.Body, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 6, 6, 0) };
        }

        static string Nb(long b) { return Fmt.Bytes(b).Replace(' ', ' '); }   // a size never breaks across lines

        PlanState Plan { get { if (plan == null) plan = PlanState.Load(PlanState.DefaultFile); return plan; } }

        void SavePlan()
        {
            try { Plan.Save(PlanState.DefaultFile); } catch (Exception ex) { Log.Error(Id, "save plan", ex); }
        }

        void Advise()
        {
            advice = null;
            if (rec == null || report == null) return;
            try
            {
                advice = Advisor.Recommend(rec, Habits.FromThisPc(report), report.Space.SystemDrive, (long)(Plan.TargetLowGb * Recommender.Gb), (long)(Plan.TargetHighGb * Recommender.Gb));
            }
            catch (Exception ex) { Log.Error(Id, "advice", ex); }
        }

        string TargetText() { return Plan.TargetLowGb.ToString("0.#") + "–" + Plan.TargetHighGb.ToString("0.#") + " GB"; }

        string ChoiceOf(Suggestion s) { return Plan.ChoiceFor(s, advice); }

        /// <summary>Scans every drive if there is no scan yet (or it is older than a day), else checks the rules again; the plan follows.</summary>
        void ScanAndPlan()
        {
            if (scanning || detecting) return;
            if (report == null || report.ScannedAt < DateTime.Now.AddDays(-1)) StartScan(); else StartDetect();
        }

        Control PlanPage()
        {
            var p = new PageBuilder();
            p.Header("Plan", "Scan, see what Minimal, Balanced and Aggressive would free here, and a recommendation for this PC from how you use it, its drives and your free-space target. " +
                             "Change any option yourself. Nothing is changed until you run the plan at the bottom of this page: a dry run comes first, and the run asks you before every step.");
            if (catalog == null && catalogError.Length > 0)
            {
                p.Note("The rule file (rules\\storage-rules.json) has a problem, so nothing is planned: " + catalogError).ForeColor = Theme.Bad;
                return p.Panel;
            }
            p.Live(() => scanning ? "1 of 3  Scanning (" + (int)(DateTime.Now - stageSince).TotalSeconds + " s): " + stage :
                         detecting ? "2 of 3  Checking the cleanup rules..." :
                         report == null ? "Not scanned yet." :
                         "Planned from the scan of " + report.ScannedAt.ToString("d MMM HH:mm") + ": " + (rec != null ? rec.Suggestions.Count : 0) + " items.",
                   () => scanning || detecting ? Theme.Accent : report == null ? Theme.Muted : Theme.Good);
            p.Buttons("Scan and plan", (Action)ScanAndPlan, "Check again", (Action)StartDetect);
            if (report == null) { p.Note("Press 'Scan and plan'. The scan reads every drive (a few minutes); then the rules are checked and the plan is made."); return p.Panel; }
            if (rec == null || catalog == null || advice == null) { p.Note(detecting ? "One moment..." : "Nothing planned yet: press 'Check again'."); return p.Panel; }

            string sys = advice.SystemDrive;
            var st = Plan;

            // target and way of choosing
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 4) };
            bar.Controls.Add(BarLabel("Plan:"));
            var mode = Combo(ModeNames, Math.Max(0, Array.IndexOf(ModeIds, st.Mode)));
            mode.SelectionChangeCommitted += delegate { st.Mode = ModeIds[mode.SelectedIndex]; SavePlan(); App.OnUi(Raise); };
            bar.Controls.Add(mode);
            int own = rec.Suggestions.Count(s => st.Overrides.ContainsKey(s.Key));
            if (own > 0) bar.Controls.Add(PageBuilder.MakeButton("Undo my " + own + " change" + (own == 1 ? "" : "s"), () => { st.Overrides.Clear(); SavePlan(); App.OnUi(Raise); }));
            p.Panel.Controls.Add(bar);

            // the free space to keep on the system drive: two thumbs on a scale from 0 to the drive's size
            var sysRole = rec.Roles.FirstOrDefault(r => r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase));
            double maxGb = sysRole != null && sysRole.Size > 0 ? Math.Max(1, Math.Floor(sysRole.Size / (double)Recommender.Gb)) : 1000;
            var tl = p.Note("");
            tl.Font = Theme.Bold; tl.ForeColor = Theme.Text;
            var slider = new RangeSlider { Minimum = 0, Maximum = maxGb, Step = 1, Format = v => v.ToString("0") + " GB" };
            slider.SetRange(Math.Min(st.TargetLowGb, maxGb), Math.Min(st.TargetHighGb, maxGb));
            Action showTarget = () => tl.Text = "Free space to keep on " + sys + "  " + slider.Low.ToString("0") + "–" + slider.High.ToString("0") + " GB   (drag the two dots)";
            showTarget();
            slider.Changing += showTarget;
            slider.Committed += () =>
            {
                if (slider.Low == st.TargetLowGb && slider.High == st.TargetHighGb) return;
                st.TargetLowGb = slider.Low; st.TargetHighGb = slider.High; SavePlan();
                App.OnUi(() => { Advise(); Raise(); });
            };
            p.Full(slider);

            // headline and capacity gauge
            Func<Suggestion, string> choice = ChoiceOf;
            var mine = Advisor.Summarise("plan", "Your plan", rec, choice, sys, advice.FreeNow, advice.TargetLow);
            var head = p.Note(sys + " has " + Nb(advice.FreeNow) + " free now, about " + Nb(mine.SystemFreeAfter) + " after the plan (" + Nb(mine.SystemFreed) + " freed). Target: " +
                              TargetText() + " free" + (mine.MeetsTarget ? ", reached." : ", not reached."));
            head.Font = Theme.Bold; head.ForeColor = mine.MeetsTarget ? Theme.Good : Theme.Warn;
            Gauge(p, sys, choice);
            var others = mine.PerDrive.Where(kv => !kv.Key.Equals(sys, StringComparison.OrdinalIgnoreCase) && Math.Abs(kv.Value) >= 1L << 20).OrderBy(kv => kv.Key)
                             .Select(kv => kv.Key + " " + (kv.Value > 0 ? "frees " + Nb(kv.Value) : "takes " + Nb(-kv.Value))).ToArray();
            if (others.Length > 0) p.Note("Other drives: " + string.Join(", ", others) + ".").ForeColor = Theme.Text;
            foreach (var n in advice.Notes) p.Note(n);

            // the three presets and the recommendation side by side
            p.Section("Compare");
            var cmp = Advisor.Compare(rec, advice);
            var ct = p.Table(new[] { "Plan", "Frees on " + sys, sys + " free after", "Target", "Moved off", "Changes", "Cannot be undone", "By hand" },
                             new[] { 200, 110, 110, 90, 95, 80, 140, 80 }, 34 + cmp.Count * 21, 0);
            ct.AllRows = true;
            foreach (var c in cmp)
            {
                var it = Row(c.Id == "recommended" ? "Recommended" : c.Name, Fmt.Bytes(c.SystemFreed), Fmt.Bytes(c.SystemFreeAfter), c.MeetsTarget ? "Reached" : "Not reached",
                             Fmt.Bytes(c.Moved), c.Changes.ToString(), c.Irreversible.ToString(), c.Manual.ToString());
                if (c.Id == st.Mode) it.Font = Theme.Bold;
                if (!c.MeetsTarget) it.ForeColor = Theme.Muted;
                it.ToolTipText = c.AppsToClose.Count > 0 ? "Close first: " + string.Join(", ", c.AppsToClose.ToArray()) : "";
                ct.Items.Add(it);
            }
            p.Note("Minimal: only what is safe to remove. Balanced: also caches, Windows settings that can be changed back, and moving app data. Aggressive: also steps that cannot be undone. " +
                   "Recommended: what suits how you use this PC, going further only as far as your target needs. Uninstalling is never chosen for you.");

            // options, one table per section
            foreach (var sec in catalog.Sections)
            {
                var items = rec.Suggestions.Where(x => x.Section == sec.Id).OrderByDescending(x => x.ReclaimOf(choice(x))).ThenByDescending(x => x.Bytes).ToList();
                if (items.Count == 0) continue;
                p.Section(sec.Name);
                OptionsGrid(p, items, st);
            }

            // manual steps
            var steps = Recommender.ManualSteps(rec.Suggestions, choice);
            p.Section("Steps to do by hand");
            for (int i = 0; i < steps.Count; i++) p.Note((i + 1) + ".  " + steps[i]).ForeColor = Theme.Text;

            ScriptSection(p);
            DriveMap(p);
            p.Panel.HandleCreated += delegate { p.Panel.BeginInvoke((Action)(() => { if (!p.Panel.IsDisposed) p.Panel.PerformLayout(); })); };
            return p.Panel;
        }

        /// <summary>The system drive now and after the plan, by category, with the target free-space band dashed.</summary>
        void Gauge(PageBuilder p, string sys, Func<Suggestion, string> choice)
        {
            Dictionary<string, long> now;
            if (!rec.Categories.TryGetValue(sys, out now)) return;
            var role = rec.Roles.FirstOrDefault(r => r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase));
            long size = role != null ? role.Size : 0;
            if (size <= 0) return;
            var freed = new Dictionary<string, long>();
            foreach (var s in rec.Suggestions.Where(x => x.Drive.Equals(sys, StringComparison.OrdinalIgnoreCase)))
            {
                string c = choice(s); var a = s.Action(c);
                if (a == null || a.Kind == "keep" || a.Kind == "manual") continue;
                long v; freed.TryGetValue(s.Category, out v); freed[s.Category] = v + Math.Max(0, s.ReclaimOf(c));
            }
            var grid = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Height = 2 * 36, Margin = new Padding(0, 4, 0, 0), BackColor = Theme.Page };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            for (int row = 0; row < 2; row++)
            {
                var bar = new SegmentBar(32) { Total = size, Dock = DockStyle.Fill, Format = Fmt.Bytes, BandName = "Your target: " + TargetText() + " free" };
                bar.BandFrom = Math.Max(0, size - advice.TargetHigh); bar.BandTo = Math.Max(0, size - advice.TargetLow);
                for (int i = 0; i < catalog.Categories.Count; i++)
                {
                    var cat = catalog.Categories[i];
                    long v; now.TryGetValue(cat.Id, out v);
                    long f; freed.TryGetValue(cat.Id, out f);
                    bar.Parts.Add(new BarPart(cat.Name, row == 0 ? v : Math.Max(0, v - f), ChartColors.For(i, cat.Id)));
                }
                grid.Controls.Add(new Label { UseMnemonic = false, Text = row == 0 ? "Now" : "After the plan", Font = Theme.Body, ForeColor = Theme.Text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
                grid.Controls.Add(bar, 1, row);
            }
            p.Full(grid);
            var lg = new Legend();
            for (int i = 0; i < catalog.Categories.Count; i++) lg.Add(catalog.Categories[i].Name, ChartColors.For(i, catalog.Categories[i].Id), false);
            lg.Add("Free", ChartColors.Free, false);
            lg.Add("Target free space", Theme.Page, true);
            p.Full(lg);
        }

        // Turning the wheel over a clicked option scrolls the page; it must never change the plan. An open list keeps the wheel.
        static void OptionWheel(object o, MouseEventArgs e)
        {
            var c = o as ComboBox; var h = e as HandledMouseEventArgs;
            if (c == null || h == null || c.DroppedDown) return;
            h.Handled = true; PageScroll.Wheel(c, e.Delta);
        }

        void OptionsGrid(PageBuilder p, List<Suggestion> items, PlanState st)
        {
            var g = new PlanGrid
            {
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, ScrollBars = ScrollBars.Horizontal,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, BackgroundColor = Theme.Page,
                BorderStyle = BorderStyle.FixedSingle, EditMode = DataGridViewEditMode.EditOnEnter, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
                Font = Theme.Body, GridColor = Theme.Border, Margin = new Padding(0, 4, 0, 8), ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                EnableHeadersVisualStyles = false, ShowCellToolTips = true
            };
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.Card; g.ColumnHeadersDefaultCellStyle.Font = Theme.Bold;
            g.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            g.DefaultCellStyle.SelectionBackColor = Theme.AccentLight; g.DefaultCellStyle.SelectionForeColor = Theme.Text;
            Func<string, int, DataGridViewColumn> text = (h, w) => new DataGridViewTextBoxColumn { HeaderText = h, Width = w, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable };
            g.Columns.Add(text("Item", 200));
            g.Columns.Add(text("Size", 90));
            g.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Option", Width = 260, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton });
            g.Columns.Add(text("Frees", 85));
            g.Columns.Add(text("Risk", 70));
            var why = text("Why", 300); why.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; why.MinimumWidth = 190;   // the table just fits the window at its starting size
            g.Columns.Add(why);
            foreach (var s in items)
            {
                string c = ChoiceOf(s);
                var a = s.Action(c) ?? s.Actions[0];
                long frees = s.ReclaimOf(a.Id);
                bool ownChoice = st.Overrides.ContainsKey(s.Key);
                string reason = ownChoice ? "Your choice." : st.Mode == "recommended" ? advice.ReasonFor(s) : s.Why;
                                if (s.Target.Length > 0 && a.Kind == "move-junction") { string to; reason += " To: " + (s.ActionTargets.TryGetValue(a.Id, out to) ? to : s.Target); }
                int r = g.Rows.Add();
                var row = g.Rows[r];
                row.Tag = s;
                row.Cells[0].Value = s.Title + (rec.Suggestions.Count(x => x.Title == s.Title) > 1 && s.Drive.Length > 0 ? " on " + s.Drive : ""); row.Cells[1].Value = s.NeedsAdmin ? "needs admin" : Fmt.Bytes(s.Bytes);
                var cb = (DataGridViewComboBoxCell)row.Cells[2];
                foreach (var x in s.Actions) cb.Items.Add(x.Label);
                cb.Value = a.Label;
                if (s.NeedsAdmin) cb.ReadOnly = true;
                row.Cells[3].Value = s.NeedsAdmin ? "-" : a.Kind == "manual" ? "by hand" : frees > 0 ? Fmt.Bytes(frees) : "-";
                row.Cells[4].Value = Cap(s.Risk);
                row.Cells[5].Value = reason;
                row.Cells[0].ToolTipText = Details(s, a.Id) + "\r\n\r\nDouble-click to open the folder.";
                if (a.Kind == "keep" || s.NeedsAdmin) row.DefaultCellStyle.ForeColor = Theme.Muted;
                else if (s.Risk == "high") row.DefaultCellStyle.ForeColor = Theme.Bad;
            }
            g.CurrentCellDirtyStateChanged += delegate { if (g.IsCurrentCellDirty) g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            g.CellValueChanged += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
                var s = g.Rows[e.RowIndex].Tag as Suggestion;
                var label = g.Rows[e.RowIndex].Cells[2].Value as string;
                var act = s == null ? null : s.Actions.FirstOrDefault(x => x.Label == label);
                if (act == null) return;
                string planned = st.Mode == "recommended" ? advice.ChoiceFor(s) : s.Choice(st.Mode);
                if (act.Id == planned) st.Overrides.Remove(s.Key); else st.Overrides[s.Key] = act.Id;
                SavePlan();
                App.OnUi(Raise);
            };
            g.DataError += (o, e) => { e.ThrowException = false; };
            g.EditingControlShowing += (o, e) => { e.Control.MouseWheel -= OptionWheel; e.Control.MouseWheel += OptionWheel; };
            g.CellDoubleClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex == 2) return;
                var s = g.Rows[e.RowIndex].Tag as Suggestion;
                if (s == null || string.IsNullOrEmpty(s.Path)) return;
                string path = Directory.Exists(s.Path) ? s.Path : Path.GetDirectoryName(s.Path);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
            };
            Action fit = () =>
            {
                int h = g.ColumnHeadersHeight + 2;
                foreach (DataGridViewRow row in g.Rows) h += row.Height;
                if (g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) > g.ClientSize.Width - 2) h += SystemInformation.HorizontalScrollBarHeight;   // too wide: the bar at the bottom
                if (g.Height == h) return;
                g.Height = h;
                // the page keeps the old scroll extent unless it is laid out again once the table has its final height
                if (g.IsHandleCreated) g.BeginInvoke((Action)(() => { if (!g.IsDisposed && g.Parent != null) g.Parent.PerformLayout(); }));
            };
            g.Resize += delegate { fit(); };
            g.RowHeightChanged += delegate { fit(); };
            p.Full(g);
            g.ClearSelection();
            fit();
        }

        /// <summary>Every drive by physical disk: space by category as a bar, role, free space and any warning.</summary>
        void DriveMap(PageBuilder p)
        {
            p.Section("Drive map");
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

            int leftW = rec.Roles.Select(r => TextRenderer.MeasureText(r.Letter + "  " + r.RoleName, Theme.Body).Width).DefaultIfEmpty(100).Max() + 16;
            int rightW = rec.Roles.Select(r => TextRenderer.MeasureText(Nb(r.Free) + " free of " + Nb(r.Size), Theme.Body).Width).DefaultIfEmpty(100).Max() + 16;
            foreach (var disk in report.Disks)
            {
                var letters = disk.Partitions.Where(x => x.Letter.Length == 2).Select(x => x.Letter.ToUpperInvariant()).ToList();
                var roles = rec.Roles.Where(r => letters.Contains(r.Letter)).ToList();
                if (roles.Count == 0) continue;
                string extra = disk.PowerOnHours >= 0 ? ", " + disk.PowerOnHours.ToString("N0") + " h powered on" : "";
                if (disk.Wear >= 0) extra += ", wear " + disk.Wear + " %";
                var dl = p.Note((disk.Model ?? "").Trim() + "  (" + disk.BusType + " " + disk.MediaType + ", " + Nb(disk.Size) + ", " + disk.Health + extra + ")");
                dl.Font = Theme.Bold; dl.ForeColor = Theme.Text;
                var grid = new TableLayoutPanel { ColumnCount = 3, RowCount = roles.Count, Height = roles.Count * 28, Margin = new Padding(0, 0, 0, 2), BackColor = Theme.Page };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, leftW)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, rightW));
                for (int i = 0; i < roles.Count; i++)
                {
                    var r = roles[i];
                    grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
                    var bar = new SegmentBar(18) { Total = r.Size, Dock = DockStyle.Fill, Format = Fmt.Bytes };
                    Dictionary<string, long> c;
                    if (rec.Categories.TryGetValue(r.Letter, out c))
                        for (int k = 0; k < catalog.Categories.Count; k++)
                        {
                            long v; c.TryGetValue(catalog.Categories[k].Id, out v);
                            bar.Parts.Add(new BarPart(catalog.Categories[k].Name, v, ChartColors.For(k, catalog.Categories[k].Id)));
                        }
                    grid.Controls.Add(new Label { UseMnemonic = false, Text = r.Letter + "  " + r.RoleName, Font = Theme.Body, ForeColor = r.Warning.Length > 0 ? Theme.Bad : Theme.Text,
                                                  AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, i);
                    grid.Controls.Add(bar, 1, i);
                    grid.Controls.Add(new Label { UseMnemonic = false, Text = Nb(r.Free) + " free of " + Nb(r.Size), Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = true,
                                                  Anchor = AnchorStyles.Left, Margin = new Padding(10, 0, 0, 0) }, 2, i);
                }
                p.Full(grid);
                foreach (var r in roles)
                {
                    p.Note(r.Letter + "  " + r.Reason).ForeColor = Theme.Text;
                    if (r.Warning.Length > 0) p.Note(r.Letter + "  " + r.Warning).ForeColor = Theme.Bad;
                }
            }
            var lg = new Legend();
            for (int i = 0; i < catalog.Categories.Count; i++) lg.Add(catalog.Categories[i].Name, ChartColors.For(i, catalog.Categories[i].Id), false);
            lg.Add("Free", ChartColors.Free, false);
            p.Full(lg);

            // the same figures as a table
            p.Section("Usage by type");
            var letters2 = rec.Categories.Keys.OrderBy(x => x).ToList();
            var cols = new List<string> { "Category" }; cols.AddRange(letters2); cols.Add("All drives");
            var widths = new List<int> { 220 }; widths.AddRange(letters2.Select(l => 100)); widths.Add(110);
            var ct = p.Table(cols.ToArray(), widths.ToArray(), 34 + catalog.Categories.Count * 21, 0);
            ct.AllRows = true;
            foreach (var c in catalog.Categories)
            {
                var cells = new List<string> { c.Name };
                long all = 0;
                foreach (var l in letters2) { long v; rec.Categories[l].TryGetValue(c.Id, out v); all += v; cells.Add(Fmt.Bytes(v)); }
                cells.Add(Fmt.Bytes(all));
                ct.Items.Add(Row(cells.ToArray()));
            }
            p.Note("Each drive adds up to the space Windows reports as used. Files counted twice through hard links (WinSxS) are taken off 'Windows'; " +
                   "space the scan could not see (protected folders, file-system data) is under 'Other'.");
            foreach (var n in rec.Notes) p.Note(n);
        }

        string Details(Suggestion s, string chosen)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(s.Title + "  (" + (s.NeedsAdmin ? "size needs administrator details" : Fmt.Bytes(s.Bytes)) + ", risk: " + s.Risk + ")");
            sb.AppendLine(s.Why);
            if (s.Note.Length > 0) sb.AppendLine(s.Note);
            if (s.LastUsed > DateTime.MinValue) sb.AppendLine("Last changed: " + s.LastUsed.ToString("d MMM yyyy"));
            sb.AppendLine("Where: " + s.Path);
            foreach (var x in s.Paths.Take(8)) if (x != s.Path) sb.AppendLine("   " + x);
            if (s.Paths.Count > 8) sb.AppendLine("   ... and " + (s.Paths.Count - 8) + " more");
            sb.AppendLine("Options:");
            foreach (var a in s.Actions)
            {
                long f = s.ReclaimOf(a.Id);
                string to; s.ActionTargets.TryGetValue(a.Id, out to);
                sb.AppendLine((a.Id == chosen ? "  > " : "  - ") + a.Label + (a.Kind == "keep" ? "" : a.Kind == "manual" ? " (you do this yourself)" :
                              " (frees " + Fmt.Bytes(f) + "; " + (a.Reversible ? "can be undone" : "cannot be undone") + ")") + (a.Note.Length > 0 ? ". " + a.Note : "")
                              + (string.IsNullOrEmpty(to) ? "" : ". To " + to));
            }
            if (s.Processes.Count > 0) sb.AppendLine("Close first: " + string.Join(", ", s.Processes.ToArray()));
            if (s.Manual.Length > 0) sb.AppendLine("By hand: " + s.Manual);
            return sb.ToString().TrimEnd();
        }

        // ---------- phases 4 and 5: the plan as a script; dry run, run with one administrator prompt, undo ----------

        static string ScriptFile { get { return Path.Combine(Paths.DataDir, "storage-plan.ps1"); } }
        static string UndoFile { get { return Path.Combine(Paths.DataDir, "storage-undo.ps1"); } }
        static string ProgressFile { get { return Path.Combine(Paths.LogDir, "storage-progress.txt"); } }

        static string Signature(ScriptPlan sp) { return string.Join("|", sp.Steps.Select(x => x.Title + ">" + x.Body).ToArray()); }

        ScriptPlan WriteScript()
        {
            var sp = ScriptWriter.Plan(catalog, tokens, report, rec, ChoiceOf);
            Paths.Ensure();
            File.WriteAllText(ScriptFile, ScriptWriter.Write(sp, catalog, tokens, Paths.LogDir, DateTime.Now), System.Text.Encoding.ASCII);
            Log.Info(Id, "plan script written: " + sp.Steps.Count + " steps, " + sp.Skipped.Count + " left out");
            return sp;
        }

        void ExportScript()
        {
            if (rec == null || tokens == null) return;
            WriteScript();
            Process.Start("explorer.exe", "/select,\"" + ScriptFile + "\"");
        }

        /// <summary>Runs a script with -WhatIf, unelevated: it measures and reports what it would do and changes nothing.</summary>
        void DryRun(string file, string what, string signature)
        {
            if (busy) return;
            busy = true; dryRunOutput = ""; dryRunWhat = what; dryRunAt = DateTime.Now;
            Raise();
            var t = new Thread(() =>
            {
                string o;
                try
                {
                    var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\" -WhatIf")
                    { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                    using (var p = Process.Start(psi))
                    {
                        var err = p.StandardError.ReadToEndAsync();
                        o = p.StandardOutput.ReadToEnd();
                        if (!p.WaitForExit(15 * 60 * 1000)) { try { p.Kill(); } catch { } o += "\r\nStopped: the dry run took longer than 15 minutes."; }
                        string e = err.Result;
                        if (e.Trim().Length > 0) o += "\r\nErrors:\r\n" + e;
                    }
                }
                catch (Exception ex) { o = "The dry run could not start: " + ex.Message; Log.Error(Id, "dry run", ex); }
                App.OnUi(() =>
                {
                    busy = false;
                    dryRunOutput = o.Replace("\r\n", "\n").Replace("\n", "\r\n").Trim();
                    if (signature != null && o.Contains("Dry run finished") && !o.Contains("Errors:")) dryRunSignature = signature;
                    Log.Info(Id, what + " dry run finished");
                    Raise();
                });
            }) { IsBackground = true, Name = "storage-dry-run" };
            t.Start();
        }

        void DryRunPlan()
        {
            if (rec == null || tokens == null) return;
            var sp = WriteScript();
            DryRun(ScriptFile, "plan", Signature(sp));
        }

        /// <summary>
        /// Runs a script for real: a brief of what will happen, the owner's yes, one administrator prompt, then a PowerShell
        /// window that asks Y/N before each step. The page follows its progress file; afterwards the drives are scanned again.
        /// </summary>
        void RunScript(string file, string what, ScriptPlan sp)
        {
            if (busy) return;
            var irreversible = sp.Steps.Count(x => !x.Reversible);
            // only the apps of suggestions that become steps of this plan
            var apps = what != "plan" || rec == null ? new List<string>() : rec.Suggestions
                .Where(s => { var a = s.Actions.FirstOrDefault(x => x.Id == ChoiceOf(s)); return a != null && a.Kind != "keep" && a.Kind != "manual" && !s.NeedsAdmin; })
                .SelectMany(s => s.Processes)
                .Select(x => System.Text.RegularExpressions.Regex.Replace(x, @"\.exe$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Replace("*", "").TrimEnd('-', '_', '.', ' '))
                .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string brief = (what == "plan" ? "Run the storage plan now?" : "Undo the selected run now?") + "\r\n\r\n" +
                           sp.Steps.Count + " step" + (sp.Steps.Count == 1 ? "" : "s") + (what == "plan" ? ", freeing about " + Fmt.Bytes(sp.Bytes) : "") + "." +
                           (irreversible > 0 ? " " + irreversible + " of them cannot be undone." : "") + "\r\n\r\n" +
                           (sp.NeedsAdmin ? "Windows asks once for administrator permission. " : "") +
                           "A PowerShell window then asks Y/N before each step, so you can still skip any of them." +
                           (what == "plan" && apps.Count > 0 ? "\r\n\r\nSave your work in these apps if they are open; a step that needs one closed will ask: " + string.Join(", ", apps.ToArray()) + "." : "") +
                           "\r\n\r\nEverything is logged in the logs folder, with undo information.";
            if (MessageBox.Show(brief, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            runStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Delete(ProgressFile); } catch { }
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + file + "\" -Pause -Stamp " + runStamp)
                      { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Normal };
            if (sp.NeedsAdmin) psi.Verb = "runas";
            Process proc;
            try { proc = Process.Start(psi); }
            catch (Exception ex) { Log.Error(Id, what + " run (permission declined?)", ex); runOutput = "Not started: administrator permission was not given."; Raise(); return; }
            busy = true; running = true; runWhat = what; runAt = DateTime.Now; runOutput = "";
            Log.Info(Id, what + " run started (" + runStamp + ")");
            Raise();
            var t = new Thread(() =>
            {
                try { proc.WaitForExit(); } catch { }
                App.OnUi(() =>
                {
                    busy = false; running = false;
                    runOutput = ReadRunLog(runStamp);
                    Log.Info(Id, what + " run finished");
                    dryRunSignature = null;   // the PC changed: a new dry run is needed before the next run
                    Raise();
                    StartScan();              // read only: brings the figures up to date
                });
            }) { IsBackground = true, Name = "storage-run" };
            t.Start();
        }

        /// <summary>The run's own lines from its transcript (PowerShell's header and footer left out).</summary>
        static string ReadRunLog(string stamp)
        {
            string f = Path.Combine(Paths.LogDir, "storage-run-" + stamp + ".log");
            if (!File.Exists(f)) return "No log was written (the run may have been cancelled before it started).";
            var lines = File.ReadAllLines(f).Where(l => !l.StartsWith("****") && !System.Text.RegularExpressions.Regex.IsMatch(l, @"^(Windows PowerShell transcript|Start time|End time|Username|RunAs User|Configuration Name|Machine|Host Application|Process ID|PSVersion|PSEdition|PSCompatibleVersions|BuildVersion|CLRVersion|WSManStackVersion|PSRemotingProtocolVersion|SerializationVersion|Transcript started)"));
            return string.Join("\r\n", lines.ToArray()).Trim();
        }

        void RunPlan()
        {
            if (rec == null || tokens == null) return;
            var sp = WriteScript();
            if (Signature(sp) != dryRunSignature) { MessageBox.Show("The plan changed since the last dry run. Do a dry run first, then run it.", App.Name); return; }
            RunScript(ScriptFile, "plan", sp);
        }

        static List<string> Journals()
        {
            try { return Directory.GetFiles(Paths.LogDir, "storage-journal-*.jsonl").OrderByDescending(f => f).ToList(); }
            catch { return new List<string>(); }
        }

        ScriptPlan WriteUndo(string journal)
        {
            string profile; tokens.Values.TryGetValue("UserProfile", out profile);
            var up = ScriptWriter.UndoPlan(ScriptWriter.ReadJournal(journal), profile ?? "");
            File.WriteAllText(UndoFile, ScriptWriter.WriteUndo(up, catalog, tokens, Paths.LogDir, journal, DateTime.Now), System.Text.Encoding.ASCII);
            return up;
        }

        static string JournalName(string f)
        {
            DateTime d;
            string stamp = Path.GetFileNameWithoutExtension(f).Replace("storage-journal-", "");
            int n = 0; try { n = File.ReadAllLines(f).Count(l => l.Trim().Length > 0); } catch { }
            return (DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out d) ? "Run of " + d.ToString("d MMM yyyy HH:mm") : stamp) + "  (" + n + " change" + (n == 1 ? "" : "s") + ")";
        }

        void ScriptSection(PageBuilder p)
        {
            p.Section("Carry out the plan");
            var sp = ScriptWriter.Plan(catalog, tokens, report, rec, ChoiceOf);
            var head = p.Note("The plan becomes one script with " + sp.Steps.Count + " step" + (sp.Steps.Count == 1 ? "" : "s") + ", freeing about " + Nb(sp.Bytes) + " across all drives. " +
                              (sp.NeedsAdmin ? "It needs administrator rights." : "It needs no administrator rights.") + " It asks Y/N before every step, logs everything and keeps undo information. " +
                              "A moved folder's original is deleted only after its copy has been checked and the link works.");
            head.ForeColor = Theme.Text;
            foreach (var x in sp.Skipped) p.Note("Left out: " + x);
            bool dryOk = dryRunSignature != null && dryRunSignature == Signature(sp);
            var bar = p.Buttons("Dry run (changes nothing)", (Action)DryRunPlan, "Run the plan...", (Action)RunPlan, "Export script", (Action)ExportScript);
            foreach (Control c in bar.Controls) if (c.Text == "Run the plan...") c.Enabled = dryOk && !busy && sp.Steps.Count > 0;
            p.Note(dryOk ? "The dry run matches this plan, so it can be run. Run asks you to confirm, then Windows asks once for administrator permission, then a PowerShell window asks Y/N before each step."
                         : "First do a dry run: it shows what each step would do and changes nothing. 'Run the plan' becomes available when the dry run matches the current plan.");
            p.Note("Export saves the script as data\\storage-plan.ps1 so you can read it or run it yourself in PowerShell opened as administrator:");
            var cmd = new TextBox { ReadOnly = true, Font = new Font("Consolas", 10f), BackColor = Theme.Card, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 8),
                                    Text = "powershell -NoProfile -ExecutionPolicy Bypass -File \"" + ScriptFile + "\"" };
            p.Full(cmd);

            if (running)
                p.Live(() =>
                {
                    string at = ""; try { at = File.Exists(ProgressFile) ? File.ReadAllText(ProgressFile).Trim() : ""; } catch { }
                    return (runWhat == "plan" ? "Running the plan" : "Undoing") + " (" + (int)(DateTime.Now - runAt).TotalSeconds + " s)" +
                           (at.Length > 0 && at != "done" ? ": step " + at : at == "done" ? ": finished; close the PowerShell window." : ": answer Y/N in the PowerShell window.");
                }, () => Theme.Accent);
            else if (busy) p.Live(() => "Dry run in progress (" + (int)(DateTime.Now - dryRunAt).TotalSeconds + " s)...", () => Theme.Accent);

            if (runOutput.Length > 0)
            {
                var l = p.Note("Last run (" + (runWhat == "plan" ? "plan" : "undo") + ", " + runAt.ToString("d MMM HH:mm") + "). The drives are scanned again so the figures are current:");
                l.Font = Theme.Bold; l.ForeColor = Theme.Text;
                p.Full(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Consolas", 9.5f), Height = 300,
                                     BackColor = Theme.Card, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 8), Text = runOutput });
            }
            if (dryRunOutput.Length > 0)
            {
                var l = p.Note("Dry run of the " + dryRunWhat + ", " + dryRunAt.ToString("d MMM HH:mm") + ":");
                l.Font = Theme.Bold; l.ForeColor = Theme.Text;
                p.Full(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Consolas", 9.5f), Height = 360,
                                     BackColor = Theme.Card, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 8), Text = dryRunOutput });
            }

            // undo a run from its journal
            var journals = Journals();
            p.Section("Undo a run");
            if (journals.Count == 0) { p.Note("Nothing to undo yet. Each run keeps undo information in the logs folder."); return; }
            var ubar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 4) };
            var pick = Combo(journals.Select(JournalName), 0);
            ubar.Controls.Add(BarLabel("Run:")); ubar.Controls.Add(pick);
            ubar.Controls.Add(PageBuilder.MakeButton("Dry run undo", () => { WriteUndo(journals[pick.SelectedIndex]); DryRun(UndoFile, "undo", null); }));
            var ub = PageBuilder.MakeButton("Undo this run...", () => { var up = WriteUndo(journals[pick.SelectedIndex]); if (up.Steps.Count == 0) { MessageBox.Show("Nothing in this run can be undone by the app:\r\n\r\n" + string.Join("\r\n", up.Manual.ToArray()), App.Name); return; } RunScript(UndoFile, "undo", up); });
            ub.Enabled = !busy;
            ubar.Controls.Add(ub);
            p.Panel.Controls.Add(ubar);
            p.Note("Undo puts back what can be put back: moved folders are copied back and checked before the moved copy is deleted; hibernation, page file, Windows Search, reserved storage and blocked files return to their earlier settings. Deleted files cannot be brought back.");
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
            var folders = p.Table(new[] { "Size", "Cloud only", "Files", "Last change", "Folder" }, new[] { 80, 90, 80, 100, 540 }, 360);
            p.Section("Large files (500 MB and more)");
            var files = p.Table(new[] { "Size", "Last change", "File" }, new[] { 80, 100, 660 }, 240);
            p.Section("Not counted");
            var other = p.Table(new[] { "Why", "Path" }, new[] { 200, 620 }, 180);

            Action fill = () =>
            {
                var d = report.Drives[Math.Max(0, pick.SelectedIndex)];
                folders.BeginUpdate(); folders.Items.Clear();
                foreach (var f in d.FolderStats.Where(f => f.Depth > 0).Take(400))
                    folders.Items.Add(new ListViewItem(new[] { Fmt.Bytes(f.Bytes), f.CloudBytes > 0 ? Fmt.Bytes(f.CloudBytes) : "", f.Files.ToString("N0"), Fmt.Date(f.LastWrite), new string(' ', (f.Depth - 1) * 3) + f.Path }) { Tag = f.Path });
                folders.EndUpdate();
                files.BeginUpdate(); files.Items.Clear();
                foreach (var f in d.BigFiles) files.Items.Add(new ListViewItem(new[] { Fmt.Bytes(f.Bytes), Fmt.Date(f.LastWrite), f.Path }) { Tag = Path.GetDirectoryName(f.Path) });
                files.EndUpdate();
                other.BeginUpdate(); other.Items.Clear();
                foreach (var l in d.Links.Take(300)) other.Items.Add(new ListViewItem(new[] { Cap(l.Kind), l.Path }) { Tag = Path.GetDirectoryName(l.Path) });
                foreach (var x in d.Denied.Take(300)) other.Items.Add(new ListViewItem(new[] { "Access denied", x }) { ForeColor = Theme.Muted });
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
            var lv = p.Table(new[] { "Program", "Publisher", "Size", "Last run", "Installed", "Folder" }, new[] { 240, 150, 80, 90, 90, 330 }, 380);
            foreach (var g in report.Programs.OrderByDescending(x => x.Bytes))
            {
                string inst = g.InstallDate != null && g.InstallDate.Length == 8 ? g.InstallDate.Substring(0, 4) + "-" + g.InstallDate.Substring(4, 2) + "-" + g.InstallDate.Substring(6) : "-";
                var it = new ListViewItem(new[] { g.Name, g.Publisher ?? "", g.Bytes >= 0 ? Fmt.Bytes(g.Bytes) : (g.RegistrySizeKb > 0 ? "~" + Fmt.Bytes(g.RegistrySizeKb * 1024) : "-"),
                                                  prefetch ? Fmt.Date(g.LastRun) : "needs admin", inst, g.Location.Length > 0 ? g.Location : "(not found)" });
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
            lv.AllRows = true;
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
