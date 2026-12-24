using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The night sky's timeline: the population as an area over the years, a dot for each great event on its foot,
    /// the present as an upright line, and years and a key below.</summary>
    public sealed class NightSkyTimeline : SkinTimeline
    {
        const float Left = 6, Right = 14, Top = 16, Base = 46, Gap = 9;

        public NightSkyTimeline()
        {
            for (int k = 0; k < KindNames.Length; k++)
            {
                var l = Text("timeline-key", KindNames[k]);
                l.style.left = Left + 14 + k * 160;
                l.style.bottom = 5;
            }
        }

        float X(float year) { return Left + (year - FromYear) / (ToYear - FromYear) * Math.Max(1, contentRect.width - Left - Right); }
        float BaseY { get { return contentRect.height - Base; } }

        protected override Vector2 PlaceOf(Mark m) { return new Vector2(X(m.Year), BaseY); }

        protected override void Arrange()
        {
            int step = YearStep(contentRect.width / 60);
            for (int y = (FromYear + step - 1) / step * step; y <= ToYear; y += step)
            {
                var l = Note("timeline-tick", y.ToString(CultureInfo.InvariantCulture));
                l.style.left = X(y) - 4 * l.text.Length;
                l.style.top = BaseY + 4;
            }
            Thin(m => Mathf.RoundToInt(X(m.Year) / Gap));
        }

        static float Radius(Mark m) { return 2.5f + Mathf.Min(3f, (float)m.Weight * 0.45f); }

        protected override void Draw(Painter2D p)
        {
            float y0 = BaseY, h = Math.Max(1, y0 - Top);
            if (People.Count > 1)
            {
                float min = float.MaxValue, max = 0;
                foreach (var s in People) { min = Math.Min(min, s.people); max = Math.Max(max, s.people); }
                float lo = min * 0.85f, span = Math.Max(1, max - lo);
                Func<int, Vector2> at = i => new Vector2(X(People[i].year), y0 - (People[i].people - lo) / span * h);
                var c = Palette.People;
                p.fillColor = new Color(c.r, c.g, c.b, 0.07f);
                p.BeginPath();
                p.MoveTo(new Vector2(at(0).x, y0));
                for (int i = 0; i < People.Count; i++) p.LineTo(at(i));
                p.LineTo(new Vector2(at(People.Count - 1).x, y0));
                p.ClosePath();
                p.Fill();
                p.strokeColor = c; p.lineWidth = 1.5f;
                p.BeginPath();
                p.MoveTo(at(0));
                for (int i = 1; i < People.Count; i++) p.LineTo(at(i));
                p.Stroke();
            }
            Line(p, new Vector2(Left, y0), new Vector2(contentRect.width - Right, y0), 1, Palette.TimeAxis);
            for (int i = 0; i < Shown.Count; i++) Dot(p, PlaceOf(Shown[i]), Radius(Shown[i]) + (i == Hovered ? 2 : 0), ColorOf(Shown[i]));
            for (int k = 0; k < KindNames.Length; k++) Dot(p, new Vector2(Left + 5 + k * 160, contentRect.height - 14), 4, Palette.Events[k]);
            float nx = X(NowYear);
            Line(p, new Vector2(nx, Top - 4), new Vector2(nx, y0 + 5), 2, Palette.Now);
            Dot(p, new Vector2(nx, Top - 4), 4.5f, Palette.Now);
        }
    }
}
