// The device list on made-up PCs (a laptop and a desktop), the battery report, notices, the wheel filter and the two keyboards.
using System;
using System.Collections.Generic;
using System.Linq;

namespace KPSH.Tests
{
    public static class DeviceTests
    {
        static RawDevice Dev(string id, string cls, string name, params string[] hardware) { return new RawDevice { Id = id, Class = cls, Name = name, HardwareIds = hardware }; }

        static string Show(List<DeviceInfo> l) { return string.Join("; ", l.Select(d => d.Type + (d.BuiltIn ? "*" : "") + "=" + d.Name).ToArray()); }
        static DeviceInfo One(List<DeviceInfo> l, string type) { var m = l.Where(d => d.Type == type).ToList(); Assert.True(m.Count == 1, "exactly one " + type + " in: " + Show(l)); return m[0]; }

        static DeviceFacts Laptop()
        {
            var f = new DeviceFacts { Laptop = true };
            f.Devices.AddRange(new[] {
                // the names are in Chinese on purpose: only ids may decide what a part is
                Dev(@"ACPI\VEN_LEN&DEV_0071\4&1A2B3C4D&0", "Keyboard", "标准 PS/2 键盘"),
                Dev(@"ACPI\LEN0099\4&1A2B3C4D&0", "Mouse", "PS/2 兼容鼠标"),
                Dev(@"ACPI\ELAN0676\1", "HIDClass", "I2C HID 设备"),
                Dev(@"HID\ELAN0676&COL01\5&2F&0&0000", "Mouse", "符合 HID 标准的鼠标", "HID_DEVICE_UP:0001_U:0002"),
                Dev(@"HID\ELAN0676&COL02\5&2F&0&0001", "HIDClass", "符合 HID 标准的触摸板", @"HID\ELAN0676&Col02", "HID_DEVICE_UP:000D_U:0005"),
                Dev(@"HID\ELAN0676&COL03\5&2F&0&0002", "HIDClass", "供应商定义", "HID_DEVICE_UP:FF00_U:0001"),
                Dev(@"HID\VEN_WCOM&DEV_52F4&COL01\5&30&0&0000", "HIDClass", "触摸屏", "HID_DEVICE_UP:000D_U:0004"),
                Dev(@"HID\CONVERTEDDEVICE&COL01\5&31&0&0000", "Keyboard", "HID Keyboard Device", "HID_DEVICE_UP:0001_U:0006"),
                Dev(@"HID\INTC816&COL01\3&32&0&0000", "HIDClass", "sensor", "HID_DEVICE_UP:0020_U:0001"),
                Dev(@"USB\VID_04F2&PID_B6D0\0001", "USB", "USB Composite Device"),
                Dev(@"USB\VID_04F2&PID_B6D0&MI_00\6&1", "Camera", "Integrated Camera"),
                Dev(@"USB\VID_06CB&PID_00BD\abc", "Biometric", "Synaptics UWP WBDI"),
                Dev(@"USB\VID_8087&PID_0026\5&1", "Bluetooth", "Intel(R) Wireless Bluetooth(R)"),
                Dev(@"USB\VID_046D&PID_C52B\5&2", "USB", "USB Composite Device"),
                Dev(@"USB\VID_046D&PID_C52B&MI_01\6&2", "HIDClass", "USB Input Device"),
                Dev(@"HID\VID_046D&PID_C52B&MI_01&COL01\7&2", "Mouse", "HID-compliant mouse", "HID_DEVICE_UP:0001_U:0002"),
                Dev(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0257\4&1", "MEDIA", "Realtek(R) Audio"),
                Dev(@"INTELAUDIO\FUNC_01&VEN_8086&DEV_280B\5&1", "MEDIA", "Intel(R) Display Audio"),
                Dev(@"INTELAUDIO\DSP_CTLR_DEV_A0C8\5&2", "MEDIA", "Intel Smart Sound"),
                Dev(@"ROOT\MEDIA\0000", "MEDIA", "Virtual audio"),
                Dev(@"ROOT\WINDOWSHELLOFACESOFTWAREDRIVER\0000", "Biometric", "Windows Hello Face"),
                Dev(@"PCI\VEN_8086&DEV_A0F0\3&1", "Net", "Intel(R) Wi-Fi 6 AX201"),
                Dev(@"ROOT\NET\0000", "Net", "VPN adapter"),
                Dev(@"DISPLAY\BOE08DF\4&1&0&UID8388688", "Monitor", "通用即插即用监视器"),
                Dev(@"DISPLAY\DEL4108\4&1&0&UID200", "Monitor", "Generic PnP Monitor"),
                Dev(@"ACPI\PNP0C0A\1", "Battery", "Microsoft ACPI-Compliant Control Method Battery") });
            f.InternalMonitors.Add(@"DISPLAY\BOE08DF\4&1&0&UID8388688");
            f.MonitorNames[@"DISPLAY\DEL4108\4&1&0&UID200"] = "DELL U2720Q";
            f.NetMedia[@"PCI\VEN_8086&DEV_A0F0\3&1"] = 9;
            f.Props = d => new RawProps { BusName = d.Id.Contains("C52B") ? "USB Receiver" : d.Id.Contains("B6D0") ? "Integrated Camera" : "", BuiltIn = !d.Id.Contains("C52B"), Driver = "Maker 1.0" };
            return f;
        }

        public static void TestLaptopParts()
        {
            var l = DeviceScan.Build(Laptop());
            foreach (var t in new[] { "Keyboard", "Touchpad", "Touch screen", "Screen", "Camera", "Fingerprint reader", "Bluetooth adapter", "Wi-Fi", "Audio", "Screen audio" })
                Assert.True(One(l, t).BuiltIn, t + " is built in");
            Assert.Equal("ELAN", One(l, "Touchpad").Vendor, "the I2C touchpad, not the PS/2 entry beside it");
            Assert.Equal("Wacom", One(l, "Touch screen").Vendor, "touch screen maker");
            Assert.Equal("Built-in screen", One(l, "Screen").Name, "a panel without a name");
            Assert.True(One(l, "Monitor").Name == "DELL U2720Q" && !One(l, "Monitor").BuiltIn, "an outside monitor");
            Assert.True(One(l, "Mouse").Name == "USB Receiver" && !One(l, "Mouse").BuiltIn && One(l, "Mouse").VidPid == "046D:C52B", "a plugged-in mouse is not built in");
            Assert.Equal(12, l.Count, "nothing else, no software devices: " + Show(l));
        }

        public static void TestOlderLaptopAndProblems()
        {
            var f = new DeviceFacts { Laptop = true };
            f.Devices.Add(Dev(@"ACPI\PNP0303\4&1", "Keyboard", "Standard PS/2 Keyboard"));
            f.Devices.Add(new RawDevice { Id = @"ACPI\SYN1B7F\4&1", Class = "Mouse", Name = "Synaptics TouchPad", Error = 10 });
            var l = DeviceScan.Build(f);
            Assert.Equal("Built-in keyboard", One(l, "Keyboard").Name, "PS/2 keyboard");
            var t = One(l, "Touchpad"); Assert.True(t.Vendor == "Synaptics" && t.Problem && t.Status.Contains("10"), "a touchpad with a driver problem: " + t.Status);
            f.Laptop = false; l = DeviceScan.Build(f);
            Assert.True(One(l, "Keyboard").Name == "Standard PS/2 Keyboard" && !One(l, "Keyboard").BuiltIn && One(l, "Mouse").Name == "Synaptics TouchPad", "on a desktop they are plugged in: " + Show(l));
        }

        public static void TestKindOfPc()
        {
            Assert.True(DeviceScan.IsLaptopCase(9) && DeviceScan.IsLaptopCase(10) && DeviceScan.IsLaptopCase(31), "laptop, notebook, convertible");
            Assert.True(!DeviceScan.IsLaptopCase(3) && !DeviceScan.IsLaptopCase(13) && !DeviceScan.IsLaptopCase(35), "desktop, all-in-one, mini PC");
            Assert.True(DeviceScan.IsPanel(0x80000000L) && DeviceScan.IsPanel(-2147483648L) && DeviceScan.IsPanel(11) && !DeviceScan.IsPanel(10) && !DeviceScan.IsPanel(5), "panel or outside screen");
        }

        public static void TestRealScanAnswers()
        {
            var f = DeviceScan.Read(); var l = DeviceScan.Build(f);   // whatever this PC has; the result is not printed
            Assert.True(f.Devices.Count > 0 && l.All(d => d.Key.Length > 0 && d.Name.Length > 0 && d.Type.Length > 0 && d.Status.Length > 0), "every device has a name, a type and a status");
            Assert.Equal(l.Count, l.Select(d => d.Key).Distinct().Count(), "no device twice");
        }

        public static void TestOneNoticeForADock()
        {
            Func<string, CatalogApp, DeviceInfo> d = (n, a) => new DeviceInfo { Name = n, App = a };
            var app = new CatalogApp("Logi Options+", "x", "Logitech", "x");
            Assert.Equal("Connected: Mouse.", DevicesModule.Notice(new List<DeviceInfo> { d("Mouse", app) }, false), "one, without suggestions");
            Assert.True(DevicesModule.Notice(new List<DeviceInfo> { d("Mouse", app) }, true).Contains("Logi Options+"), "one, with its app");
            string five = DevicesModule.Notice(new List<DeviceInfo> { d("A", null), d("B", null), d("C", null), d("D", null), d("E", null) }, true);
            Assert.Equal("Connected 5 devices: A, B, C and 2 more.", five, "a dock");
        }

        public static void TestBattery()
        {
            string xml = "<?xml version=\"1.0\"?><BatteryReport xmlns=\"http://schemas.microsoft.com/battery/2012\"><Batteries><Battery><Id>X</Id><SerialNumber>SECRET</SerialNumber>" +
                         "<DesignCapacity>57000</DesignCapacity><FullChargeCapacity>45600</FullChargeCapacity><CycleCount>312</CycleCount></Battery></Batteries></BatteryReport>";
            var b = BatteryInfo.Parse(xml);
            Assert.True(b.Count == 1 && b[0].Percent == 80 && b[0].Cycles == 312, "wear and cycles");
            Assert.Equal("Holds 80 % of its first capacity (45.6 of 57.0 Wh), 312 charge cycles", BatteryInfo.HealthText(b), "in words");
            Assert.True(BatteryInfo.Parse("not xml").Count == 0 && BatteryInfo.Parse("<BatteryReport/>").Count == 0, "no report");
            Assert.True(new BatteryHealth { Design = 50000, Full = 51000 }.Percent == 100 && new BatteryHealth { Design = 50000 }.Percent == -1, "a new one, an unknown one");
            Assert.Equal("64 %, on battery, about 2 h 5 min left", BatteryInfo.Describe(64, false, false, 7500), "time left");
            Assert.Equal("80 %, plugged in, not charging", BatteryInfo.Describe(80, true, false, -1), "held at a limit");
        }

        public static void TestWheelFilter()
        {
            var w = new WheelFilter();
            Assert.True(!w.Drop(120, 0) && !w.Drop(120, 20) && w.Drop(-120, 40) && !w.Drop(120, 60) && w.Blocked == 1, "one tick back is dropped");
            Assert.True(w.Drop(-120, 80) && !w.Drop(-120, 100) && !w.Drop(-120, 120), "a real change gets through with its second tick");
            Assert.True(!w.Drop(120, 500), "slow changes are never touched");
            int before = w.Blocked; uint t = 1000; foreach (int d in new[] { 30, 12, -8, -40, 15, -3 }) Assert.True(!w.Drop(d, t += 10), "touchpad step " + d);
            Assert.Equal(before, w.Blocked, "touchpads are left alone");
        }
    }
}
