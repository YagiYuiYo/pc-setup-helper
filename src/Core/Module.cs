// The building block of the app. Every feature is a module: copy Modules\TemplateModule.cs to make a new one.
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace KPSH
{
    public abstract class ModuleBase
    {
        /// <summary>Short unique key, used for settings (e.g. "camera").</summary>
        public abstract string Id { get; }
        /// <summary>Name shown in the left menu.</summary>
        public abstract string Title { get; }
        /// <summary>One line shown under the page title and on the Overview.</summary>
        public abstract string Summary { get; }
        /// <summary>Icon from the Windows "Segoe MDL2 Assets" font.</summary>
        public virtual string Glyph { get { return ""; } }
        /// <summary>False for information pages that have nothing to switch off.</summary>
        public virtual bool CanDisable { get { return true; } }
        /// <summary>Whether a new PC starts with this on. Only for parts that change nothing by themselves.</summary>
        protected virtual bool DefaultEnabled { get { return false; } }

        bool enabled;
        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) return;
                enabled = value; Settings.Set(Id + ".enabled", value);
                try { if (value) OnEnable(); else OnDisable(); } catch (Exception ex) { Log.Error(Id, "switch", ex); }
                Log.Info(Id, value ? "switched on" : "switched off");
                App.RaiseStatusChanged();
            }
        }

        public void Init()
        {
            enabled = !CanDisable || Settings.GetBool(Id + ".enabled", DefaultEnabled);
            try { OnInit(); if (enabled) OnEnable(); } catch (Exception ex) { Log.Error(Id, "start", ex); }
        }

        protected virtual void OnInit() { }
        protected virtual void OnEnable() { }
        protected virtual void OnDisable() { }
        public virtual void Shutdown() { }
        /// <summary>One-line live status for the Overview page.</summary>
        public virtual string Status { get { return Enabled ? "On" : "Off"; } }
        /// <summary>Extra tray-menu entries (optional).</summary>
        public virtual IEnumerable<ToolStripItem> TrayItems() { return new ToolStripItem[0]; }
        /// <summary>Builds this module's page. Called once, the first time the page is opened.</summary>
        public abstract Control CreatePage();
    }

    public static class App
    {
        public const string Name = AppInfo.Name;
        public const string Developer = AppInfo.Developer;
        public const string Version = AppInfo.Version;
        /// <summary>Window and tray title: says so when this is the development copy.</summary>
        public static readonly string Title = Name + (Paths.IsDevCopy ? " (development copy)" : "");
        public static readonly List<ModuleBase> Modules = new List<ModuleBase>();
        public static NotifyIcon Tray;
        public static Control Ui;                 // used to run code on the UI thread
        public static event Action StatusChanged;

        public static void RaiseStatusChanged() { var h = StatusChanged; if (h != null) h(); }

        /// <summary>Opens the window on Settings & logs > About. Set by Program.</summary>
        public static Action OpenAbout = delegate { };
        static Action noticeClicked;

        public static void Notify(string text) { Notify(text, null); }

        /// <summary>A Windows notification; clicked (may be null) runs if the user clicks it.</summary>
        public static void Notify(string text, Action clicked)
        {
            noticeClicked = clicked;
            if (Tray != null) Tray.ShowBalloonTip(2500, Name, text, ToolTipIcon.None);
        }
        public static void NoticeClicked() { var a = noticeClicked; if (a != null) a(); }

        public static void OnUi(Action a)
        {
            if (Ui != null && Ui.IsHandleCreated) Ui.BeginInvoke(a); else a();
        }

        public static T Get<T>() where T : ModuleBase
        {
            foreach (var m in Modules) { var t = m as T; if (t != null) return t; }
            return null;
        }
    }
}
