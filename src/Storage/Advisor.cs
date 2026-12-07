// Storage advisor: turns the scan into a recommended plan for this PC. It starts from what is comfortable for the
// owner's habits (apps used every week keep their caches, data in use moves to a fast drive, rarely opened data to
// the archive drive, laptops keep hibernation) and only goes further, step by step, while the system drive would
// still have less free space than the owner's target. It also compares Minimal / Balanced / Aggressive with the
// recommendation, and keeps the owner's own choices between scans. It changes nothing on the PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KPSH.Storage
{
    /// <summary>How this PC is used, from what Windows already records. Nothing is collected beyond the PC.</summary>
    public class Habits
    {
        public DateTime Now = DateTime.Now;
        public bool HasBattery;
        public Dictionary<string, DateTime> Prefetch = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);  // EXE name -> last run
        public HashSet<string> Running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);                          // "chrome.exe"

        public static Habits FromThisPc(StorageReport report)
        {
            var h = new Habits();
            if (report != null && report.Admin != null) h.Prefetch = report.Admin.Prefetch;
            try
            {
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                h.HasBattery = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                               && ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown;
            }
            catch { }
            try { foreach (var p in System.Diagnostics.Process.GetProcesses()) { try { h.Running.Add(p.ProcessName + ".exe"); } catch { } finally { p.Dispose(); } } }
            catch { }
            return h;
        }

        static Regex Pattern(string p)
        {
            return new Regex("^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
        }

        /// <summary>When one of these programs last ran: now if it is running, else Windows' Prefetch record; MinValue if unknown.</summary>
        public DateTime LastUsed(IEnumerable<string> exePatterns)
        {
            var best = DateTime.MinValue;
            foreach (var pat in exePatterns ?? new string[0])
            {
                var re = Pattern(pat);
                if (Running.Any(r => re.IsMatch(r))) return Now;
                foreach (var kv in Prefetch) if (kv.Value > best && re.IsMatch(kv.Key)) best = kv.Value;
            }
            return best;
        }

        /// <summary>True if Windows has any record of when programs ran (Prefetch comes with administrator details).</summary>
        public bool KnowsUsage { get { return Prefetch.Count > 0; } }
    }

    public class Advice
    {
        public Dictionary<string, string> Choice = new Dictionary<string, string>();   // suggestion key -> action id
        public Dictionary<string, string> Reason = new Dictionary<string, string>();   // suggestion key -> why this option
        public HashSet<string> ForTarget = new HashSet<string>();                       // keys raised to reach the target
        public string SystemDrive = "C:";
        public long TargetLow, TargetHigh, FreeNow, FreeAfter;
        public bool MeetsTarget { get { return FreeAfter >= TargetLow; } }
        public List<string> Notes = new List<string>();

        public string ChoiceFor(Suggestion s) { string a; return Choice.TryGetValue(s.Key, out a) ? a : "keep"; }
        public string ReasonFor(Suggestion s) { string a; return Reason.TryGetValue(s.Key, out a) ? a : ""; }
    }

    /// <summary>What one way of choosing (a preset, the recommendation or the owner's plan) would do.</summary>
    public class PlanSummary
    {
        public string Id, Name;
        public Dictionary<string, long> PerDrive = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public long SystemFreed, SystemFreeAfter, Moved;
        public bool MeetsTarget;
        public int Changes, Irreversible, Manual;
        public List<string> AppsToClose = new List<string>();
    }

    /// <summary>The owner's plan: which way of choosing, the free-space target and any options changed by hand. Kept in data\storage-plan.json.</summary>
    public class PlanState
    {
        public string Mode = "recommended";          // recommended, minimal, balanced, aggressive
        public double TargetLowGb = 35, TargetHighGb = 40;
        public Dictionary<string, string> Overrides = new Dictionary<string, string>();   // suggestion key -> action id

        public static string DefaultFile { get { return Path.Combine(KPSH.Paths.DataDir, "storage-plan.json"); } }

        public static PlanState Load(string file)
        {
            var p = new PlanState();
            try
            {
                if (!File.Exists(file)) return p;
                var o = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
                string m = J.Str(o, "mode");
                if (m == "recommended" || RuleCatalog.Presets.Contains(m)) p.Mode = m;
                double lo = o.ContainsKey("targetLowGb") ? J.Dbl(o, "targetLowGb") : p.TargetLowGb, hi = o.ContainsKey("targetHighGb") ? J.Dbl(o, "targetHighGb") : p.TargetHighGb;
                if (lo >= 0 && lo <= 65536) p.TargetLowGb = lo;
                p.TargetHighGb = hi >= p.TargetLowGb && hi <= 65536 ? hi : p.TargetLowGb + 5;
                var ov = J.Obj(o, "overrides");
                if (ov != null) foreach (var kv in ov) if (kv.Value is string) p.Overrides[kv.Key] = (string)kv.Value;
            }
            catch { }
            return p;
        }

        public void Save(string file)
        {
            var o = new Dictionary<string, object> { { "mode", Mode }, { "targetLowGb", TargetLowGb }, { "targetHighGb", TargetHighGb }, { "overrides", Overrides } };
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(o));
        }

        /// <summary>The option the plan uses for a suggestion: the owner's own choice if it still exists, else the mode's.</summary>
        public string ChoiceFor(Suggestion s, Advice advice)
        {
            string a;
            if (Overrides.TryGetValue(s.Key, out a) && s.Action(a) != null) return a;
            return Mode == "recommended" && advice != null ? advice.ChoiceFor(s) : s.Choice(Mode);
        }
    }

    public static class Advisor
    {
        const long Gb = Recommender.Gb;
        public const int CacheWeekDays = 7, RecycleDays = 14, WindowsOldDays = 10, InUseDays = 30;
        public const long MoveMin = 1L << 30;

        static readonly string[] SafeJunk = { "temp-user", "temp-windows", "memory-dump", "small-dumps", "windows-update-cache", "itunes-iphone-temp" };

        public static string Gbs(long bytes) { return (bytes / (double)Gb).ToString(bytes >= 100 * Gb ? "0" : "0.0") + " GB"; }

        /// <summary>The recommended option for every suggestion, raised step by step until the system drive reaches the target.</summary>
        public static Advice Recommend(Recommendation rec, Habits h, string sys, long targetLow, long targetHigh)
        {
            var ad = new Advice { SystemDrive = sys.ToUpperInvariant(), TargetLow = targetLow, TargetHigh = Math.Max(targetHigh, targetLow) };
            var role = rec.Roles.FirstOrDefault(r => r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase));
            ad.FreeNow = role != null ? role.Free : 0;

            foreach (var s in rec.Suggestions)
            {
                string why;
                string c = Comfort(s, rec, h, out why);
                if (s.Action(c) == null) { c = "keep"; }
                var a = s.Action(c);
                // never pick an option that would free nothing here
                if (a != null && a.Kind != "keep" && a.Kind != "manual" && a.Reclaim > 0 && s.ReclaimOf(c) <= 0) { c = "keep"; why = "Nothing to free here at the moment."; }
                ad.Choice[s.Key] = c; ad.Reason[s.Key] = why;
            }

            ad.FreeAfter = ad.FreeNow + SystemGain(rec, ad, sys);
            if (!h.KnowsUsage) ad.Notes.Add("Which apps you use is read from Windows' Prefetch records, which come with 'Administrator details'. Until then, only apps running now count as in use.");
            if (ad.FreeAfter >= targetLow)
            {
                ad.Notes.Add("The recommended options already leave " + Gbs(ad.FreeAfter) + " free on " + ad.SystemDrive + ", within your target of " + Range(ad) + "; nothing riskier is needed.");
                return ad;
            }

            // escalate: the next step up on one item at a time; reversible first, then lower risk, then the larger gain
            while (ad.FreeAfter < targetLow)
            {
                Suggestion best = null; RuleAction bestA = null; long bestGain = 0; int[] bestRank = null;
                foreach (var s in rec.Suggestions.Where(x => x.Drive.Equals(sys, StringComparison.OrdinalIgnoreCase) && x.Bytes >= 0 && x.RuleId != "unused-program"))
                {
                    string cur = ad.Choice[s.Key];
                    var ca = s.Action(cur);
                    if (ca != null && ca.Kind == "manual") continue;
                    var next = s.Actions.Where(a => a.Kind != "keep" && a.Kind != "manual" && SystemGainOf(s, a.Id, sys) > SystemGainOf(s, cur, sys))
                                        .OrderBy(a => s.ReclaimOf(a.Id)).ThenBy(a => a.Reversible ? 0 : 1).FirstOrDefault();
                    if (next == null) continue;
                    long gain = SystemGainOf(s, next.Id, sys) - SystemGainOf(s, cur, sys);
                    var rank = new[] { LastResort(s, next, h) ? 1 : 0, next.Reversible ? 0 : 1, RiskIndex(s.Risk), 0 };
                    if (best == null || Less(rank, bestRank) || (Same(rank, bestRank) && gain > bestGain))
                    { best = s; bestA = next; bestGain = gain; bestRank = rank; }
                }
                if (best == null) break;
                ad.Choice[best.Key] = bestA.Id;
                ad.ForTarget.Add(best.Key);
                ad.Reason[best.Key] = "Needed to reach your target (" + Range(ad) + " free on " + ad.SystemDrive + "). " + bestA.Label + " frees " + Gbs(bestGain) + " more."
                                      + (bestA.Reversible ? "" : " This cannot be undone.");
                ad.FreeAfter += bestGain;
            }
            if (ad.FreeAfter < targetLow)
                ad.Notes.Add("Even with every option the app can carry out, " + ad.SystemDrive + " would have " + Gbs(ad.FreeAfter) + " free, below your target of " + Range(ad)
                             + ". The steps to do by hand (uninstalling programs you don't use, moving games) and a larger partition are what is left.");
            else ad.Notes.Add("To reach your target, " + ad.ForTarget.Count + " option" + (ad.ForTarget.Count == 1 ? " goes" : "s go") + " further than what suits your habits; their reason starts with 'Needed to reach your target'.");
            return ad;
        }

        static string Range(Advice ad)
        {
            return (ad.TargetLow / (double)Gb).ToString("0") + "–" + (ad.TargetHigh / (double)Gb).ToString("0") + " GB";
        }

        static bool LastResort(Suggestion s, RuleAction a, Habits h)
        {
            return a.Kind == "component-resetbase" || a.Kind == "search-disable" || a.Kind == "pagefile-move" || (a.Kind == "hibernate-off" && h.HasBattery);
        }

        static int RiskIndex(string risk) { int i = Array.IndexOf(RuleCatalog.Risks, risk ?? ""); return i < 0 ? 2 : i; }
        static bool Less(int[] a, int[] b) { for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i] < b[i]; return false; }
        static bool Same(int[] a, int[] b) { return !Less(a, b) && !Less(b, a); }

        static long SystemGainOf(Suggestion s, string actionId, string sys)
        {
            var a = s.Action(actionId);
            if (a == null || a.Kind == "keep" || a.Kind == "manual") return 0;
            long b = Math.Max(0, s.ReclaimOf(actionId));
            long g = s.Drive.Equals(sys, StringComparison.OrdinalIgnoreCase) ? b : 0;
            if (s.TargetDriveFor(actionId).Equals(sys, StringComparison.OrdinalIgnoreCase)) g -= b;
            return g;
        }

        static long SystemGain(Recommendation rec, Advice ad, string sys)
        {
            long v;
            return Recommender.Project(rec.Suggestions, ad.ChoiceFor, false).TryGetValue(sys, out v) ? v : 0;
        }

        static string First(Suggestion s) { var a = s.Actions.FirstOrDefault(x => x.Kind != "keep" && x.Kind != "manual"); return a != null ? a.Id : "keep"; }

        /// <summary>The option that suits the owner's habits and this PC, before thinking about the target.</summary>
        static string Comfort(Suggestion s, Recommendation rec, Habits h, out string why)
        {
            if (s.NeedsAdmin) { why = "Its size is not known yet: collect 'Administrator details' first."; return "keep"; }
            string id = s.RuleId;
            int age = s.LastUsed > DateTime.MinValue ? (int)(h.Now - s.LastUsed).TotalDays : -1;

            if (SafeJunk.Contains(id)) { why = "Safe to clean: Windows or the app makes these files again when it needs them."; return First(s); }
            switch (id)
            {
                case "recycle-bin":
                    if (age >= 0 && age < RecycleDays) { why = "You deleted something " + Days(age) + "; it stays in the Recycle Bin for now in case you want it back."; return "keep"; }
                    why = "Nothing has gone into the Recycle Bin for " + RecycleDays + " days or more."; return "empty";
                case "windows-old":
                    if (age >= 0 && age < WindowsOldDays) { why = "Windows was upgraded " + Days(age) + "; keep the old version until you are sure everything works."; return "keep"; }
                    why = "The previous Windows has been unused for more than " + WindowsOldDays + " days; Windows removes it by itself after a few weeks anyway."; return "remove";
                case "armoury-crate-logs":
                    if (s.Bytes >= Gb) { why = "The log has grown to " + Gbs(s.Bytes) + " and grows again; blocking it stops that."; return "block"; }
                    why = "A log file that only the vendor's support uses."; return "delete";
                case "chrome-ai-model":
                    why = "Chrome's on-device AI model. Chrome downloads it again unless the flag in the steps below is turned off."; return "empty";
                case "chrome-cache":
                case "edge-cache":
                case "teams-cache":
                {
                    var used = h.LastUsed(s.Processes);
                    string app = id == "chrome-cache" ? "Chrome" : id == "edge-cache" ? "Edge" : "Teams";
                    if (used > h.Now.AddDays(-CacheWeekDays)) { why = "You used " + app + " " + Days((int)(h.Now - used).TotalDays) + "; its cache makes it faster and would fill up again within days."; return "keep"; }
                    why = used > DateTime.MinValue ? app + " was last used " + Days((int)(h.Now - used).TotalDays) + ", so its cache is not helping." : "No record of " + app + " being used recently, so its cache is not helping.";
                    return "empty";
                }
                case "old-installers":
                    why = "Kept: you may need them to install again. Look through them yourself."; return "keep";
                case "search-index":
                    why = "The index is oversized; Windows rebuilds a smaller one and search keeps working."; return "reset";
                case "windowsapps-orphans":
                    why = "Older versions of Store apps you still have; the current versions are never touched."; return "remove";
                case "component-store":
                    why = "Removes Windows updates that newer ones replaced. Updates can still be uninstalled for now."; return "cleanup";
                case "hibernation":
                    if (h.HasBattery) { why = "This PC has a battery: full hibernation protects your work when the battery runs out."; return "keep"; }
                    why = "A desktop PC: a smaller hibernation file keeps fast start-up but frees space."; return "reduced";
                case "pagefile":
                    why = "Left as it is unless the target needs the space; Windows uses it when memory runs short."; return "keep";
                case "reserved-storage":
                    why = "Left as it is unless the target needs the space; Windows uses it so updates always have room."; return "keep";
                case "game-on-hdd":
                case "game-duplicate":
                case "second-copy":
                    why = s.Why; return s.Choice("balanced");
                case "unused-program":
                    why = "Programs are never uninstalled for you. It is listed so you can decide."; return "keep";
            }

            if (s.Actions.Any(a => a.Kind == "move-junction"))
            {
                if (s.Bytes >= 0 && s.Bytes < MoveMin) { why = "Only " + Gbs(s.Bytes) + "; moving it is not worth the link."; return "keep"; }
                bool hasArchive = s.Action("move-archive") != null;
                var appUsed = h.LastUsed(s.Processes);
                var used = appUsed > s.LastUsed ? appUsed : s.LastUsed;
                int days = used > DateTime.MinValue ? (int)(h.Now - used).TotalDays : -1;
                if (id == "move-phone-backups" && hasArchive) { why = "Backups are rarely opened, so they go to the archive drive."; return "move-archive"; }
                if (days >= 0 && days <= InUseDays) { why = "In use (" + Days(days) + "), so it goes to a fast drive."; return "move"; }
                if (hasArchive) { why = days >= 0 ? "Not opened for " + days + " days, so it goes to the archive drive." : "No record of use, so it goes to the archive drive."; return "move-archive"; }
                why = "Moved to free the system drive."; return "move";
            }
            why = "As in the Balanced preset.";
            return s.Choice("balanced");
        }

        static string Days(int d) { return d <= 0 ? "today" : d == 1 ? "yesterday" : d + " days ago"; }

        // ---------- comparison ----------

        public static PlanSummary Summarise(string id, string name, Recommendation rec, Func<Suggestion, string> choice, string sys, long freeNow, long targetLow)
        {
            var p = new PlanSummary { Id = id, Name = name };
            p.PerDrive = Recommender.Project(rec.Suggestions, choice, false);
            long v;
            p.SystemFreed = p.PerDrive.TryGetValue(sys, out v) ? v : 0;
            p.SystemFreeAfter = freeNow + p.SystemFreed;
            p.MeetsTarget = p.SystemFreeAfter >= targetLow;
            var apps = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in rec.Suggestions)
            {
                string c = choice(s);
                var a = s.Action(c);
                if (a == null || a.Kind == "keep") continue;
                if (a.Kind == "manual") { p.Manual++; continue; }
                if (s.ReclaimOf(c) <= 0 && a.Reclaim > 0) continue;
                p.Changes++;
                if (!a.Reversible) p.Irreversible++;
                if (a.Kind == "move-junction") p.Moved += Math.Max(0, s.ReclaimOf(c));
                foreach (var pr in s.Processes) apps.Add(pr.Replace("*", "").Replace(".exe", ""));
            }
            p.AppsToClose = apps.ToList();
            return p;
        }

        /// <summary>Minimal, Balanced, Aggressive and the recommendation side by side.</summary>
        public static List<PlanSummary> Compare(Recommendation rec, Advice ad)
        {
            var l = new List<PlanSummary>();
            foreach (var pr in RuleCatalog.Presets)
            {
                string p = pr;
                l.Add(Summarise(p, p.Substring(0, 1).ToUpperInvariant() + p.Substring(1), rec, s => s.Choice(p), ad.SystemDrive, ad.FreeNow, ad.TargetLow));
            }
            l.Add(Summarise("recommended", "Recommended", rec, ad.ChoiceFor, ad.SystemDrive, ad.FreeNow, ad.TargetLow));
            return l;
        }
    }
}
