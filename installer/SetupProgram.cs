// The installer's window: licence and folder, tick boxes, finish. The same exe, copied into the app's folder as Uninstall.exe,
// is the uninstaller. Built by build.bat, with the app's files inside as resources named "payload/<relative path>".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KPSH.Setup
{
    static class SetupProgram
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0].Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length > 1) { Application.Run(new UninstallForm(args[1])); DeleteSelfLater(); return; }
                // Windows cannot delete a running exe: carry on from a temporary copy
                string copy = Path.Combine(Path.GetTempPath(), "pc-setup-helper-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
                File.Copy(Application.ExecutablePath, copy);
                Process.Start(new ProcessStartInfo(copy, "/uninstall \"" + Path.GetDirectoryName(Application.ExecutablePath) + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
                return;
            }
            Application.Run(new InstallForm());
        }

        static void DeleteSelfLater()
        {
            if (!Path.GetFileName(Application.ExecutablePath).StartsWith("pc-setup-helper-uninstall-", StringComparison.OrdinalIgnoreCase)) return;
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /q \"" + Application.ExecutablePath + "\"")
                          { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
        }

        public static Dictionary<string, byte[]> Payload()
        {
            var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var asm = Assembly.GetExecutingAssembly();
            foreach (var n in asm.GetManifestResourceNames().Where(n => n.StartsWith("payload/")))
                using (var s = asm.GetManifestResourceStream(n)) using (var m = new MemoryStream()) { s.CopyTo(m); d[n.Substring(8).Replace('/', '\\')] = m.ToArray(); }
            return d;
        }

        /// <summary>Asks the running app (any copy, or only the one in a folder) to exit. False if the user cancelled.</summary>
        public static bool CloseApp(Form owner, string onlyIn)
        {
            if (Running(onlyIn).Count == 0) return true;
            if (MessageBox.Show(owner, AppInfo.Name + " is running. Close it and go on?", owner.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            owner.UseWaitCursor = true;
            try
            {
                EventWaitHandle e;
                if (EventWaitHandle.TryOpenExisting(AppInfo.ExitSignal, out e)) using (e) e.Set();
                for (int i = 0; i < 40 && Running(onlyIn).Count > 0; i++) { Thread.Sleep(250); Application.DoEvents(); }
            }
            finally { owner.UseWaitCursor = false; }
            while (Running(onlyIn).Count > 0)
                if (MessageBox.Show(owner, AppInfo.Name + " is still running. Right-click its tray icon and choose Exit, then press Retry.", owner.Text, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return false;
            return true;
        }

        static List<string> Running(string onlyIn)
        {
            var l = new List<string>();
            foreach (var p in Process.GetProcessesByName(AppInfo.Name))
            {
                string f = ""; try { f = p.MainModule.FileName; } catch { }
                if (onlyIn == null || f.StartsWith(onlyIn.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) l.Add(f);
            }
            return l;
        }
    }

    /// <summary>Shared look: title on top, one column of controls, buttons at the bottom right.</summary>
    class WizardForm : Form
    {
        protected static readonly Color Accent = Color.FromArgb(110, 70, 200), Muted = Color.FromArgb(105, 105, 120), Bad = Color.FromArgb(190, 50, 50);
        protected const int ContentWidth = 560;
        protected readonly FlowLayoutPanel Body = new FlowLayoutPanel();
        readonly Label title = new Label();
        readonly FlowLayoutPanel bar = new FlowLayoutPanel();

        public WizardForm()
        {
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10f); BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 500);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            title.Dock = DockStyle.Top; title.Height = 64; title.Padding = new Padding(26, 20, 0, 0); title.Font = new Font("Segoe UI Semibold", 16f); title.ForeColor = Accent; title.UseMnemonic = false;
            bar.Dock = DockStyle.Bottom; bar.Height = 62; bar.FlowDirection = FlowDirection.RightToLeft; bar.Padding = new Padding(18, 13, 18, 0); bar.BackColor = Color.FromArgb(245, 244, 250);
            Body.Dock = DockStyle.Fill; Body.FlowDirection = FlowDirection.TopDown; Body.WrapContents = false; Body.Padding = new Padding(28, 4, 28, 0);
            Controls.Add(Body); Controls.Add(bar); Controls.Add(title);
        }

        protected void Begin(string heading)
        {
            SuspendLayout();
            title.Text = heading;
            foreach (Control c in Body.Controls.Cast<Control>().ToList()) { Body.Controls.Remove(c); c.Controls.Clear();   /* the folder box lives in a row and is used again */ if (!(c is CheckBox) && !(c is TextBox)) c.Dispose(); }
            foreach (Control c in bar.Controls.Cast<Control>().ToList()) { bar.Controls.Remove(c); c.Dispose(); }
        }
        protected void End() { ResumeLayout(true); }

        protected int W(int at96) { return (int)Math.Round(at96 * DeviceDpiX() / 96.0); }
        float DeviceDpiX() { using (var g = CreateGraphics()) return g.DpiX; }

        protected Label Say(string text, Color? color = null)
        {
            var l = new Label { UseMnemonic = false, Text = text, AutoSize = true, MaximumSize = new Size(W(ContentWidth), 0), Margin = new Padding(0, 0, 0, 10) };
            if (color.HasValue) l.ForeColor = color.Value;
            Body.Controls.Add(l); return l;
        }

        protected CheckBox Tick(string text, bool on)
        {
            return new CheckBox { Text = text, Checked = on, AutoSize = true, UseMnemonic = false, Margin = new Padding(2, 4, 0, 6) };
        }

        /// <summary>Added from the right: the first one is the rightmost button.</summary>
        protected Button Push(string text, bool primary, Action a)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(W(96), W(34)), Padding = new Padding(8, 0, 8, 0), Margin = new Padding(8, 0, 0, 0), FlatStyle = FlatStyle.Flat, UseMnemonic = false,
                                 BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Accent };
            b.FlatAppearance.BorderColor = Accent;
            b.Click += delegate { a(); };
            bar.Controls.Add(b);
            if (primary) { AcceptButton = b; ActiveControl = b; }
            return b;
        }
    }

    class InstallForm : WizardForm
    {
        readonly SetupEngine engine = new SetupEngine();
        readonly SetupOptions o;
        readonly bool update;
        readonly TextBox folder = new TextBox();
        readonly CheckBox desktop, menu, startup, launch;
        readonly Dictionary<string, CheckBox> features = new Dictionary<string, CheckBox>();

        public InstallForm()
        {
            Text = AppInfo.Name + " Setup";
            o = engine.InitialOptions(); update = engine.InstalledFolder() != null;
            folder.Text = o.Folder;
            desktop = Tick("Create a desktop shortcut", o.Desktop);
            menu = Tick("Create a Start menu shortcut", o.StartMenu);
            startup = Tick("Start with Windows", o.StartWithWindows);
            launch = Tick("Start " + AppInfo.Name + " now", true);
            foreach (var f in AppInfo.Features) { features[f[0]] = Tick(f[1], f[0] == "devices"); features[f[0]].Margin = new Padding(2, 6, 0, 0); features[f[0]].Font = new Font("Segoe UI Semibold", 10f); }
            FolderPage(null);
        }

        void FolderPage(string problem)
        {
            Begin(update ? "Update " + AppInfo.Name : "Install " + AppInfo.Name);
            Say("Version " + AppInfo.Version + ", developed by " + AppInfo.Developer + ". Free software under the GNU General Public License v3.0:");
            var lic = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Segoe UI", 9f), BackColor = Color.FromArgb(250, 250, 252),
                                    Size = new Size(W(ContentWidth), W(170)), Margin = new Padding(0, 0, 0, 14), TabStop = false };
            byte[] text; lic.Text = SetupProgram.Payload().TryGetValue("LICENSE", out text) ? Encoding.UTF8.GetString(text).Replace("\r\n", "\n").Replace("\n", "\r\n") : "";
            Body.Controls.Add(lic);
            Say(update ? "It is installed in this folder. Updating keeps your settings and logs:" : "Install in this folder:").Margin = new Padding(0, 0, 0, 4);
            var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            folder.Width = W(ContentWidth - 120); folder.Margin = new Padding(0, 4, 8, 0); folder.ReadOnly = update;
            row.Controls.Add(folder, 0, 0);
            if (!update)
            {
                var b = new Button { Text = "Browse...", AutoSize = true, MinimumSize = new Size(W(100), W(30)), Margin = new Padding(0, 1, 0, 0) };
                b.Click += delegate
                {
                    using (var d = new FolderBrowserDialog { Description = "Choose where to install. A folder named \"" + AppInfo.Name + "\" is added.", ShowNewFolderButton = true })
                        if (d.ShowDialog(this) == DialogResult.OK)
                            folder.Text = Path.GetFileName(d.SelectedPath.TrimEnd('\\')).Equals(AppInfo.Name, StringComparison.OrdinalIgnoreCase) ? d.SelectedPath : Path.Combine(d.SelectedPath, AppInfo.Name);
                };
                row.Controls.Add(b, 1, 0);
            }
            Body.Controls.Add(row);
            if (problem != null) Say(problem, Bad);
            else Say("Installed for you only; no administrator permission is needed.", Muted);
            Push("Cancel", false, Close);
            Push("Next", true, () =>
            {
                o.Folder = folder.Text.Trim();
                string p = SetupEngine.FolderProblem(o.Folder);
                if (p != null) FolderPage(p); else if (SetupEngine.IsFirstInstall(o.Folder)) FeaturesPage(); else OptionsPage();
            });
            End();
        }

        void FeaturesPage()
        {
            Begin("What should be switched on?");
            Say("Tick the parts you want to use. You can switch each one on or off later in the app.");
            foreach (var f in AppInfo.Features)
            {
                Body.Controls.Add(features[f[0]]);
                var l = Say(f[2], Muted); l.Margin = new Padding(W(20), 0, 0, 4); l.MaximumSize = new Size(W(ContentWidth - 24), 0);
            }
            Say("Storage and Input language are always there. They change nothing until you ask.", Muted).Margin = new Padding(0, 10, 0, 0);
            Push("Cancel", false, Close);
            Push("Next", true, OptionsPage);
            Push("Back", false, () => FolderPage(null));
            End();
        }

        void OptionsPage()
        {
            Begin("Shortcuts and start-up");
            Say("Tick what you want. You can change this later by running this setup again.");
            Body.Controls.Add(desktop); Body.Controls.Add(menu); Body.Controls.Add(startup);
            var n = Say("The side buttons, key remaps, camera lock and Sogou guard only work while the app runs. With \"Start with Windows\" it starts quietly in the tray.", Muted);
            n.Margin = new Padding(0, 4, 0, 18);
            Say("Folder: " + o.Folder);
            Push("Cancel", false, Close);
            Push(update ? "Update" : "Install", true, Install);
            Push("Back", false, () => { if (SetupEngine.IsFirstInstall(o.Folder)) FeaturesPage(); else FolderPage(null); });
            End();
        }

        void Install()
        {
            o.Desktop = desktop.Checked; o.StartMenu = menu.Checked; o.StartWithWindows = startup.Checked;
            o.Features = SetupEngine.IsFirstInstall(o.Folder) ? features.ToDictionary(f => f.Key, f => f.Value.Checked) : null;
            if (!SetupProgram.CloseApp(this, null)) return;
            try { UseWaitCursor = true; engine.Install(o, SetupProgram.Payload(), Application.ExecutablePath); }
            catch (Exception ex) { MessageBox.Show(this, "The installation did not finish:\r\n\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            finally { UseWaitCursor = false; }
            DonePage();
        }

        void DonePage()
        {
            Begin(update ? "Updated" : "Installed");
            Say(AppInfo.Name + " is ready in " + o.Folder + ".");
            Say("To remove it later: Windows Settings > Apps > " + AppInfo.Name + " > Uninstall.", Muted);
            Body.Controls.Add(launch);
            Push("Finish", true, () =>
            {
                if (launch.Checked) Process.Start(new ProcessStartInfo(Path.Combine(o.Folder, SetupEngine.ExeName)) { WorkingDirectory = o.Folder });
                Close();
            });
            End();
        }
    }

    class UninstallForm : WizardForm
    {
        readonly string folder;
        readonly CheckBox settings;

        public UninstallForm(string folder)
        {
            this.folder = folder;
            Text = "Uninstall " + AppInfo.Name;
            ClientSize = new Size(620, 340);
            settings = Tick("Also delete my settings and logs (cannot be undone)", false);
            Begin("Uninstall " + AppInfo.Name + "?");
            Say("This removes the app from " + folder + ", its shortcuts and its start-up entry.");
            Body.Controls.Add(settings);
            Say("If you leave this box empty, your settings and logs stay in that folder, and installing there again picks them up.", Muted);
            Push("Cancel", false, Close);
            Push("Uninstall", true, Run);
            End();
        }

        void Run()
        {
            if (!SetupProgram.CloseApp(this, folder)) return;
            List<string> left;
            try
            {
                var p = Process.Start(new ProcessStartInfo(Path.Combine(folder, SetupEngine.ExeName), AppInfo.RemoveLocksArg) { UseShellExecute = false });   // the Sogou guard's locked folders
                p.WaitForExit(60000);
            }
            catch { }
            try { UseWaitCursor = true; left = new SetupEngine().Uninstall(folder, settings.Checked); }
            catch (Exception ex) { MessageBox.Show(this, "The app could not be removed:\r\n\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            finally { UseWaitCursor = false; }
            Begin(left.Count == 0 ? "Uninstalled" : "Not everything could be removed");
            if (left.Count > 0) Say("These are still in use. Close the programs that use them and uninstall again:\r\n" + string.Join("\r\n", left.Take(6).ToArray()), Bad);
            else Say(settings.Checked ? AppInfo.Name + ", its settings and its logs have been removed." : AppInfo.Name + " has been removed. Your settings and logs are still in " + folder + ".");
            Push("Close", true, Close);
            End();
        }
    }
}
