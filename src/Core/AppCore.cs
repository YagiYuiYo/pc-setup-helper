// Shared services: folders, settings, log, keyboard/mouse hooks, global hotkeys, startup entry.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace KPSH
{
    // ---------------- Folders ----------------
    public static class Paths
    {
        public static readonly string AppDir = Path.GetDirectoryName(Application.ExecutablePath);
        public static readonly string DataDir = Path.Combine(AppDir, "data");
        public static readonly string LogDir = Path.Combine(AppDir, "logs");
        public static readonly string ScriptDir = Path.Combine(AppDir, "scripts");
        /// <summary>True when the exe sits in the source folder (built by build.bat), false for an installed copy.</summary>
        public static readonly bool IsDevCopy = File.Exists(Path.Combine(AppDir, "build.bat")) && Directory.Exists(Path.Combine(AppDir, "src"));
        public static void Ensure() { Directory.CreateDirectory(DataDir); Directory.CreateDirectory(LogDir); }
    }

    // ---------------- Settings (data\settings.ini, key=value) ----------------
    public static class Settings
    {
        static readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static string file;

        public static void Load()
        {
            file = Path.Combine(Paths.DataDir, "settings.ini");
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0 && !line.StartsWith("#")) values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
        }

        static void Save()
        {
            var sb = new StringBuilder("# PC Setup Helper settings. Edit with the app closed.\r\n");
            var keys = new List<string>(values.Keys); keys.Sort();
            foreach (var k in keys) sb.Append(k).Append('=').Append(values[k]).Append("\r\n");
            try { File.WriteAllText(file, sb.ToString(), Encoding.UTF8); } catch { }
        }

        public static string Get(string key, string def) { string v; return values.TryGetValue(key, out v) ? v : def; }
        public static bool GetBool(string key, bool def) { string v = Get(key, null); return v == null ? def : v == "1" || v.ToLower() == "true"; }
        public static int GetInt(string key, int def) { int n; return int.TryParse(Get(key, null), out n) ? n : def; }
        public static void Set(string key, string val) { values[key] = val; Save(); }
        public static void Set(string key, bool val) { Set(key, val ? "1" : "0"); }
        public static void Set(string key, int val) { Set(key, val.ToString()); }
    }

    // ---------------- Log (logs\app.log + in-memory tail for the UI) ----------------
    public static class Log
    {
        static readonly List<string> recent = new List<string>();
        public static event Action<string> LineAdded;

        public static void Info(string module, string msg) { Write(module, msg); }
        public static void Error(string module, string msg, Exception ex) { Write(module, "ERROR " + msg + ": " + ex.Message); }

        static void Write(string module, string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  [" + module + "]  " + msg;
            lock (recent) { recent.Add(line); if (recent.Count > 500) recent.RemoveAt(0); }
            try { File.AppendAllText(Path.Combine(Paths.LogDir, "app.log"), line + "\r\n", Encoding.UTF8); } catch { }
            var h = LineAdded; if (h != null) { try { h(line); } catch { } }
        }

        public static string[] Recent() { lock (recent) return recent.ToArray(); }
    }

    // ---------------- Low-level keyboard + mouse hooks (shared by all modules) ----------------
    public static class Hooks
    {
        /// <summary>Tag on keys this app sends, so its own hook ignores them.</summary>
        public static readonly UIntPtr Mark = (UIntPtr)0x1A9E17u;

        /// <summary>Return true to swallow the event.</summary>
        public delegate bool MouseHandler(int msg, Native.MSLL data);
        public delegate bool KeyHandler(int msg, Native.KBLL data);
        /// <summary>Every physical key press/release (vk, extended, down). Used by the keyboard illustration.</summary>
        public static event Action<int, bool, bool> KeyObserved;

        static readonly List<MouseHandler> mouse = new List<MouseHandler>();
        static readonly List<KeyHandler> keys = new List<KeyHandler>();
        static Native.HookProc mouseProc, keyProc;
        static IntPtr mouseHook, keyHook;
        static Timer rehook;

        public static void AddMouseHandler(MouseHandler h) { mouse.Add(h); }
        public static void AddKeyHandler(KeyHandler h) { keys.Add(h); }

        public static void Start()
        {
            mouseProc = MouseCallback; keyProc = KeyCallback;
            Install();
            rehook = new Timer(); rehook.Interval = 5 * 60 * 1000;   // Windows may silently drop a slow hook; re-arm regularly
            rehook.Tick += delegate { Install(); };
            rehook.Start();
        }

        static void Install()
        {
            IntPtr mod = Native.GetModuleHandle(Process.GetCurrentProcess().MainModule.ModuleName);
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, mod, 0);
            keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyProc, mod, 0);
        }

        public static bool Active { get { return mouseHook != IntPtr.Zero && keyHook != IntPtr.Zero; } }

        public static void Stop()
        {
            if (rehook != null) rehook.Stop();
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
            mouseHook = keyHook = IntPtr.Zero;
        }

        static IntPtr MouseCallback(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                var d = (Native.MSLL)Marshal.PtrToStructure(l, typeof(Native.MSLL));
                int msg = w.ToInt32();
                for (int i = 0; i < mouse.Count; i++)
                {
                    try { if (mouse[i](msg, d)) return (IntPtr)1; } catch { }
                }
            }
            return Native.CallNextHookEx(mouseHook, code, w, l);
        }

        static IntPtr KeyCallback(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                var k = (Native.KBLL)Marshal.PtrToStructure(l, typeof(Native.KBLL));
                if ((UIntPtr)(ulong)k.extra.ToInt64() != Mark)
                {
                    int msg = w.ToInt32();
                    bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                    bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                    var obs = KeyObserved;
                    if (obs != null && (down || up)) { try { obs((int)k.vk, (k.flags & 1) != 0, down); } catch { } }
                    for (int i = 0; i < keys.Count; i++)
                    {
                        try { if (keys[i](msg, k)) return (IntPtr)1; } catch { }
                    }
                }
            }
            return Native.CallNextHookEx(keyHook, code, w, l);
        }

        /// <summary>Sends one key press (down+up) tagged as ours.</summary>
        public static void Tap(byte vk) { Native.keybd_event(vk, 0, 1, Mark); Native.keybd_event(vk, 0, 1 | 2, Mark); }

        public static void Key(byte vk, bool up)
        {
            byte scan = (byte)Native.MapVirtualKey(vk, 0);
            Native.keybd_event(vk, scan, 1u | (up ? 2u : 0u), Mark);
        }

        public static bool ModifiersDown()
        {
            return Native.KeyIsDown(0x11) || Native.KeyIsDown(0x12) || Native.KeyIsDown(0x10) || Native.KeyIsDown(0x5B) || Native.KeyIsDown(0x5C);
        }
    }

    // ---------------- Global hotkeys (RegisterHotKey) ----------------
    public class HotkeyWindow : NativeWindow, IDisposable
    {
        public const uint ALT = 1, CTRL = 2, SHIFT = 4, WIN = 8;
        readonly Dictionary<int, Action> actions = new Dictionary<int, Action>();
        int nextId = 1;

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        /// <summary>Returns the id (>0) or 0 when another app already owns the combination.</summary>
        public int Register(uint mods, Keys key, Action action)
        {
            int id = nextId++;
            if (!Native.RegisterHotKey(Handle, id, mods | 0x4000, (uint)key)) return 0;
            actions[id] = action; return id;
        }

        public void Unregister(int id) { if (id > 0) { Native.UnregisterHotKey(Handle, id); actions.Remove(id); } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) { Action a; if (actions.TryGetValue(m.WParam.ToInt32(), out a)) a(); }
            base.WndProc(ref m);
        }

        public void Dispose() { foreach (var id in new List<int>(actions.Keys)) Native.UnregisterHotKey(Handle, id); DestroyHandle(); }
    }

    // ---------------- Start with Windows (HKCU Run) ----------------
    public static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "PCSetupHelper";

        public static bool Enabled
        {
            get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Name) != null; }
            set
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" /tray");
                    else k.DeleteValue(Name, false);
                }
                Log.Info("app", "Start with Windows = " + value);
            }
        }

        /// <summary>If the app's folder was moved, make the startup entry follow it. An entry that points at another copy that
        /// still exists is left alone, and the development copy never takes the entry over from the installed one.</summary>
        public static void Refresh()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var v = k == null ? null : k.GetValue(Name) as string;
                if (v == null || !ShouldRepoint(v, Application.ExecutablePath, Paths.IsDevCopy)) return;
                { Enabled = true; Log.Info("app", "startup entry updated to " + Application.ExecutablePath); }
            }
        }

        public static bool ShouldRepoint(string entry, string exe, bool devCopy)
        {
            if (devCopy) return false;
            string target = entry.StartsWith("\"") && entry.IndexOf('"', 1) > 0 ? entry.Substring(1, entry.IndexOf('"', 1) - 1) : entry;
            return !string.Equals(target, exe, StringComparison.OrdinalIgnoreCase) && !File.Exists(target);
        }

        /// <summary>Removes the startup entries of the older stand-alone helpers this app replaces.</summary>
        public static void RemoveOldHelpers()
        {
            bool hadOldApp = false;
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                foreach (var old in new[] { "InputHelper", "SideButtonHelper", "KatherinasPCSetupHelper" })
                    if (k.GetValue(old) != null) { k.DeleteValue(old, false); Log.Info("app", "removed old startup entry " + old); if (old == "KatherinasPCSetupHelper") hadOldApp = true; }
            }
            // The earlier build started with Windows: carry that choice over to the renamed app.
            if (hadOldApp && !Enabled) { Enabled = true; Log.Info("app", "start with Windows carried over from the earlier build"); }
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='powershell.exe'"))
                    foreach (System.Management.ManagementObject p in s.Get())
                    {
                        string cmd = Convert.ToString(p["CommandLine"]);
                        if (cmd.IndexOf("InputHelper.ps1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cmd.IndexOf("UgreenFocusHelper.ps1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cmd.IndexOf("SideButtonHelper.ps1", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try { Process.GetProcessById(Convert.ToInt32(p["ProcessId"])).Kill(); Log.Info("app", "closed old helper: " + cmd); } catch { }
                        }
                    }
            }
            catch (Exception ex) { Log.Error("app", "old helper check", ex); }
            foreach (var p in Process.GetProcessesByName("Katherinas PC Setup Helper"))
                if (p.Id != Process.GetCurrentProcess().Id) { try { p.Kill(); Log.Info("app", "closed the earlier build (old name)"); } catch { } }
        }
    }
}
