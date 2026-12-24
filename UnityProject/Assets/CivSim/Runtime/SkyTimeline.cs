using System;
using System.Collections.Generic;
using System.Globalization;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The dock's timeline: the world's population as an area over the years, with a dot for each great event (at most
    /// one per few pixels, the most significant), the present as an upright line, and years below. The axis runs to
    /// the scenario's end while one is played. Hovering a dot tells it; clicking it asks why.
    /// </summary>
    public sealed class SkyTimeline : VisualElement
    {
        public enum Kind { Hunger, Faith, Unrest, War }
        public struct Mark { public int Year; public ulong Id; public Kind Kind; public double Weight; }

        public static readonly Color[] KindColors = { new Color(1f, 0.61f, 0.54f), new Color(0.84f, 0.63f, 1f), new Color(1f, 0.82f, 0.48f), new Color(0.98f, 0.36f, 0.42f) };
        public static readonly string[] KindNames = { "famine or plague", "a new faith or custom", "unrest", "war" };
        public static readonly Color PeopleColor = new Color(0.56f, 0.72f, 1f);
        const float Left = 6, Right = 14, Top = 16, Base = 46, Gap = 9;

        readonly List<Mark> marks = new List<Mark>(), shown = new List<Mark>();
        readonly List<(int year, float people)> people = new List<(int, float)>();
        readonly List<Label> ticks = new List<Label>();
        readonly Label tip;
        int from, to = 1, now;
        int hover = -1;

        /// <summary>What a mark's tip says, and what a click on it does.</summary>
        public Func<ulong, string> Describe;
        public Action<ulong> Clicked;
        public IReadOnlyList<Mark> Marks { get { return marks; } }
        public int FromYear { get { return from; } }
        public int ToYear { get { return to; } }
        public int NowYear { get { return now; } }
        public int PeopleSamples { get { return people.Count; } }

        public SkyTimeline()
        {
            AddToClassList("sky-timeline");
            for (int k = 0; k < KindNames.Length; k++)
            {
                var l = Child("timeline-key", KindNames[k]);
                l.style.left = Left + 14 + k * 160;
                l.style.bottom = 5;
            }
            tip = Child("timeline-tip", "");
            tip.style.display = DisplayStyle.None;
            generateVisualContent += ctx => Draw(ctx.painter2D);
            RegisterCallback<GeometryChangedEvent>(_ => Place());
            RegisterCallback<PointerMoveEvent>(e => Hover(MarkAt(e.localPosition)));
            RegisterCallback<PointerLeaveEvent>(_ => Hover(-1));
            RegisterCallback<ClickEvent>(e => { int i = MarkAt(e.localPosition); if (i >= 0 && Clicked != null) Clicked(shown[i].Id); });
        }

        Label Child(string cls, string text)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            Add(l);
            return l;
        }

        /// <summary>Show years from..to with the present at now, the population samples and the marks.</summary>
        public void Set(int from, int to, int now, IEnumerable<(int year, float people)> samples, IEnumerable<Mark> newMarks)
        {
            this.from = from; this.to = Math.Max(from + 1, to); this.now = now;
            people.Clear(); people.AddRange(samples);
            marks.Clear(); marks.AddRange(newMarks);
            Place();
        }

        float X(float year) { return Left + (year - from) / (to - from) * Math.Max(1, contentRect.width - Left - Right); }
        float BaseY { get { return contentRect.height - Base; } }

        void Place()
        {
            foreach (var t in ticks) t.RemoveFromHierarchy();
            ticks.Clear();
            shown.Clear();
            if (float.IsNaN(contentRect.width) || contentRect.width < 50) { MarkDirtyRepaint(); return; }
            int step = 1;
            foreach (int s in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 }) { step = s; if ((to - from) / (float)s <= contentRect.width / 60) break; }
            for (int y = (from + step - 1) / step * step; y <= to; y += step)
            {
                var l = Child("timeline-tick", y.ToString(CultureInfo.InvariantCulture));
                l.style.left = X(y) - 4 * l.text.Length;
                l.style.top = BaseY + 4;
                ticks.Add(l);
            }
            // The weightiest first, each keeping its place clear of the others.
            var order = new List<Mark>(marks);
            order.Sort((a, b) => a.Weight != b.Weight ? b.Weight.CompareTo(a.Weight) : a.Id.CompareTo(b.Id));
            var taken = new HashSet<int>();
            foreach (var m in order)
            {
                int slot = Mathf.RoundToInt(X(m.Year) / Gap);
                if (taken.Contains(slot)) continue;
                taken.Add(slot);
                shown.Add(m);
            }
            Hover(-1);
            tip.BringToFront();
            MarkDirtyRepaint();
        }

        static float Radius(Mark m) { return 2.5f + Mathf.Min(3f, (float)m.Weight * 0.45f); }

        int MarkAt(Vector2 p)
        {
            int best = -1; float bestD = 9f;
            for (int i = 0; i < shown.Count; i++) { float d = Vector2.Distance(p, new Vector2(X(shown[i].Year), BaseY)); if (d < bestD) { bestD = d; best = i; } }
            return best;
        }

        void Hover(int i)
        {
            if (i == hover && i >= 0) return;
            hover = i;
            tip.style.display = i >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (i >= 0)
            {
                float x = X(shown[i].Year);
                tip.text = Describe != null ? Describe(shown[i].Id) : "";
                bool rightHalf = x > contentRect.width / 2;
                tip.style.left = rightHalf ? new StyleLength(StyleKeyword.Auto) : x;
                tip.style.right = rightHalf ? contentRect.width - x : new StyleLength(StyleKeyword.Auto);
            }
            MarkDirtyRepaint();
        }

        void Draw(Painter2D p)
        {
            if (contentRect.width < 50) return;
            float y0 = BaseY, h = Math.Max(1, y0 - Top);
            if (people.Count > 1)
            {
                float min = float.MaxValue, max = 0;
                foreach (var s in people) { min = Math.Min(min, s.people); max = Math.Max(max, s.people); }
                float lo = min * 0.85f, span = Math.Max(1, max - lo);
                Func<int, Vector2> at = i => new Vector2(X(people[i].year), y0 - (people[i].people - lo) / span * h);
                p.fillColor = new Color(PeopleColor.r, PeopleColor.g, PeopleColor.b, 0.07f);
                p.BeginPath();
                p.MoveTo(new Vector2(at(0).x, y0));
                for (int i = 0; i < people.Count; i++) p.LineTo(at(i));
                p.LineTo(new Vector2(at(people.Count - 1).x, y0));
                p.ClosePath();
                p.Fill();
                p.strokeColor = PeopleColor; p.lineWidth = 1.5f;
                p.BeginPath();
                p.MoveTo(at(0));
                for (int i = 1; i < people.Count; i++) p.LineTo(at(i));
                p.Stroke();
            }
            p.strokeColor = new Color(1, 1, 1, 0.08f); p.lineWidth = 1;
            p.BeginPath(); p.MoveTo(new Vector2(Left, y0)); p.LineTo(new Vector2(contentRect.width - Right, y0)); p.Stroke();
            for (int i = 0; i < shown.Count; i++) Dot(p, new Vector2(X(shown[i].Year), y0), Radius(shown[i]) + (i == hover ? 2 : 0), KindColors[(int)shown[i].Kind]);
            for (int k = 0; k < KindNames.Length; k++) Dot(p, new Vector2(Left + 5 + k * 160, contentRect.height - 14), 4, KindColors[k]);
            float nx = X(now);
            p.strokeColor = Color.white; p.lineWidth = 2;
            p.BeginPath(); p.MoveTo(new Vector2(nx, Top - 4)); p.LineTo(new Vector2(nx, y0 + 5)); p.Stroke();
            Dot(p, new Vector2(nx, Top - 4), 4.5f, Color.white);
        }

        static void Dot(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = color;
            p.BeginPath(); p.Arc(c, r, 0, 360); p.Fill();
        }

        /// <summary>The kind an event is marked as, or null for one not marked.</summary>
        public static Kind? KindOf(WorldEventType t)
        {
            switch (t)
            {
                case WorldEventType.Famine: case WorldEventType.Plague: case WorldEventType.Pandemic: return Kind.Hunger;
                case WorldEventType.IdeaFounded: case WorldEventType.Schism: case WorldEventType.Syncretism: case WorldEventType.Prophet: return Kind.Faith;
                case WorldEventType.Riot: case WorldEventType.Faction: case WorldEventType.Secession: return Kind.Unrest;
                case WorldEventType.WarDeclared: case WorldEventType.Battle: case WorldEventType.Conquest: return Kind.War;
                default: return null;
            }
        }
    }
}
