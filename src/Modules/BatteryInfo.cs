// The laptop's battery: charge from Windows, wear and charge cycles from Windows' own battery report (powercfg).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace KPSH
{
    public class BatteryHealth
    {
        public long Design, Full; public int Cycles;
        /// <summary>How much of its first capacity the battery still holds, or -1 when unknown. New ones can report a little over 100.</summary>
        public int Percent { get { return Design > 0 && Full > 0 ? (int)Math.Min(100, Math.Round(100.0 * Full / Design)) : -1; } }
    }

    public static class BatteryInfo
    {
        static PowerStatus Now { get { return SystemInformation.PowerStatus; } }
        public static bool Present { get { var c = Now.BatteryChargeStatus; return c != BatteryChargeStatus.Unknown && (c & BatteryChargeStatus.NoSystemBattery) == 0; } }
        public static bool OnBattery { get { return Present && Now.PowerLineStatus == PowerLineStatus.Offline; } }
        public static int Charge { get { return (int)Math.Round(Math.Min(1f, Now.BatteryLifePercent) * 100); } }

        public static string ChargeText { get { return Describe(Charge, Now.PowerLineStatus != PowerLineStatus.Offline, (Now.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0, Now.BatteryLifeRemaining); } }

        public static string Describe(int percent, bool pluggedIn, bool charging, int secondsLeft)
        {
            string s = percent + " %, " + (charging ? "charging" : pluggedIn ? "plugged in, not charging" : "on battery");
            if (!pluggedIn && secondsLeft > 0) s += ", about " + (secondsLeft >= 3600 ? secondsLeft / 3600 + " h " : "") + secondsLeft % 3600 / 60 + " min left";
            return s;
        }

        /// <summary>One entry per battery from the XML of "powercfg /batteryreport". Serial numbers in it are not read.</summary>
        public static List<BatteryHealth> Parse(string xml)
        {
            var list = new List<BatteryHealth>();
            try
            {
                foreach (var b in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Battery"))
                {
                    Func<string, long> num = n => { var e = b.Elements().FirstOrDefault(x => x.Name.LocalName == n); long v; return e != null && long.TryParse(e.Value.Trim(), out v) ? v : 0; };
                    var h = new BatteryHealth { Design = num("DesignCapacity"), Full = num("FullChargeCapacity"), Cycles = (int)num("CycleCount") };
                    if (h.Design > 0) list.Add(h);
                }
            }
            catch (System.Xml.XmlException) { }
            return list;
        }

        /// <summary>Asks Windows for the report (no administrator rights needed; it only reads). Takes a second or two: not on the UI thread.</summary>
        public static List<BatteryHealth> Read()
        {
            string f = Path.Combine(Paths.DataDir, "battery-report.xml");
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", "/batteryreport /xml /output \"" + f + "\"") { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi)) if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } }
                return File.Exists(f) ? Parse(File.ReadAllText(f)) : new List<BatteryHealth>();
            }
            catch (Exception ex) { Log.Error("devices", "battery report", ex); return new List<BatteryHealth>(); }
            finally { try { File.Delete(f); } catch { } }
        }

        public static string HealthText(List<BatteryHealth> all)
        {
            if (all == null) return "Reading Windows' battery report...";
            if (all.Count == 0) return "Windows has no figures for this battery.";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Join("\n", all.Select((b, i) => (all.Count > 1 ? "Battery " + (i + 1) + ": " : "") +
                   (b.Percent < 0 ? "Capacity not reported" : "Holds " + b.Percent + " % of its first capacity (" + (b.Full / 1000.0).ToString("0.0", c) + " of " + (b.Design / 1000.0).ToString("0.0", c) + " Wh)") +
                   (b.Cycles > 0 ? ", " + b.Cycles + " charge cycles" : "")).ToArray());
        }
    }
}
