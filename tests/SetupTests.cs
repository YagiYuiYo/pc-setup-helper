// Installer: everything happens in a temporary folder and a test registry key; the real Desktop, Start menu and startup entry are not touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using KPSH.Setup;
using Microsoft.Win32;

namespace KPSH.Tests
{
    public static class SetupTests
    {
        const string Key = @"Software\PCSetupHelper-tests";

        static SetupEngine Engine(TempDir t)
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            Directory.CreateDirectory(t.Sub("Desktop"));
            return new SetupEngine { DesktopDir = t.Sub("Desktop"), ProgramsDir = t.Sub("Menu"), RunKey = Key + @"\Run", UninstallKey = Key + @"\Uninstall" };
        }

        static Dictionary<string, byte[]> Payload(params string[] files)
        {
            return files.ToDictionary(f => f, f => Encoding.UTF8.GetBytes("new " + f));
        }

        static string RunEntry() { using (var k = Registry.CurrentUser.OpenSubKey(Key + @"\Run")) return k == null ? null : k.GetValue("PCSetupHelper") as string; }

        static void Put(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text); }

        public static void TestInstallUpdateUninstall()
        {
            using (var t = new TempDir())
            try
            {
                var e = Engine(t);
                string app = t.Sub("\u5e94\u7528\\PC Setup Helper"), exe = Path.Combine(app, SetupEngine.ExeName);   // a Chinese parent folder
                string setup = t.Sub("setup.exe"); File.WriteAllText(setup, "setup");
                string desk = t.Sub(@"Desktop\PC Setup Helper.lnk"), menu = t.Sub(@"Menu\PC Setup Helper.lnk");

                // first install: both shortcuts, no start with Windows
                var first = e.InitialOptions();
                Assert.True(first.Desktop && first.StartMenu && !first.StartWithWindows, "boxes on a first install: both shortcuts on, start-up off");
                e.Install(new SetupOptions { Folder = app }, Payload(SetupEngine.ExeName, @"rules\r.json", @"scripts\old.ps1"), setup);
                Assert.True(File.Exists(exe) && File.Exists(Path.Combine(app, @"rules\r.json")) && File.Exists(Path.Combine(app, SetupEngine.UninstallName)), "files written");
                Assert.Equal(exe, Shortcut.Target(desk), "desktop shortcut target");
                Assert.Equal(exe, Shortcut.Target(menu), "Start menu shortcut target");
                Assert.Equal<string>(null, RunEntry(), "no startup entry unless ticked");
                Assert.Equal(app, e.InstalledFolder(), "listed as installed");

                // update: settings, logs and the input-method backup stay; a dropped file goes; boxes are followed both ways
                Put(Path.Combine(app, @"data\settings.ini"), "mine"); Put(Path.Combine(app, @"logs\app.log"), "log"); Put(Path.Combine(app, @"scripts\input-methods-backup.json"), "backup");
                File.WriteAllText(exe, "old version");
                e.Install(new SetupOptions { Folder = app, Desktop = false, StartMenu = true, StartWithWindows = true }, Payload(SetupEngine.ExeName, @"rules\r.json", @"scripts\new.ps1"), setup);
                Assert.Equal("new " + SetupEngine.ExeName, File.ReadAllText(exe), "program replaced");
                Assert.Equal("mine", File.ReadAllText(Path.Combine(app, @"data\settings.ini")), "settings kept");
                Assert.True(File.Exists(Path.Combine(app, @"scripts\new.ps1")) && !File.Exists(Path.Combine(app, @"scripts\old.ps1")), "a file the new version dropped is removed");
                Assert.True(!File.Exists(desk) && File.Exists(menu), "unticked shortcut removed, ticked one kept");
                Assert.Equal("\"" + exe + "\" /tray", RunEntry(), "startup entry");
                Assert.True(!Directory.GetFiles(app, "*.new", SearchOption.AllDirectories).Any(), "no staging files left");
                var now = e.InitialOptions();
                Assert.True(!now.Desktop && now.StartMenu && now.StartWithWindows && now.Folder == app, "next update starts with the current choices");

                // a running (locked) app is not half replaced
                using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool threw = false; try { e.Install(now, Payload(SetupEngine.ExeName, @"rules\r2.json"), setup); } catch (IOException) { threw = true; }
                    Assert.True(threw && !File.Exists(Path.Combine(app, @"rules\r2.json")) && File.Exists(Path.Combine(app, @"scripts\new.ps1")), "locked app: nothing changed");
                }

                // uninstall, keeping settings: only what the installer wrote goes; a stranger's shortcut with our name stays
                Shortcut.Write(desk, setup, "someone else's");
                Put(Path.Combine(app, "my notes.txt"), "keep me");
                Assert.Equal(0, e.Uninstall(app, false).Count, "everything removed");
                Assert.True(!File.Exists(exe) && !File.Exists(menu) && RunEntry() == null && e.InstalledFolder() == null, "app, shortcut, startup entry and listing gone");
                Assert.True(File.Exists(desk), "a shortcut to something else is not ours to delete");
                Assert.True(File.Exists(Path.Combine(app, @"data\settings.ini")) && File.Exists(Path.Combine(app, @"logs\app.log")) && File.Exists(Path.Combine(app, @"scripts\input-methods-backup.json")), "settings, logs and backup kept");
                Assert.True(File.Exists(Path.Combine(app, "my notes.txt")), "files the installer did not write are kept");

                // install again over the kept settings, then uninstall with the box ticked
                File.Delete(Path.Combine(app, "my notes.txt"));
                Assert.Equal<string>(null, SetupEngine.FolderProblem(app), "a folder with only kept settings can be used again");
                e.Install(new SetupOptions { Folder = app }, Payload(SetupEngine.ExeName), setup);
                Assert.Equal("mine", File.ReadAllText(Path.Combine(app, @"data\settings.ini")), "kept settings picked up");
                Assert.Equal(0, e.Uninstall(app, true).Count, "everything removed");
                Assert.True(!Directory.Exists(app) && Directory.Exists(Path.GetDirectoryName(app)), "the app's folder is gone, its parent is not");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(Key, false); }
        }

        public static void TestFirstInstallWritesTheChoices()
        {
            using (var t = new TempDir())
            try
            {
                var e = Engine(t); string app = t.Sub("app"), setup = t.Sub("setup.exe"), ini = Path.Combine(app, @"data\settings.ini"); File.WriteAllText(setup, "setup");
                var picks = new Dictionary<string, bool> { { "devices", true }, { "sogouguard", false } };
                Assert.True(SetupEngine.IsFirstInstall(app), "asks on a first install");
                e.Install(new SetupOptions { Folder = app, Features = picks }, Payload(SetupEngine.ExeName), setup);
                Assert.Equal("app.defaults=2|devices.enabled=1|sogouguard.enabled=0", string.Join("|", File.ReadAllLines(ini)), "choices saved");
                Assert.True(!SetupEngine.IsFirstInstall(app), "an update does not ask again");
                File.WriteAllText(ini, "mine");
                e.Install(new SetupOptions { Folder = app, Features = picks }, Payload(SetupEngine.ExeName), setup);
                Assert.Equal("mine", File.ReadAllText(ini), "existing settings are never replaced");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(Key, false); }
        }

        public static void TestFolderChecks()
        {
            using (var t = new TempDir())
            {
                foreach (var bad in new[] { "", "app", @"\\server\share\app", @"C:\", @"C:app" }) Assert.True(SetupEngine.FolderProblem(bad) != null, "refused: " + bad);
                Put(t.Sub(@"other\file.txt"), "x");
                Assert.True(SetupEngine.FolderProblem(t.Sub("other")).Contains("other files"), "a folder with someone's files");
                Put(t.Sub(@"dev\build.bat"), ""); Directory.CreateDirectory(t.Sub(@"dev\src"));
                Assert.True(SetupEngine.FolderProblem(t.Sub("dev")).Contains("source code"), "the development copy");
                bool admin; using (var me = System.Security.Principal.WindowsIdentity.GetCurrent()) admin = new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                if (!admin)   // GitHub's build machines run as administrator, where nothing is refused
                    Assert.True(SetupEngine.FolderProblem(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PC Setup Helper")).Contains("administrator"), "a folder that needs administrator rights");
                Assert.Equal<string>(null, SetupEngine.FolderProblem(t.Sub(@"a\b")), "a new folder is fine");
                Assert.True(!Directory.Exists(t.Sub("a")), "checking a folder leaves nothing behind");
            }
        }

        public static void TestUninstallRefusesPathsOutside()
        {
            using (var t = new TempDir())
            try
            {
                var e = Engine(t);
                Put(t.Sub("precious.txt"), "x"); Put(t.Sub(@"app\installed.txt"), "..\\precious.txt\r\n");
                bool threw = false; try { e.Uninstall(t.Sub("app"), true); } catch (InvalidOperationException) { threw = true; }
                Assert.True(threw && File.Exists(t.Sub("precious.txt")), "a tampered list cannot delete outside the folder");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(Key, false); }
        }

        public static void TestStartupEntryStaysWithTheInstalledCopy()
        {
            using (var t = new TempDir())
            {
                string installed = t.Sub("installed.exe"); File.WriteAllText(installed, "");
                string entry = "\"" + installed + "\" /tray";
                Assert.True(!Startup.ShouldRepoint(entry, t.Sub("copy.exe"), false), "another copy that exists keeps the entry");
                Assert.True(!Startup.ShouldRepoint("\"" + t.Sub("gone.exe") + "\" /tray", t.Sub("copy.exe"), true), "the development copy never takes it");
                Assert.True(Startup.ShouldRepoint("\"" + t.Sub("gone.exe") + "\" /tray", t.Sub("copy.exe"), false), "a moved installed copy does");
            }
        }

        /// <summary>The installer must carry every script and rule file the app reads, and nothing personal.</summary>
        public static void TestInstallerCarriesEveryFile()
        {
            string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Runner.Fixtures), ".."));
            string bat = File.ReadAllText(Path.Combine(root, "build.bat"));
            foreach (var f in Directory.GetFiles(Path.Combine(root, "scripts"), "*.ps1").Select(x => "scripts/" + Path.GetFileName(x)).Concat(Directory.GetFiles(Path.Combine(root, "rules")).Select(x => "rules/" + Path.GetFileName(x))))
                Assert.True(bat.Contains("payload/" + f), "build.bat packs " + f);
            foreach (var line in bat.Split('\n').Where(l => l.Contains("payload/")))
                Assert.True(!line.Contains("backup") && !line.Contains("data\\") && !line.Contains("logs\\"), "nothing personal is packed: " + line);
        }
    }
}
