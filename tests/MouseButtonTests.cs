// Mouse buttons: the choices, keys you pick yourself, what 1.0 users keep, touchpads, and finding the mouse's own app.
using System;
using System.Linq;

namespace KPSH.Tests
{
    public static class MouseButtonTests
    {
        public static void TestChoices()
        {
            Assert.Equal(ButtonMap.Choices.Length, ButtonMap.Choices.Select(c => c.Id).Distinct().Count(), "every choice has its own id");
            Assert.True(ButtonMap.Find("copy").Keys.SequenceEqual(new byte[] { 0x11, 0x43 }), "copy is Ctrl + C");
            Assert.True(ButtonMap.Find("pagedown").Repeat && !ButtonMap.Find("copy").Repeat, "paging repeats when held, copying does not");
            Assert.Equal(ButtonMap.Default, ButtonMap.Find("something old").Id, "an unknown setting falls back to the default");
            Assert.True(!ButtonMap.ChoicesFor(MouseBtn.Middle).Any(c => c.Id == ButtonMap.MiddleClick) && ButtonMap.ChoicesFor(MouseBtn.Back).Any(c => c.Id == ButtonMap.MiddleClick), "the middle button is not offered a middle click");
            foreach (var c in ButtonMap.Choices.Where(c => c.Keys.Length > 0)) Assert.True(!c.Keys.Contains((byte)0x7B), "no choice sends F12: " + c.Label);
        }

        public static void TestEarlierUsersKeepTheirButtons()
        {
            Assert.Equal("pagedown", ButtonMap.StartingChoice(MouseBtn.Back, true), "button 4");
            Assert.Equal("pageup", ButtonMap.StartingChoice(MouseBtn.Forward, true), "button 5");
            Assert.Equal(ButtonMap.Default, ButtonMap.StartingChoice(MouseBtn.Back, false), "switched off in 1.0");
            Assert.Equal(ButtonMap.Default, ButtonMap.StartingChoice(MouseBtn.Middle, true), "the middle button was never changed");
        }

        public static void TestKeysYouChoose()
        {
            Assert.True(ButtonMap.KeysOf("Ctrl + Shift + T").SequenceEqual(new byte[] { 0x11, 0x10, 0x54 }), "modifiers first");
            Assert.True(ButtonMap.KeysOf("Enter").SequenceEqual(new byte[] { 0x0D }), "a key alone");
            Assert.True(ButtonMap.KeysOf("Ctrl") == null && ButtonMap.KeysOf("") == null && ButtonMap.KeysOf(null) == null, "no key, no combination");
            Assert.True(ButtonMap.CustomProblem("Ctrl + Shift + T") == null && ButtonMap.CustomProblem("Win + D") == null, "allowed");
            Assert.True(ButtonMap.CustomProblem("F12") != null && ButtonMap.CustomProblem("Ctrl + F12") != null, "F12 belongs to Chrome");
            Assert.True(ButtonMap.CustomProblem("nonsense words") != null, "not a combination");
            Assert.Equal("Keys you choose (none chosen yet)", ButtonMap.Describe(MouseBtn.Back, ButtonMap.Custom, ""), "nothing chosen");
            Assert.Equal("Default (Forward)", ButtonMap.Describe(MouseBtn.Forward, ButtonMap.Default, ""), "default in words");
        }

        public static void TestTouchpadsAreNotTilts()
        {
            Assert.True(ButtonMap.IsNotch(120) && ButtonMap.IsNotch(-240), "a tilting wheel");
            Assert.True(!ButtonMap.IsNotch(0) && !ButtonMap.IsNotch(17) && !ButtonMap.IsNotch(-60), "a touchpad scrolling sideways");
        }

        public static void TestFindingTheMouseApp()
        {
            var lnk = new[] { @"S:\Start\Logitech\Uninstall Logi Options+.lnk", @"S:\Start\Logitech\Logi Options+.lnk", @"S:\Start\M618XU MOUSE\M618XU MOUSE.lnk",
                              @"S:\Start\M618XU MOUSE\\u5378\u8f7d.lnk", @"S:\Start\M618XU MOUSE\Uninstall mouse driver.lnk", @"S:\Start\Paint.lnk", @"S:\Start\Mouse Help.lnk" };
            Assert.Equal(@"S:\Start\Logitech\Logi Options+.lnk", ButtonMap.PickApp(lnk, "Logi Options+"), "the app, not its uninstaller");
            Assert.True(ButtonMap.PickApp(lnk, "Razer Synapse") == null && ButtonMap.PickApp(lnk, null) == null, "not installed");
            var m = ButtonMap.MouseShortcuts(lnk);
            Assert.True(m.Count == 1 && m[0].EndsWith("M618XU MOUSE.lnk"), "a maker's mouse app: " + string.Join(", ", m.ToArray()));
        }

        // Runs a made-up wheel through the filter as the app does: "d16" = a step down 16 ms after the last one. Returns what Windows gets.
        static string Filter(WheelFilter w, string steps)
        {
            var got = new System.Text.StringBuilder(); uint t = 1000000;
            Action<int> scroll = delta => got.Append(delta < 0 ? 'd' : 'u', Math.Abs(delta) / 120);
            foreach (var s in steps.Split(' '))
            {
                uint gap = uint.Parse(s.Substring(1)); int delta = s[0] == 'd' ? -120 : 120, send;
                if (gap > WheelFilter.HoldMs) scroll(w.Expire(w.Number));   // the app's timer
                bool swallow = w.Step(delta, t += gap, out send);
                scroll(send); if (!swallow) scroll(delta);
            }
            scroll(w.Expire(w.Number));
            return got.ToString();
        }

        public static void TestWheelFilter()
        {
            var w = new WheelFilter();
            Assert.Equal("ddddd", Filter(w, "d9999 d16 u16 d31 d16 d31"), "one wrong step is hidden"); Assert.Equal(1, w.Blocked, "and counted");
            Assert.Equal("uuuu", Filter(new WheelFilter(), "u9999 u31 d31 d0 d31 u16 u15"), "three wrong steps in a row are hidden");
            Assert.Equal("ddddd", Filter(new WheelFilter(), "d9999 d31 d31 u469 d16 d0"), "a flick that starts the wrong way after a pause");
            Assert.Equal("dd", Filter(new WheelFilter(), "d9999 d31 u16"), "a wrong step at the end of a flick");
            Assert.Equal("dduuuuu", Filter(new WheelFilter(), "d9999 d16 u30 u30 u30 u30 u30"), "a real change of direction in a flick loses nothing");
            Assert.Equal("dduuu", Filter(new WheelFilter(), "d9999 d16 u300 u30 u30"), "a real change after a pause loses nothing");
            Assert.Equal("ddud", Filter(new WheelFilter(), "d9999 d16 u300 d400"), "a single step back after a pause gets through");
            Assert.Equal("ddu", Filter(new WheelFilter(), "d9999 d16 u2000"), "after a long pause nothing is held");
        }

        public static void TestWheelFilterDetails()
        {
            var w = new WheelFilter(); int send; uint t = uint.MaxValue - 20;   // Windows' clock starts again at 0 after 49 days
            Assert.True(!w.Step(-120, t, out send) && w.Step(120, unchecked(t + 30), out send) && w.Holding, "the clock starting again changes nothing");
            int n = w.Number;
            Assert.True(w.Step(120, unchecked(t + 40), out send) && w.Expire(n) == 0 && w.Holding, "an older timer does not end a newer wait");
            Assert.True(w.Expire(w.Number) == 0 && !w.Holding && w.Expire(w.Number) == 0 && w.Blocked == 2, "a wait ends once");
            int before = w.Blocked; t = 5000; foreach (int d in new[] { 30, 12, -8, -40, 15, -3 }) Assert.True(!w.Step(d, t += 10, out send) && send == 0, "small step " + d);
            Assert.Equal(before, w.Blocked, "touchpads and free-spinning wheels are left alone");
        }

        public static void TestKeysSentByTheMouse()
        {
            var mice = new[] { @"\\?\HID#VID_093A&PID_2533&MI_00#7&1a2b&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", @"\\?\HID#VID_1234&PID_0001#6&aa&0&0000#{378de44c}" };
            Assert.True(ButtonMap.KeyFromMouse(@"\\?\HID#VID_093A&PID_2533&MI_01&Col02#7&3c4d&0&0001#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}", mice), "the keyboard part of a mouse is the mouse");
            Assert.True(ButtonMap.KeyFromMouse(@"\\?\hid#vid_093a&pid_2533&mi_01&col02#x", mice), "letters in either case");
            Assert.True(!ButtonMap.KeyFromMouse(@"\\?\HID#VID_046D&PID_C31C&MI_00#x", mice), "a separate keyboard is not");
            Assert.True(!ButtonMap.KeyFromMouse(@"\\?\ACPI#MSF0001#4&1d&0#{884b96c3}", mice) && !ButtonMap.KeyFromMouse("", mice) && !ButtonMap.KeyFromMouse(null, mice), "built-in and unnamed keyboards are not");
            Assert.True(!ButtonMap.KeyFromMouse(@"\\?\HID#VID_093A&PID_2533&MI_01#x", new string[0]), "no mouse connected");
            Assert.Equal("Page Down", ButtonMap.WatchedKey(0x22), "Page Down is watched");
            Assert.True(ButtonMap.WatchedKey(0x41) == null && ButtonMap.WatchedKey(0x0D) == null, "ordinary keys are not");
        }

        public static void TestMiceAnswer()
        {
            int buttons; bool tilt; ButtonMap.Detect(out buttons, out tilt);
            Assert.True(buttons >= 0 && buttons < 64, "a sensible number of buttons: " + buttons);
        }
    }
}
