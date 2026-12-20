// Mouse malfunctions: made-up mice, healthy and worn, and the click debounce.
using System;
using System.Linq;

namespace KPSH.Tests
{
    public static class MouseHealthTests
    {
        // n clicks, each held for hold ms, with gap ms between letting go and the next press
        static uint Clicks(MouseHealth h, int n, uint t, int hold, int gap)
        {
            for (int i = 0; i < n; i++) { h.Button(0, true, t); t += (uint)hold; h.Button(0, false, t); t += (uint)gap; }
            return t;
        }

        public static void TestHealthyMouse()
        {
            var h = new MouseHealth(); uint t = 1000;
            for (int i = 0; i < 300; i++) h.Wheel(-120, t += 30);               // steady scrolling down
            for (int i = 0; i < 4; i++) { h.Wheel(120, t += 150); h.Wheel(120, t += 30); h.Wheel(-120, t += 150); h.Wheel(-120, t += 30); }   // real changes of direction: the finger needs a moment to turn around
            t = Clicks(h, 150, t, 90, 400);
            for (int i = 0; i < 25; i++) { t = Clicks(h, 2, t, 70, 60); t += 500; }   // fast real double clicks
            t = Clicks(h, 10, t, 900, 500);                                      // drags
            Assert.Equal(0, h.Found(false).Count + h.Found(true).Count, "a healthy mouse has nothing wrong");
            Assert.True(h.Done, "enough use to be sure");
        }

        public static void TestWornWheel()
        {
            var h = new MouseHealth(); uint t = 1000;
            for (int i = 0; i < 300; i++) { h.Wheel(-120, t += 25); if (i % 50 == 25) h.Wheel(120, t += 25); }   // a lone step back now and then
            Assert.Equal(6, h.WheelJumps, "each lone step back is a jump");
            Assert.True(h.Found(false).SequenceEqual(new[] { Symptom.WheelJumps }), "the background check finds the wheel");
            var runs = new MouseHealth(); t = 1000;
            foreach (int d in new[] { 1, 1, -1, -1, 1, 1, -1, -1, -1, 1, 1 }) runs.Wheel(120 * d, t += 16);
            Assert.Equal(5, runs.WheelJumps, "two and three wrong steps in a row are all counted");
            foreach (int d in new[] { -1, -1, -1, -1, -1 }) runs.Wheel(120 * d, t += 16);
            Assert.Equal(5, runs.WheelJumps, "more than three in a row is a new direction");
            var slow = new MouseHealth(); t = 1000;
            for (int i = 0; i < 100; i++) { slow.Wheel(-120, t += 300); if (i % 10 == 5) slow.Wheel(120, t += 300); }
            Assert.Equal(0, slow.WheelJumps, "slow back and forth is the hand");
            var pad = new MouseHealth(); t = 1000;
            foreach (int d in new[] { -30, -30, 15, -30, -30 }) pad.Wheel(d, t += 10);
            Assert.Equal(0, pad.WheelSteps, "touchpads are not counted");
        }

        public static void TestWornSwitch()
        {
            var h = new MouseHealth(); uint t = 1000;
            for (int i = 0; i < 100; i++) { t = Clicks(h, 1, t, 80, 400); if (i % 20 == 0) t = Clicks(h, 1, t - 400 + 15, 20, 400); }   // a bounce right after letting go
            Assert.Equal(5, h.DoubleClicks, "bounces after a click");
            for (int i = 0; i < 4; i++) { h.Button(0, true, t); h.Button(0, false, t + 800); h.Button(0, true, t + 810); h.Button(0, false, t + 1500); t += 2000; }
            Assert.Equal(4, h.DragDrops, "a held button that lets go for a moment");
            var f = h.Found(false);
            Assert.True(f.Contains(Symptom.DoubleClicks) && f.Contains(Symptom.DragDrops) && !f.Contains(Symptom.WheelJumps), "both switch faults, not the wheel");
            var once = new MouseHealth(); t = 1000; t = Clicks(once, 9, t, 80, 300); Clicks(once, 2, t, 20, 12);
            Assert.True(once.Found(true).Contains(Symptom.DoubleClicks) && !once.Found(false).Contains(Symptom.DoubleClicks), "the short check needs it once, the background check three times");
        }

        public static void TestSavedCheck()
        {
            var h = new MouseHealth { WheelSteps = 120, WheelJumps = 4, Clicks = 80, DoubleClicks = 1, DragDrops = 0 };
            var back = MouseHealth.Load(h.Save());
            Assert.Equal(h.Save(), back.Save(), "the background check goes on after a restart");
            Assert.Equal(0, MouseHealth.Load("rubbish").WheelSteps, "an unreadable value starts again");
            foreach (Symptom s in Enum.GetValues(typeof(Symptom))) Assert.True(MouseHealth.FromId(MouseHealth.Id(s)) == s && MouseHealth.Name(s).Length > 0, "names for " + s);
        }

        public static void TestDebounce()
        {
            var d = new ClickDebounce();
            Assert.True(!d.Down(0), "a first press goes through");
            int n = d.Up(0);
            Assert.True(d.Down(0) && d.Blocked == 1, "a press while the release is held back is the bounce: swallowed");
            int m = d.Up(0);
            Assert.True(!d.Expire(0, n), "the old moment does not let the new release through early");
            Assert.True(d.Expire(0, m) && !d.Expire(0, m), "the release goes through once");
            Assert.True(!d.Down(0), "a press after that is a new click");
            int r = d.Up(1); Assert.True(!d.Down(0), "the buttons are separate"); Assert.True(d.Expire(1, r), "right release");
        }
    }
}
