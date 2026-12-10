// Name, developer and version: shared by the app and its installer (installer\ is compiled with this file only).
namespace KPSH
{
    public static class AppInfo
    {
        public const string Name = "PC Setup Helper";
        public const string Developer = "Katherina X. Kexin";
        public const string Version = "0.2.0-dev";
        /// <summary>Named event that asks the running app to exit cleanly (the installer sets it before an update).</summary>
        public const string ExitSignal = "PCSetupHelper_Exit";
    }
}
