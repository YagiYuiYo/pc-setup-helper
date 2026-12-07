// Camera: helps the UGREEN Camera 2K focus. The camera's own autofocus logic lives in its firmware;
// this module can only switch focus between Auto/Manual and set the lens position (0-1023).
using System;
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
        public override string Title { get { return "Camera focus"; } }
        public override string Summary { get { return "Refocus or lock the UGREEN webcam's focus with a hotkey. Locking stops the lens hunting in low light during calls."; } }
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
            watch.Interval = 5000; watch.Tick += delegate { Watchdog(); };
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
            camOk = cam.Read(out v, out a);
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
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Camera focus helper", "Hotkeys and the auto re-lock below work only while this is on.", Enabled, v => Enabled = v);
            p.Section("Now");
            p.Live(() => (cam.Name.Length > 0 ? cam.Name + ":  " : "") + Status,
                   () => !Enabled ? Theme.Muted : !camOk ? Theme.Bad : locked ? Theme.Warn : Theme.Good);
            p.Buttons("Refocus now", (Action)Refocus, "Lock focus", (Action)(() => SetLocked(true)), "Unlock (autofocus)", (Action)(() => SetLocked(false)));
            p.Section("Options");
            p.Toggle("Lock automatically after a refocus", "Recommended in low light: the lens stops hunting once it is sharp.", autoLock, v => { autoLock = v; Save(); });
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
