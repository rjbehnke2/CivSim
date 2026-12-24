using System;
using System.Collections.Generic;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>What a name on the map stands for.</summary>
    public enum MapLabelKind { Town, Selected, Realm }

    /// <summary>What the town's curve is drawn from.</summary>
    public struct SparkLook
    {
        /// <summary>The town's people, a value a year up to now (the last), and the year of the first.</summary>
        public IReadOnlyList<float> Values;
        public int FromYear, NowYear;
        /// <summary>The scenario's goal for this town and the year it is due, or 0.</summary>
        public float Goal;
        public int GoalYear;
    }

    /// <summary>
    /// How a skin lays out the panels. The tree is Viewer.uxml's, the same for all; a skin's style sheet can restyle, move
    /// (position: absolute) and hide any of it. What a style sheet can't do is done here: Move an element elsewhere in the
    /// tree, Put in elements of the skin's own, change a Text, and draw the marks, curves and bars. All of that is undone when
    /// the skin comes off, so a skin need only say what it changes. The names are those in Viewer.uxml.
    /// The methods as they stand give the night sky's layout.
    /// A skin's own elements read the world through App.World and act through Ui (SelectTab, ShowWhy, ClickQuickLever,
    /// TogglePlay, Step, SetSpeed, SetMapMode, Search...), never on the world itself.
    /// </summary>
    public class SkinPanels
    {
        protected ViewerUI Ui { get; private set; }
        protected ViewerApp App { get; private set; }
        /// <summary>The element "viewerRoot", which holds everything and fills the window.</summary>
        protected VisualElement Shell { get; private set; }
        protected static SkinPalette Palette { get { return Skins.Palette; } }

        readonly Stack<Action> undo = new Stack<Action>();

        // ---------- what a skin may set ----------

        /// <summary>The skin was put on: Move, Put, Text and Class here. The panels are not sized yet.</summary>
        protected virtual void LayOut() { }
        /// <summary>The panels were filled in again (a few times a second while time runs): fill in the skin's own.</summary>
        public virtual void Refresh() { }
        /// <summary>One frame.</summary>
        public virtual void Tick(float dt) { }
        /// <summary>The skin is coming off: undo what LayOut's tools did not do.</summary>
        protected virtual void Release()
        {
            Find<VisualElement>("leftPanel").style.marginTop = StyleKeyword.Null;
            Find<VisualElement>("mapArea").style.marginTop = StyleKeyword.Null;
        }

        /// <summary>The top bar's height changed (with the goal's lines), or the start screen came or went (shown false).
        /// The usual: the inspector and the map reach up beside the goal card and under the search box.</summary>
        public virtual void Fit(float topBarHeight, bool shown)
        {
            Find<VisualElement>("leftPanel").style.marginTop = shown ? 18 - topBarHeight : new StyleLength(StyleKeyword.Null);
            Find<VisualElement>("mapArea").style.marginTop = shown ? 68 - topBarHeight : new StyleLength(StyleKeyword.Null);
        }

        /// <summary>The part of the window the map is fitted into (0 to 1, origin bottom left). usual is the element
        /// "mapArea", less the legend at its foot. Clicks on the map count only inside "mapArea".</summary>
        public virtual Rect MapSpace(Rect usual) { return usual; }

        // Names on the map (class "map-label", with "selected" or "realm"). A label's box is guessed from its letters, so
        // that names can be placed without waiting for the layout.
        /// <summary>How many of the largest towns are named, where there is room.</summary>
        public virtual int LabelCount { get { return ViewerUI.MapLabelCount; } }
        /// <summary>The room a name takes, in panel units.</summary>
        public virtual Vector2 LabelSize(string text, MapLabelKind kind)
        {
            return kind == MapLabelKind.Realm ? new Vector2(text.Length * 12.5f, 20) : kind == MapLabelKind.Selected ? new Vector2(text.Length * 10.5f, 24) : new Vector2(text.Length * 7.4f, 18);
        }
        /// <summary>How far a name stands off its town's disc, in map units.</summary>
        public virtual float LabelGap(MapLabelKind kind) { return kind == MapLabelKind.Realm ? 0.08f : kind == MapLabelKind.Selected ? 0.24f : 0.03f; }
        /// <summary>Whether a name may stand here; both in the map area's coordinates.</summary>
        public virtual bool LabelFits(Rect label, Rect area) { return label.xMin >= area.xMin && label.yMin >= area.yMin && label.xMax <= area.xMax && label.yMax <= area.yMax; }
        /// <summary>Realms view: whether realms are named beside their towns, and in what colour.</summary>
        public virtual bool RealmNames { get { return true; } }
        public virtual Color RealmNameColor(Color realm) { return realm; }
        /// <summary>A last touch to a name; town is null for a realm's.</summary>
        public virtual void DressLabel(Label l, MapLabelKind kind, Settlement town) { }

        /// <summary>The levers on a town's card and a person's ("Lend a hand"), in order.</summary>
        public virtual LeverKind[] TownLevers { get { return new[] { LeverKind.Bounty, LeverKind.EnrichSoil, LeverKind.Raise }; } }
        public virtual LeverKind[] PersonLevers { get { return new[] { LeverKind.Vision, LeverKind.Whisper, LeverKind.Inspire }; } }
        /// <summary>A few words under a lever's name there (class "quick-note"), or null for none.</summary>
        public virtual string LeverNote(LeverKind k) { return null; }

        /// <summary>One of the town's facts (Food, Soil, Techniques): a name, a value in words and as a share. The usual: a
        /// bar under the two.</summary>
        public virtual VisualElement TownFact(string name, string value, float share, Color c)
        {
            var box = new VisualElement(); box.AddToClassList("glance-bar");
            var line = new VisualElement(); line.AddToClassList("spread");
            line.Add(new Label(name));
            var v = new Label(value); v.AddToClassList("dim"); line.Add(v);
            var track = new VisualElement(); track.AddToClassList("bar-track");
            var fill = new VisualElement(); fill.AddToClassList("bar-fill");
            fill.style.width = Length.Percent(100 * share); fill.style.backgroundColor = c;
            track.Add(fill); box.Add(line); box.Add(track);
            return box;
        }

        /// <summary>The curve of the town's people (element "townSpark").</summary>
        public virtual void DrawSpark(Painter2D p, Rect r, SparkLook s)
        {
            float min = float.MaxValue, max = 0;
            foreach (float v in s.Values) { min = Mathf.Min(min, v); max = Mathf.Max(max, v); }
            int n = s.Values.Count;
            float lo = min * 0.8f, span = Math.Max(1, max - lo);
            Func<int, Vector2> at = i => new Vector2(4 + i * (r.width - 8) / (n - 1), r.height - 2 - (s.Values[i] - lo) / span * (r.height - 10));
            var c = Palette.Spark;
            p.fillColor = new Color(c.r, c.g, c.b, 0.05f);
            p.BeginPath(); p.MoveTo(new Vector2(4, r.height - 2));
            for (int i = 0; i < n; i++) p.LineTo(at(i));
            p.LineTo(new Vector2(r.width - 4, r.height - 2)); p.ClosePath(); p.Fill();
            p.strokeColor = c; p.lineWidth = 2;
            p.BeginPath(); p.MoveTo(at(0));
            for (int i = 1; i < n; i++) p.LineTo(at(i));
            p.Stroke();
            p.fillColor = c; p.BeginPath(); p.Arc(at(n - 1), 4, 0, 360); p.Fill();
        }

        /// <summary>The mark on the play button. Its text (Play or Pause) is there too: hide one of them.</summary>
        public virtual void DrawPlayMark(Painter2D p, Rect r, bool playing)
        {
            var c = r.center;
            p.fillColor = Palette.PlayMark;
            if (playing)
                foreach (float x in new[] { -9f, 3f })
                {
                    p.BeginPath(); p.MoveTo(c + new Vector2(x, -12)); p.LineTo(c + new Vector2(x + 6, -12)); p.LineTo(c + new Vector2(x + 6, 12)); p.LineTo(c + new Vector2(x, 12)); p.ClosePath(); p.Fill();
                }
            else { p.BeginPath(); p.MoveTo(c + new Vector2(-8, -13)); p.LineTo(c + new Vector2(14, 0)); p.LineTo(c + new Vector2(-8, 13)); p.ClosePath(); p.Fill(); }
        }

        // ---------- tools for LayOut ----------

        /// <summary>An element of Viewer.uxml, wherever it is now.</summary>
        protected T Find<T>(string name) where T : VisualElement
        {
            var e = Shell.Q<T>(name);
            if (e == null) throw new InvalidOperationException("no " + typeof(T).Name + " named '" + name + "'");
            return e;
        }

        /// <summary>Move an element into another, at this place among its children (-1: the end).</summary>
        protected void Move(string name, VisualElement into, int at = -1)
        {
            var e = Find<VisualElement>(name);
            var from = e.parent; int was = from.IndexOf(e);
            Place(e, into, at);
            undo.Push(() => Place(e, from, was));
        }

        /// <summary>Put in an element of the skin's own.</summary>
        protected T Put<T>(T e, VisualElement into, int at = -1) where T : VisualElement
        {
            Place(e, into, at);
            undo.Push(e.RemoveFromHierarchy);
            return e;
        }

        static void Place(VisualElement e, VisualElement into, int at)
        {
            e.RemoveFromHierarchy();
            if (at < 0 || at >= into.childCount) into.Add(e); else into.Insert(at, e);
        }

        /// <summary>Change the words of a label or button that the viewer itself never changes.</summary>
        protected void Text(string name, string text)
        {
            var e = Find<TextElement>(name);
            string was = e.text;
            e.text = text;
            undo.Push(() => e.text = was);
        }

        /// <summary>Give an element a class for the style sheet.</summary>
        protected void Class(string name, string cls)
        {
            var e = Find<VisualElement>(name);
            if (e.ClassListContains(cls)) return;
            e.AddToClassList(cls);
            undo.Push(() => e.RemoveFromClassList(cls));
        }

        // ---------- the viewer's side ----------

        internal void Attach(ViewerUI ui, ViewerApp app, VisualElement shell) { Ui = ui; App = app; Shell = shell; LayOut(); }

        internal void Detach()
        {
            Release();
            while (undo.Count > 0) undo.Pop()();
        }
    }
}
