// Input language: shows the installed input languages and the switch key; for Sogou Pinyin users, can make it the only Chinese input method.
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
        public override string Summary { get { return "The input languages on this PC and the keys that switch between them."; } }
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

        static string Backup { get { return Path.Combine(Paths.ScriptDir, "input-methods-backup.json"); } }

        static void RunScript(bool undo)
        {
            string ps1 = Path.Combine(Paths.ScriptDir, "input-methods.ps1");
            if (!File.Exists(ps1)) { MessageBox.Show("Script not found: " + ps1, App.Name); return; }
            if (undo && !File.Exists(Backup)) { MessageBox.Show("There is nothing to put back: this app has not changed the input list on this PC.", App.Name); return; }
            string ask = undo ? "Put the input languages and switch keys back to how they were before this app first changed them?"
                : "Change this PC's input methods?\r\n\r\n- Microsoft Pinyin is taken off the list, so Sogou Pinyin is the only Chinese input method.\r\n- Ctrl + Shift becomes the key that switches languages; Left Alt + Shift stops doing so.\r\n\r\n" +
                  "Other languages stay. Nothing changes if Sogou Pinyin is not installed. The list as it is now is saved, so it can be put back.";
            if (MessageBox.Show(ask, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\"" + (undo ? " -Undo" : ""))
                      { CreateNoWindow = true, UseShellExecute = false };
            using (var pr = Process.Start(psi)) pr.WaitForExit(60000);
            Log.Info("language", undo ? "restored the earlier input list" : "Sogou Pinyin as the only Chinese input method, Ctrl+Shift");
        }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Section("Now");
            p.Live(() => "Installed: " + Current(), null);
            p.Live(() => "Switch between them: " + SwitchKey(), null);
            p.Section("How to use");
            p.Note("With Ctrl+Shift as the switch key, press and release both together to change language. Shortcuts that include more keys, such as Ctrl+Shift+T, are not affected.\n" +
                   "If you use Sogou Pinyin, its own Shift key switch can get in the way. To turn it off in Sogou, right-click its toolbar > 设置属性 > 按键 > 中英文切换 > 无.\n" +
                   "Win+Space shows the list of input methods if you ever need it.");
            p.Section("For Sogou Pinyin users");
            p.Note("Makes Sogou Pinyin the only Chinese input method and Ctrl+Shift the switch key. You are asked before anything changes.");
            p.Buttons("Use Sogou Pinyin with Ctrl+Shift...", (Action)(() => RunScript(false)),
                      "Put the earlier list back...", (Action)(() => RunScript(true)),
                      "Open Windows language settings", (Action)(() => Process.Start("ms-settings:regionlanguage")));
            return p.Panel;
        }
    }
}
