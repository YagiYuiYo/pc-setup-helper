// What the lights should show: a look (mode, colours, speed, brightness), and the colour of every LED at one moment.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace KPSH
{
    public enum LightMode { Single, Cycle, Moving, Rainbow }

    public class LightLook
    {
        public const int MostColours = 6;
        public LightMode Mode = LightMode.Single;
        public List<Color> Colours = new List<Color> { Color.FromArgb(110, 70, 200) };
        public int Speed = 4;           // 1 (slow) to 10
        public int Brightness = 80;     // 5 to 100 %

        public LightLook Copy() { return Parse(ToString()); }

        /// <summary>As kept in the settings: "Moving|FF0000,0000FF|4|80".</summary>
        public override string ToString()
        {
            return Mode + "|" + string.Join(",", Colours.Select(Hex).ToArray()) + "|" + Speed + "|" + Brightness;
        }

        /// <summary>Anything missing or damaged in the settings falls back to its default.</summary>
        public static LightLook Parse(string text)
        {
            var look = new LightLook(); var p = (text ?? "").Split('|'); LightMode mode; int n;
            if (Enum.TryParse(p[0], true, out mode) && Enum.IsDefined(typeof(LightMode), mode)) look.Mode = mode;
            if (p.Length > 1)
            {
                var c = p[1].Split(',').Where(IsHex).Select(FromHex).Take(MostColours).ToList();
                if (c.Count > 0) look.Colours = c;
            }
            if (p.Length > 2 && int.TryParse(p[2], out n)) look.Speed = Math.Max(1, Math.Min(10, n));
            if (p.Length > 3 && int.TryParse(p[3], out n)) look.Brightness = Math.Max(5, Math.Min(100, n));
            return look;
        }

        static string Hex(Color c) { return c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        static bool IsHex(string s) { int n; return s.Length == 6 && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n); }
        static Color FromHex(string s) { int n = int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture); return Color.FromArgb(n >> 16, n >> 8 & 255, n & 255); }

        /// <summary>The look uses the chosen colours (the others go through all colours).</summary>
        public bool UsesColours { get { return Mode == LightMode.Single || Mode == LightMode.Moving; } }
        public bool Moves { get { return Mode != LightMode.Single; } }

        /// <summary>Seconds for one full round: 24 at speed 1 down to 1.5 at speed 10.</summary>
        public double RoundSeconds { get { return 24 * Math.Pow(1.5 / 24, (Speed - 1) / 9.0); } }

        /// <summary>The colour of every LED. phase: how far the round is, 0 to 1. perItem: LEDs in one fan or strip, after which the pattern repeats.</summary>
        public Color[] Frame(double phase, int leds, int perItem)
        {
            var frame = new Color[leds]; perItem = Math.Max(1, perItem);
            for (int i = 0; i < leds; i++)
            {
                double at = (double)(i % perItem) / perItem + phase;
                frame[i] = Dim(Mode == LightMode.Single ? Colours[0] : Mode == LightMode.Cycle ? Hue(phase) : Mode == LightMode.Rainbow ? Hue(at) : Blend(at));
            }
            return frame;
        }

        Color Dim(Color c) { return Color.FromArgb(c.R * Brightness / 100, c.G * Brightness / 100, c.B * Brightness / 100); }

        // Goes from colour to colour and back to the first. One colour alone fades to dark and back.
        Color Blend(double at)
        {
            var c = Colours.Count > 1 ? Colours : new List<Color> { Colours[0], Color.Black };
            at = (at - Math.Floor(at)) * c.Count; int k = (int)at % c.Count; double f = at - Math.Floor(at);
            Color a = c[k], b = c[(k + 1) % c.Count];
            return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * f), (int)Math.Round(a.G + (b.G - a.G) * f), (int)Math.Round(a.B + (b.B - a.B) * f));
        }

        static Color Hue(double at)
        {
            double h = (at - Math.Floor(at)) * 6; int up = (int)Math.Round(255 * (h - Math.Floor(h))), down = 255 - up;
            switch ((int)h % 6)
            {
                case 0: return Color.FromArgb(255, up, 0);
                case 1: return Color.FromArgb(down, 255, 0);
                case 2: return Color.FromArgb(0, 255, up);
                case 3: return Color.FromArgb(0, down, 255);
                case 4: return Color.FromArgb(up, 0, 255);
                default: return Color.FromArgb(255, 0, down);
            }
        }
    }
}
