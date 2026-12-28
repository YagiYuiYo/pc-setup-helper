// PC Setup Helper (developed by Katherina X. Kexin) - entry point. The list of modules is below: add yours there.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace KPSH
{
    static class Program
    {
        static MainForm form;

        [STAThread]
        static void Main(string[] args)
        {
            if (Array.Exists(args, a => a.Equals(AppInfo.RemoveLocksArg, StringComparison.OrdinalIgnoreCase))) { SogouGuardModule.UnlockAll(); return; }
            bool first;
            using (var mutex = new Mutex(true, "PCSetupHelper_SingleInstance", out first))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "PCSetupHelper_Show"))
            using (var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, AppInfo.ExitSignal))   // set by the installer
            {
                if (!first)
                {
                    string other = OtherCopy();
                    if (other == null) showSignal.Set();       // already running: bring its window up instead
                    else if (!Tray(args))
                        MessageBox.Show("Another copy of PC Setup Helper is running from\r\n" + other + "\r\n\r\nOnly one can run at a time. Exit it first (right-click its tray icon > Exit), then start this copy again.", App.Title);
                    return;
                }

                Native.LetWindowsScale();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Paths.Ensure(); Settings.Load(); Log.Rotate();
                CrashReporter.Show = CrashDialog.Display; CrashReporter.Install();
                Log.Info("app", "started (version " + App.Version + ")");

                App.Ui = new Control(); App.Ui.CreateControl(); var h = App.Ui.Handle;

                Startup.Refresh();   // starting with Windows is the user's choice (installer or Settings & logs)

                // ===== MODULES (order = order in the menu). Add your own here. =====
                App.Modules.Add(new CameraModule());
                App.Modules.Add(new MouseModule());
                App.Modules.Add(new KeyboardModule());
                App.Modules.Add(new LanguageModule());
                App.Modules.Add(new DevicesModule());
                App.Modules.Add(new LightingModule());
                App.Modules.Add(new StorageModule());
                App.Modules.Add(new SogouGuardModule());
                if (Paths.IsDevCopy) App.Modules.Add(new TemplateModule());   // how to add a module: needs the source
                // ===================================================================

                Hooks.Start();
                var parts = new List<string>(); foreach (var m in App.Modules) if (m.CanDisable && !(m is LightingModule)) parts.Add(m.Id);   // newer than those versions: starts off
                Settings.KeepEarlierDefaults(parts);
                foreach (var m in App.Modules) m.Init();

                form = new MainForm();
                MainForm.ExitApp = Exit;
                SetupTray();

                var waiter = new Thread(() => { while (true) { showSignal.WaitOne(); App.OnUi(() => form.ShowWindow()); } });
                waiter.IsBackground = true; waiter.Start();
                var exiter = new Thread(() => { exitSignal.WaitOne(); App.OnUi(Exit); });
                exiter.IsBackground = true; exiter.Start();

                if (!Tray(args)) form.Show();
                App.OpenAbout = () => { form.ShowAbout(); form.ShowWindow(); };
                App.OnUi(CrashReporter.Started);
                Updates.Start();
                Application.Run();
            }
        }

        static bool Tray(string[] args) { return Array.Exists(args, a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase)); }

        /// <summary>The path of a running copy that is not this exe, or null.</summary>
        static string OtherCopy()
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(AppInfo.Name))
                try { string f = p.MainModule.FileName; if (!f.Equals(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return f; } catch { }
            return null;
        }

        static void SetupTray()
        {
            var tray = new NotifyIcon { Icon = AppIcon.Make(Theme.Accent), Text = App.Title, Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("Open PC Setup Helper", null, delegate { form.ShowWindow(); }) { Font = Theme.Bold });
            menu.Items.Add(new ToolStripSeparator());
            foreach (var m in App.Modules) foreach (var it in m.TrayItems()) menu.Items.Add(it);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit (everything back to normal)", null, delegate { Exit(); }));
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) form.ShowWindow(); };
            tray.BalloonTipClicked += delegate { App.NoticeClicked(); };
            App.Tray = tray;
        }

        static void Exit()
        {
            Log.Info("app", "exit");
            foreach (var m in App.Modules) { try { m.Shutdown(); } catch { } }
            Hooks.Stop();
            if (App.Tray != null) App.Tray.Visible = false;
            form.AllowClose(); form.Close();
            Application.Exit();
        }
    }
}
