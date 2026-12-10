// What the installer and uninstaller do, without any window: files, shortcuts, the "installed apps" entry, start with Windows.
// Everything is for the current user only, so no administrator permission is needed. The uninstaller only deletes files that
// the installer wrote (listed in installed.txt); settings and logs go only if the user ticks the box.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace KPSH.Setup
{
    public class SetupOptions
    {
        public string Folder = "";
        public bool Desktop = true, StartMenu = true, StartWithWindows;
        /// <summary>First install only: which parts start switched on (module id -> on). Null: not asked.</summary>
        public Dictionary<string, bool> Features;
    }

    public class SetupEngine
    {
        public const string ExeName = AppInfo.Name + ".exe", UninstallName = "Uninstall.exe", ListName = "installed.txt";
        const string RunName = "PCSetupHelper";

        // Where things go; the tests point these at a temporary folder and a test registry key.
        public string DesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public string ProgramsDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        public string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PCSetupHelper";

        string DesktopLink { get { return Path.Combine(DesktopDir, AppInfo.Name + ".lnk"); } }
        string MenuLink { get { return Path.Combine(ProgramsDir, AppInfo.Name + ".lnk"); } }

        // ---------- what is there now ----------

        /// <summary>The folder of the installed copy, or null.</summary>
        public string InstalledFolder()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                var f = k == null ? null : k.GetValue("InstallLocation") as string;
                return !string.IsNullOrEmpty(f) && IsOurs(f) ? f : null;
            }
        }

        public static bool IsOurs(string folder) { return File.Exists(Path.Combine(folder, ListName)) && File.Exists(Path.Combine(folder, ExeName)); }

        /// <summary>D:\PC Setup Helper when D: is a fixed drive, else the user's own Programs folder.</summary>
        public static string DefaultFolder()
        {
            try { var d = new DriveInfo("D"); if (d.IsReady && d.DriveType == DriveType.Fixed) return @"D:\" + AppInfo.Name; } catch { }
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), AppInfo.Name);
        }

        /// <summary>The tick boxes as they should start: the current choices on an update, else both shortcuts on.</summary>
        public SetupOptions InitialOptions()
        {
            var o = new SetupOptions();
            string old = InstalledFolder();
            o.Folder = old ?? DefaultFolder();
            if (old != null) { o.Desktop = PointsInto(DesktopLink, old); o.StartMenu = PointsInto(MenuLink, old); }
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) o.StartWithWindows = k != null && k.GetValue(RunName) != null;
            return o;
        }

        /// <summary>Why this folder cannot be used, or null when it can. Creates nothing that stays.</summary>
        public static string FolderProblem(string folder)
        {
            string full;
            try
            {
                if (!Path.IsPathRooted(folder) || folder.Length < 4 || folder[1] != ':' || folder[2] != '\\') return "Choose a folder on one of this PC's drives, for example " + DefaultFolder() + ".";
                full = Path.GetFullPath(folder).TrimEnd('\\');
                if (full.Length < 4) return "Choose a folder, not a whole drive.";
                if (!Directory.Exists(Path.GetPathRoot(full))) return "The drive " + Path.GetPathRoot(full) + " is not available.";
            }
            catch (Exception) { return "This is not a valid folder name."; }
            if (File.Exists(full)) return "There is already a file with this name.";
            if (File.Exists(Path.Combine(full, "build.bat")) && Directory.Exists(Path.Combine(full, "src"))) return "This folder holds the app's source code. Choose another folder.";
            if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any() && !IsOurs(full) && !IsLeftover(full))
                return "This folder already holds other files. Choose an empty or new folder.";
            // the app keeps its settings beside itself, so the user must be able to write here without administrator rights
            string made = null;
            try
            {
                string d = full; while (!Directory.Exists(d)) { made = d; d = Path.GetDirectoryName(d); }
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, "~write-test.tmp");
                File.WriteAllText(probe, ""); File.Delete(probe);
                return null;
            }
            catch (Exception) { return "You cannot write to this folder without administrator rights. The app keeps its settings there, so choose another folder."; }
            finally { if (made != null) try { RemoveEmpty(full, Path.GetDirectoryName(made)); } catch { } }
        }

        /// <summary>Only settings and logs that an earlier uninstall kept: installing here again picks them up.</summary>
        static bool IsLeftover(string folder)
        {
            return !Directory.GetFiles(folder).Any() && Directory.GetDirectories(folder).All(d => new[] { "data", "logs", "scripts" }.Contains(Path.GetFileName(d).ToLowerInvariant()))
                   && (File.Exists(Path.Combine(folder, @"data\settings.ini")) || Directory.Exists(Path.Combine(folder, "logs")));
        }

        static string SettingsFile(string folder) { return Path.Combine(folder, @"data\settings.ini"); }
        /// <summary>True when the app has not been used from this folder, so the user should choose what starts switched on.</summary>
        public static bool IsFirstInstall(string folder) { return !File.Exists(SettingsFile(folder)); }

        // ---------- install or update ----------

        /// <summary>payload: relative path -> contents. setupExe becomes the uninstaller. Settings and logs are never touched.</summary>
        public void Install(SetupOptions o, IDictionary<string, byte[]> payload, string setupExe)
        {
            string problem = FolderProblem(o.Folder);
            if (problem != null) throw new InvalidOperationException(problem);
            string folder = Path.GetFullPath(o.Folder).TrimEnd('\\'), oldFolder = InstalledFolder();
            var before = ReadList(folder);

            // write everything beside the old files first, then swap, so a full disk or a locked file does not leave half an app
            var staged = new List<string>();
            try
            {
                foreach (var f in payload)
                {
                    string to = Inside(folder, f.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    staged.Add(to + ".new"); File.WriteAllBytes(to + ".new", f.Value);
                }
                staged.Add(Path.Combine(folder, UninstallName + ".new"));
                File.Copy(setupExe, Path.Combine(folder, UninstallName + ".new"), true);
                string exe = Path.Combine(folder, ExeName);
                if (File.Exists(exe)) using (new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // throws while the app runs
                foreach (var n in staged)
                {
                    string to = n.Substring(0, n.Length - 4);
                    if (File.Exists(to)) File.Delete(to);
                    File.Move(n, to);
                }
            }
            finally { foreach (var n in staged) try { File.Delete(n); } catch { } }

            var list = payload.Keys.Concat(new[] { UninstallName, ListName }).ToList();
            foreach (var gone in before.Where(x => !list.Contains(x, StringComparer.OrdinalIgnoreCase))) try { File.Delete(Inside(folder, gone)); } catch { }
            File.WriteAllLines(Path.Combine(folder, ListName), list.ToArray(), Encoding.UTF8);

            if (o.Features != null && IsFirstInstall(folder))
            {
                Directory.CreateDirectory(Path.Combine(folder, "data"));
                File.WriteAllLines(SettingsFile(folder), new[] { "app.defaults=2" }.Concat(o.Features.Select(f => f.Key + ".enabled=" + (f.Value ? "1" : "0"))).ToArray(), Encoding.UTF8);
            }

            string target = Path.Combine(folder, ExeName);
            SetLink(DesktopLink, o.Desktop, target, oldFolder);
            SetLink(MenuLink, o.StartMenu, target, oldFolder);
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (o.StartWithWindows) k.SetValue(RunName, "\"" + target + "\" /tray");
                else k.DeleteValue(RunName, false);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppInfo.Name); k.SetValue("DisplayVersion", AppInfo.Version); k.SetValue("Publisher", AppInfo.Developer);
                k.SetValue("DisplayIcon", target); k.SetValue("InstallLocation", folder);
                k.SetValue("UninstallString", "\"" + Path.Combine(folder, UninstallName) + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(list.Select(x => Path.Combine(folder, x)).Where(File.Exists).Sum(x => new FileInfo(x).Length) / 1024), RegistryValueKind.DWord);
            }
        }

        // ---------- uninstall ----------

        /// <summary>Removes the app. Returns what could not be deleted.</summary>
        public List<string> Uninstall(string folder, bool deleteSettings)
        {
            folder = Path.GetFullPath(folder).TrimEnd('\\');
            if (!File.Exists(Path.Combine(folder, ListName))) throw new InvalidOperationException(AppInfo.Name + " is not installed in " + folder + ".");
            var left = new List<string>();
            foreach (var link in new[] { DesktopLink, MenuLink }) if (PointsInto(link, folder)) Delete(link, left);
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                var v = k == null ? null : k.GetValue(RunName) as string;
                if (v != null && v.StartsWith("\"" + folder + "\\", StringComparison.OrdinalIgnoreCase)) k.DeleteValue(RunName, false);
            }
            var files = ReadList(folder);
            foreach (var f in files.Where(x => !x.Equals(ListName, StringComparison.OrdinalIgnoreCase))) Delete(Inside(folder, f), left);
            if (deleteSettings)
            {
                Delete(Path.Combine(folder, @"scripts\input-methods-backup.json"), left);
                foreach (var d in new[] { "data", "logs" })
                {
                    string p = Path.Combine(folder, d);
                    if (!Directory.Exists(p)) continue;
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) { left.Add(p); continue; }   // a link: what it points at is not ours
                    try { Directory.Delete(p, true); } catch { left.Add(p); }
                }
            }
            if (left.Count > 0) return left;   // keep the list and the "installed apps" entry, so it can be tried again
            Delete(Path.Combine(folder, ListName), left);
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                if (k != null && folder.Equals(k.GetValue("InstallLocation") as string, StringComparison.OrdinalIgnoreCase)) Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            foreach (var d in files.Select(f => Path.GetDirectoryName(Inside(folder, f))).Concat(new[] { Path.Combine(folder, "scripts") }).Distinct().OrderByDescending(d => d.Length))
                if (d.Length > folder.Length) RemoveEmpty(d, folder);
            RemoveEmpty(folder, Path.GetDirectoryName(folder));
            return left;
        }

        // ---------- helpers ----------

        static void Delete(string file, List<string> left)
        {
            for (int i = 0; ; i++)
                try { if (File.Exists(file)) File.Delete(file); return; }
                catch { if (i >= 10) { left.Add(file); return; } System.Threading.Thread.Sleep(300); }   // just-closed programs unlock a moment later
        }

        /// <summary>Deletes folder and its parents while they are empty, up to (not including) stop.</summary>
        static void RemoveEmpty(string folder, string stop)
        {
            while (folder != null && !folder.Equals(stop, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                try { Directory.Delete(folder); } catch { return; }
                folder = Path.GetDirectoryName(folder);
            }
        }

        static List<string> ReadList(string folder)
        {
            string f = Path.Combine(folder, ListName);
            return File.Exists(f) ? File.ReadAllLines(f, Encoding.UTF8).Where(x => x.Trim().Length > 0).ToList() : new List<string>();
        }

        /// <summary>A path from the list, refused if it would leave the install folder.</summary>
        static string Inside(string folder, string relative)
        {
            string p = Path.GetFullPath(Path.Combine(folder, relative));
            if (!p.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Refused: outside the app's folder: " + relative);
            return p;
        }

        static void SetLink(string link, bool wanted, string target, string oldFolder)
        {
            if (wanted) { Directory.CreateDirectory(Path.GetDirectoryName(link)); Shortcut.Write(link, target, "Open " + AppInfo.Name); }
            else if (PointsInto(link, Path.GetDirectoryName(target)) || (oldFolder != null && PointsInto(link, oldFolder))) File.Delete(link);
        }

        static bool PointsInto(string link, string folder)
        {
            if (!File.Exists(link)) return false;
            try { return Shortcut.Target(link).StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }
    }

    /// <summary>.lnk files through the Windows shell (Unicode paths work, unlike WScript.Shell).</summary>
    public static class Shortcut
    {
        public static void Write(string link, string target, string description)
        {
            var l = (IShellLinkW)new ShellLink();
            l.SetPath(target); l.SetWorkingDirectory(Path.GetDirectoryName(target)); l.SetIconLocation(target, 0); l.SetDescription(description);
            ((IPersistFile)l).Save(link, true);
            Marshal.ReleaseComObject(l);
        }

        public static string Target(string link)
        {
            var l = (IShellLinkW)new ShellLink();
            ((IPersistFile)l).Load(link, 0);
            var sb = new StringBuilder(1024);
            l.GetPath(sb, sb.Capacity, IntPtr.Zero, 4);   // SLGP_RAWPATH
            Marshal.ReleaseComObject(l);
            return Environment.ExpandEnvironmentVariables(sb.ToString());
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            void GetIDList(out IntPtr idl);
            void SetIDList(IntPtr idl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int icon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
