// Acceptance (phase 6): the whole storage chain on a made-up PC in a temporary folder, checked against the owner's rules.
//   scan -> rules -> recommendation for a target -> script -> dry run -> real run -> undo
// Rules proved here: a dry run changes nothing; protected folders are never touched, even by a hand-written step; nothing is
// deleted while it is the only copy; the space freed is what the plan said; undo brings moved data back exactly; no network calls.
// Everything is made up: no real scan data, and nothing is written outside the temporary folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class AcceptanceTests
    {
        const long GB = 1L << 30, KB = 1024;
        const string Chat = "WeChat Files";
        const string Chinese = "聊天记录";   // "chat records"

        static RuleCatalog Catalog()
        {
            return RuleCatalog.Load(Path.Combine(Path.GetDirectoryName(Runner.Fixtures), "..", "rules", "storage-rules.json"));
        }

        static PathTokens Tokens(TempDir t)
        {
            var k = new PathTokens();
            k.Values["SystemDrive"] = t.Path.Substring(0, 2);
            foreach (var name in new[] { "SystemRoot", "ProgramData", "ProgramFiles", "ProgramFilesX86", "UserProfile", "Downloads" })
                k.Values[name] = t.Sub(name);
            k.Values["Documents"] = t.Sub(@"UserProfile\Documents");
            k.Values["AppData"] = t.Sub(@"UserProfile\AppData\Roaming");
            k.Values["LocalAppData"] = t.Sub(@"UserProfile\AppData\Local");
            k.Values["Temp"] = t.Sub(@"UserProfile\AppData\Local\Temp");
            k.Values["UserSid"] = "S-1-5-21-1-2-3-1001";
            return k;
        }

        static readonly Random Rnd = new Random(42);

        static void File(string path, int bytes, DateTime? lastWrite = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var b = new byte[bytes]; Rnd.NextBytes(b);
            System.IO.File.WriteAllBytes(path, b);
            if (lastWrite.HasValue) System.IO.File.SetLastWriteTime(path, lastWrite.Value);
        }

        /// <summary>Relative path -> size and MD5 of every file under a folder; links are never followed.</summary>
        static SortedDictionary<string, string> Fingerprint(string root)
        {
            var d = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(root)) return d;
            var stack = new Stack<string>(); stack.Push(root);
            using (var md5 = System.Security.Cryptography.MD5.Create())
                while (stack.Count > 0)
                {
                    var dir = stack.Pop();
                    foreach (var f in Directory.GetFiles(dir))
                        d[f.Substring(root.Length)] = new FileInfo(f).Length + ":" + Convert.ToBase64String(md5.ComputeHash(System.IO.File.ReadAllBytes(f)));
                    foreach (var s in Directory.GetDirectories(dir))
                        if ((new DirectoryInfo(s).Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(s);
                        else d[s.Substring(root.Length) + "\\"] = "link";
                }
            return d;
        }

        static long Bytes(SortedDictionary<string, string> fp)
        {
            return fp.Values.Where(v => v != "link").Sum(v => long.Parse(v.Substring(0, v.IndexOf(':'))));
        }

        static string RunPs(string script, string args)
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\" " + args)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(180000);
                return o + err.Result;
            }
        }

        /// <summary>The made-up PC: the temporary folder's drive is the system drive; "D" and "E" folders stand in for the other drives.</summary>
        static StorageReport Report(string sys)
        {
            var r = new StorageReport();
            var nvme = new PhysicalDiskInfo { DeviceId = "0", Model = "Example NVMe", MediaType = "SSD", BusType = "NVMe", Health = "Healthy", Size = 1000 * GB };
            nvme.Partitions.Add(new PartitionInfo { Letter = sys, Kind = "Data", Size = 200 * GB, IsBoot = true });
            nvme.Partitions.Add(new PartitionInfo { Letter = sys == "D:" ? "Q:" : "D:", Kind = "Data", Size = 730 * GB });
            var hdd = new PhysicalDiskInfo { DeviceId = "1", Model = "Example HDD", MediaType = "HDD", BusType = "SATA", Health = "Healthy", Size = 4000 * GB };
            hdd.Partitions.Add(new PartitionInfo { Letter = sys == "E:" ? "R:" : "E:", Kind = "Data", Size = 3700 * GB });
            r.Disks.Add(nvme); r.Disks.Add(hdd);
            foreach (var d in r.Disks) foreach (var p in d.Partitions) r.DriveSpace[p.Letter] = new[] { p.Size, p.IsBoot ? 10 * GB : 500 * GB };
            r.Space.SystemDrive = sys;
            return r;
        }

        static Suggestion Find(Recommendation rec, string rule)
        {
            var s = rec.Suggestions.FirstOrDefault(x => x.RuleId == rule);
            if (s == null) throw new Exception("no suggestion from rule " + rule + "; found: " + string.Join(", ", rec.Suggestions.Select(x => x.RuleId + " " + x.Path).ToArray()));
            return s;
        }

        public static void TestAcceptanceWholeChain()
        {
            using (var t = new TempDir())
            {
                var cat = Catalog(); var k = Tokens(t);
                foreach (var r in cat.Rules) r.MinBytes = 0;   // small made-up files instead of the real 50 MB / 300 MB minimums
                string profile = t.Sub("UserProfile");
                DateTime now = DateTime.Now;

                // ---- the made-up PC ----
                File(t.Sub(@"UserProfile\AppData\Local\Temp\old-1.tmp"), (int)(300 * KB), now.AddDays(-9));
                File(t.Sub(@"UserProfile\AppData\Local\Temp\" + Chinese + @"\old-2.log"), (int)(200 * KB), now.AddDays(-30));
                File(t.Sub(@"UserProfile\AppData\Local\Temp\fresh.tmp"), (int)(50 * KB));                                   // from today: kept
                File(t.Sub(@"UserProfile\AppData\Local\Google\Chrome\User Data\Default\Cache\data_1"), (int)(400 * KB));
                File(t.Sub(@"UserProfile\Documents\" + Chat + @"\wxid_example\FileStorage\" + Chinese + ".docx"), (int)(700 * KB));
                File(t.Sub(@"UserProfile\Documents\" + Chat + @"\wxid_example\Msg\db.dat"), (int)(900 * KB));
                File(t.Sub(@"UserProfile\AppData\Roaming\Claude\vm_bundles\bundle.img"), (int)(600 * KB), now.AddDays(-60));  // protected
                File(t.Sub(@"UserProfile\AppData\Roaming\Claude\Cache\c.bin"), (int)(100 * KB), now.AddDays(-60));           // protected
                File(t.Sub(@"UserProfile\Documents\notes.txt"), (int)(10 * KB));
                File(t.Sub(@"E\Archive\old-photos.zip"), (int)(80 * KB));
                Directory.CreateDirectory(t.Sub("D"));
                string claude = t.Sub(@"UserProfile\AppData\Roaming\Claude");
                var claudeBefore = Fingerprint(claude);

                // ---- scan, rules, recommendation for a target ----
                string sys = t.Path.Substring(0, 2).ToUpperInvariant();
                var rep = Report(sys);
                var det = Classifier.Detect(cat, k, rep, null);
                var rec = Recommender.Build(cat, k, rep, det, "auto", now);
                Assert.True(!rec.Suggestions.Any(s => s.Path.StartsWith(claude, StringComparison.OrdinalIgnoreCase)), "nothing is suggested inside Claude's folders");

                var h = new Habits { Now = now };
                h.Prefetch["CHROME.EXE"] = now.AddDays(-40);   // Chrome not used for weeks: its cache can go
                h.Prefetch["WECHAT.EXE"] = now.AddDays(-1);    // WeChat in use: its files move to the fast drive
                var ad = Advisor.Recommend(rec, h, sys, 0, 1 * GB);
                var chat = Find(rec, "move-chat-data");
                Assert.Equal("keep", ad.ChoiceFor(chat), "under 1 GB: the recommendation does not move it");
                // the owner picks "move" in the table, as on the Plan tab; the saved plan applies it
                var state = new PlanState(); state.Overrides[chat.Key] = "move";
                Func<Suggestion, string> choice = s => state.ChoiceFor(s, ad);
                Assert.Equal("move", choice(chat), "the owner's choice wins");
                Assert.Equal("clean", choice(Find(rec, "temp-user")), "old temp files cleaned");
                Assert.Equal("empty", choice(Find(rec, "chrome-cache")), "unused browser's cache emptied");
                Assert.True(!rec.Suggestions.Any(s => choice(s) != "keep" && s.Actions.Any(a => a.Id == choice(s) && a.Kind == "uninstall")), "never uninstalls");

                // destinations into the temporary folder (never a real drive), and no app checks: the test PC may have Chrome or WeChat open
                foreach (var s in rec.Suggestions)
                {
                    foreach (var key in s.ActionTargets.Keys.ToList()) s.ActionTargets[key] = t.Sub(@"D\Moved from C\" + Path.GetFileName(s.Path));
                    s.Processes.Clear();
                }

                // ---- the script ----
                var plan = ScriptWriter.Plan(cat, k, rep, rec, choice);
                Assert.Equal(3, plan.Steps.Count, "temp, cache, move: " + string.Join(", ", plan.Steps.Select(x => x.Title).ToArray()));
                Assert.True(!plan.NeedsAdmin, "user-level plan: no administrator");
                string script = t.Sub("plan.ps1");
                string text = ScriptWriter.Write(plan, cat, k, t.Sub("logs"), now);
                System.IO.File.WriteAllText(script, text, Encoding.ASCII);
                foreach (var net in new[] { "Invoke-WebRequest", "Invoke-RestMethod", "WebClient", "HttpClient", "Start-BitsTransfer", "http://", "https://", "curl", "wget", "Send-MailMessage" })
                    Assert.True(text.IndexOf(net, StringComparison.OrdinalIgnoreCase) < 0, "no network call in the script: " + net);

                // ---- dry run: nothing changes anywhere in the made-up PC ----
                var all = Fingerprint(t.Path);
                string o = RunPs(script, "-WhatIf");
                Assert.True(o.Contains("Dry run finished"), "dry run ran to the end: " + o);
                var allAfterDry = Fingerprint(t.Path);
                allAfterDry.Remove("\\plan.ps1");
                foreach (var f in allAfterDry.Keys.Where(x => x.StartsWith("\\logs\\", StringComparison.OrdinalIgnoreCase)).ToList()) allAfterDry.Remove(f);
                var allNoScript = new SortedDictionary<string, string>(all, StringComparer.OrdinalIgnoreCase); allNoScript.Remove("\\plan.ps1");
                Assert.True(allNoScript.SequenceEqual(allAfterDry), "dry run changed no file (only its own log was written)");

                // ---- real run ----
                var profBefore = Fingerprint(profile);
                string chatSrc = t.Sub(@"UserProfile\Documents\" + Chat);
                var chatBefore = Fingerprint(chatSrc);
                o = RunPs(script, "-Yes");
                Assert.True(o.Contains("Done."), "real run finished: " + o);

                // nothing deleted while it was the only copy: every moved file is at the destination, the same bytes
                string dest = t.Sub(@"D\Moved from C\" + Chat);
                Assert.True(Classifier.IsLink(chatSrc), "the old place links to the copy");
                Assert.True(chatBefore.SequenceEqual(Fingerprint(dest)), "every moved file is at the destination, unchanged");
                Assert.True(!Directory.Exists(chatSrc + ".__old"), "the original was deleted only after the copy was checked");
                Assert.True(System.IO.File.Exists(t.Sub(@"UserProfile\AppData\Local\Temp\fresh.tmp")), "today's temp file kept");
                Assert.True(System.IO.File.Exists(t.Sub(@"UserProfile\Documents\notes.txt")) && System.IO.File.Exists(t.Sub(@"E\Archive\old-photos.zip")), "unrelated files untouched");
                Assert.True(claudeBefore.SequenceEqual(Fingerprint(claude)), "Claude's folders untouched");

                // the space freed in the profile is what the plan said
                long freed = Bytes(profBefore) - Bytes(Fingerprint(profile));
                Assert.Equal(plan.Bytes, freed, "freed in the profile = the plan's estimate");

                // ---- protected folders hold even against a hand-written step ----
                var evil = new ScriptPlan();
                evil.Steps.Add(new ScriptStep { Title = "Hand-written", Action = "delete Claude's bundles", Reversible = false,
                                                Body = "Clear-Paths -Paths @(" + ScriptWriter.Q(t.Sub(@"UserProfile\AppData\Roaming\Claude\vm_bundles")) + ") -KeepFolder $false -Apps @()" });
                string es = t.Sub("evil.ps1");
                System.IO.File.WriteAllText(es, ScriptWriter.Write(evil, cat, k, t.Sub("logs"), now), Encoding.ASCII);
                o = RunPs(es, "-Yes");
                Assert.True(o.Contains("Refused: protected folder"), "the script refuses: " + o);
                Assert.True(claudeBefore.SequenceEqual(Fingerprint(claude)), "Claude's folders still untouched");

                // ---- undo: the moved data comes back exactly; the deleted files are named as not recoverable ----
                var journal = Directory.GetFiles(t.Sub("logs"), "storage-journal-*.jsonl").OrderBy(f => f).First();
                var undo = ScriptWriter.UndoPlan(ScriptWriter.ReadJournal(journal), profile);
                Assert.Equal(1, undo.Steps.Count, "the move is the one thing to undo");
                Assert.True(undo.Manual.Any(m => m.Contains("cannot be brought back")), "deleted files are said to be gone");
                string us = t.Sub("undo.ps1");
                System.IO.File.WriteAllText(us, ScriptWriter.WriteUndo(undo, cat, k, t.Sub("logs"), journal, now), Encoding.ASCII);
                var beforeUndoDry = Fingerprint(t.Sub("D"));
                o = RunPs(us, "-WhatIf");
                Assert.True(o.Contains("Dry run finished") && Classifier.IsLink(chatSrc) && beforeUndoDry.SequenceEqual(Fingerprint(t.Sub("D"))), "undo dry run changes nothing: " + o);
                o = RunPs(us, "-Yes");
                Assert.True(!Classifier.IsLink(chatSrc), "the folder is real again: " + o);
                Assert.True(chatBefore.SequenceEqual(Fingerprint(chatSrc)), "every file is back, byte for byte");
                Assert.True(!Directory.Exists(dest), "the moved copy was deleted after the copy back was checked");
                Assert.True(claudeBefore.SequenceEqual(Fingerprint(claude)), "Claude's folders untouched after undo");
            }
        }

        /// <summary>The storage engine has no network code at all.</summary>
        public static void TestStorageEngineMakesNoNetworkCalls()
        {
            string src = Path.Combine(Path.GetDirectoryName(Runner.Fixtures), "..", "src");
            var files = Directory.GetFiles(Path.Combine(src, "Storage"), "*.cs").Concat(new[] { Path.Combine(src, "Modules", "StorageModule.cs") });
            foreach (var f in files)
            {
                string s = System.IO.File.ReadAllText(f);
                foreach (var net in new[] { "System.Net", "WebClient", "HttpClient", "WebRequest", "Invoke-WebRequest", "Invoke-RestMethod", "Start-BitsTransfer", "Socket" })
                    Assert.True(s.IndexOf(net, StringComparison.Ordinal) < 0, Path.GetFileName(f) + " mentions " + net);
            }
        }
    }
}
