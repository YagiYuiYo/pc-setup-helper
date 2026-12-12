// A single wheel tick in the opposite direction arriving right after the last one is bounce from a worn sensor.
// A real change of direction sends two or more ticks, so the second one always gets through.
using System;

namespace KPSH
{
    public class WheelFilter
    {
        const int Notch = 120;   // what one click of a mouse wheel sends
        public int WithinMs = 80;
        public int Blocked { get; private set; }
        int lastDir; uint lastTime; bool pending;

        /// <summary>True when this tick should be dropped. Touchpads and free-spinning wheels send smaller steps and have no notches to bounce: they are left alone.</summary>
        public bool Drop(int delta, uint time)
        {
            if (delta == 0) return false;
            if (delta % Notch != 0) { lastDir = 0; pending = false; return false; }
            int dir = Math.Sign(delta);
            if (lastDir != 0 && dir != lastDir && !pending && unchecked(time - lastTime) < (uint)WithinMs) { pending = true; Blocked++; return true; }
            lastDir = dir; lastTime = time; pending = false; return false;
        }
    }
}
