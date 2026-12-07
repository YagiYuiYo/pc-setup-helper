// Rule catalogue, classifier and recommender, against made-up reports and temporary folders.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class ClassifierTests
    {
        const long GB = 1L << 30, MB = 1L << 20;

        static RuleCatalog Catalog()
        {
            string file = Path.Combine(Path.GetDirectoryName(Runner.Fixtures), "..", "rules", "storage-rules.json");
            return RuleCatalog.Load(file);
        }

        /// <summary>Tokens that point into a temporary folder, so rules run against a made-up PC.</summary>
        static PathTokens Tokens(TempDir t)
        {
            var k = new PathTokens();
            k.Values["SystemDrive"] = t.Path.Substring(0, 2);
            foreach (var name in new[] { "SystemRoot", "ProgramData", "ProgramFiles", "ProgramFilesX86", "UserProfile", "Documents", "Downloads" })
                k.Values[name] = t.Sub(name);
            k.Values["AppData"] = t.Sub(@"UserProfile\AppData\Roaming");
            k.Values["LocalAppData"] = t.Sub(@"UserProfile\AppData\Local");
            k.Values["Temp"] = t.Sub(@"UserProfile\AppData\Local\Temp");
            k.Values["UserSid"] = "S-1-5-21-1-2-3-1001";
            return k;
        }

        static void File(string path, long bytes, DateTime? lastWrite = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var f = new FileStream(path, FileMode.Create)) f.SetLength(bytes);
            if (lastWrite.HasValue) System.IO.File.SetLastWriteTime(path, lastWrite.Value);
        }

        static RuleCatalog Only(RuleCatalog c, params string[] ids)
        {
            c.Rules = c.Rules.Where(r => ids.Contains(r.Id)).ToList();
            return c;
        }

        // ---------- catalogue ----------

        public static void TestShippedCatalogueIsValid()
        {
            var c = Catalog();
            var errors = c.Validate();
            Assert.True(errors.Count == 0, "catalogue problems: " + string.Join("; ", errors.ToArray()));
            foreach (var id in new[] { "itunes-iphone-temp", "armoury-crate-logs", "memory-dump", "temp-user", "chrome-ai-model", "chrome-cache",
                                       "windowsapps-orphans", "search-index", "teams-cache", "component-store" })
                Assert.True(c.Rule(id) != null, "seed rule " + id);
            Assert.True(c.Protected.Any(p => p.EndsWith("vm_bundles")), "Claude's vm_bundles is protected");
            Assert.Equal(9, c.Categories.Count, "categories");
            Assert.True(c.RolePresets.Any(p => p.Roles.Count == 5), "the C/D/E/F/G preset");
            Assert.True(c.Rule("component-store").Action("resetbase").Reversible == false, "reset base is marked irreversible");
        }

        public static void TestValidateCatchesBrokenRule()
        {
            var c = RuleCatalog.Parse("{\"categories\":[{\"id\":\"junk\",\"name\":\"Junk\"}],\"sections\":[{\"id\":\"junk\",\"name\":\"J\"}],\"rules\":[" +
                "{\"id\":\"x\",\"title\":\"X\",\"why\":\"w\",\"category\":\"nope\",\"section\":\"junk\",\"risk\":\"scary\",\"detect\":\"folder\",\"paths\":[\"{Temp}\"]," +
                "\"actions\":[{\"id\":\"keep\",\"label\":\"Keep\",\"kind\":\"keep\",\"reversible\":true}],\"presets\":{\"minimal\":\"keep\",\"balanced\":\"gone\",\"aggressive\":\"keep\"}}]}");
            var e = string.Join("|", c.Validate().ToArray());
            Assert.True(e.Contains("unknown category"), "category");
            Assert.True(e.Contains("unknown risk"), "risk");
            Assert.True(e.Contains("preset 'balanced'"), "preset naming a missing action");
        }

        // ---------- tokens and detection ----------

        public static void TestTokensWildcardsAndAnyDrive()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                foreach (var prof in new[] { "Default", "Profile 1", "示例 档案" })
                    File(t.Sub(@"UserProfile\AppData\Local\Google\Chrome\User Data\" + prof + @"\Cache\data_1"), 60 * MB);
                var found = k.Resolve(@"{LocalAppData}\Google\Chrome\User Data\*\Cache");
                Assert.Equal(3, found.Count, "one cache per profile, CJK name included");
                k.Drives = new List<string> { "C:", "D:" };
                Assert.Equal(2, k.Expand(@"{AnyDrive}\$Recycle.Bin\{UserSid}").Count, "{AnyDrive} gives one path per drive");
                k.Values.Remove("UserSid");
                Assert.Equal(0, k.Expand(@"{AnyDrive}\$Recycle.Bin\{UserSid}").Count, "a missing token drops the pattern");
            }
        }

        public static void TestTempRuleCountsOnlyOldFiles()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                File(t.Sub(@"UserProfile\AppData\Local\Temp\old.tmp"), 3 * MB, DateTime.Now.AddDays(-3));
                File(t.Sub(@"UserProfile\AppData\Local\Temp\sub\old2.tmp"), 2 * MB, DateTime.Now.AddDays(-10));
                File(t.Sub(@"UserProfile\AppData\Local\Temp\new.tmp"), 7 * MB);
                var d = Classifier.Detect(Only(Catalog(), "temp-user"), k, null, null);
                Assert.Equal(1, d.Findings.Count, "one finding");
                Assert.Equal(5 * MB, d.Findings[0].Bytes, "only files older than a day");
                Assert.Equal(5 * MB, d.Findings[0].Reclaim["clean"], "reclaim of the clean action");
                Assert.Equal(0L, d.Findings[0].Reclaim["keep"], "keep frees nothing");
            }
        }

        public static void TestFilePatternAndMinimumSize()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                File(t.Sub(@"ProgramData\ASUS\ARMOURY CRATE Diagnosis\AsusLog\RF_RSSITool.log"), 40 * MB);
                File(t.Sub(@"ProgramData\ASUS\ARMOURY CRATE Diagnosis\settings.json"), 9 * MB);
                File(t.Sub(@"UserProfile\AppData\Local\Google\Chrome\User Data\Default\Cache\small"), 10 * MB);   // under the 50 MB minimum
                var d = Classifier.Detect(Only(Catalog(), "armoury-crate-logs", "chrome-cache"), k, null, null);
                Assert.Equal(1, d.Findings.Count, "only the logs (the small cache is below minBytes)");
                Assert.Equal(40 * MB, d.Findings[0].Bytes, "*.log only");
            }
        }

        public static void TestProtectedAndLinkedFoldersAreSkipped()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                File(t.Sub(@"UserProfile\AppData\Roaming\Claude\vm_bundles\rootfs.vhdx"), 5 * MB);
                File(t.Sub(@"elsewhere\gradle\cache.bin"), 400 * MB);
                TempDir.Cmd("mklink /J \"" + t.Sub(@"UserProfile\.gradle") + "\" \"" + t.Sub(@"elsewhere\gradle") + "\"");
                var c = Catalog();
                c.Rules = c.Rules.Where(r => r.Id == "move-dev-caches").ToList();
                c.Rules.Add(new Rule { Id = "test-claude", Title = "t", Why = "w", Category = "junk", Section = "junk", Risk = "safe", Detect = "folder",
                                       Paths = new List<string> { @"{AppData}\Claude\vm_bundles", @"{AppData}" },
                                       Actions = new List<RuleAction> { new RuleAction { Id = "keep", Label = "Keep", Kind = "keep", Reversible = true } } });
                var d = Classifier.Detect(c, k, null, null);
                Assert.Equal(0, d.Findings.Count, "nothing: one is protected, one contains a protected folder, one is already a junction");
                Assert.True(d.Skipped.Any(s => s.Contains("already a link")), "junction noted");
                Assert.Equal(2, d.Skipped.Count(s => s.Contains("protected")), "protected folder and its parent");
            }
        }

        public static void TestIsProtected()
        {
            var prot = new List<string> { @"C:\Users\a\AppData\Roaming\Claude", @"C:\Users\a\.claude-*" };
            Assert.True(Classifier.IsProtected(@"C:\Users\a\AppData\Roaming\Claude\vm_bundles", prot), "inside");
            Assert.True(Classifier.IsProtected(@"C:\Users\a\AppData\Roaming", prot), "contains");
            Assert.True(Classifier.IsProtected(@"C:\Users\a\.claude-science\conda", prot), "wildcard");
            Assert.True(!Classifier.IsProtected(@"C:\Users\a\AppData\Roaming\ClaudeOther", prot), "a similar name is not protected");
            Assert.True(!Classifier.IsProtected(@"D:\Users\a\AppData\Roaming\Claude", prot), "other drive");
        }

        // ---------- builtins ----------

        public static void TestWindowsAppsOrphans()
        {
            var reg = new List<string> { "Contoso.Notes_2.0.0.0_x64__abc123", "Contoso.Notes_2.0.0.0_neutral_split.scale-125_abc123", "Fabrikam.Runtime_1.5.0.0_x64__xyz789" };
            var folders = new List<Classifier.AppFolder>
            {
                new Classifier.AppFolder { Name = "Contoso.Notes_2.0.0.0_x64__abc123", Bytes = 100 },               // current: never
                new Classifier.AppFolder { Name = "Contoso.Notes_1.9.0.0_x64__abc123", Bytes = 90 },                // old version: orphan
                new Classifier.AppFolder { Name = "Contoso.Notes_1.9.0.0_neutral_split.scale-125_abc123", Bytes = 5 },  // old resource: orphan
                new Classifier.AppFolder { Name = "Contoso.Notes_2.1.0.0_x64__abc123", Bytes = 100 },               // newer (staged update): keep
                new Classifier.AppFolder { Name = "Unknown.App_1.0.0.0_x64__qqq111", Bytes = 50 },                  // family unknown: keep
                new Classifier.AppFolder { Name = "Deleted", Bytes = 10 },
                new Classifier.AppFolder { Name = "MutableBackup", Bytes = 10 }
            };
            var o = Classifier.Orphans(folders, reg);
            Assert.Equal(2, o.Count, "two old versions");
            Assert.True(o.All(x => x.Name.Contains("_1.9.0.0_")), "only 1.9");
            Assert.Equal(0, Classifier.Orphans(folders, new List<string>()).Count, "empty registered list: nothing at all");
        }

        public static void TestWindowsAppsRuleSkipsWhenRegisteredListEmpty()
        {
            using (var t = new TempDir())
            {
                var rep = new StorageReport { Admin = new AdminDetails() };
                rep.Admin.WindowsApps.Add(new Classifier.AppFolder { Name = "Contoso.Notes_1.0.0.0_x64__abc123", Bytes = 5 * GB });
                var d = Classifier.Detect(Only(Catalog(), "windowsapps-orphans"), Tokens(t), rep, null);
                Assert.Equal(0, d.Findings.Count, "no suggestion");
                Assert.True(d.Skipped.Any(s => s.Contains("empty")), "reason recorded");
                rep.Admin = null;
                d = Classifier.Detect(Only(Catalog(), "windowsapps-orphans"), Tokens(t), rep, null);
                Assert.True(d.Findings.Count == 1 && d.Findings[0].NeedsAdmin, "without administrator details it asks for them");
            }
        }

        public static void TestComponentStoreParsing()
        {
            string text = "Windows Explorer Reported Size of Component Store : 8.35 GB\r\n\r\nActual Size of Component Store : 8.11 GB\r\n\r\n" +
                          "    Shared with Windows : 5.51 GB\r\n    Backups and Disabled Features : 2.36 GB\r\n    Cache and Temporary Data :  239.05 MB\r\n\r\n" +
                          "Date of Last Cleanup : 2026-10-01 10:00:00\r\n\r\nNumber of Reclaimable Packages : 3\r\nComponent Store Cleanup Recommended : Yes\r\n";
            var c = Classifier.ParseComponentStore(text);
            Assert.Equal((long)(2.36 * GB), c.Backups, "backups");
            Assert.Equal((long)(239.05 * MB), c.Cache, "cache");
            Assert.Equal(3, c.Reclaimable, "reclaimable packages");
            Assert.True(c.Recommended, "recommended");
            Assert.True(Classifier.ParseComponentStore("Error: 740 Elevated permissions are required") == null, "error text gives null");
        }

        public static void TestHibernationAndPagefile()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t); k.Values["SystemDrive"] = "C:";
                var rep = SampleReport();
                rep.Space.HiberfilBytes = 12 * GB; rep.Space.HiberFileType = 2;
                rep.Space.PagefileBytes = 16 * GB; rep.Space.PagingFiles.Add(@"?:\pagefile.sys");
                var d = Classifier.Detect(Only(Catalog(), "hibernation", "pagefile"), k, rep, null);
                var h = d.Findings.First(f => f.Rule.Id == "hibernation");
                Assert.Equal(6 * GB, h.Reclaim["reduced"], "full -> reduced frees about half");
                Assert.Equal(12 * GB, h.Reclaim["off"], "off frees all");
                var p = d.Findings.First(f => f.Rule.Id == "pagefile");
                Assert.Equal("D:", p.TargetDrive, "page file goes to the other partition of the same NVMe disk");
                Assert.Equal(12 * GB, p.Reclaim["split"], "keeps 4 GB on C:");

                rep.Space.PagefileBytes = 4 * GB; rep.Space.PagingFiles = new List<string> { @"C:\pagefile.sys 4096 4096", @"D:\pagefile.sys 0 0" };
                d = Classifier.Detect(Only(Catalog(), "pagefile"), k, rep, null);
                Assert.Equal(0, d.Findings.Count, "already split: nothing to suggest");
            }
        }

        // ---------- categories ----------

        /// <summary>A made-up PC: C: 200 GB NVMe (10 GB free) with D: on the same disk, E: a 4 TB old hard disk.</summary>
        static StorageReport SampleReport()
        {
            var r = new StorageReport();
            var nvme = new PhysicalDiskInfo { DeviceId = "0", Model = "Example NVMe", MediaType = "SSD", BusType = "NVMe", Health = "Healthy", Size = 1000 * GB };
            nvme.Partitions.Add(new PartitionInfo { Letter = "C:", Kind = "Data", Size = 200 * GB, IsBoot = true });
            nvme.Partitions.Add(new PartitionInfo { Letter = "D:", Kind = "Data", Size = 730 * GB });
            var hdd = new PhysicalDiskInfo { DeviceId = "1", Model = "Example HDD", MediaType = "HDD", BusType = "SATA", Health = "Healthy", Size = 4000 * GB, PowerOnHours = 41234 };
            hdd.Partitions.Add(new PartitionInfo { Letter = "E:", Kind = "Data", Size = 3700 * GB });
            r.Disks.Add(nvme); r.Disks.Add(hdd);
            r.DriveSpace["C:"] = new[] { 200 * GB, 10 * GB };
            r.DriveSpace["D:"] = new[] { 730 * GB, 500 * GB };
            r.DriveSpace["E:"] = new[] { 3700 * GB, 1800 * GB };
            r.Space.SystemDrive = "C:";
            return r;
        }

        static FolderStat F(string path, int depth, long bytes) { return new FolderStat { Path = path, Depth = depth, Bytes = bytes }; }

        public static void TestCategoriesMatchUsedSpace()
        {
            var k = new PathTokens();
            k.Values["SystemDrive"] = "C:"; k.Values["SystemRoot"] = @"C:\Windows"; k.Values["ProgramFiles"] = @"C:\Program Files";
            k.Values["ProgramFilesX86"] = @"C:\Program Files (x86)"; k.Values["ProgramData"] = @"C:\ProgramData";
            k.Values["UserProfile"] = @"C:\Users\a"; k.Values["Temp"] = @"C:\Users\a\AppData\Local\Temp";
            k.Drives = new List<string> { "C:", "D:", "E:" };
            var rep = SampleReport();
            var c = new DriveScan { Root = @"C:\" };
            c.FolderStats.Add(F(@"C:\", 0, 200 * GB));            // more than the 190 GB used: hard links counted twice
            c.FolderStats.Add(F(@"C:\Windows", 1, 40 * GB));
            c.FolderStats.Add(F(@"C:\Program Files", 1, 30 * GB));
            c.FolderStats.Add(F(@"C:\Users", 1, 100 * GB));
            c.FolderStats.Add(F(@"C:\Users\a", 2, 100 * GB));
            c.FolderStats.Add(F(@"C:\Users\a\AppData", 3, 60 * GB));
            c.BigFiles.Add(new FileStat { Path = @"C:\pagefile.sys", Bytes = 16 * GB });
            c.BigFiles.Add(new FileStat { Path = @"C:\hiberfil.sys", Bytes = 12 * GB });
            rep.Drives.Add(c);
            var e = new DriveScan { Root = @"E:\" };
            e.FolderStats.Add(F(@"E:\", 0, 1800 * GB));
            e.FolderStats.Add(F(@"E:\SteamLibrary", 1, 1500 * GB));
            rep.Drives.Add(e);
            rep.Games.Add(new GameInfo { Store = "Steam", Name = "Example Shooter", Library = @"E:\SteamLibrary", Folder = @"E:\SteamLibrary\steamapps\common\Example Shooter", Bytes = 25 * GB });

            var junk = new Finding { Rule = Catalog().Rule("temp-user"), Path = @"C:\Users\a\AppData\Local\Temp", Drive = "C:", Bytes = 2 * GB };
            var cat = Classifier.Categories(Catalog(), k, rep, new List<Finding> { junk });
            var cc = cat["C:"];
            Assert.Equal(190 * GB, cc.Values.Sum(), "C: categories add up to the used space");
            Assert.Equal(28 * GB, cc["pagehib"], "page file + hibernation from the root");
            Assert.Equal(30 * GB, cc["programs"], "Program Files");
            Assert.Equal(40 * GB, cc["personal"], "user profile outside AppData");
            Assert.Equal(58 * GB, cc["appdata"], "AppData minus the old temp files");
            Assert.Equal(2 * GB, cc["junk"], "old temp files counted as junk");
            Assert.Equal(2 * GB, cc["other"], "root files that are not page or hibernation files");
            Assert.Equal(30 * GB, cc["windows"], "Windows minus the 10 GB counted twice");
            Assert.Equal(1500 * GB, cat["E:"]["games"], "Steam library");
            Assert.Equal(1900 * GB, cat["E:"].Values.Sum(), "E: adds up to used space");
        }

        // ---------- recommender ----------

        public static void TestRolesAutoAndPreset()
        {
            var cat = Catalog(); var rep = SampleReport();
            var roles = Recommender.Roles(cat, rep, "auto", "C:");
            Assert.Equal("system", roles.First(r => r.Letter == "C:").Role, "C: system");
            Assert.Equal("apps", roles.First(r => r.Letter == "D:").Role, "NVMe data partition: apps");
            var e = roles.First(r => r.Letter == "E:");
            Assert.Equal("games", e.Role, "large HDD: games and backups");
            Assert.True(e.Warning.Contains("41,234") && e.Warning.Contains("second copy"), "old HDD warning: " + e.Warning);
            roles = Recommender.Roles(cat, rep, "letters", "C:");
            Assert.Equal("games", roles.First(r => r.Letter == "E:").Role, "preset E: games");
            Assert.True(roles.First(r => r.Letter == "D:").Reason.StartsWith("Set by the preset"), "preset reason");
        }

        public static void TestSuggestionsGamesProgramsAndBackups()
        {
            var cat = Catalog(); var rep = SampleReport();
            var now = new DateTime(2026, 12, 8);
            rep.Games.Add(new GameInfo { Store = "Steam", Name = "Example Shooter", Folder = @"E:\SteamLibrary\steamapps\common\Example Shooter", Bytes = 25 * GB, LastPlayed = now.AddDays(-3) });
            rep.Games.Add(new GameInfo { Store = "Epic", Name = "Example Shooter", Folder = @"D:\Epic Games\ExampleShooter", Bytes = 24 * GB, LastPlayed = now.AddDays(-200) });
            rep.Games.Add(new GameInfo { Store = "Steam", Name = "Old Puzzle", Folder = @"E:\SteamLibrary\steamapps\common\Old Puzzle", Bytes = 1 * GB, LastPlayed = now.AddDays(-400) });
            rep.Programs.Add(new ProgramInfo { Name = "Never Used Suite", Location = @"C:\Program Files\Never", Bytes = 900 * MB, Exes = new List<string> { "never.exe" } });
            rep.Programs.Add(new ProgramInfo { Name = "Daily Tool", Location = @"C:\Program Files\Daily", Bytes = 900 * MB, Exes = new List<string> { "daily.exe" }, LastRun = now.AddDays(-1) });
            var k = new PathTokens(); k.Values["SystemDrive"] = "C:";

            var rec = Recommender.Build(cat, k, rep, new Detection(), "auto", now);
            Assert.True(rec.Suggestions.Any(s => s.Title == "Example Shooter is on a hard disk"), "recently played game on HDD");
            Assert.True(!rec.Suggestions.Any(s => s.Title.StartsWith("Old Puzzle")), "not played recently: no suggestion");
            var dup = rec.Suggestions.First(s => s.Title.Contains("installed 2 times"));
            Assert.Equal(24 * GB, dup.Bytes, "the copy not played recently can go");
            Assert.True(!rec.Suggestions.Any(s => s.Section == "programs"), "no Prefetch: no unused-program guesses");
            Assert.True(rec.Notes.Any(n => n.Contains("Administrator details")), "note asks for administrator details");
            Assert.True(rec.Suggestions.Any(s => s.Title == "Second copy of personal data on E:" && s.Risk == "high"), "old HDD: second copy");

            rep.Admin = new AdminDetails { CollectedAt = now };
            rep.Admin.Prefetch["DAILY.EXE"] = now.AddDays(-1);
            rep.Admin.Prefetch["OTHER.EXE"] = now.AddDays(-90);
            rec = Recommender.Build(cat, k, rep, new Detection(), "auto", now);
            var unused = rec.Suggestions.Where(s => s.Section == "programs").ToList();
            Assert.Equal(1, unused.Count, "one unused program");
            Assert.Equal("Never Used Suite", unused[0].Title, "the one never run");
            Assert.Equal(90, rec.PrefetchDays, "Prefetch window");
            Assert.Equal("keep", unused[0].Choice("balanced"), "uninstalling is never picked by Balanced");
        }

        public static void TestGroupingNoOpPresetsAndSteamTools()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                foreach (var prof in new[] { "Default", "Profile 1" })
                    File(t.Sub(@"UserProfile\AppData\Local\Google\Chrome\User Data\" + prof + @"\Cache\data"), 60 * MB);
                var rep = SampleReport();
                rep.Space.HiberfilBytes = 6 * GB; rep.Space.HiberFileType = 1;   // already reduced
                rep.Games.Add(new GameInfo { Store = "Steam", Id = "228980", Name = "Steamworks Common Redistributables", Folder = @"D:\SteamLibrary\steamapps\common\Steamworks Shared", Bytes = 400 * MB });
                rep.Games.Add(new GameInfo { Store = "Steam", Id = "228980", Name = "Steamworks Common Redistributables", Folder = @"E:\SteamLibrary\steamapps\common\Steamworks Shared", Bytes = 400 * MB, LastPlayed = DateTime.Now });
                var cat = Only(Catalog(), "chrome-cache", "hibernation");
                var rec = Recommender.Build(cat, k, rep, Classifier.Detect(cat, k, rep, null), "auto", DateTime.Now);
                var cache = rec.Suggestions.Where(s => s.RuleId == "chrome-cache").ToList();
                Assert.Equal(1, cache.Count, "two profiles' caches are one row");
                Assert.Equal(2, cache[0].Paths.Count, "both folders listed");
                Assert.Equal(120 * MB, cache[0].ReclaimOf("empty"), "sizes added");
                Assert.True(cache[0].Path.EndsWith("User Data"), "row shows the common folder: " + cache[0].Path);
                var hib = rec.Suggestions.First(s => s.RuleId == "hibernation");
                Assert.Equal("keep", hib.Choice("balanced"), "already reduced: Balanced does not pick 'reduced'");
                Assert.Equal("off", hib.Choice("aggressive"), "Aggressive still turns it off");
                Assert.True(!rec.Suggestions.Any(s => s.Category == "games"), "Steam's shared runtimes are not games");
            }
        }

        public static void TestPresetsProjectionAndRelocation()
        {
            using (var t = new TempDir())
            {
                var k = Tokens(t);
                File(t.Sub(@"UserProfile\AppData\Local\Temp\old.tmp"), 30 * MB, DateTime.Now.AddDays(-5));
                File(t.Sub(@"UserProfile\AppData\Local\Google\Chrome\User Data\Default\Cache\c"), 80 * MB);
                File(t.Sub(@"UserProfile\.gradle\caches\big.bin"), 400 * MB);
                var cat = Only(Catalog(), "temp-user", "chrome-cache", "move-dev-caches");
                var rep = SampleReport();
                string sys = t.Path.Substring(0, 2).ToUpperInvariant();
                // make the temp folder's drive the system drive of the made-up PC, with D: on the same disk
                rep.Disks[0].Partitions[0].Letter = sys;
                rep.DriveSpace[sys] = new[] { 200 * GB, 10 * GB };
                if (sys != "C:") rep.DriveSpace.Remove("C:");
                var det = Classifier.Detect(cat, k, rep, null);
                var rec = Recommender.Build(cat, k, rep, det, "auto", DateTime.Now);

                var min = Recommender.Project(rec.Suggestions, s => s.Choice("minimal"), false);
                var bal = Recommender.Project(rec.Suggestions, s => s.Choice("balanced"), false);
                Assert.Equal(30 * MB, min[sys], "Minimal: temp only");
                Assert.Equal(510 * MB, bal[sys], "Balanced: temp + cache + gradle moved");
                Assert.Equal(-400 * MB, bal["D:"], "the moved folder uses space on D:");
                var move = rec.Suggestions.First(s => s.RuleId == "move-dev-caches");
                Assert.Equal("D:", move.TargetDrive, "relocation goes to the apps drive");
                Assert.True(move.Target.StartsWith(@"D:\Moved from "), "target folder: " + move.Target);
                Assert.True(Recommender.ManualSteps(rec.Suggestions, s => s.Choice("balanced")).Any(m => m.Contains("Disk Management")), "partition note");
            }
        }
    }
}
