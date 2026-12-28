// Lighting, tab "Apps": while a chosen app is in front, all lights show its look.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KPSH
{
    public partial class LightingModule
    {
        const int PreviewMs = 6000;
        List<AppLook> apps; Timer watch; readonly SteadyApp front = new SteadyApp(); readonly Stopwatch clock = Stopwatch.StartNew();
        AppLook shown, preview; long previewUntil;   // the app whose look is on the lights now; the one being edited

        void StartApps()
        {
            apps = AppLook.Read(Settings.Get("lighting.apps", ""));
            watch = new Timer { Interval = 250 }; watch.Tick += delegate { Follow(); };
        }

        /// <summary>Looks at the app in front only while that can make a difference.</summary>
        void WatchApps()
        {
            if (Enabled && AuraOutput.Installed && (preview != null || apps.Any(a => a.On))) { if (!watch.Enabled) { front.Forget(); watch.Start(); } }
            else watch.Stop();
            Follow();
        }

        void Follow()
        {
            if (preview != null && clock.ElapsedMilliseconds >= previewUntil) { preview = null; if (!apps.Any(a => a.On)) watch.Stop(); }
            var now = preview;
            if (now == null && watch.Enabled) { now = AppLook.Find(apps, front.Feed(FrontApp.Exe(), clock.ElapsedMilliseconds) ?? ""); if (now != null && !now.On) now = null; }
            if (now == shown) return;
            shown = now; engine.SetOverride(now == null ? null : now.Look); App.RaiseStatusChanged();
        }

        void AppsChanged(AppLook edited)
        {
            save.Stop(); save.Start();
            if (edited != null && Enabled) { preview = edited; previewUntil = clock.ElapsedMilliseconds + PreviewMs; } else preview = null;
            shown = null; engine.SetOverride(null); WatchApps();
        }

        Control AppsTab()
        {
            var p = new PageBuilder();
            p.Header("Colours for apps", "While one of these apps is in front, all lights show its look. When you switch to something else, your normal colours come back.");
            if (!AuraOutput.Installed) { p.Note("Not available on this PC: the app can set the lights of ASUS motherboards only, through ASUS's own software (Armoury Crate)."); return p.Panel; }
            p.Live(() => apps.Count == 0 ? "No apps yet: the lights always show your normal colours."
                       : !Enabled ? "Waiting: 'Control the lights' is off on the Control panel tab."
                       : !lit ? "Waiting: 'Lights on' is off on the Control panel tab, so the tower stays dark."
                       : shown != null && shown == preview ? "The lights show the look for " + shown.Name + " for a few seconds."
                       : !apps.Any(a => a.On) ? "Paused: every app in the list is switched off."
                       : "On for " + apps.Count(a => a.On) + " of " + apps.Count + (apps.Count == 1 ? " app." : " apps."),
                   () => !apps.Any(a => a.On) && preview == null ? Theme.Muted : !Enabled || !lit ? Theme.Warn : Theme.Good);
            AppLook chosen = null; Action fill = null; Button addOpen = null;
            Action<string, string> add = (exe, name) =>
            {
                chosen = AppLook.Find(apps, exe);
                if (chosen == null)
                {
                    chosen = new AppLook { Exe = exe, Name = name, Look = new LightLook { Colours = new List<Color> { NewColours[apps.Count % NewColours.Length] }, Brightness = Look(All).Brightness } };
                    apps.Add(chosen); AppsChanged(chosen);
                }
                fill();
            };
            var bar = p.Buttons("Add an open app", (Action)(() => OpenAppsMenu(add).Show(addOpen, new Point(0, addOpen.Height))), "Choose a program file", (Action)(() =>
            {
                using (var d = new OpenFileDialog { Title = "Choose the app's program file", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true })
                    if (d.ShowDialog() == DialogResult.OK) add(Path.GetFileName(d.FileName), FrontApp.NameOf(d.FileName));
            }));
            addOpen = (Button)bar.Controls[0];

            p.Section("Your apps");
            var none = p.Note("Open the app you want a colour for, then choose 'Add an open app'.");
            var list = new Panel { Margin = new Padding(0), Height = 0 }; p.Full(list);
            Action stack = () => { int y = 0; foreach (Control c in list.Controls) { c.SetBounds(0, y, list.Width, c.Height); y += c.Height + 8; } list.Height = y; };
            list.Resize += delegate { stack(); };
            var title = new Label { UseMnemonic = false, Font = Theme.H2, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 16, 0, 6) }; p.Panel.Controls.Add(title);
            Action describe = null;
            var editor = new LookEditor(p, () => { AppsChanged(chosen); describe(); });
            fill = () =>
            {
                describe = () => { };
                while (list.Controls.Count > 0) list.Controls[0].Dispose();
                foreach (var a in apps)
                {
                    var app = a;
                    var card = AppCard(app, app == chosen, () => { chosen = chosen == app ? null : app; if (chosen != null) AppsChanged(app); App.OnUi(fill); },
                                       () => { apps.Remove(app); if (chosen == app) chosen = null; AppsChanged(null); App.OnUi(fill); });
                    describe += card.Value; list.Controls.Add(card.Key);
                }
                stack(); none.Visible = apps.Count == 0;
                title.Visible = chosen != null; title.Text = chosen == null ? "" : "Look for " + chosen.Name; editor.Show(chosen == null ? null : chosen.Look);
            };
            fill();
            return p.Panel;
        }

        static readonly Color[] NewColours = { Color.FromArgb(0, 200, 80), Color.FromArgb(255, 60, 0), Color.FromArgb(0, 120, 255), Color.FromArgb(255, 0, 120), Color.FromArgb(255, 160, 0) };

        static string InWords(LightLook l)
        {
            return LookEditor.ModeNames[(int)l.Mode] + (l.Moves ? ", speed " + l.Speed : "") + ", brightness " + l.Brightness + " %";
        }

        /// <summary>One app in the list, and what to call when its look was changed.</summary>
        KeyValuePair<Control, Action> AppCard(AppLook app, bool open, Action edit, Action remove)
        {
            var card = new Panel { Height = 58, BackColor = open ? Theme.AccentLight : Theme.Card };
            card.Paint += (s, e) => { using (var pen = new Pen(open ? Theme.Accent : Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1); };
            var sw = new ToggleSwitch { Location = new Point(14, 17), AccessibleName = app.Name }; sw.SetSilently(app.On);
            sw.CheckedChanged += delegate { app.On = sw.Checked; AppsChanged(null); };
            var name = new Label { UseMnemonic = false, Text = app.Name, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = true, Location = new Point(74, 9) };
            var look = new Label { UseMnemonic = false, Text = InWords(app.Look), Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Location = new Point(74, 31) };
            var b1 = PageBuilder.MakeButton(open ? "Done" : "Change look", edit); var b2 = PageBuilder.MakeButton("Remove", remove);
            card.Controls.AddRange(new Control[] { sw, name, look, b1, b2 });
            Action place = () => { b2.Location = new Point(card.Width - b2.Width - 12, (card.Height - b2.Height) / 2); b1.Location = new Point(b2.Left - b1.Width - 8, b2.Top); };
            card.Resize += delegate { place(); }; b1.SizeChanged += delegate { place(); }; b2.SizeChanged += delegate { place(); };
            return new KeyValuePair<Control, Action>(card, () => look.Text = InWords(app.Look));
        }

        ContextMenuStrip OpenAppsMenu(Action<string, string> add)
        {
            var menu = new ContextMenuStrip { Font = Theme.Body, ShowImageMargin = false };
            foreach (var o in FrontApp.Open().Where(o => AppLook.Find(apps, o.Exe) == null))
            {
                var app = o; menu.Items.Add(app.Name.Replace("&", "&&") + "   (" + app.Exe.Replace("&", "&&") + ")", null, delegate { add(app.Exe, app.Name); });
            }
            if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("No other app is open") { Enabled = false });
            menu.Closed += delegate { App.OnUi(() => menu.Dispose()); };
            return menu;
        }
    }
}
