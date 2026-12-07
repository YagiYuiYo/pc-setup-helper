// Runs a full storage scan (all fixed drives + inventory) and keeps the result in data\storage-scan.json.
// The result contains user paths and the program list, so it stays in data\ (gitignored) and is never sent anywhere.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace KPSH.Storage
{
    public class StorageReport
    {
        public DateTime ScannedAt;
        public long DurationMs;
        public List<PhysicalDiskInfo> Disks = new List<PhysicalDiskInfo>();
        public List<DriveScan> Drives = new List<DriveScan>();
        public Dictionary<string, long[]> DriveSpace = new Dictionary<string, long[]>();   // "C:" -> {size, free}
        public List<ProgramInfo> Programs = new List<ProgramInfo>();
        public List<StoreApp> StoreApps = new List<StoreApp>();
        public List<GameInfo> Games = new List<GameInfo>();
        public SpaceSettings Space = new SpaceSettings();
        [System.Web.Script.Serialization.ScriptIgnore] public AdminDetails Admin;

        public DriveScan Drive(string letter) { return Drives.FirstOrDefault(d => d.Root.StartsWith(letter, StringComparison.OrdinalIgnoreCase)); }

        public long Used(string letter)
        {
            long[] s; return DriveSpace.TryGetValue(letter, out s) ? s[0] - s[1] : -1;
        }
    }

    public static class Scanner
    {
        public static string ReportFile { get { return Path.Combine(Paths.DataDir, "storage-scan.json"); } }

        /// <summary>Scans every fixed drive and collects the inventory. Call on a worker thread with a large stack.</summary>
        public static StorageReport Run(ScanProgress p, Action<string> stage)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = new StorageReport { ScannedAt = DateTime.Now };
            stage("Reading disks and partitions");
            r.Disks = Inventory.Disks();
            stage("Reading Windows space settings");
            r.Space = Inventory.Space();
            string sys = r.Space.SystemDrive;

            foreach (var di in DriveInfo.GetDrives())
            {
                if (p.Cancel) break;
                try
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    string letter = di.Name.Substring(0, 2).ToUpperInvariant();
                    r.DriveSpace[letter] = new[] { di.TotalSize, di.AvailableFreeSpace };
                    stage("Scanning " + letter);
                    var w = new Walker(p) { MaxDepth = letter.Equals(sys, StringComparison.OrdinalIgnoreCase) ? 4 : 3 };
                    r.Drives.Add(w.Scan(letter + "\\"));
                }
                catch (Exception ex) { Log.Error("storage", "scan " + di.Name, ex); }
            }

            if (!p.Cancel)
            {
                stage("Reading installed programs");
                r.Programs = Inventory.Programs();
                foreach (var prog in r.Programs)
                {
                    if (p.Cancel) break;
                    if (prog.Location.Length == 0 || !Directory.Exists(prog.Location)) continue;
                    stage("Measuring " + prog.Name);
                    prog.Bytes = Walker.Measure(prog.Location, p)[0];
                    prog.Exes = Inventory.FindExes(prog.Location);
                }
            }
            if (!p.Cancel)
            {
                stage("Reading Store apps");
                r.StoreApps = Inventory.StoreApps();
                foreach (var a in r.StoreApps)
                {
                    if (p.Cancel) break;
                    if (!string.IsNullOrEmpty(a.Location) && Directory.Exists(a.Location)) a.Bytes = Walker.Measure(a.Location, p)[0];
                }
                stage("Reading Steam and Epic libraries");
                r.Games = Inventory.SteamGames().Concat(Inventory.EpicGames()).ToList();
            }
            r.DurationMs = sw.ElapsedMilliseconds;
            AttachAdmin(r);
            return r;
        }

        public static void AttachAdmin(StorageReport r)
        {
            r.Admin = Inventory.LoadAdmin(r.Disks);
            Inventory.ApplyPrefetch(r.Programs, r.Admin);
        }

        public static void Save(StorageReport r)
        {
            try { File.WriteAllText(ReportFile, Json.Write(r), new UTF8Encoding(false)); }
            catch (Exception ex) { Log.Error("storage", "save scan", ex); }
        }

        public static StorageReport Load()
        {
            try
            {
                if (!File.Exists(ReportFile)) return null;
                var r = Json.Read<StorageReport>(File.ReadAllText(ReportFile, Encoding.UTF8));
                // the serializer writes dates as UTC; show them in local time
                r.ScannedAt = r.ScannedAt.ToLocalTime();
                foreach (var g in r.Games) g.LastPlayed = g.LastPlayed.ToLocalTime();
                foreach (var d in r.Drives) { foreach (var f in d.FolderStats) f.LastWrite = f.LastWrite.ToLocalTime(); foreach (var f in d.BigFiles) f.LastWrite = f.LastWrite.ToLocalTime(); }
                AttachAdmin(r);
                return r;
            }
            catch (Exception ex) { Log.Error("storage", "load scan", ex); return null; }
        }
    }

    /// <summary>Groups file extensions into the types shown in "Space by type".</summary>
    public static class FileTypes
    {
        static readonly Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static readonly string[] Order = { "Video", "Images", "Audio", "Archives & disk images", "Installers", "Documents",
                                                  "CAD & design", "Code & projects", "Programs & libraries", "Game & app data", "Logs & dumps", "No extension", "Other" };

        static void Add(string type, string exts) { foreach (var e in exts.Split(' ')) map["." + e] = type; }

        static FileTypes()
        {
            Add("Video", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg m2ts vob 3gp");
            Add("Images", "jpg jpeg png gif bmp tif tiff heic heif webp raw cr2 cr3 nef arw dng psd svg ico");
            Add("Audio", "mp3 flac wav aac m4a ogg wma ape opus aiff");
            Add("Archives & disk images", "zip rar 7z tar gz tgz bz2 xz zst iso img vhd vhdx vmdk wim esd cab");
            Add("Installers", "msi msp msu msix msixbundle appx appxbundle");
            Add("Documents", "pdf doc docx xls xlsx ppt pptx txt md rtf epub odt ods odp csv one pst ost");
            Add("CAD & design", "sldprt sldasm slddrw step stp stl igs iges dwg dxf ai indd blend fbx obj 3mf");
            Add("Code & projects", "cs py js java c cpp h hpp json xml html css ipynb sln csproj go rs ts tsx r m mat");
            Add("Programs & libraries", "exe dll sys so jar pyd lib node mui ocx drv winmd asar conda whl ttf ttc otf apk onnx cat");
            Add("Game & app data", "pak bin dat db sqlite sqlite3 ldb vpk assets bundle unity3d bsa ba2 cache blob idx " +
                "rpf nefs cok pkg ucas utoc archive kspkg starpak dsf ress scs forge sb toc cas pck wem bnk xnet parc data frag dds tx");
            Add("Logs & dumps", "log etl dmp evtx hdmp mdmp trace");
        }

        public static string Of(string ext)
        {
            if (ext == "(none)") return "No extension";
            string t; return map.TryGetValue(ext ?? "", out t) ? t : "Other";
        }
    }

    public static class Fmt
    {
        public static string Bytes(long b)
        {
            if (b < 0) return "-";
            if (b >= 1L << 40) return (b / (double)(1L << 40)).ToString("0.00") + " TB";
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            if (b >= 1L << 10) return (b / (double)(1L << 10)).ToString("0") + " KB";
            return b + " B";
        }

        public static string Date(DateTime t) { return t < new DateTime(1980, 1, 2) ? "-" : t.ToString("yyyy-MM-dd"); }
    }
}
