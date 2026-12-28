// The controls to choose a look: mode, colours, speed and brightness. Used for the lights and for each app.
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KPSH
{
    public class LookEditor
    {
        public static readonly string[] ModeNames = { "One colour", "Colour cycle", "Moving colours", "Rainbow" };
        static readonly string[] ModeHelp = {
            "All LEDs show this colour. Click the colour to change it.",
            "All LEDs have the same colour, which slowly changes through the whole rainbow.",
            "The LEDs blend from one of your colours to the next, and the pattern moves along the fan or strip. Click a colour to change it.",
            "All colours of the rainbow at once, moving along the fan or strip." };

        static void FillSwatches(FlowLayoutPanel box, LightLook look, Action changed)
        {
            box.SuspendLayout(); while (box.Controls.Count > 0) box.Controls[0].Dispose();
            int shown = look.Mode == LightMode.Single ? 1 : look.Colours.Count;
            for (int i = 0; i < shown; i++)
            {
                int at = i;
                var b = new Button { Size = new Size(64, 40), BackColor = look.Colours[i], FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 10, 0), AccessibleName = "Colour " + (i + 1) };
                b.FlatAppearance.BorderColor = Theme.Muted; b.FlatAppearance.MouseOverBackColor = look.Colours[i]; b.FlatAppearance.MouseDownBackColor = look.Colours[i];
                b.Click += delegate { Color c; if (Pick(look.Colours[at], out c)) { look.Colours[at] = c; changed(); } };
                box.Controls.Add(b);
            }
            if (look.Mode == LightMode.Moving)
            {
                if (look.Colours.Count < LightLook.MostColours) box.Controls.Add(PageBuilder.MakeButton("Add a colour", () => { Color c; if (Pick(look.Colours.Last(), out c)) { look.Colours.Add(c); changed(); } }));
                if (look.Colours.Count > 2) box.Controls.Add(PageBuilder.MakeButton("Remove the last colour", () => { look.Colours.RemoveAt(look.Colours.Count - 1); changed(); }));
            }
            box.ResumeLayout();
        }

        static bool Pick(Color now, out Color chosen)
        {
            using (var d = new ColorDialog { FullOpen = true, AnyColor = true, Color = now }) { bool ok = d.ShowDialog() == DialogResult.OK; chosen = d.Color; return ok; }
        }

        readonly ChoiceRow modes = new ChoiceRow(); readonly Label help; readonly FlowLayoutPanel swatches; readonly SliderRow speed, bright; LightLook look;

        /// <summary>Adds the controls to the page. changed: the look given to Show was changed.</summary>
        public LookEditor(PageBuilder p, Action changed)
        {
            modes.Set(ModeNames, 0); p.Panel.Controls.Add(modes);
            help = p.Note(ModeHelp[0]);
            swatches = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 4) }; p.Panel.Controls.Add(swatches);
            speed = new SliderRow("Speed", 1, 10, v => v == 1 ? "1 (slowest)" : v == 10 ? "10 (fastest)" : v.ToString()); p.Full(speed);
            bright = new SliderRow("Brightness", 5, 100, v => v + " %"); p.Full(bright);
            modes.Chosen += i =>
            {
                look.Mode = (LightMode)i; if (look.Mode == LightMode.Moving && look.Colours.Count == 1) look.Colours.Add(Color.FromArgb(0, 160, 255));
                changed(); Show(look);
            };
            speed.Changed += v => { look.Speed = v; changed(); };
            bright.Changed += v => { look.Brightness = v; changed(); };
            recoloured = l => App.OnUi(() => { changed(); if (l == look) Show(l); });   // later: the button that was clicked is replaced
        }
        readonly Action<LightLook> recoloured;

        /// <summary>Shows a look to change it in place; null hides the controls.</summary>
        public void Show(LightLook l)
        {
            look = l; modes.Visible = help.Visible = bright.Visible = l != null; speed.Visible = l != null && l.Moves; swatches.Visible = l != null && l.UsesColours;
            if (l == null) return;
            modes.Select((int)l.Mode); help.Text = ModeHelp[(int)l.Mode]; help.Height = PageBuilder.MeasureHeight(help.Text, Theme.Body, help.Width);
            speed.Set(l.Speed); bright.Set(l.Brightness); FillSwatches(swatches, l, () => recoloured(l));
        }
    }

    /// <summary>A row of buttons of which one is chosen.</summary>
    public class ChoiceRow : FlowLayoutPanel
    {
        public event Action<int> Chosen;
        public ChoiceRow() { AutoSize = true; WrapContents = true; Margin = new Padding(0, 4, 0, 4); }

        public void Set(string[] names, int chosen)
        {
            if (!Controls.Cast<Control>().Select(c => c.Text).SequenceEqual(names))
            {
                SuspendLayout(); while (Controls.Count > 0) Controls[0].Dispose();
                for (int i = 0; i < names.Length; i++) { int at = i; Controls.Add(PageBuilder.MakeButton(names[i], () => { Select(at); var h = Chosen; if (h != null) h(at); })); }
                ResumeLayout();
            }
            Select(chosen);
        }

        public void Select(int chosen)
        {
            for (int i = 0; i < Controls.Count; i++) { Controls[i].BackColor = i == chosen ? Theme.Accent : Theme.AccentLight; Controls[i].ForeColor = i == chosen ? Color.White : Theme.Accent; }
        }
    }

    /// <summary>A name, a slider and its value in words. The wheel scrolls the page and never changes the value.</summary>
    public class SliderRow : Panel
    {
        readonly Label value; readonly WheelPassTrackBar bar; readonly Func<int, string> words; bool quiet;
        public event Action<int> Changed;

        public SliderRow(string name, int min, int max, Func<int, string> words)
        {
            this.words = words; Height = 40; Margin = new Padding(0, 2, 0, 2);
            var l = new Label { UseMnemonic = false, Text = name, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 9) };
            bar = new WheelPassTrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, AutoSize = false, Height = 30, BackColor = Theme.Page, Location = new Point(110, 6), LargeChange = Math.Max(1, (max - min) / 10) };
            value = new Label { UseMnemonic = false, Font = Theme.Bold, ForeColor = Theme.Accent, AutoSize = true };
            Controls.AddRange(new Control[] { l, bar, value });
            bar.ValueChanged += delegate { Words(); if (!quiet) { var h = Changed; if (h != null) h(bar.Value); } };
            Resize += delegate { bar.Width = Math.Max(120, Math.Min(420, Width - 240)); value.Location = new Point(bar.Right + 14, 9); };
            Words();
        }

        void Words() { value.Text = words(bar.Value); }
        public void Set(int v) { quiet = true; bar.Value = v; quiet = false; Words(); }
    }

    /// <summary>A number box whose wheel scrolls the page and never changes the number.</summary>
    public class PageNumber : NumericUpDown
    {
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
            PageScroll.Wheel(this, e.Delta);
        }
    }
}
