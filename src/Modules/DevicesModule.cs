// Devices: finds every peripheral, follows plug / unplug live, checks drivers through Windows Update,
// and installs the vendor's official app (via winget, Microsoft's package manager) after the user says yes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace KPSH
{
    public class DeviceInfo
    {
        public string Key, Name, Type, Vendor, VidPid, Status, Driver;
        public bool Problem;
        public CatalogApp App;
        public bool AppInstalled;
    }

    /// <summary>An official vendor app, installed from the winget catalogue.</summary>
    public class CatalogApp
    {
        public string Name, WingetId, Publisher, DetectName;
        public CatalogApp(string name, string id, string publisher, string detect) { Name = name; WingetId = id; Publisher = publisher; DetectName = detect; }
    }

    public class DevicesModule : ModuleBase
    {
        public override string Id { get { return "devices"; } }
        public override string Title { get { return "Devices"; } }
        public override string Summary { get { return "Every peripheral on this PC, updated live as you plug and unplug. Drivers come from Windows Update and vendor apps from the vendor's official package; nothing is installed without your yes."; } }
        public override string Glyph { get { return ""; } }

        // ---------- vendor knowledge ----------
        static readonly Dictionary<string, string> Vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            {"046D","Logitech"},{"1532","Razer"},{"1B1C","Corsair"},{"1038","SteelSeries"},{"0B05","ASUS"},{"045E","Microsoft"},{"054C","Sony"},
            {"0951","Kingston / HyperX"},{"03F0","HP"},{"413C","Dell"},{"17EF","Lenovo"},{"05AC","Apple"},{"04E8","Samsung"},{"046A","Cherry"},
            {"093A","PixArt (mouse chip)"},{"0C45","Sonix (camera chip)"},{"0BDA","Realtek"},{"8087","Intel"},{"13D3","AzureWave (wireless module)"},
            {"0E8D","MediaTek"},{"0FD9","Elgato"},{"0B0E","Jabra"},{"056A","Wacom"},{"04D9","Holtek (keyboard chip)"},{"1B3F","Generalplus"},
            {"258A","Sinowealth (mouse/keyboard chip)"},{"3434","Keychron"},{"0D8C","C-Media (audio chip)"},{"1A86","QinHeng (USB chip)"},{"2109","VIA Labs"}};

        public static CatalogApp AppFor(string vid, string name)
        {
            name = name ?? "";
            switch ((vid ?? "").ToUpper())
            {
                case "046D":
                    if (Regex.IsMatch(name, @"(?i)\bG\d|G HUB|racing|wheel|G29|G920|G923|PRO X|astro")) return new CatalogApp("Logitech G HUB", "Logitech.GHUB", "Logitech", "Logitech G HUB");
                    if (Regex.IsMatch(name, @"(?i)webcam|brio|\bC9\d\d|streamcam|zone|headset")) return new CatalogApp("Logi Tune", "Logitech.LogiTune", "Logitech", "Logi Tune");
                    return new CatalogApp("Logi Options+", "Logitech.OptionsPlus", "Logitech", "Logi Options+");
                case "1532": return new CatalogApp("Razer Synapse 4", "RazerInc.RazerInstaller.Synapse4", "Razer", "Razer Synapse");
                case "1B1C": return new CatalogApp("CORSAIR iCUE 5", "Corsair.iCUE.5", "Corsair", "iCUE");
                case "1038": return new CatalogApp("SteelSeries GG", "SteelSeries.GG", "SteelSeries", "SteelSeries GG");
                case "0B05": return new CatalogApp("Armoury Crate", "Asus.ArmouryCrate", "ASUS", "Armoury Crate");
                case "0FD9": return Regex.IsMatch(name, @"(?i)cam") ? new CatalogApp("Elgato Camera Hub", "Elgato.CameraHub", "Elgato", "Camera Hub")
                                                                    : new CatalogApp("Elgato Control Center", "Elgato.ControlCenter", "Elgato", "Control Center");
                case "0B0E": return new CatalogApp("Jabra Direct", "Jabra.Direct", "Jabra", "Jabra Direct");
                default: return null;
            }
        }

        protected override bool DefaultEnabled { get { return true; } }   // it only looks

        // ---------- state ----------
        List<DeviceInfo> devices = new List<DeviceInfo>();
        readonly List<string> events = new List<string>();
        readonly List<object[]> driverUpdates = new List<object[]>();   // {UpdateID, Title}
        ManagementEventWatcher watcher;
        System.Windows.Forms.Timer debounce;
        bool track, suggest, scanning, scanFailed, firstScan = true;
        string driverStatus = "Not checked yet.";
        public event Action Changed;
        string DeviceLog { get { return Path.Combine(Paths.LogDir, "devices.log"); } }

        protected override void OnInit()
        {
            track = Settings.GetBool("devices.track", true);
            suggest = Settings.GetBool("devices.suggestApps", true);
            debounce = new System.Windows.Forms.Timer { Interval = 1500 };
            debounce.Tick += delegate { debounce.Stop(); Scan(); };
        }

        public readonly HeadsetListener Headset = new HeadsetListener();

        protected override void OnEnable()
        {
            Headset.Start();
            Scan();
            try
            {
                watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent WHERE EventType = 2 OR EventType = 3"));
                watcher.EventArrived += (s, e) => App.OnUi(() => { if (track) { debounce.Stop(); debounce.Start(); } });
                watcher.Start();
            }
            catch (Exception ex) { Log.Error(Id, "plug/unplug watch", ex); }
        }

        protected override void OnDisable()
        {
            Headset.Stop();
            if (watcher != null) { try { watcher.Stop(); watcher.Dispose(); } catch { } watcher = null; }
        }

        public override void Shutdown() { OnDisable(); }

        // ---------- inventory ----------
        public void Scan()
        {
            if (scanning) return;
            scanning = true;
            var t = new Thread(() =>
            {
                List<DeviceInfo> found = null;
                for (int attempt = 1; attempt <= 3 && found == null; attempt++)   // Windows cancels the query when the PC goes to sleep or wakes
                {
                    try { found = Inventory(); }
                    catch (Exception ex) { Log.Error(Id, "scan (attempt " + attempt + " of 3)", ex); if (attempt < 3) Thread.Sleep(3000); }
                }
                App.OnUi(() =>
                {
                    scanning = false; scanFailed = found == null;
                    if (found != null) Apply(found); else App.RaiseStatusChanged();
                });
            });
            t.IsBackground = true; t.Start();
        }

        void Apply(List<DeviceInfo> found)
        {
            var oldKeys = new HashSet<string>(devices.Select(d => d.Key));
            var newKeys = new HashSet<string>(found.Select(d => d.Key));
            if (!firstScan)
            {
                foreach (var d in found.Where(d => !oldKeys.Contains(d.Key)))
                {
                    Event("Connected: " + d.Name + " (" + d.Type + ")");
                    if (suggest && d.App != null && !d.AppInstalled)
                        App.Notify(d.Name + " connected. Its official app, " + d.App.Name + ", can be installed from the Devices page.");
                    else App.Notify("Connected: " + d.Name);
                }
                foreach (var d in devices.Where(d => !newKeys.Contains(d.Key))) Event("Disconnected: " + d.Name);
            }
            else
            {
                Event("Found " + found.Count + " devices.");
                if (Settings.GetBool("devices.firstRunDone", false) == false)
                {
                    Settings.Set("devices.firstRunDone", true);
                    int apps = found.Count(d => d.App != null && !d.AppInstalled);
                    App.Notify("Found " + found.Count + " devices" + (apps > 0 ? "; " + apps + " official app(s) available on the Devices page." : "."));
                }
            }
            firstScan = false;
            devices = found;
            var h = Changed; if (h != null) h();
            App.RaiseStatusChanged();
        }

        void Event(string text)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text;
            events.Insert(0, line); if (events.Count > 50) events.RemoveAt(events.Count - 1);
            try { File.AppendAllText(DeviceLog, line + "\r\n", Encoding.UTF8); } catch { }
            Log.Info(Id, text);
        }

        public static List<DeviceInfo> Inventory()
        {
            var all = new List<ManagementObject>();
            using (var s = new ManagementObjectSearcher("SELECT Name, DeviceID, PNPClass, Manufacturer, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present = TRUE"))
                foreach (ManagementObject o in s.Get()) all.Add(o);

            var classesByVidPid = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var rx = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
            foreach (var o in all)
            {
                var m = rx.Match(Str(o["DeviceID"])); if (!m.Success) continue;
                string k = m.Groups[1].Value + ":" + m.Groups[2].Value;
                HashSet<string> set; if (!classesByVidPid.TryGetValue(k, out set)) classesByVidPid[k] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(Str(o["PNPClass"]));
            }

            var monitorNames = MonitorNames();
            var installed = InstalledProgramNames();
            var list = new List<DeviceInfo>();
            var usbRoot = new Regex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\", RegexOptions.IgnoreCase);
            foreach (var o in all)
            {
                string id = Str(o["DeviceID"]), cls = Str(o["PNPClass"]), name = Str(o["Name"]);
                int err = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0);
                DeviceInfo d = null;
                var m = usbRoot.Match(id);
                if (m.Success && !Regex.IsMatch(name, @"(?i)hub|host controller"))
                {
                    string vid = m.Groups[1].Value.ToUpper(), pid = m.Groups[2].Value.ToUpper();
                    string bus = BusName(o);
                    HashSet<string> classes; classesByVidPid.TryGetValue(vid + ":" + pid, out classes);
                    d = new DeviceInfo { Key = id, Name = string.IsNullOrEmpty(bus) ? name : bus, VidPid = vid + ":" + pid, Type = TypeOf(classes, cls) };
                    string v; d.Vendor = Vendors.TryGetValue(vid, out v) ? v : "Vendor " + vid;
                    d.App = AppFor(vid, d.Name);
                }
                else if (Regex.IsMatch(id, @"^(BTHENUM\\DEV_|BTHLE\\DEV_)", RegexOptions.IgnoreCase))
                    d = new DeviceInfo { Key = id, Name = name, Type = "Bluetooth device", Vendor = "", VidPid = "" };
                else if (cls == "Monitor")
                {
                    string friendly; monitorNames.TryGetValue(id.ToUpper(), out friendly);
                    d = new DeviceInfo { Key = id, Name = string.IsNullOrEmpty(friendly) ? name : friendly, Type = "Monitor", Vendor = id.Split('\\').Length > 1 ? id.Split('\\')[1].Substring(0, Math.Min(3, id.Split('\\')[1].Length)) : "", VidPid = "" };
                }
                if (d == null) continue;
                d.Problem = err != 0;
                d.Status = err == 0 ? "Working" : "Problem (code " + err + ")";
                d.Driver = DriverOf(id);
                if (d.App != null) d.AppInstalled = installed.Any(n => n.IndexOf(d.App.DetectName, StringComparison.OrdinalIgnoreCase) >= 0);
                list.Add(d);
            }
            return list.OrderBy(x => x.Type).ThenBy(x => x.Name).ToList();
        }

        static string TypeOf(HashSet<string> classes, string own)
        {
            if (classes == null) return own;
            if (classes.Contains("Camera") || classes.Contains("Image")) return "Camera";
            if (classes.Contains("Mouse")) return classes.Contains("Keyboard") ? "Mouse (with keys)" : "Mouse";
            if (classes.Contains("Keyboard")) return "Keyboard";
            if (classes.Contains("Bluetooth")) return "Bluetooth adapter";
            if (classes.Contains("MEDIA") || classes.Contains("AudioEndpoint")) return "Audio";
            if (classes.Contains("DiskDrive")) return "Storage";
            if (classes.Contains("Net")) return "Network";
            if (classes.Contains("HIDClass")) return "Input / control device";
            return string.IsNullOrEmpty(own) ? "USB device" : own;
        }

        static string BusName(ManagementObject o)
        {
            try
            {
                var inp = o.GetMethodParameters("GetDeviceProperties");
                inp["devicePropertyKeys"] = new[] { "DEVPKEY_Device_BusReportedDeviceDesc" };
                var outp = o.InvokeMethod("GetDeviceProperties", inp, null);
                var arr = outp["deviceProperties"] as ManagementBaseObject[];
                if (arr != null && arr.Length > 0 && arr[0]["Data"] != null) return Convert.ToString(arr[0]["Data"]).Trim();
            }
            catch { }
            return null;
        }

        static string DriverOf(string deviceId)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT DriverProviderName, DriverVersion FROM Win32_PnPSignedDriver WHERE DeviceID = '" + deviceId.Replace("\\", "\\\\").Replace("'", "\\'") + "'"))
                    foreach (ManagementObject o in s.Get()) return Str(o["DriverProviderName"]) + " " + Str(o["DriverVersion"]);
            }
            catch { }
            return "";
        }

        static Dictionary<string, string> MonitorNames()
        {
            var map = new Dictionary<string, string>();
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var chars = o["UserFriendlyName"] as ushort[]; if (chars == null) continue;
                        string n = new string(chars.Where(c => c != 0).Select(c => (char)c).ToArray());
                        string inst = Str(o["InstanceName"]); int cut = inst.LastIndexOf('_');
                        map[(cut > 0 ? inst.Substring(0, cut) : inst).ToUpper()] = n;
                    }
            }
            catch { }
            return map;
        }

        public static List<string> InstalledProgramNames()
        {
            var names = new List<string>();
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                    using (var k = root.OpenSubKey(path))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                            using (var e = k.OpenSubKey(sub)) { var n = e == null ? null : e.GetValue("DisplayName") as string; if (n != null) names.Add(n); }
                    }
            return names;
        }

        static string Str(object o) { return o == null ? "" : Convert.ToString(o); }

        // ---------- official apps (winget) ----------
        static bool WingetAvailable()
        {
            try
            {
                var psi = new ProcessStartInfo("winget", "--version") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                using (var p = Process.Start(psi)) { p.WaitForExit(15000); return p.ExitCode == 0; }
            }
            catch { return false; }
        }

        /// <summary>Asks first; installs only after the user's yes.</summary>
        public void OfferInstall(DeviceInfo d, Label status) { InstallApp(d, status); }

        void InstallApp(DeviceInfo d, Label status)
        {
            var a = d.App;
            var msg = "Install " + a.Name + " for " + d.Name + "?\n\n" +
                      "Publisher: " + a.Publisher + "\nSource: the publisher's official installer, downloaded through winget (Microsoft's package manager), package " + a.WingetId + ".\n\n" +
                      "By clicking Yes you accept the publisher's licence terms for this app. Windows may also ask for administrator permission.";
            if (MessageBox.Show(msg, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Log.Info(Id, "install declined: " + a.Name); return; }
            status.Text = "Installing " + a.Name + "... (this can take a few minutes)"; status.ForeColor = Theme.Warn;
            Log.Info(Id, "install approved: " + a.Name + " (" + a.WingetId + ")");
            var t = new Thread(() =>
            {
                string result;
                try { result = WingetInstall(a); }
                catch (Exception ex) { Log.Error(Id, "install " + a.Name, ex); result = a.Name + " was not installed: " + ex.Message; }
                App.OnUi(() => { status.Text = result; status.ForeColor = result.EndsWith("installed.") ? Theme.Good : Theme.Bad; Log.Info(Id, result); App.Notify(result); Scan(); });
            });
            t.IsBackground = true; t.Start();
        }

        static string WingetInstall(CatalogApp a)
        {
            if (!WingetAvailable()) return "winget is not available on this PC (install 'App Installer' from the Microsoft Store first).";
            var psi = new ProcessStartInfo("winget", "install --id " + a.WingetId + " --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity")
                      { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd(); p.WaitForExit();
                try { File.AppendAllText(Path.Combine(Paths.LogDir, "installs.log"), DateTime.Now.ToString("s") + "  " + a.WingetId + "  exit " + p.ExitCode + "\r\n" + output + "\r\n", Encoding.UTF8); } catch { }
                return p.ExitCode == 0 ? a.Name + " installed." : a.Name + " was not installed (code " + p.ExitCode + "). Details: logs\\installs.log";
            }
        }

        // ---------- drivers (Windows Update) ----------
        static object Prop(object o, string name) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
        static object Call(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }

        void CheckDrivers(Action done)
        {
            driverStatus = "Checking Windows Update for driver updates... (up to a few minutes)";
            var t = new Thread(() =>
            {
                var found = new List<object[]>(); string status;
                try
                {
                    object session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
                    object searcher = Call(session, "CreateUpdateSearcher");
                    object result = Call(searcher, "Search", "IsInstalled=0 and Type='Driver'");
                    object updates = Prop(result, "Updates");
                    int n = Convert.ToInt32(Prop(updates, "Count"));
                    for (int i = 0; i < n; i++)
                    {
                        object u = updates.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, updates, new object[] { i });
                        object ident = Prop(u, "Identity");
                        found.Add(new object[] { Convert.ToString(Prop(ident, "UpdateID")), Convert.ToString(Prop(u, "Title")) });
                    }
                    status = n == 0 ? "All drivers are up to date (Windows Update, checked " + DateTime.Now.ToString("HH:mm") + ")." : n + " driver update(s) available from Windows Update.";
                }
                catch (Exception ex) { status = "Driver check failed: " + ex.Message; }
                App.OnUi(() => { driverUpdates.Clear(); driverUpdates.AddRange(found); driverStatus = status; Log.Info(Id, status); done(); });
            });
            t.IsBackground = true; t.Start();
        }

        void InstallDrivers()
        {
            if (driverUpdates.Count == 0) return;
            var sb = new StringBuilder("Install these driver updates from Windows Update?\n\n");
            foreach (var u in driverUpdates) sb.Append("- ").Append(u[1]).Append('\n');
            sb.Append("\nWindows will ask for administrator permission. A restart may be needed afterwards.");
            if (MessageBox.Show(sb.ToString(), App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string ps1 = Path.Combine(Paths.ScriptDir, "install-driver-updates.ps1");
            string ids = string.Join(",", driverUpdates.Select(u => (string)u[0]).ToArray());
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\" -Ids " + ids)
                      { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            try { Process.Start(psi); Log.Info(Id, "driver install started: " + driverUpdates.Count + " update(s)"); driverStatus = "Installing driver updates... see logs\\driver-install.log"; }
            catch (Exception ex) { Log.Error(Id, "driver install (administrator permission declined?)", ex); }
        }

        // ---------- status + page ----------
        public override string Status
        {
            get
            {
                if (!Enabled) return "Off";
                if (firstScan) return scanFailed ? "The scan failed. Press Scan again on the Devices page." : "Looking for devices...";
                int problems = devices.Count(d => d.Problem), apps = devices.Count(d => d.App != null && !d.AppInstalled);
                return devices.Count + " devices" + (problems > 0 ? ", " + problems + " with a problem" : ", all working") + (apps > 0 ? ", " + apps + " official app(s) available" : "") + (track ? ", watching plug/unplug" : "");
            }
        }

        public override Control CreatePage()
        {
            var tabs = new SubTabs();
            tabs.Add("Devices", DevicesPage);
            tabs.Add("Headset", HeadsetPage);
            return tabs;
        }

        Control HeadsetPage()
        {
            var p = new PageBuilder();
            p.Header("Headset", HeadsetListener.Name + " (PS version). The app only listens to the headset's USB dongle and never sends it anything.");
            p.Section("Now");
            p.Live(() =>
            {
                if (!Enabled) return "Off (switch on the Devices helper on the Devices tab).";
                if (!Headset.DongleFound) return "Dongle not connected.";
                if (Headset.Status < 0) return "Headset: not reported yet. Switch it off and on once.";
                return "Headset: " + HeadsetListener.Describe(Headset.Status) + "   (reported " + Headset.StatusAt.ToString("d MMM HH:mm") + ")";
            }, () => !Enabled || !Headset.DongleFound ? Theme.Muted : Headset.Status == 1 ? Theme.Good : Headset.Status == 3 ? Theme.Muted : Theme.Warn);
            p.Note("The dongle tells the PC only when the headset's state changes, so the state shown is the last one it reported.");

            p.Section("Battery");
            p.Note("This headset does not report its battery level to the PC, and HyperX's NGENUITY app does not support the PS version. Read the light on the headset instead:\n" +
                   "Solid green: 75-100 %     Blinking green: 25-75 %     Blinking red: 0-25 %\n" +
                   "The beep at 25 % comes from the headset's own firmware. It cannot be moved or silenced from the PC: no HyperX tool offers that for this model.");

            p.Section("Help find a battery signal");
            p.Note("Every message the headset sends is logged. When its light changes, press the matching button below; it adds a note to the same log. " +
                   "After a few days the log shows whether the headset reports battery bands or charging. If it does, a battery display and a 10 % warning sound can be added.");
            p.Buttons("Light: solid green", (Action)(() => HeadsetListener.Mark("light: solid green")),
                      "Light: blinking green", (Action)(() => HeadsetListener.Mark("light: blinking green")),
                      "Light: blinking red", (Action)(() => HeadsetListener.Mark("light: blinking red")));
            p.Buttons("Charging cable plugged in", (Action)(() => HeadsetListener.Mark("charging cable plugged in")),
                      "Charging cable removed", (Action)(() => HeadsetListener.Mark("charging cable removed")),
                      "Show log", (Action)(() => { if (!File.Exists(HeadsetListener.LogFile)) File.WriteAllText(HeadsetListener.LogFile, ""); Process.Start("notepad.exe", "\"" + HeadsetListener.LogFile + "\""); }));

            p.Section("Recent messages");
            var box = new ListBox { Height = 180, Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle };
            Action fill = () =>
            {
                if (box.IsDisposed) return;
                box.BeginUpdate(); box.Items.Clear();
                foreach (var l in HeadsetListener.LastLines(30)) box.Items.Add(l);
                box.EndUpdate();
            };
            fill();
            Action onChange = () => App.OnUi(fill);
            Action onMark = () => App.OnUi(fill);
            Headset.Changed += onChange; HeadsetListener.Marked += onMark;
            box.Disposed += delegate { Headset.Changed -= onChange; HeadsetListener.Marked -= onMark; };
            p.Full(box);
            return p.Panel;
        }

        Control DevicesPage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Toggle("Devices helper", "Scans when the app starts and keeps the list current.", Enabled, v => Enabled = v);
            p.Toggle("Follow plug / unplug", "Updates the list and shows a notice when a device is connected or removed.", track, v => { track = v; Settings.Set("devices.track", v); });
            p.Toggle("Offer official apps for new devices", "When a device with an official app is connected, the notice says so. Nothing is installed without your yes.", suggest, v => { suggest = v; Settings.Set("devices.suggestApps", v); });

            p.Section("Connected devices");
            var lv = p.Table(new[] { "Device", "Type", "Vendor", "Status", "Driver", "Official app" }, new[] { 200, 140, 150, 80, 175, 170 }, 320, 0);
            lv.MultiSelect = false;
            var action = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            Action fill = () =>
            {
                lv.BeginUpdate(); lv.Items.Clear();
                foreach (var d in devices)
                {
                    string app = d.App == null ? "-" : d.AppInstalled ? d.App.Name + " (installed)" : d.App.Name + " (available)";
                    var it = new ListViewItem(new[] { d.Name, d.Type, d.Vendor + (d.VidPid.Length > 0 ? "  " + d.VidPid : ""), d.Status, d.Driver, app }) { Tag = d };
                    if (d.Problem) it.ForeColor = Theme.Bad; else if (d.App != null && !d.AppInstalled) it.ForeColor = Theme.Accent;
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
            };
            fill();
            Changed += () => { if (!lv.IsDisposed) fill(); };
            p.Buttons("Scan again", (Action)Scan,
                      "Install official app for selected device", (Action)(() =>
                      {
                          if (lv.SelectedItems.Count == 0) { action.Text = "Select a device in the list first."; return; }
                          var d = (DeviceInfo)lv.SelectedItems[0].Tag;
                          if (d.App == null) { action.Text = d.Name + " needs no extra app: Windows' own driver handles it."; return; }
                          if (d.AppInstalled) { action.Text = d.App.Name + " is already installed."; return; }
                          InstallApp(d, action);
                      }));
            p.Panel.Controls.Add(action);
            p.Note("Purple = an official app is available. Red = Windows reports a problem with the device's driver. Devices without an app (most mice, keyboards, webcams) work with Windows' built-in drivers.");

            p.Section("Drivers");
            var drv = p.Live(() => driverStatus, () => driverUpdates.Count > 0 ? Theme.Warn : Theme.Text);
            p.Buttons("Check for driver updates", (Action)(() => CheckDrivers(() => { })), "Install available driver updates", (Action)InstallDrivers);

            p.Section("Recent plug / unplug events");
            var ev = new ListBox { Height = 160, Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle };
            Action fillEv = () => { ev.Items.Clear(); foreach (var e in events) ev.Items.Add(e); };
            fillEv(); Changed += () => { if (!ev.IsDisposed) fillEv(); };
            p.Full(ev);
            return p.Panel;
        }
    }
}
