// Mouse: opens the mouse's own app, lets you choose what the extra buttons do, filters a worn wheel sensor, and pointer settings.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KPSH
{
    public class MouseModule : ModuleBase
    {
        public override string Id { get { return "mouse"; } }
        public override string Title { get { return "Mouse"; } }
        public override string Summary { get { return "Choose what the extra mouse buttons do, open your mouse's own app, and filter stray back-and-forth wheel jumps."; } }
        public override string Glyph { get { return ""; } }

        static readonly MouseBtn[] AllButtons = { MouseBtn.Back, MouseBtn.Forward, MouseBtn.Middle, MouseBtn.TiltLeft, MouseBtn.TiltRight };
        bool activate, clickToActivate, wheelFilter, sideSeen, tiltSeen;
        readonly Dictionary<MouseBtn, string> choice = new Dictionary<MouseBtn, string>(), custom = new Dictionary<MouseBtn, string>();
        readonly WheelFilter wheel = new WheelFilter();
        readonly bool[] swallowed = new bool[5];
        readonly Timer repeat = new Timer();
        byte[] held; MouseBtn heldButton;   // keys held down by a button that repeats
        uint lastTilt; MouseBtn lastTiltButton;
        string lastPress = "No button pressed yet.";
        readonly MouseKeyWatch keyWatch = new MouseKeyWatch();
        string mouseKey;   // a key the mouse sent itself instead of a side button, once seen
        int reportedButtons; bool reportedTilt;

        protected override void OnInit()
        {
            activate = Settings.GetBool("mouse.bringToFront", true);
            clickToActivate = Settings.GetBool("mouse.clickToActivate", true);
            wheelFilter = Settings.GetBool("mouse.wheelFilter", true);
            wheel.WithinMs = Settings.GetInt("mouse.wheelFilterMs", 80);
            sideSeen = Settings.GetBool("mouse.sideSeen", false);
            tiltSeen = Settings.GetBool("mouse.tiltSeen", false);
            bool sideWasOn = Settings.GetBool("mouse.sideButtons", true);   // the single switch of 1.0
            foreach (var b in AllButtons)
            {
                choice[b] = Settings.Get(ButtonMap.SettingKey(b), ButtonMap.StartingChoice(b, sideWasOn));
                custom[b] = Settings.Get(ButtonMap.SettingKey(b) + ".keys", "");
            }
            ButtonMap.Detect(out reportedButtons, out reportedTilt);
            repeat.Tick += delegate { if (held != null) { ButtonMap.KeyDown(held[held.Length - 1]); repeat.Interval = 90; } };
            Hooks.AddMouseHandler(OnMouse);
            keyWatch.MouseSentKey += OnMouseSentKey;
            App.OnUi(() => keyWatch.Start());
        }

        // The mouse's own app has turned a side button into a key: Windows never sees the button, so the choices here cannot work.
        void OnMouseSentKey(string key)
        {
            if (!Enabled || mouseKey != null) return;
            if (choice[MouseBtn.Back] == ButtonMap.Default && choice[MouseBtn.Forward] == ButtonMap.Default) return;   // nothing here to miss
            mouseKey = key;
            Log.Info(Id, "the mouse sent the key " + key + " itself: its own app has turned a side button into a key");
            App.Notify("Your mouse sent " + key + " as a key, so the choices for buttons 4 and 5 cannot work. Open the Mouse page to see how to fix it.");
        }

        protected override void OnDisable() { ReleaseHeld(); }

        bool HasSideButtons { get { return reportedButtons >= 5 || sideSeen; } }
        bool HasTilt { get { return reportedTilt || tiltSeen; } }

        // ---------- the hook (runs on the hook thread: decide fast, act on the UI thread) ----------
        bool OnMouse(int msg, Native.MSLL d)
        {
            if ((UIntPtr)(ulong)d.extra.ToInt64() == Hooks.Mark) return false;   // this app's own clicks
            // Only the wheel filter skips everything made by software. Many mouse apps (and drivers like the one of a Delux mouse)
            // read the mouse themselves and send its button presses on, which Windows marks as made by software: those must still work.
            if (msg == Native.WM_MOUSEWHEEL) return Enabled && wheelFilter && (d.flags & 1) == 0 && wheel.Drop((short)(d.mouseData >> 16), d.time);
            MouseBtn b; bool down;
            if (msg == Native.WM_XBUTTONDOWN || msg == Native.WM_XBUTTONUP)
            {
                int xb = (int)(d.mouseData >> 16);
                if (xb != 1 && xb != 2) return false;
                b = xb == 1 ? MouseBtn.Back : MouseBtn.Forward; down = msg == Native.WM_XBUTTONDOWN;
                if (!sideSeen) { sideSeen = true; App.OnUi(() => Settings.Set("mouse.sideSeen", true)); }
            }
            else if (msg == Native.WM_MBUTTONDOWN || msg == Native.WM_MBUTTONUP) { b = MouseBtn.Middle; down = msg == Native.WM_MBUTTONDOWN; }
            else if (msg == Native.WM_MOUSEHWHEEL)
            {
                int delta = (short)(d.mouseData >> 16);
                if (!ButtonMap.IsNotch(delta)) return false;   // a touchpad scrolling sideways
                if (!tiltSeen) { tiltSeen = true; App.OnUi(() => Settings.Set("mouse.tiltSeen", true)); }
                return Enabled && Tilt(delta > 0 ? MouseBtn.TiltRight : MouseBtn.TiltLeft, d.time);
            }
            else return false;
            if (!Enabled) { if (down && b != MouseBtn.Middle) App.OnUi(() => Trace(ButtonMap.Name(b) + ": the Mouse helper is off")); return false; }

            int i = (int)b;
            if (down)
            {
                bool full = choice[b] == ButtonMap.Default ? false : ForegroundIsFullscreen();
                if (b != MouseBtn.Middle) { string src = (d.flags & 1) != 0 ? "sent on by software" : "from the mouse"; App.OnUi(() => Trace(ButtonMap.Name(b) + " " + src + (choice[b] == ButtonMap.Default ? ", set to Default: left to Windows" : full ? ", full-screen window: left to Windows" : ""))); }
                if (choice[b] == ButtonMap.Default || full) { swallowed[i] = false; return false; }   // games keep the normal buttons
                swallowed[i] = true;
                Native.POINT pt; Native.GetCursorPos(out pt);   // not d.pt: that one ignores display scaling
                App.OnUi(() => Press(b, pt));
                return true;
            }
            if (!swallowed[i]) return false;
            swallowed[i] = false;
            App.OnUi(() => Release(b));
            return true;
        }

        // A tilted wheel sends a stream of events while held, and no "released".
        bool Tilt(MouseBtn b, uint time)
        {
            if (choice[b] == ButtonMap.Default || ForegroundIsFullscreen()) return false;
            bool sameStream = b == lastTiltButton && unchecked(time - lastTilt) < 400;
            lastTilt = time; lastTiltButton = b;
            if (sameStream && !ButtonMap.Find(choice[b]).Repeat) return true;   // one copy, not twenty
            Native.POINT pt; Native.GetCursorPos(out pt);
            App.OnUi(() => { Press(b, pt); Release(b); });
            return true;
        }

        void Press(MouseBtn b, Native.POINT pt)
        {
            var a = ButtonMap.Find(choice[b]);
            lastPress = ButtonMap.Name(b) + ": " + ButtonMap.Describe(b, a.Id, custom[b]);
            if (a.Id == ButtonMap.Off) return;
            if (a.Id == ButtonMap.DoubleClick) { ButtonMap.Click(true, 2); return; }
            if (a.Id == ButtonMap.MiddleClick) { ButtonMap.Click(false, 1); return; }
            byte[] keys = a.Id == ButtonMap.Custom ? ButtonMap.KeysOf(custom[b]) : a.Keys;
            if (keys == null || keys.Length == 0) return;

            IntPtr target = Native.GetAncestor(Native.WindowFromPoint(pt), 2);
            IntPtr before = Native.GetForegroundWindow(); string how = "no change needed";
            if (!activate) how = "bringing to the front is off";
            else if (target == IntPtr.Zero || IsShell(target)) how = "pointer over the taskbar or desktop";
            else if (target != before)
            {
                if (clickToActivate) { ButtonMap.Click(true, 1); how = "clicked it"; }   // exactly like clicking the window yourself
                else { Activate(target); how = "brought it forward"; }
            }
            if (b != MouseBtn.Middle)
            {
                string line = "pointer over " + WindowName(target) + ", active was " + WindowName(before) + ": " + how + ", then " + ButtonMap.Describe(b, a.Id, custom[b]);
                var check = new Timer { Interval = 300 };
                check.Tick += delegate { check.Dispose(); Trace(line + "; active now " + WindowName(Native.GetForegroundWindow())); };
                check.Start();
            }
            if (a.Repeat)
            {
                ReleaseHeld();
                foreach (var k in keys) ButtonMap.KeyDown(k);
                held = keys; heldButton = b; repeat.Interval = 400; repeat.Start();
            }
            else ButtonMap.Tap(keys);
        }

        // A short record of the first presses after each start, in the activity log: what came in, where the pointer was, what happened.
        int traced;
        void Trace(string s) { if (traced++ < 40) Log.Info(Id, "press: " + s); }

        static string WindowName(IntPtr h)
        {
            if (h == IntPtr.Zero) return "nothing";
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            try { using (var pr = Process.GetProcessById((int)pid)) return pr.ProcessName + " (" + Native.WindowClass(h) + ")"; }
            catch { return Native.WindowClass(h); }
        }

        void Release(MouseBtn b) { if (held != null && heldButton == b) ReleaseHeld(); }

        void ReleaseHeld()
        {
            repeat.Stop();
            if (held == null) return;
            for (int i = held.Length - 1; i >= 0; i--) ButtonMap.KeyUp(held[i]);
            held = null;
        }

        static void Activate(IntPtr hwnd)
        {
            IntPtr fg = Native.GetForegroundWindow(); uint pid;
            uint fgThread = Native.GetWindowThreadProcessId(fg, out pid), me = Native.GetCurrentThreadId();
            bool attached = fg != IntPtr.Zero && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
            if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9);
            Native.BringWindowToTop(hwnd); Native.SetForegroundWindow(hwnd);
            if (attached) Native.AttachThreadInput(me, fgThread, false);
        }

        static bool IsShell(IntPtr h)
        {
            string c = Native.WindowClass(h);
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Progman" || c == "WorkerW";
        }

        static bool ForegroundIsFullscreen()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || IsShell(fg)) return false;
            Native.RECT r; if (!Native.GetWindowRect(fg, out r)) return false;
            var mi = new Native.MONITORINFO(); mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(fg, 2), ref mi)) return false;
            return r.L <= mi.rcMonitor.L && r.T <= mi.rcMonitor.T && r.R >= mi.rcMonitor.R && r.B >= mi.rcMonitor.B;
        }

        // ---------- the mouse's own app ----------
        void OpenMouseApp(Control near, Label status)
        {
            List<DeviceInfo> mice;
            Cursor.Current = Cursors.WaitCursor;
            try { mice = DevicesModule.Inventory().Where(d => d.Type.StartsWith("Mouse")).ToList(); }
            catch (Exception ex) { Log.Error(Id, "looking for the mouse", ex); mice = new List<DeviceInfo>(); }
            var shortcuts = ButtonMap.StartMenuShortcuts();
            Cursor.Current = Cursors.Default;

            foreach (var m in mice.Where(m => m.App != null))
            {
                string s = ButtonMap.PickApp(shortcuts, m.App.DetectName);
                if (s != null) { Launch(s, status); return; }
            }
            var missing = mice.FirstOrDefault(m => m.App != null && !m.AppInstalled);
            var devices = App.Get<DevicesModule>();
            if (missing != null && devices != null) { devices.OfferInstall(missing, status); return; }

            var others = ButtonMap.MouseShortcuts(shortcuts);
            if (others.Count == 1) { Launch(others[0], status); return; }
            if (others.Count > 1)
            {
                var menu = new ContextMenuStrip { Font = Theme.Body };
                foreach (var s in others) { string path = s; menu.Items.Add(System.IO.Path.GetFileNameWithoutExtension(s), null, delegate { Launch(path, status); }); }
                menu.Show(near, new Point(0, near.Height));
                return;
            }
            status.Text = "No app for this mouse was found, so Windows' mouse settings are open instead."; status.ForeColor = Theme.Muted;
            Process.Start("ms-settings:mousetouchpad");
        }

        void Launch(string shortcut, Label status)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(shortcut);
            try { Process.Start(shortcut); status.Text = "Opened " + name + "."; status.ForeColor = Theme.Good; Log.Info(Id, "opened " + name); }
            catch (Exception ex) { status.Text = name + " did not start: " + ex.Message; status.ForeColor = Theme.Bad; }
        }

        // ---------- choosing keys ----------
        static string RecordKeys(string current)
        {
            using (var f = new Form { Text = "Choose keys", Width = 480, Height = 260, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                                      MaximizeBox = false, MinimizeBox = false, BackColor = Theme.Page, Font = Theme.Body, ShowInTaskbar = false })
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14) };
                t.Controls.Add(new Label { UseMnemonic = false, Text = "Click the box, then press the keys the button should send.", AutoSize = true, Margin = new Padding(0, 0, 0, 6) });
                var box = new TextBox { Text = current, Width = 420, ReadOnly = true, BackColor = Color.White };
                var check = new Label { UseMnemonic = false, AutoSize = false, Width = 420, Height = 64, ForeColor = Theme.Muted, Margin = new Padding(0, 6, 0, 0) };
                t.Controls.Add(box); t.Controls.Add(check);
                box.PreviewKeyDown += (s, e) => { e.IsInputKey = true; };   // Tab, Enter and arrows are keys to record too
                box.KeyDown += (s, e) =>
                {
                    e.SuppressKeyPress = true; e.Handled = true;
                    var k = e.KeyCode;
                    if (k == Keys.ControlKey || k == Keys.Menu || k == Keys.ShiftKey || k == Keys.LWin || k == Keys.RWin) return;
                    uint m = 0; if (e.Control) m |= HotkeyText.CTRL; if (e.Alt) m |= HotkeyText.ALT; if (e.Shift) m |= HotkeyText.SHIFT;
                    if (Native.KeyIsDown(0x5B) || Native.KeyIsDown(0x5C)) m |= HotkeyText.WIN;
                    box.Text = HotkeyText.Format(m, k);
                };
                Button save = null;
                Action validate = () =>
                {
                    string n = HotkeyText.Normalize(box.Text);
                    string problem = box.Text.Length == 0 ? "" : n == null ? "That key cannot be sent by this app. Choose another one." : ButtonMap.CustomProblem(n);
                    if (problem != null) { check.Text = problem; check.ForeColor = Theme.Bad; if (save != null) save.Enabled = false; return; }
                    var uses = new List<string>();
                    string sys = HotkeyCatalog.SystemUse(n); if (sys != null) uses.Add("Windows: " + sys);
                    try { foreach (var h in HotkeyCatalog.Load().Where(h => !h.Hidden && h.Combo == n)) uses.Add(h.App + ": " + h.Action); } catch { }
                    check.Text = uses.Count == 0 ? "No other program is known to use these keys." : "What these keys do now (the button will do the same): " + string.Join("; ", uses.Distinct().ToArray());
                    check.ForeColor = uses.Count == 0 ? Theme.Good : Theme.Warn;
                    if (save != null) save.Enabled = true;
                };
                box.TextChanged += delegate { validate(); };
                string result = null;
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4, 10, 10, 10) };
                save = PageBuilder.MakeButton("Save", () => { result = HotkeyText.Normalize(box.Text); f.Close(); });
                bar.Controls.Add(save);
                bar.Controls.Add(PageBuilder.MakeButton("Cancel", () => f.Close()));
                f.Controls.Add(t); f.Controls.Add(bar);
                validate(); if (box.Text.Length == 0) save.Enabled = false;
                f.Shown += delegate { box.Focus(); };
                f.ShowDialog();
                return result;
            }
        }

        class Item
        {
            public ButtonAction A; public MouseBtn B; public MouseModule M;
            public override string ToString()
            {
                if (A.Id == ButtonMap.Default) return ButtonMap.DefaultLabel(B);
                if (A.Id == ButtonMap.Custom && ButtonMap.KeysOf(M.custom[B]) != null) return "Keys: " + M.custom[B];
                return A.Label;
            }
        }

        Control ButtonRow(MouseBtn b)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            row.Controls.Add(new Label { UseMnemonic = false, Text = ButtonMap.Name(b), Font = Theme.Body, AutoSize = false, Width = 220, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 0) });
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Width = 340, MaxDropDownItems = 16, AccessibleName = ButtonMap.Name(b), Margin = new Padding(0, 3, 8, 0) };
            foreach (var a in ButtonMap.ChoicesFor(b)) cb.Items.Add(new Item { A = a, B = b, M = this });
            var change = PageBuilder.MakeButton("Change keys", () => { });
            int last = -1; bool quiet = false;
            Action select = () =>
            {
                quiet = true;
                for (int i = 0; i < cb.Items.Count; i++) if (((Item)cb.Items[i]).A.Id == choice[b]) { cb.Items[i] = cb.Items[i]; cb.SelectedIndex = i; }
                last = cb.SelectedIndex; change.Visible = choice[b] == ButtonMap.Custom; quiet = false;
            };
            Func<bool> ask = () =>
            {
                string keys = RecordKeys(custom[b]);
                if (keys == null) return false;
                custom[b] = keys; Settings.Set(ButtonMap.SettingKey(b) + ".keys", keys); return true;
            };
            cb.SelectedIndexChanged += delegate
            {
                if (quiet || cb.SelectedIndex < 0) return;
                var it = (Item)cb.Items[cb.SelectedIndex];
                if (it.A.Id == ButtonMap.Custom && !ask()) { quiet = true; cb.SelectedIndex = last; quiet = false; return; }
                choice[b] = it.A.Id; Settings.Set(ButtonMap.SettingKey(b), it.A.Id); Log.Info(Id, ButtonMap.Name(b) + " = " + ButtonMap.Describe(b, it.A.Id, custom[b]));
                select(); App.RaiseStatusChanged();
            };
            cb.MouseWheel += (s, e) => { if (!cb.DroppedDown) ((HandledMouseEventArgs)e).Handled = true; };   // scrolling the page must not change it
            change.Click += delegate { if (ask()) select(); };
            row.Controls.Add(cb); row.Controls.Add(change);
            select();
            return row;
        }

        // ---------- Windows pointer settings ----------
        static string PointerSummary()
        {
            var m = new int[3]; Native.SystemParametersInfo(0x0003, 0, m, 0);
            int speed = 0; Native.SystemParametersInfo(0x0070, 0, ref speed, 0);
            int lines = 0; Native.SystemParametersInfo(0x0068, 0, ref lines, 0);
            return "Pointer speed " + speed + "/20   |   acceleration " + (m[2] == 0 ? "off" : "on") + "   |   wheel " + lines +
                   " lines per notch   |   double-click " + Native.GetDoubleClickTime() + " ms";
        }

        static void ApplyRecommended()
        {
            const uint F = 3;
            Native.SystemParametersInfo(0x0004, 0, new[] { 0, 0, 0 }, F);       // acceleration off
            Native.SystemParametersInfo(0x0071, 0, (IntPtr)10, F);               // speed 10 (1:1)
            Native.SystemParametersInfo(0x0069, 5, IntPtr.Zero, F);             // 5 lines per notch
            Native.SystemParametersInfo(0x0020, 500, IntPtr.Zero, F);           // double-click 500 ms
            Log.Info("mouse", "pointer settings set to recommended");
        }

        public override string Status
        {
            get
            {
                if (!Enabled) return "Off";
                var changed = new[] { MouseBtn.Back, MouseBtn.Forward, MouseBtn.Middle }.Where(b => choice[b] != ButtonMap.Default)
                              .Select(b => (b == MouseBtn.Back ? "button 4" : b == MouseBtn.Forward ? "button 5" : "middle") + " " + ButtonMap.Describe(b, choice[b], custom[b])).ToArray();
                string buttons = changed.Length == 0 ? "Buttons unchanged" : "Buttons: " + string.Join(", ", changed);
                return buttons + "; wheel filter " + (wheelFilter ? "on (" + wheel.Blocked + " stray ticks blocked)" : "off");
            }
        }

        public override Control CreatePage()
        {
            ButtonMap.Detect(out reportedButtons, out reportedTilt);   // a mouse may have been plugged in since
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Mouse helper", "Master switch for everything on this page except the Windows pointer settings and the mouse's own app.", Enabled, v => Enabled = v);

            p.Section("Your mouse's app");
            var appStatus = new Label { UseMnemonic = false, Font = Theme.Body, AutoSize = true, Margin = new Padding(0, 0, 0, 6), Visible = false };
            appStatus.TextChanged += delegate { appStatus.Visible = appStatus.Text.Length > 0; };
            var bar = p.Buttons("Open my mouse's app", (Action)(() => { }), "Open Windows mouse settings", (Action)(() => Process.Start("ms-settings:mousetouchpad")));
            var open = bar.Controls[0];
            open.Click += delegate { OpenMouseApp(open, appStatus); };
            p.Panel.Controls.Add(appStatus);
            p.Note("Opens the official app of the mouse that is connected, for its buttons, lighting and DPI. If it is not installed, the app offers to install it and asks first.");

            // ---- buttons: folded away when the mouse has no side buttons, or by choice ----
            p.Section("Buttons");
            string mode = Settings.Get("mouse.buttonSection", "auto");
            var folded = new List<Control>(); var open2 = new List<Control>();
            int start = p.Panel.Controls.Count;
            var why = p.Note("");
            var showBar = p.Buttons("Show button settings", (Action)(() => { mode = "show"; Settings.Set("mouse.buttonSection", mode); }));
            for (int i = start; i < p.Panel.Controls.Count; i++) folded.Add(p.Panel.Controls[i]);

            start = p.Panel.Controls.Count;
            p.Note("Choose what each button does, like in a mouse maker's app. Left and right click always stay as they are.");
            foreach (var b in AllButtons)
            {
                var row = ButtonRow(b);
                if (b == MouseBtn.TiltLeft || b == MouseBtn.TiltRight) row.Visible = HasTilt;
                p.Panel.Controls.Add(row);
            }
            p.Live(() => "Last button: " + lastPress, () => Theme.Text);
            var warn = p.Note(""); warn.ForeColor = Theme.Bad; warn.Height = 0;
            var warnTimer = new Timer { Interval = 1000 };
            warnTimer.Tick += delegate
            {
                if (mouseKey == null || warn.Text.Length > 0) return;
                warn.Text = "Your mouse itself sent the key " + mouseKey + ", so Windows never saw a side button. Its own app has set that button to a key. Press Open my mouse's app and set the side buttons back to Forward / Backward (in some apps: choose another profile).";
                warn.Height = PageBuilder.MeasureHeight(warn.Text, Theme.Body, warn.Width);
            };
            warnTimer.Start(); warn.Disposed += delegate { warnTimer.Dispose(); };
            p.Note("If pressing a side button does not change this line, your mouse's own app has given that button another job (such as a key), so Windows never sees the button. Set it back to Forward / Backward in that app, and the choice here takes over.");
            p.Toggle("Bring the window under the pointer to the front first", "On: a button works in the window you point at, even when another window is active. Off: it works in the active window.",
                     activate, v => { activate = v; Settings.Set("mouse.bringToFront", v); });
            p.Toggle("Do it with a click", "On: the first press after you point at another window also clicks once where the pointer is, which wakes up windows that ignore other ways. It is a real click: on a link or a button it presses it. Off: the window is brought forward without a click.",
                     clickToActivate, v => { clickToActivate = v; Settings.Set("mouse.clickToActivate", v); });
            p.Note("Only buttons that reach Windows can be changed here. DPI buttons, and buttons your mouse's own app has taken over, never reach Windows: change those in that app. Full-screen games always get the buttons' normal job.");
            p.Buttons("Hide these settings", (Action)(() => { mode = "hide"; Settings.Set("mouse.buttonSection", mode); }));
            for (int i = start; i < p.Panel.Controls.Count; i++) open2.Add(p.Panel.Controls[i]);

            Action showMode = () =>
            {
                bool show = mode == "show" || (mode == "auto" && HasSideButtons);
                p.Panel.SuspendLayout();
                foreach (var c in folded) c.Visible = !show;
                foreach (var c in open2) c.Visible = show && !IsTiltRow(c);
                why.Text = mode == "hide" ? "Hidden by your choice. What you chose for the buttons still works." : "Your mouse does not seem to have side buttons, so these settings are folded away.";
                p.Panel.ResumeLayout();
            };
            foreach (Control c in showBar.Controls) c.Click += delegate { showMode(); };
            ((FlowLayoutPanel)open2[open2.Count - 1]).Controls[0].Click += delegate { showMode(); };
            showMode();

            p.Section("Wheel filter");
            p.Toggle("Remove stray reverse ticks", "A worn wheel sensor sometimes sends one tick the wrong way during fast scrolling. This drops those ticks. Touchpads are left alone.",
                     wheelFilter, v => { wheelFilter = v; Settings.Set("mouse.wheelFilter", v); });
            var row2 = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            row2.Controls.Add(new Label { UseMnemonic = false, Text = "Ignore a reverse tick that comes within", Font = Theme.Body, AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            var num = new NumericUpDown { Minimum = 30, Maximum = 200, Increment = 10, Value = Math.Max(30, Math.Min(200, wheel.WithinMs)), Width = 70, Font = Theme.Body };
            num.ValueChanged += delegate { wheel.WithinMs = (int)num.Value; Settings.Set("mouse.wheelFilterMs", wheel.WithinMs); };
            row2.Controls.Add(num);
            row2.Controls.Add(new Label { UseMnemonic = false, Text = "ms of the last tick (default 80).", Font = Theme.Body, AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
            p.Panel.Controls.Add(row2);
            p.Live(() => "Stray ticks blocked since start: " + wheel.Blocked, null);
            p.Note("Stray ticks come from dust or wear in the wheel's sensor. The filter hides them; cleaning the wheel with compressed air may also reduce it.");

            p.Section("Windows pointer settings");
            p.Live(PointerSummary, null);
            p.Buttons("Apply recommended (acceleration off, speed 10, 5 lines, 500 ms)", (Action)ApplyRecommended);
            return p.Panel;
        }

        bool IsTiltRow(Control c)
        {
            if (HasTilt) return false;
            foreach (Control x in c.Controls) { var cb = x as ComboBox; if (cb != null && cb.Items.Count > 0 && ((Item)cb.Items[0]).B >= MouseBtn.TiltLeft) return true; }
            return false;
        }
    }
}
