using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The timeline of the vase: for now a plain rule with the years, the events' dots and the present.</summary>
    public sealed class GreekVaseTimeline : SkinTimeline
    {
        const float Side = 12, Gap = 9;

        float X(float year) { return Side + (year - FromYear) / (ToYear - FromYear) * (contentRect.width - 2 * Side); }
        float RuleY { get { return contentRect.height - 40; } }

        protected override Vector2 PlaceOf(Mark m) { return new Vector2(X(m.Year), RuleY - 10); }

        protected override void Arrange()
        {
            int step = YearStep(contentRect.width / 60);
            for (int y = (FromYear + step - 1) / step * step; y <= ToYear; y += step)
            {
                var l = Note("timeline-tick", y.ToString(CultureInfo.InvariantCulture));
                l.style.left = X(y) - 4 * l.text.Length;
                l.style.top = RuleY + 8;
            }
            Thin(m => Mathf.RoundToInt(X(m.Year) / Gap));
        }

        protected override void Draw(Painter2D p)
        {
            Line(p, new Vector2(Side, RuleY), new Vector2(contentRect.width - Side, RuleY), 1.5f, Palette.TimeAxis);
            int step = YearStep(contentRect.width / 60);
            for (int y = (FromYear + step - 1) / step * step; y <= ToYear; y += step) Line(p, new Vector2(X(y), RuleY), new Vector2(X(y), RuleY + 7), 1, Palette.TimeAxis);
            for (int i = 0; i < Shown.Count; i++) Dot(p, PlaceOf(Shown[i]), i == Hovered ? 6 : 4, ColorOf(Shown[i]));
            Line(p, new Vector2(X(NowYear), 12), new Vector2(X(NowYear), RuleY + 5), 2, Palette.Now);
        }
    }
}
