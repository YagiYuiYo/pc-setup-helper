// Keyboard: key remaps for keyboards without media keys + the interactive map and hotkey list.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace KPSH
{
    public class KeyboardModule : ModuleBase
    {
        public override string Id { get { return "keyboard"; } }
        public override string Title { get { return "Keyboard & hotkeys"; } }
        public override string Summary { get { return "Your key remaps and every hotkey in one place. Press keys to see them light up; hold Ctrl, Alt, Shift, Win or Menu to see what they combine with."; } }
        public override string Glyph { get { return ""; } }

        const byte VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_INSERT = 0x2D, VK_PAUSE = 0x13, VK_SCROLL = 0x91, VK_APPS = 0x5D;
        const byte VK_MUTE = 0xAD, VK_VOLDOWN = 0xAE, VK_VOLUP = 0xAF, VK_NEXTTRACK = 0xB0, VK_PLAYPAUSE = 0xB3;
        const int VolumeRepeatMs = 100;

        readonly bool[] swallowed = new bool[256];
        bool menuDown, menuUsed; int lastVolTick;

        protected override void OnInit() { Hooks.AddKeyHandler(OnKey); }

        // ---------------- remap logic ----------------
        bool OnKey(int msg, Native.KBLL k)
        {
            if (!Enabled) return false;
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN, up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
            int vk = (int)k.vk;

            if (vk == VK_APPS)                                  // Menu: tap = next track, hold = volume modifier
            {
                if (down && !menuDown) { menuDown = true; menuUsed = false; }
                else if (up) { bool used = menuUsed; menuDown = false; if (!used) Send(VK_NEXTTRACK); }
                return true;
            }
            if (menuDown && (vk == VK_PRIOR || vk == VK_NEXT))
            {
                if (down)
                {
                    menuUsed = true;
                    int now = Environment.TickCount;
                    if (unchecked(now - lastVolTick) >= VolumeRepeatMs) { lastVolTick = now; Send(vk == VK_PRIOR ? VK_VOLUP : VK_VOLDOWN); }
                }
                return true;
            }
            if (vk == VK_SCROLL || vk == VK_PAUSE || (vk == VK_INSERT && (k.flags & 1) != 0))
            {
                if (down)
                {
                    if (swallowed[vk]) return true;              // auto-repeat while held
                    if (Hooks.ModifiersDown()) return false;     // keep Win+Pause, Ctrl+Break, Shift+Ins, Ctrl+Ins
                    swallowed[vk] = true;
                    if (vk == VK_SCROLL) Send(VK_MUTE);
                    else if (vk == VK_PAUSE) Send(VK_PLAYPAUSE);
                    return true;                                 // Insert: simply blocked
                }
                if (up && swallowed[vk]) { swallowed[vk] = false; return true; }
            }
            return false;
        }

        static void Send(byte vk) { App.OnUi(() => Hooks.Tap(vk)); }

        // ---------------- what each key means now (for the drawing) ----------------
        public Dictionary<string, KeyMeaning> Meanings()
        {
            var m = new Dictionary<string, KeyMeaning>();
            m["ScrLk"] = new KeyMeaning("Mute", "Mute / unmute sound. (This app)", KeyKind.Remapped);
            m["Pause"] = new KeyMeaning("Play", "Play / pause music or video. Win+Pause and Ctrl+Break still work. (This app)", KeyKind.Remapped);
            m["Menu"] = new KeyMeaning("Next", "Tap = next track. Hold + Page Up / Page Down = volume up / down. (This app)", KeyKind.Remapped);
            m["PgUp"] = new KeyMeaning("Vol+", "Page Up. With Menu held: volume up (+2 per step). (This app)", KeyKind.Remapped);
            m["PgDn"] = new KeyMeaning("Vol-", "Page Down. With Menu held: volume down (-2 per step). (This app)", KeyKind.Remapped);
            m["Ins"] = new KeyMeaning("off", "Disabled so overwrite mode cannot switch on by accident. Shift+Ins (paste) and Ctrl+Ins (copy) still work. (This app)", KeyKind.Disabled);
            m["F12"] = new KeyMeaning("", "Kept for Chrome (developer tools). Do not reuse. (Chrome)", KeyKind.Reserved);
            m["F"] = new KeyMeaning("", "With Ctrl+Alt: camera refocus. (This app)", KeyKind.Normal);
            m["L"] = new KeyMeaning("", "With Ctrl+Alt: camera focus lock / unlock. (This app)", KeyKind.Normal);
            m["LCtrl"] = new KeyMeaning("", "Ctrl+Shift = switch input language, if set on the Input language page. Tap Ctrl alone = show where the mouse pointer is (Windows).", KeyKind.Normal);
            m["RCtrl"] = m["LCtrl"];
            m["Caps"] = new KeyMeaning("", "Unchanged (capitals).", KeyKind.Normal);
            return m;
        }

        // ---------------- every hotkey to remember ----------------
        public static List<HotkeyDef> AllHotkeys()
        {
            return new List<HotkeyDef> {
                CamDef(true), CamDef(false),
                new HotkeyDef("Scroll Lock", "Mute / unmute", "This app", "", "ScrLk"),
                new HotkeyDef("Pause", "Play / pause media", "This app", "", "Pause"),
                new HotkeyDef("Menu (tap)", "Next track", "This app", "", "Menu"),
                new HotkeyDef("Menu + Page Up", "Volume up", "This app", "+2 per press; hold: repeats every 0.1 s after 0.5 s", "Menu", "PgUp"),
                new HotkeyDef("Menu + Page Down", "Volume down", "This app", "-2 per press; hold: repeats every 0.1 s after 0.5 s", "Menu", "PgDn"),
                new HotkeyDef("Insert", "Does nothing (overwrite mode blocked)", "This app", "Shift+Ins paste and Ctrl+Ins copy still work", "Ins"),
                new HotkeyDef("Mouse button 5 / 4", "Page Up / Page Down in the window under the cursor", "This app", "Hold to repeat"),
                new HotkeyDef("Ctrl + Shift", "Switch input language", "Windows", "If set as the switch key; press and release together", "Ctrl", "Shift"),
                new HotkeyDef("Ctrl (tap alone)", "Show where the mouse pointer is", "Windows", "", "Ctrl"),
                new HotkeyDef("F12", "Developer tools", "Chrome", "Reserved: do not reuse", "F12"),
                new HotkeyDef("Alt + R", "AMD overlay", "AMD Software", "Other AMD Ctrl+Shift keys were switched off", "Alt", "R"),
                new HotkeyDef("Ctrl + Alt + G", "AMD: start/stop streaming", "AMD Software", "Still bound", "Ctrl", "Alt", "G"),
                new HotkeyDef("Alt + A", "Screenshot", "WeChat", "", "Alt", "A"),
                new HotkeyDef("Ctrl + Alt + W", "Show WeChat", "WeChat", "", "Ctrl", "Alt", "W"),
                new HotkeyDef("Win + Shift + S", "Screen snip", "Windows", "", "Win", "Shift", "S"),
                new HotkeyDef("Win + V", "Clipboard history", "Windows", "", "Win", "V"),
                new HotkeyDef("Win + D", "Show desktop", "Windows", "", "Win", "D"),
                new HotkeyDef("Win + E", "File Explorer", "Windows", "", "Win", "E"),
                new HotkeyDef("Win + L", "Lock the PC", "Windows", "", "Win", "L"),
                new HotkeyDef("Win + Space", "Pick input method from a list", "Windows", "", "Win", "Space"),
                new HotkeyDef("Win + . (period)", "Emoji panel", "Windows", "", "Win", ".")
            };
        }

        static HotkeyDef CamDef(bool refocus)
        {
            var cam = App.Get<CameraModule>();
            string keys = cam == null ? (refocus ? "Ctrl + Alt + F" : "Ctrl + Alt + L") : (refocus ? cam.RefocusKeys : cam.LockKeys);
            uint m; Keys k; HotkeyText.TryParse(keys, out m, out k);
            return new HotkeyDef(keys, refocus ? "Camera: refocus (then lock)" : "Camera: lock / unlock focus", "This app",
                                 refocus ? "Image blurs briefly, sharp within ~4 s" : "", HotkeyText.LayoutParts(m, k));
        }

        public override string Status { get { return Enabled ? "Remaps on: ScrLk mute, Pause play, Menu next/volume, Insert off" : "Remaps off (keys behave normally)"; } }

        public override Control CreatePage()
        {
            var tabs = new SubTabs();
            tabs.Add("Keyboard map", MapPage);
            tabs.Add("Windows hotkeys", HotkeyPages.WindowsPage);
            tabs.Add("App hotkeys", HotkeyPages.AppPage);
            tabs.Add("Live check", HotkeyPages.ScanPage);
            return tabs;
        }

        Control MapPage()
        {
            var p = new PageBuilder();
            p.Header("Keyboard map", Summary);
            p.Toggle("Key remaps", "Scroll Lock = mute, Pause = play/pause, Menu = next track (hold + PgUp/PgDn = volume), Insert = off.", Enabled, v => Enabled = v);

            p.Live(() => Enabled ? "The remaps are on." : "The remaps are off. The purple and grey keys below show what they would do.", () => Enabled ? Theme.Good : Theme.Muted);
            p.Section("Your keyboard");
            string shape = Settings.Get("keyboard.layout", "");
            var kv = new KeyboardView(Meanings(), AllHotkeys(), shape == "laptop" || (shape == "" && DeviceScan.IsLaptop));
            var pick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Width = 220, Margin = new Padding(0, 2, 0, 8), AccessibleName = "Keyboard shape" };
            pick.Items.Add("Full-size keyboard"); pick.Items.Add("Laptop keyboard"); pick.SelectedIndex = kv.Laptop ? 1 : 0;
            pick.MouseWheel += (s, e) => { ((HandledMouseEventArgs)e).Handled = true; };   // scrolling the page must not change it
            p.Panel.Controls.Add(pick);
            p.Full(kv);
            var missing = p.Note("Scroll Lock, Pause and Menu are not on most laptop keyboards. Their remaps work with an external keyboard, or through Fn if your laptop offers these keys there.");
            Action shapeChanged = () => { kv.Height = kv.HeightFor(kv.Width); missing.Visible = kv.Laptop; };
            pick.SelectedIndexChanged += delegate { kv.Laptop = pick.SelectedIndex == 1; Settings.Set("keyboard.layout", kv.Laptop ? "laptop" : "full"); shapeChanged(); };
            p.Panel.Resize += delegate { shapeChanged(); };
            shapeChanged();

            var legend = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 6) };
            legend.Controls.Add(Swatch(Theme.AccentLight, Theme.Accent, "New job (this app)"));
            legend.Controls.Add(Swatch(Color.FromArgb(236, 236, 238), Color.FromArgb(150, 150, 160), "Switched off"));
            legend.Controls.Add(Swatch(Color.FromArgb(255, 243, 222), Theme.Warn, "Kept for another app"));
            legend.Controls.Add(Swatch(Color.FromArgb(46, 170, 96), Color.FromArgb(20, 120, 60), "Pressed now"));
            legend.Controls.Add(Swatch(Color.White, Color.FromArgb(0, 150, 170), "Completes a hotkey with what you hold"));
            p.Panel.Controls.Add(legend);
            p.Note("Hover over a key to read what it does. The drawing reacts to your real keyboard while this page is open; several keys at once are shown together.");

            p.Section("Your hotkeys at a glance");
            var lv = p.Table(new[] { "Keys", "What it does", "From", "Notes" }, new[] { 170, 330, 120, 300 }, 420);
            foreach (var h in AllHotkeys())
            {
                var it = new ListViewItem(new[] { h.Keys, h.Action, h.Source, h.Notes });
                if (h.Source == "This app") it.ForeColor = Theme.Accent;
                lv.Items.Add(it);
            }
            return p.Panel;
        }

        static Control Swatch(Color fill, Color border, string text)
        {
            var pnl = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 18, 0) };
            var box = new Panel { Width = 16, Height = 16, BackColor = fill, Margin = new Padding(0, 3, 6, 0) };
            box.Paint += (s, e) => { using (var pen = new Pen(border, 2)) e.Graphics.DrawRectangle(pen, 1, 1, 13, 13); };
            pnl.Controls.Add(box);
            pnl.Controls.Add(new Label { UseMnemonic = false, Text = text, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 3, 0, 0) });
            return pnl;
        }
    }
}
