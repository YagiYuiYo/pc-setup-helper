// Input language: shows the English + Sogou setup and the Ctrl+Shift switch, and can re-apply it.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KPSH
{
    public class LanguageModule : ModuleBase
    {
        public override string Id { get { return "language"; } }
        public override string Title { get { return "Input language"; } }
        public override string Summary { get { return "English (US keyboard) and Sogou Pinyin only. Ctrl+Shift switches between them."; } }
        public override string Glyph { get { return ""; } }
        public override bool CanDisable { get { return false; } }

        static string Current()
        {
            var sb = new StringBuilder();
            foreach (InputLanguage l in InputLanguage.InstalledInputLanguages)
                sb.Append(sb.Length > 0 ? "   +   " : "").Append(l.Culture.DisplayName).Append(" (").Append(l.LayoutName).Append(")");
            return sb.ToString();
        }

        static string SwitchKey()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Toggle"))
            {
                string v = k == null ? null : Convert.ToString(k.GetValue("Language Hotkey"));
                switch (v) { case "1": return "Left Alt + Shift"; case "2": return "Ctrl + Shift"; case "4": return "Grave accent (`)"; default: return "none"; }
            }
        }

        public override string Status { get { return "Switch key: " + SwitchKey(); } }

        static void RunScript(bool undo)
        {
            string ps1 = Path.Combine(Paths.ScriptDir, "input-methods.ps1");
            if (!File.Exists(ps1)) { MessageBox.Show("Script not found: " + ps1, App.Name); return; }
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"" + (undo ? " -Undo" : ""))
                      { CreateNoWindow = true, UseShellExecute = false };
            using (var pr = Process.Start(psi)) pr.WaitForExit(60000);
            Log.Info("language", undo ? "restored the earlier input list" : "re-applied English + Sogou, Ctrl+Shift");
        }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Section("Now");
            p.Live(() => "Installed: " + Current(), null);
            p.Live(() => "Switch between them: " + SwitchKey(), () => SwitchKey() == "Ctrl + Shift" ? Theme.Good : Theme.Warn);
            p.Section("How to use");
            p.Note("Ctrl+Shift (press and release together) switches English <-> Sogou. Shortcuts that include more keys, such as Ctrl+Shift+T, are not affected.\n" +
                   "Sogou's own Shift-key switch is meant to be off: in Sogou, right-click its toolbar > 设置属性 > 按键 > 中英文切换 > 无.\n" +
                   "Win+Space shows the list of input methods if you ever need it.");
            p.Section("Repair");
            p.Buttons("Re-apply English + Sogou with Ctrl+Shift", (Action)(() => RunScript(false)),
                      "Restore the list from before (with MS Pinyin + Spanish)", (Action)(() => RunScript(true)),
                      "Open Windows language settings", (Action)(() => Process.Start("ms-settings:regionlanguage")));
            return p.Panel;
        }
    }
}
