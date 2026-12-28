// Name, developer and version: shared by the app and its installer (installer\ is compiled with this file only).
using System.Reflection;

// what Windows shows under Properties > Details
[assembly: AssemblyTitle(KPSH.AppInfo.Name)]
[assembly: AssemblyProduct(KPSH.AppInfo.Name)]
[assembly: AssemblyCompany(KPSH.AppInfo.Developer)]
[assembly: AssemblyCopyright("Copyright (C) 2026 " + KPSH.AppInfo.Developer + ". GPL-3.0.")]
[assembly: AssemblyVersion(KPSH.AppInfo.Version)]
[assembly: AssemblyFileVersion(KPSH.AppInfo.Version)]

namespace KPSH
{
    public static class AppInfo
    {
        public const string Name = "PC Setup Helper";
        public const string Developer = "Katherina X. Kexin";
        /// <summary>Always three numbers; changed only on a release branch (docs\RELEASING.md). The tag v + this starts a release.</summary>
        public const string Version = "1.3.0";
        public const string RepoUrl = "https://github.com/YagiYuiYo/pc-setup-helper";
        /// <summary>Named event that asks the running app to exit cleanly (the installer sets it before an update).</summary>
        public const string ExitSignal = "PCSetupHelper_Exit";
        /// <summary>Asks the app (not its window) to lift the Sogou folder locks; the uninstaller runs this before deleting the app.</summary>
        public const string RemoveLocksArg = "/remove-locks";
        /// <summary>The parts that can be switched on or off, as offered by the installer: module id, name, what it does.</summary>
        public static readonly string[][] Features = {
            new[] { "devices", "Devices", "Lists what is connected and tells you when something is plugged in. Only looks." },
            new[] { "camera", "Camera", "Focus hotkeys (Ctrl + Alt + F and Ctrl + Alt + L) and webcam image controls." },
            new[] { "mouse", "Mouse", "Choose what the extra mouse buttons do (side buttons start as Page Down / Page Up); checks the mouse for a worn wheel or button and makes up for it." },
            new[] { "keyboard", "Keyboard remaps", "Scroll Lock = mute, Pause = play / pause, Menu = next track, Insert = off." },
            new[] { "lighting", "Lighting", "Colours for the lights in the tower (ASUS motherboards). Off: they stay as they are." },
            new[] { "sogouguard", "Sogou guard", "Stops four Sogou add-ons from installing themselves. Sogou Pinyin keeps working." } };
    }
}
