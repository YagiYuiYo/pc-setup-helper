// Camera image controls: scans every standard UVC control a webcam can report (exposure, gain, white balance,
// brightness ... aperture, zoom) and reads or writes them through DirectShow. Like FocusCamera it connects only
// for the instant it reads or writes, so video apps can keep using the camera.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;

namespace KPSH
{
    /// <summary>One camera control: what it is, and what the last scan found.</summary>
    public class CamProp
    {
        public string Key, Name, Help, Group;
        public bool Amp;          // true: IAMVideoProcAmp, false: IAMCameraControl
        public int Id;            // property id; -1 = not part of the UVC standard at all
        public Func<int, string> Fmt;
        public string WhyMissing; // reason shown when the camera does not have it

        // filled by a scan / read
        public bool Supported, Adjustable, CanAuto;
        public int Min, Max, Step, Default, Value;
        public bool Auto;
        public string Why;

        public string Show(int v) { return Fmt != null ? Fmt(v) : v.ToString(); }

        public CamProp Copy() { return (CamProp)MemberwiseClone(); }
    }

    public static class CamProps
    {
        const string NoControl = "The camera does not report this control.";

        public static string Exposure(int v)
        {
            // UVC/DirectShow exposure is log2 seconds: -6 = 1/64 s
            if (v < 0) return "1/" + (1 << Math.Min(30, -v)) + " s";
            return (1 << Math.Min(30, v)) + " s";
        }

        static CamProp C(string key, string name, string group, bool amp, int id, string help, Func<int, string> fmt, string why)
        {
            return new CamProp { Key = key, Name = name, Group = group, Amp = amp, Id = id, Help = help, Fmt = fmt, WhyMissing = why ?? NoControl };
        }

        /// <summary>Every control the app knows, in display order. Fresh copies each call.</summary>
        public static List<CamProp> All()
        {
            return new List<CamProp> {
                C("exposure", "Exposure (shutter time)", "Exposure", false, 4,
                  "How long each frame collects light. Longer = brighter but more motion blur; slower than 1/32 s lowers the frame rate.", Exposure, null),
                C("gain", "Gain (ISO)", "Exposure", true, 9,
                  "Webcam equivalent of ISO: amplifies the signal. Higher = brighter but grainier. Raise it after exposure is as long as you accept.", null, null),
                C("brightness", "Brightness", "Exposure", true, 0, "Lifts or lowers the whole image after capture.", null, null),
                C("backlight", "Backlight compensation", "Exposure", true, 8, "Brightens a face in front of a bright window or lamp.", null, null),
                C("aeprio", "Exposure priority", "Exposure", false, 19,
                  "Lets auto exposure lower the frame rate in dim light to get a brighter image.", null, null),
                C("powerline", "Anti-flicker (power-line frequency)", "Exposure", true, 13,
                  "Matches the camera to the mains frequency so lights do not flicker or band (50 Hz in China and Europe).",
                  v => v == 0 ? "Off" : v == 1 ? "50 Hz" : v == 2 ? "60 Hz" : v == 3 ? "Auto" : v.ToString(), null),
                C("metering", "Metering mode", "Exposure", false, -1, "",
                  null, "Not in the webcam (UVC) standard: the camera meters internally."),
                C("iris", "Aperture (iris)", "Lens", false, 5, "", null, "Fixed-aperture lens: the camera has no iris to adjust."),
                C("whitebalance", "White balance", "Colour", true, 7,
                  "Colour temperature of the light. Lower = for warm (yellow) light, higher = for daylight or cool LEDs.", v => v + " K", null),
                C("saturation", "Saturation", "Colour", true, 3, "Colour strength. 0 = black and white.", null, null),
                C("hue", "Hue", "Colour", true, 2, "Shifts all colours around the colour wheel.", null, null),
                C("contrast", "Contrast", "Colour", true, 1, "Difference between dark and light areas.", null, null),
                C("gamma", "Gamma", "Colour", true, 5, "Brightness of the mid-tones without clipping blacks or whites.", null, null),
                C("colorenable", "Colour on / off", "Colour", true, 6, "Switches between colour and black-and-white.", null, null),
                C("sharpness", "Sharpness", "Detail", true, 4, "Edge sharpening. High values add halos and noise.", null, null),
                C("focus", "Focus", "Lens", false, 6, "Lens position. Adjust it on the Focus tab.", null, null),
                C("zoom", "Zoom", "Lens", false, 3, "Optical or digital zoom.", null, null),
                C("pan", "Pan", "Lens", false, 0, "Turns the view left or right.", null, null),
                C("tilt", "Tilt", "Lens", false, 1, "Turns the view up or down.", null, null),
                C("roll", "Roll", "Lens", false, 2, "Rotates the image.", null, null),
                C("privacy", "Privacy shutter", "Lens", false, 8, "Built-in shutter that blocks the lens.", null, null)
            };
        }
    }

    /// <summary>Reads and writes UVC controls of the preferred camera (name contains Match, else the first camera).</summary>
    public class UvcCamera
    {
        const int AUTO = 1, MANUAL = 2;
        public string Match = "UGREEN";
        public string Name = "";
        object filter; Native.IAMCameraControl cc; Native.IAMVideoProcAmp va;

        bool Open()
        {
            Close();
            IEnumMoniker em = null;
            try
            {
                var devEnum = (Native.ICreateDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11d0-BD3B-00A0C911CE86")));
                Guid cat = new Guid("860BB310-5D01-11d0-BD3B-00A0C911CE86");
                if (devEnum.CreateClassEnumerator(ref cat, out em, 0) != 0 || em == null) return false;
                var m = new IMoniker[1]; object fallback = null; string fallbackName = null;
                while (em.Next(1, m, IntPtr.Zero) == 0)
                {
                    string name = "";
                    try
                    {
                        object bagObj; Guid bagId = typeof(Native.IPropertyBag).GUID;
                        m[0].BindToStorage(null, null, ref bagId, out bagObj);
                        object n; ((Native.IPropertyBag)bagObj).Read("FriendlyName", out n, IntPtr.Zero);
                        name = (n as string) ?? ""; Marshal.ReleaseComObject(bagObj);
                    }
                    catch { }
                    object f = null; Guid fid = new Guid("56a86895-0ad4-11ce-b03a-0020af0ba770");
                    try { m[0].BindToObject(null, null, ref fid, out f); } catch { f = null; }
                    Marshal.ReleaseComObject(m[0]);
                    if (f == null) continue;
                    if (!(f is Native.IAMCameraControl) && !(f is Native.IAMVideoProcAmp)) { Marshal.ReleaseComObject(f); continue; }
                    if (name.IndexOf(Match, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (fallback != null) Marshal.ReleaseComObject(fallback);
                        Bind(f, name); return true;
                    }
                    if (fallback == null) { fallback = f; fallbackName = name; } else Marshal.ReleaseComObject(f);
                }
                if (fallback != null) { Bind(fallback, fallbackName); return true; }
                return false;
            }
            catch { Close(); return false; }
            finally { if (em != null) Marshal.ReleaseComObject(em); }
        }

        void Bind(object f, string name) { filter = f; cc = f as Native.IAMCameraControl; va = f as Native.IAMVideoProcAmp; Name = name ?? ""; }

        void Close()
        {
            if (filter != null) { try { Marshal.ReleaseComObject(filter); } catch { } }
            filter = null; cc = null; va = null;
        }

        int Range(CamProp p, out int min, out int max, out int step, out int def, out int caps)
        {
            min = max = step = def = caps = 0;
            if (p.Id < 0) return -1;
            if (p.Amp) return va == null ? -1 : va.GetRange(p.Id, out min, out max, out step, out def, out caps);
            return cc == null ? -1 : cc.GetRange(p.Id, out min, out max, out step, out def, out caps);
        }

        int GetRaw(CamProp p, out int v, out int flags)
        {
            v = flags = 0;
            if (p.Id < 0) return -1;
            if (p.Amp) return va == null ? -1 : va.Get(p.Id, out v, out flags);
            return cc == null ? -1 : cc.Get(p.Id, out v, out flags);
        }

        int SetRaw(CamProp p, int v, int flags)
        {
            if (p.Id < 0) return -1;
            if (p.Amp) return va == null ? -1 : va.Set(p.Id, v, flags);
            return cc == null ? -1 : cc.Set(p.Id, v, flags);
        }

        /// <summary>Asks the camera about every known control. Returns null if no camera is connected.</summary>
        public List<CamProp> Scan()
        {
            var list = CamProps.All();
            try
            {
                if (!Open()) return null;
                foreach (var p in list)
                {
                    int min, max, step, def, caps;
                    if (Range(p, out min, out max, out step, out def, out caps) != 0) { p.Why = p.WhyMissing; continue; }
                    p.Supported = true; p.Min = min; p.Max = max; p.Step = Math.Max(1, step); p.Default = def;
                    p.CanAuto = (caps & AUTO) != 0;
                    int v, fl;
                    if (GetRaw(p, out v, out fl) == 0) { p.Value = v; p.Auto = (fl & AUTO) != 0; }
                    if (max <= min) { p.Supported = false; p.Why = "The camera lists this control but gives it no usable range."; continue; }
                    if ((caps & MANUAL) != 0) p.Adjustable = true;
                    else if (!p.CanAuto)
                    {
                        // Some cameras report caps = 0 but still accept values: test by writing back the current value.
                        p.Adjustable = SetRaw(p, p.Value, MANUAL) == 0;
                        if (!p.Adjustable) p.Why = "The camera reports this value (" + p.Show(p.Value) + ") but does not allow changing it.";
                    }
                    if (!p.Adjustable && !p.CanAuto && p.Why == null) p.Why = "The camera does not allow changing it.";
                }
                return list;
            }
            catch { return null; }
            finally { Close(); }
        }

        /// <summary>Refreshes Value/Auto of the given controls in one connection.</summary>
        public bool ReadAll(List<CamProp> props)
        {
            try
            {
                if (!Open()) return false;
                foreach (var p in props)
                {
                    if (!p.Supported) continue;
                    int v, fl;
                    if (GetRaw(p, out v, out fl) == 0) { p.Value = v; p.Auto = (fl & AUTO) != 0; }
                }
                return true;
            }
            catch { return false; }
            finally { Close(); }
        }

        /// <summary>Sets one control. auto = hand it back to the camera's automatic mode.</summary>
        public bool Set(CamProp p, int v, bool auto)
        {
            try
            {
                if (!Open()) return false;
                v = Math.Max(p.Min, Math.Min(p.Max, v));
                if (auto && !p.CanAuto) return false;
                bool ok = SetRaw(p, v, auto ? AUTO : MANUAL) == 0;
                int nv, fl;
                if (ok && GetRaw(p, out nv, out fl) == 0) { p.Value = nv; p.Auto = (fl & AUTO) != 0; }
                return ok;
            }
            catch { return false; }
            finally { Close(); }
        }
    }

    /// <summary>A slider that ignores the mouse wheel and scrolls the page instead, so scrolling never changes a camera setting.</summary>
    public class WheelPassTrackBar : TrackBar
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A)   // WM_MOUSEWHEEL
            {
                for (Control c = Parent; c != null; c = c.Parent)
                {
                    var sc = c as ScrollableControl;
                    if (sc != null && sc.AutoScroll) { SendMessage(sc.Handle, m.Msg, m.WParam, m.LParam); return; }
                }
                return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>One control row: name and current value, an explanation, Auto, a slider and Default.</summary>
    public class CamPropRow : Panel
    {
        readonly CamProp p;
        readonly Func<int, bool, bool> apply;
        readonly Label name, value, help;
        readonly CheckBox auto;
        readonly TrackBar bar;
        readonly Button def;
        readonly Timer debounce = new Timer { Interval = 150 };
        bool quiet, dragging;

        public CamPropRow(CamProp prop, Func<int, bool, bool> apply)
        {
            p = prop; this.apply = apply;
            BackColor = Theme.Card; Margin = new Padding(0, 4, 0, 4);
            Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); };
            name = new Label { UseMnemonic = false, Text = p.Name, Font = Theme.Bold, ForeColor = Theme.Text, AutoSize = true, Location = new Point(14, 8) };
            value = new Label { UseMnemonic = false, Font = Theme.Bold, ForeColor = Theme.Accent, AutoSize = true };
            help = new Label { UseMnemonic = false, Text = p.Help, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = false, Location = new Point(14, 32) };
            auto = new CheckBox { UseMnemonic = false, Text = "Auto", Font = Theme.Body, AutoSize = true, Visible = p.CanAuto, Cursor = Cursors.Hand };
            bar = new WheelPassTrackBar { Minimum = p.Min, Maximum = p.Max, SmallChange = p.Step, LargeChange = Math.Max(p.Step, (p.Max - p.Min) / 10),
                                 TickStyle = TickStyle.None, AutoSize = false, Height = 30, BackColor = Theme.Card, Enabled = p.Adjustable };
            def = PageBuilder.MakeButton("Default", () => Apply(p.Default, false));
            def.Visible = p.Adjustable;
            Controls.AddRange(new Control[] { name, value, help, auto, bar, def });

            bar.Scroll += delegate { if (quiet) return; dragging = true; ShowValue(bar.Value, false); debounce.Stop(); debounce.Start(); };
            debounce.Tick += delegate { debounce.Stop(); dragging = false; Apply(bar.Value, false); };
            auto.CheckedChanged += delegate { if (!quiet) Apply(p.Value, auto.Checked); };
            Disposed += delegate { debounce.Dispose(); };
            Resize += delegate { Fit(); };
            Refresh2();
        }

        void Apply(int v, bool a)
        {
            bool ok = apply(v, a);
            Refresh2();
            if (!ok) { value.Text = p.Show(v) + "   (the camera refused this)"; value.ForeColor = Theme.Bad; }
        }

        void ShowValue(int v, bool a)
        {
            value.Text = p.Show(v) + (a ? "   (auto)" : "") + (v == p.Default ? "   default" : "");
            value.ForeColor = Theme.Accent;
            value.Left = name.Right + 12; value.Top = name.Top;
        }

        /// <summary>Shows p's current value (after a set or a periodic read). Leaves the slider alone while it is dragged.</summary>
        public void Refresh2()
        {
            if (dragging) return;
            quiet = true;
            int v = Math.Max(p.Min, Math.Min(p.Max, p.Value));
            if (bar.Value != v) bar.Value = v;
            auto.Checked = p.Auto;
            quiet = false;
            ShowValue(p.Value, p.Auto);
        }

        void Fit()
        {
            int w = Width;
            help.Width = Math.Max(200, w - 28);
            help.Height = string.IsNullOrEmpty(p.Help) ? 0 :
                TextRenderer.MeasureText(p.Help, Theme.Small, new Size(help.Width, 0), TextFormatFlags.WordBreak).Height + 2;
            int y = help.Top + help.Height + 6;
            int x = 14;
            if (auto.Visible) { auto.Location = new Point(x, y + 4); x = auto.Right + 12; }
            def.Location = new Point(w - def.Width - 14, y);
            bar.Location = new Point(x, y);
            bar.Width = Math.Max(120, def.Left - x - 12);
            Height = y + Math.Max(bar.Height, def.Height) + 10;
            ShowValue(dragging ? bar.Value : p.Value, p.Auto && !dragging);
        }
    }
}
