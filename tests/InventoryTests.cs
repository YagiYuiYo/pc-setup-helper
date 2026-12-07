// Inventory parsing against made-up fixtures (tests\fixtures): Steam, Epic, programs' install folders,
// Prefetch names, the administrator-details JSON, file types and saving/loading a report.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class InventoryTests
    {
        static string Fx(string rel) { return File.ReadAllText(Path.Combine(Runner.Fixtures, rel), Encoding.UTF8); }

        public static void TestSteamLibrariesNewFormat()
        {
            var libs = Inventory.SteamLibraries(Fx(@"steam\libraryfolders.vdf"));
            Assert.Equal(3, libs.Count, "libraries");
            Assert.Equal(@"C:\Program Files (x86)\Steam", libs[0], "first library, single backslashes");
            Assert.Equal(@"F:\游戏 Library", libs[2], "CJK library path with a space");
        }

        public static void TestSteamLibrariesOldFormat()
        {
            var libs = Inventory.SteamLibraries(Fx(@"steam\libraryfolders-old.vdf"));
            Assert.Equal(1, libs.Count, "libraries");
            Assert.Equal(@"D:\Games\Steam", libs[0], "old numbered entry");
        }

        public static void TestSteamManifest()
        {
            var g = Inventory.SteamManifest(Fx(@"steam\appmanifest_440.acf"));
            Assert.Equal("440", g.Id, "app id");
            Assert.Equal("Example Shooter", g.Name, "name");
            Assert.Equal(25000000000L, g.Bytes, "SizeOnDisk");
            Assert.Equal(new DateTime(2024, 12, 6, 15, 46, 40, DateTimeKind.Utc), g.LastPlayed.ToUniversalTime(), "LastPlayed (unix time)");
            Assert.True(Inventory.SteamManifest("not a manifest") == null, "garbage gives null");
        }

        public static void TestEpicManifest()
        {
            var g = Inventory.EpicManifest(Fx(@"epic\EXAMPLE0001.item"));
            Assert.Equal("Example Racer", g.Name, "name");
            Assert.Equal(41234567890L, g.Bytes, "size");
            Assert.Equal(@"E:\Epic Games", g.Library, "library");
        }

        public static void TestExePath()
        {
            Assert.Equal(@"C:\Program Files\Example App\app.exe", Inventory.ExePath("\"C:\\Program Files\\Example App\\app.exe\",0"), "quoted icon with index");
            Assert.Equal(@"D:\Apps\Tool\unins000.exe", Inventory.ExePath(@"D:\Apps\Tool\unins000.exe /SILENT"), "unquoted with switch");
            Assert.Equal(@"D:\Apps\示例 工具\app.ico", Inventory.ExePath(@"D:\Apps\示例 工具\app.ico"), "CJK path with a space");
            Assert.Equal("", Inventory.ExePath("MsiExec.exe /X{11111111-2222-3333-4444-555555555555}"), "msiexec has no folder");
            Assert.Equal("", Inventory.ExePath(""), "empty");
        }

        public static void TestResolveLocation()
        {
            string src;
            Assert.Equal(@"D:\Apps\Tool", Inventory.ResolveLocation(@"D:\Apps\Tool\", "", "", out src), "InstallLocation wins");
            Assert.Equal("InstallLocation", src, "source");
            Assert.Equal(@"D:\Apps\Viewer", Inventory.ResolveLocation("", @"""D:\Apps\Viewer\viewer.exe"",0", "", out src), "DisplayIcon fallback");
            Assert.Equal("DisplayIcon", src, "source");
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Assert.Equal(@"D:\Apps\Other", Inventory.ResolveLocation("", win + @"\Installer\{X}\icon.exe", @"D:\Apps\Other\uninstall.exe /S", out src), "Windows Installer icon skipped, uninstaller used");
            Assert.Equal("", Inventory.ResolveLocation("", win + @"\System32\x.dll", "MsiExec.exe /X{Y}", out src), "nothing usable");
            Assert.Equal("", Inventory.ResolveLocation(@"C:\", "", "", out src), "a drive root is not a program folder");
        }

        public static void TestPrefetchExe()
        {
            Assert.Equal("CHROME.EXE", Inventory.PrefetchExe("CHROME.EXE-1A2B3C4D.pf"), "normal");
            Assert.Equal("示例.EXE", Inventory.PrefetchExe("示例.EXE-0F0F0F0F.pf"), "CJK name");
            Assert.True(Inventory.PrefetchExe("Layout.ini") == null, "not a prefetch file");
            Assert.True(Inventory.PrefetchExe("AgAppLaunch.db") == null, "database file");
        }

        public static void TestAdminDetailsAndPrefetchMatching()
        {
            var disks = new List<PhysicalDiskInfo> { new PhysicalDiskInfo { DeviceId = "0" }, new PhysicalDiskInfo { DeviceId = "1" } };
            var a = Inventory.ParseAdmin(Fx("storage-admin.json"), disks);
            Assert.Equal(2, a.Prefetch.Count, "two programs (the .ini is ignored, the two EXAMPLEAPP files merge)");
            Assert.Equal(new DateTime(2026, 11, 20, 13, 30, 0, DateTimeKind.Utc), a.Prefetch["EXAMPLEAPP.EXE"].ToUniversalTime(), "newest of the two records");
            Assert.Equal(41234L, disks[1].PowerOnHours, "reliability counters on disk 1 (single object, not array)");
            Assert.Equal(-1, disks[0].Wear, "disk 0 has no counters");
            Assert.True(a.ComponentStore.Contains("Cleanup Recommended"), "component store text kept");
            Assert.Equal(3221225472L, a.FolderSizes[@"c:\programdata\microsoft\search\data"], "folder size (single object, case-insensitive path)");
            Assert.Equal(2, a.WindowsApps.Count, "WindowsApps folders");
            Assert.Equal(1, a.Registered.Count, "one registered package (a single string, not an array)");
            Assert.Equal(1, Classifier.Orphans(a.WindowsApps, a.Registered).Count, "the old version is an orphan");

            var progs = new List<ProgramInfo> { new ProgramInfo { Name = "Example", Exes = new List<string> { "exampleapp.exe" } }, new ProgramInfo { Name = "Unused", Exes = new List<string> { "never.exe" } } };
            Inventory.ApplyPrefetch(progs, a);
            Assert.Equal(new DateTime(2026, 11, 20), progs[0].LastRun.ToUniversalTime().AddHours(8).Date, "last run applied (case-insensitive)");
            Assert.Equal(DateTime.MinValue, progs[1].LastRun, "no record, no date");
        }

        public static void TestJsonListSingleAndArray()
        {
            Assert.Equal(1, Inventory.JsonList("{\"Name\":\"a\"}").Count, "single object");
            Assert.Equal(2, Inventory.JsonList("[{\"Name\":\"a\"},{\"Name\":\"b\"}]").Count, "array");
            Assert.Equal(0, Inventory.JsonList("").Count, "empty output");
        }

        public static void TestFileTypes()
        {
            Assert.Equal("Video", FileTypes.Of(".MKV"), "case-insensitive");
            Assert.Equal("CAD & design", FileTypes.Of(".sldprt"), "SolidWorks part");
            Assert.Equal("Other", FileTypes.Of(".xyz"), "unknown");
            Assert.Equal("Other", FileTypes.Of(null), "null");
            Assert.Equal("No extension", FileTypes.Of("(none)"), "no extension");
            Assert.Equal("Game & app data", FileTypes.Of(".rpf"), "game archive");
        }

        public static void TestReportRoundTrip()
        {
            var r = new StorageReport { ScannedAt = new DateTime(2026, 12, 1, 10, 0, 0) };
            r.DriveSpace["C:"] = new[] { 200L << 30, 10L << 30 };
            var d = new DriveScan { Root = @"C:\", Bytes = 190L << 30 };
            d.FolderStats.Add(new FolderStat { Path = @"C:\Users\示例", Depth = 2, Bytes = 1234 });
            r.Drives.Add(d);
            r.Programs.Add(new ProgramInfo { Name = "Example", Location = @"D:\Apps\Example", Bytes = 99 });
            r.Admin = new AdminDetails();
            var back = Json.Read<StorageReport>(Json.Write(r));
            Assert.Equal(190L << 30, back.Used("C:"), "used space from DriveSpace");
            Assert.Equal(@"C:\Users\示例", back.Drive("C:").FolderStats[0].Path, "CJK path survives");
            Assert.Equal(99L, back.Programs[0].Bytes, "program size");
            Assert.True(back.Admin == null, "administrator details are not saved in the report");
        }
    }
}
