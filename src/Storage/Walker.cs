// Read-only directory walker for the Storage page. Uses FindFirstFileExW directly (basic info level, large fetch,
// \\?\ prefix for long paths) and never opens a file, so cloud placeholders are not downloaded and timestamps are
// not touched. Mount points and symbolic links are recorded as links and not followed; cloud placeholder folders
// (OneDrive and other cloud-files providers) are entered; files whose data is not on this disk count as cloud bytes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace KPSH.Storage
{
    public enum EntryKind { File, CloudFile, Folder, Link }

    public class FolderStat
    {
        public string Path;
        public int Depth;
        public long Bytes;        // on this disk
        public long CloudBytes;   // in the cloud only (not on this disk)
        public long Files;
        public DateTime LastWrite;
    }

    public class FileStat { public string Path; public long Bytes; public DateTime LastWrite; }

    public class LinkStat { public string Path; public string Kind; }

    public class ExtStat { public string Ext; public long Bytes; public long Files; }

    public class DriveScan
    {
        public string Root;
        public long Bytes, CloudBytes, Files, Folders;
        public long DurationMs;
        public bool Cancelled;
        public DateTime LastWrite;   // newest last-write time of anything counted (a sign of when it was last used)
        public List<FolderStat> FolderStats = new List<FolderStat>();
        public List<FileStat> BigFiles = new List<FileStat>();
        public List<ExtStat> Extensions = new List<ExtStat>();
        public List<string> Denied = new List<string>();
        public List<LinkStat> Links = new List<LinkStat>();
    }

    /// <summary>Live progress, readable from the UI thread while a scan runs.</summary>
    public class ScanProgress
    {
        public long Files, Bytes;
        public volatile string Current = "";
        public volatile bool Cancel;
    }

    public class Walker
    {
        // ---- file attributes and reparse tags ----
        public const uint ATTR_DIRECTORY = 0x10, ATTR_REPARSE = 0x400, ATTR_OFFLINE = 0x1000,
                          ATTR_RECALL_ON_OPEN = 0x40000, ATTR_RECALL_ON_DATA_ACCESS = 0x400000;
        public const uint TAG_MOUNT_POINT = 0xA0000003, TAG_SYMLINK = 0xA000000C;

        /// <summary>True for the cloud-files reparse tags (0x9000001A and its 0x9000x01A variants).</summary>
        public static bool IsCloudTag(uint tag) { return (tag & 0xFFFF0FFF) == 0x9000001A; }

        /// <summary>How the walker treats one directory entry. Pure function, so it can be tested without real cloud files.</summary>
        public static EntryKind Classify(uint attrs, uint tag)
        {
            bool dir = (attrs & ATTR_DIRECTORY) != 0;
            bool reparse = (attrs & ATTR_REPARSE) != 0;
            if (dir)
            {
                if (!reparse || IsCloudTag(tag)) return EntryKind.Folder;
                return EntryKind.Link;   // mount point (junction), symbolic link, or any other folder reparse point
            }
            if (reparse && tag == TAG_SYMLINK) return EntryKind.Link;
            if ((attrs & (ATTR_RECALL_ON_DATA_ACCESS | ATTR_RECALL_ON_OPEN | ATTR_OFFLINE)) != 0) return EntryKind.CloudFile;
            return EntryKind.File;
        }

        public static string TagName(uint tag)
        {
            if (tag == TAG_MOUNT_POINT) return "junction / mount point";
            if (tag == TAG_SYMLINK) return "symbolic link";
            if (tag == 0x8000001B) return "app execution alias";
            if (tag == 0x80000018) return "container (WCI)";
            return "reparse point 0x" + tag.ToString("X8");
        }

        // ---- settings ----
        public int MaxDepth = 3;                       // folders deeper than this are added to their parent's total but not listed
        public long BigFileMin = 500L * 1024 * 1024;   // files at least this big are listed
        public int BigFileMax = 300;
        /// <summary>Optional: only files for which this returns true (name, last write) are counted. Used by cleanup rules.</summary>
        public Func<string, DateTime, bool> FileFilter;

        readonly ScanProgress progress;
        DriveScan result;
        Dictionary<string, ExtStat> exts;

        public Walker(ScanProgress progress) { this.progress = progress ?? new ScanProgress(); }

        /// <summary>Walks one folder tree (a drive root or any folder). Runs on the calling thread.</summary>
        public DriveScan Scan(string root)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            result = new DriveScan { Root = root };
            exts = new Dictionary<string, ExtStat>(StringComparer.OrdinalIgnoreCase);
            var top = Walk(Norm(root), 0);
            result.Bytes = top.Bytes; result.CloudBytes = top.CloudBytes; result.Files = top.Files; result.LastWrite = top.LastWrite;
            foreach (var e in exts.Values) result.Extensions.Add(e);
            result.Extensions.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            result.BigFiles.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            if (result.BigFiles.Count > BigFileMax) result.BigFiles.RemoveRange(BigFileMax, result.BigFiles.Count - BigFileMax);
            result.FolderStats.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            result.Cancelled = progress.Cancel;
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        /// <summary>Total on-disk and cloud bytes of one folder, without listing its subfolders.</summary>
        public static long[] Measure(string folder, ScanProgress p)
        {
            return Measure(folder, p, null);
        }

        /// <summary>As Measure, counting only the files that pass the filter. Returns {bytes, cloud bytes, files, links found, denied folders}.</summary>
        public static long[] Measure(string folder, ScanProgress p, Func<string, DateTime, bool> filter)
        {
            var r = MeasureScan(folder, p, filter);
            return new[] { r.Bytes, r.CloudBytes, r.Files, r.Links.Count, r.Denied.Count };
        }

        /// <summary>As Measure, returning the whole result (totals, newest last-write time, links, denied folders).</summary>
        public static DriveScan MeasureScan(string folder, ScanProgress p, Func<string, DateTime, bool> filter)
        {
            var w = new Walker(p) { MaxDepth = 0, BigFileMin = long.MaxValue, FileFilter = filter };
            return w.Scan(folder);
        }

        static string Norm(string p)
        {
            p = p.TrimEnd('\\');
            if (p.Length == 2 && p[1] == ':') return p + "\\";
            return p;
        }

        static string Long(string p)
        {
            if (p.StartsWith(@"\\?\")) return p;
            if (p.StartsWith(@"\\")) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }

        static string Join(string dir, string name) { return dir.EndsWith("\\") ? dir + name : dir + "\\" + name; }

        FolderStat Walk(string dir, int depth)
        {
            var stat = new FolderStat { Path = dir, Depth = depth };
            result.Folders++;
            WIN32_FIND_DATAW d;
            IntPtr h = FindFirstFileExW(Long(Join(dir, "*")), 1 /* FindExInfoBasic */, out d, 0, IntPtr.Zero, 2 /* LARGE_FETCH */);
            if (h == INVALID)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == 5) result.Denied.Add(dir);
                if (depth <= MaxDepth) result.FolderStats.Add(stat);
                return stat;
            }
            var subs = new List<string>();
            try
            {
                do
                {
                    if (progress.Cancel) break;
                    string name = d.cFileName;
                    if (name == "." || name == "..") continue;
                    string full = Join(dir, name);
                    DateTime lw = FileTime(d.ftLastWriteTime);
                    EntryKind kind = Classify(d.dwFileAttributes, d.dwReserved0);
                    if (FileFilter != null && (kind == EntryKind.File || kind == EntryKind.CloudFile) && !FileFilter(name, lw)) continue;
                    if (lw > stat.LastWrite) stat.LastWrite = lw;
                    switch (kind)
                    {
                        case EntryKind.Folder: subs.Add(full); break;
                        case EntryKind.Link: result.Links.Add(new LinkStat { Path = full, Kind = TagName(d.dwReserved0) }); break;
                        case EntryKind.CloudFile:
                            stat.CloudBytes += Size(d); stat.Files++; break;
                        default:
                            long size = Size(d);
                            stat.Bytes += size; stat.Files++;
                            AddExt(name, size);
                            if (size >= BigFileMin) result.BigFiles.Add(new FileStat { Path = full, Bytes = size, LastWrite = lw });
                            Interlocked.Increment(ref progress.Files);
                            Interlocked.Add(ref progress.Bytes, size);
                            break;
                    }
                } while (FindNextFileW(h, out d));
            }
            finally { FindClose(h); }

            if ((progress.Files & 1023) == 0) progress.Current = dir;
            foreach (var s in subs)
            {
                if (progress.Cancel) break;
                var c = Walk(s, depth + 1);
                stat.Bytes += c.Bytes; stat.CloudBytes += c.CloudBytes; stat.Files += c.Files;
                if (c.LastWrite > stat.LastWrite) stat.LastWrite = c.LastWrite;
            }
            if (depth <= MaxDepth) result.FolderStats.Add(stat);
            return stat;
        }

        void AddExt(string name, long size)
        {
            int dot = name.LastIndexOf('.');
            string ext = dot > 0 && dot < name.Length - 1 ? name.Substring(dot).ToLowerInvariant() : "(none)";
            if (ext.Length > 12) ext = "(other)";
            ExtStat e;
            if (!exts.TryGetValue(ext, out e)) { e = new ExtStat { Ext = ext }; exts[ext] = e; }
            e.Bytes += size; e.Files++;
        }

        static long Size(WIN32_FIND_DATAW d) { return ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow; }

        static DateTime FileTime(System.Runtime.InteropServices.ComTypes.FILETIME f)
        {
            long t = ((long)(uint)f.dwHighDateTime << 32) | (uint)f.dwLowDateTime;
            try { return t <= 0 ? DateTime.MinValue : DateTime.FromFileTime(t); } catch { return DateTime.MinValue; }
        }

        /// <summary>Size of a single file from its directory entry (works on locked files such as pagefile.sys). -1 if missing.</summary>
        public static long FileSize(string path)
        {
            WIN32_FIND_DATAW d;
            IntPtr h = FindFirstFileExW(Long(path), 1, out d, 0, IntPtr.Zero, 0);
            if (h == INVALID) return -1;
            FindClose(h);
            return Size(d);
        }

        /// <summary>How the walker would treat this path (folder, link, file, cloud file); null if it does not exist.</summary>
        public static EntryKind? KindOf(string path)
        {
            WIN32_FIND_DATAW d;
            IntPtr h = FindFirstFileExW(Long(path.TrimEnd('\\')), 1, out d, 0, IntPtr.Zero, 0);
            if (h == INVALID) return null;
            FindClose(h);
            return Classify(d.dwFileAttributes, d.dwReserved0);
        }

        // ---- P/Invoke ----
        static readonly IntPtr INVALID = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime, ftLastAccessTime, ftLastWriteTime;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int infoLevel, out WIN32_FIND_DATAW data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFileW(IntPtr h, out WIN32_FIND_DATAW data);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
    }
}
