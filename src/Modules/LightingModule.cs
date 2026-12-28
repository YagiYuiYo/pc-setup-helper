// Lighting: finds the light controllers in the tower with their driver and official software, and sets the lights (ASUS so far).
// Off: nothing is touched. On: ASUS's lighting service steps aside; off again or on exit, it gets the lights back.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KPSH
{
    public partial class LightingModule : ModuleBase
    {
        public override string Id { get { return "lighting"; } }
        public override string Title { get { return "Lighting"; } }
        public override string Summary { get { return "The lights inside your PC tower: fans, light strips and the motherboard. Choose their colours here, or find the maker's own software for them."; } }
        public override string Glyph { get { return "\uE82F"; } }

        const string All = "all";
        LightEngine engine; System.Windows.Forms.Timer save;
        readonly Dictionary<string, LightLook> looks = new Dictionary<string, LightLook>();
        bool same, lit;
        /// <summary>The list of lights, their names or the state changed. Raised on the window's thread.</summary>
        event Action ZonesChanged;

        protected override void OnInit()
        {
            same = Settings.GetBool("lighting.same", true); lit = Settings.GetBool("lighting.lit", true);
            engine = new LightEngine(new AuraOutput());
            engine.Changed += () => App.OnUi(() =>
            {
                string e = engine.Error;
                if (e != null) Log.Info(Id, "the lights cannot be reached: " + e);
                else Log.Info(Id, "lights taken: " + string.Join(", ", engine.Zones.Select(z => z.DefaultName + " (" + z.Leds + ")").ToArray()));
                foreach (var z in engine.Zones) { engine.SetPerItem(z.Key, PerItem(z)); Send(z); }
                Raise();
            });
            StartApps();
            save = new System.Windows.Forms.Timer { Interval = 400 };
            save.Tick += delegate { save.Stop(); SaveLooks(); };
        }

        void Raise() { var h = ZonesChanged; if (h != null) h(); App.RaiseStatusChanged(); }

        protected override void OnEnable()
        {
            if (!AuraOutput.Installed) { Raise(); return; }
            engine.SetOn(lit); engine.Start(); WatchApps();
            SystemEvents.PowerModeChanged += Woke;
            Raise();
        }

        protected override void OnDisable() { HandBack(400); }
        public override void Shutdown() { HandBack(8000); }   // after this the app is gone, so wait until it is done

        void HandBack(int waitMs)
        {
            SystemEvents.PowerModeChanged -= Woke; watch.Stop();
            if (engine.Running) Log.Info(Id, engine.Stop(waitMs) ? "lights handed back" : "lights are handed back when ASUS's software answers");
            else engine.Stop(waitMs);
            if (save.Enabled) { save.Stop(); SaveLooks(); }
            Raise();
        }

        void Woke(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) engine.Retake(); }   // ASUS's service sets its own effect after sleep

        public override string Status
        {
            get
            {
                if (!Enabled) return "Off - the lights stay with their own software";
                if (!AuraOutput.Installed) return "No lights this app can set; the page shows what was found";
                if (engine.Error != null) return "The lights cannot be reached; trying again";
                if (engine.Zones.Count == 0) return "Reaching the lights...";
                if (!lit) return "Lights off";
                if (shown != null) return "The look for " + shown.Name;
                return same ? LookEditor.ModeNames[(int)Look(All).Mode] : "On, set for each group of lights";
            }
        }

        // ---------- looks and names ----------
        LightLook Look(string key)
        {
            LightLook l;
            if (!looks.TryGetValue(key, out l))
            {
                string kept = Settings.Get("lighting.look." + key, null);
                looks[key] = l = kept == null && key != All ? Look(All).Copy() : LightLook.Parse(kept);   // a group starts like the rest
            }
            return l;
        }

        void Send(LightZone z) { engine.SetLook(z.Key, Look(same ? All : z.Key)); }
        void Changed() { if (preview != null) { preview = null; WatchApps(); } foreach (var z in engine.Zones) Send(z); save.Stop(); save.Start(); App.RaiseStatusChanged(); }
        void SaveLooks() { foreach (var l in looks) Settings.Set("lighting.look." + l.Key, l.Value.ToString()); Settings.Set("lighting.apps", AppLook.Write(apps)); }

        static string NameOf(LightZone z) { return Settings.Get("lighting.name." + z.Key, z.DefaultName); }
        static int PerItem(LightZone z) { return Math.Max(1, Math.Min(z.Leds, Settings.GetInt("lighting.leds." + z.Key, LightEngine.DefaultPerItem))); }

        // ---------- page ----------
        public override Control CreatePage()
        {
            var tabs = new SubTabs();
            tabs.Add("Control panel", () => ControlTab(() => tabs.Select(2)));
            tabs.Add("Apps", AppsTab);
            tabs.Add("Lights & software", SoftwareTab);
            return tabs;
        }

        Control ControlTab(Action showSoftware)
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            if (!AuraOutput.Installed)
            {
                p.Section("Not available on this PC");
                p.Note("The app can set the lights of ASUS motherboards, through ASUS's own lighting software (Armoury Crate), which is not installed here. The last tab shows the light controllers found in this PC and the official software for them.");
                p.Buttons("Show my lights and their software", showSoftware);
                return p.Panel;
            }
            var main = p.Toggle("Control the lights", "On: this app sets the lights and ASUS's lighting service steps aside. Off: ASUS gets them back with the effect chosen in Armoury Crate.", Enabled, v => Enabled = v);
            Action mainNow = () => App.OnUi(() => { if (!main.IsDisposed) main.SetSilently(Enabled); });
            App.StatusChanged += mainNow; main.Disposed += delegate { App.StatusChanged -= mainNow; };
            p.Live(() => !Enabled ? "Off. You can choose the colours now; they show when you switch it on."
                       : engine.Error != null ? "The lights cannot be reached: " + engine.Error + " Trying again every few seconds."
                       : engine.Zones.Count == 0 ? "Reaching the lights. ASUS's software takes a few seconds to list them." : "On: " + engine.Zones.Count + " groups of lights.",
                   () => !Enabled ? Theme.Muted : engine.Error != null ? Theme.Bad : Theme.Good);
            p.Toggle("Lights on", "Off makes the tower dark; your colours are kept.", lit, v => { lit = v; Settings.Set("lighting.lit", v); engine.SetOn(v); App.RaiseStatusChanged(); });

            // ----- look -----
            p.Section("Colours");
            string editing = All; ChoiceRow groups = null; Action show = null;
            p.Toggle("The same for all lights", "Off: choose the colours of each group of lights by itself.", same, v =>
            {
                same = v; Settings.Set("lighting.same", v); if (v) editing = All;
                show(); foreach (var z in engine.Zones) Send(z); App.RaiseStatusChanged();
            });
            groups = new ChoiceRow(); p.Panel.Controls.Add(groups);
            groups.Chosen += i => { var z = engine.Zones; if (i < z.Count) { editing = z[i].Key; show(); } };
            var editor = new LookEditor(p, Changed);
            show = () =>
            {
                var zones = engine.Zones; if (!same && !zones.Any(z => z.Key == editing)) editing = zones.Count > 0 ? zones[0].Key : All;
                groups.Visible = !same && zones.Count > 0; groups.Set(zones.Select(NameOf).ToArray(), Math.Max(0, zones.FindIndex(z => z.Key == editing)));
                editor.Show(Look(editing));
            };

            // ----- groups -----
            p.Section("Your groups of lights");
            var about = p.Note("Lights on the same connector always show the same. Name each group, and set how many LEDs one fan or strip has, so that moving colours go round it exactly once. " +
                               "To count them, raise the number slowly: that many LEDs light up in white for a few seconds. Stop when the last one comes on.");
            var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 8) }; p.Panel.Controls.Add(rows);
            Action fillRows = () =>
            {
                var zones = engine.Zones; var keys = zones.Count == 0 ? (Enabled ? "soon" : "off") : string.Join(",", zones.Select(z => z.Key).ToArray());
                if ((rows.Tag as string) == keys && rows.Controls.Count > 0) return;   // keep what is being typed
                rows.Tag = keys; while (rows.Controls.Count > 0) rows.Controls[0].Dispose();
                if (zones.Count == 0) { rows.Controls.Add(new Label { UseMnemonic = false, AutoSize = true, Font = Theme.Bold, ForeColor = Theme.Muted, Text = Enabled ? "They appear here in a few seconds." : "They appear here when you switch on 'Control the lights'." }); return; }
                foreach (var z in zones) rows.Controls.Add(GroupRow(z, () => show()));
            };
            show(); fillRows();
            Action update = () => { if (rows.IsDisposed) return; show(); fillRows(); };
            ZonesChanged += update; rows.Disposed += delegate { ZonesChanged -= update; };
            return p.Panel;
        }

        Control GroupRow(LightZone z, Action renamed)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 4) };
            var name = new TextBox { Font = Theme.Body, Width = 300, Text = NameOf(z), MaxLength = 40, Margin = new Padding(0, 3, 16, 0) };
            name.Leave += delegate
            {
                string t = name.Text.Trim(); if (t.Length == 0) name.Text = t = z.DefaultName;
                if (t == NameOf(z)) return;
                Settings.Set("lighting.name." + z.Key, t); renamed();
            };
            name.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; row.SelectNextControl(name, true, true, true, true); } };
            row.Controls.Add(name);
            if (z.Leds > 1)
            {
                var num = new PageNumber { Font = Theme.Body, Minimum = 1, Maximum = z.Leds, Value = PerItem(z), Width = 70, Margin = new Padding(0, 3, 6, 0) };
                num.ValueChanged += delegate { int n = (int)num.Value; Settings.Set("lighting.leds." + z.Key, n); engine.SetPerItem(z.Key, n); engine.ShowCount(z.Key, n); };
                row.Controls.Add(num);
                row.Controls.Add(new Label { UseMnemonic = false, AutoSize = true, Font = Theme.Body, ForeColor = Theme.Text, Text = "LEDs in one fan or strip", Margin = new Padding(0, 6, 0, 0) });
            }
            return row;
        }

        // ---------- what is in this PC ----------
        List<LightController> found; string board = ""; bool looking;

        Control SoftwareTab()
        {
            var p = new PageBuilder();
            p.Header("Lights & software", "The light controllers in this PC, their driver and the maker's official software. Looking changes nothing, and nothing is installed without your yes.");
            var state = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6), Text = "Looking..." }; p.Panel.Controls.Add(state);
            var lv = p.Table(new[] { "Light controller", "Maker", "Driver", "This app", "Official software" }, new[] { 200, 90, 170, 120, 180 }, 120, 0); lv.AllRows = true; lv.MultiSelect = false;
            var action = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            Action fill = () =>
            {
                lv.BeginUpdate(); lv.Items.Clear();
                foreach (var c in found)
                {
                    string here = c.Maker != "ASUS" ? "Not yet" : AuraOutput.Installed ? "Supported" : "Needs Armoury Crate";
                    lv.Items.Add(new ListViewItem(new[] { c.Name, c.Maker, c.DriverText, here, c.SoftwareText }) { Tag = c, ForeColor = c.Error != 0 ? Theme.Bad : c.App != null && !c.AppInstalled ? Theme.Accent : Theme.Text });
                }
                lv.EndUpdate(); lv.Visible = found.Count > 0; if (found.Count == 1) lv.Items[0].Selected = true;
                state.Text = (found.Count == 0 ? "No light controller found" : found.Count == 1 ? "1 light controller found" : found.Count + " light controllers found") + (board.Length > 0 ? ".  Motherboard: " + board : "."); state.ForeColor = found.Count > 0 ? Theme.Good : Theme.Text;
            };
            Action look = () =>
            {
                if (looking) return; looking = true; state.Text = "Looking..."; state.ForeColor = Theme.Text;
                new Thread(() =>
                {
                    List<LightController> now = null; string b = "", problem = "";
                    try { now = LightScan.Read(out b); } catch (Exception ex) { Log.Error(Id, "scan", ex); problem = ex.Message; }
                    App.OnUi(() =>
                    {
                        looking = false; if (state.IsDisposed) return;
                        if (now == null) { state.Text = "Windows did not answer: " + problem; state.ForeColor = Theme.Bad; return; }
                        found = now; board = b; fill();
                        Log.Info(Id, "scan: " + (now.Count == 0 ? "no light controller" : string.Join(", ", now.Select(c => c.Name + " " + c.VidPid).ToArray())));
                    });
                }) { IsBackground = true }.Start();
            };
            p.Buttons("Look again", look, "Install the official software", (Action)(() =>
            {
                if (lv.SelectedItems.Count == 0) { action.Text = "Select a light controller in the list first."; return; }
                var c = (LightController)lv.SelectedItems[0].Tag;
                if (c.App == null) { action.Text = "The maker of this controller is not known, so neither is its software."; return; }
                if (c.AppInstalled) { action.Text = c.App.Name + " is already installed."; return; }
                if (c.App.WingetId == null) { action.Text = c.App.Name + " can only be downloaded from " + c.Site + ", on the support page of your product."; return; }
                App.Get<DevicesModule>().OfferInstall(new DeviceInfo { Name = c.Name, App = c.App }, action);
            }));
            p.Panel.Controls.Add(action);
            p.Note("Purple = official software is available and not installed. Red = Windows reports a problem with the driver. Light controllers need no driver of their own: Windows brings it.");
            p.Section("Not every light can be found");
            p.Note("Memory modules, graphics cards and some older motherboards have lights that only a low-level driver can see, and this app does not install one. The maker's software finds them. " +
                   "Fans and strips with their own remote or button on the case are not connected to the PC at all.");
            look();
            return p.Panel;
        }
    }
}
