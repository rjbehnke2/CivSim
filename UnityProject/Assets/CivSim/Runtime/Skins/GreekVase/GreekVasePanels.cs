using System;
using System.Collections.Generic;
using System.Globalization;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The panels of the vase, set on the black round the bowl. Left: the year and season, the clock's buttons, the goal and
    /// the story so far, whose place the book takes when it is open. Right: the search box and Menu, the town or person
    /// chosen, the nine views and the legend. Along the bottom the player's influence and the levers, a card each. In the
    /// middle the bowl, with the timeline (GreekVaseTimeline) round it.
    /// </summary>
    public sealed class GreekVasePanels : SkinPanels
    {
        const int StoryRows = 9, Bars = 26;
        const int SlowSpeed = 2, FastSpeed = 12;

        VisualElement left, right, dock, story, mapArea, book, legend;
        Label dateLabel, year, season, influence, influenceFor;
        Button slow, fast;
        GreekVaseTimeline ring;
        string dateShown;
        bool personShown, bookShown, someone;
        ulong storyLast; int storyCount = -1; World storyWorld;
        double influenceShown = double.NaN; int townShown = -1; int speedShown = -1;
        VisualElement swatchShown;

        protected override void LayOut()
        {
            Class("rightPanel", "vase-book");
            mapArea = Find<VisualElement>("mapArea"); book = Find<VisualElement>("rightPanel"); dock = Find<VisualElement>("dock"); legend = Find<VisualElement>("faithLegend");
            int over = Shell.IndexOf(dock) + 1;

            left = Put(Box("vase-column vase-left"), Shell, over);
            year = Words(left, "vase-year-title", ""); season = Words(left, "vase-season", "");
            Move("worldStats", left);
            var clock = Box("vase-chips"); left.Add(clock);
            Move("playButton", clock); Move("stepButton", clock);
            slow = Chip(clock, "Slow", () => Ui.SetSpeed(SlowSpeed, false)); fast = Chip(clock, "Fast", () => Ui.SetSpeed(FastSpeed, false));
            var speed = Box("vase-speed"); left.Add(speed);
            Move("speedLabel", speed); Move("speedSlider", speed);
            Move("fastForwardToggle", left);
            Move("goalCard", left);
            var head = Box("vase-story-head"); left.Add(head);
            Words(head, "vase-heading", "The story so far");
            var pages = Box("vase-chips vase-pages"); left.Add(pages);
            Move("chronicleBookButton", pages); Move("handBookButton", pages); Move("chartsBookButton", pages);
            story = Box("vase-story"); left.Insert(left.IndexOf(pages), story);
            story.RegisterCallback<GeometryChangedEvent>(_ => TrimStory());

            right = Put(Box("vase-column vase-right"), Shell, over + 1);
            var top = Box("vase-find"); right.Add(top);
            Move("searchBox", top); Move("menuButton", top);
            Move("leftPanel", right);
            Words(right, "vase-none vase-nobody", "Click a town in the bowl to see who lives there.");
            var views = Box("vase-chips vase-views"); right.Add(views);
            foreach (var v in new[] { "stateModeButton", "polityModeButton", "faithModeButton", "warModeButton", "tradeModeButton", "soilModeButton", "peopleModeButton", "techModeButton", "resourceModeButton" }) Move(v, views);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }; scroll.AddToClassList("vase-legend"); right.Add(scroll);
            Move("mapTop", scroll);

            var purse = Put(Box("vase-purse"), dock, 0);
            influence = Words(purse, "vase-influence", ""); influenceFor = Words(purse, "vase-influence-for", "");
            Move("townLevers", dock, 1); Move("personLevers", dock, 2);
            var none = Put(Box("vase-no-levers"), dock, 3);
            Words(none, "vase-none", "Choose a town in the bowl, or one of its people, to lend a hand.");
            Chip(none, "All " + PlayerSystem.Defs.Length + " levers", () => Ui.SelectTab(ViewerUI.Tab.Player));

            Move("timelineHost", mapArea, mapArea.IndexOf(Find<VisualElement>("mapLabels")) + 1);
            ring = Ui.DockTimeline as GreekVaseTimeline;
            if (ring != null) ring.World = () => App.World;

            // The pottery's borders: a frieze of keys over each sheet and tongues under the start screen.
            Frieze(Find<VisualElement>("menuPanel"), "vase-tongues");
            
        }

        protected override void Release() { Shell.RemoveFromClassList("vase-book-open"); Shell.RemoveFromClassList("vase-person"); Shell.RemoveFromClassList("vase-someone"); }

        // ---------- small makers ----------

        static VisualElement Box(string classes) { var e = new VisualElement { pickingMode = PickingMode.Ignore }; foreach (var c in classes.Split(' ')) e.AddToClassList(c); return e; }
        static Label Words(VisualElement into, string cls, string text) { var l = new Label(text) { pickingMode = PickingMode.Ignore }; foreach (var c in cls.Split(' ')) l.AddToClassList(c); into.Add(l); return l; }
        static Button Chip(VisualElement into, string text, Action click) { var b = new Button(click) { text = text }; b.AddToClassList("vase-chip"); into.Add(b); return b; }
        void Frieze(VisualElement into, string cls) { Put(Box("vase-frieze " + cls), into); }

        // ---------- the map's place ----------

        public override void Fit(float topBarHeight, bool shown) { } // the sheet places everything

        Vector2 ToArea(Vector2 mapPoint)
        {
            var sp = App.Map.MapToScreen(mapPoint); var rb = Shell.worldBound; var mb = mapArea.worldBound;
            return new Vector2(rb.x + sp.x / Screen.width * rb.width - mb.x, rb.y + (1 - sp.y / Screen.height) * rb.height - mb.y);
        }

        bool Bowl(out Vector2 centre, out float radius)
        {
            centre = Vector2.zero; radius = 0;
            var look = App.Map != null ? App.Map.Look as GreekVaseMap : null;
            if (look == null || look.Bowl <= 0 || App.Map.MapCamera == null || !(Shell.worldBound.width > 0) || !(mapArea.worldBound.width > 0)) return false;
            centre = ToArea(look.Middle); radius = ToArea(look.Middle + new Vector2(look.Bowl, 0)).x - centre.x;
            return radius > 0;
        }

        // Josefin Sans Bold's widths in thousandths, A to Z and a to z.
        static readonly int[] Upper = { 696, 647, 697, 771, 666, 600, 762, 809, 335, 400, 704, 641, 948, 853, 852, 636, 893, 686, 583, 586, 756, 736, 1023, 725, 722, 722 };
        static readonly int[] Lower = { 614, 624, 479, 624, 553, 435, 633, 594, 284, 295, 546, 284, 863, 594, 571, 624, 624, 410, 447, 394, 584, 534, 684, 526, 534, 522 };
        public static float TextWidth(string s, float size)
        {
            int n = 0;
            foreach (char c in s) n += c >= 'a' && c <= 'z' ? Lower[c - 'a'] : c >= 'A' && c <= 'Z' ? Upper[c - 'A'] : c == ' ' ? 325 : 600;
            return n * size / 1000;
        }

        /// <summary>The sizes of names, as in the sheet.</summary>
        public const float TownSize = 14.5f, SelectedSize = 21, RealmSize = 12, RealmSpacing = 0.3f; // as drawn, of the sheet's 2px

        public override Vector2 LabelSize(string text, MapLabelKind kind)
        {
            return kind == MapLabelKind.Realm ? new Vector2(TextWidth(text, RealmSize) + RealmSpacing * text.Length + 6, 16) : kind == MapLabelKind.Selected ? new Vector2(TextWidth(text, SelectedSize) + 6, 24) : new Vector2(TextWidth(text, TownSize) + 5, 17);
        }
        public override float LabelGap(MapLabelKind kind) { return kind == MapLabelKind.Selected ? 0.13f : kind == MapLabelKind.Realm ? 0.05f : 0.01f; }

        /// <summary>All four corners of a name are inside the bowl's inner line.</summary>
        public override bool LabelFits(Rect label, Rect area)
        {
            if (!Bowl(out var c, out float r)) return base.LabelFits(label, area);
            float most = 0.975f * r;
            foreach (var p in new[] { label.min, label.max, new Vector2(label.xMin, label.yMax), new Vector2(label.xMax, label.yMin) }) if ((p - c).sqrMagnitude > most * most) return false;
            return true;
        }

        public override Color RealmNameColor(Color realm) { return Color.Lerp(realm, Palette.MarkerOutline, 0.93f); }

        // ---------- the town ----------

        public override LeverKind[] TownLevers { get { return new[] { LeverKind.Bounty, LeverKind.EnrichSoil, LeverKind.RevealDeposit, LeverKind.OpenPass, LeverKind.Raise, LeverKind.Prophecy }; } }

        public override string LeverNote(LeverKind k)
        {
            switch (k)
            {
                case LeverKind.Bounty: return "rich harvests";
                case LeverKind.EnrichSoil: return "rested fields";
                case LeverKind.RevealDeposit: return "salt or metal";
                case LeverKind.OpenPass: return "a new road";
                case LeverKind.Raise: return "a new leader";
                case LeverKind.Prophecy: return "foretold by a seer";
                case LeverKind.Vision: return "a dream of a life's goal";
                case LeverKind.Whisper: return "a grudge against someone";
                case LeverKind.Inspire: return "an idea, old or new";
                default: return null;
            }
        }

        public override VisualElement TownFact(string name, string value, float share, Color c)
        {
            var row = Box("vase-fact");
            Words(row, "vase-fact-name", name); Words(row, "vase-fact-value", value);
            return row;
        }

        /// <summary>The town's people as a row of bars, the present in white; over them the goal, where it has one.</summary>
        public override void DrawSpark(Painter2D p, Rect r, SparkLook s)
        {
            int n = s.Values.Count, bars = Math.Min(Bars, n);
            float max = s.Goal;
            foreach (float v in s.Values) max = Mathf.Max(max, v);
            if (max <= 0) return;
            float step = r.width / bars, tall = r.height - 4;
            for (int b = 0; b < bars; b++)
            {
                int from = b * n / bars, to = Math.Max(from + 1, (b + 1) * n / bars);
                float v = 0;
                for (int i = from; i < to; i++) v += s.Values[i];
                v = b == bars - 1 ? s.Values[n - 1] : v / (to - from);
                float h = Mathf.Max(1, v / max * tall), x = b * step;
                p.fillColor = b == bars - 1 ? Palette.Now : Palette.Spark;
                p.BeginPath(); p.MoveTo(new Vector2(x, r.height)); p.LineTo(new Vector2(x, r.height - h)); p.LineTo(new Vector2(x + step - 2.5f, r.height - h)); p.LineTo(new Vector2(x + step - 2.5f, r.height)); p.ClosePath(); p.Fill();
            }
            if (s.Goal <= 0) return;
            float y = r.height - s.Goal / max * tall;
            p.strokeColor = Palette.Now; p.lineWidth = 2;
            for (float x = 0; x < r.width; x += 12) { p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(Mathf.Min(r.width, x + 7), y)); p.Stroke(); }
        }

        /// <summary>The button says Play or Pause in words.</summary>
        public override void DrawPlayMark(Painter2D p, Rect r, bool playing) { }

        // ---------- keeping up ----------

        public override void Refresh() { TellStory(); Tick(0); }

        public override void Tick(float dt)
        {
            if (Ui == null) return;
            if (dateLabel == null) dateLabel = Find<Label>("dateLabel");
            string date = dateLabel.text;
            if (date != dateShown)
            {
                dateShown = date;
                int comma = date.IndexOf(", ", StringComparison.Ordinal);
                bool plain = comma > 0 && date.StartsWith("Year ", StringComparison.Ordinal);
                year.text = plain ? date.Substring(0, comma) : "Kleio"; season.text = plain ? date.Substring(comma + 2) : date;
            }
            if (Ui.PersonFront != personShown) Shell.EnableInClassList("vase-person", personShown = Ui.PersonFront);
            if (Ui.BookOpen != bookShown) Shell.EnableInClassList("vase-book-open", bookShown = Ui.BookOpen);
            var look = App.Map != null ? App.Map.Look as GreekVaseMap : null;
            if (look != null) look.YearsWritten = !Ui.PanelsHidden;
            if (ring != null && Bowl(out var c, out float r)) ring.Aim(c, r);

            var w = App.World;
            int pace = App.Clock.FastForward ? 0 : Mathf.RoundToInt(App.Clock.SeasonsPerSecond);
            if (pace != speedShown) { speedShown = pace; slow.EnableInClassList("selected", pace == SlowSpeed); fast.EnableInClassList("selected", pace == FastSpeed); }
            if (w == null) return;
            int town = App.SelectedSettlement;
            if (w.Player.Influence != influenceShown || town != townShown)
            {
                influenceShown = w.Player.Influence; townShown = town;
                influence.text = Math.Floor(influenceShown + 1e-6).ToString("0", CultureInfo.InvariantCulture);
                influenceFor.text = "influence to spend" + (town > 0 && App.SelectedSettlementObject != null ? "\non " + CivSim.Core.Story.Names.Settlement(w, town) : "");
            }
            if (Ui.InspectorShown != someone) Shell.EnableInClassList("vase-someone", someone = Ui.InspectorShown);
            PatternLegend();
        }

        /// <summary>Lands are told apart by pattern as well as colour, so the legend's swatches show both.</summary>
        void PatternLegend()
        {
            var first = legend.childCount > 0 ? legend[0] : null;
            if (first == swatchShown) return;
            swatchShown = first;
            var mode = App.Map.Mode;
            if (first == null || mode != MapView.MapMode.Polity && mode != MapView.MapMode.Faith && mode != MapView.MapMode.Wars) return;
            legend.Query<Label>().ForEach(l => { if (l.text == "capital (square)") l.text = "capital (ringed)"; });
            var w = App.World; bool faith = mode == MapView.MapMode.Faith;
            legend.Query(className: "faith-swatch").ForEach(sw =>
            {
                var c = sw.style.backgroundColor.value;
                int most = faith ? w.Ideas.Count : w.Polities.Count, id = 0;
                for (int i = 1; i <= most && id == 0; i++) if (c.Equals(faith ? MapView.FaithColor(i) : MapView.PolityColor(i))) id = i;
                if (id == 0) return;
                int pattern = App.Map.Look is GreekVaseMap look ? look.PatternFor(id, faith) : GreekVaseSkin.PatternOf(id);
                sw.generateVisualContent += ctx => VaseLand.DrawSwatch(ctx.painter2D, sw.contentRect, pattern);
                sw.MarkDirtyRepaint();
            });
        }

        /// <summary>The latest great events (those the timeline marks), newest first; a click asks why.</summary>
        void TellStory()
        {
            if (ring == null || ring.Describe == null) return;
            var marks = ring.Marks;
            ulong last = marks.Count > 0 ? marks[marks.Count - 1].Id : 0;
            if (last == storyLast && marks.Count == storyCount && App.World == storyWorld) return;
            storyLast = last; storyCount = marks.Count; storyWorld = App.World;
            story.Clear();
            for (int i = marks.Count - 1, n = 0; i >= 0 && n < StoryRows; i--, n++)
            {
                var m = marks[i];
                string text = ring.Describe(m.Id);
                int dot = text.IndexOf(". ", StringComparison.Ordinal);
                if (dot > 0) text = text.Substring(dot + 2);
                var row = new VisualElement(); row.AddToClassList("vase-event");
                Words(row, "vase-event-year", m.Year.ToString(CultureInfo.InvariantCulture));
                Words(row, "vase-event-text", text);
                row.AddManipulator(new Clickable(() => Ui.ShowWhy(m.Id)));
                story.Add(row);
                row.RegisterCallback<GeometryChangedEvent>(_ => TrimStory());
            }
            if (marks.Count == 0) Words(story, "vase-none", "Nothing yet for the painters to tell.");
        }

        /// <summary>Only whole events: one the column would cut is left out.</summary>
        void TrimStory()
        {
            float h = story.contentRect.height;
            foreach (var e in story.Children()) e.style.visibility = e.layout.yMax <= h + 0.5f ? Visibility.Visible : Visibility.Hidden;
        }
    }
}
