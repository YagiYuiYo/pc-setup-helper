// Minimal test runner: every public static void method whose name starts with "Test" in a class of the
// KPSH.Tests namespace is a test. Built and run by tests\run-tests.bat with the same csc.exe as the app.
using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace KPSH.Tests
{
    public static class Runner
    {
        public static string Fixtures;

        public static int Main(string[] args)
        {
            // An exe built directly with csc has no target-framework attribute, so .NET uses its legacy path rules
            // and rejects \\?\ long paths. Turn that off before any path is touched.
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Fixtures = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)), "fixtures");
            Paths.Ensure();   // the code under test may write logs; they go to tests\bin\logs
            string filter = args.Length > 0 ? args[0] : "";
            int pass = 0, fail = 0;
            var tests = Assembly.GetExecutingAssembly().GetTypes()
                .Where(t => t.Namespace == "KPSH.Tests" && t != typeof(Runner))
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => m.Name.StartsWith("Test") && m.GetParameters().Length == 0 && (filter == "" || (m.DeclaringType.Name + "." + m.Name).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name);
            foreach (var m in tests)
            {
                string name = m.DeclaringType.Name + "." + m.Name;
                try { m.Invoke(null, null); pass++; Console.WriteLine("  ok    " + name); }
                catch (TargetInvocationException ex) { fail++; Console.WriteLine("  FAIL  " + name + "\r\n        " + ex.InnerException.Message); }
            }
            Console.WriteLine();
            Console.WriteLine(fail == 0 ? "All " + pass + " tests passed." : fail + " of " + (pass + fail) + " tests FAILED.");
            return fail == 0 ? 0 : 1;
        }
    }

    public static class Assert
    {
        public static void True(bool c, string what) { if (!c) throw new Exception("expected true: " + what); }
        public static void Equal<T>(T expected, T actual, string what)
        {
            if (!Equals(expected, actual)) throw new Exception(what + ": expected <" + expected + "> but got <" + actual + ">");
        }
    }

    /// <summary>A temporary folder that is removed afterwards (deny entries are lifted first).</summary>
    public class TempDir : IDisposable
    {
        public readonly string Path;
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "psh-tests", Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Path);
        }
        public string Sub(string rel) { return System.IO.Path.Combine(Path, rel); }
        public void Dispose()
        {
            try
            {
                Cmd("icacls \"" + Path + "\" /remove:d *S-1-1-0 /T /C /Q");
                Cmd("rmdir /S /Q \"" + Path + "\"");
            }
            catch { }
        }
        public static void Cmd(string command)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + command) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(30000); }
        }
    }
}
