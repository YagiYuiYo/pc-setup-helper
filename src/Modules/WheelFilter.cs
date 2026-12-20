// Hides the stray steps of a worn wheel sensor. Pure logic (times in milliseconds), so tests can feed made-up wheels.
// A step against the current direction is held back, never thrown away at once:
//  - in the middle of a flick the direction changes only after four such steps in a row (a worn wheel sends up to three);
//  - after a short pause the next step decides: the same way, or nothing more, means it was real;
//  - steps that turn out to be real are sent on, so a true change of direction loses nothing.
using System;

namespace KPSH
{
    public class WheelFilter
    {
        const int Notch = 120;           // what one click of a mouse wheel sends
        public const int BurstMs = 150;  // steps closer than this belong to one flick of the finger
        public const int PauseMs = 1500; // after a longer pause a new direction is accepted at once
        public const int HoldMs = 120;   // how long a held step waits for the next one
        const int InFlick = 4, AfterPause = 2;

        public int Blocked { get; private set; }
        readonly object gate = new object();
        int dir; uint last;                               // direction and time of the last step let through
        int held, heldDelta, number; uint heldTime; bool afterPause;

        /// <summary>One wheel step. True: swallow it. send is what to scroll instead now (0 = nothing).
        /// When something is held back, call Expire(Number) after HoldMs.</summary>
        public bool Step(int delta, uint time, out int send)
        {
            lock (gate)
            {
                send = 0;
                if (delta == 0) return false;
                if (delta % Notch != 0) { send = Settle(); dir = 0; return false; }   // touchpads and free-spinning wheels have no notches to jump
                if (held > 0 && unchecked(time - heldTime) > HoldMs) send = Settle();
                int d = Math.Sign(delta); uint gap = unchecked(time - last);
                if (dir == 0 || (d != dir && held == 0 && gap > PauseMs)) { dir = d; last = time; return false; }
                if (d == dir) { Drop(); last = time; return false; }   // back to the old way: what was held back was stray
                if (held == 0) afterPause = gap > BurstMs;
                held++; heldDelta += delta; heldTime = time; number++;
                if (held < (afterPause ? AfterPause : InFlick)) return true;
                send += Accept();
                return true;
            }
        }

        /// <summary>Names the step held back last.</summary>
        public int Number { get { lock (gate) return number; } }
        public bool Holding { get { lock (gate) return held > 0; } }

        /// <summary>No step followed the held one in time. Returns what to scroll now (0 = nothing).</summary>
        public int Expire(int n) { lock (gate) return held > 0 && n == number ? Settle() : 0; }

        // Nothing contradicted the held steps: real after a pause, stray at the end of a flick.
        int Settle()
        {
            if (held > 0 && afterPause) return Accept();
            Drop(); return 0;
        }

        int Accept() { int s = heldDelta; dir = Math.Sign(s); last = heldTime; held = heldDelta = 0; return s; }
        void Drop() { Blocked += held; held = heldDelta = 0; }
    }
}
