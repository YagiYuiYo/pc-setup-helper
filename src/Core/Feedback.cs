// Feedback and crash reports. Both go to the developer's Google Form, and only after the user presses Send (or has switched
// on "always send" for crash reports). The form's address is built in from feedback-form.txt, which is not in the repository;
// without that file the app offers to copy the text instead. See docs\FEEDBACK-SETUP.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace KPSH
{
    /// <summary>Where feedback goes: a form address and the entry number of each question.</summary>
    public class FormTarget
    {
        public static readonly string[] Fields = { "type", "message", "contact", "details" };
        public string Url;
        public readonly Dictionary<string, string> Entries = new Dictionary<string, string>();

        /// <summary>Reads a Google Forms "pre-filled link" in which each question was answered with its own field name.
        /// Returns null if it is not such a link or a field is missing.</summary>
        public static FormTarget Parse(string link)
        {
            var m = Regex.Match((link ?? "").Trim(), @"^(https://docs\.google\.com/forms/d/e/[A-Za-z0-9_-]+)/viewform\?(\S+)$");
            if (!m.Success) return null;
            var t = new FormTarget { Url = m.Groups[1].Value + "/formResponse" };
            foreach (var pair in m.Groups[2].Value.Split('&'))
            {
                var e = Regex.Match(pair, @"^(entry\.\d+)=(.+)$"); if (!e.Success) continue;
                string field = Uri.UnescapeDataString(e.Groups[2].Value.Replace('+', ' ')).Trim().ToLowerInvariant();
                if (Array.IndexOf(Fields, field) >= 0) t.Entries[field] = e.Groups[1].Value;
            }
            return t.Entries.Count == Fields.Length ? t : null;
        }
    }

    public static class Feedback
    {
        public const int MaxMessage = 4000, MaxContact = 200, MaxDetails = 8000;
        static readonly FormTarget target = LoadTarget();

        /// <summary>False when this build has no form address (for example, built from the public source).</summary>
        public static bool Ready { get { return target != null; } }

        static FormTarget LoadTarget()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("feedback-form.txt"))
                {
                    if (s == null) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8)) return FormTarget.Parse(r.ReadToEnd());
                }
            }
            catch { return null; }
        }

        /// <summary>The facts sent along with feedback: nothing that names the user or the PC.</summary>
        public static string SystemFacts()
        {
            string win = Environment.OSVersion.Version.ToString();
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    if (k != null)
                    {
                        string build = Convert.ToString(k.GetValue("CurrentBuildNumber")); int b; int.TryParse(build, out b);
                        win = (b >= 22000 ? "11" : "10") + " " + Convert.ToString(k.GetValue("DisplayVersion")) + " (build " + build + ")";
                    }
            }
            catch { }
            return AppInfo.Name + " " + AppInfo.Version + (Paths.IsDevCopy ? " (development copy)" : "") + ", Windows " + win + ", display language " + System.Globalization.CultureInfo.InstalledUICulture.Name;
        }

        /// <summary>Sends in the background. done gets null when it was delivered, otherwise why not; it runs on the UI thread.</summary>
        public static void Send(string type, string message, string contact, string details, Action<string> done)
        {
            var t = new Thread(() =>
            {
                string error = target == null ? "Sending is not set up in this build." : Post(target, type, message, contact, details);
                Log.Info("feedback", error == null ? "sent: " + type : "not sent: " + error);
                App.OnUi(() => done(error));
            });
            t.IsBackground = true; t.Start();
        }

        /// <summary>Returns null when the form accepted it, otherwise a short reason.</summary>
        public static string Post(FormTarget to, string type, string message, string contact, string details)
        {
            try
            {
                // an exe built with plain csc starts with old TLS defaults, which Google refuses
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var body = new StringBuilder();
                Action<string, string, int> add = (field, value, max) =>
                {
                    value = value ?? ""; if (value.Length > max) value = value.Substring(0, max) + " [cut]";
                    body.Append(body.Length > 0 ? "&" : "").Append(to.Entries[field]).Append('=').Append(WebUtility.UrlEncode(value));
                };
                add("type", type, 50); add("message", message, MaxMessage); add("contact", contact, MaxContact); add("details", details, MaxDetails);
                byte[] data = Encoding.UTF8.GetBytes(body.ToString());

                var rq = (HttpWebRequest)WebRequest.Create(to.Url);
                rq.Method = "POST"; rq.ContentType = "application/x-www-form-urlencoded"; rq.UserAgent = "Mozilla/5.0 (Windows)"; rq.Timeout = 20000; rq.ReadWriteTimeout = 20000;
                rq.ContentLength = data.Length;
                using (var s = rq.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var rs = (HttpWebResponse)rq.GetResponse())
                    // a closed form, or one that asks for a sign-in, answers with a redirect to another page
                    return rs.StatusCode == HttpStatusCode.OK && rs.ResponseUri.AbsolutePath.EndsWith("/formResponse") ? null : "the feedback form is not taking answers right now.";
            }
            catch (WebException ex)
            {
                var rs = ex.Response as HttpWebResponse;
                return rs != null ? "the feedback form refused it (code " + (int)rs.StatusCode + ")." : "no connection (" + ex.Status + ").";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    /// <summary>Catches errors nothing else handled, writes them to logs\, and offers to send a report.</summary>
    public static class CrashReporter
    {
        static readonly HashSet<string> seen = new HashSet<string>();
        static bool started, showing;
        /// <summary>Shows the report window: report text, true if the app had to close. Set by the UI.</summary>
        public static Action<string, bool> Show = delegate { };

        static string PendingFile { get { return Path.Combine(Paths.DataDir, "crash-pending.txt"); } }
        public static bool AlwaysSend { get { return Settings.GetBool("crash.alwaysSend", false); } set { Settings.Set("crash.alwaysSend", value); } }

        public static void Install()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => OnUiError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => OnFatal(e.ExceptionObject as Exception);
        }

        /// <summary>Call once the app is up: handles the report left by a crash last time.</summary>
        public static void Started()
        {
            started = true;
            string report;
            try { if (!File.Exists(PendingFile)) return; report = File.ReadAllText(PendingFile, Encoding.UTF8); } catch { return; }
            Offer(report, true);
        }

        // An error in a button, timer or page: the app carries on.
        static void OnUiError(Exception ex)
        {
            string report = Build(ex, "window", DateTime.Now);
            Keep(report, ex);
            if (showing || !seen.Add(Signature(ex))) return;   // the same error again (a timer, say): logged, not shown again
            Offer(report, false);
        }

        // An error that ends the program: there is no time to ask, so the report waits for the next start.
        static void OnFatal(Exception ex)
        {
            string report = Build(ex, "background, the app closed", DateTime.Now);
            Keep(report, ex);
            try { File.WriteAllText(PendingFile, report, Encoding.UTF8); } catch { }
            try { if (App.Tray != null) App.Tray.Visible = false; } catch { }
            if (!started) { try { Show(report, true); } catch { } }   // it cannot even start: the next start would fail too, so ask now
        }

        static void Offer(string report, bool closed)
        {
            if (AlwaysSend && Feedback.Ready) { Feedback.Send("Crash", "(sent automatically)", "", report, err => { if (err == null) Done(); }); return; }
            showing = true;
            try { Show(report, closed); } finally { showing = false; }
        }

        /// <summary>The waiting report was sent or declined.</summary>
        public static void Done() { try { File.Delete(PendingFile); } catch { } }

        static void Keep(string report, Exception ex)
        {
            if (ex != null) Log.Error("app", "unhandled", ex);
            try { File.AppendAllText(Path.Combine(Paths.LogDir, "crashes.log"), report + "\r\n\r\n----------\r\n\r\n", Encoding.UTF8); } catch { }
        }

        public static string Signature(Exception ex)
        {
            string st = ex == null ? "" : ex.StackTrace ?? ""; int nl = st.IndexOf('\n');
            return ex == null ? "" : ex.GetType().FullName + "|" + (nl > 0 ? st.Substring(0, nl) : st).Trim();
        }

        /// <summary>The report text: versions, the error and where in the code it happened. File paths and names are taken out.</summary>
        public static string Build(Exception ex, string where, DateTime at)
        {
            var sb = new StringBuilder();
            sb.Append(Feedback.SystemFacts()).Append("\r\n").Append(at.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)).Append("  (").Append(where).Append(")\r\n");
            for (int i = 0; ex != null && i < 5; i++, ex = ex.InnerException)
                sb.Append("\r\n").Append(i > 0 ? "Caused by: " : "").Append(ex.GetType().FullName).Append(": ").Append(Scrub(ex.Message, Environment.UserName, Environment.MachineName)).Append("\r\n").Append(ex.StackTrace).Append("\r\n");
            return Scrub(sb.ToString(), null, null);   // names only in the messages: an account called "Windows" must not blank out the code's own names
        }

        /// <summary>Takes out file paths (also network ones), email addresses, the Windows user name and the PC's name.</summary>
        public static string Scrub(string text, string user, string machine)
        {
            text = Regex.Replace(text, @"(?i)(\\\\[^\s\\]+\\|\b[a-z]:[\\/])[^\r\n""'<>|?*‘’“”「」]*", "[path]");
            text = Regex.Replace(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "[email]");
            foreach (var name in new[] { user, machine })
                if (!string.IsNullOrEmpty(name) && name.Length > 1) text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", "[name]", RegexOptions.IgnoreCase);
            return text;
        }
    }
}
