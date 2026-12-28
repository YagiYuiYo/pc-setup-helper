// Finds the light controllers in a desktop PC, their driver and the maker's own software. Only looks.
// The USB numbers come from OpenRGB's detection lists (https://openrgb.org, GPL-2.0-or-later).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace KPSH
{
    /// <summary>One device as Windows lists it.</summary>
    public class PnpRow
    {
        public string Id, Name, BusName; public int Error;
        public PnpRow(string id, string name, string busName, int error) { Id = id; Name = name; BusName = busName; Error = error; }
    }

    public class LightController
    {
        public string DeviceId, Name, Maker, VidPid, Driver = "", Site;
        public int Error;
        public CatalogApp App;          // null: the software is unknown
        public bool AppInstalled;
        public string DriverText { get { return Error != 0 ? "Problem (code " + Error + ")" : Driver.Length > 0 ? Driver : "Working"; } }
        public string SoftwareText
        {
            get { return App == null ? "Not known" : App.Name + (AppInstalled ? " (installed)" : App.WingetId != null ? " (available)" : " (from " + Site + ")"); }
        }
    }

    public static class LightScan
    {
        class Rule
        {
            public string Vid, Pid, Board, Maker, Name, Site; public CatalogApp App;
            public Rule(string vid, string pid, string board, string maker, string name, CatalogApp app, string site) { Vid = vid; Pid = pid; Board = board; Maker = maker; Name = name; App = app; Site = site; }
        }

        static CatalogApp Pack(string name, string id, string maker, string detect) { return new CatalogApp(name, id, maker, detect); }

        // Board: the rule counts only on a motherboard of that maker, because the chip is also used for other things.
        static readonly Rule[] Rules = {
            new Rule("0B05", "1867|1872|18A3|18A5|18F3|1939|19AF|1AA6|1BED|1B29", null, "ASUS", "ASUS AURA controller", Pack("Armoury Crate", "Asus.ArmouryCrate", "ASUS", "Armoury Crate"), "asus.com"),
            new Rule("1462", "7[0-9A-F]{3}", "Micro-Star|MSI", "MSI", "MSI Mystic Light controller", Pack("MSI Center", "MSI.MSICenter", "MSI", "MSI Center"), "msi.com"),
            new Rule("048D", ".*", "Gigabyte", "GIGABYTE", "GIGABYTE RGB Fusion controller", Pack("GIGABYTE Control Center", null, "GIGABYTE", "GIGABYTE Control Center"), "gigabyte.com"),
            new Rule("26CE", "01A2|01A6", null, "ASRock", "ASRock Polychrome controller", Pack("Polychrome RGB", "ASRock.PolychromeRGB", "ASRock", "Polychrome"), "asrock.com"),
            new Rule("1B1C", "0C[0-9A-F]{2}|1D00|1D04", null, "Corsair", "Corsair light or cooling controller", Pack("CORSAIR iCUE 5", "Corsair.iCUE.5", "Corsair", "iCUE"), "corsair.com"),
            new Rule("1E71", ".*", null, "NZXT", "NZXT controller", Pack("NZXT CAM", "NZXT.CAM", "NZXT", "NZXT CAM"), "nzxt.com"),
            new Rule("0CF2", "7750|A1[0-9A-F]{2}|A200", null, "Lian Li", "Lian Li controller", Pack("L-Connect 3", "LianLi.LConnect3", "Lian Li", "L-Connect"), "lian-li.com"),
            new Rule("0416", "7371|7373", null, "Lian Li", "Lian Li cooler", Pack("L-Connect 3", "LianLi.LConnect3", "Lian Li", "L-Connect"), "lian-li.com"),
            new Rule("2516", "1011|0173|01C9|01CB|1000|004F", null, "Cooler Master", "Cooler Master ARGB controller", Pack("MasterPlus+", null, "Cooler Master", "MasterPlus"), "coolermaster.com"),
            new Rule("264A", "1F[AB][0-9A-F]|2[123][0-9A-F]{2}", null, "Thermaltake", "Thermaltake light controller", Pack("TT RGB Plus", null, "Thermaltake", "TT RGB"), "thermaltake.com") };

        static readonly Regex Usb = new Regex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\", RegexOptions.IgnoreCase);
        static readonly Regex LightName = new Regex(@"\bA?RGB\b|\bLED controller\b|\blighting\b", RegexOptions.IgnoreCase);
        static readonly Regex NotInTheTower = new Regex(@"keyboard|mouse|headset|headphone|webcam|camera|monitor|speaker", RegexOptions.IgnoreCase);

        /// <summary>Picks the light controllers out of what Windows lists.</summary>
        public static List<LightController> Find(IEnumerable<PnpRow> rows, string boardMaker, IEnumerable<string> installed)
        {
            var programs = installed.ToList(); var found = new List<LightController>();
            foreach (var row in rows)
            {
                var m = Usb.Match(row.Id ?? ""); if (!m.Success) continue;
                string vid = m.Groups[1].Value.ToUpper(), pid = m.Groups[2].Value.ToUpper(), own = string.IsNullOrEmpty(row.BusName) ? row.Name ?? "" : row.BusName;
                var rule = Rules.FirstOrDefault(r => r.Vid == vid && Regex.IsMatch(pid, "^(" + r.Pid + ")$") && (r.Board == null || Regex.IsMatch(boardMaker ?? "", r.Board, RegexOptions.IgnoreCase)));
                bool named = LightName.IsMatch(own) && !NotInTheTower.IsMatch(own);
                if (rule == null && !named) continue;
                var c = new LightController { DeviceId = row.Id, VidPid = vid + ":" + pid, Error = row.Error, Maker = rule != null ? rule.Maker : "Not known", Name = named ? own : rule.Name };
                if (rule != null)
                {
                    c.App = rule.App; c.Site = rule.Site;
                    c.AppInstalled = programs.Any(n => n.IndexOf(rule.App.DetectName, StringComparison.OrdinalIgnoreCase) >= 0);
                }
                found.Add(c);
            }
            return found;
        }

        /// <summary>Reads this PC. Takes a second or two: not for the window's own thread.</summary>
        public static List<LightController> Read(out string board)
        {
            string maker = ""; board = "";
            using (var s = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                foreach (ManagementObject o in s.Get()) { maker = Convert.ToString(o["Manufacturer"]); board = (maker + " " + Convert.ToString(o["Product"])).Trim(); }
            var rows = new List<PnpRow>();
            using (var s = new ManagementObjectSearcher("SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present = TRUE AND DeviceID LIKE 'USB\\\\VID%'"))
                foreach (ManagementObject o in s.Get())
                {
                    string id = Convert.ToString(o["DeviceID"]);
                    if (Usb.IsMatch(id)) rows.Add(new PnpRow(id, Convert.ToString(o["Name"]), DevicesModule.BusName(o), Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0)));
                }
            var found = Find(rows, maker, DevicesModule.InstalledProgramNames());
            foreach (var c in found) c.Driver = DevicesModule.DriverOf(c.DeviceId);
            return found;
        }
    }
}
