// Colours for apps: which app has which look, and which app is in front. Only the program's file name is kept, and which app is in front is never logged.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace KPSH
{
    public class AppLook
    {
        public string Exe, Name; public bool On = true; public LightLook Look = new LightLook();

        // * and ? cannot be in a file name, so they separate the parts and the apps in the settings.
        public static string Write(IEnumerable<AppLook> apps)
        {
            return string.Join("?", apps.Select(a => Clean(a.Exe) + "*" + Clean(a.Name) + "*" + (a.On ? "1" : "0") + "*" + a.Look).ToArray());
        }

        /// <summary>Damaged entries and a second entry for the same app are left out.</summary>
        public static List<AppLook> Read(string text)
        {
            var list = new List<AppLook>();
            foreach (var part in (text ?? "").Split('?'))
            {
                var p = part.Split('*'); if (p.Length != 4 || p[0].Length == 0 || Find(list, p[0]) != null) continue;
                list.Add(new AppLook { Exe = p[0], Name = p[1].Length > 0 ? p[1] : p[0], On = p[2] != "0", Look = LightLook.Parse(p[3]) });
            }
            return list;
        }

        public static AppLook Find(IEnumerable<AppLook> apps, string exe) { return apps.FirstOrDefault(a => string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase)); }

        static string Clean(string s) { return new string((s ?? "").Where(c => c != '*' && c != '?' && !char.IsControl(c)).ToArray()).Trim(); }

        /// <summary>A short name to show: what the program calls itself, or its file name.</summary>
        public static string NameFor(string description, string exe)
        {
            string n = Clean(description); if (n.Length == 0) n = Clean(exe);
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && n.Length > 4) n = n.Substring(0, n.Length - 4);
            if (n.Length <= 36) return n;
            int cut = n.LastIndexOf(' ', 36); return n.Substring(0, cut > 10 ? cut : 36).TrimEnd();
        }
    }

    /// <summary>An app counts as being in front only after staying there for a moment, so that switching past it changes nothing.</summary>
    public class SteadyApp
    {
        public const int WaitMs = 500;
        string seen; long since;
        public string Now { get; private set; }

        /// <summary>exe: null when nothing is in front, as for a moment while switching; that changes nothing.</summary>
        public string Feed(string exe, long ms)
        {
            if (exe == null) return Now;
            if (!string.Equals(exe, seen, StringComparison.OrdinalIgnoreCase)) { seen = exe; since = ms; }
            if (Now == null || ms - since >= WaitMs) Now = seen;
            return Now;
        }

        public void Forget() { seen = null; Now = null; }
    }

    /// <summary>An app that has a window open.</summary>
    public class OpenApp { public string Exe, Name; }

    public static class FrontApp
    {
        const string StoreHost = "ApplicationFrameHost.exe";   // the frame around Store apps; the app itself is inside it
        static IntPtr lastWindow; static uint lastPid; static string lastExe;

        /// <summary>The file name of the program in front, or null when that is not known.</summary>
        public static string Exe()
        {
            IntPtr w = Native.GetForegroundWindow(); if (w == IntPtr.Zero) return null;
            uint pid; Native.GetWindowThreadProcessId(w, out pid);
            if (w == lastWindow && pid == lastPid) return lastExe;
            string path = PathOf(w); if (path == null) return null;
            string exe = Path.GetFileName(path);
            if (!Is(exe, StoreHost)) { lastWindow = w; lastPid = pid; lastExe = exe; }
            return exe;
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static string PathOf(IntPtr window)
        {
            uint pid; Native.GetWindowThreadProcessId(window, out pid); string path = PathOf(pid);
            if (path == null || !Is(Path.GetFileName(path), StoreHost)) return path;
            string inside = null;
            Native.EnumChildWindows(window, (h, l) =>
            {
                uint p; Native.GetWindowThreadProcessId(h, out p); if (p == pid) return true;
                inside = PathOf(p); return inside == null;
            }, IntPtr.Zero);
            return inside ?? path;
        }

        static string PathOf(uint pid)
        {
            IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid); if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return Native.QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>The apps with a window, as in the taskbar, without Windows' own shell and this app.</summary>
        public static List<OpenApp> Open()
        {
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); uint me = (uint)Process.GetCurrentProcess().Id;
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h) || Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero || Native.GetWindowTextLength(h) == 0) return true;
                int hidden; if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out hidden, 4) == 0 && hidden != 0) return true;
                uint pid; Native.GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
                string path = PathOf(h); string exe = path == null ? "" : Path.GetFileName(path);
                if (exe.Length > 0 && !Is(exe, "explorer.exe") && !Is(exe, StoreHost) && !Is(exe, "TextInputHost.exe") && !Is(exe, "msedgewebview2.exe")) paths[exe] = path;
                return true;
            }, IntPtr.Zero);
            return paths.Select(p => new OpenApp { Exe = p.Key, Name = NameOf(p.Value) }).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string NameOf(string path)
        {
            string d = ""; try { d = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
            return AppLook.NameFor(d, Path.GetFileName(path));
        }
    }
}
