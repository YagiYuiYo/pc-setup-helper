// Small chart controls: a segmented bar (one whole split into parts, e.g. a drive's space by category) with an
// optional dashed target band, and a legend that wraps by whole items. Colours: the eight categorical hues in a
// fixed order (never cycled), a neutral grey for "other", and a light track for free space.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace KPSH
{
    public static class ChartColors
    {
        public static readonly Color[] Series =
        {
            Color.FromArgb(0x25, 0x7d, 0xe0), Color.FromArgb(0xf4, 0x72, 0x30), Color.FromArgb(0x00, 0xb8, 0x94), Color.FromArgb(0xf2, 0xa6, 0x00),
            Color.FromArgb(0xee, 0x7f, 0xac), Color.FromArgb(0x00, 0x8a, 0x17), Color.FromArgb(0x6a, 0x4c, 0xe2), Color.FromArgb(0xec, 0x46, 0x47)
        };
        public static readonly Color Other = Color.FromArgb(0x9c, 0x9c, 0xa6);
        public static readonly Color Free = Color.FromArgb(0xe9, 0xe8, 0xf0);
        public static readonly Color Band = Color.FromArgb(32, 32, 40);

        /// <summary>The colour of the n-th category in a fixed list; "other" (or anything past eight) is grey.</summary>
        public static Color For(int index, string id) { return id == "other" || index < 0 || index >= Series.Length ? Other : Series[index]; }
    }

    public class BarPart
    {
        public string Name; public long Bytes; public Color Color;
        public BarPart(string name, long bytes, Color color) { Name = name; Bytes = bytes; Color = color; }
    }

    /// <summary>One whole split into parts, left to right, with free space as the light track at the end.</summary>
    public class SegmentBar : Control
    {
        public List<BarPart> Parts = new List<BarPart>();
        public long Total;                          // the whole (drive size); the rest after the parts is free space
        public long BandFrom = -1, BandTo = -1;     // a dashed band between these positions (bytes from the left)
        public string BandName = "";
        public Func<long, string> Format = b => b.ToString("N0");
        readonly ToolTip tip = new ToolTip { InitialDelay = 200, ReshowDelay = 100 };
        string lastTip = "";

        public SegmentBar(int height)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = height; BackColor = Theme.Page; Margin = new Padding(0, 3, 0, 3);
        }

        Rectangle BarRect { get { int pad = BandFrom >= 0 ? 4 : 0; return new Rectangle(1, pad, Math.Max(10, Width - 3), Height - pad * 2 - 1); } }

        float X(long bytes) { var r = BarRect; return Total <= 0 ? r.X : r.X + r.Width * (float)Math.Max(0, Math.Min(1, bytes / (double)Total)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = BarRect;
            int rad = Math.Min(4, r.Height / 2);
            using (var track = ToggleSwitch.Round(r, rad)) using (var b = new SolidBrush(ChartColors.Free)) g.FillPath(b, track);
            long at = 0;
            foreach (var p in Parts.Where(x => x.Bytes > 0))
            {
                float x0 = X(at), x1 = X(at + p.Bytes);
                at += p.Bytes;
                if (x1 - x0 < 1) continue;
                var seg = new Rectangle((int)Math.Round(x0), r.Y, Math.Max(1, (int)Math.Round(x1 - x0) - 2), r.Height);   // 2 px gap between parts
                using (var path = ToggleSwitch.Round(seg, Math.Min(rad, Math.Max(1, seg.Width / 2)))) using (var b = new SolidBrush(p.Color)) g.FillPath(b, path);
            }
            if (BandFrom >= 0 && BandTo > BandFrom)
            {
                float a = X(BandFrom), z = X(BandTo);
                using (var pen = new Pen(ChartColors.Band, 1.5f) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(pen, a, 1, Math.Max(2, z - a), Height - 3);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string t = TipAt(e.X);
            if (t != lastTip) { lastTip = t; tip.SetToolTip(this, t); }
        }

        string TipAt(int x)
        {
            long at = 0, used = Parts.Sum(p => Math.Max(0, p.Bytes));
            foreach (var p in Parts.Where(q => q.Bytes > 0))
            {
                if (x >= X(at) && x < X(at + p.Bytes)) return p.Name + ": " + Format(p.Bytes) + Share(p.Bytes);
                at += p.Bytes;
            }
            if (BandFrom >= 0 && x >= X(BandFrom) && x <= X(BandTo)) return BandName;
            return "Free: " + Format(Math.Max(0, Total - used)) + Share(Total - used);
        }

        string Share(long b) { return Total > 0 ? " (" + (100.0 * b / Total).ToString("0") + " %)" : ""; }

        protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Colour swatches with names; items wrap as whole units, never mid-word.</summary>
    public class Legend : FlowLayoutPanel
    {
        public Legend() { WrapContents = true; AutoSize = false; Margin = new Padding(0, 2, 0, 8); BackColor = Theme.Page; }

        public void Add(string name, Color color, bool outline)
        {
            var item = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 14, 2), BackColor = Theme.Page };
            var sw = new Panel { Size = new Size(12, 12), Margin = new Padding(0, 6, 5, 0), BackColor = color };
            if (outline) sw.Paint += (s, e) => { using (var p = new Pen(ChartColors.Band) { DashStyle = DashStyle.Dash }) e.Graphics.DrawRectangle(p, 0, 0, 11, 11); };
            item.Controls.Add(sw);
            item.Controls.Add(new Label { UseMnemonic = false, Text = name, Font = Theme.Small, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 3, 0, 0) });
            Controls.Add(item);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = GetPreferredSize(new Size(Math.Max(100, Width), 0)).Height;
            if (h > 0 && Math.Abs(h - Height) > 1) Height = h;
        }
    }
}
