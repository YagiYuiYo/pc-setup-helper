// Storage script writer: turns the owner's plan into one PowerShell 5.1 script (ADR-0003). The same script is the dry
// run (-WhatIf: measures and reports, changes nothing, needs no administrator) and the real run (asks Y/N before each
// step, logs everything and writes an undo journal). The script is pure ASCII; any path with other characters is
// stored as Base64 UTF-8 and decoded at run time, so Chinese folder names survive Windows PowerShell 5.1.
// Safety, again at run time: protected folders are refused, Store app folders are checked against the installed list
// (and skipped if it cannot be read), ownership is taken with SIDs, and moved folders keep their original as
// "<name>.__old" until the copy is checked and the link works; a file is never deleted while it is the only copy.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace KPSH.Storage
{
    public class ScriptStep
    {
        public string Title = "", Action = "", Kind = "", Body = "", Note = "", Drive = "";
        public string Detail;   // shown after the title when the step runs; null = size and whether it can be undone
        public long Bytes;
        public bool NeedsAdmin, Reversible;
    }

    public class ScriptPlan
    {
        public List<ScriptStep> Steps = new List<ScriptStep>();
        public List<string> Manual = new List<string>();
        public List<string> Skipped = new List<string>();   // chosen but left out, with the reason
        public bool NeedsAdmin { get { return Steps.Any(s => s.NeedsAdmin); } }
        public long Bytes { get { return Steps.Sum(s => Math.Max(0, s.Bytes)); } }
    }

    public static class ScriptWriter
    {
        /// <summary>The steps the script will contain, in section order, for the chosen options.</summary>
        public static ScriptPlan Plan(RuleCatalog cat, PathTokens tokens, StorageReport report, Recommendation rec, Func<Suggestion, string> choice)
        {
            var plan = new ScriptPlan();
            var prot = cat.Protected.SelectMany(x => tokens.Expand(x)).ToList();
            string profile; tokens.Values.TryGetValue("UserProfile", out profile);
            string sys = tokens.Values.ContainsKey("SystemDrive") ? tokens.Values["SystemDrive"] : (report != null ? report.Space.SystemDrive : "C:");
            var order = cat.Sections.Select(x => x.Id).ToList();
            foreach (var s in rec.Suggestions.OrderBy(x => order.IndexOf(x.Section) < 0 ? 99 : order.IndexOf(x.Section)).ThenByDescending(x => x.ReclaimOf(choice(x))))
            {
                string c = choice(s);
                var a = s.Action(c);
                if (a == null || a.Kind == "keep") continue;
                if (a.Kind == "manual") { if (s.Manual.Length > 0 && !plan.Manual.Contains(s.Manual)) plan.Manual.Add(s.Manual); continue; }
                if (s.NeedsAdmin) { plan.Skipped.Add(s.Title + ": its size is not known yet (needs administrator details)."); continue; }
                var paths = (s.Paths.Count > 0 ? s.Paths : new List<string> { s.Path }).Where(p => !string.IsNullOrEmpty(p)).ToList();
                if (paths.Any(p => Classifier.IsProtected(p, prot)) && a.Kind != "remove-folders")
                { plan.Skipped.Add(s.Title + ": a protected folder; never acted on."); continue; }
                if (a.Kind == "remove-folders") paths = paths.Where(p => !Classifier.IsProtected(p, prot)).ToList();

                var rule = cat.Rule(s.RuleId);
                var st = new ScriptStep { Title = s.Title, Drive = s.Drive, Action = a.Label, Kind = a.Kind, Bytes = s.ReclaimOf(c), Reversible = a.Reversible, Note = a.Note };
                bool userLevel = !string.IsNullOrEmpty(profile) && paths.Count > 0 && paths.All(p => Under(p, profile));
                st.NeedsAdmin = !userLevel;
                string apps = Arr(s.Processes);
                string body = null;
                switch (a.Kind)
                {
                    case "delete-files":
                        body = "Remove-OldFiles -Paths " + Arr(paths) + " -Patterns " + Arr(Patterns(rule)) + " -Days " + (rule != null ? rule.OlderThanDays : 0) + " -Apps " + apps; break;
                    case "delete-files-block":
                    {
                        string block = rule != null && rule.BlockFile.Length > 0 ? tokens.Expand(rule.BlockFile).FirstOrDefault() : null;
                        body = "Remove-OldFiles -Paths " + Arr(paths) + " -Patterns " + Arr(Patterns(rule)) + " -Days 0 -Apps " + apps;
                        if (!string.IsNullOrEmpty(block)) body += "\r\n    Block-File -Path " + Q(block);
                        break;
                    }
                    case "delete-file":
                    case "empty-folder":
                        body = "Clear-Paths -Paths " + Arr(paths) + " -KeepFolder:$" + (a.Kind == "empty-folder" ? "true" : "false") + " -Apps " + apps; break;
                    case "recycle-empty":
                        body = "Clear-Bin -Drive " + Q((s.Drive.Length > 0 ? s.Drive : paths[0]).Substring(0, 1)); st.NeedsAdmin = false; break;
                    case "remove-folder":
                        body = "Remove-OwnedTree -Paths " + Arr(paths); st.NeedsAdmin = true; break;
                    case "recycle-files":
                        body = "Send-ToBin -Paths " + Arr(paths) + " -Patterns " + Arr(Patterns(rule)) + " -Days " + (rule != null ? rule.OlderThanDays : 0); break;
                    case "search-reset": body = "Reset-SearchIndex"; st.NeedsAdmin = true; break;
                    case "search-disable": body = "Disable-Search"; st.NeedsAdmin = true; break;
                    case "remove-folders":
                        if (paths.Count == 0) { plan.Skipped.Add(s.Title + ": no folders left after the protection check."); continue; }
                        body = "Remove-OldAppVersions -Root " + Q(s.Path) + " -Folders " + Arr(paths); st.NeedsAdmin = true; break;
                    case "component-cleanup": body = "Invoke-ComponentCleanup"; st.NeedsAdmin = true; break;
                    case "component-resetbase": body = "Invoke-ComponentCleanup -ResetBase"; st.NeedsAdmin = true; break;
                    case "hibernate-reduced":
                    case "hibernate-off":
                        body = "Set-Hibernation -To " + Q(a.Kind == "hibernate-off" ? "off" : "reduced") + " -Before " + Q(HiberText(report)); st.NeedsAdmin = true; break;
                    case "pagefile-split":
                    case "pagefile-move":
                    {
                        string to = s.TargetDriveFor(c);
                        if (to.Length == 0) { plan.Skipped.Add(s.Title + ": no other drive for the page file."); continue; }
                        body = "Set-PageFile -Sys " + Q(sys) + " -Target " + Q(to) + " -KeepMb " + (a.Kind == "pagefile-split" ? 4096 : 0); st.NeedsAdmin = true; break;
                    }
                    case "reserved-off": body = "Disable-ReservedStorage"; st.NeedsAdmin = true; break;
                    case "move-junction":
                    {
                        string target;
                        if (!s.ActionTargets.TryGetValue(c, out target)) target = s.Target;
                        if (string.IsNullOrEmpty(target) || paths.Count != 1) { plan.Skipped.Add(s.Title + ": no destination."); continue; }
                        body = "Move-WithLink -Source " + Q(paths[0]) + " -Target " + Q(target) + " -Apps " + apps;
                        st.NeedsAdmin = !userLevel;
                        break;
                    }
                    default:
                        plan.Skipped.Add(s.Title + ": '" + a.Label + "' is not supported by the script yet."); continue;
                }
                st.Body = body;
                if (s.Manual.Length > 0 && !plan.Manual.Contains(s.Manual)) plan.Manual.Add(s.Manual);
                plan.Steps.Add(st);
            }
            // the same item on several drives (e.g. each drive's Recycle Bin): name the drive
            foreach (var g in plan.Steps.GroupBy(x => x.Title).Where(g => g.Count() > 1))
                foreach (var st in g) if (st.Drive.Length > 0) st.Title += " on " + st.Drive;
            return plan;
        }

        static bool Under(string path, string folder)
        {
            return path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static List<string> Patterns(Rule r)
        {
            return r == null || r.Files.Length == 0 ? new List<string>() : r.Files.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        static string HiberText(StorageReport report)
        {
            if (report == null) return "unknown";
            if (report.Space.HibernateEnabled == 0) return "off";
            return report.Space.HiberFileType == 1 ? "reduced" : report.Space.HiberFileType == 2 ? "full" : "unknown";
        }

        /// <summary>A PowerShell string literal: single-quoted if plain ASCII, else decoded from Base64 UTF-8.</summary>
        public static string Q(string s)
        {
            s = s ?? "";
            if (s.All(ch => ch >= 32 && ch < 127)) return "'" + s.Replace("'", "''") + "'";
            return "(U '" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "')";
        }

        static string Arr(IEnumerable<string> items) { return "@(" + string.Join(", ", items.Select(Q).ToArray()) + ")"; }

        /// <summary>Text for comments: non-ASCII characters become '?', line breaks become spaces.</summary>
        public static string Ascii(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s ?? "") sb.Append(ch == '\r' || ch == '\n' ? ' ' : ch >= 32 && ch < 127 ? ch : '?');
            return sb.ToString();
        }

        static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            return Math.Max(0, b / 1024) + " KB";
        }

        /// <summary>The plan script, ASCII with CRLF line ends.</summary>
        public static string Write(ScriptPlan plan, RuleCatalog cat, PathTokens tokens, string logDir, DateTime made)
        {
            var head = new List<string>
            {
                "PC Setup Helper - storage plan made " + made.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ". Developed by Katherina X. Kexin, GPL-3.0.",
                "Read it before running. It asks Y/N before every step; nothing happens without your answer.",
                "  Dry run (changes nothing, needs no administrator):  powershell -NoProfile -ExecutionPolicy Bypass -File <this file> -WhatIf",
                "  Real run: open PowerShell as administrator, then:    powershell -NoProfile -ExecutionPolicy Bypass -File <this file>",
                "Administrator needed: " + (plan.NeedsAdmin ? "yes" : "no") + ". Estimated space freed: " + Size(plan.Bytes) + ".",
                "A moved folder's original is deleted only after the copy has been checked and the link works; nothing is deleted while it is the only copy."
            };
            return Compose(head, plan, cat.Protected.SelectMany(x => tokens.Expand(x)).ToList(), logDir, "Storage plan", "storage-journal-");
        }

        static string Compose(List<string> head, ScriptPlan plan, List<string> prot, string logDir, string planName, string journalPrefix)
        {
            var sb = new StringBuilder();
            Action<string> L = x => sb.Append(x).Append("\r\n");
            foreach (var h in head) L("# " + Ascii(h));
            L("#");
            for (int i = 0; i < plan.Steps.Count; i++)
                L("# Step " + (i + 1) + ": " + Ascii(plan.Steps[i].Title) + " - " + Ascii(plan.Steps[i].Action) + " (" + Ascii(DetailOf(plan.Steps[i])) + ")");
            foreach (var m in plan.Manual) L("# By hand: " + Ascii(m));
            L("");
            L("[CmdletBinding(SupportsShouldProcess = $true)]");
            L("param([switch]$Yes, [switch]$Pause, [string]$Stamp = '', [string]$LogDir = " + Q(logDir) + ")");
            L("");
            L("$Dry = [bool]$WhatIfPreference");
            L("$WhatIfPreference = $false");
            L("$Total = " + plan.Steps.Count);
            L("$NeedsAdmin = $" + (plan.NeedsAdmin ? "true" : "false"));
            L("$PlanName = " + Q(planName));
            L("$JournalPrefix = " + Q(journalPrefix));
            L("function U([string]$b) { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b)) }");
            L("$Protected = " + Arr(prot));
            sb.Append(Library.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            L("");
            L("Start-Plan");
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                var st = plan.Steps[i];
                L("");
                L("Invoke-Step " + (i + 1) + " " + Q(st.Title + " - " + st.Action) + " " + Q(DetailOf(st)) + " {");
                foreach (var line in st.Body.Replace("\r\n", "\n").Split('\n')) L("    " + line.Trim());
                L("}");
            }
            L("");
            L("Stop-Plan " + Arr(plan.Manual));
            return sb.ToString();
        }

        static string DetailOf(ScriptStep st)
        {
            return st.Detail ?? "about " + Size(st.Bytes) + (st.Reversible ? "" : ", cannot be undone") + (st.Note.Length > 0 ? ". " + st.Note : "");
        }

        // ---------- undo: a second script built from a run's journal ----------

        /// <summary>The entries of a journal file (one JSON object per line); broken lines are skipped.</summary>
        public static List<Dictionary<string, object>> ReadJournal(string file)
        {
            var l = new List<Dictionary<string, object>>();
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            foreach (var line in System.IO.File.ReadAllLines(file, Encoding.UTF8))
            {
                if (line.Trim().Length == 0) continue;
                try { var o = js.Deserialize<Dictionary<string, object>>(line.Trim().TrimStart('﻿')); if (o != null) l.Add(o); } catch { }
            }
            return l;
        }

        /// <summary>Steps that put back what a run changed, newest first. What cannot be undone is listed as a note.</summary>
        public static ScriptPlan UndoPlan(List<Dictionary<string, object>> entries, string userProfile)
        {
            var plan = new ScriptPlan();
            var gone = new SortedSet<string>();
            int toBin = 0;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var e = entries[i];
                string kind = J.Str(e, "kind"), path = J.Str(e, "path"), source = J.Str(e, "source");
                var st = new ScriptStep { Kind = kind, Reversible = true, NeedsAdmin = true, Detail = "undo" };
                switch (kind)
                {
                    case "move-junction":
                        st.Title = "Bring back " + source; st.Action = "copy back from " + J.Str(e, "target");
                        st.Bytes = J.Num(e, "bytes"); st.Detail = "about " + Size(st.Bytes);
                        st.Body = "Undo-Move -Source " + Q(source) + " -Target " + Q(J.Str(e, "target")) + " -Old " + Q(J.Str(e, "old")) + " -Apps " + Arr(J.Strings(e, "apps"));
                        st.NeedsAdmin = !(userProfile.Length > 0 && Under(source, userProfile));
                        break;
                    case "hibernation":
                        st.Title = "Hibernation"; st.Action = "back to " + J.Str(e, "before");
                        st.Body = "Undo-Hibernation -Before " + Q(J.Str(e, "before")); break;
                    case "pagefile":
                        st.Title = "Page file"; st.Action = "back to the earlier settings"; st.Detail = "needs a restart";
                        st.Body = "Undo-PageFile -Automatic:$" + (J.Bool(e, "automatic") ? "true" : "false") + " -Before " + Q(J.Str(e, "before")); break;
                    case "search-disable":
                        st.Title = "Windows Search"; st.Action = "back to " + J.Str(e, "before");
                        st.Body = "Undo-SearchDisable -Before " + Q(J.Str(e, "before")); break;
                    case "reserved-storage":
                        st.Title = "Reserved storage"; st.Action = "turn it back on"; st.Body = "Enable-ReservedStorage"; break;
                    case "block-file":
                        st.Title = "Unblock " + path; st.Action = "delete the empty block file"; st.Body = "Undo-Block -Path " + Q(path);
                        st.NeedsAdmin = !(userProfile.Length > 0 && Under(path, userProfile)); break;
                    case "to-recycle-bin": toBin++; continue;
                    case "search-reset": plan.Manual.Add("The search index was rebuilt; there is nothing to undo."); continue;
                    case "delete-files": case "clear": case "recycle-empty": case "remove-folder": case "remove-old-app-version":
                        gone.Add(kind == "recycle-empty" ? "the emptied Recycle Bin" : kind == "remove-old-app-version" ? "old Store app versions" : string.IsNullOrEmpty(path) ? kind : path); continue;
                    case "component-cleanup": gone.Add("the component store cleanup"); continue;
                    default: continue;   // undo entries and anything unknown
                }
                plan.Steps.Add(st);
            }
            if (toBin > 0) plan.Manual.Add(toBin + " file(s) went to the Recycle Bin: restore them from there if you need them.");
            if (gone.Count > 0) plan.Manual.Add("Deleted files cannot be brought back: " + string.Join("; ", gone.ToArray()) + ".");
            plan.Manual = plan.Manual.Distinct().ToList();
            return plan;
        }

        public static string WriteUndo(ScriptPlan plan, RuleCatalog cat, PathTokens tokens, string logDir, string journalFile, DateTime made)
        {
            var head = new List<string>
            {
                "PC Setup Helper - undo of the storage run recorded in " + System.IO.Path.GetFileName(journalFile) + ", made " + made.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ".",
                "It asks Y/N before every step. Dry run: add -WhatIf. Moved data is copied back and checked before the moved copy is deleted."
            };
            return Compose(head, plan, cat.Protected.SelectMany(x => tokens.Expand(x)).ToList(), logDir, "Undo", "storage-undone-");
        }

        // The run-time helpers. Plain PowerShell 5.1, ASCII only.
        const string Library = @"
$ErrorActionPreference = 'Continue'
if (-not $Stamp) { $Stamp = Get-Date -Format 'yyyyMMdd-HHmmss' }
$Journal = Join-Path $LogDir ($JournalPrefix + $Stamp + '.jsonl')
$ProgressFile = Join-Path $LogDir 'storage-progress.txt'
$script:Freed = [double]0
$script:Failed = 0
$script:NotDeleted = 0
$script:OldCopies = @()
$script:Restart = $false

function Write-Log([string]$Text) { Write-Host $Text }

function Format-Size([double]$b) {
    if ($b -ge 1GB) { return ([Math]::Round($b / 1GB, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + ' GB' }
    if ($b -ge 1MB) { return ([Math]::Round($b / 1MB, 0)).ToString([Globalization.CultureInfo]::InvariantCulture) + ' MB' }
    return ([Math]::Round($b / 1KB, 0)).ToString([Globalization.CultureInfo]::InvariantCulture) + ' KB'
}

function Test-Admin {
    $p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Test-Protected([string]$Path) {
    $a = $Path.TrimEnd('\').Split('\')
    foreach ($pp in $Protected) {
        $b = $pp.TrimEnd('\').Split('\')
        $n = [Math]::Min($a.Length, $b.Length)
        $same = $true
        for ($i = 0; $i -lt $n -and $same; $i++) {
            if ($b[$i].Contains('*')) { $same = $a[$i] -like $b[$i] } else { $same = $a[$i] -eq $b[$i] }
        }
        if ($same) { return $true }
    }
    return $false
}

function Assert-Safe([string]$Path) {
    if ([string]::IsNullOrEmpty($Path) -or $Path.Length -lt 4) { throw ('Refused: too short a path: ' + $Path) }
    if (Test-Protected $Path) { throw ('Refused: protected folder: ' + $Path) }
}

function Add-Journal([hashtable]$Entry) {
    if ($Dry) { return }
    $Entry['at'] = (Get-Date).ToString('s')
    ($Entry | ConvertTo-Json -Compress) | Add-Content -LiteralPath $Journal -Encoding UTF8
}

function Confirm-Step([string]$Question) {
    if ($Dry -or $Yes) { return $true }
    while ($true) {
        $a = Read-Host ($Question + ' [Y/N]')
        if ($a -match '^[Yy]') { return $true }
        if ($a -match '^[Nn]') { return $false }
    }
}

function Test-Apps([string[]]$Names) {
    if ($null -eq $Names -or $Names.Count -eq 0) { return $true }
    while ($true) {
        $running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $n = $_.ProcessName + '.exe'; @($Names | Where-Object { $n -like $_ }).Count -gt 0 } | ForEach-Object { $_.ProcessName } | Sort-Object -Unique)
        if ($running.Count -eq 0) { return $true }
        Write-Log ('  Still running: ' + ($running -join ', '))
        if ($Dry) { Write-Log '  (the real run asks you to close them first)'; return $true }
        if ($Yes) { Write-Log '  Skipped: close them and run the script again.'; return $false }
        $a = Read-Host '  Close them, then press Y to go on, or N to skip this step [Y/N]'
        if ($a -match '^[Nn]') { return $false }
    }
}

# Every file under a folder (links are never followed), optionally by name pattern and age.
function Get-Files([string]$Path, [string[]]$Patterns, [int]$Days) {
    $cut = (Get-Date).AddDays(-$Days)
    $stack = New-Object System.Collections.Stack
    $stack.Push($Path)
    while ($stack.Count -gt 0) {
        $d = $stack.Pop()
        try { $entries = @((New-Object IO.DirectoryInfo $d).GetFileSystemInfos()) } catch { $script:NotDeleted++; continue }
        foreach ($e in $entries) {
            if ($e.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            if ($e -is [IO.DirectoryInfo]) { $stack.Push($e.FullName); continue }
            if ($Days -gt 0 -and $e.LastWriteTime -ge $cut) { continue }
            if ($Patterns.Count -gt 0 -and @($Patterns | Where-Object { $e.Name -like $_ }).Count -eq 0) { continue }
            $e
        }
    }
}

function Measure-Tree([string]$Path) {
    $files = 0; $bytes = [double]0
    if (Test-Path -LiteralPath $Path -PathType Leaf) { return @{ Files = 1; Bytes = [double](Get-Item -LiteralPath $Path -Force).Length } }
    foreach ($f in Get-Files $Path @() 0) { $files++; $bytes += $f.Length }
    return @{ Files = $files; Bytes = $bytes }
}

function Remove-Entry($Item) {
    try {
        if ($Item.Attributes -band [IO.FileAttributes]::ReadOnly) { $Item.Attributes = $Item.Attributes -band (-bnot [IO.FileAttributes]::ReadOnly) }
        if ($Item -is [IO.DirectoryInfo]) { [IO.Directory]::Delete($Item.FullName, $false) }
        else { $len = $Item.Length; [IO.File]::Delete($Item.FullName); $script:Freed += $len }
    } catch { $script:NotDeleted++ }
}

# Deletes a file or folder tree. A link is removed as a link; what it points to is never touched.
function Remove-Tree([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) { return }
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        try { if ($item -is [IO.DirectoryInfo]) { [IO.Directory]::Delete($item.FullName, $false) } else { [IO.File]::Delete($item.FullName) } } catch { $script:NotDeleted++ }
        return
    }
    if ($item -is [IO.DirectoryInfo]) {
        foreach ($c in @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue)) { Remove-Tree $c.FullName }
    }
    Remove-Entry $item
}

function Remove-OldFiles([string[]]$Paths, [string[]]$Patterns, [int]$Days, [string[]]$Apps) {
    if (-not (Test-Apps $Apps)) { Write-Log '  Skipped.'; return }
    foreach ($p in $Paths) {
        Assert-Safe $p
        if (-not (Test-Path -LiteralPath $p)) { Write-Log ('  Not found: ' + $p); continue }
        $n = 0; $b = [double]0; $before = $script:Freed; $miss = $script:NotDeleted
        foreach ($f in @(Get-Files $p $Patterns $Days)) {
            $n++; $b += $f.Length
            if (-not $Dry) { Remove-Entry $f }
        }
        if ($Dry) { Write-Log ('  WOULD delete ' + $n + ' files (' + (Format-Size $b) + ') in ' + $p) }
        else {
            Write-Log ('  Deleted ' + (Format-Size ($script:Freed - $before)) + ' in ' + $p + $(if ($script:NotDeleted -gt $miss) { '; ' + ($script:NotDeleted - $miss) + ' files in use were left' } else { '' }))
            Add-Journal @{ kind = 'delete-files'; path = $p; files = $n }
        }
    }
}

function Block-File([string]$Path) {
    Assert-Safe $Path
    if ($Dry) { Write-Log ('  WOULD put an empty read-only file at ' + $Path + ' so it cannot grow again'); return }
    $dir = Split-Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    if (Test-Path -LiteralPath $Path) { Remove-Tree $Path }
    New-Item -ItemType File -Path $Path -Force | Out-Null
    (Get-Item -LiteralPath $Path -Force).Attributes = 'ReadOnly'
    Write-Log ('  Blocked: ' + $Path + ' (delete this empty file to undo)')
    Add-Journal @{ kind = 'block-file'; path = $Path }
}

function Clear-Paths([string[]]$Paths, [bool]$KeepFolder, [string[]]$Apps) {
    if (-not (Test-Apps $Apps)) { Write-Log '  Skipped.'; return }
    foreach ($p in $Paths) {
        Assert-Safe $p
        if (-not (Test-Path -LiteralPath $p)) { Write-Log ('  Not found: ' + $p); continue }
        $m = Measure-Tree $p
        if ($Dry) { Write-Log ('  WOULD ' + $(if ($KeepFolder) { 'empty ' } else { 'delete ' }) + $p + ' (' + $m.Files + ' files, ' + (Format-Size $m.Bytes) + ')'); continue }
        $before = $script:Freed; $miss = $script:NotDeleted
        if ($KeepFolder) { foreach ($c in @(Get-ChildItem -LiteralPath $p -Force -ErrorAction SilentlyContinue)) { Remove-Tree $c.FullName } }
        else { Remove-Tree $p }
        Write-Log ('  Freed ' + (Format-Size ($script:Freed - $before)) + ' in ' + $p + $(if ($script:NotDeleted -gt $miss) { '; ' + ($script:NotDeleted - $miss) + ' items in use were left' } else { '' }))
        Add-Journal @{ kind = 'clear'; path = $p }
    }
}

function Clear-Bin([string]$Drive) {
    if ($Dry) { Write-Log ('  WOULD empty the Recycle Bin on ' + $Drive + ':'); return }
    Clear-RecycleBin -DriveLetter $Drive -Force -ErrorAction SilentlyContinue
    Write-Log ('  Emptied the Recycle Bin on ' + $Drive + ':')
    Add-Journal @{ kind = 'recycle-empty'; drive = $Drive }
}

function Grant-Admins([string]$Path) {
    # SIDs, so it works on any Windows language: S-1-5-32-544 = Administrators
    & icacls.exe $Path /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
    & icacls.exe $Path /grant '*S-1-5-32-544:F' /T /C /Q | Out-Null
}

function Remove-OwnedTree([string[]]$Paths) {
    foreach ($p in $Paths) {
        Assert-Safe $p
        if (-not (Test-Path -LiteralPath $p)) { Write-Log ('  Not found: ' + $p); continue }
        $m = Measure-Tree $p
        if ($Dry) { Write-Log ('  WOULD take ownership of and delete ' + $p + ' (' + $m.Files + ' files, ' + (Format-Size $m.Bytes) + ')'); continue }
        Grant-Admins $p
        $before = $script:Freed
        Remove-Tree $p
        Write-Log ('  Deleted ' + (Format-Size ($script:Freed - $before)) + ': ' + $p)
        Add-Journal @{ kind = 'remove-folder'; path = $p }
    }
}

function Send-ToBin([string[]]$Paths, [string[]]$Patterns, [int]$Days) {
    Add-Type -AssemblyName Microsoft.VisualBasic
    foreach ($p in $Paths) {
        Assert-Safe $p
        if (-not (Test-Path -LiteralPath $p)) { Write-Log ('  Not found: ' + $p); continue }
        $files = @(Get-Files $p $Patterns $Days)
        $b = [double]0; foreach ($f in $files) { $b += $f.Length }
        if ($Dry) { Write-Log ('  WOULD move ' + $files.Count + ' files (' + (Format-Size $b) + ') from ' + $p + ' to the Recycle Bin'); continue }
        foreach ($f in $files) {
            try { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($f.FullName, 'OnlyErrorDialogs', 'SendToRecycleBin'); Add-Journal @{ kind = 'to-recycle-bin'; path = $f.FullName } } catch { $script:NotDeleted++ }
        }
        Write-Log ('  Moved ' + $files.Count + ' files to the Recycle Bin (space is freed when the bin is emptied)')
    }
}

function Reset-SearchIndex {
    if ($Dry) { Write-Log '  WOULD stop Windows Search, mark the index for a rebuild and start it again'; return }
    Stop-Service WSearch -Force -ErrorAction SilentlyContinue
    Set-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows Search' -Name SetupCompletedSuccessfully -Value 0 -Type DWord
    Start-Service WSearch -ErrorAction SilentlyContinue
    Write-Log '  The search index is being rebuilt; search results are incomplete until it finishes.'
    Add-Journal @{ kind = 'search-reset' }
}

function Disable-Search {
    $svc = Get-Service WSearch -ErrorAction SilentlyContinue
    if ($null -eq $svc) { Write-Log '  Windows Search is not installed.'; return }
    if ($Dry) { Write-Log ('  WOULD stop Windows Search and set it to Disabled (now ' + $svc.StartType + ')'); return }
    Add-Journal @{ kind = 'search-disable'; before = [string]$svc.StartType }
    Stop-Service WSearch -Force -ErrorAction SilentlyContinue
    Set-Service WSearch -StartupType Disabled
    Write-Log '  Windows Search disabled.'
}

# Old versions of Store apps: only folders whose app is still installed in a newer version, never an installed one.
function Remove-OldAppVersions([string]$Root, [string[]]$Folders) {
    $reg = @()
    try { $reg += @(Get-AppxPackage -AllUsers -ErrorAction Stop | ForEach-Object { $_.PackageFullName }) } catch { }
    try { $reg += @(Get-AppxProvisionedPackage -Online -ErrorAction Stop | ForEach-Object { $_.PackageName }) } catch { }
    if ($reg.Count -eq 0) { Write-Log '  The list of installed Store apps could not be read; skipped, nothing touched.'; return }
    $families = @($reg | ForEach-Object { $q = $_ -split '_'; $q[0] + '_' + $q[$q.Length - 1] })
    foreach ($f in $Folders) {
        Assert-Safe $f
        $leaf = Split-Path $f -Leaf
        if (-not $f.StartsWith($Root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { Write-Log ('  Not in ' + $Root + '; kept: ' + $f); continue }
        if ($reg -contains $leaf) { Write-Log ('  Installed version; kept: ' + $leaf); continue }
        $q = $leaf -split '_'
        if ($q.Length -lt 3 -or -not ($families -contains ($q[0] + '_' + $q[$q.Length - 1]))) { Write-Log ('  No installed version of this app; kept: ' + $leaf); continue }
        if (-not (Test-Path -LiteralPath $f)) { continue }
        $m = Measure-Tree $f
        if ($Dry) { Write-Log ('  WOULD delete old version ' + $leaf + ' (' + (Format-Size $m.Bytes) + ')'); continue }
        Grant-Admins $f
        Remove-Tree $f
        Write-Log ('  Deleted old version ' + $leaf)
        Add-Journal @{ kind = 'remove-old-app-version'; path = $f }
    }
}

function Invoke-ComponentCleanup([switch]$ResetBase) {
    $args2 = @('/Online', '/Cleanup-Image', '/StartComponentCleanup')
    if ($ResetBase) { $args2 += '/ResetBase' }
    if ($Dry) { Write-Log ('  WOULD run: dism.exe ' + ($args2 -join ' ') + ' (takes several minutes)'); return }
    & dism.exe $args2
    Write-Log ('  DISM finished with code ' + $LASTEXITCODE)
    if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 3010) { $script:Failed++ }
    Add-Journal @{ kind = 'component-cleanup'; resetbase = [bool]$ResetBase; code = $LASTEXITCODE }
}

function Set-Hibernation([string]$To, [string]$Before) {
    if ($Dry) { Write-Log ('  WOULD set hibernation to ' + $To + ' (now ' + $Before + ')'); return }
    Add-Journal @{ kind = 'hibernation'; before = $Before; after = $To }
    if ($To -eq 'off') { & powercfg.exe /hibernate off } else { & powercfg.exe /hibernate /type reduced }
    Write-Log ('  Hibernation: ' + $To)
}

function Set-PageFile([string]$Sys, [string]$Target, [int]$KeepMb) {
    $cs = Get-CimInstance Win32_ComputerSystem
    $all = @(Get-CimInstance Win32_PageFileSetting -ErrorAction SilentlyContinue)
    $now = ($all | ForEach-Object { $_.Name + ' ' + $_.InitialSize + '-' + $_.MaximumSize }) -join '; '
    $what = $(if ($KeepMb -gt 0) { 'keep ' + $KeepMb + ' MB on ' + $Sys + ' and let Windows manage one on ' + $Target } else { 'move it from ' + $Sys + ' to ' + $Target })
    if ($Dry) { Write-Log ('  WOULD set the page file: ' + $what + ' (now: automatic=' + $cs.AutomaticManagedPagefile + '; ' + $now + '). Needs a restart.'); return }
    Add-Journal @{ kind = 'pagefile'; automatic = [bool]$cs.AutomaticManagedPagefile; before = $now }
    if ($cs.AutomaticManagedPagefile) { Set-CimInstance -InputObject $cs -Property @{ AutomaticManagedPagefile = $false } }
    $sysName = $Sys + '\pagefile.sys'; $tName = $Target + '\pagefile.sys'
    $s = $all | Where-Object { $_.Name -eq $sysName } | Select-Object -First 1
    if ($KeepMb -gt 0) {
        if ($null -eq $s) { $s = New-CimInstance -ClassName Win32_PageFileSetting -Property @{ Name = $sysName } }
        Set-CimInstance -InputObject $s -Property @{ InitialSize = [uint32]$KeepMb; MaximumSize = [uint32]$KeepMb }
    } elseif ($null -ne $s) { Remove-CimInstance -InputObject $s }
    $t = $all | Where-Object { $_.Name -eq $tName } | Select-Object -First 1
    if ($null -eq $t) { $t = New-CimInstance -ClassName Win32_PageFileSetting -Property @{ Name = $tName } }
    Set-CimInstance -InputObject $t -Property @{ InitialSize = [uint32]0; MaximumSize = [uint32]0 }
    $script:Restart = $true
    Write-Log ('  Page file: ' + $what + '. Takes effect after a restart.')
}

function Disable-ReservedStorage {
    if ($Dry) { Write-Log '  WOULD run: dism.exe /Online /Set-ReservedStorageState /State:Disabled'; return }
    Add-Journal @{ kind = 'reserved-storage'; before = 'Enabled' }
    & dism.exe /Online /Set-ReservedStorageState /State:Disabled
    Write-Log ('  Reserved storage off (DISM code ' + $LASTEXITCODE + ')')
}

# Copy, check, rename the original to .__old, link the old place to the copy, check again, then delete the original.
function Move-WithLink([string]$Source, [string]$Target, [string[]]$Apps) {
    Assert-Safe $Source
    $si = Get-Item -LiteralPath $Source -Force -ErrorAction SilentlyContinue
    if ($null -eq $si) { Write-Log ('  Not found: ' + $Source); return }
    if ($si.Attributes -band [IO.FileAttributes]::ReparsePoint) { Write-Log '  Already a link; nothing to do.'; return }
    $old = $Source + '.__old'
    if (Test-Path -LiteralPath $old) { Write-Log ('  An earlier copy is still at ' + $old + '; delete or rename it first. Skipped.'); return }
    if ((Test-Path -LiteralPath $Target) -and @(Get-ChildItem -LiteralPath $Target -Force -ErrorAction SilentlyContinue).Count -gt 0) { Write-Log ('  ' + $Target + ' already has files in it. Skipped.'); return }
    $m = Measure-Tree $Source
    $free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($Target))).AvailableFreeSpace
    if ($free -lt $m.Bytes * 1.1 + 1GB) { Write-Log ('  Not enough free space on ' + [IO.Path]::GetPathRoot($Target) + '. Skipped.'); return }
    Write-Log ('  ' + $m.Files + ' files, ' + (Format-Size $m.Bytes) + ' -> ' + $Target)
    if (-not (Test-Apps $Apps)) { Write-Log '  Skipped.'; return }
    if ($Dry) { Write-Log '  WOULD copy it, check the copy, link the old place to the copy, then delete the original'; return }
    New-Item -ItemType Directory -Path $Target -Force | Out-Null
    & robocopy.exe $Source $Target /E /COPY:DAT /DCOPY:DAT /XJ /R:1 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { $script:Failed++; Write-Log ('  Copy failed (robocopy ' + $LASTEXITCODE + '). The original is untouched; the partial copy is in ' + $Target); return }
    $c = Measure-Tree $Target
    if ($c.Files -ne $m.Files -or $c.Bytes -ne $m.Bytes) { $script:Failed++; Write-Log ('  The copy differs (' + $c.Files + ' files, ' + (Format-Size $c.Bytes) + '). The original is untouched.'); return }
    try { Rename-Item -LiteralPath $Source -NewName ($si.Name + '.__old') -ErrorAction Stop }
    catch { $script:Failed++; Write-Log ('  Could not rename the original (still in use?). It is untouched; the copy is in ' + $Target); return }
    $ok = $false
    try {
        New-Item -ItemType Junction -Path $Source -Value $Target -ErrorAction Stop | Out-Null
        $li = Get-Item -LiteralPath $Source -Force
        $ok = [bool]($li.Attributes -band [IO.FileAttributes]::ReparsePoint) -and (@(Get-ChildItem -LiteralPath $Source -Force).Count -eq @(Get-ChildItem -LiteralPath $Target -Force).Count)
    } catch { $ok = $false }
    if (-not $ok) {
        if (Test-Path -LiteralPath $Source) { try { [IO.Directory]::Delete($Source, $false) } catch { } }
        Rename-Item -LiteralPath $old -NewName $si.Name
        $script:Failed++
        Write-Log '  The link could not be made; the original is back in place.'
        return
    }
    # the original is deleted only now: the copy was checked and the link works, so it is never the only copy
    $via = Measure-Tree $Source
    $gone = $false
    if ($via.Files -eq $m.Files -and $via.Bytes -eq $m.Bytes) {
        $before = $script:Freed
        Remove-Tree $old
        $gone = -not (Test-Path -LiteralPath $old)
        if (-not $gone) { $script:OldCopies += , @($old, $m.Bytes - ($script:Freed - $before)) }
    } else { $script:OldCopies += , @($old, $m.Bytes) }
    Add-Journal @{ kind = 'move-junction'; source = $Source; target = $Target; old = $old; oldDeleted = $gone; files = $m.Files; bytes = $m.Bytes; apps = @($Apps) }
    if ($gone) { Write-Log ('  Moved. ' + $Source + ' now points to ' + $Target + '; the original was deleted after the copy was checked.') }
    else { Write-Log ('  Moved. ' + $Source + ' now points to ' + $Target + '. Part of the original could not be deleted and is kept as ' + $old) }
}

# ---------- undo ----------

# Puts moved data back: copy from the moved place, check, then remove the link and the moved copy.
function Undo-Move([string]$Source, [string]$Target, [string]$Old, [string[]]$Apps) {
    Assert-Safe $Source
    $si = Get-Item -LiteralPath $Source -Force -ErrorAction SilentlyContinue
    if ($null -ne $si -and -not ($si.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Write-Log '  The old place is a normal folder again; nothing to do.'; return }
    if (-not (Test-Apps $Apps)) { Write-Log '  Skipped.'; return }
    if (Test-Path -LiteralPath $Old) {
        if ($Dry) { Write-Log ('  WOULD remove the link and rename ' + $Old + ' back'); return }
        if ($null -ne $si) { [IO.Directory]::Delete($Source, $false) }
        Rename-Item -LiteralPath $Old -NewName (Split-Path $Source -Leaf)
        Add-Journal @{ kind = 'undo-move'; source = $Source; target = $Target }
        Write-Log ('  The original is back at ' + $Source + '. The copy at ' + $Target + ' was left in place.')
        return
    }
    if (-not (Test-Path -LiteralPath $Target)) { $script:Failed++; Write-Log ('  The moved data is not at ' + $Target + '; nothing was done.'); return }
    $m = Measure-Tree $Target
    $free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($Source))).AvailableFreeSpace
    if ($free -lt $m.Bytes * 1.1 + 1GB) { $script:Failed++; Write-Log ('  Not enough free space on ' + [IO.Path]::GetPathRoot($Source) + ' to bring it back. Skipped.'); return }
    if ($Dry) { Write-Log ('  WOULD copy ' + $m.Files + ' files (' + (Format-Size $m.Bytes) + ') back from ' + $Target + ', check them, then remove the link and the moved copy'); return }
    $tmp = $Source + '.__back'
    if (Test-Path -LiteralPath $tmp) { Remove-Tree $tmp }
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    & robocopy.exe $Target $tmp /E /COPY:DAT /DCOPY:DAT /XJ /R:1 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null
    $c = Measure-Tree $tmp
    if ($LASTEXITCODE -ge 8 -or $c.Files -ne $m.Files -or $c.Bytes -ne $m.Bytes) {
        Remove-Tree $tmp
        $script:Failed++; Write-Log '  The copy back did not match; the moved data and the link are untouched.'; return
    }
    if ($null -ne $si) { [IO.Directory]::Delete($Source, $false) }
    Rename-Item -LiteralPath $tmp -NewName (Split-Path $Source -Leaf)
    Remove-Tree $Target
    Add-Journal @{ kind = 'undo-move'; source = $Source; target = $Target }
    Write-Log ('  Back at ' + $Source + ' (' + (Format-Size $m.Bytes) + '); the moved copy was deleted after the check.')
}

function Undo-Hibernation([string]$Before) {
    if ($Before -ne 'off' -and $Before -ne 'reduced' -and $Before -ne 'full') { Write-Log ('  The earlier setting is not known (' + $Before + '); nothing done.'); return }
    if ($Dry) { Write-Log ('  WOULD set hibernation back to ' + $Before); return }
    if ($Before -eq 'off') { & powercfg.exe /hibernate off }
    else { & powercfg.exe /hibernate on; & powercfg.exe /hibernate /type $Before }
    Add-Journal @{ kind = 'undo-hibernation'; to = $Before }
    Write-Log ('  Hibernation: ' + $Before)
}

function Undo-PageFile([bool]$Automatic, [string]$Before) {
    if ($Dry) { Write-Log ('  WOULD restore the page file: automatic=' + $Automatic + '; ' + $Before + '. Needs a restart.'); return }
    foreach ($s in @(Get-CimInstance Win32_PageFileSetting -ErrorAction SilentlyContinue)) { Remove-CimInstance -InputObject $s }
    $cs = Get-CimInstance Win32_ComputerSystem
    if ($Automatic) { Set-CimInstance -InputObject $cs -Property @{ AutomaticManagedPagefile = $true } }
    else {
        foreach ($part in ($Before -split ';')) {
            $part = $part.Trim()
            if ($part -notmatch '^(.+\.sys) (\d+)-(\d+)$') { continue }
            $n = New-CimInstance -ClassName Win32_PageFileSetting -Property @{ Name = $Matches[1] }
            Set-CimInstance -InputObject $n -Property @{ InitialSize = [uint32]$Matches[2]; MaximumSize = [uint32]$Matches[3] }
        }
    }
    $script:Restart = $true
    Add-Journal @{ kind = 'undo-pagefile' }
    Write-Log '  Page file settings restored. Takes effect after a restart.'
}

function Undo-SearchDisable([string]$Before) {
    if ($Dry) { Write-Log ('  WOULD set Windows Search back to ' + $Before + ' and start it'); return }
    Set-Service WSearch -StartupType $Before
    if ($Before -ne 'Disabled') { Start-Service WSearch -ErrorAction SilentlyContinue }
    Add-Journal @{ kind = 'undo-search-disable' }
    Write-Log ('  Windows Search: ' + $Before)
}

function Enable-ReservedStorage {
    if ($Dry) { Write-Log '  WOULD run: dism.exe /Online /Set-ReservedStorageState /State:Enabled'; return }
    & dism.exe /Online /Set-ReservedStorageState /State:Enabled
    Add-Journal @{ kind = 'undo-reserved-storage' }
    Write-Log ('  Reserved storage on (DISM code ' + $LASTEXITCODE + ')')
}

function Undo-Block([string]$Path) {
    Assert-Safe $Path
    $f = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $f) { Write-Log '  Already gone.'; return }
    if ($f.Length -gt 0) { Write-Log '  The file is no longer the empty block; left alone.'; return }
    if ($Dry) { Write-Log ('  WOULD delete the empty block file ' + $Path); return }
    $f.Attributes = 'Normal'
    [IO.File]::Delete($Path)
    Add-Journal @{ kind = 'undo-block'; path = $Path }
    Write-Log ('  Unblocked: ' + $Path)
}

function Start-Plan {
    try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }
    if (-not (Test-Path -LiteralPath $LogDir)) { New-Item -ItemType Directory -Path $LogDir -Force | Out-Null }
    Start-Transcript -Path (Join-Path $LogDir ('storage-run-' + $Stamp + $(if ($Dry) { '-dry' } else { '' }) + '.log')) | Out-Null
    if ($Dry) { Write-Log 'DRY RUN: nothing is changed. Each step says what it WOULD do.' }
    elseif ($NeedsAdmin -and -not (Test-Admin)) {
        Write-Log 'This needs administrator rights. Open PowerShell as administrator and run it again (or add -WhatIf for a dry run).'
        try { Set-Content -LiteralPath $ProgressFile -Value 'done' -Encoding UTF8 } catch { }
        Stop-Transcript | Out-Null
        if ($Pause) { Read-Host 'Press Enter to close this window' | Out-Null }
        exit 1
    }
    Write-Log ($PlanName + ': ' + $Total + ' steps. Log folder: ' + $LogDir)
}

function Invoke-Step([int]$N, [string]$Title, [string]$Detail, [scriptblock]$Body) {
    Write-Log ''
    Write-Log ('Step ' + $N + ' of ' + $Total + ': ' + $Title + ' (' + $Detail + ')')
    try { Set-Content -LiteralPath $ProgressFile -Value ($N.ToString() + '/' + $Total + ' ' + $Title) -Encoding UTF8 } catch { }
    if (-not (Confirm-Step '  Do this step?')) { Write-Log '  Skipped (your answer).'; return }
    try { & $Body } catch { $script:Failed++; Write-Log ('  FAILED: ' + $_.Exception.Message) }
}

function Stop-Plan([string[]]$Manual) {
    Write-Log ''
    if ($Dry) { Write-Log 'Dry run finished. Nothing was changed.' }
    else {
        Write-Log ('Done. Freed by deleting files: ' + (Format-Size $script:Freed) + '. Failed steps: ' + $script:Failed + '. Items left because they were in use: ' + $script:NotDeleted + '.')
        foreach ($o in $script:OldCopies) { Write-Log ('Kept original: ' + $o[0] + ' (' + (Format-Size $o[1]) + '): some files could not be deleted. The data is safe in its new place; delete this folder once nothing uses it.') }
        if ($script:Restart) { Write-Log 'Restart Windows for the page-file change to take effect.' }
        if (Test-Path -LiteralPath $Journal) { Write-Log ('Undo information: ' + $Journal) }
    }
    if ($Manual.Count -gt 0) { Write-Log ''; Write-Log 'Steps to do by hand:'; foreach ($m in $Manual) { Write-Log ('  - ' + $m) } }
    try { Set-Content -LiteralPath $ProgressFile -Value 'done' -Encoding UTF8 } catch { }
    Stop-Transcript | Out-Null
    if ($Pause -and -not $Dry) { Write-Host ''; Read-Host 'Finished. Press Enter to close this window' | Out-Null }
}
";
    }
}
