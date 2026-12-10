// Camera: helps a webcam with autofocus (made for the UGREEN Camera 2K) focus. The camera's own autofocus logic lives in its firmware;
// this module can only switch focus between Auto/Manual and set the lens position (0-1023).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;

namespace KPSH
{
    /// <summary>Focus control of a UVC camera through DirectShow. Connects only for the instant it reads or writes.</summary>
    public class FocusCamera
    {
        const int FOCUS = 6, AUTO = 1, MANUAL = 2;
        public string Match = "UGREEN";
        public string Name = "";
        public int Min = 0, Max = 1023, Default = 160;
        object filter; Native.IAMCameraControl cc;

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
                    var c = f as Native.IAMCameraControl; int mn, mx, st, df, caps;
                    bool hasAf = c != null && c.GetRange(FOCUS, out mn, out mx, out st, out df, out caps) == 0 && (caps & AUTO) != 0;
                    if (!hasAf) { Marshal.ReleaseComObject(f); continue; }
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

        void Bind(object f, string name)
        {
            filter = f; cc = (Native.IAMCameraControl)f; Name = name;
            int st, caps; cc.GetRange(FOCUS, out Min, out Max, out st, out Default, out caps);
        }

        void Close()
        {
            if (filter != null) { try { Marshal.ReleaseComObject(filter); } catch { } }
            filter = null; cc = null;
        }

        public bool Read(out int value, out bool auto)
        {
            value = 0; auto = false;
            try
            {
                if (!Open()) return false;
                int fl; if (cc.Get(FOCUS, out value, out fl) != 0) return false;
                auto = (fl & AUTO) != 0; return true;
            }
            catch { return false; }
            finally { Close(); }
        }

        bool Set(int v, int flags)
        {
            try { if (!Open()) return false; return cc.Set(FOCUS, v, flags) == 0; }
            catch { return false; }
            finally { Close(); }
        }

        public int Clamp(int v) { return Math.Max(Min, Math.Min(Max, v)); }
        public bool SetManual(int v) { return Set(Clamp(v), MANUAL); }
        public bool SetAuto() { int v; bool a; if (!Read(out v, out a)) return false; return Set(v, AUTO); }
    }

    public class CameraModule : ModuleBase
    {
        public override string Id { get { return "camera"; } }
        public override string Title { get { return "Camera"; } }
        public override string Summary { get { return "Focus, exposure, white balance and every other control the webcam allows. Scanned each time the camera connects."; } }
        const string OffText = "The camera helper is off. Switch it on on the Focus tab.";
        const string FocusSummary = "Refocus or lock the webcam's focus with a hotkey. Locking stops the lens hunting in low light during calls.";
        public override string Glyph { get { return ""; } }

        const int SettleMs = 4000, Nudge = 200;
        readonly FocusCamera cam = new FocusCamera();
        HotkeyWindow hk; int hkRefocus, hkLock;
        readonly Timer watch = new Timer(), settle = new Timer();
        bool camOk, refocusing, locked, autoLock; int lockedValue = -1, lastLens, stage;

        protected override void OnInit()
        {
            locked = Settings.GetBool("camera.locked", false);
            lockedValue = Settings.GetInt("camera.lockedValue", -1);
            autoLock = Settings.GetBool("camera.autoLockAfterRefocus", true);
            if (lockedValue < 0) locked = false;
            keepImage = Settings.GetBool("camera.keepImage", false);
            watch.Interval = 5000; watch.Tick += delegate { watch.Interval = BatteryInfo.OnBattery ? 20000 : 5000; Watchdog(); };   // looking at the camera costs power
            settle.Tick += delegate { SettleTick(); };
        }

        public string RefocusKeys { get { return HotkeyText.Normalize(Settings.Get("camera.hotkeyRefocus", "Ctrl + Alt + F")) ?? "Ctrl + Alt + F"; } }
        public string LockKeys { get { return HotkeyText.Normalize(Settings.Get("camera.hotkeyLock", "Ctrl + Alt + L")) ?? "Ctrl + Alt + L"; } }

        void RegisterHotkeys()
        {
            uint m; Keys k;
            if (hk == null) hk = new HotkeyWindow();
            hkRefocus = HotkeyText.TryParse(RefocusKeys, out m, out k) ? hk.Register(m, k, Refocus) : 0;
            hkLock = HotkeyText.TryParse(LockKeys, out m, out k) ? hk.Register(m, k, ToggleLock) : 0;
            Log.Info(Id, "hotkeys " + RefocusKeys + " " + (hkRefocus > 0 ? "ok" : "TAKEN") + ", " + LockKeys + " " + (hkLock > 0 ? "ok" : "TAKEN"));
        }

        /// <summary>Changes one camera hotkey. Returns null on success, otherwise why it was refused (nothing changes then).</summary>
        public string ChangeHotkey(bool refocus, string newKeys)
        {
            uint m; Keys k;
            if (!HotkeyText.TryParse(newKeys, out m, out k) || k == Keys.None) return "Press a key together with Ctrl, Alt, Shift or Win.";
            if (m == 0 || m == HotkeyText.SHIFT) return "Use Ctrl, Alt or Win with the key, so normal typing is not affected.";
            string norm = HotkeyText.Format(m, k);
            string sys = HotkeyCatalog.SystemUse(norm);
            if (sys != null) return norm + " is a Windows hotkey (" + sys + ").";
            if (norm == (refocus ? LockKeys : RefocusKeys)) return norm + " is already the other camera hotkey.";
            if (norm != (refocus ? RefocusKeys : LockKeys) && HotkeyProbe.IsTaken(m, k)) return norm + " is already held by another program.";
            string oldKey = refocus ? "camera.hotkeyRefocus" : "camera.hotkeyLock";
            string old = Settings.Get(oldKey, refocus ? "Ctrl + Alt + F" : "Ctrl + Alt + L");
            Settings.Set(oldKey, norm);
            if (Enabled)
            {
                hk.Unregister(hkRefocus); hk.Unregister(hkLock);
                RegisterHotkeys();
                if ((refocus ? hkRefocus : hkLock) == 0)
                {
                    Settings.Set(oldKey, old); hk.Unregister(hkRefocus); hk.Unregister(hkLock); RegisterHotkeys();
                    return norm + " could not be registered; the old hotkey is kept.";
                }
            }
            Log.Info(Id, (refocus ? "refocus" : "lock") + " hotkey changed to " + norm);
            App.RaiseStatusChanged();
            return null;
        }

        protected override void OnEnable()
        {
            hk = new HotkeyWindow();
            RegisterHotkeys();
            watch.Start(); Watchdog();
            if (props == null) Scan();
        }

        protected override void OnDisable()
        {
            watch.Stop(); settle.Stop(); refocusing = false;
            if (hk != null) { hk.Dispose(); hk = null; }
            if (camOk) cam.SetAuto();
        }

        public override void Shutdown() { if (Enabled) OnDisable(); }

        void Save()
        {
            Settings.Set("camera.locked", locked); Settings.Set("camera.lockedValue", lockedValue);
            Settings.Set("camera.autoLockAfterRefocus", autoLock);
        }

        public void Refocus()
        {
            if (!Enabled || refocusing) return;
            int v; bool a;
            if (!cam.Read(out v, out a)) { camOk = false; App.Notify("Camera not found."); return; }
            refocusing = true;
            int n = cam.Clamp(v >= (cam.Min + cam.Max) / 2 ? v - Nudge : v + Nudge);
            cam.SetManual(n);                       // move the lens away so autofocus must search again
            stage = 1; settle.Interval = 250; settle.Start();
            Log.Info(Id, "refocus: lens " + v + " -> " + n + ", autofocus restarting");
            App.RaiseStatusChanged();
        }

        void SettleTick()
        {
            if (stage == 1) { cam.SetAuto(); stage = 2; settle.Interval = SettleMs; return; }
            settle.Stop(); stage = 0; refocusing = false;
            int v; bool a;
            if (!cam.Read(out v, out a)) { camOk = false; return; }
            if (autoLock) { cam.SetManual(v); locked = true; lockedValue = v; App.Notify("Camera refocused and locked (lens " + v + ")."); }
            else { locked = false; App.Notify("Camera refocused. Autofocus stays on."); }
            Save(); Log.Info(Id, "refocus done, lens " + v + (autoLock ? ", locked" : ", auto"));
            Watchdog();
        }

        public void ToggleLock() { SetLocked(!locked); }

        public void SetLocked(bool on)
        {
            if (!Enabled) return;
            if (refocusing) { settle.Stop(); stage = 0; refocusing = false; }
            int v; bool a;
            if (!cam.Read(out v, out a)) { camOk = false; App.Notify("Camera not found."); return; }
            if (on) { cam.SetManual(v); locked = true; lockedValue = v; App.Notify("Camera focus locked (lens " + v + ")."); }
            else { cam.SetAuto(); locked = false; App.Notify("Camera focus unlocked (autofocus on)."); }
            Save(); Log.Info(Id, on ? "locked at " + v : "unlocked"); Watchdog();
        }

        // Re-applies the lock after sleep/wake or re-plugging (the camera resets to auto).
        void Watchdog()
        {
            if (refocusing) return;
            int v; bool a;
            bool wasOk = camOk;
            camOk = cam.Read(out v, out a);
            if (camOk && !wasOk) Scan();                 // camera (re)connected: find out what it can do
            if (camOk && keepImage) ReapplyKept();
            if (camOk)
            {
                if (locked)
                {
                    if (a) { cam.SetManual(lockedValue); v = lockedValue; Log.Info(Id, "camera had reset to auto; lock re-applied at " + lockedValue); }
                    else if (v != lockedValue) { lockedValue = v; Save(); }
                }
                lastLens = v;
            }
            App.RaiseStatusChanged();
        }

        // ---------- image controls (exposure, white balance ...) ----------
        readonly UvcCamera uvc = new UvcCamera();
        List<CamProp> props;                       // result of the last scan; null = no camera found
        DateTime scannedAt;
        bool keepImage;
        /// <summary>Raised (on the UI thread) after every scan, so the tabs can rebuild.</summary>
        public event Action Scanned;

        public void Scan()
        {
            props = uvc.Scan();
            scannedAt = DateTime.Now;
            if (props == null) Log.Info(Id, "scan: no camera found");
            else
            {
                int yes = 0; foreach (var p in props) if (p.Supported) yes++;
                Log.Info(Id, "scan: " + uvc.Name + ": " + yes + " controls supported, " + (props.Count - yes) + " not supported");
                if (keepImage) ReapplyKept();
            }
            var h = Scanned; if (h != null) App.OnUi(h);
        }

        bool Usable(CamProp p) { return p.Supported && (p.Adjustable || p.CanAuto); }

        public bool SetProp(CamProp p, int v, bool auto)
        {
            bool ok = uvc.Set(p, v, auto);
            Log.Info(Id, p.Key + " -> " + (auto ? "auto" : p.Show(v)) + (ok ? "" : " REFUSED"));
            if (ok && keepImage) SaveProp(p);
            return ok;
        }

        void SaveProp(CamProp p) { Settings.Set("camera.img." + p.Key, p.Auto ? "auto" : p.Value.ToString()); }

        public void SetKeep(bool on)
        {
            keepImage = on; Settings.Set("camera.keepImage", on);
            if (on && props != null && uvc.ReadAll(props))
                foreach (var p in props) if (Usable(p) && p.Key != "focus") SaveProp(p);
            Log.Info(Id, on ? "keeping image settings" : "no longer keeping image settings");
        }

        // Puts saved values back if the camera reset itself (sleep, re-plug) or another app changed them.
        void ReapplyKept()
        {
            if (props == null || !uvc.ReadAll(props)) return;
            var fixedKeys = new List<string>();
            foreach (var p in props)
            {
                if (!Usable(p) || p.Key == "focus") continue;
                string saved = Settings.Get("camera.img." + p.Key, null);
                if (string.IsNullOrEmpty(saved)) continue;
                int sv;
                if (saved == "auto") { if (!p.Auto && p.CanAuto && uvc.Set(p, p.Value, true)) fixedKeys.Add(p.Key); }
                else if (int.TryParse(saved, out sv) && p.Adjustable && (p.Auto || p.Value != sv)) { if (uvc.Set(p, sv, false)) fixedKeys.Add(p.Key); }
            }
            if (fixedKeys.Count > 0) Log.Info(Id, "image settings re-applied: " + string.Join(", ", fixedKeys.ToArray()));
        }

        public void ResetAll()
        {
            if (props == null) return;
            foreach (var p in props)
                if (Usable(p) && p.Key != "focus") uvc.Set(p, p.Default, p.CanAuto);
            Log.Info(Id, "image settings reset to camera defaults");
            if (keepImage) foreach (var p in props) if (Usable(p) && p.Key != "focus") SaveProp(p);
        }

        public bool LockAt(int v)
        {
            if (!Enabled) return false;
            if (refocusing) { settle.Stop(); stage = 0; refocusing = false; }
            if (!cam.SetManual(v)) return false;
            locked = true; lockedValue = cam.Clamp(v); Save();
            Log.Info(Id, "focus set by hand and locked at " + lockedValue);
            App.RaiseStatusChanged(); return true;
        }

        public override string Status
        {
            get
            {
                if (!Enabled) return "Off";
                if (!camOk) return "Camera not found";
                if (refocusing) return "Refocusing...";
                return locked ? "Focus locked at lens " + lockedValue : "Autofocus on (lens " + lastLens + ")";
            }
        }

        public override System.Collections.Generic.IEnumerable<ToolStripItem> TrayItems()
        {
            return new ToolStripItem[] {
                new ToolStripMenuItem("Camera: refocus now", null, delegate { Refocus(); }) { ShortcutKeyDisplayString = RefocusKeys.Replace(" ", "") },
                new ToolStripMenuItem("Camera: lock / unlock focus", null, delegate { ToggleLock(); }) { ShortcutKeyDisplayString = LockKeys.Replace(" ", "") } };
        }

        public override Control CreatePage()
        {
            var tabs = new SubTabs();
            tabs.Add("Focus", FocusPage);
            tabs.Add("Image & exposure", () => Rebuilding(ImagePage));
            tabs.Add("Features", () => Rebuilding(FeaturesPage));
            return tabs;
        }

        /// <summary>A host whose content is built again after every scan. The handler is removed when the page goes away.</summary>
        Control Rebuilding(Func<Control> build)
        {
            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Page };
            Action fill = () =>
            {
                if (host.IsDisposed) return;
                host.SuspendLayout();
                while (host.Controls.Count > 0) { var old = host.Controls[0]; host.Controls.Remove(old); old.Dispose(); }
                var c = build(); c.Dock = DockStyle.Fill; host.Controls.Add(c);
                host.ResumeLayout();
            };
            fill();
            Action onScan = () => fill();
            Scanned += onScan;
            host.Disposed += delegate { Scanned -= onScan; };
            return host;
        }

        static string Time(DateTime t) { return t == DateTime.MinValue ? "never" : t.ToString("HH:mm:ss"); }

        Control ImagePage()
        {
            var p = new PageBuilder();
            p.Header("Image & exposure", "Every image control this camera allows, at its full range. Changes apply at once and show in any app using the camera.");
            if (props == null)
            {
                p.Live(() => Enabled ? "Camera not found. Plug it in; it is scanned automatically when it connects." : OffText, () => Enabled ? Theme.Bad : Theme.Muted);
                p.Buttons("Scan again", (Action)Scan);
                return p.Panel;
            }
            p.Section("Picture too dark or too bright?");
            p.Note("Untick Auto on Exposure and move its slider until the picture looks right (longer = brighter). If it is still too dark at 1/32 s, raise Gain. " +
                   "Turn on 'Keep these settings' so they survive sleep and re-plugging. Open the Camera app to watch the result live.");
            p.Toggle("Keep these settings", "Saves the values below and puts them back within 5 seconds if the camera resets (sleep, re-plug) or another app changes them.",
                     keepImage, v => SetKeep(v));
            p.Buttons("Open Camera app", (Action)(() => System.Diagnostics.Process.Start("microsoft.windows.camera:")),
                      "Reset all to defaults", (Action)(() => { ResetAll(); var h = Scanned; if (h != null) h(); }),
                      "Scan again", (Action)Scan);

            var rows = new List<CamPropRow>();
            foreach (var group in new[] { "Exposure", "Colour", "Detail", "Lens" })
            {
                bool first = true;
                foreach (var cp in props)
                {
                    if (cp.Group != group || cp.Key == "focus" || !Usable(cp)) continue;
                    if (first) { p.Section(group); first = false; }
                    var prop = cp;
                    var row = new CamPropRow(prop, (v, a) => SetProp(prop, v, a));
                    p.Full(row); rows.Add(row);
                }
            }
            int missing = 0; foreach (var cp in props) if (!Usable(cp)) missing++;
            p.Note(missing + " more controls are not available on this camera: see the Features tab.");

            // show what auto mode is doing (e.g. the exposure auto picks), every 3 seconds while visible
            var t = new Timer { Interval = 3000 };
            t.Tick += delegate
            {
                if (!p.Panel.Visible || props == null) return;
                var form = p.Panel.FindForm();
                if (form == null || !form.Visible || form.WindowState == FormWindowState.Minimized) return;
                if (uvc.ReadAll(props)) foreach (var r in rows) r.Refresh2();
            };
            t.Start(); p.Panel.Disposed += delegate { t.Dispose(); };
            return p.Panel;
        }

        Control FeaturesPage()
        {
            var p = new PageBuilder();
            p.Header("Features", "What this camera supports. The camera is scanned every time it connects; the tabs follow the result.");
            if (props == null)
            {
                p.Live(() => Enabled ? "Camera not found (last scan " + Time(scannedAt) + ")." : OffText, () => Enabled ? Theme.Bad : Theme.Muted);
                p.Buttons("Scan again", (Action)Scan);
                return p.Panel;
            }
            var yes = new List<CamProp>(); var no = new List<CamProp>();
            foreach (var cp in props) (Usable(cp) ? yes : no).Add(cp);
            p.Live(() => uvc.Name + "  -  scanned " + Time(scannedAt) + ":  " + yes.Count + " supported, " + no.Count + " not supported", () => Theme.Good);
            p.Buttons("Scan again", (Action)Scan);

            p.Section("Supported (" + yes.Count + ")");
            var lv = p.Table(new[] { "Feature", "Range", "Default", "Mode", "Now" }, new[] { 260, 200, 110, 150, 140 }, 30 + yes.Count * 24);
            foreach (var cp in yes)
            {
                string mode = cp.CanAuto && cp.Adjustable ? "Auto or manual" : cp.CanAuto ? "Auto only" : "Manual";
                var it = new ListViewItem(new[] { cp.Name, cp.Show(cp.Min) + "  to  " + cp.Show(cp.Max), cp.Show(cp.Default), mode,
                                                  cp.Show(cp.Value) + (cp.Auto ? " (auto)" : "") });
                it.ForeColor = Theme.Good;
                lv.Items.Add(it);
            }
            p.Note("Gain is the webcam's ISO. Focus is adjusted on the Focus tab; everything else on Image & exposure.");

            p.Section("Not supported (" + no.Count + ")");
            var lv2 = p.Table(new[] { "Feature", "Why" }, new[] { 260, 600 }, 30 + no.Count * 24);
            foreach (var cp in no) { var it = new ListViewItem(new[] { cp.Name, cp.Why ?? "" }); it.ForeColor = Theme.Muted; lv2.Items.Add(it); }
            return p.Panel;
        }

        Control FocusPage()
        {
            var p = new PageBuilder();
            p.Header("Focus", FocusSummary);
            p.Toggle("Camera helper", "Hotkeys, the focus re-lock and 'Keep these settings' (Image & exposure tab) work only while this is on.", Enabled, v => Enabled = v);
            p.Section("Now");
            p.Live(() => (cam.Name.Length > 0 ? cam.Name + ":  " : "") + Status,
                   () => !Enabled ? Theme.Muted : !camOk ? Theme.Bad : locked ? Theme.Warn : Theme.Good);
            p.Buttons("Refocus now", (Action)Refocus, "Lock focus", (Action)(() => SetLocked(true)), "Unlock (autofocus)", (Action)(() => SetLocked(false)));
            p.Section("Options");
            p.Toggle("Lock automatically after a refocus", "Recommended in low light: the lens stops hunting once it is sharp.", autoLock, v => { autoLock = v; Save(); });
            p.Section("Lens position by hand");
            var fp = new CamProp { Key = "focus", Name = "Lens position", Supported = true, Adjustable = true, CanAuto = true, Step = 1,
                                   Min = cam.Min, Max = cam.Max, Default = cam.Default,
                                   Help = "Moving the slider sets the focus by hand and locks it there, like Lock focus. Tick Auto to give focus back to the camera." };
            Action readFocus = () => { int fv; bool fa; if (cam.Read(out fv, out fa)) { fp.Value = fv; fp.Auto = fa; } };
            readFocus();
            var frow = new CamPropRow(fp, (v, a) =>
            {
                if (!Enabled) return false;
                if (a) SetLocked(false); else if (!LockAt(v)) return false;
                readFocus(); return true;
            });
            p.Full(frow);
            var ft = new Timer { Interval = 3000 };
            ft.Tick += delegate
            {
                var form = p.Panel.FindForm();
                if (!p.Panel.Visible || form == null || !form.Visible || form.WindowState == FormWindowState.Minimized || refocusing) return;
                readFocus(); frow.Refresh2();
            };
            ft.Start(); p.Panel.Disposed += delegate { ft.Dispose(); };
            p.Section("How to use");
            p.Note(RefocusKeys + "  -  refocus: the image blurs for a moment, then sharpens within about 4 seconds (and locks, if the option above is on).\n" +
                   LockKeys + "  -  lock / unlock focus where it is now. Change these on Keyboard > App hotkeys.\n" +
                   "Best moment: sit where you will be during the call, then press " + RefocusKeys + " once. A lock survives sleep and re-plugging; it is re-applied within 5 seconds.\n" +
                   "The helper never holds the camera, so Zoom, Teams, QQ and the Camera app can all use it while this is running.");
            p.Live(() => "Hotkeys: " + RefocusKeys + " " + (hkRefocus > 0 ? "ready" : (Enabled ? "taken by another app" : "off")) +
                         "   |   " + LockKeys + " " + (hkLock > 0 ? "ready" : (Enabled ? "taken by another app" : "off")), null);
            return p.Panel;
        }
    }
}
