// What each extra mouse button can do: the choices, a key combination you pick yourself, sending keys and clicks,
// and what the connected mice tell Windows about themselves (how many buttons, a tilting wheel).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KPSH
{
    public enum MouseBtn { Back, Forward, Middle, TiltLeft, TiltRight }

    public class ButtonAction
    {
        public readonly string Id, Label;
        public readonly bool Repeat;     // held down: repeats, like holding a key
        public readonly byte[] Keys;     // modifiers first; empty for the special choices
        public ButtonAction(string id, string label, bool repeat, params byte[] keys) { Id = id; Label = label; Repeat = repeat; Keys = keys; }
    }

    public static class ButtonMap
    {
        public const string Default = "default", Off = "off", DoubleClick = "doubleclick", MiddleClick = "middleclick", Custom = "custom";
        const byte CTRL = 0x11, SHIFT = 0x10, ALT = 0x12, WIN = 0x5B;

        public static readonly ButtonAction[] Choices = {
            new ButtonAction(Default, "Default", false),
            new ButtonAction("pagedown", "Page Down", true, 0x22),
            new ButtonAction("pageup", "Page Up", true, 0x21),
            new ButtonAction("copy", "Copy (Ctrl + C)", false, CTRL, 0x43),
            new ButtonAction("paste", "Paste (Ctrl + V)", false, CTRL, 0x56),
            new ButtonAction("undo", "Undo (Ctrl + Z)", false, CTRL, 0x5A),
            new ButtonAction("redo", "Redo (Ctrl + Y)", false, CTRL, 0x59),
            new ButtonAction("playpause", "Play / pause", false, 0xB3),
            new ButtonAction("nexttrack", "Next track", false, 0xB0),
            new ButtonAction("prevtrack", "Previous track", false, 0xB1),
            new ButtonAction("volup", "Volume up", true, 0xAF),
            new ButtonAction("voldown", "Volume down", true, 0xAE),
            new ButtonAction("mute", "Mute", false, 0xAD),
            new ButtonAction("lastwindow", "Switch to the last window (Alt + Tab)", false, ALT, 0x09),
            new ButtonAction("desktop", "Show desktop (Win + D)", false, WIN, 0x44),
            new ButtonAction("taskview", "Task view (Win + Tab)", false, WIN, 0x09),
            new ButtonAction("closetab", "Close tab (Ctrl + W)", false, CTRL, 0x57),
            new ButtonAction("newtab", "New tab (Ctrl + T)", false, CTRL, 0x54),
            new ButtonAction("reopentab", "Reopen closed tab (Ctrl + Shift + T)", false, CTRL, SHIFT, 0x54),
            new ButtonAction("refresh", "Refresh (F5)", false, 0x74),
            new ButtonAction("enter", "Enter", false, 0x0D),
            new ButtonAction(DoubleClick, "Double click", false),
            new ButtonAction(MiddleClick, "Middle click", false),
            new ButtonAction(Off, "Off (does nothing)", false),
            new ButtonAction(Custom, "Keys you choose...", false) };

        public static ButtonAction Find(string id) { return Choices.FirstOrDefault(c => c.Id == id) ?? Choices[0]; }

        public static IEnumerable<ButtonAction> ChoicesFor(MouseBtn b) { return Choices.Where(c => !(b == MouseBtn.Middle && c.Id == MiddleClick)); }

        public static string Name(MouseBtn b)
        {
            switch (b)
            {
                case MouseBtn.Back: return "Button 4 (rear side)";
                case MouseBtn.Forward: return "Button 5 (front side)";
                case MouseBtn.Middle: return "Middle button (wheel click)";
                case MouseBtn.TiltLeft: return "Wheel tilted left";
                default: return "Wheel tilted right";
            }
        }

        public static string DefaultLabel(MouseBtn b)
        {
            switch (b)
            {
                case MouseBtn.Back: return "Default (Back)";
                case MouseBtn.Forward: return "Default (Forward)";
                case MouseBtn.Middle: return "Default (middle click)";
                default: return "Default (scroll sideways)";
            }
        }

        /// <summary>What a button does, in a few words, for the status line.</summary>
        public static string Describe(MouseBtn b, string id, string custom)
        {
            if (id == Default) return DefaultLabel(b);
            if (id == Custom) return KeysOf(custom) == null ? "Keys you choose (none chosen yet)" : custom;
            return Find(id).Label;
        }

        public static string SettingKey(MouseBtn b) { return "mouse.button." + b.ToString().ToLowerInvariant(); }

        /// <summary>Until you choose, buttons 4 and 5 keep the job they had in 1.0 (Page Down / Page Up, unless that was switched off).</summary>
        public static string StartingChoice(MouseBtn b, bool sideButtonsWereOn)
        {
            if (b == MouseBtn.Back) return sideButtonsWereOn ? "pagedown" : Default;
            if (b == MouseBtn.Forward) return sideButtonsWereOn ? "pageup" : Default;
            return Default;
        }

        /// <summary>The keys of a combination such as "Ctrl + Shift + T", modifiers first, or null.</summary>
        public static byte[] KeysOf(string combo)
        {
            uint m; Keys k;
            if (string.IsNullOrEmpty(combo) || !HotkeyText.TryParse(combo, out m, out k) || k == Keys.None) return null;
            var l = new List<byte>();
            if ((m & HotkeyText.CTRL) != 0) l.Add(CTRL);
            if ((m & HotkeyText.ALT) != 0) l.Add(ALT);
            if ((m & HotkeyText.SHIFT) != 0) l.Add(SHIFT);
            if ((m & HotkeyText.WIN) != 0) l.Add(WIN);
            l.Add((byte)k); return l.ToArray();
        }

        /// <summary>Why a combination cannot be used, or null when it can.</summary>
        public static string CustomProblem(string combo)
        {
            if (KeysOf(combo) == null) return "Press one key, alone or with Ctrl, Alt, Shift or Win.";
            uint m; Keys k; HotkeyText.TryParse(combo, out m, out k);
            if (k == Keys.F12) return "F12 is kept for Chrome's developer tools, so it cannot be used.";
            return null;
        }

        /// <summary>A mouse wheel moves in notches of 120. Touchpads send smaller steps; those are never changed.</summary>
        public static bool IsNotch(int delta) { return delta != 0 && delta % 120 == 0; }

        // ---------- the mouse's own app ----------
        static readonly Regex NotTheApp = new Regex(@"(?i)uninstall|remove|help|readme|manual|website|update|卸载");

        /// <summary>The Start menu shortcut of a known app, such as "Logi Options+".</summary>
        public static string PickApp(IEnumerable<string> shortcuts, string appName)
        {
            if (string.IsNullOrEmpty(appName)) return null;
            return shortcuts.FirstOrDefault(s => { string n = Path.GetFileNameWithoutExtension(s); return n.IndexOf(appName, StringComparison.OrdinalIgnoreCase) >= 0 && !NotTheApp.IsMatch(n); });
        }

        /// <summary>Shortcuts that look like a mouse maker's setup app ("M618 Mouse", "Gaming Mouse Driver").</summary>
        public static List<string> MouseShortcuts(IEnumerable<string> shortcuts)
        {
            return shortcuts.Where(s => { string n = Path.GetFileNameWithoutExtension(s); return Regex.IsMatch(n, @"(?i)mouse|鼠标") && !NotTheApp.IsMatch(n); })
                            .GroupBy(s => Path.GetFileNameWithoutExtension(s), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        public static List<string> StartMenuShortcuts()
        {
            var all = new List<string>();
            foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) })
                try { if (dir.Length > 0 && Directory.Exists(dir)) all.AddRange(Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories)); } catch { }
            return all;
        }

        // ---------- sending ----------
        static bool Extended(byte vk) { return (vk >= 0x21 && vk <= 0x2E) || vk == 0x5B || vk == 0x5C || vk == 0x6F || (vk >= 0xA6 && vk <= 0xB7); }

        public static void KeyDown(byte vk) { Native.keybd_event(vk, (byte)Native.MapVirtualKey(vk, 0), Extended(vk) ? 1u : 0u, Hooks.Mark); }
        public static void KeyUp(byte vk) { Native.keybd_event(vk, (byte)Native.MapVirtualKey(vk, 0), (Extended(vk) ? 1u : 0u) | 2u, Hooks.Mark); }

        public static void Tap(byte[] keys)
        {
            foreach (var k in keys) KeyDown(k);
            for (int i = keys.Length - 1; i >= 0; i--) KeyUp(keys[i]);
        }

        /// <summary>Clicks where the pointer is. Marked as this app's own, so the app does not act on it again.</summary>
        public static void Click(bool left, int times)
        {
            uint down = left ? 0x0002u : 0x0020u, up = left ? 0x0004u : 0x0040u;
            for (int i = 0; i < times; i++) { Native.mouse_event(down, 0, 0, 0, Hooks.Mark); Native.mouse_event(up, 0, 0, 0, Hooks.Mark); }
        }

        /// <summary>Keys a mouse's own app often puts on side buttons, by name; null for any other key.</summary>
        public static string WatchedKey(int vk)
        {
            switch (vk) { case 0x22: return "Page Down"; case 0x21: return "Page Up"; case 0xA6: return "Browser Back"; case 0xA7: return "Browser Forward"; default: return null; }
        }

        static readonly Regex VidPid = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);

        /// <summary>True when a keyboard device is part of a connected mouse: the same maker and product number.</summary>
        public static bool KeyFromMouse(string keyboardName, IEnumerable<string> mouseNames)
        {
            var k = VidPid.Match(keyboardName ?? "");
            if (!k.Success) return false;   // virtual and built-in keyboards have no such number
            string id = k.Value.ToUpperInvariant();
            foreach (var m in mouseNames) { var mm = VidPid.Match(m ?? ""); if (mm.Success && mm.Value.ToUpperInvariant() == id) return true; }
            return false;
        }

        // ---------- what the mice report ----------
        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

        /// <summary>The most buttons any connected mouse reports, and whether one has a wheel that tilts. Some cheap mice report buttons they do not have.</summary>
        public static void Detect(out int buttons, out bool tilt)
        {
            buttons = 0; tilt = false;
            try
            {
                uint n = 0, sz = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
                GetRawInputDeviceList(null, ref n, sz); if (n == 0) return;
                var list = new RAWINPUTDEVICELIST[n];
                n = GetRawInputDeviceList(list, ref n, sz); if (n == uint.MaxValue) return;
                IntPtr info = Marshal.AllocHGlobal(32);
                try
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (list[i].Type != 0) continue;   // 0 = mouse
                        uint size = 32; Marshal.WriteInt32(info, 32);
                        if (GetRawInputDeviceInfo(list[i].Device, 0x2000000b, info, ref size) == uint.MaxValue) continue;   // RIDI_DEVICEINFO
                        buttons = Math.Max(buttons, Marshal.ReadInt32(info, 12));
                        if (Marshal.ReadInt32(info, 20) != 0) tilt = true;
                    }
                }
                finally { Marshal.FreeHGlobal(info); }
            }
            catch (Exception ex) { Log.Error("mouse", "reading the mice", ex); }
        }
    }
}
