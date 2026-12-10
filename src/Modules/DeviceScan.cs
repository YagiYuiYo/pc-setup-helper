// Turns what Windows reports (hundreds of entries) into the list of devices a person would recognise: plugged-in ones and the
// parts built into the PC, such as a laptop's keyboard, touchpad, screen and Wi-Fi. Build() only computes, so it can be tested.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace KPSH
{
    public class DeviceInfo
    {
        public string Key, Name, Type, Vendor = "", VidPid = "", Status, Driver = "";
        public bool Problem, BuiltIn;
        public CatalogApp App;
        public bool AppInstalled;
    }

    /// <summary>One entry of Win32_PnPEntity. HardwareIds tell what it is without its name, which Windows translates.</summary>
    public class RawDevice
    {
        public string Id = "", Class = "", Name = "";
        public string[] HardwareIds = new string[0];
        public int Error;
    }

    public class RawProps { public string BusName = "", Driver = ""; public bool BuiltIn; }

    /// <summary>Everything Build needs to know about the PC.</summary>
    public class DeviceFacts
    {
        public List<RawDevice> Devices = new List<RawDevice>();
        public Func<RawDevice, RawProps> Props = d => new RawProps();
        /// <summary>By device id in capitals: the name in the monitor's own data, and which one is the laptop's panel.</summary>
        public Dictionary<string, string> MonitorNames = new Dictionary<string, string>();
        public HashSet<string> InternalMonitors = new HashSet<string>();
        /// <summary>By device id in capitals: 9 Wi-Fi, 14 Ethernet, 8 mobile (NDIS_PHYSICAL_MEDIUM).</summary>
        public Dictionary<string, int> NetMedia = new Dictionary<string, int>();
        public bool Laptop;
    }

    public static class DeviceScan
    {
        static readonly Regex UsbRoot = new Regex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\", RegexOptions.IgnoreCase);
        static readonly Regex VidPid = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        // parts on the board: "HID\ELAN1200&COL01\..." (I2C touchpads, touch screens, keyboards). Not USB, Bluetooth or software ones.
        static readonly Regex OnBoardHid = new Regex(@"^HID\\(?!VID_|\{|CONVERTEDDEVICE|HIDCLASS|VHF|INTC816|VIRTUAL)([^\\]+?)(&COL[0-9A-F]+)?\\", RegexOptions.IgnoreCase);

        public static List<DeviceInfo> Build(DeviceFacts f)
        {
            var list = new List<DeviceInfo>();
            var byVidPid = f.Devices.Where(d => VidPid.IsMatch(d.Id)).ToLookup(d => Pair(d.Id), StringComparer.OrdinalIgnoreCase);
            bool onBoardPointer = false, onBoardKeys = false;

            foreach (var d in f.Devices)
            {
                var m = UsbRoot.Match(d.Id);
                if (m.Success)
                {
                    if (Regex.IsMatch(d.Name, @"(?i)hub|host controller")) continue;
                    var p = f.Props(d);
                    var parts = byVidPid[Pair(d.Id)].ToList(); string type = UsbType(parts, d);
                    string name = p.BusName.Length > 0 ? p.BusName : d.Name;
                    // radios call themselves things like "Wireless_Device"; the driver's name for them says more
                    var radio = type == "Bluetooth adapter" ? parts.FirstOrDefault(x => x.Class == "Bluetooth" && x.Name.Length > 0) : null;
                    list.Add(Make(d, p, radio != null ? radio.Name : name, type, Pair(d.Id).ToUpper(), p.BuiltIn));
                }
                else if (Is(d, @"^(BTHENUM\\DEV_|BTHLE\\DEV_)")) list.Add(Make(d, f.Props(d), d.Name, "Bluetooth device", "", false));
                else if (d.Class == "Monitor")
                {
                    string id = d.Id.ToUpper(), own; f.MonitorNames.TryGetValue(id, out own);
                    bool panel = f.InternalMonitors.Contains(id);
                    var i = Make(d, f.Props(d), !string.IsNullOrEmpty(own) ? own : panel ? "Built-in screen" : d.Name, panel ? "Screen" : "Monitor", "", panel);
                    var bits = id.Split('\\'); i.Vendor = bits.Length > 1 ? bits[1].Substring(0, Math.Min(3, bits[1].Length)) : "";
                    list.Add(i);
                }
                else if (d.Class == "Net" && Is(d, @"^PCI\\"))
                {
                    int medium; f.NetMedia.TryGetValue(d.Id.ToUpper(), out medium);
                    list.Add(Make(d, f.Props(d), d.Name, medium == 9 ? "Wi-Fi" : medium == 14 ? "Ethernet" : medium == 8 ? "Mobile network" : "Network", "", true));
                }
                else if (d.Class == "Bluetooth" && Is(d, @"^(PCI|ACPI|UART)\\")) list.Add(Make(d, f.Props(d), d.Name, "Bluetooth adapter", "", true));
                else if (d.Class == "MEDIA" && Is(d, @"^(HDAUDIO\\FUNC_01|INTELAUDIO\\FUNC_01|SOUNDWIRE\\|PCI\\)"))
                    list.Add(Make(d, f.Props(d), d.Name, Is(d, @"^(HDAUDIO|INTELAUDIO)\\.*VEN_(1002|10DE|8086)") ? "Screen audio" : "Audio", "", true));
                else if ((d.Class == "Camera" || d.Class == "Image") && Is(d, @"^(ACPI|PCI|DISPLAY|INTELUSBCAM)\\")) list.Add(Make(d, f.Props(d), d.Name, "Camera", "", true));
                else if (d.Class == "Biometric" && Is(d, @"^(ACPI|SPI)\\")) list.Add(Make(d, f.Props(d), d.Name, "Fingerprint reader", "", true));
            }

            // HID parts on the board: one part shows up as several entries ("collections"), told apart by what they say they are
            foreach (var g in f.Devices.Where(d => OnBoardHid.IsMatch(d.Id)).GroupBy(d => OnBoardHid.Match(d.Id).Groups[1].Value, StringComparer.OrdinalIgnoreCase))
            {
                string type = HidType(g); if (type == null) continue;
                var first = g.First(d => HidType(new[] { d }) == type);
                if (type == "Mouse" && f.Laptop) type = "Touchpad";
                if (type == "Keyboard") onBoardKeys = true;
                if (type == "Touchpad" || type == "Mouse") onBoardPointer = true;
                var i = Make(first, f.Props(first), "Built-in " + type.ToLowerInvariant(), type, "", true);
                var bad = g.FirstOrDefault(d => d.Error != 0); if (bad != null) SetStatus(i, bad.Error);
                i.Vendor = ChipMaker(g.Key); list.Add(i);
            }
            // PS/2-style ones. A laptop can list such an entry besides the real touchpad or keyboard, so only the first of each kind is shown.
            foreach (var d in f.Devices.Where(d => (d.Class == "Keyboard" || d.Class == "Mouse") && Is(d, @"^ACPI\\")))
            {
                bool keys = d.Class == "Keyboard";
                if (keys ? onBoardKeys : onBoardPointer) continue;
                if (keys) onBoardKeys = true; else onBoardPointer = true;
                var i = Make(d, f.Props(d), f.Laptop ? (keys ? "Built-in keyboard" : "Built-in touchpad") : d.Name, keys ? "Keyboard" : f.Laptop ? "Touchpad" : "Mouse", "", f.Laptop);
                i.Vendor = ChipMaker(d.Id.Substring(5)); list.Add(i);
            }
            return list.OrderBy(x => x.Type).ThenBy(x => x.Name).ToList();
        }

        static DeviceInfo Make(RawDevice d, RawProps p, string name, string type, string vidPid, bool builtIn)
        {
            var i = new DeviceInfo { Key = d.Id, Name = name, Type = type, VidPid = vidPid, BuiltIn = builtIn, Driver = p.Driver };
            SetStatus(i, d.Error); return i;
        }
        static void SetStatus(DeviceInfo i, int error) { i.Problem = error != 0; i.Status = error == 0 ? "Working" : "Problem (code " + error + ")"; }

        static bool Is(RawDevice d, string pattern) { return Regex.IsMatch(d.Id, pattern, RegexOptions.IgnoreCase); }
        static string Pair(string id) { var m = VidPid.Match(id); return m.Groups[1].Value + ":" + m.Groups[2].Value; }

        /// <summary>HID usage page and usage, e.g. 000D:0005 = touchpad. The same on every Windows language.</summary>
        static bool Usage(RawDevice d, string page, string usage) { return d.HardwareIds.Any(h => Regex.IsMatch(h, "UP:" + page + "_U:" + usage, RegexOptions.IgnoreCase)); }

        static string HidType(IEnumerable<RawDevice> parts)
        {
            if (parts.Any(d => Usage(d, "000D", "0005"))) return "Touchpad";
            if (parts.Any(d => Usage(d, "000D", "0004"))) return "Touch screen";
            if (parts.Any(d => Usage(d, "000D", "000[12]"))) return "Pen";
            if (parts.Any(d => d.Class == "Keyboard")) return "Keyboard";
            if (parts.Any(d => d.Class == "Mouse")) return "Mouse";
            return null;   // sensors, buttons, the maker's own channels
        }

        static string UsbType(List<RawDevice> parts, RawDevice root)
        {
            Func<string, bool> has = c => parts.Any(d => d.Class.Equals(c, StringComparison.OrdinalIgnoreCase));
            if (has("Camera") || has("Image")) return "Camera";
            string touch = HidType(parts.Where(d => d.Class != "Keyboard" && d.Class != "Mouse")); if (touch != null) return touch;
            if (has("Mouse")) return has("Keyboard") ? "Mouse (with keys)" : "Mouse";
            if (has("Keyboard")) return "Keyboard";
            if (has("Bluetooth")) return "Bluetooth adapter";
            if (has("MEDIA") || has("AudioEndpoint")) return "Audio";
            if (has("DiskDrive")) return "Storage";
            if (has("Net")) return "Network";
            if (has("Biometric")) return "Fingerprint reader";
            if (has("HIDClass")) return "Control device";
            return root.Class.Length == 0 || root.Class == "USB" ? "USB device" : root.Class;
        }

        static readonly string[,] Makers = {
            { "ELAN", "ELAN" }, { "SYN", "Synaptics" }, { "ALP", "Alps" }, { "GXT", "Goodix" }, { "GDIX", "Goodix" }, { "WCOM", "Wacom" }, { "WACF", "Wacom" }, { "MSHW", "Microsoft" },
            { "LEN", "Lenovo" }, { "DLL", "Dell" }, { "HPQ", "HP" }, { "ASU", "ASUS" } };

        static string ChipMaker(string id)
        {
            if (id.StartsWith("VEN_", StringComparison.OrdinalIgnoreCase)) id = id.Substring(4);
            for (int i = 0; i < Makers.GetLength(0); i++) if (id.StartsWith(Makers[i, 0], StringComparison.OrdinalIgnoreCase)) return Makers[i, 1];
            return "";
        }

        // ---------- reading from Windows ----------

        /// <summary>Throws when Windows does not answer (around sleep, for example): the caller tries again.</summary>
        public static DeviceFacts Read()
        {
            var f = new DeviceFacts(); var objects = new Dictionary<string, ManagementObject>(StringComparer.OrdinalIgnoreCase);
            using (var s = new ManagementObjectSearcher("SELECT Name, DeviceID, PNPClass, HardwareID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present = TRUE"))
                foreach (ManagementObject o in s.Get())
                {
                    var r = new RawDevice { Id = Str(o["DeviceID"]), Class = Str(o["PNPClass"]), Name = Str(o["Name"]), HardwareIds = (o["HardwareID"] as string[]) ?? new string[0], Error = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0) };
                    f.Devices.Add(r); objects[r.Id] = o;
                }
            f.Props = d => ReadProps(objects[d.Id]);
            f.Laptop = IsLaptop;
            Each(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID", o =>
            {
                var c = o["UserFriendlyName"] as ushort[];
                if (c != null) f.MonitorNames[MonitorId(o)] = new string(c.Where(x => x != 0).Select(x => (char)x).ToArray());
            });
            Each(@"root\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams", o => { if (IsPanel(Convert.ToInt64(o["VideoOutputTechnology"]))) f.InternalMonitors.Add(MonitorId(o)); });
            Each(@"root\StandardCimv2", "SELECT PnPDeviceID, NdisPhysicalMedium FROM MSFT_NetAdapter", o => f.NetMedia[Str(o["PnPDeviceID"]).ToUpper()] = Convert.ToInt32(o["NdisPhysicalMedium"] ?? 0));
            return f;
        }

        /// <summary>D3DKMDT_VIDEO_OUTPUT_TECHNOLOGY: LVDS, embedded DisplayPort, embedded UDI, "internal".</summary>
        public static bool IsPanel(long technology) { return technology == 6 || technology == 11 || technology == 13 || (technology & 0xFFFFFFFFL) == 0x80000000L; }

        static string MonitorId(ManagementObject o) { string i = Str(o["InstanceName"]); int cut = i.LastIndexOf('_'); return (cut > 0 ? i.Substring(0, cut) : i).ToUpper(); }

        static void Each(string scope, string query, Action<ManagementObject> act)
        {
            try { using (var s = new ManagementObjectSearcher(scope, query)) foreach (ManagementObject o in s.Get()) using (o) act(o); }
            catch { }   // extra detail only; some PCs do not offer it
        }

        static RawProps ReadProps(ManagementObject o)
        {
            var r = new RawProps();
            try
            {
                var inp = o.GetMethodParameters("GetDeviceProperties");
                inp["devicePropertyKeys"] = new[] { "DEVPKEY_Device_BusReportedDeviceDesc", "DEVPKEY_Device_InLocalMachineContainer", "DEVPKEY_Device_DriverProvider", "DEVPKEY_Device_DriverVersion" };
                string maker = "", version = "";
                foreach (var p in (o.InvokeMethod("GetDeviceProperties", inp, null)["deviceProperties"] as ManagementBaseObject[]) ?? new ManagementBaseObject[0])
                {
                    object data; try { data = p["Data"]; } catch (ManagementException) { continue; }   // a property this device does not have
                    switch (Str(p["KeyName"]))
                    {
                        case "DEVPKEY_Device_BusReportedDeviceDesc": r.BusName = Str(data).Trim(); break;
                        case "DEVPKEY_Device_InLocalMachineContainer": r.BuiltIn = data is bool && (bool)data; break;
                        case "DEVPKEY_Device_DriverProvider": maker = Str(data); break;
                        case "DEVPKEY_Device_DriverVersion": version = Str(data); break;
                    }
                }
                r.Driver = (maker + " " + version).Trim();
            }
            catch { }
            return r;
        }

        static bool? laptop;
        /// <summary>By the kind of case the maker entered, or a battery that belongs to the PC (not a UPS).</summary>
        public static bool IsLaptop
        {
            get
            {
                if (laptop.HasValue) return laptop.Value;
                bool yes = false;
                Each(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure", o => { foreach (var t in (o["ChassisTypes"] as ushort[]) ?? new ushort[0]) if (IsLaptopCase(t)) yes = true; });
                if (!yes) Each(@"root\cimv2", "SELECT DeviceID FROM Win32_PnPEntity WHERE Present = TRUE AND PNPClass = 'Battery'", o => { if (Str(o["DeviceID"]).StartsWith(@"ACPI\PNP0C0A", StringComparison.OrdinalIgnoreCase)) yes = true; });
                laptop = yes; return yes;
            }
        }
        /// <summary>SMBIOS case types: portable, laptop, notebook, hand held, sub notebook, tablet, convertible, detachable.</summary>
        public static bool IsLaptopCase(int type) { return type == 8 || type == 9 || type == 10 || type == 11 || type == 14 || type == 30 || type == 31 || type == 32; }

        static string Str(object o) { return o == null ? "" : Convert.ToString(o); }
    }
}
