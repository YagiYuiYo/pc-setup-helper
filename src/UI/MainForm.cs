// The main window: menu on the left, one page per module on the right, plus Overview and Settings & logs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KPSH
{
    public class MainForm : Form
    {
        readonly Panel nav = new Panel(), content = new Panel();
        readonly Dictionary<string, Control> pages = new Dictionary<string, Control>();
        readonly List<NavItem> items = new List<NavItem>();
        bool reallyClose, toldAboutTray;

        public MainForm()
        {
            Text = App.Title; Font = Theme.Body; BackColor = Theme.Page;
            var room = Screen.PrimaryScreen.WorkingArea;   // small laptop screens
            Size = new Size(Math.Min(1240, room.Width), Math.Min(820, room.Height)); MinimumSize = new Size(Math.Min(1000, room.Width), Math.Min(660, room.Height)); StartPosition = FormStartPosition.CenterScreen;
            Icon = AppIcon.Make(Theme.Accent);

            nav.Dock = DockStyle.Left; nav.Width = 236; nav.BackColor = Theme.Sidebar; nav.Padding = new Padding(10, 0, 10, 10);
            content.Dock = DockStyle.Fill; content.BackColor = Theme.Page;
            Controls.Add(content); Controls.Add(nav);

            var title = new Label { UseMnemonic = false, Text = "PC Setup Helper", Font = new Font("Segoe UI Semibold", 15f), ForeColor = Theme.Accent,
                                    Dock = DockStyle.Top, Height = 58, Padding = new Padding(8, 20, 0, 0) };
            var by = new Label { UseMnemonic = false, Text = Paths.IsDevCopy ? "Development copy" : "", Font = Theme.Small, ForeColor = Theme.Muted, Dock = DockStyle.Top, Height = Paths.IsDevCopy ? 30 : 12, Padding = new Padding(10, 0, 0, 8) };
            var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            nav.Controls.Add(list); nav.Controls.Add(by); nav.Controls.Add(title);

            AddNav(list, "overview", "", "Overview");
            foreach (var m in App.Modules) if (!(m is TemplateModule)) AddNav(list, m.Id, m.Glyph, m.Title);
            AddNav(list, "settings", "", "Settings & logs");
            foreach (var m in App.Modules) if (m is TemplateModule) AddNav(list, m.Id, m.Glyph, m.Title);

            ShowPage("overview");
        }

        void AddNav(FlowLayoutPanel list, string id, string glyph, string text)
        {
            var n = new NavItem(id, glyph, text);
            n.Click += delegate { ShowPage(id); };
            items.Add(n); list.Controls.Add(n);
        }

        public void ShowPage(string id)
        {
            foreach (var n in items) n.Selected = n.Id == id;
            Control page;
            if (!pages.TryGetValue(id, out page))
            {
                page = id == "overview" ? Overview() : id == "settings" ? SettingsPage() : ModulePage(id);
                page.Dock = DockStyle.Fill; pages[id] = page; content.Controls.Add(page);
            }
            foreach (Control c in content.Controls) c.Visible = c == page;
        }

        static Control ModulePage(string id)
        {
            foreach (var m in App.Modules) if (m.Id == id)
                {
                    try { return m.CreatePage(); }
                    catch (Exception ex) { Log.Error(id, "page", ex); return new Label { UseMnemonic = false, Text = "This page failed to load: " + ex.Message, Padding = new Padding(30) }; }
                }
            return new Label { UseMnemonic = false, Text = "Unknown page" };
        }

        // ---------- Overview ----------
        Control Overview()
        {
            var p = new PageBuilder();
            p.Header("Overview", "Everything this app does for your PC, at a glance. Click a card's title to open its page.");
            foreach (var m in App.Modules)
            {
                if (m is TemplateModule) continue;
                var mod = m;
                var card = new Panel { Height = 78, Margin = new Padding(0, 5, 0, 5), BackColor = Theme.Card };
                card.Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1); };
                var icon = new Label { UseMnemonic = false, Text = mod.Glyph, Font = new Font("Segoe MDL2 Assets", 18f), ForeColor = Theme.Accent, AutoSize = true, Location = new Point(16, 22) };
                var t = new LinkLabel { UseMnemonic = false, Text = mod.Title, Font = Theme.H2, AutoSize = true, Location = new Point(60, 12), LinkColor = Theme.Text, ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline };
                t.Click += delegate { ShowPage(mod.Id); };
                var st = new Label { UseMnemonic = false, Font = Theme.Body, AutoSize = true, Location = new Point(60, 44) };
                Action upd = () => { st.Text = mod.Status; st.ForeColor = mod.Enabled ? Theme.Good : Theme.Muted; };
                upd(); App.StatusChanged += () => App.OnUi(upd);
                var timer = new Timer { Interval = 2000 }; timer.Tick += delegate { if (card.Visible) upd(); }; timer.Start();
                card.Controls.Add(icon); card.Controls.Add(t); card.Controls.Add(st);
                if (mod.CanDisable)
                {
                    var sw = new ToggleSwitch(); sw.SetSilently(mod.Enabled);
                    sw.CheckedChanged += delegate { mod.Enabled = sw.Checked; upd(); };
                    App.StatusChanged += () => App.OnUi(() => sw.SetSilently(mod.Enabled));
                    card.Controls.Add(sw);
                    card.Resize += delegate { sw.Location = new Point(card.Width - sw.Width - 20, 27); };
                }
                p.Full(card);
            }
            p.Section("Quick actions");
            var cam = App.Get<CameraModule>();
            p.Buttons("Refocus camera", (Action)(() => cam.Refocus()), "Lock / unlock camera focus", (Action)(() => cam.ToggleLock()),
                      "Show all hotkeys", (Action)(() => ShowPage("keyboard")));
            p.Live(() => "Keyboard & mouse hooks: " + (Hooks.Active ? "running" : "NOT running - restart the app"), () => Hooks.Active ? Theme.Good : Theme.Bad);
            return p.Panel;
        }

        // ---------- Settings & logs ----------
        SubTabs settingsTabs;
        public void ShowAbout() { ShowPage("settings"); settingsTabs.Select(1); }

        Control SettingsPage()
        {
            var tabs = settingsTabs = new SubTabs();
            tabs.Add("Settings & logs", SettingsTab);
            tabs.Add("About", AboutPage.Create);
            return tabs;
        }

        static Control SettingsTab()
        {
            var p = new PageBuilder();
            p.Header("Settings & logs", "How the app starts, where its files are, and what it has been doing.");
            if (Paths.IsDevCopy) p.Note("This is the development copy. It never changes 'Start with Windows': that belongs to the installed copy.");
            else p.Toggle("Start with Windows", "Recommended: the side buttons, key remaps, camera lock and Sogou guard only work while the app runs.", Startup.Enabled, v => Startup.Enabled = v);
            p.Buttons("Open app folder", (Action)(() => Process.Start("explorer.exe", "\"" + Paths.AppDir + "\"")),
                      "Open log file", (Action)(() => Process.Start("notepad.exe", "\"" + Path.Combine(Paths.LogDir, "app.log") + "\"")),
                      "Exit the app", (Action)(() => ExitApp()));
            p.Section(Paths.IsDevCopy ? "Make it yours" : "Your files");
            if (!Paths.IsDevCopy) p.Note("data\\settings.ini stores your choices, and logs\\ keeps the activity log and the Sogou attempt log. Both are in the app folder and stay when you update the app.");
            else p.Note("Everything is in the app folder: src\\ holds the readable source (one file per page in src\\Modules), build.bat rebuilds the program after you change something, " +
                   "data\\settings.ini stores your choices, logs\\ keeps the activity log and the Sogou attempt log. See '+ Your next module' to add a feature.");
            p.Section("Recent activity");
            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 300, Font = new Font("Consolas", 9f), BackColor = Theme.Card };
            box.Lines = Log.Recent();
            Log.LineAdded += line => App.OnUi(() => { if (!box.IsDisposed) box.AppendText("\r\n" + line); });
            p.Full(box);
            return p.Panel;
        }

        // ---------- window behaviour ----------
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; Hide();
                if (!toldAboutTray) { App.Notify("Still running in the tray. Right-click the icon to exit."); toldAboutTray = true; }
                return;
            }
            base.OnFormClosing(e);
        }

        public void ShowWindow()
        {
            Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate(); BringToFront();
        }

        public static Action ExitApp = delegate { };
        public void AllowClose() { reallyClose = true; }

        class NavItem : Control
        {
            public readonly string Id; readonly string glyph; bool selected, hot;
            public NavItem(string id, string glyph, string text)
            {
                Id = id; this.glyph = glyph; Text = text;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                Size = new Size(212, 42); Margin = new Padding(0, 2, 0, 2); Cursor = Cursors.Hand; Font = Theme.Body;
            }
            public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }
            protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Color bg = selected ? Theme.AccentLight : hot ? Color.FromArgb(236, 234, 244) : Theme.Sidebar;
                using (var b = new SolidBrush(bg)) using (var path = ToggleSwitch.Round(new Rectangle(0, 0, Width - 1, Height - 1), 6)) g.FillPath(b, path);
                if (selected) using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, 10, 3, Height - 20);
                Color fg = selected ? Theme.Accent : Theme.Text;
                TextRenderer.DrawText(g, glyph, Theme.Icon, new Rectangle(10, 0, 30, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, Text, selected ? Theme.Bold : Theme.Body, new Rectangle(46, 0, Width - 50, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    public static class AppIcon
    {
        /// <summary>Round purple "PC" icon, drawn at runtime (no image files needed).</summary>
        public static Icon Make(Color c)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.Clear(Color.Transparent);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, 1, 1, 30, 30);
                using (var f = new Font("Segoe UI Semibold", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("PC", f, Brushes.White, new RectangleF(0, 1, 32, 32), sf);
                IntPtr h = bmp.GetHicon(); var ic = (Icon)Icon.FromHandle(h).Clone(); Native.DestroyIcon(h); return ic;
            }
        }
    }
}
