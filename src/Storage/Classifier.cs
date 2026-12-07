// Storage classifier: applies the rule catalogue to this PC (what each rule finds and how big it is) and splits each
// drive's used space into categories. Only reads. Folders a normal user cannot read are measured by the
// administrator step instead (data\storage-admin.json); until then they are reported as "needs administrator details".
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KPSH.Storage
{
    public class Finding
    {
        public Rule Rule;
        public string Path = "", Drive = "", Note = "";
        public List<string> Paths = new List<string>();   // several folders (e.g. old app versions); Path is then their parent
        public long Bytes = -1, Files;                    // -1 = not known yet
        public bool NeedsAdmin;
        public DateTime LastUsed;                         // newest last-write time inside (MinValue = unknown)
        public string TargetDrive = "";                   // for the page file: the partition it would move to
        public Dictionary<string, long> Reclaim = new Dictionary<string, long>();   // action id -> bytes freed on Drive
    }

    public class Detection
    {
        public DateTime At;
        public List<Finding> Findings = new List<Finding>();
        public List<string> AdminPaths = new List<string>();   // rule folders a normal user cannot read
        public List<string> Skipped = new List<string>();      // protected or already-linked paths, for the log
    }

    public static class Classifier
    {
        public const long Gb = 1L << 30;
        public const long ReservedStorageEstimate = 7L * Gb;
        public const long PagefileKeepBytes = 4L * Gb;

        // ---------- detection ----------

        public static Detection Detect(RuleCatalog cat, PathTokens tokens, StorageReport report, ScanProgress p)
        {
            var d = new Detection { At = DateTime.Now };
            var prot = cat.Protected.SelectMany(x => tokens.Expand(x)).ToList();
            string sys = tokens.Values.ContainsKey("SystemDrive") ? tokens.Values["SystemDrive"] : "C:";
            AdminDetails admin = report != null ? report.Admin : null;
            foreach (var r in cat.Rules)
            {
                if (p != null && p.Cancel) break;
                try
                {
                    if (r.IsBuiltin) Builtin(r, tokens, report, admin, prot, d);
                    else PathRule(r, tokens, admin, prot, sys, d, p);
                }
                catch (Exception ex) { Log.Error("storage", "rule " + r.Id, ex); }
            }
            foreach (var f in d.Findings)
            {
                if (f.Drive.Length == 0 && f.Path.Length >= 2) f.Drive = f.Path.Substring(0, 2).ToUpperInvariant();
                foreach (var a in f.Rule.Actions)
                    if (!f.Reclaim.ContainsKey(a.Id)) f.Reclaim[a.Id] = f.Bytes > 0 ? (long)(f.Bytes * a.Reclaim) : 0;
            }
            return d;
        }

        static void PathRule(Rule r, PathTokens tokens, AdminDetails admin, List<string> prot, string sys, Detection d, ScanProgress p)
        {
            Func<string, DateTime, bool> filter = null;
            if (r.Detect == "files")
            {
                DateTime cutoff = DateTime.Now.AddDays(-r.OlderThanDays);
                var pats = r.Files.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(Wild).ToList();
                filter = (name, lw) => (r.OlderThanDays <= 0 || lw < cutoff) && (pats.Count == 0 || pats.Any(x => x.IsMatch(name)));
            }
            foreach (var pattern in r.Paths)
                foreach (var path in tokens.Resolve(pattern))
                {
                    if (IsProtected(path, prot)) { d.Skipped.Add(r.Id + ": protected " + path); continue; }
                    if (r.OnlySystemDrive && !path.StartsWith(sys, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsLink(path)) { d.Skipped.Add(r.Id + ": already a link " + path); continue; }
                    var f = new Finding { Rule = r, Path = path };
                    if (r.Detect == "file")
                    {
                        f.Bytes = Walker.FileSize(path); f.Files = 1;
                        try { f.LastUsed = File.GetLastWriteTime(path); } catch { }
                    }
                    else if (Unreadable(path))
                    {
                        long b;
                        if (admin != null && admin.FolderSizes.TryGetValue(path, out b) && r.Detect == "folder") f.Bytes = b;
                        else { f.NeedsAdmin = true; f.Note = "Needs administrator details to measure."; d.AdminPaths.Add(path); }
                    }
                    else
                    {
                        var m = Walker.MeasureScan(path, p, filter);
                        f.Bytes = m.Bytes; f.Files = m.Files; f.LastUsed = m.LastWrite;
                        if (m.Denied.Count > 0) f.Note = "Some subfolders could not be read; the size may be larger.";
                    }
                    if (!f.NeedsAdmin && (f.Bytes <= 0 || f.Bytes < r.MinBytes)) continue;
                    d.Findings.Add(f);
                }
        }

        static void Builtin(Rule r, PathTokens tokens, StorageReport report, AdminDetails admin, List<string> prot, Detection d)
        {
            string sys = tokens.Values.ContainsKey("SystemDrive") ? tokens.Values["SystemDrive"] : "C:";
            SpaceSettings s = report != null ? report.Space : new SpaceSettings();
            switch (r.Builtin)
            {
                case "search-index":
                {
                    foreach (var path in r.Paths.SelectMany(x => tokens.Expand(x)))
                    {
                        if (!Directory.Exists(path)) continue;
                        var f = new Finding { Rule = r, Path = path };
                        long b;
                        if (!Unreadable(path)) f.Bytes = Walker.Measure(path, null)[0];
                        else if (admin != null && admin.FolderSizes.TryGetValue(path, out b)) f.Bytes = b;
                        else { f.NeedsAdmin = true; f.Note = "Needs administrator details to measure."; d.AdminPaths.Add(path); }
                        if (f.NeedsAdmin || f.Bytes >= r.MinBytes) d.Findings.Add(f);
                    }
                    break;
                }
                case "windowsapps-orphans":
                {
                    string root = r.Paths.SelectMany(x => tokens.Expand(x)).FirstOrDefault() ?? "";
                    if (admin == null)
                    {
                        d.Findings.Add(new Finding { Rule = r, Path = root, NeedsAdmin = true, Note = "Needs administrator details: the folder and the list of registered apps can only be read as administrator." });
                        break;
                    }
                    var orphans = Orphans(admin.WindowsApps, admin.Registered);
                    if (admin.Registered.Count == 0) { d.Skipped.Add(r.Id + ": registered app list is empty, skipped"); break; }
                    if (orphans.Count == 0) break;
                    var f = new Finding { Rule = r, Path = root, Bytes = orphans.Sum(o => o.Bytes), Files = orphans.Count };
                    f.Paths = orphans.Select(o => System.IO.Path.Combine(root, o.Name)).Where(x => !IsProtected(x, prot)).ToList();
                    f.Note = orphans.Count + " old version folder(s).";
                    d.Findings.Add(f);
                    break;
                }
                case "component-store":
                {
                    if (admin == null || string.IsNullOrEmpty(admin.ComponentStore))
                    {
                        d.Findings.Add(new Finding { Rule = r, Path = System.IO.Path.Combine(tokens.Values["SystemRoot"], "WinSxS"), NeedsAdmin = true, Note = "Needs administrator details (DISM analysis)." });
                        break;
                    }
                    var cs = ParseComponentStore(admin.ComponentStore);
                    if (cs == null) break;
                    long cleanup = cs.Cache + (cs.Recommended ? cs.Backups / 2 : 0), resetbase = cs.Cache + cs.Backups;
                    if (resetbase < 256L << 20) break;
                    var f = new Finding { Rule = r, Path = System.IO.Path.Combine(tokens.Values["SystemRoot"], "WinSxS"), Bytes = resetbase,
                                          Note = "Estimated from DISM's analysis (cleanup recommended: " + (cs.Recommended ? "yes" : "no") + ")." };
                    f.Reclaim["keep"] = 0; f.Reclaim["cleanup"] = cleanup; f.Reclaim["resetbase"] = resetbase;
                    d.Findings.Add(f);
                    break;
                }
                case "hibernation":
                {
                    if (s.HiberfilBytes <= 0) break;
                    var f = new Finding { Rule = r, Path = sys + "\\hiberfil.sys", Bytes = s.HiberfilBytes };
                    bool reduced = s.HiberFileType == 1;
                    f.Reclaim["keep"] = 0; f.Reclaim["reduced"] = reduced ? 0 : s.HiberfilBytes / 2; f.Reclaim["off"] = s.HiberfilBytes;
                    if (reduced) f.Note = "Already reduced.";
                    d.Findings.Add(f);
                    break;
                }
                case "pagefile":
                {
                    long bytes = s.PagefileBytes;
                    if (bytes < Gb || report == null) break;
                    bool othersAlready = s.PagingFiles.Any(x => x.Length > 2 && !x.StartsWith(sys, StringComparison.OrdinalIgnoreCase));
                    if (othersAlready && bytes <= PagefileKeepBytes + (512L << 20)) break;   // already small here and the rest elsewhere
                    string target = PagefileTarget(report, sys, bytes);
                    if (target.Length == 0) break;
                    var f = new Finding { Rule = r, Path = sys + "\\pagefile.sys", Bytes = bytes, TargetDrive = target };
                    f.Reclaim["keep"] = 0; f.Reclaim["split"] = Math.Max(0, bytes - PagefileKeepBytes); f.Reclaim["move"] = bytes;
                    f.Note = "Would move to " + target + " (another partition on the same disk).";
                    d.Findings.Add(f);
                    break;
                }
                case "reserved-storage":
                {
                    if (admin == null || string.IsNullOrEmpty(admin.ReservedStorage))
                    {
                        d.Findings.Add(new Finding { Rule = r, Path = sys + "\\", Drive = sys, NeedsAdmin = true, Note = "Needs administrator details (DISM)." });
                        break;
                    }
                    string t = admin.ReservedStorage.ToLowerInvariant();
                    if (t.Contains("disabled") || !t.Contains("enabled")) break;
                    d.Findings.Add(new Finding { Rule = r, Path = sys + "\\", Drive = sys, Bytes = ReservedStorageEstimate, Note = "Size is Windows' usual reservation (about 7 GB)." });
                    break;
                }
            }
        }

        /// <summary>Another lettered data partition on the same physical disk as the system drive with room for the page file.</summary>
        public static string PagefileTarget(StorageReport report, string sys, long bytes)
        {
            var disk = report.Disks.FirstOrDefault(x => x.Partitions.Any(p => p.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase)));
            if (disk == null) return "";
            var best = disk.Partitions
                .Where(p => p.Letter.Length == 2 && !p.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase) && p.Kind == "Data")
                .Select(p => new { p.Letter, Free = report.DriveSpace.ContainsKey(p.Letter) ? report.DriveSpace[p.Letter][1] : p.Free })
                .Where(x => x.Free > bytes * 3)
                .OrderByDescending(x => x.Free).FirstOrDefault();
            return best != null ? best.Letter : "";
        }

        // ---------- WindowsApps ----------

        public class AppFolder { public string Name; public long Bytes; }

        /// <summary>
        /// Folders in WindowsApps that are an older version of a package family that is still registered. A folder whose
        /// name is registered (the current version, frameworks, resources, provisioned packages) is never included, nor a
        /// folder of a family Windows does not know at all, nor anything when the registered list is empty.
        /// </summary>
        public static List<AppFolder> Orphans(List<AppFolder> folders, List<string> registered)
        {
            var result = new List<AppFolder>();
            if (registered == null || registered.Count == 0 || folders == null) return result;
            var reg = new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase);
            var newest = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in registered)
            {
                string fam; Version v;
                if (!ParsePackage(n, out fam, out v)) continue;
                Version old;
                if (!newest.TryGetValue(fam, out old) || v > old) newest[fam] = v;
            }
            foreach (var f in folders)
            {
                if (reg.Contains(f.Name)) continue;
                string fam; Version v, cur;
                if (!ParsePackage(f.Name, out fam, out v)) continue;
                if (!newest.TryGetValue(fam, out cur) || v >= cur) continue;
                result.Add(f);
            }
            return result;
        }

        /// <summary>Package full name = Name_Version_Architecture_ResourceId_PublisherId. Family = Name_PublisherId.</summary>
        public static bool ParsePackage(string fullName, out string family, out Version version)
        {
            family = ""; version = null;
            var parts = (fullName ?? "").Split('_');
            if (parts.Length != 5 || parts[0].Length == 0 || parts[4].Length == 0) return false;
            if (!Version.TryParse(parts[1], out version)) return false;
            family = parts[0] + "_" + parts[4];
            return true;
        }

        // ---------- component store ----------

        public class ComponentStore { public long Actual, Shared, Backups, Cache; public int Reclaimable; public bool Recommended; }

        public static ComponentStore ParseComponentStore(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var c = new ComponentStore();
            bool any = false;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                int i = line.IndexOf(" : ");
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 3).Trim();
                if (k == "Actual Size of Component Store") { c.Actual = Size(v); any = true; }
                else if (k == "Shared with Windows") c.Shared = Size(v);
                else if (k == "Backups and Disabled Features") c.Backups = Size(v);
                else if (k == "Cache and Temporary Data") c.Cache = Size(v);
                else if (k == "Number of Reclaimable Packages") int.TryParse(v, out c.Reclaimable);
                else if (k == "Component Store Cleanup Recommended") c.Recommended = v.StartsWith("Yes", StringComparison.OrdinalIgnoreCase);
            }
            return any ? c : null;
        }

        /// <summary>"2.36 GB", "239.05 MB", "512 KB" -> bytes (DISM's /English output).</summary>
        public static long Size(string v)
        {
            var m = Regex.Match(v ?? "", @"([\d.,]+)\s*(bytes|KB|MB|GB|TB)", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            double n;
            if (!double.TryParse(m.Groups[1].Value.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out n)) return 0;
            switch (m.Groups[2].Value.ToUpperInvariant())
            {
                case "KB": n *= 1024; break;
                case "MB": n *= 1024 * 1024; break;
                case "GB": n *= Gb; break;
                case "TB": n *= 1024.0 * Gb; break;
            }
            return (long)n;
        }

        // ---------- protected paths, links, wildcards ----------

        /// <summary>True when the path is a protected folder, inside one, or contains one (acting on it would touch the protected data).</summary>
        public static bool IsProtected(string path, List<string> protectedPaths)
        {
            var a = path.TrimEnd('\\').Split('\\');
            foreach (var pp in protectedPaths)
            {
                var b = pp.TrimEnd('\\').Split('\\');
                int n = Math.Min(a.Length, b.Length);
                bool same = true;
                for (int i = 0; i < n && same; i++) same = b[i].Contains("*") ? Wild(b[i]).IsMatch(a[i]) : string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase);
                if (same) return true;
            }
            return false;
        }

        static Regex Wild(string pattern)
        {
            return new Regex("^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
        }

        /// <summary>A junction, mount point or symbolic link (OneDrive's cloud folders are reparse points too, but real folders).</summary>
        public static bool IsLink(string path)
        {
            var k = Walker.KindOf(path);
            return k.HasValue && k.Value == EntryKind.Link;
        }

        static bool Unreadable(string dir)
        {
            if (!Directory.Exists(dir)) return false;
            try { Directory.GetFileSystemEntries(dir, "*"); return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }

        // ---------- categories ----------

        /// <summary>
        /// Splits each drive's used space into the catalogue's categories. Folder totals come from the scan; what a rule
        /// found moves into the rule's category (e.g. old temp files from "App data" to "Junk"). Totals are matched to the
        /// used space Windows reports: hard-linked system files counted twice are taken off "Windows", and space the scan
        /// could not see (protected folders, file-system metadata) goes to "Other".
        /// </summary>
        public static Dictionary<string, Dictionary<string, long>> Categories(RuleCatalog cat, PathTokens tokens, StorageReport report, List<Finding> findings)
        {
            var prefixes = CategoryPrefixes(tokens, report);
            string sys = tokens.Values.ContainsKey("SystemDrive") ? tokens.Values["SystemDrive"] : "C:";
            var result = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
            foreach (var drive in report.Drives)
            {
                string letter = drive.Root.Substring(0, 2).ToUpperInvariant();
                var c = cat.Categories.ToDictionary(x => x.Id, x => 0L);
                if (!c.ContainsKey("other")) c["other"] = 0;
                Func<string, string> of = path => CategoryOf(path, prefixes);

                var statPaths = new HashSet<string>(drive.FolderStats.Select(x => x.Path.Length > 3 ? x.Path.TrimEnd('\\') : x.Path), StringComparer.OrdinalIgnoreCase);
                var childSum = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in drive.FolderStats)
                {
                    string parent = Parent(f.Path);
                    if (parent == null) continue;
                    long v; childSum.TryGetValue(parent, out v); childSum[parent] = v + f.Bytes;
                }
                foreach (var f in drive.FolderStats)
                {
                    long kids; childSum.TryGetValue(f.Path, out kids);
                    long own = Math.Max(0, f.Bytes - kids);
                    if (f.Depth == 0)
                    {
                        long ph = drive.BigFiles.Where(b => Parent(b.Path) != null && Parent(b.Path).Equals(f.Path, StringComparison.OrdinalIgnoreCase)
                                                            && IsPageOrHib(System.IO.Path.GetFileName(b.Path))).Sum(b => b.Bytes);
                        ph = Math.Min(ph, own);
                        Add(c, "pagehib", ph); own -= ph;
                    }
                    Add(c, of(f.Path), own);
                }

                foreach (var fd in findings)
                {
                    if (fd.Bytes <= 0 || fd.NeedsAdmin || !fd.Drive.Equals(letter, StringComparison.OrdinalIgnoreCase)) continue;
                    if (fd.Rule.IsBuiltin && fd.Rule.Builtin != "windowsapps-orphans" && fd.Rule.Builtin != "search-index") continue;
                    // the bytes were counted where the scan stopped: the deepest scanned folder that holds the found path
                    string at = fd.Path.TrimEnd('\\');
                    while (at != null && !statPaths.Contains(at)) at = Parent(at);
                    string from = of(at ?? fd.Path), to = fd.Rule.Category;
                    if (from == to || !c.ContainsKey(to)) continue;
                    long move = Math.Min(fd.Bytes, c[from]);
                    c[from] -= move; c[to] += move;
                }

                long used = report.Used(letter);
                if (used > 0)
                {
                    long diff = used - c.Values.Sum();
                    if (diff > 0) c["other"] += diff;
                    else if (diff < 0)
                    {
                        long over = -diff;
                        foreach (var k in letter.Equals(sys, StringComparison.OrdinalIgnoreCase) ? new[] { "windows", "other" } : new[] { "other", "windows" })
                        {
                            if (!c.ContainsKey(k)) continue;
                            long t = Math.Min(over, c[k]); c[k] -= t; over -= t;
                        }
                    }
                }
                result[letter] = c;
            }
            return result;
        }

        static void Add(Dictionary<string, long> c, string k, long v) { if (!c.ContainsKey(k)) k = "other"; c[k] += v; }

        static bool IsPageOrHib(string name)
        {
            return name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) || name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)
                || name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase);
        }

        public static string Parent(string path)
        {
            int i = path.TrimEnd('\\').LastIndexOf('\\');
            if (i < 0 || path.TrimEnd('\\').Length <= 2) return null;
            return i == 2 ? path.Substring(0, 3) : path.Substring(0, i);
        }

        public static List<KeyValuePair<string, string>> CategoryPrefixes(PathTokens tokens, StorageReport report)
        {
            var l = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (pattern, category) => { foreach (var p in tokens.Expand(pattern)) if (p.Length > 2) l.Add(new KeyValuePair<string, string>(p.TrimEnd('\\'), category)); };
            add("{SystemRoot}", "windows");
            add("{SystemRoot}\\Installer", "installers");
            add("{SystemRoot}\\Temp", "junk");
            add("{SystemRoot}\\SoftwareDistribution\\Download", "junk");
            add("{SystemDrive}\\Recovery", "windows");
            add("{SystemDrive}\\$WinREAgent", "windows");
            add("{SystemDrive}\\Windows.old", "junk");
            add("{AnyDrive}\\System Volume Information", "windows");
            add("{AnyDrive}\\$Recycle.Bin", "junk");
            add("{ProgramFiles}", "programs");
            add("{ProgramFilesX86}", "programs");
            add("{ProgramData}", "appdata");
            add("{ProgramData}\\Package Cache", "installers");
            add("{UserProfile}", "personal");
            add("{UserProfile}\\AppData", "appdata");
            add("{Temp}", "junk");
            if (report != null)
            {
                foreach (var v in report.Space.ShellFolders.Values) if (!string.IsNullOrEmpty(v)) l.Add(new KeyValuePair<string, string>(v.TrimEnd('\\'), "personal"));
                foreach (var v in report.Space.OneDriveFolders) if (!string.IsNullOrEmpty(v)) l.Add(new KeyValuePair<string, string>(v.TrimEnd('\\'), "personal"));
                foreach (var pr in report.Programs) if (!string.IsNullOrEmpty(pr.Location)) l.Add(new KeyValuePair<string, string>(pr.Location.TrimEnd('\\'), "programs"));
                foreach (var a in report.StoreApps) if (!string.IsNullOrEmpty(a.Location)) l.Add(new KeyValuePair<string, string>(a.Location.TrimEnd('\\'), "programs"));
                foreach (var g in report.Games)
                {
                    if (!string.IsNullOrEmpty(g.Library)) l.Add(new KeyValuePair<string, string>(g.Library.TrimEnd('\\'), "games"));
                    if (!string.IsNullOrEmpty(g.Folder)) l.Add(new KeyValuePair<string, string>(g.Folder.TrimEnd('\\'), "games"));
                }
            }
            // longest prefix first; a later duplicate of the same path does not override an earlier, more specific entry
            return l.Where(x => x.Key.Length > 2).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                    .OrderByDescending(x => x.Key.Length).ToList();
        }

        public static string CategoryOf(string path, List<KeyValuePair<string, string>> prefixes)
        {
            foreach (var kv in prefixes)
                if (path.Equals(kv.Key, StringComparison.OrdinalIgnoreCase) || path.StartsWith(kv.Key + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return "other";
        }
    }
}
