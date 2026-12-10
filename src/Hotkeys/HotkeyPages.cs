// The Windows hotkeys, App hotkeys and Live check tabs under Keyboard.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KPSH
{
    public static class HotkeyPages
    {
        // ------------------------------------------------------------------ Windows hotkeys (read-only)
        public static Control WindowsPage()
        {
            var p = new PageBuilder();
            p.Header("Windows hotkeys", "Built into Windows and kept for it. Apps should not reuse these. This list is for learning: type in the box to find a key or a task.");
            var search = new TextBox { Font = Theme.Body, Margin = new Padding(0, 4, 0, 6) };
            p.Full(search);
            var hint = new Label { UseMnemonic = false, Text = "Search, e.g. \"screenshot\", \"desktop\", \"Win + D\"", Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
            p.Panel.Controls.Add(hint);
            var lv = p.Table(new[] { "Keys", "What it does", "Tip" }, new[] { 210, 380, 300 }, 560);
            var all = HotkeyCatalog.Windows();
            Action fill = () =>
            {
                string q = search.Text.Trim();
                lv.BeginUpdate(); lv.Items.Clear(); lv.Groups.Clear();
                var groups = new Dictionary<string, ListViewGroup>();
                foreach (var h in all)
                {
                    if (q.Length > 0 && (h.Keys + " " + h.Action + " " + h.Tip + " " + h.Category).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    ListViewGroup g;
                    if (!groups.TryGetValue(h.Category, out g)) { g = new ListViewGroup(h.Category, h.Category); groups[h.Category] = g; lv.Groups.Add(g); }
                    lv.Items.Add(new ListViewItem(new[] { h.Keys, h.Action, h.Tip }, g));
                }
                lv.EndUpdate();
            };
            search.TextChanged += delegate { fill(); };
            fill();
            p.Note("Win is the key with the Windows logo. Ctrl + Alt + Delete always reaches Windows; no app can take it.");
            return p.Panel;
        }

        // ------------------------------------------------------------------ App hotkeys (editable)
        public static Control AppPage()
        {
            var p = new PageBuilder();
            p.Header("App hotkeys", "Hotkeys of the apps on this PC, this app's own, and any you add. A clash is flagged in red. " +
                     "\"Everywhere\" hotkeys work whatever window is in front, so two of them on the same keys clash; \"inside the app\" ones only work in that app's window.");
            var list = HotkeyCatalog.Load();
            var lv = p.Table(new[] { "Keys", "What it does", "App", "Works", "Status", "From" }, new[] { 150, 200, 120, 110, 260, 80 }, 420, 4);
            lv.MultiSelect = false;
            var info = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };

            Action fill = null;
            fill = () =>
            {
                HotkeyCatalog.Analyse(list, true);
                lv.BeginUpdate(); lv.Items.Clear();
                foreach (var e in list.Where(x => !x.Hidden).OrderBy(x => x.Problem ? 0 : 1).ThenBy(x => x.App).ThenBy(x => x.Keys))
                {
                    var it = new ListViewItem(new[] { e.Keys, e.Action, e.App, e.Scope == HkScope.Global ? "Everywhere" : "Inside the app", e.Status, e.Source }) { Tag = e };
                    if (e.Problem) it.ForeColor = Theme.Bad; else if (e.App == HotkeyCatalog.ThisApp) it.ForeColor = Theme.Accent;
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
                int clashes = list.Count(x => !x.Hidden && x.Problem);
                info.Text = clashes == 0 ? "No clashes found." : clashes + " hotkey(s) clash - select one and click \"Fix a clash\".";
                info.ForeColor = clashes == 0 ? Theme.Good : Theme.Bad;
            };
            Func<AppHotkey> selected = () => lv.SelectedItems.Count == 0 ? null : (AppHotkey)lv.SelectedItems[0].Tag;
            Action save = () => { try { HotkeyCatalog.Save(list); } catch (Exception ex) { Log.Error("hotkeys", "save", ex); } };

            p.Buttons(
                "Add", (Action)(() =>
                {
                    var e = new AppHotkey { Id = HotkeyCatalog.NewId(), Source = "You", Scope = HkScope.Global, Keys = "", Action = "", App = "", Notes = "" };
                    if (EditDialog.Show(e, list)) { list.Add(e); save(); fill(); }
                }),
                "Change", (Action)(() =>
                {
                    var e = selected(); if (e == null) { info.Text = "Select a hotkey first."; info.ForeColor = Theme.Muted; return; }
                    ChangeEntry(e, list); save(); fill();
                }),
                "Delete", (Action)(() =>
                {
                    var e = selected(); if (e == null) { info.Text = "Select a hotkey first."; info.ForeColor = Theme.Muted; return; }
                    if (e.Changeable) { MessageBox.Show("This app's camera hotkeys can be changed but not deleted. Turn the camera helper off to free them.", App.Name); return; }
                    if (MessageBox.Show("Remove \"" + e.Keys + " - " + e.Action + " (" + e.App + ")\" from this list?\n\nThis only edits the list; " +
                                        (e.App == HotkeyCatalog.ThisApp ? "turn the remap off on the Keyboard map tab to free the key." : "to free the key in " + e.App + " itself, use \"Open app settings\"."),
                                        App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    if (e.Source == "You") list.Remove(e); else e.Hidden = true;
                    save(); fill();
                }),
                "Fix a clash", (Action)(() =>
                {
                    var e = selected();
                    if (e == null) e = list.FirstOrDefault(x => !x.Hidden && x.Problem);
                    if (e == null) { info.Text = "No clashes to fix."; info.ForeColor = Theme.Good; return; }
                    ConflictDialog.Run(e, list); save(); fill();
                }),
                "Open app settings", (Action)(() =>
                {
                    var e = selected(); if (e == null) { info.Text = "Select a hotkey first."; info.ForeColor = Theme.Muted; return; }
                    if (e.App == HotkeyCatalog.ThisApp) { ChangeEntry(e, list); save(); fill(); return; }
                    if (Opener.AskAndOpen(new[] { e.App })) { /* nothing more */ }
                }),
                "Check again", (Action)(() => { list = HotkeyCatalog.Load(); fill(); }),
                "Show hidden", (Action)(() =>
                {
                    int n = list.Count(x => x.Hidden); if (n == 0) { info.Text = "Nothing is hidden."; info.ForeColor = Theme.Muted; return; }
                    if (MessageBox.Show("Bring back " + n + " built-in hotkey(s) you removed from the list?", App.Name, MessageBoxButtons.YesNo) == DialogResult.Yes)
                    { foreach (var x in list) x.Hidden = false; save(); fill(); }
                }));
            p.Panel.Controls.Add(info);
            fill();
            lv.DoubleClick += delegate { var e = selected(); if (e != null) { ChangeEntry(e, list); save(); fill(); } };
            p.Note("Status \"Active now\" = a program holds those keys at this moment; \"Not active now\" = the app is closed or uses other keys. " +
                   "Windows cannot tell which program holds a hotkey, so the list is matched by keys. Your edits are kept in data\\hotkeys.tsv.");
            return p.Panel;
        }

        /// <summary>This app's camera keys change for real; others are edited in the list (and can be opened in their app).</summary>
        public static void ChangeEntry(AppHotkey e, List<AppHotkey> list)
        {
            if (e.Changeable)
            {
                var cam = App.Get<CameraModule>(); if (cam == null) return;
                var copy = e.Clone();
                if (!EditDialog.Show(copy, list, true)) return;
                string err = cam.ChangeHotkey(e.Id == "this.refocus", copy.Keys);
                if (err != null) { MessageBox.Show(err, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                e.Keys = e.Id == "this.refocus" ? cam.RefocusKeys : cam.LockKeys;
                App.Notify("Camera hotkey is now " + e.Keys);
                return;
            }
            if (e.Source == "This app") { MessageBox.Show("This is a key remap. Switch it on or off on the Keyboard map tab.", App.Name); return; }
            var c = e.Clone();
            if (!EditDialog.Show(c, list)) return;
            e.Keys = c.Keys; e.Action = c.Action; e.App = c.App; e.Scope = c.Scope; e.Notes = c.Notes;
            if (e.Source == "Built-in") e.Source = "You (edited)";
        }

        // ------------------------------------------------------------------ Live check
        public static Control ScanPage()
        {
            var p = new PageBuilder();
            p.Header("Live check", "Tests 300 common combinations (Ctrl+Alt, Ctrl+Shift, Alt+Shift, Ctrl+Alt+Shift and Alt, with A-Z, 0-9 and F1-F12) to see which are held by a running program right now. " +
                     "It takes a second and changes nothing. Win combinations are kept by Windows and are not tested.");
            var lv = p.Table(new[] { "Keys taken now", "Known as" }, new[] { 200, 600 }, 360);
            var free = p.Note("");
            Action run = () =>
            {
                List<string> sugg;
                var taken = HotkeyCatalog.Scan(HotkeyCatalog.Load(), out sugg);
                lv.BeginUpdate(); lv.Items.Clear();
                foreach (var t in taken)
                {
                    var it = new ListViewItem(t);
                    if (t[1].StartsWith("Unknown")) it.ForeColor = Theme.Warn;
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
                free.Text = "Free Ctrl + Alt combinations you could use for a new hotkey: " + (sugg.Count == 0 ? "none" : string.Join(",  ", sugg.Take(14).Select(x => x.Replace(" ", "\u00a0")).ToArray())) + ".\n" +
                            "Orange = held by a program that is not in your list; add it on the App hotkeys tab once you know which app it is.";
            };
            p.Buttons("Check now", run);
            run();
            return p.Panel;
        }
    }

    // ---------------------------------------------------------------------- open other apps' hotkey settings
    public static class Opener
    {
        /// <summary>Asks once, then opens each app and shows where its hotkeys are. Returns true when the user agreed.</summary>
        public static bool AskAndOpen(IList<string> apps)
        {
            var targets = new List<AppTarget>();
            var sb = new System.Text.StringBuilder("PC Setup Helper will open:\n\n");
            foreach (var a in apps)
            {
                var t = HotkeyCatalog.TargetFor(a);
                if (t == null) { MessageBox.Show("No settings route is known for \"" + a + "\". Open it yourself and look for Settings > Hotkeys / Shortcuts.", App.Name); continue; }
                if (!t.CanChange) { MessageBox.Show(t.Steps, App.Name); continue; }
                if (t.App == HotkeyCatalog.ThisApp) continue;
                string exe = HotkeyCatalog.FindExe(t);
                sb.Append("- ").Append(t.App).Append(exe != null ? "  (" + exe + (t.LaunchArgs != null ? " " + t.LaunchArgs : "") + ")" : "  (not found: only the steps will be shown)").Append('\n');
                targets.Add(t);
            }
            if (targets.Count == 0) return false;
            sb.Append("\nand show where to change the hotkey. Nothing is changed in those apps by PC Setup Helper. Continue?");
            if (MessageBox.Show(sb.ToString(), App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Log.Info("hotkeys", "open declined"); return false; }
            int i = 0;
            foreach (var t in targets)
            {
                string exe = HotkeyCatalog.FindExe(t);
                if (exe != null)
                {
                    try { Process.Start(new ProcessStartInfo(exe, t.LaunchArgs ?? "") { UseShellExecute = true }); Log.Info("hotkeys", "opened " + t.App); }
                    catch (Exception ex) { Log.Error("hotkeys", "open " + t.App, ex); }
                }
                Steps.Show(t.App, t.Steps, i++);
            }
            return true;
        }
    }

    /// <summary>Small always-on-top card with the steps, so it stays visible over the other app.</summary>
    public class Steps : Form
    {
        public static void Show(string app, string steps, int offset)
        {
            var f = new Steps { Text = "How to change hotkeys in " + app, TopMost = true, FormBorderStyle = FormBorderStyle.FixedToolWindow, StartPosition = FormStartPosition.Manual,
                                Width = 420, Height = 230, BackColor = Theme.Page, ShowInTaskbar = false };
            var wa = Screen.PrimaryScreen.WorkingArea;
            f.Location = new Point(wa.Right - f.Width - 20, wa.Bottom - f.Height - 20 - offset * (f.Height + 10));
            var l = new Label { UseMnemonic = false, Text = steps + "\n\nThen update the list on Keyboard > App hotkeys (select it, click Change).", Font = Theme.Body, Dock = DockStyle.Fill, Padding = new Padding(14) };
            var ok = new Button { UseMnemonic = false, Text = "Done", Dock = DockStyle.Bottom, Height = 34, FlatStyle = FlatStyle.Flat, BackColor = Theme.AccentLight, ForeColor = Theme.Accent };
            ok.Click += delegate { f.Close(); };
            f.Controls.Add(l); f.Controls.Add(ok);
            f.Show();
        }
    }

    // ---------------------------------------------------------------------- clash dialog
    public static class ConflictDialog
    {
        public static void Run(AppHotkey e, List<AppHotkey> list)
        {
            var same = list.Where(x => !x.Hidden && x.Combo != null && x.Combo == e.Combo).ToList();
            string sys = HotkeyCatalog.SystemUse(e.Combo);
            using (var f = new Form { Text = "Fix a clash: " + e.Keys, Width = 560, Height = 380, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                                      MaximizeBox = false, MinimizeBox = false, BackColor = Theme.Page, Font = Theme.Body })
            {
                var top = new Label { UseMnemonic = false, AutoSize = false, Dock = DockStyle.Top, Height = 70, Padding = new Padding(14, 12, 14, 0),
                                      Text = e.Keys + " is used by the apps below" + (sys != null ? " and by Windows (" + sys + ")" : "") + ".\nTick the one(s) you want to change. Each ticked app will be opened at its hotkey settings after you confirm." };
                var boxes = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, BackColor = Theme.Card };
                foreach (var x in same) boxes.Items.Add(x.App + "  -  " + x.Action + "  (" + (x.Scope == HkScope.Global ? "everywhere" : "inside the app") + ")" +
                                                        (x.Changeable ? "  [can change here]" : x.Source == "This app" ? "  [key remap]" : ""), false);
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4, 10, 4, 10) };
                var go = PageBuilder.MakeButton("Open selected", () => { f.DialogResult = DialogResult.OK; f.Close(); });
                var cancel = PageBuilder.MakeButton("Cancel", () => { f.DialogResult = DialogResult.Cancel; f.Close(); });
                bar.Controls.Add(go); bar.Controls.Add(cancel); f.AcceptButton = go; f.CancelButton = cancel;
                var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 4, 14, 4) }; wrap.Controls.Add(boxes);
                f.Controls.Add(wrap); f.Controls.Add(bar); f.Controls.Add(top);
                if (f.ShowDialog() != DialogResult.OK) return;
                var chosen = new List<AppHotkey>();
                foreach (int i in boxes.CheckedIndices) chosen.Add(same[i]);
                if (chosen.Count == 0) { MessageBox.Show("Nothing was ticked.", App.Name); return; }
                foreach (var x in chosen.Where(c => c.App == HotkeyCatalog.ThisApp)) HotkeyPages.ChangeEntry(x, list);
                var others = chosen.Where(c => c.App != HotkeyCatalog.ThisApp).Select(c => c.App).Distinct().ToList();
                if (others.Count > 0) Opener.AskAndOpen(others);
            }
        }
    }

    // ---------------------------------------------------------------------- add / change dialog
    public static class EditDialog
    {
        /// <summary>keysOnly: for this app's own hotkeys only the keys can change.</summary>
        public static bool Show(AppHotkey e, List<AppHotkey> list, bool keysOnly = false)
        {
            using (var f = new Form { Text = keysOnly ? "Change hotkey" : (string.IsNullOrEmpty(e.Keys) ? "Add a hotkey" : "Change hotkey"), Width = 520, Height = 400,
                                      StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                                      BackColor = Theme.Page, Font = Theme.Body })
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14), AutoSize = false };
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var keys = new TextBox { Text = e.Keys, Dock = DockStyle.Fill };
                var action = new TextBox { Text = e.Action, Dock = DockStyle.Fill, Enabled = !keysOnly };
                var app = new ComboBox { Text = e.App, Dock = DockStyle.Fill, Enabled = !keysOnly };
                foreach (var a in list.Select(x => x.App).Concat(HotkeyCatalog.Targets().Select(x => x.App)).Distinct().OrderBy(x => x)) app.Items.Add(a);
                var scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Enabled = !keysOnly };
                scope.Items.Add("Everywhere (global)"); scope.Items.Add("Inside the app only"); scope.SelectedIndex = e.Scope == HkScope.Global ? 0 : 1;
                var notes = new TextBox { Text = e.Notes, Dock = DockStyle.Fill, Enabled = !keysOnly };
                var check = new Label { UseMnemonic = false, AutoSize = false, Dock = DockStyle.Fill, Height = 60, ForeColor = Theme.Muted };
                Action<string, Control> row = (label, c) => { t.Controls.Add(new Label { UseMnemonic = false, Text = label, AutoSize = true, Margin = new Padding(0, 6, 0, 0) }); t.Controls.Add(c); };
                row("Keys", keys);
                row("", new Label { UseMnemonic = false, Text = "Click the box and press the keys, or type them like Ctrl + Alt + K.", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small });
                row("What it does", action); row("App", app); row("Works", scope); row("Notes", notes);
                t.Controls.Add(new Label()); t.Controls.Add(check);

                keys.KeyDown += (s, ev) =>
                {
                    bool win = Native.KeyIsDown(0x5B) || Native.KeyIsDown(0x5C);
                    var k = ev.KeyCode;
                    bool modOnly = k == Keys.ControlKey || k == Keys.Menu || k == Keys.ShiftKey || k == Keys.LWin || k == Keys.RWin;
                    bool special = (k >= Keys.F1 && k <= Keys.F24) || k == Keys.Scroll || k == Keys.Pause || k == Keys.Insert || k == Keys.PrintScreen || k == Keys.Apps;
                    if (modOnly) return;
                    if (ev.Control || ev.Alt || win || special)
                    {
                        uint m = 0; if (ev.Control) m |= HotkeyText.CTRL; if (ev.Alt) m |= HotkeyText.ALT; if (ev.Shift) m |= HotkeyText.SHIFT; if (win) m |= HotkeyText.WIN;
                        keys.Text = HotkeyText.Format(m, k); keys.SelectionStart = keys.Text.Length;
                        ev.SuppressKeyPress = true; ev.Handled = true;
                    }
                };
                Action validate = () =>
                {
                    string n = HotkeyText.Normalize(keys.Text);
                    if (n == null) { check.Text = keys.Text.Trim().Length == 0 ? "" : "Not one key combination - it will be kept as text and not checked."; check.ForeColor = Theme.Muted; return; }
                    var msgs = new List<string>();
                    string sys = HotkeyCatalog.SystemUse(n); if (sys != null) msgs.Add("Windows uses it: " + sys);
                    foreach (var o in list.Where(x => !x.Hidden && x != e && x.Id != e.Id && x.Combo == n)) msgs.Add(o.App + " uses it: " + o.Action);
                    uint m; Keys k; HotkeyText.TryParse(n, out m, out k);
                    if (m != 0 && k != Keys.None && n != HotkeyText.Normalize(e.Keys) && HotkeyProbe.IsTaken(m, k)) msgs.Add("A running program holds it right now.");
                    check.Text = msgs.Count == 0 ? "Free: no clash found." : "Warning: " + string.Join("  |  ", msgs.ToArray());
                    check.ForeColor = msgs.Count == 0 ? Theme.Good : Theme.Bad;
                };
                keys.TextChanged += delegate { validate(); };
                validate();

                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4, 10, 4, 10) };
                bar.Controls.Add(PageBuilder.MakeButton("Save", () => { f.DialogResult = DialogResult.OK; f.Close(); }));
                bar.Controls.Add(PageBuilder.MakeButton("Cancel", () => { f.DialogResult = DialogResult.Cancel; f.Close(); }));
                f.AcceptButton = (Button)bar.Controls[0]; f.CancelButton = (Button)bar.Controls[1];
                f.Controls.Add(t); f.Controls.Add(bar);
                if (f.ShowDialog() != DialogResult.OK) return false;
                if (keys.Text.Trim().Length == 0) { MessageBox.Show("Enter the keys.", App.Name); return false; }
                if (check.ForeColor == Theme.Bad &&
                    MessageBox.Show(check.Text + "\n\nSave anyway?", App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
                e.Keys = HotkeyText.Normalize(keys.Text) ?? keys.Text.Trim();
                if (!keysOnly)
                {
                    e.Action = action.Text.Trim(); e.App = app.Text.Trim().Length == 0 ? "Other" : app.Text.Trim();
                    e.Scope = scope.SelectedIndex == 0 ? HkScope.Global : HkScope.InApp; e.Notes = notes.Text.Trim();
                }
                return true;
            }
        }
    }
}
