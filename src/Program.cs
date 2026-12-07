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
            bool first;
            using (var mutex = new Mutex(true, "PCSetupHelper_SingleInstance", out first))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "PCSetupHelper_Show"))
            {
                if (!first) { showSignal.Set(); return; }       // already running: bring its window up instead

                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Paths.Ensure(); Settings.Load();
                Log.Info("app", "started (version " + App.Version + ")");

                App.Ui = new Control(); App.Ui.CreateControl(); var h = App.Ui.Handle;

                // First run: replace the older stand-alone helpers and start with Windows.
                Startup.RemoveOldHelpers();
                Startup.Refresh();
                if (!Settings.GetBool("app.initialized", false)) { Startup.Enabled = true; Settings.Set("app.initialized", true); }

                // ===== MODULES (order = order in the menu). Add your own here. =====
                App.Modules.Add(new CameraModule());
                App.Modules.Add(new MouseModule());
                App.Modules.Add(new KeyboardModule());
                App.Modules.Add(new LanguageModule());
                App.Modules.Add(new DevicesModule());
                App.Modules.Add(new StorageModule());
                App.Modules.Add(new SogouGuardModule());
                App.Modules.Add(new TemplateModule());
                // ===================================================================

                Hooks.Start();
                foreach (var m in App.Modules) m.Init();

                form = new MainForm();
                MainForm.ExitApp = Exit;
                SetupTray();

                var waiter = new Thread(() => { while (true) { showSignal.WaitOne(); App.OnUi(() => form.ShowWindow()); } });
                waiter.IsBackground = true; waiter.Start();

                bool tray = Array.Exists(args, a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));
                if (!tray) form.Show();
                Application.Run();
            }
        }

        static void SetupTray()
        {
            var tray = new NotifyIcon { Icon = AppIcon.Make(Theme.Accent), Text = "PC Setup Helper", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("Open PC Setup Helper", null, delegate { form.ShowWindow(); }) { Font = Theme.Bold });
            menu.Items.Add(new ToolStripSeparator());
            foreach (var m in App.Modules) foreach (var it in m.TrayItems()) menu.Items.Add(it);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit (everything back to normal)", null, delegate { Exit(); }));
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) form.ShowWindow(); };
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
