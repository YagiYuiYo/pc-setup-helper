// What hotkeys exist on this PC: Windows' own (read-only, for learning), and those of installed apps
// (built-in knowledge + your own entries + this app's), with conflict checks across all of them.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KPSH
{
    public class SysHotkey
    {
        public string Category, Keys, Action, Tip, Combo;   // Combo = normalised, or null when not a single combination
        public bool Global;                                   // works in every window (Win keys, Alt+Tab...) vs. a common in-app convention (Ctrl+C...)
        public SysHotkey(string cat, string keys, string action, string tip, bool global)
        { Category = cat; Keys = keys; Action = action; Tip = tip; Combo = HotkeyText.Normalize(keys); Global = global; }
    }

    public enum HkScope { Global, InApp }

    public class AppHotkey
    {
        public string Id, Keys, Action, App, Notes, Source;   // Source: Built-in, You, This app
        public HkScope Scope;
        public bool Hidden, Changeable;                        // Changeable: this app can really change it
        public string Status = ""; public bool Problem;       // filled by Analyse()
        public string Combo { get { return HotkeyText.Normalize(Keys); } }
        public AppHotkey Clone() { return (AppHotkey)MemberwiseClone(); }
    }

    /// <summary>How to reach an app's own hotkey settings.</summary>
    public class AppTarget
    {
        public string App, Steps, Launch, LaunchArgs; public string[] ProcessNames, InstalledNames, ExePaths;
        public bool CanChange = true;
    }

    public static class HotkeyCatalog
    {
        public const string ThisApp = "PC Setup Helper";

        // ------------------------------------------------------------------ Windows
        public static List<SysHotkey> Windows()
        {
            var l = new List<SysHotkey>();
            Action<string, string, string, string> a = (c, k, w, t) => l.Add(new SysHotkey(c, k, w, t, c != "Everyday basics" && c != "File Explorer"));
            const string B = "Everyday basics", W = "Windows and desktops", S = "Screenshots and recording", T = "Typing and input",
                         X = "System and safety", F = "File Explorer", A = "Accessibility";
            a(B, "Ctrl + C", "Copy", "Works almost everywhere.");
            a(B, "Ctrl + X", "Cut", "");
            a(B, "Ctrl + V", "Paste", "Win + V shows earlier copies.");
            a(B, "Ctrl + Z", "Undo", "");
            a(B, "Ctrl + Y", "Redo", "");
            a(B, "Ctrl + A", "Select all", "");
            a(B, "Ctrl + S", "Save", "");
            a(B, "Ctrl + F", "Find on the page / in the file", "");
            a(B, "Ctrl + P", "Print", "");
            a(B, "Alt + F4", "Close the current window", "On the desktop it opens the Shut down menu.");
            a(B, "F5", "Refresh", "");
            a(W, "Win", "Open the Start menu", "");
            a(W, "Alt + Tab", "Switch between open windows", "Keep Alt held and tap Tab to move along.");
            a(W, "Win + Tab", "Task view: all windows and desktops", "");
            a(W, "Win + D", "Show / hide the desktop", "");
            a(W, "Win + M", "Minimise all windows", "");
            a(W, "Win + Up", "Maximise the window", "");
            a(W, "Win + Down", "Restore / minimise the window", "");
            a(W, "Win + Left", "Snap the window to the left half", "");
            a(W, "Win + Right", "Snap the window to the right half", "");
            a(W, "Win + Shift + Left", "Move the window to the other monitor", "For PCs with two or more screens.");
            a(W, "Win + Shift + Right", "Move the window to the other monitor", "");
            a(W, "Win + Ctrl + D", "New virtual desktop", "");
            a(W, "Win + Ctrl + Left", "Previous virtual desktop", "");
            a(W, "Win + Ctrl + Right", "Next virtual desktop", "");
            a(W, "Win + Ctrl + F4", "Close the current virtual desktop", "");
            a(W, "Win + 1", "Open / switch to the 1st taskbar app (2, 3... for the others)", "");
            a(S, "PrtSc", "Copy the whole screen", "Paste it with Ctrl + V.");
            a(S, "Alt + PrtSc", "Copy the active window", "");
            a(S, "Win + PrtSc", "Save the whole screen to Pictures\\Screenshots", "");
            a(S, "Win + Shift + S", "Snip part of the screen", "");
            a(S, "Win + G", "Xbox Game Bar", "");
            a(S, "Win + Alt + R", "Start / stop screen recording (Game Bar)", "");
            a(T, "Win + V", "Clipboard history", "Turn it on the first time it asks.");
            a(T, "Win + .", "Emoji and symbols panel", "");
            a(T, "Win + Space", "Pick the input method from a list", "");
            a(T, "Ctrl + Shift", "Switch input language", "If set as the switch key (Settings > Time & Language > Typing > Advanced keyboard settings).");
            a(T, "Win + H", "Voice typing", "");
            a(X, "Ctrl + Alt + Delete", "Security screen: lock, switch user, Task Manager", "Cannot be changed or blocked by any app.");
            a(X, "Ctrl + Shift + Esc", "Task Manager", "");
            a(X, "Win + L", "Lock the PC", "");
            a(X, "Win + X", "Quick-link menu (Device Manager, Power, Terminal...)", "");
            a(X, "Win + I", "Settings", "");
            a(X, "Win + R", "Run box", "");
            a(X, "Win + S", "Search", "");
            a(X, "Win + E", "File Explorer", "");
            a(X, "Win + A", "Action Center (Wi-Fi, Bluetooth, notifications)", "");
            a(X, "Win + Pause", "System information", "");
            a(X, "Win + Ctrl + Shift + B", "Restart the graphics driver", "Use when the screen goes black or freezes.");
            a(F, "F2", "Rename the selected file", "");
            a(F, "Alt + Enter", "Properties of the selected file", "");
            a(F, "Ctrl + Shift + N", "New folder", "");
            a(F, "Alt + Up", "Go up one folder", "");
            a(F, "Ctrl + N", "New Explorer window", "");
            a(F, "Shift + Delete", "Delete without the Recycle Bin", "Cannot be undone.");
            a(A, "Win + Plus", "Magnifier: zoom in", "Win + Esc closes it.");
            a(A, "Win + -", "Magnifier: zoom out", "");
            a(A, "Win + Ctrl + Enter", "Narrator on / off", "");
            a(A, "Win + U", "Ease of Access settings", "");
            return l;
        }

        static HashSet<string> sysCombos;
        public static string SystemUse(string combo)
        {
            if (combo == null) return null;
            if (sysCombos == null) sysCombos = new HashSet<string>(Windows().Where(s => s.Combo != null && s.Global).Select(s => s.Combo));
            if (!sysCombos.Contains(combo)) return null;
            return Windows().First(s => s.Combo == combo && s.Global).Action;
        }

        // ------------------------------------------------------------------ apps
        public static List<AppTarget> Targets()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return new List<AppTarget> {
                new AppTarget { App = "WeChat", ProcessNames = new[] { "Weixin", "WeChat" }, InstalledNames = new[] { "Weixin", "WeChat", "\u5fae\u4fe1" },
                    ExePaths = new[] { Path.Combine(pf, @"Tencent\Weixin\Weixin.exe"), Path.Combine(pf86, @"Tencent\WeChat\WeChat.exe") },
                    Steps = "1. In WeChat, click the three lines at the bottom left.\n2. Settings > Shortcuts.\n3. Click the shortcut to change, press the new keys, or clear it." },
                new AppTarget { App = "QQ", ProcessNames = new[] { "QQ" }, InstalledNames = new[] { "QQ" }, ExePaths = new[] { @"D:\QQ\QQ.exe", Path.Combine(pf, @"Tencent\QQNT\QQ.exe") },
                    Steps = "1. In QQ, click the three lines at the bottom left.\n2. Settings > Hotkeys.\n3. Click a hotkey to change it, or untick it to switch it off." },
                new AppTarget { App = "AMD Software", ProcessNames = new[] { "RadeonSoftware" }, InstalledNames = new[] { "AMD Software" },
                    ExePaths = new[] { Path.Combine(pf, @"AMD\CNext\CNext\RadeonSoftware.exe") },
                    Steps = "1. In AMD Software, click the gear (Settings) at the top right.\n2. Open the Hotkeys tab.\n3. Click a hotkey to change it, or switch it off." },
                new AppTarget { App = "Chrome", ProcessNames = new[] { "chrome" }, InstalledNames = new[] { "Google Chrome" },
                    ExePaths = new[] { Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"), Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe") },
                    LaunchArgs = "chrome://extensions/shortcuts",
                    Steps = "Chrome's own keys (F12, Ctrl+T...) cannot be changed.\nThe page that opens lists extension shortcuts: click the pencil next to one to change or remove it." },
                new AppTarget { App = "Sogou Input", ProcessNames = new[] { "SogouCloud" }, InstalledNames = new[] { "\u641c\u72d7", "Sogou" }, ExePaths = new string[0],
                    Steps = "1. Switch to Sogou and right-click its floating bar.\n2. Choose \u5c5e\u6027\u8bbe\u7f6e (Settings) > \u6309\u952e (Keys).\n3. Change or untick the hotkeys there." },
                new AppTarget { App = "Windows", CanChange = false, ProcessNames = new string[0], InstalledNames = new string[0], ExePaths = new string[0],
                    Steps = "Windows' own hotkeys cannot be changed by apps. They are listed on the Windows hotkeys tab." },
                new AppTarget { App = ThisApp, ProcessNames = new string[0], InstalledNames = new string[0], ExePaths = new string[0],
                    Steps = "Changed directly here." }
            };
        }

        public static AppTarget TargetFor(string app)
        {
            foreach (var t in Targets()) if (string.Equals(t.App, app, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        /// <summary>Is the app on this PC? (installed, or running)</summary>
        public static bool IsPresent(AppTarget t, List<string> installed)
        {
            if (t.App == ThisApp || t.App == "Windows") return true;
            foreach (var n in t.ProcessNames) if (Process.GetProcessesByName(n).Length > 0) return true;
            foreach (var n in t.InstalledNames) if (installed.Any(i => i.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            foreach (var p in t.ExePaths) if (File.Exists(p)) return true;
            return false;
        }

        public static string FindExe(AppTarget t)
        {
            foreach (var n in t.ProcessNames)
                foreach (var p in Process.GetProcessesByName(n)) { try { return p.MainModule.FileName; } catch { } }
            foreach (var p in t.ExePaths) if (File.Exists(p)) return p;
            return null;
        }

        static List<AppHotkey> BuiltIn()
        {
            Func<string, string, string, string, HkScope, string, AppHotkey> h = (id, keys, action, app, scope, notes) =>
                new AppHotkey { Id = id, Keys = keys, Action = action, App = app, Scope = scope, Notes = notes, Source = "Built-in" };
            var cam = Get<CameraModule>();
            var l = new List<AppHotkey> {
                h("wechat.snip", "Alt + A", "Screenshot", "WeChat", HkScope.Global, "WeChat default"),
                h("wechat.show", "Ctrl + Alt + W", "Show WeChat", "WeChat", HkScope.Global, "WeChat default"),
                h("amd.overlay", "Alt + R", "AMD overlay", "AMD Software", HkScope.Global, "Other AMD Ctrl+Shift keys were switched off earlier"),
                h("amd.stream", "Ctrl + Alt + G", "Start / stop streaming", "AMD Software", HkScope.Global, ""),
                h("chrome.devtools", "F12", "Developer tools", "Chrome", HkScope.InApp, "Reserved: do not reuse"),
                h("chrome.newtab", "Ctrl + T", "New tab", "Chrome", HkScope.InApp, ""),
                h("chrome.reopen", "Ctrl + Shift + T", "Reopen closed tab", "Chrome", HkScope.InApp, ""),
                h("chrome.close", "Ctrl + W", "Close tab", "Chrome", HkScope.InApp, ""),
                h("chrome.address", "Ctrl + L", "Go to the address bar", "Chrome", HkScope.InApp, ""),
                h("chrome.incognito", "Ctrl + Shift + N", "New incognito window", "Chrome", HkScope.InApp, ""),
                h("sogou.switch", "Ctrl + Shift", "Switch input language", "Windows", HkScope.Global, "Set in Windows typing settings"),
                new AppHotkey { Id = "this.refocus", Keys = cam != null ? cam.RefocusKeys : "Ctrl + Alt + F", Action = "Camera: refocus (then lock)", App = ThisApp, Scope = HkScope.Global, Source = "This app", Changeable = true, Notes = "Change it here" },
                new AppHotkey { Id = "this.lock", Keys = cam != null ? cam.LockKeys : "Ctrl + Alt + L", Action = "Camera: lock / unlock focus", App = ThisApp, Scope = HkScope.Global, Source = "This app", Changeable = true, Notes = "Change it here" },
                h("this.mute", "Scroll Lock", "Mute / unmute", ThisApp, HkScope.Global, "Key remap: switch off on the Keyboard map tab"),
                h("this.play", "Pause", "Play / pause media", ThisApp, HkScope.Global, "Key remap"),
                h("this.next", "Menu", "Next track (tap)", ThisApp, HkScope.Global, "Key remap"),
                h("this.volup", "Menu + Page Up", "Volume up", ThisApp, HkScope.Global, "Key remap"),
                h("this.voldown", "Menu + Page Down", "Volume down", ThisApp, HkScope.Global, "Key remap"),
                h("this.ins", "Insert", "Blocked (no overwrite mode)", ThisApp, HkScope.Global, "Key remap")
            };
            foreach (var x in l) if (x.App == ThisApp && !x.Changeable) x.Source = "This app";
            return l;
        }

        static T Get<T>() where T : ModuleBase { return App.Get<T>(); }

        // ------------------------------------------------------------------ your list (data\hotkeys.tsv)
        static string StorePath { get { return Path.Combine(Paths.DataDir, "hotkeys.tsv"); } }

        /// <summary>Built-in entries for apps found on this PC, with your edits applied, plus your own entries.</summary>
        public static List<AppHotkey> Load()
        {
            var installed = DevicesModule.InstalledProgramNames();
            var present = new HashSet<string>(Targets().Where(t => IsPresent(t, installed)).Select(t => t.App), StringComparer.OrdinalIgnoreCase);
            var byId = new Dictionary<string, AppHotkey>();
            foreach (var b in BuiltIn()) if (present.Contains(b.App)) byId[b.Id] = b;
            if (File.Exists(StorePath))
                foreach (var line in File.ReadAllLines(StorePath, Encoding.UTF8))
                {
                    if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                    var f = line.Split('\t'); if (f.Length < 8) continue;
                    AppHotkey e; byId.TryGetValue(f[0], out e);
                    if (e == null) e = new AppHotkey { Id = f[0], Source = "You" };
                    if (e.Changeable) { e.Hidden = f[7] == "1"; byId[e.Id] = e; continue; }   // this app's real keys come from its settings
                    e.Keys = f[1]; e.Action = f[2]; e.App = f[3]; e.Scope = f[4] == "InApp" ? HkScope.InApp : HkScope.Global; e.Notes = f[5];
                    if (f[6].Length > 0) e.Source = f[6];
                    e.Hidden = f[7] == "1";
                    byId[e.Id] = e;
                }
            return byId.Values.ToList();
        }

        public static void Save(List<AppHotkey> all)
        {
            var builtIn = BuiltIn().ToDictionary(b => b.Id);
            var sb = new StringBuilder("# PC Setup Helper - your hotkey list. id, keys, action, app, scope, notes, source, hidden\r\n");
            foreach (var e in all)
            {
                AppHotkey b; bool isBuiltIn = builtIn.TryGetValue(e.Id, out b);
                bool same = isBuiltIn && b.Keys == e.Keys && b.Action == e.Action && b.App == e.App && b.Scope == e.Scope && b.Notes == e.Notes && !e.Hidden;
                if (same) continue;
                sb.Append(string.Join("\t", new[] { e.Id, Clean(e.Keys), Clean(e.Action), Clean(e.App), e.Scope.ToString(), Clean(e.Notes), e.Source ?? "", e.Hidden ? "1" : "0" })).Append("\r\n");
            }
            File.WriteAllText(StorePath, sb.ToString(), Encoding.UTF8);
        }

        static string Clean(string s) { return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " "); }

        public static string NewId() { return "you." + DateTime.Now.ToString("yyyyMMddHHmmssfff"); }

        // ------------------------------------------------------------------ conflicts + live state
        /// <summary>Fills Status/Problem on each visible entry. live = also test which global hotkeys are held right now.</summary>
        public static void Analyse(List<AppHotkey> all, bool live)
        {
            var visible = all.Where(e => !e.Hidden).ToList();
            foreach (var e in visible)
            {
                e.Problem = false;
                string c = e.Combo;
                var notes = new List<string>();
                if (e.App == ThisApp && !e.Changeable)
                {
                    var kb = App.Get<KeyboardModule>();
                    e.Status = kb != null && kb.Enabled ? "Remap on" : "Remap off (key works normally)";
                    if (c == null) continue;
                }
                if (c == null) { e.Status = "Checked by name only"; continue; }
                var others = visible.Where(o => o != e && o.Combo == c && !string.Equals(o.App, e.App, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var o in others)
                {
                    if (e.Scope == HkScope.Global && o.Scope == HkScope.Global) { notes.Add("CONFLICT with " + o.App + " (" + o.Action + ")"); e.Problem = true; }
                    else if (e.Scope == HkScope.Global) notes.Add("Blocks " + o.App + "'s " + o.Action + " everywhere");
                    else if (o.Scope == HkScope.Global) { notes.Add("Blocked by " + o.App + " (" + o.Action + ")"); e.Problem = true; }
                }
                string sys = SystemUse(c);
                if (sys != null && e.App != "Windows") { notes.Add("Same as Windows: " + sys); e.Problem = true; }
                if (live && e.Scope == HkScope.Global && e.App != "Windows")
                {
                    uint m; Keys k; HotkeyText.TryParse(e.Keys, out m, out k);
                    if (m != 0 && k != Keys.None)
                    {
                        bool taken = HotkeyProbe.IsTaken(m, k);
                        if (e.Changeable) notes.Add(taken ? "Active" : "Not active (helper off?)");
                        else notes.Add(taken ? "Active now" : "Not active now (app closed or key changed)");
                    }
                }
                if (e.App == ThisApp && !e.Changeable) notes.Insert(0, e.Status);
                e.Status = notes.Count == 0 ? "OK" : string.Join("; ", notes.ToArray());
            }
        }

        /// <summary>Tests common combinations. Returns taken ones with what the list knows about them.</summary>
        public static List<string[]> Scan(List<AppHotkey> all, out List<string> freeSuggestions)
        {
            var result = new List<string[]>(); freeSuggestions = new List<string>();
            uint[] modSets = { HotkeyText.CTRL | HotkeyText.ALT, HotkeyText.CTRL | HotkeyText.SHIFT, HotkeyText.ALT | HotkeyText.SHIFT,
                               HotkeyText.CTRL | HotkeyText.ALT | HotkeyText.SHIFT, HotkeyText.ALT };
            var keys = new List<Keys>();
            for (var k = Keys.A; k <= Keys.Z; k++) keys.Add(k);
            for (var k = Keys.D0; k <= Keys.D9; k++) keys.Add(k);
            for (var k = Keys.F1; k <= Keys.F12; k++) keys.Add(k);
            var known = all.Where(e => !e.Hidden && e.Combo != null).GroupBy(e => e.Combo).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(e => e.App + ": " + e.Action).ToArray()));
            foreach (var m in modSets)
                foreach (var k in keys)
                {
                    string combo = HotkeyText.Format(m, k);
                    if (HotkeyProbe.IsTaken(m, k))
                    {
                        string who; known.TryGetValue(combo, out who);
                        var own = Windows().FirstOrDefault(s => s.Combo == combo);
                        string sys = own == null ? null : own.Action;
                        result.Add(new[] { combo, who ?? (sys != null ? "Windows: " + sys : "Unknown program (not in your list)") });
                    }
                    else if (m == (HotkeyText.CTRL | HotkeyText.ALT) && k >= Keys.A && k <= Keys.Z && !known.ContainsKey(combo) && SystemUse(combo) == null)
                        freeSuggestions.Add(combo);
                }
            return result;
        }
    }
}
