// Turns hotkey text such as "Ctrl + Alt + F" into Windows modifier flags and a key, and back.
// Also probes whether a global hotkey is free right now.
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;

namespace KPSH
{
    public static class HotkeyText
    {
        public const uint ALT = 1, CTRL = 2, SHIFT = 4, WIN = 8;

        static readonly Dictionary<string, Keys> names = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase)
        {
            {"Esc", Keys.Escape}, {"Escape", Keys.Escape}, {"Tab", Keys.Tab}, {"Space", Keys.Space}, {"Enter", Keys.Enter},
            {"Backspace", Keys.Back}, {"Bksp", Keys.Back}, {"Delete", Keys.Delete}, {"Del", Keys.Delete}, {"Insert", Keys.Insert}, {"Ins", Keys.Insert},
            {"Home", Keys.Home}, {"End", Keys.End}, {"PgUp", Keys.PageUp}, {"Page Up", Keys.PageUp}, {"PageUp", Keys.PageUp},
            {"PgDn", Keys.PageDown}, {"Page Down", Keys.PageDown}, {"PageDown", Keys.PageDown},
            {"Up", Keys.Up}, {"Down", Keys.Down}, {"Left", Keys.Left}, {"Right", Keys.Right},
            {"↑", Keys.Up}, {"↓", Keys.Down}, {"←", Keys.Left}, {"→", Keys.Right},
            {"PrtSc", Keys.PrintScreen}, {"Print Screen", Keys.PrintScreen}, {"Pause", Keys.Pause}, {"Break", Keys.Pause},
            {"ScrLk", Keys.Scroll}, {"Scroll Lock", Keys.Scroll}, {"Menu", Keys.Apps},
            {".", Keys.OemPeriod}, {"Period", Keys.OemPeriod}, {",", Keys.Oemcomma}, {";", Keys.OemSemicolon}, {"/", Keys.OemQuestion},
            {"-", Keys.OemMinus}, {"Minus", Keys.OemMinus}, {"=", Keys.Oemplus}, {"Plus", Keys.Oemplus}, {"`", Keys.Oemtilde},
            {"[", Keys.OemOpenBrackets}, {"]", Keys.OemCloseBrackets}, {"\\", Keys.OemPipe}, {"'", Keys.OemQuotes}
        };

        /// <summary>Reads "Ctrl+Alt+F", "ctrl + shift + esc", "Win+." etc. Returns false for text that is not one key combination.</summary>
        public static bool TryParse(string text, out uint mods, out Keys key)
        {
            mods = 0; key = Keys.None;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            // "+" as the last key: "Win + +"
            var parts = new List<string>();
            if (t.EndsWith("++")) { t = t.Substring(0, t.Length - 2); parts.Add("Plus"); }
            else if (t.EndsWith("+ +")) { t = t.Substring(0, t.Length - 3); parts.Add("Plus"); }
            var raw = t.Split('+');
            var list = new List<string>();
            foreach (var r in raw) { var s = r.Trim(); if (s.Length > 0) list.Add(s); }
            list.AddRange(parts);
            if (list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                string p = list[i];
                string low = p.ToLowerInvariant();
                if (i < list.Count - 1 || IsModifierWord(low))
                {
                    if (low == "ctrl" || low == "control") mods |= CTRL;
                    else if (low == "alt") mods |= ALT;
                    else if (low == "shift") mods |= SHIFT;
                    else if (low == "win" || low == "windows") mods |= WIN;
                    else return false;
                    continue;
                }
                Keys k;
                if (!KeyFromName(p, out k)) return false;
                key = k;
            }
            return key != Keys.None || mods != 0;
        }

        static bool IsModifierWord(string low) { return low == "ctrl" || low == "control" || low == "alt" || low == "shift" || low == "win" || low == "windows"; }

        public static bool KeyFromName(string p, out Keys k)
        {
            k = Keys.None;
            if (names.TryGetValue(p, out k)) return true;
            if (p.Length == 1 && char.IsLetter(p[0]) && p[0] < 128) { k = (Keys)char.ToUpperInvariant(p[0]); return true; }
            if (p.Length == 1 && char.IsDigit(p[0])) { k = (Keys)('0' + (p[0] - '0')); return true; }
            if ((p.StartsWith("F") || p.StartsWith("f")) && p.Length <= 3)
            {
                int n; if (int.TryParse(p.Substring(1), out n) && n >= 1 && n <= 24) { k = (Keys)((int)Keys.F1 + n - 1); return true; }
            }
            return false;
        }

        public static string KeyName(Keys k)
        {
            if (k >= Keys.A && k <= Keys.Z) return ((char)k).ToString();
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
            if (k >= Keys.F1 && k <= Keys.F24) return "F" + (k - Keys.F1 + 1);
            switch (k)
            {
                case Keys.Escape: return "Esc"; case Keys.Tab: return "Tab"; case Keys.Space: return "Space"; case Keys.Enter: return "Enter";
                case Keys.Back: return "Backspace"; case Keys.Delete: return "Delete"; case Keys.Insert: return "Insert";
                case Keys.Home: return "Home"; case Keys.End: return "End"; case Keys.PageUp: return "Page Up"; case Keys.PageDown: return "Page Down";
                case Keys.Up: return "Up"; case Keys.Down: return "Down"; case Keys.Left: return "Left"; case Keys.Right: return "Right";
                case Keys.PrintScreen: return "PrtSc"; case Keys.Pause: return "Pause"; case Keys.Scroll: return "Scroll Lock"; case Keys.Apps: return "Menu";
                case Keys.OemPeriod: return "."; case Keys.Oemcomma: return ","; case Keys.OemSemicolon: return ";"; case Keys.OemQuestion: return "/";
                case Keys.OemMinus: return "-"; case Keys.Oemplus: return "Plus"; case Keys.Oemtilde: return "`";
                case Keys.OemOpenBrackets: return "["; case Keys.OemCloseBrackets: return "]"; case Keys.OemPipe: return "\\"; case Keys.OemQuotes: return "'";
                default: return k.ToString();
            }
        }

        public static string Format(uint mods, Keys key)
        {
            var sb = new StringBuilder();
            if ((mods & CTRL) != 0) sb.Append("Ctrl + ");
            if ((mods & ALT) != 0) sb.Append("Alt + ");
            if ((mods & SHIFT) != 0) sb.Append("Shift + ");
            if ((mods & WIN) != 0) sb.Append("Win + ");
            if (key != Keys.None) sb.Append(KeyName(key)); else if (sb.Length > 3) sb.Length -= 3;
            return sb.ToString();
        }

        /// <summary>Same combination written the same way, or null when the text is not a single key combination.</summary>
        public static string Normalize(string text)
        {
            uint m; Keys k;
            return TryParse(text, out m, out k) ? Format(m, k) : null;
        }

        /// <summary>Key names used by the keyboard drawing, for the "what completes this hotkey" outline.</summary>
        public static string[] LayoutParts(uint mods, Keys key)
        {
            var l = new List<string>();
            if ((mods & CTRL) != 0) l.Add("Ctrl");
            if ((mods & ALT) != 0) l.Add("Alt");
            if ((mods & SHIFT) != 0) l.Add("Shift");
            if ((mods & WIN) != 0) l.Add("Win");
            string n = KeyName(key);
            switch (key) { case Keys.PageUp: n = "PgUp"; break; case Keys.PageDown: n = "PgDn"; break; case Keys.Scroll: n = "ScrLk"; break; case Keys.Insert: n = "Ins"; break; case Keys.Delete: n = "Del"; break; }
            if (key != Keys.None) l.Add(n);
            return l.ToArray();
        }
    }

    /// <summary>Tests whether a global hotkey can be taken right now. Windows does not reveal which program holds a taken one.</summary>
    public static class HotkeyProbe
    {
        class Win : NativeWindow { public Win() { CreateHandle(new CreateParams()); } }
        static Win w;
        const int ProbeId = 0xBEEF;

        public static bool IsTaken(uint mods, Keys key)
        {
            if (w == null) w = new Win();
            if (Native.RegisterHotKey(w.Handle, ProbeId, mods | 0x4000, (uint)key)) { Native.UnregisterHotKey(w.Handle, ProbeId); return false; }
            return true;
        }
    }
}
