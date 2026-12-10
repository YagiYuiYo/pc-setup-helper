// The update check. Nothing goes to the internet: GitHub is a small server on this PC, its answer is made up.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KPSH.Tests
{
    public static class UpdateTests
    {
        static string Answer(string tag, string extra, string asset, string sum)
        {
            return "{\"tag_name\":\"" + tag + "\",\"html_url\":\"" + AppInfo.RepoUrl + "/releases/tag/" + tag + "\"," + extra + "\"assets\":[{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"x\",\"size\":1}," +
                   "{\"name\":\"" + asset + "\",\"size\":1234,\"browser_download_url\":\"" + AppInfo.RepoUrl + "/releases/download/" + tag + "/" + asset + "\",\"digest\":" + sum + "}]}";
        }
        static readonly string Sum = "\"sha256:" + new string('A', 64) + "\"";
        const string Setup = "PC-Setup-Helper-Setup-1.2.0.exe";

        public static void TestReadsARelease()
        {
            var r = ReleaseInfo.Parse(Answer("v1.2.0", "\"draft\":false,\"prerelease\":false,", Setup, Sum));
            Assert.True(r != null && r.Version == "1.2.0" && r.CanInstall && r.SetupName == Setup && r.Size == 1234 && r.Sha256 == new string('a', 64) && r.Page.EndsWith("/tag/v1.2.0"), "version, page, installer and checksum");
            foreach (var bad in new[] { null, "", "[]", "<html>", "{}", Answer("nightly", "", Setup, Sum), Answer("v1.2.0-beta", "", Setup, Sum), Answer("v1.2.0", "\"draft\":true,", Setup, Sum), Answer("v1.2.0", "\"prerelease\":true,", Setup, Sum),
                                        Answer("v1.2.0", "", Setup, Sum).Replace(AppInfo.RepoUrl, "https://example.com/x") })
                Assert.True(ReleaseInfo.Parse(bad) == null, "refused: " + bad);
            foreach (var json in new[] { Answer("v1.2.0", "", "other.exe", Sum), Answer("v1.2.0", "", "PC-Setup-Helper-Setup-..\\\\x.exe", Sum), Answer("v1.2.0", "", Setup, "null"),
                                         Answer("v1.2.0", "", Setup, Sum).Replace(AppInfo.RepoUrl + "/releases/download", "https://example.com/download") })
            {
                var only = ReleaseInfo.Parse(json); Assert.True(only != null && !only.CanInstall, "page only, nothing to install: " + json);
            }
        }

        public static void TestNewerAndToldOnce()
        {
            Assert.True(Updates.IsNewer("1.10.0", "1.9.9") && Updates.IsNewer("2.0.0", "1.99.0"), "compared by number");
            Assert.True(!Updates.IsNewer("1.0.0", "1.0.0") && !Updates.IsNewer("0.9.0", "1.0.0") && !Updates.IsNewer("x", "1.0.0") && !Updates.IsNewer(null, "1.0.0"), "same, older or unreadable is not newer");
            var r = new ReleaseInfo { Version = "1.2.0" };
            Assert.True(Updates.ShouldTell(r, "1.0.0", "") && Updates.ShouldTell(r, "1.0.0", "1.1.0"), "told about a new version");
            Assert.True(!Updates.ShouldTell(r, "1.0.0", "1.2.0"), "not told twice");
            Assert.True(!Updates.ShouldTell(r, "1.2.0", "") && !Updates.ShouldTell(null, "1.0.0", ""), "nothing to tell");
        }

        /// <summary>Answers one GET, then returns the request's text.</summary>
        static string Serve(string status, byte[] body, Action<string> act)
        {
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); string got = "";
            var th = new Thread(() =>
            {
                try
                {
                    using (var c = l.AcceptTcpClient()) using (var s = c.GetStream())
                    {
                        var buf = new byte[4096]; while (!got.Contains("\r\n\r\n")) { int n = s.Read(buf, 0, buf.Length); if (n <= 0) break; got += Encoding.ASCII.GetString(buf, 0, n); }
                        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n"); s.Write(head, 0, head.Length); s.Write(body, 0, body.Length);
                    }
                }
                catch { }
            });
            th.Start(); act("http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/latest"); th.Join(5000); l.Stop(); return got;
        }

        public static void TestAsksGitHub()
        {
            ReleaseInfo r = null; string err = null;
            string asked = Serve("200 OK", Encoding.UTF8.GetBytes(Answer("v1.2.0", "", Setup, Sum)), u => r = Updates.Fetch(u, out err));
            Assert.True(r != null && err == null && r.Version == "1.2.0", "read: " + err);
            Assert.True(asked.Contains("User-Agent: PC-Setup-Helper\r\n") && !asked.Contains(Environment.MachineName) && !Regex.IsMatch(asked, "cookie|authorization", RegexOptions.IgnoreCase), "says nothing about the user: " + asked);
            Serve("404 Not Found", new byte[0], u => r = Updates.Fetch(u, out err)); Assert.True(r == null && err.Contains("no published version"), "nothing published: " + err);
            Serve("403 Forbidden", new byte[0], u => r = Updates.Fetch(u, out err)); Assert.True(r == null && err.Contains("403"), "refused: " + err);
            Assert.True(Updates.Fetch("http://127.0.0.1:1/", out err) == null && err.Contains("no connection"), "offline: " + err);
        }

        public static void TestDownloadIsChecked()
        {
            using (var t = new TempDir())
            {
                var body = new byte[200000]; new Random(1).NextBytes(body); string err = "", file = t.Sub(@"update\setup.exe"), sum;
                using (var h = SHA256.Create()) sum = BitConverter.ToString(h.ComputeHash(body)).Replace("-", "").ToLowerInvariant();
                Serve("200 OK", body, u => err = Updates.Download(u, sum, file));
                Assert.True(err == null && new FileInfo(file).Length == body.Length, "arrived whole: " + err);
                body[100] ^= 1;
                Serve("200 OK", body, u => err = Updates.Download(u, sum, file));
                Assert.True(err != null && err.Contains("damaged") && !File.Exists(file), "a changed file is deleted: " + err);
                Assert.True(Updates.Download("http://127.0.0.1:1/", sum, file).Contains("failed") && !File.Exists(file), "no connection");
            }
        }
    }
}
