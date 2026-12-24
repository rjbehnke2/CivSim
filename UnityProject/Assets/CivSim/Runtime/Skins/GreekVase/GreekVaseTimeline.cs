using System;
using System.Collections.Generic;
using System.Globalization;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The timeline of the vase is the ring round the bowl. The map paints its keys (GreekVaseMap); this lies over the
    /// map and adds the years written in the band, the bead at the present and the great events on the outer line, to point
    /// at and to click. Everywhere but on that line the pointer goes through it, to the map.</summary>
    public sealed class GreekVaseTimeline : SkinTimeline
    {
        const int Slots = 210; // places for an event round the ring
        const float KeyRow = 18;

        Vector2 centre;
        float bowl; // its radius here
        VaseRing.Span span;
        readonly List<(Label label, float share)> years = new List<(Label, float)>();

        /// <summary>The world shown (set by the panels).</summary>
        public Func<World> World;
        /// <summary>Whether an event is on the ring: in a scenario only those since it began are.</summary>
        public bool OnRing(Mark m) { return span.Holds(m.Year); }
        public VaseRing.Span Span { get { return span; } }

        public GreekVaseTimeline()
        {
            for (int k = 0; k < KindNames.Length; k++)
            {
                var l = Text("timeline-key", KindNames[k]);
                l.style.left = 16; l.style.bottom = 2 + (KindNames.Length - 1 - k) * KeyRow;
            }
        }

        /// <summary>Where the bowl is now, in this element's coordinates (each frame; quick when nothing moved).</summary>
        public void Aim(Vector2 middle, float radius)
        {
            if ((middle - centre).sqrMagnitude < 0.01f && Mathf.Abs(radius - bowl) < 0.05f) return;
            centre = middle; bowl = radius;
            PlaceYears();
            MarkDirtyRepaint();
        }

        Vector2 On(float share, float radius) { var to = VaseRing.Toward(share); return centre + new Vector2(to.x, -to.y) * radius * bowl; }

        protected override Vector2 PlaceOf(Mark m) { return On(span.Share(m.Year), VaseRing.Rim); }

        public override bool ContainsPoint(Vector2 p) { return bowl > 0 && base.ContainsPoint(p) && Mathf.Abs(Vector2.Distance(p, centre) - VaseRing.Rim * bowl) < 10; }

        protected override void Arrange()
        {
            span = VaseRing.Of(World != null ? World() : null);
            years.Clear();
            for (int i = 0; i < span.Count; i++)
                if (span.IsYear(i)) years.Add((Note("vase-year", span.YearOf(i).ToString(CultureInfo.InvariantCulture)), (float)i / span.Count));
            PlaceYears();
            Thin(m => OnRing(m) ? Mathf.RoundToInt(span.Share(m.Year) * Slots) : -1);
            Shown.RemoveAll(m => !OnRing(m));
        }

        void PlaceYears()
        {
            foreach (var (l, share) in years)
            {
                var at = On(share, VaseRing.Keys);
                l.style.left = at.x - 24; l.style.top = at.y - 10; // the sheet makes them 48 by 20
                l.style.display = bowl > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>The tip stands inside the ring, away from its edge.</summary>
        protected override void PlaceTip(Label tip, Vector2 at)
        {
            float w = contentRect.width, h = contentRect.height;
            var auto = new StyleLength(StyleKeyword.Auto);
            bool right = at.x > centre.x, low = at.y > centre.y;
            tip.style.left = right ? auto : at.x + 16; tip.style.right = right ? w - at.x + 16 : auto;
            tip.style.top = low ? auto : Mathf.Max(4, at.y + 8); tip.style.bottom = low ? Mathf.Max(4, h - at.y + 8) : auto;
        }

        protected override void Draw(Painter2D p)
        {
            for (int k = 0; k < KindNames.Length; k++) Spot(p, new Vector2(6, contentRect.height - 11 - (KindNames.Length - 1 - k) * KeyRow), 4, Palette.Events[k]);
            if (bowl <= 0) return;
            for (int i = 0; i < Shown.Count; i++) Spot(p, PlaceOf(Shown[i]), (i == Hovered ? 7 : 4) + Mathf.Min(1.5f, (float)Shown[i].Weight * 0.2f), ColorOf(Shown[i]));
            var now = On(span.Share(span.Now), VaseRing.Keys);
            float bead = VaseRing.Bead * bowl;
            Dot(p, now, bead + 3, Skins.Palette.MarkerOutline);
            Dot(p, now, bead, Palette.Now);
        }

        static void Spot(Painter2D p, Vector2 at, float r, Color c) { Dot(p, at, r + 2, Skins.Palette.MarkerOutline); Dot(p, at, r, c); }
    }
}
