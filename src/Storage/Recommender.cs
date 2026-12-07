// Storage recommender: suggests a role for each drive and turns what the classifier found into suggestions with
// options, presets (Minimal / Balanced / Aggressive) and a projection of the space each choice frees. It only
// suggests; carrying out a plan is a later phase and always needs the owner's confirmation.
using System;
using System.Collections.Generic;
using System.Linq;

namespace KPSH.Storage
{
    public class DriveRole
    {
        public string Letter, Role, RoleName, Disk = "", Media = "", Bus = "", Reason = "", Warning = "";
        public long Size, Free;
        public bool Fast;   // SSD or NVMe
    }

    public class Suggestion
    {
        public string Id, RuleId = "", Section, Category, Title, Path = "", Why, Risk, Manual = "", Note = "", Drive = "";
        public string Target = "", TargetDrive = "";   // where a move or relocation would put the data
        public List<string> Paths = new List<string>();
        public List<string> Processes = new List<string>();
        public string Key = "";                        // stable between scans: rule + path; used to remember the owner's choices
        public long Bytes = -1;
        public bool NeedsAdmin;
        public DateTime LastUsed;                      // newest last-write time inside (MinValue = unknown)
        public List<RuleAction> Actions = new List<RuleAction>();
        public Dictionary<string, string> ActionTargets = new Dictionary<string, string>();   // move action id -> destination folder
        public Dictionary<string, string> Presets = new Dictionary<string, string>();
        public Dictionary<string, long> Reclaim = new Dictionary<string, long>();

        public string Choice(string preset) { string a; return Presets.TryGetValue(preset, out a) ? a : "keep"; }
        public RuleAction Action(string id) { return Actions.FirstOrDefault(a => a.Id == id); }
        public long ReclaimOf(string actionId) { long v; return Reclaim.TryGetValue(actionId, out v) ? v : 0; }
        /// <summary>The drive an action puts data on (moves and the page file), or "" when it only frees space.</summary>
        public string TargetDriveFor(string actionId)
        {
            string t;
            if (ActionTargets.TryGetValue(actionId, out t) && t.Length >= 2) return t.Substring(0, 2).ToUpperInvariant();
            var a = Action(actionId);
            return a != null && (a.Kind.StartsWith("pagefile") || a.Kind == "move-junction") ? TargetDrive : "";
        }
    }

    public class Recommendation
    {
        public List<DriveRole> Roles = new List<DriveRole>();
        public List<Suggestion> Suggestions = new List<Suggestion>();
        public Dictionary<string, Dictionary<string, long>> Categories = new Dictionary<string, Dictionary<string, long>>();
        public List<string> Notes = new List<string>();
        public int PrefetchDays;   // how far back Windows' Prefetch records go (0 = not collected)
    }

    public static class Recommender
    {
        public const long Gb = 1L << 30;
        public const long OldHddHours = 35000;          // about four years powered on
        public const int RecentGameDays = 60;
        public const long UnusedProgramMin = 200L << 20;

        static RuleAction Keep() { return new RuleAction { Id = "keep", Label = "Keep", Kind = "keep", Reversible = true }; }
        static RuleAction Manual(string label) { return new RuleAction { Id = "manual", Label = label, Kind = "manual", Reversible = true }; }
        static Dictionary<string, string> Presets(string minimal, string balanced, string aggressive)
        {
            return new Dictionary<string, string> { { "minimal", minimal }, { "balanced", balanced }, { "aggressive", aggressive } };
        }

        // ---------- drive roles ----------

        public static List<DriveRole> Roles(RuleCatalog cat, StorageReport report, string presetId, string systemDrive)
        {
            var preset = cat.RolePresets.FirstOrDefault(p => p.Id == presetId);
            var roles = new List<DriveRole>();
            foreach (var disk in report.Disks)
                foreach (var part in disk.Partitions.Where(p => p.Letter.Length == 2))
                {
                    var r = new DriveRole { Letter = part.Letter.ToUpperInvariant(), Media = disk.MediaType ?? "", Bus = disk.BusType ?? "", Size = part.Size,
                                            Disk = (disk.Model ?? "").Trim() + " (" + disk.BusType + " " + disk.MediaType + ")" };
                    long[] s;
                    r.Free = report.DriveSpace.TryGetValue(r.Letter, out s) ? s[1] : part.Free;
                    r.Fast = r.Media == "SSD" || r.Media == "SCM" || r.Bus == "NVMe";
                    AutoRole(r, disk, systemDrive);
                    string fixedRole;
                    if (preset != null && preset.Roles.TryGetValue(r.Letter, out fixedRole))
                    {
                        if (fixedRole != r.Role) r.Reason = "Set by the preset. From the disk alone the suggestion would be: " + cat.RoleName(r.Role) + ".";
                        else r.Reason = "Set by the preset, and it suits the disk: " + r.Reason.Substring(0, 1).ToLowerInvariant() + r.Reason.Substring(1);
                        r.Role = fixedRole;
                    }
                    r.RoleName = cat.RoleName(r.Role);
                    Warn(r, disk);
                    roles.Add(r);
                }
            return roles.OrderBy(r => r.Letter).ToList();
        }

        static void AutoRole(DriveRole r, PhysicalDiskInfo disk, string systemDrive)
        {
            if (r.Letter.Equals(systemDrive, StringComparison.OrdinalIgnoreCase))
            { r.Role = "system"; r.Reason = "Windows is installed here; keep it for Windows and the programs you use most."; }
            else if (r.Fast)
            { r.Role = "apps"; r.Reason = "A fast " + (r.Bus == "NVMe" ? "NVMe " : "") + "SSD: programs and the work you are doing now."; }
            else if (r.Media == "HDD" && disk.Size >= 900L * Gb)
            { r.Role = "games"; r.Reason = "A large hard disk: games you rarely play and backup copies."; }
            else
            { r.Role = "everything"; r.Reason = "A smaller or slower disk: personal files, archives and backup copies."; }
        }

        static void Warn(DriveRole r, PhysicalDiskInfo disk)
        {
            var w = new List<string>();
            if (!string.IsNullOrEmpty(disk.Health) && disk.Health != "Healthy" && disk.Health != "Unknown") w.Add("Windows reports the disk as " + disk.Health + ".");
            if (r.Media == "HDD" && disk.PowerOnHours >= OldHddHours)
                w.Add("An old hard disk: " + disk.PowerOnHours.ToString("N0") + " hours powered on (about " + (disk.PowerOnHours / 8760) + " years).");
            if (disk.ReadErrors > 0) w.Add("It has reported " + disk.ReadErrors + " read errors.");
            if (r.Fast && disk.Wear >= 80) w.Add("The SSD reports " + disk.Wear + " % wear.");
            if (w.Count > 0) r.Warning = string.Join(" ", w) + " Keep a second copy of anything that exists only on this disk.";
        }

        // ---------- suggestions ----------

        public static Recommendation Build(RuleCatalog cat, PathTokens tokens, StorageReport report, Detection det, string rolePreset, DateTime now)
        {
            var rec = new Recommendation();
            string sys = tokens.Values.ContainsKey("SystemDrive") ? tokens.Values["SystemDrive"] : report.Space.SystemDrive;
            rec.Roles = Roles(cat, report, rolePreset, sys);
            rec.Categories = Classifier.Categories(cat, tokens, report, det.Findings);
            int n = 0;
            Func<string> id = () => "s" + (++n);

            // what the rules found (rules marked "group" show one row per drive)
            foreach (var f in Grouped(det.Findings))
            {
                var r = f.Rule;
                var s = new Suggestion
                {
                    Id = id(), RuleId = r.Id, Section = r.Section, Category = r.Category, Title = r.Title, Path = f.Path, Paths = f.Paths,
                    Why = r.Why, Risk = r.Risk, Manual = r.Manual, Note = f.Note, Drive = f.Drive, Bytes = f.Bytes, NeedsAdmin = f.NeedsAdmin,
                    Processes = r.Processes, Actions = r.Actions.Select(Clone).ToList(), Presets = new Dictionary<string, string>(r.Presets),
                    Reclaim = new Dictionary<string, long>(f.Reclaim), TargetDrive = f.TargetDrive, LastUsed = f.LastUsed
                };
                var move = s.Actions.FirstOrDefault(a => a.Kind == "move-junction");
                if (move != null)
                {
                    // two destinations: a fast drive for data in use, the archive drive for data that is rarely opened
                    var fast = RelocationTarget(rec.Roles, sys, f.Bytes);
                    var bulk = ArchiveTarget(rec.Roles, sys, f.Bytes);
                    if (fast == null) { fast = bulk; bulk = null; }
                    if (bulk != null && fast != null && bulk.Letter == fast.Letter) bulk = null;
                    if (fast == null) { s.Note = "No other drive with enough free space."; s.Presets = Presets("keep", "keep", "keep"); s.Actions.Remove(move); }
                    else
                    {
                        string rel = "\\Moved from " + sys.Substring(0, 1) + f.Path.Substring(2);
                        move.Label = "Move to " + fast.Letter + " and link back";
                        s.ActionTargets[move.Id] = fast.Letter + rel;
                        s.TargetDrive = fast.Letter; s.Target = fast.Letter + rel;
                        if (bulk != null)
                        {
                            var arch = Clone(move);
                            arch.Id = move.Id + "-archive"; arch.Label = "Move to " + bulk.Letter + " (archive) and link back";
                            s.Actions.Insert(s.Actions.IndexOf(move) + 1, arch);
                            s.ActionTargets[arch.Id] = bulk.Letter + rel;
                            s.Reclaim[arch.Id] = s.ReclaimOf(move.Id);
                        }
                    }
                }
                if (f.NeedsAdmin) s.Presets = Presets("keep", "keep", "keep");   // nothing to choose until it is measured
                // a preset never picks an action that would free nothing here (e.g. hibernation already reduced)
                foreach (var pr in s.Presets.Keys.ToList())
                {
                    var a = s.Action(s.Presets[pr]);
                    if (a != null && a.Kind != "keep" && a.Kind != "manual" && a.Reclaim > 0 && s.ReclaimOf(a.Id) <= 0) s.Presets[pr] = "keep";
                }
                rec.Suggestions.Add(s);
            }

            // games: recently played on a hard disk, and the same game installed twice
            var roleOf = rec.Roles.ToDictionary(r => r.Letter, r => r, StringComparer.OrdinalIgnoreCase);
            var games = report.Games.Where(g => !IsGameTool(g)).ToList();
            foreach (var g in games)
            {
                if (string.IsNullOrEmpty(g.Folder) || g.Folder.Length < 2) continue;
                DriveRole dr;
                if (!roleOf.TryGetValue(g.Folder.Substring(0, 2), out dr) || dr.Fast) continue;
                if (g.LastPlayed < now.AddDays(-RecentGameDays)) continue;
                bool ssdRoom = rec.Roles.Any(r => r.Fast && !r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase) && r.Free > g.Bytes * 2);
                rec.Suggestions.Add(new Suggestion
                {
                    Id = id(), RuleId = "game-on-hdd", Section = "drives", Category = "games", Title = g.Name + " is on a hard disk", Path = g.Folder, Drive = dr.Letter, Bytes = g.Bytes,
                    Risk = "low", Why = "Played in the last " + RecentGameDays + " days but installed on a hard disk; it loads faster from an SSD." + (ssdRoom ? "" : " No SSD has enough free space for it yet."),
                    Manual = g.Store == "Steam"
                        ? "Steam: add a library folder on an SSD (Settings > Storage), then for each game marked 'on a hard disk': right-click it > Properties > Installed Files > Move install folder."
                        : "Epic Games Launcher: uninstall " + g.Name + " and install it again into a folder on an SSD.",
                    Actions = new List<RuleAction> { Keep(), Manual("Move it to an SSD (by hand)") },
                    Presets = Presets("keep", ssdRoom ? "manual" : "keep", ssdRoom ? "manual" : "keep")
                });
            }
            foreach (var grp in games.Where(g => !string.IsNullOrEmpty(g.Folder)).GroupBy(g => NormalName(g.Name)).Where(x => x.Key.Length > 0 && x.Count() > 1))
            {
                var copies = grp.OrderByDescending(g => g.LastPlayed).ThenByDescending(g => g.Bytes).ToList();
                var extra = copies.Skip(1).ToList();
                var sg = new Suggestion
                {
                    Id = id(), RuleId = "game-duplicate", Section = "drives", Category = "games", Title = copies[0].Name + " is installed " + copies.Count + " times", Path = copies[0].Folder,
                    Paths = copies.Select(g => g.Folder).ToList(), Drive = extra[0].Folder.Substring(0, 2).ToUpperInvariant(), Bytes = extra.Sum(g => g.Bytes), Risk = "low",
                    Why = "The same game is in more than one library. Keeping the copy played most recently (" + copies[0].Folder + ") frees the others.",
                    Manual = "Remove the extra copies of " + copies[0].Name + " through " + string.Join(" / ", copies.Select(g => g.Store).Distinct().ToArray()) + " (Uninstall), not by deleting folders.",
                    Actions = new List<RuleAction> { Keep(), Manual("Remove the extra copies (by hand)") },
                    Presets = Presets("keep", "manual", "manual")
                };
                sg.Reclaim["manual"] = sg.Bytes;
                rec.Suggestions.Add(sg);
            }

            // programs with no record of running
            var admin = report.Admin;
            if (admin != null && admin.Prefetch.Count > 0)
            {
                DateTime oldest = admin.Prefetch.Values.Min();
                rec.PrefetchDays = Math.Max(1, (int)(admin.CollectedAt > oldest ? (admin.CollectedAt - oldest).TotalDays : (now - oldest).TotalDays));
                foreach (var p in report.Programs.Where(p => p.Bytes >= UnusedProgramMin && p.Exes.Count > 0 && p.LastRun == DateTime.MinValue && !string.IsNullOrEmpty(p.Location)))
                {
                    var sp = new Suggestion
                    {
                        Id = id(), RuleId = "unused-program", Section = "programs", Category = "programs", Title = p.Name, Path = p.Location, Drive = p.Location.Substring(0, 2).ToUpperInvariant(), Bytes = p.Bytes,
                        Risk = "medium", Why = "Windows has no record of it running in the last " + rec.PrefetchDays + " days. If you don't need it, uninstall it.",
                        Manual = "Uninstall " + p.Name + " in Settings > Apps > Installed apps (ms-settings:appsfeatures) if you no longer need it.",
                        Actions = new List<RuleAction> { Keep(), Manual("Uninstall it (by hand)") }, Presets = Presets("keep", "keep", "manual")
                    };
                    sp.Reclaim["manual"] = p.Bytes;
                    rec.Suggestions.Add(sp);
                }
            }
            else rec.Notes.Add("Unused programs can be found once 'Administrator details' have been collected (they include Windows' Prefetch records).");

            // old or failing disks: keep a second copy
            foreach (var r in rec.Roles.Where(x => x.Warning.Length > 0))
            {
                long personal = 0;
                Dictionary<string, long> c;
                if (rec.Categories.TryGetValue(r.Letter, out c)) { long v; if (c.TryGetValue("personal", out v)) personal = v; }
                rec.Suggestions.Add(new Suggestion
                {
                    Id = id(), RuleId = "second-copy", Section = "drives", Category = "personal", Title = "Second copy of personal data on " + r.Letter, Path = r.Letter + "\\", Drive = r.Letter, Bytes = personal,
                    Risk = "high", Why = r.Warning,
                    Manual = "Copy personal files that exist only on " + r.Letter + " to another disk or to cloud storage, and check the copy opens.",
                    Actions = new List<RuleAction> { Keep(), Manual("Make a second copy (by hand)") }, Presets = Presets("manual", "manual", "manual")
                });
            }
            foreach (var sg in rec.Suggestions) sg.Key = sg.RuleId + "|" + (sg.Path ?? "").ToLowerInvariant();
            if (report.Disks.All(d => d.PowerOnHours < 0)) rec.Notes.Add("Disk age and wear appear once 'Administrator details' have been collected.");
            return rec;
        }

        /// <summary>Merges the findings of a "group" rule on the same drive (e.g. every Chrome profile's caches) into one.</summary>
        public static List<Finding> Grouped(List<Finding> findings)
        {
            var outp = new List<Finding>();
            var merged = new Dictionary<string, Finding>();
            foreach (var f in findings)
            {
                if (!f.Rule.Group) { outp.Add(f); continue; }
                string key = f.Rule.Id + "|" + f.Drive + "|" + f.NeedsAdmin;
                Finding m;
                if (!merged.TryGetValue(key, out m))
                {
                    m = new Finding { Rule = f.Rule, Drive = f.Drive, Path = f.Path, NeedsAdmin = f.NeedsAdmin, Note = f.Note, Bytes = f.NeedsAdmin ? -1 : 0 };
                    merged[key] = m; outp.Add(m);
                }
                m.Paths.Add(f.Path);
                if (!f.NeedsAdmin) { m.Bytes += f.Bytes; m.Files += f.Files; }
                foreach (var kv in f.Reclaim) { long v; m.Reclaim.TryGetValue(kv.Key, out v); m.Reclaim[kv.Key] = v + kv.Value; }
            }
            foreach (var m in merged.Values.Where(x => x.Paths.Count > 1))
            {
                string common = m.Paths.Aggregate(CommonFolder);
                m.Path = common.Length > 3 ? common : m.Paths[0];
            }
            return outp;
        }

        static string CommonFolder(string a, string b)
        {
            var x = a.Split('\\'); var y = b.Split('\\');
            int n = 0;
            while (n < x.Length && n < y.Length && string.Equals(x[n], y[n], StringComparison.OrdinalIgnoreCase)) n++;
            return string.Join("\\", x.Take(n).ToArray());
        }

        /// <summary>Steam's shared runtimes and tools: installed in every library on purpose, and not games.</summary>
        public static bool IsGameTool(GameInfo g)
        {
            if (g.Store == "Steam" && (g.Id == "228980" || g.Id == "1070560" || g.Id == "1391110" || g.Id == "1628350")) return true;
            string n = (g.Name ?? "").ToLowerInvariant();
            return n.Contains("redistributable") || n.StartsWith("steamworks") || n.StartsWith("steam linux runtime") || n.StartsWith("proton");
        }

        static RuleAction Clone(RuleAction a)
        {
            return new RuleAction { Id = a.Id, Label = a.Label, Kind = a.Kind, Note = a.Note, Reversible = a.Reversible, Reclaim = a.Reclaim };
        }

        /// <summary>The drive for data that is rarely opened: a non-system drive with an archive-type role, a hard disk preferred, never one with a warning.</summary>
        public static DriveRole ArchiveTarget(List<DriveRole> roles, string sys, long bytes)
        {
            return roles.Where(r => !r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase) && r.Warning.Length == 0 && r.Free > Math.Max(bytes, 0) * 2 + 10 * Gb
                                    && (r.Role == "games" || r.Role == "everything" || r.Role == "backup"))
                        .OrderBy(r => r.Fast).ThenByDescending(r => r.Free).FirstOrDefault();
        }

        /// <summary>The drive a relocated folder goes to: a non-system drive with the "apps" role and room to spare, else any non-system drive.</summary>
        public static DriveRole RelocationTarget(List<DriveRole> roles, string sys, long bytes)
        {
            var others = roles.Where(r => !r.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase) && r.Free > Math.Max(bytes, 0) * 2 + 10 * Gb).ToList();
            return others.Where(r => r.Role == "apps").OrderByDescending(r => r.Free).FirstOrDefault()
                ?? others.Where(r => r.Fast).OrderByDescending(r => r.Free).FirstOrDefault()
                ?? others.Where(r => r.Warning.Length == 0).OrderByDescending(r => r.Free).FirstOrDefault();
        }

        static string NormalName(string name)
        {
            return new string((name ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        // ---------- presets and projection ----------

        /// <summary>
        /// Space freed (+) or used (-) on each drive if the chosen actions are carried out. Manual steps are left out
        /// unless includeManual is set, because the app does not do them itself.
        /// </summary>
        public static Dictionary<string, long> Project(IEnumerable<Suggestion> suggestions, Func<Suggestion, string> choice, bool includeManual)
        {
            var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in suggestions)
            {
                string c = choice(s);
                var a = s.Action(c);
                if (a == null || a.Kind == "keep" || (a.Kind == "manual" && !includeManual)) continue;
                long b = s.ReclaimOf(c);
                if (b <= 0 || s.Drive.Length == 0) continue;
                long v; d.TryGetValue(s.Drive, out v); d[s.Drive] = v + b;
                string to = s.TargetDriveFor(c);
                if (to.Length > 0) { d.TryGetValue(to, out v); d[to] = v - b; }
            }
            return d;
        }

        /// <summary>The steps the owner does by hand for the chosen actions, plus general advice.</summary>
        public static List<string> ManualSteps(IEnumerable<Suggestion> suggestions, Func<Suggestion, string> choice)
        {
            var l = new List<string>();
            foreach (var s in suggestions)
            {
                var a = s.Action(choice(s));
                if (a == null || a.Kind == "keep" || string.IsNullOrEmpty(s.Manual)) continue;
                if (!l.Contains(s.Manual)) l.Add(s.Manual);
            }
            l.Add("Optional: to give the system drive more room for good, a partition can be resized in Disk Management, but only into free space directly after it. Back up first.");
            return l;
        }
    }
}
