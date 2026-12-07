// Storage inventory: physical disks and volumes, installed programs, Store apps, Steam/Epic games and Windows'
// own space settings. Everything here only reads. Parsing helpers are static and pure so they can be unit-tested
// against fixtures.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KPSH.Storage
{
    public class PhysicalDiskInfo
    {
        public string DeviceId, Model, MediaType, BusType, Health;
        public long Size;
        public List<PartitionInfo> Partitions = new List<PartitionInfo>();
        // from the administrator step (MSFT_StorageReliabilityCounter); -1 = unknown
        public int Wear = -1, Temperature = -1;
        public long PowerOnHours = -1, ReadErrors = -1;
    }

    public class PartitionInfo
    {
        public int DiskNumber, Number;
        public string Letter = "", Kind = "", FileSystem = "", Label = "";
        public long Size, Free = -1;
        public bool IsSystem, IsBoot;
    }

    public class ProgramInfo
    {
        public string Name, Publisher, Version, Location, LocationSource, Source, InstallDate;
        public long RegistrySizeKb, Bytes = -1;
        public List<string> Exes = new List<string>();
        public DateTime LastRun = DateTime.MinValue;    // from Prefetch (administrator step)
    }

    public class StoreApp { public string Name, FullName, Version, Location; public long Bytes = -1; }

    public class GameInfo
    {
        public string Store, Id, Name, Library, Folder;
        public long Bytes;
        public DateTime LastPlayed = DateTime.MinValue;
    }

    public class SpaceSettings
    {
        public string SystemDrive = "C:";
        public bool PagefileAutomatic;
        public List<string> PagingFiles = new List<string>();     // registry PagingFiles lines, e.g. "C:\pagefile.sys 0 0"
        public List<string> PagefileUsage = new List<string>();   // "C:\pagefile.sys: 4096 MB allocated, 512 MB in use"
        public long HiberfilBytes = -1, PagefileBytes = -1, SwapfileBytes = -1, MemoryDumpBytes = -1;
        public int HibernateEnabled = -1, HiberFileType = -1, FastStartup = -1;
        public string PowercfgA = "";
        public Dictionary<string, string> ShellFolders = new Dictionary<string, string>();
        public List<string> OneDriveFolders = new List<string>();
    }

    /// <summary>Facts that need administrator rights; read from data\storage-admin.json written by scripts\storage-admin-details.ps1.</summary>
    public class AdminDetails
    {
        public DateTime CollectedAt;
        public Dictionary<string, DateTime> Prefetch = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);  // EXE name -> last run
        public string ShadowStorage = "", ComponentStore = "", ReservedStorage = "";
        /// <summary>Sizes of rule folders a normal user cannot read (the app lists them in data\storage-admin-paths.txt).</summary>
        public Dictionary<string, long> FolderSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Folders in Program Files\WindowsApps with their sizes, and every package Windows has registered or provisioned.</summary>
        public List<Classifier.AppFolder> WindowsApps = new List<Classifier.AppFolder>();
        public List<string> Registered = new List<string>();
    }

    public static class Inventory
    {
        // ---------- disks ----------
        static string MediaName(int m) { return m == 3 ? "HDD" : m == 4 ? "SSD" : m == 5 ? "SCM" : "Unknown"; }

        static string BusName(int b)
        {
            switch (b)
            {
                case 1: return "SCSI"; case 3: return "ATA"; case 7: return "USB"; case 8: return "RAID"; case 10: return "SAS";
                case 11: return "SATA"; case 12: return "SD"; case 13: return "MMC"; case 15: return "File-backed"; case 16: return "Storage Spaces";
                case 17: return "NVMe"; default: return "Other (" + b + ")";
            }
        }

        static string HealthName(int h) { return h == 0 ? "Healthy" : h == 1 ? "Warning" : h == 2 ? "Unhealthy" : "Unknown"; }

        static string PartitionKind(string gpt, int mbr)
        {
            gpt = (gpt ?? "").Trim('{', '}').ToLowerInvariant();
            if (gpt == "c12a7328-f81f-11d2-ba4b-00a0c93ec93b") return "EFI system";
            if (gpt == "e3c9e316-0b5c-4db8-817d-f92df00215ae") return "Reserved (MSR)";
            if (gpt == "de94bba4-06d1-4d40-a16a-bfd50179d6ac") return "Recovery";
            if (gpt == "ebd0a0a2-b9e5-4433-87c0-68b6b72699c7" || mbr == 7 || mbr == 12) return "Data";
            return gpt.Length > 0 ? "Other" : "Data";
        }

        public static List<PhysicalDiskInfo> Disks()
        {
            var disks = new List<PhysicalDiskInfo>();
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            try
            {
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, FriendlyName, Model, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject o in s.Get())
                        disks.Add(new PhysicalDiskInfo
                        {
                            DeviceId = Convert.ToString(o["DeviceId"]),
                            Model = (Convert.ToString(o["FriendlyName"]) ?? Convert.ToString(o["Model"]) ?? "").Trim(),
                            MediaType = MediaName(Convert.ToInt32(o["MediaType"] ?? 0)),
                            BusType = BusName(Convert.ToInt32(o["BusType"] ?? 0)),
                            Size = Convert.ToInt64(o["Size"] ?? 0L),
                            Health = HealthName(Convert.ToInt32(o["HealthStatus"] ?? 5))
                        });
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, PartitionNumber, DriveLetter, Size, GptType, MbrType, IsSystem, IsBoot FROM MSFT_Partition")))
                    foreach (ManagementObject o in s.Get())
                    {
                        var p = new PartitionInfo
                        {
                            DiskNumber = Convert.ToInt32(o["DiskNumber"]),
                            Number = Convert.ToInt32(o["PartitionNumber"]),
                            Size = Convert.ToInt64(o["Size"] ?? 0L),
                            IsSystem = Convert.ToBoolean(o["IsSystem"] ?? false),
                            IsBoot = Convert.ToBoolean(o["IsBoot"] ?? false),
                            Kind = PartitionKind(Convert.ToString(o["GptType"]), Convert.ToInt32(o["MbrType"] ?? 0))
                        };
                        int letter = Convert.ToInt32(o["DriveLetter"] ?? 0);
                        if (letter >= 'A' && letter <= 'Z') p.Letter = ((char)letter) + ":";
                        FillVolume(p);
                        var disk = disks.FirstOrDefault(d => d.DeviceId == p.DiskNumber.ToString());
                        if (disk == null) { disk = new PhysicalDiskInfo { DeviceId = p.DiskNumber.ToString(), Model = "Disk " + p.DiskNumber, MediaType = "Unknown", BusType = "Unknown", Health = "Unknown" }; disks.Add(disk); }
                        disk.Partitions.Add(p);
                    }
            }
            catch (Exception ex) { Log.Error("storage", "disk inventory", ex); }
            foreach (var d in disks) d.Partitions.Sort((a, b) => a.Number.CompareTo(b.Number));
            disks.Sort((a, b) => string.CompareOrdinal(a.DeviceId, b.DeviceId));
            return disks;
        }

        static void FillVolume(PartitionInfo p)
        {
            if (p.Letter.Length == 0) return;
            try
            {
                var di = new DriveInfo(p.Letter);
                if (!di.IsReady) return;
                p.Free = di.AvailableFreeSpace; p.FileSystem = di.DriveFormat; p.Label = di.VolumeLabel;
            }
            catch { }
        }

        // ---------- installed programs ----------
        public static List<ProgramInfo> Programs()
        {
            var list = new List<ProgramInfo>();
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM", list);
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM 32-bit", list);
            Read(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "HKCU", list);
            // the same program can be registered twice (32/64-bit, per user): keep one per name + location
            return list.GroupBy(p => (p.Name + "|" + p.Location).ToLowerInvariant()).Select(g => g.First()).OrderBy(p => p.Name).ToList();
        }

        static void Read(RegistryHive hive, RegistryView view, string path, string source, List<ProgramInfo> list)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var k = root.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (var sub in k.GetSubKeyNames())
                        using (var e = k.OpenSubKey(sub))
                        {
                            if (e == null) continue;
                            string name = Convert.ToString(e.GetValue("DisplayName"));
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            if (Convert.ToInt32(e.GetValue("SystemComponent") ?? 0) == 1) continue;
                            if (e.GetValue("ParentKeyName") != null) continue;   // updates and patches
                            var p = new ProgramInfo
                            {
                                Name = name.Trim(), Source = source,
                                Publisher = Convert.ToString(e.GetValue("Publisher")),
                                Version = Convert.ToString(e.GetValue("DisplayVersion")),
                                InstallDate = Convert.ToString(e.GetValue("InstallDate")),
                                RegistrySizeKb = Convert.ToInt64(e.GetValue("EstimatedSize") ?? 0)
                            };
                            string src;
                            p.Location = ResolveLocation(Convert.ToString(e.GetValue("InstallLocation")), Convert.ToString(e.GetValue("DisplayIcon")),
                                                         Convert.ToString(e.GetValue("UninstallString")), out src);
                            p.LocationSource = src;
                            list.Add(p);
                        }
                }
            }
            catch (Exception ex) { Log.Error("storage", "programs " + source, ex); }
        }

        /// <summary>Install folder: InstallLocation, else the folder of DisplayIcon, else of the uninstaller - unless that is a shared Windows/installer folder.</summary>
        public static string ResolveLocation(string installLocation, string displayIcon, string uninstallString, out string source)
        {
            source = "";
            string loc = CleanPath(installLocation);
            if (loc.Length > 0 && !Shared(loc)) { source = "InstallLocation"; return loc.TrimEnd('\\'); }
            string icon = ExePath(displayIcon);
            if (icon.Length > 0) { string d = Path.GetDirectoryName(icon) ?? ""; if (d.Length > 0 && !Shared(d)) { source = "DisplayIcon"; return d; } }
            string un = ExePath(uninstallString);
            if (un.Length > 0) { string d = Path.GetDirectoryName(un) ?? ""; if (d.Length > 0 && !Shared(d)) { source = "UninstallString"; return d; } }
            return "";
        }

        static string CleanPath(string s)
        {
            s = Environment.ExpandEnvironmentVariables((s ?? "").Trim().Trim('"'));
            return s.Length >= 3 && s[1] == ':' ? s : "";
        }

        /// <summary>The executable path inside a DisplayIcon / UninstallString value ("C:\x\a.exe",0 or "C:\x\un.exe" /S or MsiExec.exe /X{...}).</summary>
        public static string ExePath(string value)
        {
            string v = Environment.ExpandEnvironmentVariables((value ?? "").Trim());
            if (v.Length == 0) return "";
            string path;
            if (v.StartsWith("\"")) { int end = v.IndexOf('"', 1); path = end > 1 ? v.Substring(1, end - 1) : v.Trim('"'); }
            else
            {
                var m = Regex.Match(v, @"^(.+?\.(exe|ico|dll))", RegexOptions.IgnoreCase);
                path = m.Success ? m.Groups[1].Value : v.Split(',')[0];
            }
            path = path.Split(',')[0].Trim();
            if (path.Length < 3 || path[1] != ':') return "";
            return path;
        }

        static readonly string[] SharedDirs = {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Package Cache"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) };

        static bool Shared(string dir)
        {
            dir = dir.TrimEnd('\\');
            if (dir.Length <= 3) return true;   // a drive root
            foreach (var s in SharedDirs)
            {
                if (string.IsNullOrEmpty(s)) continue;
                if (dir.Equals(s, StringComparison.OrdinalIgnoreCase)) return true;
                if (s.EndsWith("Windows", StringComparison.OrdinalIgnoreCase) && dir.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                if (dir.StartsWith(s + "\\Installer", StringComparison.OrdinalIgnoreCase) || dir.IndexOf("\\Package Cache\\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>Executables in a program folder (top two levels), for matching against Prefetch.</summary>
        public static List<string> FindExes(string folder)
        {
            var r = new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return r;
                r.AddRange(Directory.GetFiles(folder, "*.exe").Select(Path.GetFileName));
                foreach (var d in Directory.GetDirectories(folder))
                    try { r.AddRange(Directory.GetFiles(d, "*.exe").Select(Path.GetFileName)); } catch { }
            }
            catch { }
            return r.Where(x => !Regex.IsMatch(x, @"(?i)^(unins\d*|uninstall|setup|update|updater|crashpad_handler|crashreporter)\.exe$")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>"CHROME.EXE-1A2B3C4D.pf" -> "CHROME.EXE"; null if not a Prefetch name.</summary>
        public static string PrefetchExe(string fileName)
        {
            var m = Regex.Match(fileName ?? "", @"^(.+\.EXE)-[0-9A-F]{8}\.pf$", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        public static void ApplyPrefetch(List<ProgramInfo> programs, AdminDetails admin)
        {
            if (admin == null || admin.Prefetch.Count == 0) return;
            foreach (var p in programs)
                foreach (var exe in p.Exes)
                {
                    DateTime t;
                    if (admin.Prefetch.TryGetValue(exe.ToUpperInvariant(), out t) && t > p.LastRun) p.LastRun = t;
                }
        }

        // ---------- Store apps ----------
        public static List<StoreApp> StoreApps()
        {
            var list = new List<StoreApp>();
            string json = RunPowerShell("Get-AppxPackage | Where-Object { -not $_.IsFramework -and $_.SignatureKind -ne 'System' } | " +
                                        "Select-Object Name, PackageFullName, Version, InstallLocation | ConvertTo-Json -Compress", 60000);
            foreach (var o in JsonList(json))
                list.Add(new StoreApp { Name = Str(o, "Name"), FullName = Str(o, "PackageFullName"), Version = Str(o, "Version"), Location = Str(o, "InstallLocation") });
            return list.OrderBy(a => a.Name).ToList();
        }

        // ---------- games ----------
        public static List<GameInfo> SteamGames()
        {
            var games = new List<GameInfo>();
            string steam = null;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    if (k != null) steam = Convert.ToString(k.GetValue("SteamPath"));
            }
            catch { }
            if (string.IsNullOrEmpty(steam)) return games;
            steam = steam.Replace('/', '\\');
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            var libs = new List<string> { steam };
            try { if (File.Exists(vdf)) libs.AddRange(SteamLibraries(File.ReadAllText(vdf, Encoding.UTF8))); } catch { }
            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var g = SteamManifest(File.ReadAllText(acf, Encoding.UTF8));
                        if (g == null) continue;
                        g.Library = lib; g.Folder = Path.Combine(apps, "common", g.Folder ?? "");
                        games.Add(g);
                    }
                    catch { }
                }
            }
            return games;
        }

        /// <summary>Library paths from libraryfolders.vdf (both the old "1" "D:\\Lib" form and the newer "path" form).</summary>
        public static List<string> SteamLibraries(string vdf)
        {
            var r = new List<string>();
            foreach (Match m in Regex.Matches(vdf ?? "", "\"(?:path|\\d+)\"\\s+\"([A-Za-z]:[^\"]*)\""))
                r.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            return r;
        }

        public static GameInfo SteamManifest(string acf)
        {
            Func<string, string> val = key =>
            {
                var m = Regex.Match(acf ?? "", "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
                return m.Success ? m.Groups[1].Value : null;
            };
            string id = val("appid");
            if (id == null) return null;
            long size, played;
            long.TryParse(val("SizeOnDisk"), out size);
            long.TryParse(val("LastPlayed"), out played);
            return new GameInfo
            {
                Store = "Steam", Id = id, Name = val("name") ?? ("App " + id), Folder = val("installdir"), Bytes = size,
                LastPlayed = played > 0 ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(played).ToLocalTime() : DateTime.MinValue
            };
        }

        public static List<GameInfo> EpicGames()
        {
            var games = new List<GameInfo>();
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            try
            {
                if (!Directory.Exists(dir)) return games;
                foreach (var f in Directory.GetFiles(dir, "*.item"))
                    try { var g = EpicManifest(File.ReadAllText(f, Encoding.UTF8)); if (g != null) games.Add(g); } catch { }
            }
            catch { }
            return games;
        }

        public static GameInfo EpicManifest(string json)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            if (o == null) return null;
            string loc = Str(o, "InstallLocation");
            return new GameInfo
            {
                Store = "Epic", Id = Str(o, "AppName"), Name = Str(o, "DisplayName"), Folder = loc,
                Library = loc.Length > 0 ? Path.GetDirectoryName(loc.TrimEnd('\\', '/')) : "",
                Bytes = Convert.ToInt64(o.ContainsKey("InstallSize") ? o["InstallSize"] : 0)
            };
        }

        // ---------- Windows space settings ----------
        public static SpaceSettings Space()
        {
            var s = new SpaceSettings();
            string sys = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
            s.SystemDrive = sys;
            s.HiberfilBytes = Walker.FileSize(sys + "\\hiberfil.sys");
            s.PagefileBytes = Walker.FileSize(sys + "\\pagefile.sys");
            s.SwapfileBytes = Walker.FileSize(sys + "\\swapfile.sys");
            s.MemoryDumpBytes = Walker.FileSize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "MEMORY.DMP"));
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                {
                    var v = k == null ? null : k.GetValue("PagingFiles") as string[];
                    if (v != null) s.PagingFiles.AddRange(v.Where(x => x.Trim().Length > 0));
                }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                    if (k != null) { s.HibernateEnabled = Convert.ToInt32(k.GetValue("HibernateEnabled") ?? -1); s.HiberFileType = Convert.ToInt32(k.GetValue("HiberFileType") ?? -1); }
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power"))
                    if (k != null) s.FastStartup = Convert.ToInt32(k.GetValue("HiberbootEnabled") ?? -1);
            }
            catch (Exception ex) { Log.Error("storage", "space registry", ex); }
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem"))
                    foreach (ManagementObject o in q.Get()) s.PagefileAutomatic = Convert.ToBoolean(o["AutomaticManagedPagefile"] ?? false);
                using (var q = new ManagementObjectSearcher("SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage"))
                    foreach (ManagementObject o in q.Get())
                        s.PagefileUsage.Add(Convert.ToString(o["Name"]) + ": " + o["AllocatedBaseSize"] + " MB allocated, " + o["CurrentUsage"] + " MB in use, peak " + o["PeakUsage"] + " MB");
            }
            catch (Exception ex) { Log.Error("storage", "page file", ex); }
            s.PowercfgA = Run("powercfg.exe", "/a", 15000);
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                    if (k != null)
                        foreach (var pair in new[] { new[] { "Desktop", "Desktop" }, new[] { "Personal", "Documents" }, new[] { "{374DE290-123F-4565-9164-39C4925E467B}", "Downloads" },
                                                     new[] { "My Pictures", "Pictures" }, new[] { "My Music", "Music" }, new[] { "My Video", "Videos" } })
                        {
                            var v = k.GetValue(pair[0], null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                            if (v != null) s.ShellFolders[pair[1]] = Environment.ExpandEnvironmentVariables(v);
                        }
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts"))
                    if (k != null)
                        foreach (var a in k.GetSubKeyNames())
                            using (var ak = k.OpenSubKey(a))
                            {
                                var f = ak == null ? null : ak.GetValue("UserFolder") as string;
                                if (!string.IsNullOrEmpty(f)) s.OneDriveFolders.Add(f);
                            }
            }
            catch (Exception ex) { Log.Error("storage", "shell folders", ex); }
            return s;
        }

        // ---------- administrator details ----------
        public static string AdminFile { get { return Path.Combine(Paths.DataDir, "storage-admin.json"); } }

        public static AdminDetails LoadAdmin(List<PhysicalDiskInfo> disks)
        {
            if (!File.Exists(AdminFile)) return null;
            try { return ParseAdmin(File.ReadAllText(AdminFile, Encoding.UTF8), disks); }
            catch (Exception ex) { Log.Error("storage", "read admin details", ex); return null; }
        }

        /// <summary>Reads the JSON written by scripts\storage-admin-details.ps1 and puts reliability counters on the matching disks.</summary>
        public static AdminDetails ParseAdmin(string json, List<PhysicalDiskInfo> disks)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            if (o == null) return null;
            var a = new AdminDetails();
            DateTime t;
            if (DateTime.TryParse(Str(o, "CollectedAt"), out t)) a.CollectedAt = t;
            a.ShadowStorage = Str(o, "ShadowStorage"); a.ComponentStore = Str(o, "ComponentStore"); a.ReservedStorage = Str(o, "ReservedStorage");
            foreach (var p in JsonList(o.ContainsKey("Prefetch") ? o["Prefetch"] : null))
            {
                string exe = PrefetchExe(Str(p, "Name"));
                if (exe != null && DateTime.TryParse(Str(p, "LastWrite"), out t))
                {
                    DateTime old;
                    if (!a.Prefetch.TryGetValue(exe, out old) || t > old) a.Prefetch[exe] = t;
                }
            }
            if (disks != null)
                foreach (var r in JsonList(o.ContainsKey("Reliability") ? o["Reliability"] : null))
                {
                    var d = disks.FirstOrDefault(x => x.DeviceId == Str(r, "DeviceId"));
                    if (d == null) continue;
                    d.Wear = Int(r, "Wear"); d.Temperature = Int(r, "Temperature");
                    d.PowerOnHours = Int(r, "PowerOnHours"); d.ReadErrors = Int(r, "ReadErrorsTotal");
                }
            foreach (var f in JsonList(o.ContainsKey("FolderSizes") ? o["FolderSizes"] : null))
            {
                long n; string path = Str(f, "Path");
                if (path.Length > 0 && long.TryParse(Str(f, "Bytes"), out n)) a.FolderSizes[path] = n;
            }
            foreach (var f in JsonList(o.ContainsKey("WindowsApps") ? o["WindowsApps"] : null))
            {
                long n; long.TryParse(Str(f, "Bytes"), out n);
                if (Str(f, "Name").Length > 0) a.WindowsApps.Add(new Classifier.AppFolder { Name = Str(f, "Name"), Bytes = n });
            }
            object reg;
            if (o.TryGetValue("Registered", out reg) && reg != null)
            {
                var arr = reg as object[];
                if (arr != null) foreach (var x in arr) { string n = Convert.ToString(x); if (n.Length > 0) a.Registered.Add(n); }
                else if (Convert.ToString(reg).Length > 0) a.Registered.Add(Convert.ToString(reg));
            }
            return a;
        }

        // ---------- helpers ----------
        static string Str(Dictionary<string, object> o, string k)
        {
            object v; return o != null && o.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : "";
        }

        static int Int(Dictionary<string, object> o, string k)
        {
            object v; int n;
            return o != null && o.TryGetValue(k, out v) && v != null && int.TryParse(Convert.ToString(v), out n) ? n : -1;
        }

        /// <summary>PowerShell's ConvertTo-Json gives an object for one item and an array for several: always returns a list.</summary>
        public static List<Dictionary<string, object>> JsonList(object parsedOrText)
        {
            object v = parsedOrText is string ? Json.Parse((string)parsedOrText) : parsedOrText;
            var r = new List<Dictionary<string, object>>();
            var one = v as Dictionary<string, object>;
            if (one != null) { r.Add(one); return r; }
            var many = v as System.Collections.IEnumerable;
            if (many != null) foreach (var x in many) { var d = x as Dictionary<string, object>; if (d != null) r.Add(d); }
            return r;
        }

        public static string RunPowerShell(string command, int timeoutMs)
        {
            return Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; " + command.Replace("\"", "\\\"") + "\"", timeoutMs);
        }

        public static string Run(string exe, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                if (exe.StartsWith("powershell", StringComparison.OrdinalIgnoreCase)) psi.StandardOutputEncoding = Encoding.UTF8;
                using (var p = Process.Start(psi))
                {
                    var task = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return ""; }
                    return task.Result;
                }
            }
            catch (Exception ex) { Log.Error("storage", exe, ex); return ""; }
        }
    }

    /// <summary>JSON via .NET Framework's own serializer (no packages).</summary>
    public static class Json
    {
        static System.Web.Script.Serialization.JavaScriptSerializer New()
        {
            return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        }

        public static object Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return New().DeserializeObject(json.Trim().TrimStart('\uFEFF')); } catch { return null; }
        }

        public static string Write(object o) { return New().Serialize(o); }

        public static T Read<T>(string json) { return New().Deserialize<T>(json.TrimStart('\uFEFF')); }
    }
}
