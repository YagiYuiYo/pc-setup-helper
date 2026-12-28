// Sends the looks to the lights, about 20 times a second while something moves, from one thread of its own.
// AuraOutput talks to ASUS's own interface (installed with Armoury Crate): it makes ASUS's lighting service step aside and hands the lights back.
// Writing to the controller directly does not work beside that service, which redraws its own effect hundreds of times a second (DEVLOG 2026-12-29).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace KPSH
{
    /// <summary>Lights that are set together: one connector on the motherboard, or one device.</summary>
    public class LightZone
    {
        public readonly string Key, DefaultName; public readonly int Leds;
        public LightZone(string key, string name, int leds) { Key = key; DefaultName = name; Leds = leds; }
    }

    /// <summary>A way to reach the lights. Used by one thread only.</summary>
    public interface ILightOutput
    {
        List<LightZone> Take();
        void Show(int zone, Color[] leds);
        void Release();
    }

    public class AuraOutput : ILightOutput
    {
        object sdk; readonly List<object> devices = new List<object>(); readonly List<object[]> lights = new List<object[]>(); readonly List<int[]> sent = new List<int[]>();

        public static bool Installed { get { return Type.GetTypeFromProgID("aura.sdk.1") != null; } }

        static object Get(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty | BindingFlags.InvokeMethod, null, o, args); }
        static void Put(object o, string name, object value) { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { value }); }

        /// <summary>ASUS's device types: 0x10000 is the motherboard with its plain RGB header, 0x11000 an addressable header.</summary>
        public static string NameOf(int type, string own, int count)
        {
            return type == 0x10000 ? "Motherboard and plain RGB header" : type == 0x11000 ? "Addressable header " + count : string.IsNullOrEmpty(own) ? "Light " + count : own;
        }

        public List<LightZone> Take()
        {
            devices.Clear(); lights.Clear(); sent.Clear();
            var t = Type.GetTypeFromProgID("aura.sdk.1"); if (t == null) throw new InvalidOperationException("ASUS's lighting software is not installed.");
            sdk = Activator.CreateInstance(t);
            Get(sdk, "SwitchMode");
            var zones = new List<LightZone>(); var seen = new Dictionary<int, int>();
            object all = Get(sdk, "Enumerate", 0); int n = Convert.ToInt32(Get(all, "Count"));
            for (int i = 0; i < n; i++)
            {
                object d = Get(all, "Item", i), l = Get(d, "Lights"); int type = Convert.ToInt32(Get(d, "Type")), leds = Convert.ToInt32(Get(l, "Count")), count;
                var each = new object[leds]; for (int k = 0; k < leds; k++) each[k] = Get(l, "Item", k);
                seen.TryGetValue(type, out count); seen[type] = ++count;
                devices.Add(d); lights.Add(each); sent.Add(null);
                zones.Add(new LightZone(type.ToString("X") + "-" + count, NameOf(type, Convert.ToString(Get(d, "Name")), count), leds));
            }
            return zones;
        }

        public void Show(int zone, Color[] leds)
        {
            var before = sent[zone]; var now = new int[leds.Length];
            for (int i = 0; i < leds.Length; i++)
            {
                now[i] = leds[i].R | leds[i].G << 8 | leds[i].B << 16;
                if (before == null || before[i] != now[i]) Put(lights[zone][i], "Color", now[i]);
            }
            Get(devices[zone], "Apply"); sent[zone] = now;
        }

        public void Release()
        {
            var o = sdk; sdk = null; devices.Clear(); lights.Clear(); sent.Clear();
            if (o == null) return;
            try { Get(o, "ReleaseControl", 0); } finally { Marshal.FinalReleaseComObject(o); }
        }
    }

    public class LightEngine
    {
        readonly ILightOutput output; readonly object gate = new object(); readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, LightLook> looks = new Dictionary<string, LightLook>(); readonly Dictionary<string, int> perItem = new Dictionary<string, int>();
        List<LightZone> zones = new List<LightZone>(); Thread thread; volatile bool stop, retake; bool on = true; string error; LightLook over;
        string countZone; int countLeds; DateTime countUntil;

        public const int DefaultPerItem = 16;
        /// <summary>Wait after a failure before trying again.</summary>
        public int RetryMs = 10000;
        /// <summary>The list of lights or the error changed. Raised on the engine's thread.</summary>
        public event Action Changed;

        public LightEngine(ILightOutput output) { this.output = output; }

        public bool Running { get { lock (gate) return thread != null && !stop; } }
        public string Error { get { lock (gate) return error; } }
        public List<LightZone> Zones { get { lock (gate) return new List<LightZone>(zones); } }

        public void SetLook(string zone, LightLook look) { lock (gate) looks[zone] = look.Copy(); wake.Set(); }
        /// <summary>One look for all lights in place of their own, until it is set to null.</summary>
        public void SetOverride(LightLook look) { lock (gate) over = look == null ? null : look.Copy(); wake.Set(); }
        public void SetPerItem(string zone, int leds) { lock (gate) perItem[zone] = leds; wake.Set(); }
        public void SetOn(bool v) { lock (gate) on = v; wake.Set(); }

        /// <summary>Lights the first LEDs of one zone in white and nothing else, for a few seconds: to count them by eye.</summary>
        public void ShowCount(string zone, int leds) { lock (gate) { countZone = zone; countLeds = leds; countUntil = DateTime.UtcNow.AddSeconds(6); } wake.Set(); }

        /// <summary>Takes the lights again, as after sleep.</summary>
        public void Retake() { retake = true; wake.Set(); }

        public void Start()
        {
            lock (gate)
            {
                stop = false; if (thread != null) return;   // still busy with an earlier start: it goes on
                retake = false; thread = new Thread(Run) { IsBackground = true, Name = "lights" };
                thread.SetApartmentState(ApartmentState.STA); thread.Start();
            }
        }

        /// <summary>Hands the lights back. False when that takes longer than the wait (ASUS's software needs 5 seconds to list the lights
        /// and cannot be interrupted); it is then done as soon as possible.</summary>
        public bool Stop(int waitMs)
        {
            Thread t; lock (gate) { t = thread; stop = true; }
            wake.Set(); return t == null || t.Join(waitMs);
        }

        void Report(List<LightZone> z, string e)
        {
            lock (gate) { zones = z; error = e; }
            var h = Changed; if (h != null) h();
        }

        void Run()
        {
            for (;;)
            {
                Light();
                try { output.Release(); } catch { }
                lock (gate) { if (stop) { thread = null; zones = new List<LightZone>(); error = null; return; } }
            }
        }

        void Light()
        {
            List<LightZone> mine = null; var phase = new Dictionary<string, double>(); var clock = Stopwatch.StartNew(); double last = 0;
            while (!stop)
            {
                try
                {
                    if (retake) { retake = false; if (mine != null) { mine = null; output.Release(); } }
                    if (mine == null) { mine = output.Take(); if (stop) return; Report(mine, null); }
                    double now = clock.Elapsed.TotalSeconds, step = Math.Min(1, now - last); last = now; bool moving = false;
                    for (int i = 0; i < mine.Count; i++)
                    {
                        var z = mine[i]; LightLook look; int each; bool lit; string counting; int count;
                        lock (gate)
                        {
                            if (!looks.TryGetValue(z.Key, out look)) look = new LightLook();
                            if (over != null) look = over;
                            if (!perItem.TryGetValue(z.Key, out each)) each = DefaultPerItem;
                            lit = on; counting = DateTime.UtcNow < countUntil ? countZone : null; count = countLeds;
                        }
                        double p; phase.TryGetValue(z.Key, out p); p += step / look.RoundSeconds; phase[z.Key] = p - Math.Floor(p);
                        Color[] frame;
                        if (counting != null) { frame = new Color[z.Leds]; for (int k = 0; k < frame.Length; k++) frame[k] = counting == z.Key && k < count ? Color.FromArgb(90, 90, 90) : Color.Black; }
                        else if (!lit) { frame = new Color[z.Leds]; for (int k = 0; k < frame.Length; k++) frame[k] = Color.Black; }
                        else frame = look.Frame(phase[z.Key], z.Leds, each);
                        output.Show(i, frame);
                        moving |= counting != null || lit && look.Moves;
                    }
                    wake.WaitOne(moving ? 50 : 3000);   // a still look is sent again now and then, in case something else drew over it
                }
                catch (Exception ex)
                {
                    var e = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    mine = null; try { output.Release(); } catch { }
                    Report(new List<LightZone>(), e.Message);
                    var until = DateTime.UtcNow.AddMilliseconds(RetryMs); while (!stop && !retake && DateTime.UtcNow < until) wake.WaitOne(Math.Max(1, (int)(until - DateTime.UtcNow).TotalMilliseconds));
                }
            }
        }
    }
}
