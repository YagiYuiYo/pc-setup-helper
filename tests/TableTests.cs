// Tables on a page: the wheel scrolls the page, and tables that do not fit get bars. Uses real windows, placed off the screen.
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KPSH.Tests
{
    public static class TableTests
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        static void Wheel(Control c, int delta) { SendMessage(c.Handle, PageScroll.WM_MOUSEWHEEL, (IntPtr)(delta << 16), IntPtr.Zero); Application.DoEvents(); }

        class QuietForm : Form { protected override bool ShowWithoutActivation { get { return true; } } }

        // Windows need a thread of their own kind (STA).
        static void OnPage(int width, Action<PageBuilder, Form> test)
        {
            Application.EnableVisualStyles();   // as in the app: without it a table shows no group headings
            Exception failed = null;
            var t = new Thread(() =>
            {
                try
                {
                    using (var f = new QuietForm { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ClientSize = new Size(width, 600), ShowInTaskbar = false })
                    {
                        var p = new PageBuilder(); f.Controls.Add(p.Panel);
                        f.Show(); Application.DoEvents();
                        test(p, f);
                    }
                }
                catch (Exception ex) { failed = ex; }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            if (failed != null) throw new Exception(failed.Message, failed);
        }

        static PageTable Fill(PageTable t, int rows, string last)
        {
            for (int i = 0; i < rows; i++) t.Items.Add(new ListViewItem(new[] { "Row " + i, "12 GB", last }));
            Application.DoEvents(); return t;
        }

        static readonly string[] Cols = { "Name", "Size", "Folder" };
        static readonly string LongPath = @"D:\" + string.Join(@"\", Enumerable.Repeat("a long folder name", 12).ToArray());

        public static void TestWheelOverATable()
        {
            OnPage(900, (p, f) =>
            {
                var longOne = Fill(p.Table(Cols, new[] { 200, 80, 300 }, 200), 100, "x");
                var shortOne = Fill(p.Table(Cols, new[] { 200, 80, 300 }, 200), 3, "x");
                var list = new PageList { Height = 100 }; for (int i = 0; i < 50; i++) list.Items.Add("line " + i); p.Full(list);
                for (int i = 0; i < 10; i++) p.Full(new Panel { Height = 200 });
                Application.DoEvents();
                int at = 0;
                foreach (Control c in new Control[] { longOne, shortOne, list })
                {
                    Wheel(c, -120);
                    Assert.True(-p.Panel.AutoScrollPosition.Y > at, "the page moves down with the pointer over " + c.GetType().Name);
                    at = -p.Panel.AutoScrollPosition.Y;
                }
                Assert.True(longOne.TopItem.Index == 0 && list.TopIndex == 0, "the table and the list stay where they are");
                Wheel(longOne, 120); Assert.True(-p.Panel.AutoScrollPosition.Y < at, "and back up");
            });
        }

        public static void TestWheelWithoutAPage()
        {
            OnPage(900, (p, f) =>
            {
                var t = new PageTable(Cols, new[] { 100, 80, 200 }, 200, 2); f.Controls.Add(t); t.BringToFront();
                Fill(t, 100, "x"); Wheel(t, -120);
                Assert.True(t.TopItem.Index > 0, "a table that is not on a page scrolls itself");
            });
        }

        public static void TestBarsOnlyWhenNeeded()
        {
            OnPage(900, (p, f) =>
            {
                var small = Fill(p.Table(Cols, new[] { 200, 80, 300 }, 200), 3, "x");
                Assert.True(!small.SideBar && !small.BottomBar, "a table that fits has no bars");
                var tall = Fill(p.Table(Cols, new[] { 200, 80, 300 }, 200), 100, "x");
                Assert.True(tall.SideBar && !tall.BottomBar, "a long table has a bar at the side only");
                var wide = Fill(p.Table(Cols, new[] { 200, 80, 300 }, 200), 3, LongPath);
                Assert.True(wide.BottomBar && !wide.SideBar, "a wide table has a bar at the bottom only");
                Assert.True(wide.Columns[2].Width >= TextRenderer.MeasureText(LongPath, wide.Font).Width, "and its long text is not cut");
                Assert.True(wide.Height > 200, "the bar gets its own room");
                wide.Items.Clear(); Fill(wide, 3, "x");
                Assert.True(!wide.BottomBar && wide.Height == 200, "the bar goes when the long text goes");
            });
        }

        public static void TestNarrowWindow()
        {
            OnPage(1000, (p, f) =>
            {
                var t = Fill(p.Table(Cols, new[] { 300, 200, 300 }, 200), 3, "a folder");
                Assert.True(!t.BottomBar, "fits at first");
                f.ClientSize = new Size(620, 600); Application.DoEvents();
                Assert.True(!t.BottomBar, "columns give up spare room before a bar appears");
                Assert.Equal(t.ClientSize.Width, t.Columns.Cast<ColumnHeader>().Sum(c => c.Width), "the columns fill the table");
            });
        }

        public static void TestAllRowsShown()
        {
            OnPage(900, (p, f) =>
            {
                foreach (string text in new[] { "x", LongPath })
                {
                    var t = p.Table(Cols, new[] { 200, 80, 300 }, 60); t.AllRows = true; t.ShowGroups = true;
                    int sizes = 0; t.SizeChanged += delegate { sizes++; };
                    for (int g = 0; g < 3; g++)
                    {
                        var group = new ListViewGroup("Group " + g); t.Groups.Add(group);
                        for (int i = 0; i < 6; i++) t.Items.Add(new ListViewItem(new[] { "Row", "1", text }, group));
                    }
                    Application.DoEvents();
                    Assert.True(sizes <= 10, "fitted once, not again for every row: " + sizes);
                    t.Refresh(); Application.DoEvents();
                    Assert.True(!t.SideBar, "every row is in view; height " + t.Height + ", last row ends at " + t.Items.Cast<ListViewItem>().Max(i => i.Bounds.Bottom));
                    Assert.True(t.Items[0].Bounds.Top > 40, "with group headings");
                    Assert.True(t.ClientSize.Height >= t.Items.Cast<ListViewItem>().Max(i => i.Bounds.Bottom), "down to the last one");
                    Assert.Equal(text == LongPath, t.BottomBar, "bottom bar");
                }
            });
        }
    }
}
