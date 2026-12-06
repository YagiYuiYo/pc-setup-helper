// Mouse: side buttons scroll the window under the cursor, a filter for the worn wheel sensor, and pointer settings.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace KPSH
{
    public class MouseModule : ModuleBase
    {
        public override string Id { get { return "mouse"; } }
        public override string Title { get { return "Mouse"; } }
        public override string Summary { get { return "Delux vertical mouse: side buttons page through the window under the cursor, and the wheel filter removes the stray back-and-forth jumps."; } }
        public override string Glyph { get { return ""; } }

        const byte VK_PRIOR = 0x21, VK_NEXT = 0x22;
        bool side, activate, wheelFilter; int wheelMs;
        readonly bool[] xSwallowed = new bool[3];
        readonly Timer repeat = new Timer();
        byte repeatVk;
        int lastDir; uint lastTime; bool pendingReverse; int blocked;

        protected override void OnInit()
        {
            side = Settings.GetBool("mouse.sideButtons", true);
            activate = Settings.GetBool("mouse.bringToFront", true);
            wheelFilter = Settings.GetBool("mouse.wheelFilter", true);
            wheelMs = Settings.GetInt("mouse.wheelFilterMs", 80);
            repeat.Tick += delegate { if (repeatVk != 0) { Hooks.Key(repeatVk, false); repeat.Interval = 90; } };
            Hooks.AddMouseHandler(OnMouse);
        }

        protected override void OnDisable() { SideRelease(); }

        bool OnMouse(int msg, Native.MSLL d)
        {
            if (!Enabled) return false;
            if (msg == Native.WM_MOUSEWHEEL) return FilterWheel(d);
            if (!side || (msg != Native.WM_XBUTTONDOWN && msg != Native.WM_XBUTTONUP)) return false;
            int xb = (int)(d.mouseData >> 16);
            if (xb != 1 && xb != 2) return false;
            if (msg == Native.WM_XBUTTONDOWN)
            {
                if (ForegroundIsFullscreen()) { xSwallowed[xb] = false; return false; }   // games keep normal Back/Forward
                xSwallowed[xb] = true; var pt = d.pt;
                App.OnUi(() => SidePress(xb, pt));
                return true;
            }
            if (!xSwallowed[xb]) return false;
            xSwallowed[xb] = false;
            App.OnUi(SideRelease);
            return true;
        }

        // Wheel filter: a single tick in the opposite direction arriving within wheelMs of the last tick is sensor bounce.
        // A real change of direction sends two or more ticks, so the second one always gets through.
        bool FilterWheel(Native.MSLL d)
        {
            if (!wheelFilter || (d.flags & 1) != 0) return false;          // ignore software-generated scrolls
            int dir = Math.Sign((short)(d.mouseData >> 16));
            if (dir == 0) return false;
            if (lastDir == 0 || dir == lastDir) { lastDir = dir; lastTime = d.time; pendingReverse = false; return false; }
            if (!pendingReverse && unchecked(d.time - lastTime) < (uint)wheelMs)
            {
                pendingReverse = true; blocked++;
                return true;                                               // drop the stray tick
            }
            lastDir = dir; lastTime = d.time; pendingReverse = false;     // genuine reversal
            return false;
        }

        void SidePress(int xb, Native.POINT pt)
        {
            byte vk = xb == 1 ? VK_NEXT : VK_PRIOR;
            IntPtr target = Native.GetAncestor(Native.WindowFromPoint(pt), 2);
            if (activate && target != IntPtr.Zero && target != Native.GetForegroundWindow() && !IsShell(target)) Activate(target);
            Hooks.Key(vk, false);
            repeatVk = vk; repeat.Interval = 400; repeat.Start();
        }

        void SideRelease() { repeat.Stop(); if (repeatVk != 0) { Hooks.Key(repeatVk, true); repeatVk = 0; } }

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

        // ---- Windows pointer settings ----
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
            get { return !Enabled ? "Off" : "Side buttons " + (side ? "on" : "off") + ", wheel filter " + (wheelFilter ? "on (" + blocked + " stray ticks blocked)" : "off"); }
        }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Mouse helper", "Master switch for everything on this page except the Windows pointer settings.", Enabled, v => Enabled = v);

            p.Section("Side buttons");
            p.Toggle("Buttons 4 / 5 page through the window under the cursor", "Button 4 (rear) = Page Down, button 5 (front) = Page Up. Hold to repeat. Full-screen games get normal Back/Forward.",
                     side, v => { side = v; Settings.Set("mouse.sideButtons", v); });
            p.Toggle("Bring that window to the front first", "On: the window you point at becomes active, exactly like clicking it. Off: only the active window scrolls.",
                     activate, v => { activate = v; Settings.Set("mouse.bringToFront", v); });
            p.Note("Requirement: in the Delux mouse app, buttons 4 and 5 stay on 'Default' (Backward / Forward). This app turns those into Page Down / Page Up.");

            p.Section("Wheel filter");
            p.Toggle("Remove stray reverse ticks", "Your wheel sensor sometimes sends one tick the wrong way during fast scrolling (measured: 31 of 194 ticks). This drops those ticks.",
                     wheelFilter, v => { wheelFilter = v; Settings.Set("mouse.wheelFilter", v); });
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            row.Controls.Add(new Label { UseMnemonic = false, Text = "Ignore a reverse tick that comes within", Font = Theme.Body, AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            var num = new NumericUpDown { Minimum = 30, Maximum = 200, Increment = 10, Value = Math.Max(30, Math.Min(200, wheelMs)), Width = 70, Font = Theme.Body };
            num.ValueChanged += delegate { wheelMs = (int)num.Value; Settings.Set("mouse.wheelFilterMs", wheelMs); };
            row.Controls.Add(num);
            row.Controls.Add(new Label { UseMnemonic = false, Text = "ms of the last tick (default 80; the stray ticks arrive 2-52 ms after a normal one).", Font = Theme.Body, AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
            p.Panel.Controls.Add(row);
            p.Live(() => "Stray ticks blocked since start: " + blocked, null);
            p.Note("This is a hardware wear issue (dust or wear in the wheel's sensor). The filter hides it completely; cleaning the wheel with compressed air may also reduce it.");

            p.Section("Windows pointer settings");
            p.Live(PointerSummary, null);
            p.Buttons("Apply recommended (acceleration off, speed 10, 5 lines, 500 ms)", (Action)ApplyRecommended,
                      "Open Windows mouse settings", (Action)(() => System.Diagnostics.Process.Start("ms-settings:mousetouchpad")));
            return p.Panel;
        }
    }
}
