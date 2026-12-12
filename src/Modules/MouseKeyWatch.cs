// Notices when a mouse sends keys (Page Down, Page Up, Back, Forward) instead of its side buttons.
// A mouse's own app can do that inside the mouse; Windows then never sees a button, and nothing on the Mouse page can work.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KPSH
{
    public sealed class MouseKeyWatch : NativeWindow
    {
        /// <summary>Called on the UI thread with the key's name, e.g. "Page Down".</summary>
        public event Action<string> MouseSentKey;

        readonly Dictionary<IntPtr, string> names = new Dictionary<IntPtr, string>();
        readonly HashSet<IntPtr> typists = new HashSet<IntPtr>();   // devices that typed letters: real keyboards, even on a receiver shared with a mouse

        public bool Start()
        {
            try
            {
                CreateHandle(new CreateParams { Parent = (IntPtr)(-3) });   // HWND_MESSAGE: a window nobody sees
                var dev = new RAWINPUTDEVICE[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = 0x100, Target = Handle } };   // keyboards, also while another app is active
                if (RegisterRawInputDevices(dev, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)))) return true;
                Log.Info("mouse", "cannot watch for keys sent by the mouse (error " + Marshal.GetLastWin32Error() + ")");
            }
            catch (Exception ex) { Log.Error("mouse", "watching for keys sent by the mouse", ex); }
            return false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x00FF) { try { OnInput(m.LParam); } catch (Exception ex) { Log.Error("mouse", "reading a key", ex); } }   // WM_INPUT
            base.WndProc(ref m);
        }

        void OnInput(IntPtr raw)
        {
            int header = 8 + 2 * IntPtr.Size;
            uint size = 0;
            GetRawInputData(raw, 0x10000003, IntPtr.Zero, ref size, (uint)header);   // RID_INPUT
            if (size == 0 || size > 1024) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(raw, 0x10000003, buf, ref size, (uint)header) == uint.MaxValue) return;
                if (Marshal.ReadInt32(buf) != 1) return;   // RIM_TYPEKEYBOARD
                IntPtr device = Marshal.ReadIntPtr(buf, 8);
                if (device == IntPtr.Zero) return;   // sent by software, this app's own keys included
                int flags = Marshal.ReadInt16(buf, header + 2), vk = Marshal.ReadInt16(buf, header + 6) & 0xFFFF;
                if ((flags & 1) != 0) return;   // a key let go
                if ((vk >= 0x41 && vk <= 0x5A) || vk == 0x20) { typists.Add(device); return; }
                string key = ButtonMap.WatchedKey(vk);
                if (key == null || typists.Contains(device)) return;
                if (ButtonMap.KeyFromMouse(NameOf(device), MouseNames()) && MouseSentKey != null) MouseSentKey(key);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        string NameOf(IntPtr device)
        {
            string n;
            if (!names.TryGetValue(device, out n)) { n = DeviceName(device); names[device] = n; }
            return n;
        }

        public static List<string> MouseNames()
        {
            var result = new List<string>();
            uint n = 0, sz = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            GetRawInputDeviceList(null, ref n, sz); if (n == 0) return result;
            var list = new RAWINPUTDEVICELIST[n];
            n = GetRawInputDeviceList(list, ref n, sz); if (n == uint.MaxValue) return result;
            for (int i = 0; i < n; i++) if (list[i].Type == 0) result.Add(DeviceName(list[i].Device));   // 0 = mouse
            return result;
        }

        static string DeviceName(IntPtr device)
        {
            uint chars = 0;
            GetRawInputDeviceInfoW(device, 0x20000007, null, ref chars);   // RIDI_DEVICENAME
            if (chars == 0 || chars > 2048) return "";
            var sb = new StringBuilder((int)chars + 1);
            return GetRawInputDeviceInfoW(device, 0x20000007, sb, ref chars) == uint.MaxValue ? "" : sb.ToString();
        }

        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, StringBuilder data, ref uint size);
    }
}
