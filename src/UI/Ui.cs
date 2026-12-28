// Look and feel: colours, fonts, the on/off switch, and a page builder that keeps every page consistent.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KPSH
{
    public static class Theme
    {
        public static readonly Color Accent = Color.FromArgb(110, 70, 200);
        public static readonly Color AccentLight = Color.FromArgb(237, 232, 252);
        public static readonly Color Sidebar = Color.FromArgb(245, 244, 250);
        public static readonly Color Page = Color.White;
        public static readonly Color Card = Color.FromArgb(250, 250, 252);
        public static readonly Color Border = Color.FromArgb(226, 224, 235);
        public static readonly Color Text = Color.FromArgb(32, 32, 40);
        public static readonly Color Muted = Color.FromArgb(105, 105, 120);
        public static readonly Color Good = Color.FromArgb(22, 140, 80);
        public static readonly Color Warn = Color.FromArgb(190, 120, 0);
        public static readonly Color Bad = Color.FromArgb(190, 50, 50);
        public static readonly Font Body = new Font("Segoe UI", 10f);
        public static readonly Font Small = new Font("Segoe UI", 9f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 10f);
        public static readonly Font H1 = new Font("Segoe UI Semibold", 18f);
        public static readonly Font H2 = new Font("Segoe UI Semibold", 12f);
        public static readonly Font Icon = new Font("Segoe MDL2 Assets", 13f);
    }

    /// <summary>A simple on/off switch.</summary>
    public class ToggleSwitch : Control
    {
        bool on;
        public event EventHandler CheckedChanged;
        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(46, 24); Cursor = Cursors.Hand; BackColor = Color.Transparent;
        }
        public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); } }
        public void SetSilently(bool v) { on = v; Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            Color track = !Enabled ? Color.FromArgb(220, 220, 225) : on ? Theme.Accent : Color.FromArgb(200, 200, 210);
            using (var p = Round(r, r.Height / 2)) using (var b = new SolidBrush(track)) g.FillPath(b, p);
            int d = r.Height - 6, x = on ? r.Right - d - 3 : r.Left + 3;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, r.Top + 3, d, d);
        }
        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath(); int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }

    /// <summary>Builds a vertical, scrollable page. Full-width items stretch with the window.</summary>
    public class PageBuilder
    {
        public readonly FlowLayoutPanel Panel;
        const int Pad = 28;

        public PageBuilder()
        {
            Panel = new FlowLayoutPanel();
            Panel.Dock = DockStyle.Fill; Panel.FlowDirection = FlowDirection.TopDown; Panel.WrapContents = false;
            Panel.AutoScroll = true; Panel.BackColor = Theme.Page; Panel.Padding = new Padding(Pad, 22, Pad, 22);
            Panel.Resize += delegate { Stretch(); };
            Panel.ControlAdded += (s, e) => { order.Add(e.Control); e.Control.VisibleChanged += delegate { KeepOrder(); }; Stretch(); };
            Panel.ControlRemoved += (s, e) => order.Remove(e.Control);
            Panel.Layout += delegate { FitScrolling(); };
            Panel.HandleCreated += delegate { FitScrolling(); };
        }

        // Windows puts a control that was hidden when the page opened at the wrong place in the page once it is shown.
        readonly List<Control> order = new List<Control>(); bool ordering;
        void KeepOrder()
        {
            if (ordering || Panel.Disposing || Panel.IsDisposed || Panel.Controls.Count != order.Count) return; ordering = true;
            try { for (int i = 0; i < order.Count; i++) if (Panel.Controls[i] != order[i]) Panel.Controls.SetChildIndex(order[i], i); }
            finally { ordering = false; }
        }

        // Texts get their final height only after the resize, and a FlowLayoutPanel then scrolls too far or not far enough.
        // So once things have settled, the scroll height is set from where the last control ends.
        bool waiting, fitting;
        void FitScrolling()
        {
            if (waiting || fitting || !Panel.IsHandleCreated) return;
            waiting = true;
            Panel.BeginInvoke((Action)(() =>
            {
                waiting = false; if (Panel.IsDisposed) return;
                fitting = true;
                try
                {
                    Panel.PerformLayout();
                    int end = 0; foreach (Control c in Panel.Controls) if (c.Visible) end = Math.Max(end, c.Bottom + c.Margin.Bottom);
                    var size = new Size(0, end - Panel.AutoScrollPosition.Y + Panel.Padding.Bottom);
                    if (end > 0 && Panel.AutoScrollMinSize != size) Panel.AutoScrollMinSize = size;
                }
                finally { fitting = false; }
            }));
        }

        int Inner { get { return Math.Max(400, Panel.ClientSize.Width - Pad * 2 - SystemInformation.VerticalScrollBarWidth); } }

        void Stretch()
        {
            foreach (Control c in Panel.Controls)
                if ((c.Tag as string) == "full") c.Width = Inner;
        }

        public Control Full(Control c) { c.Tag = "full"; c.Width = Inner; Panel.Controls.Add(c); return c; }

        public Label Header(string title, string summary)
        {
            var t = new Label { UseMnemonic = false, Text = title, Font = Theme.H1, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
            Panel.Controls.Add(t);
            var s = new Label { UseMnemonic = false, Text = summary, Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = false, Margin = new Padding(0, 0, 0, 10) };
            Full(s); s.Height = MeasureHeight(summary, Theme.Body, Inner);
            Panel.Resize += delegate { s.Height = MeasureHeight(s.Text, Theme.Body, s.Width); };
            return s;
        }

        public void Section(string text)
        {
            var l = new Label { UseMnemonic = false, Text = text, Font = Theme.H2, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 16, 0, 6) };
            Panel.Controls.Add(l);
        }

        public Label Note(string text)
        {
            var l = new Label { UseMnemonic = false, Text = text, Font = Theme.Body, ForeColor = Theme.Muted, Margin = new Padding(0, 2, 0, 6) };
            l.AutoSize = false; Full(l);
            l.Height = MeasureHeight(text, Theme.Body, Inner);
            Panel.Resize += delegate { l.Height = MeasureHeight(l.Text, Theme.Body, l.Width); };
            return l;
        }

        public static int MeasureHeight(string text, Font f, int width)
        {
            return TextRenderer.MeasureText(text, f, new Size(Math.Max(100, width), 0), TextFormatFlags.WordBreak).Height + 4;
        }

        /// <summary>A row with a switch, a bold label and a grey description.</summary>
        public ToggleSwitch Toggle(string label, string desc, bool value, Action<bool> changed)
        {
            var row = new Panel { Height = 54, Margin = new Padding(0, 4, 0, 4), BackColor = Theme.Card };
            row.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, row.Width - 1, row.Height - 1); };
            var sw = new ToggleSwitch { Location = new Point(14, 15) };
            sw.SetSilently(value);
            sw.CheckedChanged += delegate { changed(sw.Checked); };
            var l = new Label { UseMnemonic = false, Text = label, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = true, Location = new Point(74, 8) };
            var d = new Label { UseMnemonic = false, Text = desc, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = false, Location = new Point(74, 30) };
            row.Controls.Add(sw); row.Controls.Add(l); row.Controls.Add(d);
            Action fit = () =>
            {
                d.Width = Math.Max(200, row.Width - 90);
                d.Height = MeasureHeight(desc, Theme.Small, d.Width);
                row.Height = Math.Max(54, 30 + d.Height + 8);
                sw.Top = (row.Height - sw.Height) / 2;
            };
            row.Resize += delegate { fit(); };
            Full(row); fit(); return sw;
        }

        public FlowLayoutPanel Buttons(params object[] textThenAction)
        {
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 8) };
            for (int i = 0; i + 1 < textThenAction.Length; i += 2)
            {
                var a = (Action)textThenAction[i + 1];
                bar.Controls.Add(MakeButton((string)textThenAction[i], a));
            }
            Panel.Controls.Add(bar); return bar;
        }

        public static Button MakeButton(string text, Action a)
        {
            var b = new Button { UseMnemonic = false, Text = text, Font = Theme.Body, AutoSize = true, Padding = new Padding(10, 3, 10, 3), Margin = new Padding(0, 0, 10, 0),
                                 FlatStyle = FlatStyle.Flat, BackColor = Theme.AccentLight, ForeColor = Theme.Accent, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = Theme.Accent;
            b.EnabledChanged += delegate   // a disabled button looks plainly unavailable, not just slightly different
            {
                b.BackColor = b.Enabled ? Theme.AccentLight : Theme.Page;
                b.FlatAppearance.BorderColor = b.Enabled ? Theme.Accent : Theme.Muted;
                b.Cursor = b.Enabled ? Cursors.Hand : Cursors.Default;
            };
            b.Click += delegate { try { a(); } catch (Exception ex) { Log.Error("ui", text, ex); MessageBox.Show(ex.Message, App.Name); } };
            return b;
        }

        /// <summary>A label that refreshes itself every second from the given function.</summary>
        public Label Live(Func<string> text, Func<Color> color)
        {
            var l = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            Action upd = delegate { try { l.Text = text(); l.ForeColor = color == null ? Theme.Text : color(); } catch { } };
            upd();
            var t = new Timer { Interval = 1000 }; t.Tick += delegate { if (l.Visible) upd(); }; t.Start();
            l.Disposed += delegate { t.Dispose(); };
            Panel.Controls.Add(l); return l;
        }

        /// <summary>A simple read-only table; the last column takes the space that is left.</summary>
        public PageTable Table(string[] columns, int[] widths, int height)
        {
            return Table(columns, widths, height, columns.Length - 1);
        }

        /// <summary>A table whose column <paramref name="stretch"/> takes the space the others leave. Put a column with long
        /// text (a path) last: then a bar at the bottom reaches its end and the other columns stay in view.</summary>
        public PageTable Table(string[] columns, int[] widths, int height, int stretch)
        {
            var t = new PageTable(columns, widths, height, stretch);
            Full(t); return t;
        }
    }
}
