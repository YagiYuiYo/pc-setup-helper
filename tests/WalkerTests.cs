// Walker: reparse/cloud handling (pure), and a real walk over a temporary tree with a junction, CJK names,
// spaces, a path longer than 260 characters and an unreadable folder.
using System;
using System.IO;
using System.Linq;
using KPSH.Storage;

namespace KPSH.Tests
{
    public static class WalkerTests
    {
        const uint DIR = Walker.ATTR_DIRECTORY, RP = Walker.ATTR_REPARSE;

        public static void TestPlainFolderIsWalked() { Assert.Equal(EntryKind.Folder, Walker.Classify(DIR, 0), "plain folder"); }
        public static void TestJunctionIsLink() { Assert.Equal(EntryKind.Link, Walker.Classify(DIR | RP, Walker.TAG_MOUNT_POINT), "junction"); }
        public static void TestFolderSymlinkIsLink() { Assert.Equal(EntryKind.Link, Walker.Classify(DIR | RP, Walker.TAG_SYMLINK), "folder symlink"); }
        public static void TestFileSymlinkIsLink() { Assert.Equal(EntryKind.Link, Walker.Classify(RP, Walker.TAG_SYMLINK), "file symlink"); }
        public static void TestUnknownFolderReparseIsLink() { Assert.Equal(EntryKind.Link, Walker.Classify(DIR | RP, 0x80000018), "container folder"); }

        public static void TestCloudFoldersAreWalked()
        {
            foreach (uint tag in new uint[] { 0x9000001A, 0x9000101A, 0x9000601A, 0x9000F01A })
                Assert.Equal(EntryKind.Folder, Walker.Classify(DIR | RP, tag), "cloud folder tag 0x" + tag.ToString("X"));
            Assert.True(!Walker.IsCloudTag(0x9000001B), "0x9000001B is not a cloud tag");
        }

        public static void TestCloudOnlyFilesAreCloudBytes()
        {
            Assert.Equal(EntryKind.CloudFile, Walker.Classify(Walker.ATTR_RECALL_ON_DATA_ACCESS, 0), "recall on data access");
            Assert.Equal(EntryKind.CloudFile, Walker.Classify(Walker.ATTR_RECALL_ON_OPEN, 0), "recall on open");
            Assert.Equal(EntryKind.CloudFile, Walker.Classify(Walker.ATTR_OFFLINE, 0), "offline");
            Assert.Equal(EntryKind.CloudFile, Walker.Classify(RP | Walker.ATTR_RECALL_ON_DATA_ACCESS, 0x9000601A), "placeholder with cloud tag");
        }

        public static void TestLocalFilesAreFiles()
        {
            Assert.Equal(EntryKind.File, Walker.Classify(0x20, 0), "archive attribute");
            Assert.Equal(EntryKind.File, Walker.Classify(RP | 0x20, 0x9000601A), "pinned (kept on device) cloud file");
            Assert.Equal(EntryKind.File, Walker.Classify(RP | 0x20, 0x80000013), "deduplicated file");
        }

        static void Bytes(string path, int n)
        {
            string p = path.Length >= 248 ? @"\\?\" + path : path;
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllBytes(p, new byte[n]);
        }

        public static void TestWalkCountsOnceAndRecordsLinks()
        {
            using (var t = new TempDir())
            {
                Bytes(t.Sub(@"测试 文件夹\notes.txt"), 1000);
                Bytes(t.Sub(@"测试 文件夹\sub folder\data.bin"), 5000);
                string deep = t.Path;
                for (int i = 0; i < 6; i++) deep = Path.Combine(deep, "long-folder-name-" + i + "-" + new string('x', 30));
                Assert.True(deep.Length > 260, "test path is longer than 260 characters");
                Bytes(Path.Combine(deep, "deep.dat"), 2000);
                Bytes(t.Sub(@"target\video.mp4"), 3000);
                TempDir.Cmd("mklink /J \"" + t.Sub("link") + "\" \"" + t.Sub("target") + "\"");
                Assert.True(Directory.Exists(t.Sub(@"link")), "junction created");

                var w = new Walker(null) { MaxDepth = 2, BigFileMin = 4000 };
                var r = w.Scan(t.Path);

                Assert.Equal(11000L, r.Bytes, "total bytes (junction target counted once)");
                Assert.Equal(4L, r.Files, "files");
                Assert.Equal(1, r.Links.Count, "links recorded");
                Assert.True(r.Links[0].Path.EndsWith("link") && r.Links[0].Kind.StartsWith("junction"), "link path and kind: " + r.Links[0].Path + " / " + r.Links[0].Kind);
                Assert.Equal(1, r.BigFiles.Count, "big files at or above 4000 bytes");
                Assert.True(r.BigFiles[0].Path.EndsWith("data.bin"), "big file is data.bin");
                Assert.True(r.FolderStats.All(f => f.Depth <= 2), "no folder deeper than MaxDepth listed");
                var cjk = r.FolderStats.FirstOrDefault(f => f.Path.EndsWith("测试 文件夹"));
                Assert.True(cjk != null, "CJK folder with a space listed");
                Assert.Equal(6000L, cjk.Bytes, "CJK folder total includes its subfolder");
                Assert.Equal(5000L, r.Extensions.First(e => e.Ext == ".bin").Bytes, ".bin extension total");
                Assert.Equal(0, r.Denied.Count, "nothing denied");
                Assert.Equal(11000L, Walker.Measure(t.Path, null)[0], "Measure gives the same total");
            }
        }

        public static void TestDeniedFolderIsRecorded()
        {
            using (var t = new TempDir())
            {
                Bytes(t.Sub(@"open\a.txt"), 100);
                Bytes(t.Sub(@"closed\b.txt"), 100);
                TempDir.Cmd("icacls \"" + t.Sub("closed") + "\" /deny *S-1-1-0:(RD)");
                var r = new Walker(null).Scan(t.Path);
                Assert.Equal(1, r.Denied.Count, "denied folders");
                Assert.True(r.Denied[0].EndsWith("closed"), "denied path");
                Assert.Equal(100L, r.Bytes, "only the readable file counted");
            }
        }

        public static void TestFileSizeOfMissingFile()
        {
            Assert.Equal(-1L, Walker.FileSize(Path.Combine(Path.GetTempPath(), "psh-tests-does-not-exist.bin")), "missing file");
        }
    }
}
