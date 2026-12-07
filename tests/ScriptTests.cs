// Script writer: what goes into the script, and the script itself run by Windows PowerShell in a temporary folder
// (dry run changes nothing; a real run deletes old temp files and moves a folder behind a link, deleting the original once the copy is checked; undo copies it back).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class ScriptTests
    {
        static RuleCatalog Catalog()
        {
            return RuleCatalog.Load(Path.Combine(Path.GetDirectoryName(Runner.Fixtures), "..", "rules", "storage-rules.json"));
        }

        static PathTokens Tokens(TempDir t)
        {
            var k = new PathTokens();
            k.Values["SystemDrive"] = t.Path.Substring(0, 2);
            k.Values["SystemRoot"] = t.Sub("Windows");
            k.Values["UserProfile"] = t.Sub("User");
            k.Values["AppData"] = t.Sub(@"User\AppData\Roaming");
            k.Values["LocalAppData"] = t.Sub(@"User\AppData\Local");
            k.Values["Temp"] = t.Sub(@"User\AppData\Local\Temp");
            k.Values["Documents"] = t.Sub(@"User\Documents");
            return k;
        }

        static void MakeFile(string path, int bytes, DateTime? lastWrite = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[bytes]);
            if (lastWrite.HasValue) File.SetLastWriteTime(path, lastWrite.Value);
        }

        static Suggestion S(RuleCatalog cat, string ruleId, string actionId, params string[] paths)
        {
            var r = cat.Rule(ruleId);
            var s = new Suggestion { Id = ruleId, RuleId = ruleId, Key = ruleId + "|" + paths[0], Section = r.Section, Category = r.Category, Title = r.Title, Path = paths[0],
                                     Paths = paths.Length > 1 ? paths.ToList() : new List<string>(), Bytes = 1000, Risk = r.Risk, Manual = r.Manual, Processes = new List<string>(),
                                     Actions = r.Actions.ToList(), Drive = paths[0].Substring(0, 2) };
            foreach (var a in r.Actions) s.Reclaim[a.Id] = a.Kind == "keep" ? 0 : 1000;
            s.Presets["balanced"] = actionId;
            return s;
        }

        const string Chat = "\u804a\u5929\u8bb0\u5f55";   // a Chinese folder name ("chat records")

        static Recommendation Rec(RuleCatalog cat, TempDir t)
        {
            var rec = new Recommendation();
            rec.Suggestions.Add(S(cat, "temp-user", "clean", t.Sub(@"User\AppData\Local\Temp")));
            rec.Suggestions.Add(S(cat, "chrome-cache", "keep", t.Sub(@"User\AppData\Local\Google\Chrome\User Data\Default\Cache")));
            var mv = S(cat, "move-chat-data", "move", t.Sub(@"User\Documents\" + Chat));
            mv.ActionTargets["move"] = t.Sub(@"D\Moved from C\" + Chat);
            rec.Suggestions.Add(mv);
            rec.Suggestions.Add(S(cat, "teams-cache", "empty", t.Sub(@"User\AppData\Roaming\Claude\Cache")));   // inside a protected folder
            var game = new Suggestion { Id = "g", RuleId = "game-on-hdd", Key = "g", Section = "drives", Title = "A game", Path = @"E:\Games\A", Manual = "Move the game by hand.",
                                        Actions = new List<RuleAction> { new RuleAction { Id = "keep", Kind = "keep", Label = "Keep" }, new RuleAction { Id = "manual", Kind = "manual", Label = "By hand" } } };
            game.Presets["balanced"] = "manual";
            rec.Suggestions.Add(game);
            return rec;
        }

        public static void TestScriptContentAndSafety()
        {
            using (var t = new TempDir())
            {
                var cat = Catalog(); var k = Tokens(t);
                var plan = ScriptWriter.Plan(cat, k, null, Rec(cat, t), s => s.Choice("balanced"));
                Assert.Equal(2, plan.Steps.Count, "temp clean and the move; Keep and manual are not steps");
                Assert.True(plan.Skipped.Any(x => x.Contains("protected")), "the folder inside Claude's data is refused");
                Assert.True(plan.Manual.Contains("Move the game by hand."), "manual steps listed");
                Assert.True(!plan.NeedsAdmin, "everything is inside the user profile: no administrator needed");
                var text = ScriptWriter.Write(plan, cat, k, t.Sub("logs"), new DateTime(2026, 12, 8));
                Assert.True(text.All(ch => ch < 128), "the script is pure ASCII");
                Assert.True(!text.Replace("\r\n", "").Contains("\n"), "CRLF line ends only");
                Assert.True(text.Contains("(U '" + Convert.ToBase64String(Encoding.UTF8.GetBytes(t.Sub(@"User\Documents\" + Chat))) + "')"), "non-ASCII path stored as Base64");
                Assert.True(text.Contains("Remove-OldFiles") && text.Contains("-Days 1"), "temp rule keeps files from the last day");
                Assert.True(text.Contains("The list of installed Store apps could not be read; skipped"), "Store app guard is in the script");
                Assert.True(text.Contains("*S-1-5-32-544"), "ownership by SID, not by a localised group name");
                Assert.True(!text.Contains("takeown"), "no takeown (its /D prompt is localised)");
                Assert.Equal("'it''s'", ScriptWriter.Q("it's"), "single quotes doubled");
            }
        }

        static string RunPs(string script, string args)
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\" " + args)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(120000);
                return o;
            }
        }

        static TempDir Setup(out string script, out string oldTmp, out string newTmp, out string chatFile)
        {
            var t = new TempDir();
            var cat = Catalog(); var k = Tokens(t);
            oldTmp = t.Sub(@"User\AppData\Local\Temp\old.tmp"); newTmp = t.Sub(@"User\AppData\Local\Temp\new.tmp");
            MakeFile(oldTmp, 5000, DateTime.Now.AddDays(-5));
            MakeFile(newTmp, 5000);
            chatFile = t.Sub(@"User\Documents\" + Chat + @"\2026\a.txt");
            MakeFile(chatFile, 1234);
            MakeFile(t.Sub(@"User\Documents\" + Chat + @"\b.dat"), 4321);
            var plan = ScriptWriter.Plan(cat, k, null, Rec(cat, t), s => s.Choice("balanced"));
            script = t.Sub("plan.ps1");
            File.WriteAllText(script, ScriptWriter.Write(plan, cat, k, t.Sub("logs"), DateTime.Now), Encoding.ASCII);
            return t;
        }

        public static void TestDryRunChangesNothing()
        {
            string script, oldTmp, newTmp, chatFile;
            using (var t = Setup(out script, out oldTmp, out newTmp, out chatFile))
            {
                string o = RunPs(script, "-WhatIf");
                Assert.True(o.Contains("DRY RUN") && o.Contains("Dry run finished"), "dry run ran to the end: " + o);
                Assert.True(o.Contains("WOULD delete 1 files"), "counts only the old temp file: " + o);
                Assert.True(o.Contains("WOULD copy it"), "describes the move");
                Assert.True(File.Exists(oldTmp) && File.Exists(newTmp), "temp files untouched");
                Assert.True(!Directory.Exists(t.Sub("D")), "nothing copied");
                Assert.True(!Classifier.IsLink(t.Sub(@"User\Documents\" + Chat)), "no link made");
                Assert.True(!Directory.GetFiles(t.Sub("logs"), "storage-journal-*").Any(), "no journal in a dry run");
            }
        }

        public static void TestRealRunCleansMovesAndUndoes()
        {
            string script, oldTmp, newTmp, chatFile;
            using (var t = Setup(out script, out oldTmp, out newTmp, out chatFile))
            {
                string o = RunPs(script, "-Yes");
                Assert.True(o.Contains("Done."), "real run finished: " + o);
                Assert.True(!File.Exists(oldTmp) && File.Exists(newTmp), "old temp file deleted, recent one kept");
                string src = t.Sub(@"User\Documents\" + Chat);
                Assert.True(Classifier.IsLink(src), "the old place is now a link");
                Assert.True(File.Exists(t.Sub(@"D\Moved from C\" + Chat + @"\2026\a.txt")), "the copy is at the destination");
                Assert.Equal("1234", new FileInfo(chatFile).Length.ToString(), "files open through the link");
                Assert.True(!Directory.Exists(src + ".__old"), "the original was deleted once the copy was checked and the link worked");
                Assert.True(o.Contains("the original was deleted after the copy was checked"), "the log says so");
                var journal = Directory.GetFiles(t.Sub("logs"), "storage-journal-*").FirstOrDefault();
                Assert.True(journal != null && File.ReadAllText(journal).Contains("move-junction"), "journal written for undo");

                // running again does nothing harmful: the folder is already a link
                o = RunPs(script, "-Yes");
                Assert.True(o.Contains("Already a link"), "second run skips the move: " + o);

                // undo: built from the journal; the dry run changes nothing, the real run copies the data back
                var entries = ScriptWriter.ReadJournal(journal);
                var undo = ScriptWriter.UndoPlan(entries, t.Sub("User"));
                Assert.Equal(1, undo.Steps.Count, "one step to undo: the move");
                Assert.True(undo.Manual.Any(m => m.Contains("cannot be brought back")), "deleted temp files are listed as not undoable");
                Assert.True(!undo.NeedsAdmin, "user-level undo");
                string us = t.Sub("undo.ps1");
                File.WriteAllText(us, ScriptWriter.WriteUndo(undo, Catalog(), Tokens(t), t.Sub("logs"), journal, DateTime.Now), Encoding.ASCII);
                o = RunPs(us, "-WhatIf");
                Assert.True(o.Contains("WOULD copy 2 files") && Classifier.IsLink(src), "undo dry run changes nothing: " + o);
                o = RunPs(us, "-Yes");
                Assert.True(!Classifier.IsLink(src) && File.Exists(chatFile), "the data is back in its old place: " + o);
                Assert.True(!Directory.Exists(t.Sub(@"D\Moved from C\" + Chat)), "the moved copy was deleted after the copy back was checked");
                Assert.True(Directory.GetFiles(t.Sub("logs"), "storage-undone-*").Any(), "the undo run has its own journal");
            }
        }
    }
}
