// HyperX Cloud Stinger Core Wireless (PS version, USB 0951:1713): listens to the dongle's vendor status report.
// Found by listening (see DEVLOG 2026-12-07): HID collection with usage page 0xFFC0 sends report 0x64 with a
// 4-bit value when the headset's state changes: 3 = switched off, 1 = switched on. Other values are not known yet
// and are logged so they can be matched to the headset's light (battery bands, charging).
// The app only reads from the device; it never sends it anything. The dongle cannot be asked for the current
// state, so the last reported state is remembered across restarts.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace KPSH
{
    public class HeadsetListener
    {
        public const string Name = "HyperX Cloud Stinger Core Wireless";
        const string Match = "vid_0951&pid_1713";
        const ushort StatusPage = 0xFFC0;
        const byte StatusReport = 0x64;

        public bool DongleFound { get; private set; }
        /// <summary>Last value of report 0x64, or -1 if none was ever seen.</summary>
        public int Status { get; private set; }
        public DateTime StatusAt { get; private set; }
        /// <summary>Raised on the listener thread when the dongle appears/disappears or the status changes.</summary>
        public event Action Changed;
        public static string LogFile { get { return Path.Combine(Paths.LogDir, "headset.log"); } }

        Thread thread;
        volatile int generation;   // a loop from an earlier Start ends as soon as this changes
        SafeFileHandle handle;

        public HeadsetListener()
        {
            Status = Settings.GetInt("headset.lastStatus", -1);
            DateTime t; StatusAt = DateTime.TryParse(Settings.Get("headset.lastStatusAt", ""), out t) ? t : DateTime.MinValue;
        }

        public static string Describe(int v)
        {
            switch (v)
            {
                case -1: return "not reported yet";
                case 1: return "on";
                case 3: return "off";
                default: return "unknown state " + v;
            }
        }

        public void Start()
        {
            if (thread != null) return;
            int gen = ++generation;
            thread = new Thread(() => Loop(gen)) { IsBackground = true, Name = "headset" };
            thread.Start();
        }

        public void Stop()
        {
            generation++;
            var h = handle;
            if (h != null) { try { CancelIoEx(h, IntPtr.Zero); h.Close(); } catch { } }   // unblocks the pending read
            thread = null;
        }

        void Loop(int gen)
        {
            Func<bool> stop = () => gen != generation;
            while (!stop())
            {
                string path = FindStatusCollection();
                if (path == null) { SetDongle(false); Sleep(5000, stop); continue; }
                var h = CreateFile(path, 0x80000000 /* GENERIC_READ */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) { SetDongle(false); Sleep(5000, stop); continue; }
                handle = h;
                SetDongle(true);
                try
                {
                    using (var fs = new FileStream(h, FileAccess.Read, 16, false))
                    {
                        var buf = new byte[16];
                        while (!stop())
                        {
                            int n = fs.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            if (!stop()) OnReport(buf, n);
                        }
                    }
                }
                catch (Exception) { /* unplugged or stopped */ }
                if (handle == h) handle = null;
                if (!stop()) { SetDongle(false); Sleep(2000, stop); }
            }
        }

        static void Sleep(int ms, Func<bool> stop) { for (int i = 0; i < ms / 250 && !stop(); i++) Thread.Sleep(250); }

        void SetDongle(bool found)
        {
            if (DongleFound == found) return;
            DongleFound = found;
            Write(found ? "dongle connected" : "dongle not found");
            Raise();
        }

        void OnReport(byte[] b, int n)
        {
            if (b[0] != StatusReport || n < 2) { Write("other report: " + BitConverter.ToString(b, 0, n)); return; }
            int v = b[1] & 0x0F;
            Status = v; StatusAt = DateTime.Now;
            string at = StatusAt.ToString("o");
            App.OnUi(() => { Settings.Set("headset.lastStatus", v); Settings.Set("headset.lastStatusAt", at); });   // Settings is not thread-safe
            Write("status " + v + " (" + Describe(v) + ")");
            Raise();
        }

        void Raise() { var h = Changed; if (h != null) { try { h(); } catch { } } }

        /// <summary>Raised after a note is added with Mark.</summary>
        public static event Action Marked;

        /// <summary>Adds the user's own note (e.g. the light colour) to the log, to match against the headset's messages.</summary>
        public static void Mark(string note)
        {
            Write("note: " + note);
            var h = Marked; if (h != null) h();
        }

        /// <summary>The newest log lines, newest first.</summary>
        public static string[] LastLines(int n)
        {
            try
            {
                string[] all;
                lock (fileLock) { all = File.Exists(LogFile) ? File.ReadAllLines(LogFile, Encoding.UTF8) : new string[0]; }
                int take = Math.Min(n, all.Length);
                var r = new string[take];
                for (int i = 0; i < take; i++) r[i] = all[all.Length - 1 - i];
                return r;
            }
            catch { return new string[0]; }
        }

        static readonly object fileLock = new object();
        static void Write(string text)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text;
            lock (fileLock) { try { File.AppendAllText(LogFile, line + "\r\n", Encoding.UTF8); } catch { } }
        }

        // ---- finding the HID collection ----
        [StructLayout(LayoutKind.Sequential)] struct DID { public int cb; public Guid g; public int f; public IntPtr r; }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, byte[] caps);
        [DllImport("setupapi.dll")] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref DID did);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref DID did, IntPtr det, int size, out int req, IntPtr info);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);

        static string FindStatusCollection()
        {
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);   // present | interface
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new DID(); d.cb = Marshal.SizeOf(d);
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) return null;
                    int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    string path;
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) continue;
                        path = Marshal.PtrToStringAuto(new IntPtr(buf.ToInt64() + 4));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (path == null || path.IndexOf(Match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (h.IsInvalid) continue;
                        IntPtr pp;
                        if (!HidD_GetPreparsedData(h, out pp)) continue;
                        var caps = new byte[64];
                        try { HidP_GetCaps(pp, caps); } finally { HidD_FreePreparsedData(pp); }
                        if (BitConverter.ToUInt16(caps, 2) == StatusPage) return path;   // HIDP_CAPS: Usage, UsagePage
                    }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
    }
}
