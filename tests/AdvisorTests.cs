// Advisor: recommended options from habits, escalation to the free-space target, preset comparison, saved plan.
// Everything here is made up; no real scan data.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class AdvisorTests
    {
        const long GB = 1L << 30;
        static readonly DateTime Now = new DateTime(2026, 12, 8, 12, 0, 0);

        static RuleAction A(string id, string kind, bool reversible) { return new RuleAction { Id = id, Label = id.Substring(0, 1).ToUpperInvariant() + id.Substring(1), Kind = kind, Reversible = reversible, Reclaim = kind == "keep" ? 0 : 1 }; }

        /// <summary>A suggestion on a drive; reclaims are given per action id in GB.</summary>
        static Suggestion S(string rule, string drive, long bytes, string risk, params object[] actions)
        {
            var s = new Suggestion { Id = rule, RuleId = rule, Key = rule + "|x", Section = "junk", Category = "junk", Title = rule, Drive = drive, Bytes = bytes, Risk = risk };
            s.Actions.Add(A("keep", "keep", true));
            for (int i = 0; i < actions.Length; i += 4)
            {
                var a = A((string)actions[i], (string)actions[i + 1], (bool)actions[i + 2]);
                s.Actions.Add(a);
                s.Reclaim[a.Id] = (long)((double)actions[i + 3] * GB);
            }
            foreach (var p in RuleCatalog.Presets) s.Presets[p] = "keep";
            return s;
        }

        /// <summary>C: 200 GB system SSD with 10 GB free, D: fast apps drive, E: healthy archive hard disk.</summary>
        static Recommendation Pc()
        {
            var rec = new Recommendation();
            rec.Roles.Add(new DriveRole { Letter = "C:", Role = "system", Free = 10 * GB, Fast = true });
            rec.Roles.Add(new DriveRole { Letter = "D:", Role = "apps", Free = 500 * GB, Fast = true });
            rec.Roles.Add(new DriveRole { Letter = "E:", Role = "games", Free = 1800 * GB });
            return rec;
        }

        static Suggestion Move(string rule, long gb, DateTime lastUsed)
        {
            var s = S(rule, "C:", gb * GB, "low", "move", "move-junction", true, (double)gb, "move-archive", "move-junction", true, (double)gb);
            s.ActionTargets["move"] = @"D:\Moved from C\x"; s.ActionTargets["move-archive"] = @"E:\Moved from C\x";
            s.LastUsed = lastUsed;
            return s;
        }

        public static void TestHabitsDecideComfortableOptions()
        {
            var rec = Pc();
            var cache = S("chrome-cache", "C:", 2 * GB, "safe", "empty", "empty-folder", false, 2.0); cache.Processes.Add("chrome.exe");
            var bin = S("recycle-bin", "C:", 3 * GB, "low", "empty", "recycle-empty", false, 3.0); bin.LastUsed = Now.AddDays(-3);
            var hib = S("hibernation", "C:", 6 * GB, "low", "reduced", "hibernate-reduced", true, 3.0, "off", "hibernate-off", true, 6.0);
            var chat = Move("move-chat-data", 5, Now.AddDays(-2));
            var phone = Move("move-phone-backups", 20, Now.AddDays(-2)); phone.Key = "phone|x";
            var oldConda = Move("move-conda", 8, Now.AddDays(-200)); oldConda.Key = "conda|x";
            var small = Move("move-dev-caches", 0, Now); small.Bytes = 500L << 20; small.Key = "small|x";
            var prog = S("unused-program", "C:", 2 * GB, "medium", "manual", "manual", true, 2.0);
            rec.Suggestions.AddRange(new[] { cache, bin, hib, chat, phone, oldConda, small, prog });

            var h = new Habits { Now = Now, HasBattery = false };
            h.Prefetch["CHROME.EXE"] = Now.AddDays(-1);
            var ad = Advisor.Recommend(rec, h, "C:", 5 * GB, 10 * GB);
            Assert.Equal("keep", ad.ChoiceFor(cache), "Chrome used yesterday: cache kept");
            Assert.True(ad.ReasonFor(cache).Contains("yesterday"), "reason says when: " + ad.ReasonFor(cache));
            Assert.Equal("keep", ad.ChoiceFor(bin), "deleted 3 days ago: Recycle Bin kept");
            Assert.Equal("reduced", ad.ChoiceFor(hib), "desktop: hibernation reduced");
            Assert.Equal("move", ad.ChoiceFor(chat), "chat data in use: fast drive");
            Assert.Equal("move-archive", ad.ChoiceFor(phone), "phone backups: archive drive");
            Assert.Equal("move-archive", ad.ChoiceFor(oldConda), "not used for 200 days: archive drive");
            Assert.Equal("keep", ad.ChoiceFor(small), "under 1 GB: not moved");
            Assert.Equal("keep", ad.ChoiceFor(prog), "never uninstalls");
            Assert.Equal(0, ad.ForTarget.Count, "target already met: nothing raised");

            // a laptop that has not used Chrome for weeks
            h = new Habits { Now = Now, HasBattery = true };
            h.Prefetch["CHROME.EXE"] = Now.AddDays(-40);
            bin.LastUsed = Now.AddDays(-30);
            ad = Advisor.Recommend(rec, h, "C:", 5 * GB, 10 * GB);
            Assert.Equal("empty", ad.ChoiceFor(cache), "Chrome unused for 40 days: cache cleared");
            Assert.Equal("empty", ad.ChoiceFor(bin), "nothing deleted for 30 days: emptied");
            Assert.Equal("keep", ad.ChoiceFor(hib), "laptop: full hibernation kept");

            // running now counts as in use
            h = new Habits { Now = Now }; h.Running.Add("chrome.exe");
            Assert.Equal(Now, h.LastUsed(new[] { "chrome.exe" }), "running process is in use now");
            h = new Habits { Now = Now }; h.Prefetch["ARMOURYCRATE.SERVICE.EXE"] = Now.AddDays(-4);
            Assert.Equal(Now.AddDays(-4), h.LastUsed(new[] { "ArmouryCrate*.exe" }), "wildcard matches Prefetch name");
        }

        static Recommendation Tight()
        {
            var rec = Pc();
            rec.Suggestions.Add(S("temp-user", "C:", 2 * GB, "safe", "clean", "delete-files", false, 2.0));
            rec.Suggestions.Add(S("hibernation", "C:", 6 * GB, "low", "reduced", "hibernate-reduced", true, 3.0, "off", "hibernate-off", true, 6.0));
            var pf = S("pagefile", "C:", 16 * GB, "low", "split", "pagefile-split", true, 12.0, "move", "pagefile-move", true, 16.0);
            pf.TargetDrive = "D:";
            rec.Suggestions.Add(pf);
            rec.Suggestions.Add(S("reserved-storage", "C:", 7 * GB, "low", "off", "reserved-off", true, 7.0));
            rec.Suggestions.Add(S("component-store", "C:", 5 * GB, "medium", "cleanup", "component-cleanup", false, 4.0, "resetbase", "component-resetbase", false, 5.0));
            foreach (var s in rec.Suggestions) s.Key = s.RuleId + "|x";
            return rec;
        }

        public static void TestEscalationReachesTarget()
        {
            var rec = Tight();
            var ad = Advisor.Recommend(rec, new Habits { Now = Now }, "C:", 35 * GB, 40 * GB);
            Func<string, string> c = id => ad.ChoiceFor(rec.Suggestions.First(s => s.RuleId == id));
            // comfortable: temp 2 + hibernation reduced 3 + component cleanup 4 = 19 GB free; then the largest reversible low-risk steps
            Assert.Equal("clean", c("temp-user"), "junk cleaned");
            Assert.Equal("split", c("pagefile"), "page file split first (+12)");
            Assert.Equal("off", c("reserved-storage"), "then reserved storage (+7)");
            Assert.Equal("reduced", c("hibernation"), "hibernation not raised further: target met");
            Assert.Equal("cleanup", c("component-store"), "resetbase is a last resort");
            Assert.Equal(38 * GB, ad.FreeAfter, "10 + 2 + 3 + 4 + 12 + 7");
            Assert.True(ad.MeetsTarget, "target met");
            Assert.Equal(2, ad.ForTarget.Count, "two options raised for the target");
            Assert.True(ad.ReasonFor(rec.Suggestions.First(s => s.RuleId == "pagefile")).StartsWith("Needed to reach your target (35"), "reason names the target");

            // an impossible target takes every reversible step first and the last resorts at the end, then says so
            ad = Advisor.Recommend(rec, new Habits { Now = Now }, "C:", 100 * GB, 110 * GB);
            Assert.Equal("move", c("pagefile"), "page file moved");
            Assert.Equal("off", c("hibernation"), "hibernation off");
            Assert.Equal("resetbase", c("component-store"), "resetbase at last");
            Assert.Equal(46 * GB, ad.FreeAfter, "10 + 2 + 6 + 16 + 7 + 5 (the page file lands on D:, so C: gains all of it)");
            Assert.True(!ad.MeetsTarget && ad.Notes.Any(n => n.Contains("below your target")), "says the target cannot be reached");
        }

        public static void TestCompareAndPlanState()
        {
            var rec = Tight();
            foreach (var s in rec.Suggestions) { s.Presets["minimal"] = "keep"; s.Presets["balanced"] = s.Actions[1].Id; s.Presets["aggressive"] = s.Actions.Last().Id; }
            var ad = Advisor.Recommend(rec, new Habits { Now = Now }, "C:", 35 * GB, 40 * GB);
            var cmp = Advisor.Compare(rec, ad);
            Assert.Equal(4, cmp.Count, "three presets and the recommendation");
            var min = cmp.First(p => p.Id == "minimal"); var agg = cmp.First(p => p.Id == "aggressive"); var r = cmp.First(p => p.Id == "recommended");
            Assert.Equal(10 * GB, min.SystemFreeAfter, "Minimal changes nothing here");
            Assert.True(!min.MeetsTarget && r.MeetsTarget, "only the recommendation is enough and gentle");
            Assert.Equal(-16 * GB, agg.PerDrive["D:"], "Aggressive puts the whole page file on D:");
            Assert.Equal(2, r.Irreversible, "temp clean and component cleanup cannot be undone");

            using (var t = new TempDir())
            {
                string file = Path.Combine(t.Path, "plan.json");
                var st = new PlanState { Mode = "recommended", TargetLowGb = 50, TargetHighGb = 45 };
                st.Overrides["pagefile|x"] = "keep";
                st.Overrides["gone|x"] = "move";
                st.Save(file);
                var back = PlanState.Load(file);
                Assert.Equal(50.0, back.TargetLowGb, "target kept");
                Assert.Equal(55.0, back.TargetHighGb, "upper bound below lower is corrected");
                var pf = rec.Suggestions.First(s => s.RuleId == "pagefile");
                Assert.Equal("keep", back.ChoiceFor(pf, ad), "owner's own choice wins");
                Assert.Equal(ad.ChoiceFor(rec.Suggestions[0]), back.ChoiceFor(rec.Suggestions[0], ad), "others follow the recommendation");
                pf.Actions.RemoveAll(a => a.Id == "keep");
                Assert.Equal("split", back.ChoiceFor(pf, ad), "an override for an option that no longer exists is ignored");
                System.IO.File.WriteAllText(file, "{ not json");
                Assert.Equal("recommended", PlanState.Load(file).Mode, "broken file: defaults");
            }
        }
    }
}
