// Lighting: finding the controllers in made-up PCs, the looks, and the engine with made-up lights.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace KPSH.Tests
{
    public static class LightingTests
    {
        static PnpRow Usb(string vidPid, string name, string bus) { return new PnpRow(@"USB\VID_" + vidPid.Replace(":", "&PID_") + @"\1234", name, bus, 0); }

        public static void TestScan()
        {
            var pc = new[] {
                Usb("0B05:19AF", "USB Composite Device", "AURA LED Controller"),
                new PnpRow(@"USB\VID_0B05&PID_19AF&MI_00\6&1", "AURA LED Controller", "", 0),     // a part of the same controller
                new PnpRow(@"BTHENUM\DEV_001122334455\7&1", "HK Aura Studio", "", 0),             // a speaker
                Usb("0B05:1234", "USB Input Device", "ROG Keyboard"), Usb("1B1C:1B3D", "USB Composite Device", "CORSAIR K55 RGB Gaming Keyboard"),
                Usb("093A:2533", "USB Composite Device", "Gaming Mouse"), Usb("0C45:636F", "USB Composite Device", "Camera 2K") };
            var found = LightScan.Find(pc, "ASUSTeK COMPUTER INC.", new[] { "ARMOURY CRATE Lite Service", "7-Zip" });
            Assert.Equal(1, found.Count, "only the light controller: " + string.Join(", ", found.Select(c => c.Name).ToArray()));
            Assert.True(found[0].Name == "AURA LED Controller" && found[0].Maker == "ASUS" && found[0].VidPid == "0B05:19AF", "name and maker");
            Assert.Equal("Armoury Crate (installed)", found[0].SoftwareText, "software");
            Assert.Equal("Armoury Crate (available)", LightScan.Find(pc, "", new string[0])[0].SoftwareText, "software not installed");
            Assert.Equal(0, LightScan.Find(new PnpRow[0], null, new string[0]).Count, "a laptop without lights");
        }

        public static void TestScanOtherMakers()
        {
            var chip = new[] { Usb("048D:5702", "USB Input Device", "ITE Device") };
            Assert.Equal("GIGABYTE", LightScan.Find(chip, "Gigabyte Technology Co., Ltd.", new string[0])[0].Maker, "this chip on a GIGABYTE board");
            Assert.Equal(0, LightScan.Find(chip, "LENOVO", new string[0]).Count, "the same chip elsewhere is something else");
            Assert.Equal("MSI Center (available)", LightScan.Find(new[] { Usb("1462:7D25", "USB Input Device", "MYSTIC LIGHT") }, "Micro-Star International Co., Ltd.", new string[0])[0].SoftwareText, "MSI");
            Assert.Equal("Corsair", LightScan.Find(new[] { Usb("1B1C:0C10", "USB Input Device", "Commander PRO") }, "", new string[0])[0].Maker, "a fan hub");
            var unknown = LightScan.Find(new[] { Usb("1A86:FE07", "USB Input Device", "ARGB LED controller") }, "", new string[0])[0];
            Assert.True(unknown.App == null && unknown.SoftwareText == "Not known" && unknown.Name == "ARGB LED controller", "an unknown maker is said to be unknown");
            var broken = LightScan.Find(new[] { new PnpRow(@"USB\VID_1E71&PID_2006\1", "NZXT", "", 28) }, "", new string[0])[0];
            Assert.Equal("Problem (code 28)", broken.DriverText, "driver missing");
        }

        public static void TestLookIsKept()
        {
            var l = new LightLook { Mode = LightMode.Moving, Speed = 7, Brightness = 45, Colours = new List<Color> { Color.FromArgb(255, 0, 16), Color.FromArgb(0, 128, 255) } };
            Assert.Equal("Moving|FF0010,0080FF|7|45", l.ToString(), "in the settings");
            Assert.Equal(l.ToString(), LightLook.Parse(l.ToString()).ToString(), "and back");
            Assert.Equal(new LightLook().ToString(), LightLook.Parse(null).ToString(), "nothing kept yet");
            Assert.Equal(new LightLook().ToString(), LightLook.Parse("nonsense|zz,12|x|").ToString(), "damaged settings");
            var wild = LightLook.Parse("9|FF0000|99|0"); Assert.True(wild.Mode == LightMode.Single && wild.Speed == 10 && wild.Brightness == 5, "out of range");
        }

        public static void TestFrames()
        {
            var one = LightLook.Parse("Single|C80000|5|50").Frame(0.3, 4, 13);
            Assert.True(one.Length == 4 && one.All(c => c.R == 100 && c.G == 0 && c.B == 0), "one colour at half brightness");
            var cycle = LightLook.Parse("Cycle|C80000|5|100");
            Assert.True(cycle.Frame(0, 3, 13).All(c => c.ToArgb() == Color.FromArgb(255, 0, 0).ToArgb()) && cycle.Frame(1 / 3.0, 3, 13).All(c => c.G == 255 && c.B == 0 && c.R <= 1), "the cycle starts red and is green after a third");
            var move = LightLook.Parse("Moving|FF0000,0000FF|5|100"); var f = move.Frame(0, 26, 13);
            Assert.True(f[0].R == 255 && f[0].B == 0 && f[6].B > 200 && f[7].B > 200, "from the first colour to the second");
            Assert.True(Enumerable.Range(0, 13).All(i => f[i] == f[i + 13]), "the second fan shows the same as the first");
            var g = move.Frame(3 / 13.0, 13, 13); Assert.True(Enumerable.Range(0, 10).All(i => Math.Abs(g[i].R - f[i + 3].R) <= 1), "the pattern moves along");
            Assert.True(move.Frame(0.999999, 13, 13)[0].R > 250, "no jump at the end of a round");
            Assert.True(LightLook.Parse("Moving|FF0000|5|100").Frame(0.5, 1, 1)[0].R == 0, "a single colour fades to dark");
            Assert.True(LightLook.Parse("Moving||10|100").RoundSeconds < LightLook.Parse("Moving||1|100").RoundSeconds, "10 is faster than 1");
        }

        public static void TestRainbow()
        {
            var look = LightLook.Parse("Rainbow|C80000|5|100"); Assert.True(look.Mode == LightMode.Rainbow && look.ToString() == "Rainbow|C80000|5|100" && look.Moves && !look.UsesColours, "kept in the settings");
            var f = look.Frame(0, 24, 12);
            Assert.True(f[0].ToArgb() == Color.Red.ToArgb() && f[4].G == 255 && f[4].R <= 1 && f[8].B == 255 && f[8].G <= 1, "red, green and blue at once, a third apart");
            Assert.True(f.Take(12).Distinct().Count() == 12 && Enumerable.Range(0, 12).All(i => f[i] == f[i + 12]), "every LED its own colour, and the same on the next fan");
            var g = look.Frame(0.25, 12, 12); Assert.True(Enumerable.Range(0, 9).All(i => Math.Abs(g[i].R - f[i + 3].R) <= 1 && Math.Abs(g[i].G - f[i + 3].G) <= 1), "it moves along");
        }

        class MadeUpLights : ILightOutput
        {
            public int Takes, Releases, Frames, FailTakes, TakeMs; public bool FailShow; public readonly Dictionary<int, Color[]> Now = new Dictionary<int, Color[]>();
            public List<LightZone> Take() { Takes++; Thread.Sleep(TakeMs); if (FailTakes > 0) { FailTakes--; throw new InvalidOperationException("no answer"); } return new List<LightZone> { new LightZone("a", "Fans", 13), new LightZone("b", "Strip", 5) }; }
            public void Show(int zone, Color[] leds) { if (FailShow) { FailShow = false; throw new InvalidOperationException("gone"); } lock (Now) { Frames++; Now[zone] = leds; } }
            public void Release() { Releases++; }
            public Color[] At(int zone) { lock (Now) { Color[] c; return Now.TryGetValue(zone, out c) ? c : new Color[0]; } }
        }

        static void Until(Func<bool> done, string what)
        {
            for (int i = 0; i < 300 && !done(); i++) Thread.Sleep(10);
            Assert.True(done(), what);
        }

        public static void TestEngine()
        {
            var lights = new MadeUpLights(); var e = new LightEngine(lights);
            e.SetLook("a", LightLook.Parse("Single|FF0000|5|100")); e.SetLook("b", LightLook.Parse("Single|0000FF|5|100"));
            Thread.Sleep(30); Assert.Equal(0, lights.Takes, "nothing is touched before it is switched on");
            e.Start(); e.Start();
            try
            {
                Until(() => lights.At(1).Length == 5, "both groups are lit");
                Assert.True(lights.At(0).All(c => c.R == 255 && c.B == 0) && lights.At(1).All(c => c.B == 255 && c.R == 0), "each group its own colour");
                Thread.Sleep(200); int still = lights.Frames; Thread.Sleep(300); Assert.True(lights.Frames - still <= 2, "a still look is not sent over and over");
                e.SetLook("a", LightLook.Parse("Single|00FF00|5|100")); Until(() => lights.At(0)[0].G == 255, "a new colour shows at once");
                e.SetOn(false); Until(() => lights.At(0).All(c => c.G == 0) && lights.At(1).All(c => c.B == 0), "lights off is dark");
                e.ShowCount("a", 3); Until(() => lights.At(0).Count(c => c.R > 0) == 3 && lights.At(1).All(c => c.R == 0), "counting lights the first three of one group");
            }
            finally { e.Stop(3000); }
            Assert.True(lights.Takes == 1 && lights.Releases == 1 && !e.Running, "taken once and handed back once");
            e.Stop(3000); Assert.Equal(1, lights.Releases, "stopping twice does nothing");
        }

        public static void TestEngineRecovers()
        {
            var lights = new MadeUpLights { FailTakes = 1 }; var e = new LightEngine(lights) { RetryMs = 50 }; string first = null; e.Changed += () => { if (first == null) first = e.Error ?? "fine"; };
            e.Start();
            try
            {
                Until(() => lights.At(1).Length == 5, "it tries again after a failure"); Assert.Equal("no answer", first, "and says what was wrong");
                Assert.True(e.Error == null && e.Zones.Count == 2, "the error is gone");
                lights.FailShow = true; e.SetOn(true); Until(() => lights.Takes == 3 && e.Zones.Count == 2, "the lights are taken again when they stop answering");
                e.Retake(); Until(() => lights.Takes == 4, "and after sleep");
            }
            finally { e.Stop(3000); }
        }

        public static void TestSwitchedOffWhileReaching()
        {
            var lights = new MadeUpLights { TakeMs = 300 }; var e = new LightEngine(lights);
            e.Start(); Until(() => lights.Takes == 1, "reaching the lights");
            Assert.True(!e.Stop(20) && !e.Running, "switching off does not wait for the lights to answer");
            Until(() => lights.Releases == 1, "they are handed back as soon as they do"); Assert.Equal(0, lights.Frames, "and nothing was shown");
            e.Start(); Until(() => lights.Takes == 2, "on again"); e.Stop(20); e.Start();
            Until(() => lights.At(1).Length == 5, "off and on in a hurry ends with the lights on");
            Assert.True(e.Running && e.Stop(3000) && lights.Takes == lights.Releases, "every time they are taken they are handed back");
        }

        public static void TestAppLooks()
        {
            var apps = new List<AppLook> { new AppLook { Exe = "chrome.exe", Name = "Google Chrome", Look = LightLook.Parse("Rainbow|FF0000|4|60") }, new AppLook { Exe = "a, b;c=d.exe", Name = "What*is? this", On = false } };
            string kept = AppLook.Write(apps); var back = AppLook.Read(kept);
            Assert.True(back.Count == 2 && back[0].On && back[0].Name == "Google Chrome" && back[0].Look.ToString() == "Rainbow|FF0000|4|60", "kept: " + kept);
            Assert.True(back[1].Exe == "a, b;c=d.exe" && back[1].Name == "Whatis this" && !back[1].On, "unusual names");
            Assert.True(AppLook.Read(null).Count == 0 && AppLook.Read("").Count == 0 && AppLook.Read("x?y*z?*a*1*Single").Count == 0, "nothing or damaged");
            Assert.Equal(1, AppLook.Read(kept.Split('?')[0] + "?" + kept.Split('?')[0]).Count, "the same app twice");
            Assert.True(AppLook.Find(back, "CHROME.EXE") == back[0] && AppLook.Find(back, "") == null && AppLook.Find(back, null) == null, "capitals do not matter");
            Assert.Equal("game", AppLook.NameFor("", "game.exe"), "no description"); Assert.Equal("game", AppLook.NameFor(null, "game.exe"), "no version information");
            Assert.True(AppLook.NameFor("A program with a very long description that goes on and on", "x.exe") == "A program with a very long", "long names end at a word: " + AppLook.NameFor("A program with a very long description that goes on and on", "x.exe"));
        }

        public static void TestSwitchingPastAnApp()
        {
            var s = new SteadyApp(); Assert.True(s.Feed(null, 0) == null, "nothing yet"); Assert.Equal("a", s.Feed("a", 0), "the first one counts at once");
            Assert.Equal("a", s.Feed("b", 1000), "just arrived"); Assert.Equal("a", s.Feed("c", 1250), "switched past b"); Assert.Equal("a", s.Feed("c", 1600), "not long enough");
            Assert.Equal("a", s.Feed(null, 1700), "nothing in front for a moment"); Assert.Equal("c", s.Feed("C", 1750).ToLower(), "stayed there");
            s.Forget(); Assert.Equal("d", s.Feed("d", 1800), "after a break it starts again");
        }

        public static void TestAppLookOnTheLights()
        {
            var lights = new MadeUpLights(); var e = new LightEngine(lights);
            e.SetLook("a", LightLook.Parse("Single|FF0000|5|100")); e.SetLook("b", LightLook.Parse("Single|0000FF|5|100")); e.Start();
            try
            {
                Until(() => lights.At(1).Length == 5, "lit"); e.SetOverride(LightLook.Parse("Single|00FF00|5|100"));
                Until(() => lights.At(0)[0].G == 255 && lights.At(1)[0].G == 255 && lights.At(0)[0].R == 0, "both groups show the app's look");
                e.SetOn(false); Until(() => lights.At(0)[0].G == 0 && lights.At(1)[0].G == 0, "lights off stays dark"); e.SetOn(true);
                e.SetOverride(null); Until(() => lights.At(0)[0].R == 255 && lights.At(1)[0].B == 255, "each group has its own colour again");
            }
            finally { e.Stop(3000); }
        }

        public static void TestNames()
        {
            Assert.Equal("Addressable header 2", AuraOutput.NameOf(0x11000, "AddressableStrip 2", 2), "a header");
            Assert.Equal("Motherboard and plain RGB header", AuraOutput.NameOf(0x10000, "Mainboard_Master", 1), "the board");
            Assert.True(AuraOutput.NameOf(0x20000, "Graphics card", 1) == "Graphics card" && AuraOutput.NameOf(0x20000, "", 1) == "Light 1", "anything else keeps its own name");
        }
    }
}
