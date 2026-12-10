// Feedback, crash reports, first-run choices and the Sogou folder locks. Nothing is sent to the internet: the form is a small
// server on this PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using KPSH.Setup;

namespace KPSH.Tests
{
    public static class FeedbackTests
    {
        const string Link = "https://docs.google.com/forms/d/e/1FAIpQL-made_up/viewform?usp=pp_url&entry.11=type&entry.22=Message&entry.33=contact&entry.44=details";

        public static void TestFormLink()
        {
            var t = FormTarget.Parse("  " + Link + "\r\n");
            Assert.Equal("https://docs.google.com/forms/d/e/1FAIpQL-made_up/formResponse", t.Url, "answers go here");
            Assert.True(t.Entries["type"] == "entry.11" && t.Entries["message"] == "entry.22" && t.Entries["contact"] == "entry.33" && t.Entries["details"] == "entry.44", "questions matched by name");
            foreach (var bad in new[] { null, "", "hello", Link.Replace("&entry.44=details", ""), Link.Replace("docs.google.com", "example.com"), "https://docs.google.com/spreadsheets/d/abc/edit" })
                Assert.True(FormTarget.Parse(bad) == null, "refused: " + bad);
        }

        /// <summary>Answers one request with the given status line and returns what was posted.</summary>
        static string Serve(string answer, Func<FormTarget, string> act, out string result)
        {
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            string got = "";
            var th = new Thread(() =>
            {
                try
                {
                    using (var c = l.AcceptTcpClient()) using (var s = c.GetStream())
                    {
                        var all = new MemoryStream(); var buf = new byte[4096]; int need = -1;
                        while (need < 0 || all.Length < need)
                        {
                            string sofar = Encoding.UTF8.GetString(all.ToArray());
                            int head = sofar.IndexOf("\r\n\r\n");
                            if (head >= 0 && need < 0)
                            {
                                need = head + 4 + int.Parse(sofar.Split('\n').First(x => x.StartsWith("Content-Length:")).Substring(15));
                                if (sofar.Contains("100-continue")) { var go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); s.Write(go, 0, go.Length); }
                                if (all.Length >= need) break;
                            }
                            int n = s.Read(buf, 0, buf.Length); if (n <= 0) break;
                            all.Write(buf, 0, n);
                        }
                        string text = Encoding.UTF8.GetString(all.ToArray()); got = text.Substring(text.IndexOf("\r\n\r\n") + 4);
                        var a = Encoding.ASCII.GetBytes("HTTP/1.1 " + answer + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); s.Write(a, 0, a.Length);
                    }
                }
                catch { }
            });
            th.Start();
            var to = FormTarget.Parse(Link); to.Url = "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/x/formResponse";
            result = act(to);
            th.Join(5000); l.Stop(); return got;
        }

        public static void TestSend()
        {
            string err, got = Serve("200 OK", to => Feedback.Post(to, "Idea", "a & b = \u4f60\u597d\r\nline 2", "", new string('x', Feedback.MaxDetails + 50)), out err);
            Assert.Equal<string>(null, err, "accepted");
            var f = got.Split('&').ToDictionary(x => x.Split('=')[0], x => WebUtility.UrlDecode(x.Split('=')[1]));
            Assert.True(f.Count == 4 && f["entry.11"] == "Idea" && f["entry.22"] == "a & b = \u4f60\u597d\r\nline 2" && f["entry.33"] == "", "every answer arrives unchanged");
            Assert.True(f["entry.44"].Length < Feedback.MaxDetails + 20 && f["entry.44"].EndsWith("[cut]"), "a very long report is cut");

            Serve("400 Bad Request", to => Feedback.Post(to, "Idea", "x", "", ""), out err);
            Assert.True(err != null && err.Contains("400"), "a refusal is reported: " + err);
            var nobody = FormTarget.Parse(Link); nobody.Url = "http://127.0.0.1:1/formResponse";
            Assert.True((Feedback.Post(nobody, "Idea", "x", "", "") ?? "").Contains("no connection"), "no connection is reported");
        }

        public static void TestCrashReportNamesNobody()
        {
            string s = CrashReporter.Scrub("Could not find file 'C:\\Users\\jdoe\\My Files\\tax 2026.txt'.\r\nC:/x/y and \\\\nas01\\share\\secret.doc\r\nopened by JDoe on DESK-7 (jdoe@example.com)\r\nnot jdoes\r\n\u627e\u4e0d\u5230\u201cD:\\\u79c1\u4eba\\a.txt\u201d\u3002", "jdoe", "DESK-7");
            foreach (var secret in new[] { "Users", "tax", "nas01", "secret", "JDoe", "DESK-7", "example.com", "\u79c1\u4eba" }) Assert.True(s.IndexOf(secret, StringComparison.Ordinal) < 0, "still there: " + secret + " in " + s);
            Assert.True(s.Contains("Could not find file '[path]'.") && s.Contains("not jdoes") && s.Contains("\u201c[path]\u201d"), "the rest stays readable: " + s);

            Exception ex = null;
            try { try { File.ReadAllText(@"C:\no such folder\mine.txt"); } catch (Exception inner) { throw new InvalidOperationException("outer", inner); } } catch (Exception e) { ex = e; }
            string r = CrashReporter.Build(ex, "window", new DateTime(2026, 12, 10, 9, 5, 0));
            Assert.True(r.Contains("System.InvalidOperationException: outer") && r.Contains("Caused by: ") && r.Contains("TestCrashReportNamesNobody") && r.Contains(AppInfo.Version) && r.Contains("2026-12-10 09:05"), "says what and where: " + r);
            Assert.True(!r.Contains("mine.txt") && !r.Contains("no such folder"), "no file names");
            Assert.True(CrashReporter.Signature(ex) == CrashReporter.Signature(ex) && CrashReporter.Signature(null) == "", "signature");
        }

        public static void TestFirstRunChoices()
        {
            var ids = new[] { "camera", "mouse" };
            Assert.Equal(1, Settings.EarlierDefaults(new Dictionary<string, string>(), false, ids).Count, "new PC: nothing is switched on");
            var old = Settings.EarlierDefaults(new Dictionary<string, string> { { "mouse.enabled", "0" } }, true, ids);
            Assert.True(old["camera.enabled"] == "1" && !old.ContainsKey("mouse.enabled"), "someone who used it before keeps what they had");
            Assert.Equal(0, Settings.EarlierDefaults(new Dictionary<string, string> { { "app.defaults", "2" } }, true, ids).Count, "done only once");

            // the installer offers exactly the parts that have a switch
            var real = typeof(ModuleBase).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ModuleBase)) && !t.IsAbstract).Select(t => (ModuleBase)Activator.CreateInstance(t)).Where(m => m.CanDisable).Select(m => m.Id).OrderBy(x => x);
            Assert.Equal(string.Join(",", real.ToArray()), string.Join(",", AppInfo.Features.Select(f => f[0]).OrderBy(x => x).ToArray()), "installer tick boxes");
        }

        public static void TestSogouLocks()
        {
            using (var t = new TempDir())
            {
                string f = t.Sub("addon");
                SogouGuardModule.Lock(f);
                Assert.Equal("locked", SogouGuardModule.LockState(f), "locked");
                bool refused = false; try { File.WriteAllText(Path.Combine(f, "x.exe"), ""); } catch (UnauthorizedAccessException) { refused = true; }
                Assert.True(refused, "an installer cannot write there");
                SogouGuardModule.Unlock(f);
                Assert.True(!Directory.Exists(f), "unlocking leaves nothing behind");

                // files someone already has there are never touched by locking or unlocking
                string used = t.Sub("used"); Directory.CreateDirectory(used); File.WriteAllText(Path.Combine(used, "mine.pdf"), "x");
                Assert.Equal("has files", SogouGuardModule.LockState(used), "state");
                SogouGuardModule.Unlock(used);
                Assert.True(File.Exists(Path.Combine(used, "mine.pdf")), "kept");
            }
            string src = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Runner.Fixtures), "..", "src", "Modules", "SogouGuardModule.cs"));
            Assert.True(!src.Contains("Directory.Delete(f, true)") && src.Contains("if (LockState(f) != \"has files\") Lock(f)"), "switching the guard on deletes nothing");
        }
    }
}
