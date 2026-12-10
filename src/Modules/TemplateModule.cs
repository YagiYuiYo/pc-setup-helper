// PC Setup Helper - TEMPLATE for your own module. To add a feature:
//   1. Copy this file in the same folder and rename it, e.g. MyIdeaModule.cs
//   2. Rename the class below (e.g. MyIdeaModule) and change Id / Title / Summary / Glyph
//   3. Put your logic in OnEnable / OnDisable and your page in CreatePage
//   4. Add one line to src\Program.cs:   App.Modules.Add(new MyIdeaModule());
//   5. Close the app (tray icon > Exit), double-click build.bat, start the app again.
// Useful helpers: Settings.Get/Set, Log.Info, App.Notify, Hooks.AddKeyHandler / AddMouseHandler, HotkeyWindow, PageBuilder.
using System;
using System.Windows.Forms;

namespace KPSH
{
    public class TemplateModule : ModuleBase
    {
        public override string Id { get { return "template"; } }
        public override string Title { get { return "+ Your next module"; } }
        public override string Summary { get { return "A ready-made empty slot for your own feature. This page explains how to add one."; } }
        public override string Glyph { get { return ""; } }
        public override bool CanDisable { get { return false; } }

        int clicks;

        public override string Status { get { return "Empty slot for future features"; } }

        public override Control CreatePage()
        {
            var p = new PageBuilder();
            p.Header(Title, Summary);
            p.Section("How to add a feature");
            p.Note("1.  Open the app folder (Settings & logs > Open app folder) and go to src\\Modules.\n" +
                   "2.  Copy TemplateModule.cs and rename the copy, e.g. MyIdeaModule.cs. Inside, rename the class and change Id, Title, Summary.\n" +
                   "3.  Write what the feature does in OnEnable / OnDisable, and what its page shows in CreatePage.\n" +
                   "4.  In src\\Program.cs add:  App.Modules.Add(new MyIdeaModule());\n" +
                   "5.  Exit the app from the tray, double-click build.bat, then start the app again. Your page appears in the left menu.\n" +
                   "Or simply ask Claude to write the module for you and drop the file in.");
            p.Section("Building blocks you can use");
            p.Note("A switch:  p.Toggle(\"Label\", \"Description\", value, v => ...)\n" +
                   "Buttons:  p.Buttons(\"Text\", (Action)SomeMethod)\n" +
                   "Live text:  p.Live(() => \"text that updates every second\", null)\n" +
                   "A table:  p.Table(columns, widths, height)\n" +
                   "A global hotkey:  new HotkeyWindow().Register(HotkeyWindow.CTRL | HotkeyWindow.ALT, Keys.K, MyAction)  - check the Keyboard & hotkeys page for free combinations first.\n" +
                   "A remembered setting:  Settings.Set(\"myidea.option\", true) / Settings.GetBool(\"myidea.option\", false)");
            p.Section("Try it");
            var l = p.Live(() => "Demo button pressed " + clicks + " times", null);
            p.Buttons("Demo button", (Action)(() => { clicks++; Log.Info(Id, "demo click " + clicks); }));
            p.Section("Test the crash reports");
            p.Note("The first button causes an error the app survives. The second one closes the app; the report appears at the next start.");
            p.Buttons("Cause an error", (Action)(() => App.OnUi(() => { throw new InvalidOperationException("Test error. File C:\\Users\\someone\\example.txt"); })),
                      "Crash the app", (Action)(() => new System.Threading.Thread(() => { throw new InvalidOperationException("Test crash"); }).Start()));
            return p.Panel;
        }
    }
}
