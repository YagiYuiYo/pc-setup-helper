// Mouse malfunction compensation: a quiet background check of the connected mouse, the 8-second check,
// and the fixes (wheel filter, click debounce). The section on the Mouse page shows only once a problem is found.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KPSH
{
    public partial class MouseModule
    {
        MouseHealth health = new MouseHealth();
        volatile MouseHealth quick;   // the 8-second check while it runs
        readonly ClickDebounce debounce = new ClickDebounce();
        readonly System.Threading.Timer[] releaseTimers = new System.Threading.Timer[2];
        readonly int[] releaseNumber = new int[2];
        readonly HashSet<Symptom> found = new HashSet<Symptom>();
        readonly Timer healthTimer = new Timer { Interval = 60 * 1000 };
        System.Threading.Timer wheelTimer; int wheelNumber;   // a wheel step held back by the filter
        bool clickDebounce; volatile bool healthChanged; string mouseIds = "";

        const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;

        void InitCompensation()
        {
            // 1.0 and 1.1 had the wheel filter on unless switched off; a new PC starts with every fix off until the check finds a problem.
            if (Settings.Get("mouse.wheelFilter", null) == null) Settings.Set("mouse.wheelFilter", Settings.UsedBefore);   // decided once, kept
            wheelFilter = Settings.GetBool("mouse.wheelFilter", false);
            clickDebounce = Settings.GetBool("mouse.clickDebounce", false);
            foreach (var id in Settings.Get("mouse.health.found", "").Split(',')) { var s = MouseHealth.FromId(id); if (s != null) found.Add(s.Value); }
            mouseIds = MouseIds();
            if (Settings.Get("mouse.health.mice", "") == mouseIds) health = MouseHealth.Load(Settings.Get("mouse.health", ""));
            else NewMouse();
            for (int b = 0; b < 2; b++) { int bb = b; releaseTimers[b] = new System.Threading.Timer(_ => ReleaseClick(bb), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); }
            wheelTimer = new System.Threading.Timer(_ => Scroll(wheel.Expire(wheelNumber)), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            healthTimer.Tick += delegate { CheckHealth(); };
            healthTimer.Start();
        }

        // Another mouse was plugged in (or the first start): a new background check. Earlier findings stay until the fixes are off.
        void NewMouse()
        {
            health = new MouseHealth();
            Settings.Set("mouse.health.mice", mouseIds);
            Settings.Set("mouse.health", health.Save());
        }

        void CheckHealth()
        {
            string ids = MouseIds();
            if (ids != mouseIds) { mouseIds = ids; if (ids.Length > 0) { NewMouse(); Log.Info(Id, "a new mouse: checking it in the background"); } return; }
            if (!healthChanged) return;
            healthChanged = false;
            Settings.Set("mouse.health", health.Save());
            Report(health.Found(false), "background check");
        }

        // New findings: remembered, logged, and told once.
        void Report(List<Symptom> now, string how)
        {
            var added = now.Where(s => !found.Contains(s)).ToList();
            if (added.Count == 0) return;
            foreach (var s in added) found.Add(s);
            Settings.Set("mouse.health.found", string.Join(",", found.Select(MouseHealth.Id).ToArray()));
            Log.Info(Id, how + " found: " + string.Join("; ", added.Select(MouseHealth.Name).ToArray()) + " (" + health.Save() + ")");
            if (how == "background check") App.Notify("Your mouse has a problem: " + MouseHealth.Name(added[0]).ToLowerInvariant() + ". The Mouse page shows a fix.");
        }

        static readonly Regex VidPid = new Regex(@"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase);
        static string MouseIds()
        {
            try { return string.Join(" ", MouseKeyWatch.MouseNames().Select(n => VidPid.Match(n)).Where(m => m.Success).Select(m => m.Value.ToUpperInvariant()).Distinct().OrderBy(x => x).ToArray()); }
            catch { return ""; }
        }

        // ---------- in the hook (fast; nothing here waits) ----------
        /// <summary>Feeds the checks and applies the click debounce. True: swallow the event.</summary>
        bool Compensate(int msg, Native.MSLL d)
        {
            int b = msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ? 0 : msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP ? 1 : -1;
            if (msg == Native.WM_MOUSEWHEEL)
            {
                if ((d.flags & 1) != 0) return false;   // scrolling made by software
                int delta = (short)(d.mouseData >> 16);
                health.Wheel(delta, d.time); var q = quick; if (q != null) q.Wheel(delta, d.time);
                healthChanged = true;
                return false;
            }
            if (b < 0) return false;
            bool down = msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN;
            health.Button(b, down, d.time); var q2 = quick; if (q2 != null) q2.Button(b, down, d.time);
            healthChanged = true;
            if (!Enabled || !clickDebounce) return false;
            if (down) return debounce.Down(b);
            releaseNumber[b] = debounce.Up(b);
            releaseTimers[b].Change(debounce.WithinMs, System.Threading.Timeout.Infinite);
            return true;
        }

        /// <summary>The wheel filter. True: swallow the step. Steps that prove real are sent on from another thread, never from inside the hook.</summary>
        bool FilterWheel(int delta, uint time)
        {
            int send; bool swallow = wheel.Step(delta, time, out send);
            if (send != 0) System.Threading.ThreadPool.QueueUserWorkItem(_ => Scroll(send));
            if (wheel.Holding) { wheelNumber = wheel.Number; wheelTimer.Change(WheelFilter.HoldMs, System.Threading.Timeout.Infinite); }
            return swallow;
        }

        static void Scroll(int delta) { if (delta != 0) Native.mouse_event(0x0800u, 0, 0, unchecked((uint)delta), Hooks.Mark); }

        // The moment after letting go passed without a bounce: the release goes on to Windows.
        void ReleaseClick(int b)
        {
            if (!debounce.Expire(b, releaseNumber[b])) return;
            Native.mouse_event(b == 0 ? 0x0004u : 0x0010u, 0, 0, 0, Hooks.Mark);
        }

        bool ShowCompensation { get { return found.Count > 0 || wheelFilter || clickDebounce; } }

        string CompensationStatus()
        {
            var on = new List<string>();
            if (wheelFilter) on.Add("wheel filter (" + wheel.Blocked + " stray steps blocked)");
            if (clickDebounce) on.Add("click debounce (" + debounce.Blocked + " bounces blocked)");
            return on.Count == 0 ? "" : "; " + string.Join(", ", on.ToArray());
        }

        // ---------- the page ----------
        void CompensationSection(PageBuilder p)
        {
            int start = p.Panel.Controls.Count;
            p.Section("Mouse malfunction compensation");
            p.Note("The app checks the mouse while you use it and found a problem. Nothing changes until you turn on a fix.");

            int w0 = p.Panel.Controls.Count;
            p.Live(() => MouseHealth.Name(Symptom.WheelJumps) + ": " + Count(health.WheelJumps, health.WheelSteps, "scroll step", "scroll steps") + ".", () => Theme.Text);
            p.Note(MouseHealth.Cause(Symptom.WheelJumps));
            p.Toggle("Use the wheel filter", "Hides steps the wrong way, also when a few come in a row. When you change direction yourself right after scrolling, the first step can arrive a moment later (about a tenth of a second). Touchpads are left alone.",
                     wheelFilter, v => { wheelFilter = v; Settings.Set("mouse.wheelFilter", v); });
            p.Live(() => "Stray steps blocked since start: " + wheel.Blocked, null);
            int w1 = p.Panel.Controls.Count;

            p.Live(() => ButtonLine(), () => Theme.Text);
            p.Note(MouseHealth.Cause(Symptom.DoubleClicks));
            p.Toggle("Use click debounce", "When the left or right button bounces, the extra press or release is ignored. Each release reaches Windows 35 ms later, which you will not notice.",
                     clickDebounce, v => { clickDebounce = v; Settings.Set("mouse.clickDebounce", v); });
            p.Live(() => "Bounces blocked since start: " + debounce.Blocked, null);
            int c1 = p.Panel.Controls.Count;

            var all = new List<Control>(); var wheelPart = new List<Control>(); var clickPart = new List<Control>();
            for (int i = start; i < c1; i++) all.Add(p.Panel.Controls[i]);
            for (int i = w0; i < w1; i++) wheelPart.Add(p.Panel.Controls[i]);
            for (int i = w1; i < c1; i++) clickPart.Add(p.Panel.Controls[i]);

            string shown = null;
            Action update = () =>
            {
                bool wheelOn = found.Contains(Symptom.WheelJumps) || wheelFilter;
                bool clickOn = found.Contains(Symptom.DoubleClicks) || found.Contains(Symptom.DragDrops) || clickDebounce;
                string now = ShowCompensation + "" + wheelOn + clickOn;
                if (now == shown) return;
                shown = now;
                p.Panel.SuspendLayout();
                foreach (var c in all) c.Visible = ShowCompensation;
                foreach (var c in wheelPart) c.Visible = ShowCompensation && wheelOn;
                foreach (var c in clickPart) c.Visible = ShowCompensation && clickOn;
                p.Panel.ResumeLayout();
            };
            var t = new Timer { Interval = 1000 };
            t.Tick += delegate { update(); };
            t.Start(); p.Panel.Disposed += delegate { t.Dispose(); };
            update();
        }

        static string Count(int bad, int of, string one, string many)
        {
            if (bad == 0) return "found by a check (the counts start again with each new mouse)";
            return bad + " of " + of + " " + (of == 1 ? one : many);
        }

        string ButtonLine()
        {
            var parts = new List<string>();
            if (health.DoubleClicks > 0) parts.Add(Count(health.DoubleClicks, health.Clicks, "click", "clicks") + " counted twice");
            if (health.DragDrops > 0) parts.Add(health.DragDrops + (health.DragDrops == 1 ? " held button" : " held buttons") + " let go by itself");
            return "A button switch bounces: " + (parts.Count == 0 ? "found by a check (the counts start again with each new mouse)" : string.Join(", ", parts.ToArray())) + ".";
        }

        // ---------- the 8-second check ----------
        void RunCheck(Control owner)
        {
            using (var f = new Form { Text = "Check my mouse", Width = 520, Height = 330, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                                      MaximizeBox = false, MinimizeBox = false, BackColor = Theme.Page, Font = Theme.Body, ShowInTaskbar = false })
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16) };
                var step = new Label { UseMnemonic = false, Font = Theme.H2, AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
                var hint = new Label { UseMnemonic = false, AutoSize = false, Width = 470, Height = 70, ForeColor = Theme.Muted };
                var box = new Button { Text = "Click here", Width = 200, Height = 70, FlatStyle = FlatStyle.Flat, BackColor = Theme.AccentLight, ForeColor = Theme.Accent, Visible = false, Margin = new Padding(0, 4, 0, 4) };
                var left = new Label { UseMnemonic = false, AutoSize = true, Font = Theme.Bold };
                t.Controls.Add(step); t.Controls.Add(hint); t.Controls.Add(box); t.Controls.Add(left);
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4, 10, 10, 10) };
                var close = PageBuilder.MakeButton("Cancel", () => f.Close());
                bar.Controls.Add(close);
                f.Controls.Add(t); f.Controls.Add(bar);

                var q = new MouseHealth();
                int phase = 0; DateTime phaseEnd = DateTime.MinValue; bool clicked = false;
                var tick = new Timer { Interval = 100 };
                Action finish = () =>
                {
                    tick.Stop(); quick = null; phase = 3; box.Visible = false; left.Text = "";
                    var res = q.Found(true);
                    step.Text = res.Count == 0 ? "No problem found" : "Problem found";
                    if (res.Count == 0)
                        hint.Text = q.WheelSteps == 0 && q.Clicks == 0 ? "No scrolling or clicks reached the app. Try again, and use the mouse you want to check."
                                  : "Nothing went wrong in this short check. Rare faults show up over time, so the app keeps checking quietly while you use the mouse.";
                    else
                    {
                        hint.Text = string.Join(". ", res.Select(MouseHealth.Name).ToArray()) + ". The Mouse page now shows a fix for it.";
                        Report(res, "8-second check");
                    }
                    close.Text = "Close";
                };
                tick.Tick += delegate
                {
                    double s = (phaseEnd - DateTime.Now).TotalSeconds;
                    if (phase == 1)
                    {
                        left.Text = "Scroll steps seen: " + q.WheelSteps + "   |   " + Math.Max(0, Math.Ceiling(s)) + " s left";
                        if (s <= 0) { phase = 2; phaseEnd = DateTime.Now.AddSeconds(10); clicked = false; step.Text = "2. Click the box 10 times"; hint.Text = "Click at your own pace, with the left button."; box.Visible = true; box.Focus(); }
                    }
                    else if (phase == 2)
                    {
                        if (!clicked && q.Clicks > 0) { clicked = true; phaseEnd = DateTime.Now.AddSeconds(4); s = 4; }   // the 4 seconds start with the first click
                        left.Text = "Clicks: " + q.Clicks + " of 10" + (clicked ? "   |   " + Math.Max(0, Math.Ceiling(s)) + " s left" : "");
                        if (q.Clicks >= 10 || s <= 0) finish();
                    }
                };
                f.Shown += delegate
                {
                    quick = q; phase = 1; phaseEnd = DateTime.Now.AddSeconds(4);
                    step.Text = "1. Scroll down with the wheel";
                    hint.Text = "Roll the wheel steadily, as when reading a long page. The page here does not move; the app only counts the steps.";
                    tick.Start();
                };
                f.FormClosed += delegate { tick.Dispose(); quick = null; };
                f.ShowDialog(owner == null ? null : owner.FindForm());
            }
        }
    }
}
