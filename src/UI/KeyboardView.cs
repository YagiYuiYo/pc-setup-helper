// Interactive keyboard drawing: keys light up while pressed (any number at once),
// remapped keys show their new job, and holding a modifier outlines the keys that complete a hotkey.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KPSH
{
    public enum KeyKind { Normal, Remapped, Disabled, Reserved }

    /// <summary>What a key means now. Filled in by the Keyboard module.</summary>
    public class KeyMeaning
    {
        public string NewLabel;    // short text drawn on the key (e.g. "Mute")
        public string Description; // tooltip text
        public KeyKind Kind;
        public KeyMeaning(string newLabel, string description, KeyKind kind) { NewLabel = newLabel; Description = description; Kind = kind; }
    }

    /// <summary>A hotkey made of named keys, used for the "what can I press next" outline.</summary>
    public class HotkeyDef
    {
        public string Keys, Action, Source, Notes;
        public string[] Parts;     // key names as used in the layout, e.g. {"Menu","PgUp"}
        public HotkeyDef(string keys, string action, string source, string notes, params string[] parts) { Keys = keys; Action = action; Source = source; Notes = notes; Parts = parts; }
    }

    public class KeyboardView : Control
    {
        class K
        {
            public string Name, Label; public float X, Y, W, H; public int[] Codes; // codes: vk | 0x100 when extended
            public RectangleF R;
        }

        readonly List<K> keys = new List<K>();
        readonly HashSet<string> down = new HashSet<string>();
        readonly Dictionary<string, KeyMeaning> meanings;
        readonly List<HotkeyDef> hotkeys;
        readonly ToolTip tip = new ToolTip();
        string hover;

        public KeyboardView(Dictionary<string, KeyMeaning> meanings, List<HotkeyDef> hotkeys, bool laptop)
        {
            this.meanings = meanings; this.hotkeys = hotkeys;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Page; Height = 300;
            Laptop = laptop;
            Hooks.KeyObserved += OnKey;
            Disposed += delegate { Hooks.KeyObserved -= OnKey; };
            VisibleChanged += delegate { if (!Visible) { down.Clear(); Invalidate(); } };
        }

        bool compact; float units;   // width of the whole drawing
        /// <summary>The smaller keyboard most laptops have, or a full-size one.</summary>
        public bool Laptop
        {
            get { return compact; }
            set { compact = value; units = value ? 16f : 23f; keys.Clear(); down.Clear(); if (value) BuildLaptop(); else BuildLayout(); Invalidate(); }
        }
        public int HeightFor(int width) { return Math.Max(240, Math.Min(420, (int)(width / units * 6.5f) + 6)); }

        // Laptops differ most in the right-hand column and around Fn; this is the commonest arrangement.
        void BuildLaptop()
        {
            Row(0f, Ky("Esc", "Esc", 1, 0x1B), Ky("F1", "F1", 1, 0x70), Ky("F2", "F2", 1, 0x71), Ky("F3", "F3", 1, 0x72), Ky("F4", "F4", 1, 0x73), Ky("F5", "F5", 1, 0x74), Ky("F6", "F6", 1, 0x75),
                Ky("F7", "F7", 1, 0x76), Ky("F8", "F8", 1, 0x77), Ky("F9", "F9", 1, 0x78), Ky("F10", "F10", 1, 0x79), Ky("F11", "F11", 1, 0x7A), Ky("F12", "F12", 1, 0x7B),
                Ky("Ins", "Ins", 1, 0x2D | E), Ky("PrtSc", "PrtSc", 1, 0x2C, 0x2C | E), Ky("Del", "Del", 1, 0x2E | E));
            Row(1.4f, Ky("`", "`", 1, 0xC0), Ky("1", "1", 1, 0x31), Ky("2", "2", 1, 0x32), Ky("3", "3", 1, 0x33), Ky("4", "4", 1, 0x34), Ky("5", "5", 1, 0x35), Ky("6", "6", 1, 0x36), Ky("7", "7", 1, 0x37),
                Ky("8", "8", 1, 0x38), Ky("9", "9", 1, 0x39), Ky("0", "0", 1, 0x30), Ky("-", "-", 1, 0xBD), Ky("=", "=", 1, 0xBB), Ky("Bksp", "Backspace", 2, 0x08), Ky("Home", "Home", 1, 0x24 | E));
            Row(2.4f, Ky("Tab", "Tab", 1.5f, 0x09), Ky("Q", "Q", 1, 0x51), Ky("W", "W", 1, 0x57), Ky("E", "E", 1, 0x45), Ky("R", "R", 1, 0x52), Ky("T", "T", 1, 0x54), Ky("Y", "Y", 1, 0x59), Ky("U", "U", 1, 0x55),
                Ky("I", "I", 1, 0x49), Ky("O", "O", 1, 0x4F), Ky("P", "P", 1, 0x50), Ky("[", "[", 1, 0xDB), Ky("]", "]", 1, 0xDD), Ky("\\", "\\", 1.5f, 0xDC), Ky("PgUp", "PgUp", 1, 0x21 | E));
            Row(3.4f, Ky("Caps", "Caps", 1.75f, 0x14), Ky("A", "A", 1, 0x41), Ky("S", "S", 1, 0x53), Ky("D", "D", 1, 0x44), Ky("F", "F", 1, 0x46), Ky("G", "G", 1, 0x47), Ky("H", "H", 1, 0x48), Ky("J", "J", 1, 0x4A),
                Ky("K", "K", 1, 0x4B), Ky("L", "L", 1, 0x4C), Ky(";", ";", 1, 0xBA), Ky("'", "'", 1, 0xDE), Ky("Enter", "Enter", 2.25f, 0x0D), Ky("PgDn", "PgDn", 1, 0x22 | E));
            Row(4.4f, Ky("LShift", "Shift", 2.25f, 0xA0, 0x10), Ky("Z", "Z", 1, 0x5A), Ky("X", "X", 1, 0x58), Ky("C", "C", 1, 0x43), Ky("V", "V", 1, 0x56), Ky("B", "B", 1, 0x42), Ky("N", "N", 1, 0x4E), Ky("M", "M", 1, 0x4D),
                Ky(",", ",", 1, 0xBC), Ky(".", ".", 1, 0xBE), Ky("/", "/", 1, 0xBF), Ky("RShift", "Shift", 1.75f, 0xA1, 0xA1 | E), Ky("Up", "↑", 1, 0x26 | E), Ky("End", "End", 1, 0x23 | E));
            Row(5.4f, Ky("LCtrl", "Ctrl", 1.25f, 0xA2, 0x11), Ky("Fn", "Fn", 1, 0xFFF), Ky("LWin", "Win", 1.25f, 0x5B | E, 0x5B), Ky("LAlt", "Alt", 1.25f, 0xA4, 0x12), Ky("Space", "", 5.75f, 0x20),
                Ky("RAlt", "Alt", 1.25f, 0xA5 | E, 0xA5), Ky("RCtrl", "Ctrl", 1.25f, 0xA3 | E, 0xA3), Ky("Left", "←", 1, 0x25 | E), Ky("Down", "↓", 1, 0x28 | E), Ky("Right", "→", 1, 0x27 | E));
        }

        // ---------- layout: standard full-size keyboard, units of one key ----------
        void Row(float y, params object[] items)
        {
            float x = 0;
            foreach (var it in items)
            {
                if (it is float) { x += (float)it; continue; }
                var a = (object[])it;   // name, label, width, codes..., [height]
                var k = new K { Name = (string)a[0], Label = (string)a[1], X = x, Y = y, W = (float)a[2], H = 1f, Codes = (int[])a[3] };
                if (a.Length > 4) k.H = (float)a[4];
                keys.Add(k); x += k.W;
            }
        }
        static object[] Ky(string name, string label, float w, params int[] codes) { return new object[] { name, label, w, codes }; }
        static object[] Tall(string name, string label, params int[] codes) { return new object[] { name, label, 1f, codes, 2f }; }
        const int E = 0x100;   // extended-key flag

        void BuildLayout()
        {
            Row(0f, Ky("Esc", "Esc", 1, 0x1B), 1f, Ky("F1", "F1", 1, 0x70), Ky("F2", "F2", 1, 0x71), Ky("F3", "F3", 1, 0x72), Ky("F4", "F4", 1, 0x73), 0.5f,
                Ky("F5", "F5", 1, 0x74), Ky("F6", "F6", 1, 0x75), Ky("F7", "F7", 1, 0x76), Ky("F8", "F8", 1, 0x77), 0.5f,
                Ky("F9", "F9", 1, 0x78), Ky("F10", "F10", 1, 0x79), Ky("F11", "F11", 1, 0x7A), Ky("F12", "F12", 1, 0x7B), 0.5f,
                Ky("PrtSc", "PrtSc", 1, 0x2C, 0x2C | E), Ky("ScrLk", "ScrLk", 1, 0x91), Ky("Pause", "Pause", 1, 0x13));
            Row(1.4f, Ky("`", "`", 1, 0xC0), Ky("1", "1", 1, 0x31), Ky("2", "2", 1, 0x32), Ky("3", "3", 1, 0x33), Ky("4", "4", 1, 0x34), Ky("5", "5", 1, 0x35),
                Ky("6", "6", 1, 0x36), Ky("7", "7", 1, 0x37), Ky("8", "8", 1, 0x38), Ky("9", "9", 1, 0x39), Ky("0", "0", 1, 0x30), Ky("-", "-", 1, 0xBD), Ky("=", "=", 1, 0xBB),
                Ky("Bksp", "Backspace", 2, 0x08), 0.5f, Ky("Ins", "Ins", 1, 0x2D | E), Ky("Home", "Home", 1, 0x24 | E), Ky("PgUp", "PgUp", 1, 0x21 | E), 0.5f,
                Ky("NumLk", "Num", 1, 0x90, 0x90 | E), Ky("Num/", "/", 1, 0x6F | E, 0x6F), Ky("Num*", "*", 1, 0x6A), Ky("Num-", "-", 1, 0x6D));
            Row(2.4f, Ky("Tab", "Tab", 1.5f, 0x09), Ky("Q", "Q", 1, 0x51), Ky("W", "W", 1, 0x57), Ky("E", "E", 1, 0x45), Ky("R", "R", 1, 0x52), Ky("T", "T", 1, 0x54),
                Ky("Y", "Y", 1, 0x59), Ky("U", "U", 1, 0x55), Ky("I", "I", 1, 0x49), Ky("O", "O", 1, 0x4F), Ky("P", "P", 1, 0x50), Ky("[", "[", 1, 0xDB), Ky("]", "]", 1, 0xDD),
                Ky("\\", "\\", 1.5f, 0xDC), 0.5f, Ky("Del", "Del", 1, 0x2E | E), Ky("End", "End", 1, 0x23 | E), Ky("PgDn", "PgDn", 1, 0x22 | E), 0.5f,
                Ky("Num7", "7", 1, 0x67, 0x24), Ky("Num8", "8", 1, 0x68, 0x26), Ky("Num9", "9", 1, 0x69, 0x21), Tall("Num+", "+", 0x6B));
            Row(3.4f, Ky("Caps", "Caps", 1.75f, 0x14), Ky("A", "A", 1, 0x41), Ky("S", "S", 1, 0x53), Ky("D", "D", 1, 0x44), Ky("F", "F", 1, 0x46), Ky("G", "G", 1, 0x47),
                Ky("H", "H", 1, 0x48), Ky("J", "J", 1, 0x4A), Ky("K", "K", 1, 0x4B), Ky("L", "L", 1, 0x4C), Ky(";", ";", 1, 0xBA), Ky("'", "'", 1, 0xDE),
                Ky("Enter", "Enter", 2.25f, 0x0D), 4f, Ky("Num4", "4", 1, 0x64, 0x25), Ky("Num5", "5", 1, 0x65, 0x0C), Ky("Num6", "6", 1, 0x66, 0x27));
            Row(4.4f, Ky("LShift", "Shift", 2.25f, 0xA0, 0x10), Ky("Z", "Z", 1, 0x5A), Ky("X", "X", 1, 0x58), Ky("C", "C", 1, 0x43), Ky("V", "V", 1, 0x56), Ky("B", "B", 1, 0x42),
                Ky("N", "N", 1, 0x4E), Ky("M", "M", 1, 0x4D), Ky(",", ",", 1, 0xBC), Ky(".", ".", 1, 0xBE), Ky("/", "/", 1, 0xBF), Ky("RShift", "Shift", 2.75f, 0xA1, 0xA1 | E),
                1.5f, Ky("Up", "↑", 1, 0x26 | E), 1.5f, Ky("Num1", "1", 1, 0x61, 0x23), Ky("Num2", "2", 1, 0x62, 0x28), Ky("Num3", "3", 1, 0x63, 0x22), Tall("NumEnter", "Ent", 0x0D | E));
            Row(5.4f, Ky("LCtrl", "Ctrl", 1.25f, 0xA2, 0x11), Ky("LWin", "Win", 1.25f, 0x5B | E, 0x5B), Ky("LAlt", "Alt", 1.25f, 0xA4, 0x12), Ky("Space", "", 6.25f, 0x20),
                Ky("RAlt", "Alt", 1.25f, 0xA5 | E, 0xA5), Ky("RWin", "Win", 1.25f, 0x5C | E, 0x5C), Ky("Menu", "Menu", 1.25f, 0x5D | E, 0x5D), Ky("RCtrl", "Ctrl", 1.25f, 0xA3 | E, 0xA3),
                0.5f, Ky("Left", "←", 1, 0x25 | E), Ky("Down", "↓", 1, 0x28 | E), Ky("Right", "→", 1, 0x27 | E), 0.5f,
                Ky("Num0", "0", 2, 0x60, 0x2D), Ky("Num.", ".", 1, 0x6E, 0x2E));
        }

        K Find(int vk, bool ext)
        {
            int code = vk | (ext ? E : 0);
            foreach (var k in keys) foreach (var c in k.Codes) if (c == code) return k;
            foreach (var k in keys) foreach (var c in k.Codes) if ((c & 0xFF) == vk) return k;   // fallback
            return null;
        }

        void OnKey(int vk, bool ext, bool isDown)
        {
            var k = Find(vk, ext); if (k == null) return;
            bool changed = isDown ? down.Add(k.Name) : down.Remove(k.Name);
            if (changed && Visible) Invalidate();
        }

        // ---------- drawing ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float u = Math.Min((Width - 4) / units, (Height - 4) / 6.5f);
            float ox = (Width - units * u) / 2f, oy = 2;
            var hints = HintedKeys();
            float labelPt = Math.Max(7f, u * 0.26f), newPt = Math.Max(7f, u * 0.24f);
            using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None })
            {
                foreach (var k in keys)
                {
                    k.R = new RectangleF(ox + k.X * u + 2, oy + k.Y * u + 2, k.W * u - 4, k.H * u - 4);
                    KeyMeaning m; meanings.TryGetValue(k.Name, out m);
                    bool pressed = down.Contains(k.Name);
                    Color fill = Color.FromArgb(244, 244, 248), border = Color.FromArgb(205, 205, 215), text = Theme.Text;
                    if (m != null)
                    {
                        if (m.Kind == KeyKind.Remapped) { fill = Theme.AccentLight; border = Theme.Accent; text = Theme.Accent; }
                        else if (m.Kind == KeyKind.Disabled) { fill = Color.FromArgb(236, 236, 238); border = Color.FromArgb(150, 150, 160); text = Theme.Muted; }
                        else if (m.Kind == KeyKind.Reserved) { fill = Color.FromArgb(255, 243, 222); border = Theme.Warn; text = Color.FromArgb(120, 76, 0); }
                    }
                    if (pressed) { fill = Color.FromArgb(46, 170, 96); border = Color.FromArgb(20, 120, 60); text = Color.White; }
                    using (var path = ToggleSwitch.Round(Rectangle.Round(k.R), (int)Math.Max(3, u * 0.12f)))
                    {
                        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                        float bw = hints.Contains(k.Name) && !pressed ? 3f : (k.Name == hover ? 2f : 1f);
                        Color bc = hints.Contains(k.Name) && !pressed ? Color.FromArgb(0, 150, 170) : border;
                        using (var p = new Pen(bc, bw)) g.DrawPath(p, path);
                    }
                    using (var tb = new SolidBrush(text))
                    {
                        if (m != null && !string.IsNullOrEmpty(m.NewLabel))
                        {
                            var top = new RectangleF(k.R.X, k.R.Y + 1, k.R.Width, k.R.Height * 0.45f);
                            var bottom = new RectangleF(k.R.X, k.R.Y + k.R.Height * 0.42f, k.R.Width, k.R.Height * 0.55f);
                            DrawFit(g, k.Label, "Segoe UI", FontStyle.Regular, labelPt, tb, top, sf);
                            DrawFit(g, m.NewLabel, "Segoe UI Semibold", FontStyle.Bold, newPt, tb, bottom, sf);
                        }
                        else DrawFit(g, k.Label, "Segoe UI", FontStyle.Regular, labelPt, tb, k.R, sf);
                    }
                }
            }
        }

        /// <summary>Draws text on one line, shrinking the font until the whole word fits inside the key (never wraps or cuts).</summary>
        static void DrawFit(Graphics g, string text, string family, FontStyle style, float pt, Brush brush, RectangleF r, StringFormat sf)
        {
            if (string.IsNullOrEmpty(text)) return;
            float maxW = r.Width - 3, maxH = r.Height;
            for (float size = pt; ; size -= 0.5f)
            {
                using (var f = new Font(family, size, style))
                {
                    var sz = g.MeasureString(text, f, int.MaxValue, sf);
                    if ((sz.Width <= maxW && sz.Height <= maxH) || size <= 5.5f) { g.DrawString(text, f, brush, r, sf); return; }
                }
            }
        }

        /// <summary>Keys that would complete a known hotkey with what is held down right now.</summary>
        HashSet<string> HintedKeys()
        {
            var set = new HashSet<string>();
            if (down.Count == 0) return set;
            foreach (var h in hotkeys)
            {
                if (h.Parts == null || h.Parts.Length < 2) continue;
                bool allHeldArePart = true; int held = 0;
                foreach (var d in down) { if (Array.IndexOf(h.Parts, Normal(d)) < 0) { allHeldArePart = false; break; } held++; }
                if (!allHeldArePart || held == 0) continue;
                foreach (var p in h.Parts) foreach (var k in keys) if (Normal(k.Name) == p && !down.Contains(k.Name)) set.Add(k.Name);
            }
            return set;
        }

        /// <summary>Left/right modifiers count as the same key in hotkey definitions.</summary>
        static string Normal(string name)
        {
            switch (name)
            {
                case "LCtrl": case "RCtrl": return "Ctrl";
                case "LAlt": case "RAlt": return "Alt";
                case "LShift": case "RShift": return "Shift";
                case "LWin": case "RWin": return "Win";
                default: return name;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string over = null;
            foreach (var k in keys) if (k.R.Contains(e.Location)) { over = k.Name; break; }
            if (over == hover) return;
            hover = over; Invalidate();
            if (over == null) { tip.Hide(this); return; }
            KeyMeaning m; meanings.TryGetValue(over, out m);
            string text = m != null ? m.Description : over == "Fn" ? "Handled inside the keyboard: Windows and this app do not see it." : "Standard key (unchanged).";
            tip.Show(over + ": " + text, this, e.X + 14, e.Y + 18, 6000);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = null; tip.Hide(this); Invalidate(); }
    }
}
