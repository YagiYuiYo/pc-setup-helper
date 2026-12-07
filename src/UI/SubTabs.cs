// Second-level horizontal tabs at the top of a page. Each tab's content is built the first time it is opened.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace KPSH
{
    public class SubTabs : Panel
    {
        readonly FlowLayoutPanel strip = new FlowLayoutPanel();
        readonly Panel host = new Panel();
        readonly List<Button> buttons = new List<Button>();
        readonly List<Func<Control>> builders = new List<Func<Control>>();
        readonly Dictionary<int, Control> built = new Dictionary<int, Control>();
        int current = -1;

        public SubTabs()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Page;
            strip.Dock = DockStyle.Top; strip.Height = 52; strip.BackColor = Theme.Page; strip.Padding = new Padding(24, 12, 24, 0); strip.WrapContents = false;
            strip.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, strip.Height - 1, strip.Width, strip.Height - 1); };
            host.Dock = DockStyle.Fill; host.BackColor = Theme.Page;
            Controls.Add(host); Controls.Add(strip);
        }

        public void Add(string title, Func<Control> build)
        {
            int index = buttons.Count;
            var b = new Button { UseMnemonic = false, Text = title, Font = Theme.Bold, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                                 Padding = new Padding(12, 4, 12, 4), Margin = new Padding(0, 0, 6, 0), Height = 36 };
            b.FlatAppearance.BorderSize = 0;
            b.Click += delegate { Select(index); };
            buttons.Add(b); builders.Add(build); strip.Controls.Add(b);
            if (current < 0) Select(0); else Style();
        }

        public void Select(int index)
        {
            Control c;
            if (!built.TryGetValue(index, out c))
            {
                try { c = builders[index](); }
                catch (Exception ex) { Log.Error("ui", "tab " + buttons[index].Text, ex); c = new Label { UseMnemonic = false, Text = "This tab failed to load: " + ex.Message, Padding = new Padding(30) }; }
                c.Dock = DockStyle.Fill; built[index] = c; host.Controls.Add(c);
            }
            foreach (Control x in host.Controls) x.Visible = x == c;
            current = index; Style();
        }

        void Style()
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                bool sel = i == current;
                buttons[i].BackColor = sel ? Theme.Accent : Theme.AccentLight;
                buttons[i].ForeColor = sel ? Color.White : Theme.Accent;
            }
        }
    }
}
