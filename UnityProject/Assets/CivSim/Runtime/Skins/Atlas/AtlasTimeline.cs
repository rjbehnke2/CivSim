using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The atlas's timeline: the edge of a ruler along the foot of the page, a stroke for each year (or few), a red
    /// pointer at the present, and under it a dot for each great event, the greatest with a few words.</summary>
    public sealed class AtlasTimeline : SkinTimeline
    {
        const float Side = 20, DotY = 47, WordsY = 55, Gap = 9, Letter = 6.4f;

        /// <summary>A few words for an event ("Plague in Kelford"), or null; set by AtlasPanels.</summary>
        public Func<ulong, string> Caption;

        readonly HashSet<ulong> named = new HashSet<ulong>();
        int step = 10, small = 1;

        float X(float year) { return Side + (year - FromYear) / (ToYear - FromYear) * (contentRect.width - 2 * Side); }

        protected override Vector2 PlaceOf(Mark m) { return new Vector2(X(m.Year), DotY); }

        protected override void Arrange()
        {
            step = YearStep(contentRect.width / 110);
            small = step;
            foreach (int s in new[] { 1, 2, 5, 10, 20, 50, 100 }) if (step % s == 0 && X(FromYear + s) - X(FromYear) >= 4) { small = s; break; }
            float now = X(NowYear);
            for (int y = (FromYear + step - 1) / step * step; y <= ToYear; y += step)
            {
                float x = X(y);
                if (Mathf.Abs(x - now) < 24) continue; // the pointer's word stands there
                Place(Note("timeline-tick", y.ToString(CultureInfo.InvariantCulture)), x, 60, 16);
            }
            Place(Note("atlas-now", "now"), now, 60, 22);

            Thin(m => Mathf.RoundToInt(X(m.Year) / Gap));
            Shown.Sort((a, b) => a.Weight != b.Weight ? b.Weight.CompareTo(a.Weight) : a.Id.CompareTo(b.Id));
            named.Clear();
            var taken = new List<Vector2>(); // from and to
            foreach (var m in Shown)
            {
                string words = Caption != null ? Caption(m.Id) : null;
                if (words == null) continue;
                float w = words.Length * Letter + 6, x = Mathf.Clamp(X(m.Year), w / 2 + 4, contentRect.width - w / 2 - 4);
                if (taken.Exists(t => x - w / 2 < t.y + 14 && x + w / 2 > t.x - 14)) continue;
                taken.Add(new Vector2(x - w / 2, x + w / 2));
                Place(Note("atlas-event", words), x, w + 20, WordsY);
                named.Add(m.Id);
            }
        }

        static void Place(Label l, float x, float width, float top) { l.style.left = x - width / 2; l.style.width = width; l.style.top = top; }

        protected override void Draw(Painter2D p)
        {
            var ink = Palette.TimeAxis; var ahead = new Color(ink.r, ink.g, ink.b, 0.38f);
            for (int pass = 0; pass < 2; pass++) // strokes of one colour in one path: there are hundreds
            {
                p.strokeColor = pass == 0 ? ink : ahead; p.lineWidth = 1;
                p.BeginPath();
                for (int y = (FromYear + small - 1) / small * small; y <= ToYear; y += small)
                {
                    if (y > NowYear != (pass == 1)) continue;
                    float x = X(y);
                    p.MoveTo(new Vector2(x, 0)); p.LineTo(new Vector2(x, y % step == 0 ? 14 : y * 2 % step == 0 ? 11 : 6));
                }
                p.Stroke();
            }
            for (int i = 0; i < Shown.Count; i++)
            {
                bool big = named.Contains(Shown[i].Id);
                var c = ColorOf(Shown[i]); if (!big && i != Hovered) c.a = 0.6f;
                Dot(p, PlaceOf(Shown[i]), i == Hovered ? 6 : big ? 4 : 2.5f, c);
            }
            float n = X(NowYear);
            p.fillColor = Palette.Now;
            p.BeginPath(); p.MoveTo(new Vector2(n - 6.5f, 0)); p.LineTo(new Vector2(n + 6.5f, 0)); p.LineTo(new Vector2(n + 6.5f, 17)); p.LineTo(new Vector2(n, 25)); p.LineTo(new Vector2(n - 6.5f, 17)); p.ClosePath(); p.Fill();
        }
    }
}
