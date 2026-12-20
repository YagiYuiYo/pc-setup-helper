// Mouse malfunctions this app can recognise from normal use, and a fix for worn button switches.
// Pure logic (times in milliseconds), so tests can feed made-up mice.
using System;
using System.Collections.Generic;
using System.Linq;

namespace KPSH
{
    public enum Symptom { WheelJumps, DoubleClicks, DragDrops }

    /// <summary>Counts what a mouse does wrong. Changes nothing: it only looks.</summary>
    public class MouseHealth
    {
        public const int WheelNeeded = 300, ClicksNeeded = 200;   // enough normal use for the background check to be sure
        public const int JumpMs = 80;      // reverse steps this close to the steps around them are a worn wheel sensor: a finger needs longer to turn around
        public const int JumpRun = 3;      // a worn sensor sends up to this many wrong steps in a row
        public const int BounceMs = 35;    // nobody presses a button again this soon after letting go: a worn switch did

        public int WheelSteps, WheelJumps, Clicks, DoubleClicks, DragDrops;

        int dir, reverse; uint last;   // direction of the wheel, wrong-way steps since it last went that way, time of the last step
        readonly uint[] lastDown = new uint[2], lastUp = new uint[2];
        readonly bool[] isDown = new bool[2], seenUp = new bool[2];

        /// <summary>One wheel event. Touchpads and free-spinning wheels (steps that are not whole notches) are ignored.</summary>
        public void Wheel(int delta, uint time)
        {
            if (delta == 0 || delta % 120 != 0) return;
            int d = Math.Sign(delta);
            WheelSteps++;
            // One to three steps back and then on the old way, all without a pause: those were jumps, not the hand.
            bool close = unchecked(time - last) < JumpMs; last = time;
            if (!close) { dir = d; reverse = 0; return; }
            if (d == dir) { WheelJumps += reverse; reverse = 0; return; }
            if (++reverse > JumpRun) { dir = d; reverse = 0; }
        }

        /// <summary>Left (0) or right (1) button pressed or let go.</summary>
        public void Button(int button, bool down, uint time)
        {
            if (button < 0 || button > 1) return;
            if (down)
            {
                if (isDown[button]) return;
                isDown[button] = true;
                if (seenUp[button] && unchecked(time - lastUp[button]) < BounceMs)
                {
                    if (unchecked(lastUp[button] - lastDown[button]) > 300) DragDrops++; else DoubleClicks++;
                }
                else Clicks++;
                lastDown[button] = time;
            }
            else
            {
                if (!isDown[button]) return;
                isDown[button] = false; seenUp[button] = true; lastUp[button] = time;
            }
        }

        public bool Done { get { return WheelSteps >= WheelNeeded && Clicks >= ClicksNeeded; } }

        /// <summary>What is wrong. The background check needs a symptom at least 3 times and in 1 % of use;
        /// the short check (quick) needs it once, since a healthy mouse never does it.</summary>
        public List<Symptom> Found(bool quick)
        {
            int least = quick ? 1 : 3;
            var r = new List<Symptom>();
            if (WheelJumps >= least && (quick || WheelJumps * 100 >= WheelSteps)) r.Add(Symptom.WheelJumps);
            if (DoubleClicks >= least && (quick || DoubleClicks * 100 >= Clicks)) r.Add(Symptom.DoubleClicks);
            if (DragDrops >= least && (quick || DragDrops * 100 >= Clicks)) r.Add(Symptom.DragDrops);
            return r;
        }

        public string Save() { return string.Join(",", new[] { WheelSteps, WheelJumps, Clicks, DoubleClicks, DragDrops }.Select(n => n.ToString()).ToArray()); }

        public static MouseHealth Load(string s)
        {
            var h = new MouseHealth();
            var p = (s ?? "").Split(',');
            int[] n = new int[5];
            if (p.Length == 5) for (int i = 0; i < 5; i++) int.TryParse(p[i], out n[i]);
            h.WheelSteps = n[0]; h.WheelJumps = n[1]; h.Clicks = n[2]; h.DoubleClicks = n[3]; h.DragDrops = n[4];
            return h;
        }

        public static string Name(Symptom s)
        {
            switch (s)
            {
                case Symptom.WheelJumps: return "The wheel sometimes jumps the wrong way";
                case Symptom.DoubleClicks: return "One click sometimes counts as two";
                default: return "A held button sometimes lets go by itself";
            }
        }

        public static string Cause(Symptom s)
        {
            return s == Symptom.WheelJumps
                ? "Likely cause: dust or wear in the wheel's sensor. Blowing compressed air into the gap around the wheel can help; the fix below hides the stray steps."
                : "Likely cause: a worn switch under the button, which bounces when pressed or let go. The fix below ignores the bounce; replacing the mouse (or its switch) ends it.";
        }

        public static string Id(Symptom s) { return s == Symptom.WheelJumps ? "wheel" : s == Symptom.DoubleClicks ? "double" : "drag"; }
        public static Symptom? FromId(string id)
        {
            foreach (Symptom s in Enum.GetValues(typeof(Symptom))) if (Id(s) == id) return s;
            return null;
        }
    }

    /// <summary>Ignores the bounce of a worn button switch: a release is held back for a moment, and a press that follows
    /// within that moment means the button never really went up. Left (0) and right (1) only.</summary>
    public class ClickDebounce
    {
        public int WithinMs = MouseHealth.BounceMs;
        public int Blocked { get; private set; }
        readonly bool[] upPending = new bool[2];
        readonly int[] token = new int[2];
        readonly object gate = new object();

        /// <summary>A press. True: swallow it (the button never went up).</summary>
        public bool Down(int b)
        {
            lock (gate)
            {
                if (!upPending[b]) return false;
                upPending[b] = false; Blocked++;
                return true;
            }
        }

        /// <summary>A release: swallowed for now. Call Expire with the returned number after WithinMs to let it through.</summary>
        public int Up(int b) { lock (gate) { upPending[b] = true; return ++token[b]; } }

        /// <summary>The moment has passed. True: send the held-back release now. A later release has its own number.</summary>
        public bool Expire(int b, int number) { lock (gate) { if (!upPending[b] || token[b] != number) return false; upPending[b] = false; return true; } }
    }
}
