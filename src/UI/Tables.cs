// Tables and lists on a page. The mouse wheel always scrolls the page, also with the pointer over a table.
// A table that is too long or too wide shows a bar at its side or bottom, to drag with the mouse.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KPSH
{
    public static class PageScroll
    {
        public const int WM_MOUSEWHEEL = 0x020A;

        /// <summary>Scrolls the page around a control. False when there is none (a table in a dialog keeps the wheel).</summary>
        public static bool Wheel(Control c, int delta)
        {
            for (var p = c.Parent; p != null; p = p.Parent)
            {
                var s = p as ScrollableControl;
                if (s != null && s.AutoScroll) { var at = s.AutoScrollPosition; s.AutoScrollPosition = new Point(-at.X, Math.Max(0, -at.Y - delta)); return true; }
            }
            return false;
        }

        /// <summary>True when the message was a turn of the wheel and the page took it.</summary>
        public static bool Take(Control c, ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL || !Wheel(c, (short)(m.WParam.ToInt64() >> 16))) return false;
            m.Result = IntPtr.Zero; return true;
        }
    }

    /// <summary>Gives the wheel of a control that has no class of its own here (the scroll bar inside a grid) to the page.</summary>
    public class WheelToPage : NativeWindow
    {
        readonly Control c;
        public WheelToPage(Control c) { this.c = c; if (c.IsHandleCreated) AssignHandle(c.Handle); c.HandleCreated += delegate { AssignHandle(c.Handle); }; c.HandleDestroyed += delegate { ReleaseHandle(); }; }
        protected override void WndProc(ref Message m) { if (!PageScroll.Take(c, ref m)) base.WndProc(ref m); }
    }

    /// <summary>A list of lines whose wheel scrolls the page; long lines get a bar at the bottom.</summary>
    public class PageList : ListBox
    {
        public PageList() { Font = Theme.Body; BorderStyle = BorderStyle.FixedSingle; HorizontalScrollbar = true; }
        protected override void WndProc(ref Message m) { if (!PageScroll.Take(this, ref m)) base.WndProc(ref m); }
    }

    /// <summary>A read-only table. Every column is as wide as its longest text, and one column takes the space that is left.</summary>
    public class PageTable : ListView
    {
        const int GWL_STYLE = -16, WS_HSCROLL = 0x00100000, WS_VSCROLL = 0x00200000;
        const int LVM_DELETEITEM = 0x1008, LVM_DELETEALLITEMS = 0x1009, LVM_SETITEMW = 0x104C, LVM_INSERTITEMW = 0x104D, LVM_SETITEMTEXTW = 0x1074;
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);

        [StructLayout(LayoutKind.Sequential)] struct SCROLLINFO { public int cbSize, fMask, nMin, nMax; public uint nPage; public int nPos, nTrackPos; }
        [DllImport("user32.dll")] static extern bool GetScrollInfo(IntPtr h, int bar, ref SCROLLINFO si);

        readonly int[] given; readonly int stretch, height;
        int[] natural;   // the longest text per column; null = measure again
        int fittedWidth, strip;
        bool queued, fitting, widthsByHand, allRows;

        public PageTable(string[] columns, int[] widths, int height, int stretch)
        {
            given = widths; this.stretch = stretch; this.height = height;
            View = View.Details; FullRowSelect = true; HeaderStyle = ColumnHeaderStyle.Nonclickable; Font = Theme.Body; Height = height;
            BorderStyle = BorderStyle.FixedSingle; Margin = new Padding(0, 4, 0, 8); ShowItemToolTips = true;
            for (int i = 0; i < columns.Length; i++) Columns.Add(columns[i], widths[i]);
        }

        /// <summary>For short tables: as tall as their rows, so there is never a bar at the side.</summary>
        public bool AllRows { get { return allRows; } set { allRows = value; Queue(); } }

        public bool SideBar { get { return HasStyle(WS_VSCROLL); } }
        public bool BottomBar { get { return HasStyle(WS_HSCROLL); } }
        bool HasStyle(int bit) { return IsHandleCreated && (GetWindowLong(Handle, GWL_STYLE) & bit) != 0; }

        protected override void WndProc(ref Message m)
        {
            if (PageScroll.Take(this, ref m)) return;
            base.WndProc(ref m);
            if (m.Msg == LVM_INSERTITEMW || m.Msg == LVM_DELETEITEM || m.Msg == LVM_DELETEALLITEMS || m.Msg == LVM_SETITEMW || m.Msg == LVM_SETITEMTEXTW) { natural = null; strip = 0; Queue(); }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); queued = false; natural = null; Queue(); }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (fitting) return;
            if (fittedWidth > 0 && Width != fittedWidth) Fit(); else Queue();   // a bar that comes or goes while rows arrive also counts as a resize: wait for the last row
        }

        protected override void OnColumnWidthChanged(ColumnWidthChangedEventArgs e)
        {
            base.OnColumnWidthChanged(e);
            if (!fitting && MouseButtons == MouseButtons.Left) { widthsByHand = true; Queue(); }   // a dragged column edge stays where it was put
        }

        // Rows arrive one by one: the table is fitted once, after the last of them.
        void Queue()
        {
            if (queued || !IsHandleCreated) return;
            queued = true;
            BeginInvoke((Action)(() => { queued = false; if (!IsDisposed) Fit(); }));
        }

        void Fit()
        {
            if (fitting || !IsHandleCreated || Columns.Count == 0 || ClientSize.Width <= 0) return;
            fitting = true; fittedWidth = Width;
            try { FitWidths(); FitHeight(); FitWidths(); FitHeight(); }   // a bar that appears or goes takes or gives room
            finally { fitting = false; }
        }

        void FitWidths()
        {
            if (widthsByHand) return;
            if (natural == null) Measure();
            int room = ClientSize.Width, sum = 0;
            var w = new int[Columns.Count];
            for (int i = 0; i < w.Length; i++) sum += w[i] = i == stretch ? natural[i] : Math.Max(given[i], natural[i]);
            if (sum > room) { sum = 0; for (int i = 0; i < w.Length; i++) sum += w[i] = natural[i]; }   // give up spare room before showing a bar
            if (sum < room) w[stretch] += room - sum;
            for (int i = 0; i < w.Length; i++) if (Columns[i].Width != w[i]) Columns[i].Width = w[i];
        }

        void Measure()
        {
            natural = new int[Columns.Count];
            for (int i = 0; i < natural.Length; i++) natural[i] = TextRenderer.MeasureText(Columns[i].Text, Font).Width + 14;
            foreach (ListViewItem it in Items)
                for (int i = 0; i < natural.Length && i < it.SubItems.Count; i++)
                    natural[i] = Math.Max(natural[i], TextRenderer.MeasureText(it.SubItems[i].Text, it.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 10);
        }

        void FitHeight()
        {
            if (!allRows || Items.Count == 0) { SetHeight(height + (BottomBar ? SystemInformation.HorizontalScrollBarHeight : 0)); return; }
            // Measured in one go: growing step by step is slow, as Windows updates the bar's state late in a table with groups.
            if (SideBar) EnsureVisible(0);
            int end = 0; foreach (ListViewItem it in Items) end = Math.Max(end, it.Bounds.Bottom);
            SetHeight(end + Height - ClientSize.Height + 2 + strip);
            // A group ends with an empty strip that no row knows about: Windows says how much is still out of view (in pixels, for groups).
            // Asked once and remembered: the answer is out of date right after a change, and fitting again must change nothing.
            if (strip == 0 && SideBar && ShowGroups && Groups.Count > 0)
            {
                var si = new SCROLLINFO { cbSize = 28, fMask = 3 };
                if (GetScrollInfo(Handle, 1, ref si) && si.nPage > 0 && si.nMax >= si.nPage) { strip = Math.Min(60, si.nMax + 1 - (int)si.nPage); Height += strip; }
            }
        }

        void SetHeight(int h) { if (Height != h) Height = h; }
    }
}
