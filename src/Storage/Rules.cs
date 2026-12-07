// Storage rule catalogue: rules\storage-rules.json (see ADR-0003). Rules are data: each has path patterns, how to
// detect what it applies to, a risk level, a plain-language reason and a set of actions with presets. This file
// loads and checks the catalogue and expands path tokens; Classifier.cs applies it to this PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace KPSH.Storage
{
    public class RuleAction
    {
        public string Id, Label, Kind, Note = "";
        public bool Reversible;
        public double Reclaim;          // share of the found size this action frees (0..1)
    }

    public class Rule
    {
        public string Id, Title, Category, Section, Risk, Detect, Why, Manual = "", Files = "", BlockFile = "";
        public List<string> Paths = new List<string>();
        public List<string> Processes = new List<string>();
        public int OlderThanDays;
        public long MinBytes;
        public bool OnlySystemDrive, Group;
        public List<RuleAction> Actions = new List<RuleAction>();
        public Dictionary<string, string> Presets = new Dictionary<string, string>();   // minimal / balanced / aggressive -> action id

        public RuleAction Action(string id) { return Actions.FirstOrDefault(a => a.Id == id); }
        public bool IsBuiltin { get { return Detect.StartsWith("builtin:"); } }
        public string Builtin { get { return IsBuiltin ? Detect.Substring(8) : ""; } }
    }

    public class Named { public string Id, Name; }

    public class RolePreset
    {
        public string Id, Name;
        public Dictionary<string, string> Roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // "C:" -> role id
    }

    public class RuleCatalog
    {
        public static readonly string[] Presets = { "minimal", "balanced", "aggressive" };
        public static readonly string[] Risks = { "safe", "low", "medium", "high" };
        public static readonly string[] Detects = { "folder", "files", "file" };
        public static readonly string[] Builtins = { "search-index", "windowsapps-orphans", "component-store", "hibernation", "pagefile", "reserved-storage" };

        public int Version;
        public List<Named> Categories = new List<Named>();
        public List<Named> Sections = new List<Named>();
        public List<Named> Roles = new List<Named>();
        public List<RolePreset> RolePresets = new List<RolePreset>();
        public List<string> Protected = new List<string>();
        public List<Rule> Rules = new List<Rule>();

        public static string DefaultFile { get { return Path.Combine(Path.Combine(Paths.AppDir, "rules"), "storage-rules.json"); } }

        public string CategoryName(string id) { var c = Categories.FirstOrDefault(x => x.Id == id); return c != null ? c.Name : id; }
        public string SectionName(string id) { var c = Sections.FirstOrDefault(x => x.Id == id); return c != null ? c.Name : id; }
        public string RoleName(string id) { var c = Roles.FirstOrDefault(x => x.Id == id); return c != null ? c.Name : id; }
        public Rule Rule(string id) { return Rules.FirstOrDefault(r => r.Id == id); }

        public static RuleCatalog Load(string file)
        {
            return Parse(File.ReadAllText(file, Encoding.UTF8));
        }

        public static RuleCatalog Parse(string json)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            if (o == null) throw new FormatException("the rule file is not valid JSON");
            var c = new RuleCatalog { Version = (int)J.Num(o, "version") };
            foreach (var x in J.List(o, "categories")) c.Categories.Add(new Named { Id = J.Str(x, "id"), Name = J.Str(x, "name") });
            foreach (var x in J.List(o, "sections")) c.Sections.Add(new Named { Id = J.Str(x, "id"), Name = J.Str(x, "name") });
            foreach (var x in J.List(o, "roles")) c.Roles.Add(new Named { Id = J.Str(x, "id"), Name = J.Str(x, "name") });
            foreach (var x in J.List(o, "rolePresets"))
            {
                var p = new RolePreset { Id = J.Str(x, "id"), Name = J.Str(x, "name") };
                var roles = J.Obj(x, "roles");
                if (roles != null) foreach (var kv in roles) p.Roles[kv.Key] = Convert.ToString(kv.Value);
                c.RolePresets.Add(p);
            }
            c.Protected = J.Strings(o, "protected");
            foreach (var x in J.List(o, "rules"))
            {
                var r = new Rule
                {
                    Id = J.Str(x, "id"), Title = J.Str(x, "title"), Category = J.Str(x, "category"), Section = J.Str(x, "section"),
                    Risk = J.Str(x, "risk"), Detect = J.Str(x, "detect"), Why = J.Str(x, "why"), Manual = J.Str(x, "manual"),
                    Files = J.Str(x, "files"), BlockFile = J.Str(x, "blockFile"),
                    Paths = J.Strings(x, "paths"), Processes = J.Strings(x, "processes"),
                    OlderThanDays = (int)J.Num(x, "olderThanDays"), MinBytes = J.Num(x, "minBytes"), OnlySystemDrive = J.Bool(x, "onlySystemDrive"), Group = J.Bool(x, "group")
                };
                foreach (var a in J.List(x, "actions"))
                    r.Actions.Add(new RuleAction { Id = J.Str(a, "id"), Label = J.Str(a, "label"), Kind = J.Str(a, "kind"), Note = J.Str(a, "note"),
                                                   Reversible = J.Bool(a, "reversible"), Reclaim = J.Dbl(a, "reclaim") });
                var pr = J.Obj(x, "presets");
                if (pr != null) foreach (var kv in pr) r.Presets[kv.Key] = Convert.ToString(kv.Value);
                c.Rules.Add(r);
            }
            return c;
        }

        /// <summary>Problems in the catalogue; empty when it is fine. The app refuses to suggest anything from a broken catalogue.</summary>
        public List<string> Validate()
        {
            var e = new List<string>();
            var ids = new HashSet<string>();
            foreach (var r in Rules)
            {
                string w = "rule '" + r.Id + "': ";
                if (string.IsNullOrEmpty(r.Id) || !ids.Add(r.Id)) e.Add(w + "missing or duplicate id");
                if (string.IsNullOrEmpty(r.Title) || string.IsNullOrEmpty(r.Why)) e.Add(w + "needs a title and an explanation");
                if (!Categories.Any(x => x.Id == r.Category)) e.Add(w + "unknown category " + r.Category);
                if (!Sections.Any(x => x.Id == r.Section)) e.Add(w + "unknown section " + r.Section);
                if (!Risks.Contains(r.Risk)) e.Add(w + "unknown risk " + r.Risk);
                if (r.IsBuiltin ? !Builtins.Contains(r.Builtin) : !Detects.Contains(r.Detect)) e.Add(w + "unknown detect " + r.Detect);
                if (!r.IsBuiltin && r.Paths.Count == 0) e.Add(w + "needs at least one path");
                if (r.Action("keep") == null) e.Add(w + "needs a 'keep' action");
                foreach (var a in r.Actions)
                {
                    if (string.IsNullOrEmpty(a.Label) || string.IsNullOrEmpty(a.Kind)) e.Add(w + "action '" + a.Id + "' needs a label and a kind");
                    if (a.Reclaim < 0 || a.Reclaim > 1) e.Add(w + "action '" + a.Id + "' reclaim must be 0..1");
                }
                foreach (var p in Presets)
                {
                    string a;
                    if (!r.Presets.TryGetValue(p, out a) || r.Action(a) == null) e.Add(w + "preset '" + p + "' must name one of its actions");
                }
            }
            foreach (var p in RolePresets)
                foreach (var role in p.Roles.Values)
                    if (!Roles.Any(x => x.Id == role)) e.Add("role preset '" + p.Id + "': unknown role " + role);
            return e;
        }
    }

    /// <summary>The path tokens of this PC ({UserProfile}, {Temp}...). Tests replace them with temporary folders.</summary>
    public class PathTokens
    {
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Drives = new List<string>();   // fixed drive letters for {AnyDrive}, e.g. "C:"

        public static PathTokens ThisPc(StorageReport report)
        {
            var t = new PathTokens();
            Func<Environment.SpecialFolder, string> sf = f => { try { return Environment.GetFolderPath(f); } catch { return ""; } };
            string win = sf(Environment.SpecialFolder.Windows);
            t.Values["SystemRoot"] = win;
            t.Values["SystemDrive"] = win.Length >= 2 ? win.Substring(0, 2) : "C:";
            t.Values["ProgramData"] = sf(Environment.SpecialFolder.CommonApplicationData);
            t.Values["ProgramFiles"] = Environment.GetEnvironmentVariable("ProgramW6432") ?? sf(Environment.SpecialFolder.ProgramFiles);
            t.Values["ProgramFilesX86"] = sf(Environment.SpecialFolder.ProgramFilesX86);
            t.Values["UserProfile"] = sf(Environment.SpecialFolder.UserProfile);
            t.Values["AppData"] = sf(Environment.SpecialFolder.ApplicationData);
            t.Values["LocalAppData"] = sf(Environment.SpecialFolder.LocalApplicationData);
            t.Values["Temp"] = Path.GetTempPath().TrimEnd('\\');
            t.Values["Documents"] = sf(Environment.SpecialFolder.MyDocuments);
            string dl = "";
            if (report != null) report.Space.ShellFolders.TryGetValue("Downloads", out dl);
            t.Values["Downloads"] = string.IsNullOrEmpty(dl) ? Path.Combine(t.Values["UserProfile"], "Downloads") : dl;
            try { t.Values["UserSid"] = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value; } catch { t.Values["UserSid"] = ""; }
            if (report != null) t.Drives = report.DriveSpace.Keys.ToList();
            return t;
        }

        /// <summary>Replaces the tokens in a pattern. {AnyDrive} gives one pattern per fixed drive. Unknown or empty tokens drop the pattern.</summary>
        public List<string> Expand(string pattern)
        {
            var outp = new List<string>();
            var starts = pattern.Contains("{AnyDrive}") ? Drives.Select(d => pattern.Replace("{AnyDrive}", d)).ToList() : new List<string> { pattern };
            foreach (var s0 in starts)
            {
                string s = s0;
                bool ok = true;
                while (ok)
                {
                    int a = s.IndexOf('{');
                    if (a < 0) break;
                    int b = s.IndexOf('}', a);
                    string v;
                    if (b < 0 || !Values.TryGetValue(s.Substring(a + 1, b - a - 1), out v) || string.IsNullOrEmpty(v)) { ok = false; break; }
                    s = s.Substring(0, a) + v.TrimEnd('\\') + s.Substring(b + 1);
                }
                if (ok) outp.Add(s);
            }
            return outp;
        }

        /// <summary>Expands tokens and * wildcards into the folders or files that exist now.</summary>
        public List<string> Resolve(string pattern)
        {
            var found = new List<string>();
            foreach (var p in Expand(pattern))
            {
                var parts = p.Split('\\');
                var cur = new List<string> { parts[0] + "\\" };
                for (int i = 1; i < parts.Length && cur.Count > 0; i++)
                {
                    if (parts[i].Length == 0) continue;
                    var next = new List<string>();
                    bool last = i == parts.Length - 1;
                    foreach (var dir in cur)
                    {
                        if (parts[i].Contains("*"))
                        {
                            try { next.AddRange(Directory.GetDirectories(dir, parts[i])); } catch { }
                            if (last) try { next.AddRange(Directory.GetFiles(dir, parts[i])); } catch { }
                        }
                        else
                        {
                            string c = Path.Combine(dir, parts[i]);
                            if (Directory.Exists(c) || (last && File.Exists(c)) || (last && Walker.FileSize(c) >= 0)) next.Add(c);
                            else if (!last && IsDenied(dir)) next.Add(c);   // can't look inside: keep the path, the classifier reports it
                        }
                    }
                    cur = next;
                }
                found.AddRange(cur.Where(x => x.Length > 3));
            }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static bool IsDenied(string dir)
        {
            try { Directory.GetFileSystemEntries(dir, "*"); return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }
    }

    /// <summary>Small helpers for the dictionaries JavaScriptSerializer returns.</summary>
    static class J
    {
        public static string Str(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        public static long Num(Dictionary<string, object> o, string k)
        {
            object v; if (o == null || !o.TryGetValue(k, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }
        public static double Dbl(Dictionary<string, object> o, string k)
        {
            object v; if (o == null || !o.TryGetValue(k, out v) || v == null) return 0;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; }
        }
        public static bool Bool(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) && v is bool && (bool)v; }
        public static Dictionary<string, object> Obj(Dictionary<string, object> o, string k) { object v; return o != null && o.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
        public static List<Dictionary<string, object>> List(Dictionary<string, object> o, string k)
        {
            object v; return o != null && o.TryGetValue(k, out v) ? Inventory.JsonList(v) : new List<Dictionary<string, object>>();
        }
        public static List<string> Strings(Dictionary<string, object> o, string k)
        {
            object v; var l = new List<string>();
            if (o == null || !o.TryGetValue(k, out v) || v == null) return l;
            var arr = v as object[];
            if (arr != null) foreach (var x in arr) l.Add(Convert.ToString(x));
            else if (v is System.Collections.ArrayList) foreach (var x in (System.Collections.ArrayList)v) l.Add(Convert.ToString(x));
            else l.Add(Convert.ToString(v));
            return l;
        }
    }
}
