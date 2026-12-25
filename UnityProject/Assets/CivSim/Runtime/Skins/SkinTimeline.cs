using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The timeline: the world's years with its great events marked, the present, and the scenario's end while one is
    /// played. This holds what is shown (years, population, marks) and the pointer: hovering a mark tells it, clicking it
    /// asks why. A skin draws it (Arrange, Draw, PlaceOf) as a strip, a ruler, a ring round the map or what it likes.
    /// It lives in the element "timelineHost" (which SkinPanels may move) and wears the class "sky-timeline".
    /// </summary>
    public abstract class SkinTimeline : VisualElement
    {
        public enum Kind { Hunger, Faith, Unrest, War }
        public struct Mark { public int Year; public ulong Id; public Kind Kind; public double Weight; }
        public static readonly string[] KindNames = { "famine or plague", "a new faith or custom", "unrest", "war" };

        readonly List<Mark> marks = new List<Mark>(), shown = new List<Mark>();
        readonly List<(int year, float people)> people = new List<(int, float)>();
        readonly List<Label> passing = new List<Label>();
        readonly Label tip;

        /// <summary>What a mark's tip says, and what a click on it does.</summary>
        public Func<ulong, string> Describe;
        public Action<ulong> Clicked;
        /// <summary>Every event worth a mark, in the chronicle's order, and those there is room for (set by Arrange).</summary>
        public IReadOnlyList<Mark> Marks { get { return marks; } }
        protected List<Mark> Shown { get { return shown; } }
        public int FromYear { get; private set; }
        public int ToYear { get; private set; } = 1;
        public int NowYear { get; private set; }
        public int PeopleSamples { get { return people.Count; } }
        protected IReadOnlyList<(int year, float people)> People { get { return people; } }
        /// <summary>The mark under the pointer (index in Shown), or -1.</summary>
        protected int Hovered { get; private set; } = -1;

        protected SkinTimeline()
        {
            AddToClassList("sky-timeline");
            tip = Text("timeline-tip", "");
            tip.style.display = DisplayStyle.None;
            generateVisualContent += ctx => { if (Ready) Draw(ctx.painter2D); };
            RegisterCallback<GeometryChangedEvent>(_ => Lay());
            RegisterCallback<PointerMoveEvent>(e => Hover(MarkAt(e.localPosition)));
            RegisterCallback<PointerLeaveEvent>(_ => Hover(-1));
            RegisterCallback<ClickEvent>(e => { int i = MarkAt(e.localPosition); if (i >= 0 && Clicked != null) Clicked(shown[i].Id); });
        }

        // ---------- what a skin draws ----------

        /// <summary>Decide which marks to show (Shown, empty now; Thin helps) and put up the years' labels (Note). Called when
        /// the years, the marks or the size change.</summary>
        protected abstract void Arrange();
        /// <summary>Draw the marks (Shown, and Hovered larger) and the rest.</summary>
        protected abstract void Draw(Painter2D p);
        /// <summary>Where a mark is, in this element's coordinates.</summary>
        protected abstract Vector2 PlaceOf(Mark m);
        /// <summary>Put the tip beside a mark. The usual place: over the strip, on the side with more room.</summary>
        protected virtual void PlaceTip(Label tip, Vector2 at)
        {
            bool rightHalf = at.x > contentRect.width / 2;
            tip.style.left = rightHalf ? new StyleLength(StyleKeyword.Auto) : at.x;
            tip.style.right = rightHalf ? contentRect.width - at.x : new StyleLength(StyleKeyword.Auto);
        }

        // ---------- tools ----------

        /// <summary>Large enough to draw in.</summary>
        protected bool Ready { get { return !float.IsNaN(contentRect.width) && contentRect.width >= 50; } }
        protected static SkinPalette Palette { get { return Skins.Palette; } }
        protected static Color ColorOf(Mark m) { return Palette.Events[(int)m.Kind]; }

        /// <summary>A label that stays (a key, a caption).</summary>
        protected Label Text(string cls, string text)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            Add(l);
            return l;
        }

        /// <summary>A label until the next Arrange (a year).</summary>
        protected Label Note(string cls, string text) { var l = Text(cls, text); passing.Add(l); return l; }

        /// <summary>Show the weightiest marks, each in a slot of its own (slot: a number for the place a mark would take).</summary>
        protected void Thin(Func<Mark, int> slot)
        {
            var order = new List<Mark>(marks);
            order.Sort((a, b) => a.Weight != b.Weight ? b.Weight.CompareTo(a.Weight) : a.Id.CompareTo(b.Id));
            var taken = new HashSet<int>();
            foreach (var m in order) if (taken.Add(slot(m))) shown.Add(m);
        }

        /// <summary>The years between labels so that about this many fit: 1, 2, 5, 10, 20 and so on.</summary>
        protected int YearStep(float most)
        {
            int step = 1;
            foreach (int s in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 }) { step = s; if ((ToYear - FromYear) / (float)s <= most) break; }
            return step;
        }

        protected static void Dot(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = color;
            p.BeginPath(); p.Arc(c, r, 0, 360); p.Fill();
        }

        protected static void Line(Painter2D p, Vector2 a, Vector2 b, float width, Color color)
        {
            p.strokeColor = color; p.lineWidth = width;
            p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.Stroke();
        }

        // ---------- the viewer's side ----------

        /// <summary>Show years from..to with the present at now, the population samples and the marks.</summary>
        public void Set(int from, int to, int now, IEnumerable<(int year, float people)> samples, IEnumerable<Mark> newMarks)
        {
            FromYear = from; ToYear = Math.Max(from + 1, to); NowYear = now;
            people.Clear(); people.AddRange(samples);
            marks.Clear(); marks.AddRange(newMarks);
            Lay();
        }

        void Lay()
        {
            foreach (var t in passing) t.RemoveFromHierarchy();
            passing.Clear();
            shown.Clear();
            Hovered = -1;
            if (Ready) Arrange();
            Hover(-1);
            tip.BringToFront();
            MarkDirtyRepaint();
        }

        int MarkAt(Vector2 p)
        {
            int best = -1; float bestD = 9f;
            for (int i = 0; i < shown.Count; i++) { float d = Vector2.Distance(p, PlaceOf(shown[i])); if (d < bestD) { bestD = d; best = i; } }
            return best;
        }

        void Hover(int i)
        {
            if (i == Hovered && i >= 0) return;
            Hovered = i;
            tip.style.display = i >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (i >= 0)
            {
                tip.text = Describe != null ? Describe(shown[i].Id) : "";
                PlaceTip(tip, PlaceOf(shown[i]));
            }
            MarkDirtyRepaint();
        }

        /// <summary>The kind an event is marked as, or null for one not marked.</summary>
        public static Kind? KindOf(WorldEventType t)
        {
            switch (t)
            {
                case WorldEventType.Famine: case WorldEventType.Plague: case WorldEventType.Pandemic: return Kind.Hunger;
                case WorldEventType.IdeaFounded: case WorldEventType.Schism: case WorldEventType.Syncretism: case WorldEventType.Prophet: return Kind.Faith;
                case WorldEventType.Riot: case WorldEventType.Faction: case WorldEventType.Secession: case WorldEventType.RealmSplit: return Kind.Unrest;
                case WorldEventType.WarDeclared: case WorldEventType.Battle: case WorldEventType.Conquest: return Kind.War;
                default: return null;
            }
        }
    }
}
