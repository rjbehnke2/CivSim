using System;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The vase's one circle, shared by the map (which paints it) and the timeline (which lays the events and the
    /// present on it): its measures, and the years it stands for. While a scenario is played the ring is its span, and
    /// closes when the time is up. In free play it is the world's whole past up to the end of this century: it closes every
    /// hundredth year, and is then drawn again with room for a hundred more.</summary>
    public static class VaseRing
    {
        /// <summary>Radii, against the bowl's: the band of keys (its middle and height), the line round it all with the events
        /// on it, and the whole with a little air.</summary>
        public const float Keys = 1.07f, KeyHeight = 0.094f, Rim = 1.153f, RimWidth = 0.0145f, Outside = 1.185f, Bead = 0.037f;

        public struct Span
        {
            public float From, To, Now;
            /// <summary>Keys in the ring, and every how many of them a year is written in place of one (0: none).</summary>
            public int Count, Every;
            public float Share(float year) { return Mathf.Clamp01((year - From) / Mathf.Max(1, To - From)); }
            public bool Holds(float year) { return year >= From && year <= To; }
            public bool IsYear(int key) { return Every > 0 && key % Every == 0; }
            public int YearOf(int key) { return Mathf.RoundToInt(From + (To - From) * key / Count); }
        }

        public static Span Of(World w)
        {
            var s = new Span { From = 0, To = 100 };
            if (w != null)
            {
                var st = w.Player.Scenario;
                s.Now = w.Season / 4f;
                if (st != null && st.Outcome == 0 && st.EndSeason > w.Season) { s.From = Mathf.Floor(st.SpanStart / 4f); s.To = Mathf.Max(s.From + 1, Mathf.Floor(st.EndSeason / 4f)); }
                else s.To = (Math.Max(0, w.Year) / 100 + 1) * 100;
            }
            // Years are written at equal steps of whole years, four to eight of them; about fifty keys in all.
            int years = Mathf.RoundToInt(s.To - s.From), parts = 0;
            foreach (int n in new[] { 5, 4, 6, 8, 7, 3 }) if (years % n == 0) { parts = n; break; }
            s.Every = parts > 0 ? Mathf.RoundToInt(50f / parts) : 0;
            s.Count = parts > 0 ? parts * s.Every : 50;
            return s;
        }

        /// <summary>The way from the middle to a share of the ring, which runs clockwise from the top (y up).</summary>
        public static Vector2 Toward(float share) { float a = share * 2 * Mathf.PI; return new Vector2(Mathf.Sin(a), Mathf.Cos(a)); }
    }
}
