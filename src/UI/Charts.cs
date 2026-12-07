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

    /// <summary>
    /// A slider with two thumbs that sets a range (e.g. free space to keep, from 0 to the drive's size). Drag a thumb, or
    /// click the track to move the nearer thumb there; arrow keys move the last-used thumb by one step, Page Up / Down by
    /// ten. <see cref="Changing"/> fires while moving, <see cref="Committed"/> once the mouse or key is released. The mouse
    /// wheel scrolls the page and never changes the range.
    /// </summary>
    public class RangeSlider : Control
    {
        public double Minimum, Maximum = 100, Step = 1;
        double low, high;
        int active;          // 0 = low thumb, 1 = high thumb
        bool dragging, moved;
        public event Action Changing, Committed;
        public Func<double, string> Format = v => v.ToString("0");
        const int Thumb = 18, Side = Thumb / 2 + 2, TrackY = 14;

        public RangeSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = 50; BackColor = Theme.Page; TabStop = true; Cursor = Cursors.Hand; Margin = new Padding(0, 2, 0, 6);
        }

        public double Low { get { return low; } }
        public double High { get { return high; } }
        public void SetRange(double lo, double hi)
        {
            lo = Snap(lo); hi = Snap(hi);
            if (hi < lo) { var t = lo; lo = hi; hi = t; }
            low = lo; high = hi; Invalidate();
        }

        double Snap(double v)
        {
            v = Math.Max(Minimum, Math.Min(Maximum, v));
            return Step > 0 ? Math.Min(Maximum, Minimum + Math.Round((v - Minimum) / Step) * Step) : v;
        }

        int Left0 { get { return Side; } }
        int Width0 { get { return Math.Max(10, Width - Side * 2); } }
        float X(double v) { return Maximum <= Minimum ? Left0 : Left0 + (float)((v - Minimum) / (Maximum - Minimum)) * Width0; }
        double V(int x) { return Minimum + (Maximum - Minimum) * Math.Max(0, Math.Min(1, (x - Left0) / (double)Width0)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(ChartColors.Free)) using (var p = ToggleSwitch.Round(new Rectangle(Left0, TrackY - 3, Width0, 6), 3)) g.FillPath(b, p);
            float a = X(low), z = X(high);
            using (var b = new SolidBrush(Theme.Accent)) using (var p = ToggleSwitch.Round(new Rectangle((int)a, TrackY - 3, Math.Max(6, (int)(z - a)), 6), 3)) g.FillPath(b, p);
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? a : z;
                var r = new RectangleF(x - Thumb / 2f, TrackY - Thumb / 2f, Thumb, Thumb);
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, r);
                using (var pen = new Pen(Theme.Accent, Focused && i == active ? 3f : 2f)) g.DrawEllipse(pen, r);
            }
            // the ends of the scale, in the text colours, inside the control so they never clip
            var lo = Format(Minimum); var hi = Format(Maximum);
            TextRenderer.DrawText(g, lo, Theme.Small, new Point(Left0 - Side + 2, TrackY + 12), Theme.Muted, TextFormatFlags.NoPrefix);
            var hs = TextRenderer.MeasureText(hi, Theme.Small);
            TextRenderer.DrawText(g, hi, Theme.Small, new Point(Width - hs.Width - 2, TrackY + 12), Theme.Muted, TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            float a = X(low), z = X(high);
            // the nearer thumb; when both sit on the same spot, the one that can move towards the click
            if (Math.Abs(a - z) < 1) active = e.X < a ? 0 : 1;
            else active = Math.Abs(e.X - a) <= Math.Abs(e.X - z) ? 0 : 1;
            dragging = true; moved = false;
            MoveTo(V(e.X));
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) MoveTo(V(e.X)); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false;
            if (moved) { moved = false; Fire(Committed); }
        }

        void MoveTo(double v)
        {
            v = Snap(v);
            if (active == 0) v = Math.Min(v, high); else v = Math.Max(v, low);
            if (active == 0 ? v == low : v == high) return;
            if (active == 0) low = v; else high = v;
            moved = true; Invalidate(); Fire(Changing);
        }

        static void Fire(Action a) { if (a != null) a(); }

        protected override bool IsInputKey(Keys k)
        {
            var key = k & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            double d = 0;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) d = -Step;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) d = Step;
            else if (e.KeyCode == Keys.PageDown) d = -Step * 10;
            else if (e.KeyCode == Keys.PageUp) d = Step * 10;
            else return;
            MoveTo((active == 0 ? low : high) + d);
            e.Handled = true;
        }

        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (moved) { moved = false; Fire(Committed); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
            for (var p = Parent; p != null; p = p.Parent)
            {
                var s = p as ScrollableControl;
                if (s != null && s.AutoScroll) { var at = s.AutoScrollPosition; s.AutoScrollPosition = new Point(-at.X, Math.Max(0, -at.Y - e.Delta)); return; }
            }
        }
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
