using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The panels of the atlas. The map lies in a frame lettered along the top and numbered down the side; on its left stand
    /// the title (year, clock), the list of views with their key, the goal and the hand; on its right is one page under a row
    /// of tabs, Town and the book's ten. One page shows at a time: the town (or person), or the book when it is open. A click
    /// on the map, or on a person, turns to the first; anything that opens the book turns to the second. The ruler with the
    /// years runs along the foot.
    /// </summary>
    public sealed class AtlasPanels : SkinPanels
    {
        const float Margin = 28, PageWidth = 400, RulerHeight = 80, ColumnRight = 366; // panel units, as in Atlas.uss

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] HandNames = { "Weather", "Disease", "Land", "People", "Realms", "Fate" }; // LeverCategory's order

        VisualElement column, frame, page, hand, book, mapArea, titleCard, railRow, playerTab;
        VisualElement[] cards; // what stands on the map
        Label date, stats;
        VisualElement handFill, welfareKey, lately, sparkYears;
        Label year, season, square, handInfluence, goods, sparkFrom, sparkTo, sparkGoal, latelyTitle;
        Button townTab, one, four, most;
        readonly List<Label> letters = new List<Label>(), figures = new List<Label>();

        // ---------- the layout ----------

        protected override void LayOut()
        {
            book = Find<VisualElement>("rightPanel"); mapArea = Find<VisualElement>("mapArea"); playerTab = Find<VisualElement>("playerTabButton");
            date = Find<Label>("dateLabel"); stats = Find<Label>("worldStats");

            // The frame: the page's margin round the map, and the map's edge.
            frame = Put(Box("atlas-frame"), Shell, 0);
            frame.pickingMode = PickingMode.Ignore;
            frame.Add(Box("atlas-edge", PickingMode.Ignore));

            // Hidden: buttons that are tabs here.
            var spare = Put(Box("hidden"), Shell, 0);
            foreach (var b in new[] { "chronicleBookButton", "handBookButton", "chartsBookButton" }) Move(b, spare);

            // The left column.
            column = Put(Box("atlas-column", PickingMode.Ignore), Shell, Shell.IndexOf(Find<VisualElement>("dock")));
            titleCard = Box("atlas-title"); column.Add(titleCard);
            var inner = Box("atlas-title-inner"); titleCard.Add(inner);
            inner.Add(year = Words("atlas-year")); inner.Add(season = Words("atlas-season"));
            var buttons = Box("atlas-clock"); inner.Add(buttons);
            Move("playButton", buttons); Move("stepButton", buttons);
            buttons.Add(one = new Button(() => Ui.SetSpeed(1, false)) { text = "1\u00d7" });
            buttons.Add(four = new Button(() => Ui.SetSpeed(4, false)) { text = "4\u00d7" });
            buttons.Add(most = new Button(() => Ui.SetSpeed(Mathf.RoundToInt(App.Clock.SeasonsPerSecond), true)) { text = "Max" }); most.AddToClassList("atlas-last");
            var pace = Box("atlas-pace"); inner.Add(pace);
            Move("speedLabel", pace); Move("speedSlider", pace);

            railRow = Box("atlas-rail-row", PickingMode.Ignore); column.Add(railRow);
            Move("viewRail", railRow);
            var key = Box("atlas-key"); railRow.Add(key);
            var keyScroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }; keyScroll.AddToClassList("atlas-key-scroll"); key.Add(keyScroll);
            Move("legendLabel", keyScroll);
            keyScroll.Add(welfareKey = Box("atlas-welfare"));
            Move("faithLegend", keyScroll);
            Move("viewDetailsButton", key);

            column.Add(Box("atlas-gap", PickingMode.Ignore));
            Move("goalCard", column);
            hand = Box("atlas-hand"); column.Add(hand);
            var head = Box("spread"); hand.Add(head);
            var title = Words("atlas-h2"); title.text = "Your hand"; title.AddManipulator(new Clickable(() => Ui.SelectTab(ViewerUI.Tab.Player))); head.Add(title);
            head.Add(handInfluence = Words("atlas-strong"));
            var track = Box("atlas-hand-track"); hand.Add(track); track.Add(handFill = Box("atlas-hand-fill"));
            VisualElement line = null;
            for (int c = 0; c < HandNames.Length; c++)
            {
                int group = c;
                if (c % 3 == 0) { line = Box("atlas-hand-row"); hand.Add(line); }
                line.Add(new Button(() => OpenLevers(group)) { text = HandNames[c] });
            }

            // The page on the right.
            page = Put(Box("atlas-page"), Shell, Shell.IndexOf(Find<VisualElement>("dock")));
            page.Add(Shadow());
            var index = Box("atlas-index"); page.Add(index);
            Move("searchBox", index); Move("menuButton", index);
            Move("tabBar", page);
            var tabs = Find<VisualElement>("tabBar");
            var first = Put(Box("atlas-tabs"), tabs, 0); var second = Put(Box("atlas-tabs"), tabs, 1);
            first.Add(townTab = new Button(() => Ui.CloseBook()) { name = "atlasTown", text = "Town" }); townTab.AddToClassList("tab-button");
            second.AddToClassList("atlas-tabs-more"); Class("historyTabButton", "atlas-last"); Class("playerTabButton", "atlas-last");
            foreach (var b in new[] { "peopleTabButton", "polityTabButton", "chronicleTabButton", "historyTabButton" }) Move(b, first);
            foreach (var b in new[] { "timelineTabButton", "faithsTabButton", "techTabButton", "warTabButton", "tradeTabButton", "playerTabButton" }) Move(b, second);
            Move("leftPanel", page); Move("rightPanel", page);

            // The town's page: its square beside its name, the years under its curve, one more fact, and what happened lately.
            var town = Put(Box("atlas-town-head"), Find<VisualElement>("townPage"), 0);
            Move("settlementTitle", town);
            town.Add(square = Words("atlas-square"));
            var glance = Find<VisualElement>("townGlance"); var spark = Find<VisualElement>("townSpark");
            Put(sparkGoal = Words("atlas-spark-goal"), spark);
            Put(sparkYears = Box("spread"), glance, glance.IndexOf(spark) + 1); sparkYears.AddToClassList("atlas-spark-years");
            sparkYears.Add(sparkFrom = new Label()); sparkYears.Add(sparkTo = new Label());
            Class("townGlance", "atlas-glance");
            var goodsRow = Put(Fact("Goods in store", ""), glance); goods = goodsRow.Q<Label>(null, "atlas-strong");
            var scroll = Find<ScrollView>("settlementScroll");
            Put(latelyTitle = Words("section-title"), scroll, scroll.IndexOf(Find<VisualElement>("townLevers"))); latelyTitle.text = "Lately";
            Put(lately = Box("atlas-lately"), scroll, scroll.IndexOf(Find<VisualElement>("townLevers")));

            if (Ui.DockTimeline is AtlasTimeline ruler) ruler.Caption = Caption;
            Shell.RegisterCallback<PointerDownEvent>(Pressed, TrickleDown.TrickleDown);
            cards = new[] { titleCard, railRow, Find<VisualElement>("goalCard"), hand };
            foreach (var card in new[] { titleCard, railRow, hand }) card.RegisterCallback<GeometryChangedEvent>(CardsMoved);
            FillWelfareKey();
            shownTown = App.SelectedSettlement; shownPerson = Ui.PersonShown; shownWhy = Ui.WhyEventId;
            Follow();
        }

        protected override void Release()
        {
            base.Release();
            Shell.RemoveFromClassList("atlas-low");
            Shell.UnregisterCallback<PointerDownEvent>(Pressed, TrickleDown.TrickleDown);
        }

        static VisualElement Box(string cls, PickingMode picking = PickingMode.Position) { var e = new VisualElement { pickingMode = picking }; e.AddToClassList(cls); return e; }
        static Label Words(string cls) { var l = new Label(); l.AddToClassList(cls); return l; }

        /// <summary>The page lies on the map: a soft shadow along its left edge.</summary>
        static VisualElement Shadow()
        {
            var s = Box("atlas-shadow", PickingMode.Ignore);
            s.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var r = s.contentRect; const int n = 9;
                for (int i = 0; i < n; i++)
                {
                    float a = (i + 1f) / n;
                    p.fillColor = new Color(0.11f, 0.17f, 0.21f, 0.11f * a * a);
                    p.BeginPath(); p.MoveTo(new Vector2(r.width * i / n, 0)); p.LineTo(new Vector2(r.width * (i + 1) / n, 0)); p.LineTo(new Vector2(r.width * (i + 1) / n, r.height)); p.LineTo(new Vector2(r.width * i / n, r.height)); p.ClosePath(); p.Fill();
                }
            };
            return s;
        }

        void FillWelfareKey()
        {
            foreach (var (c, text) in new[] { (Palette.Normal, "doing fine"), (Palette.Famine, "in famine"), (Palette.Riot, "rioted lately"), (Palette.Empty, "no one lives there") })
            {
                var item = Box("faith-legend-item"); var mark = Box("faith-swatch"); mark.style.backgroundColor = c; item.Add(mark);
                var l = Words("legend-label"); l.text = text; item.Add(l); welfareKey.Add(item);
            }
        }

        // ---------- the map's place ----------

        public override void Fit(float topBarHeight, bool shown) { }

        /// <summary>Between the column and the page, and the frame's whole height. The map keeps a margin of sea round the
        /// outermost sites for the height; across, the land may run up to the cards.</summary>
        public override Rect MapSpace(Rect usual)
        {
            float w = Shell.layout.width, h = Shell.layout.height;
            if (!(w > 900) || !(h > 300)) return usual;
            float x0 = ColumnRight, x1 = w - Margin - PageWidth, side = App.Map != null ? App.Map.Side : 8, half = side * 0.5f;
            float more = App.Map != null && App.Map.Look != null ? (x1 - x0) * (App.Map.Look.HalfExtent(side) / (half + 0.24f) - 1) / 2 : 0;
            return new Rect((x0 - more) / w, (Margin + RulerHeight) / h, (x1 - x0 + 2 * more) / w, (h - 2 * Margin - RulerHeight) / h);
        }

        void CardsMoved(GeometryChangedEvent e) { if (e.oldRect.size != e.newRect.size) Ui.RefreshMapLabels(); }

        // ---------- names on the map ----------

        const float SmallName = 13, BigName = 16, PickedName = 20;
        const int BigTown = 24000;
        // How wide A to Z and a to z are in thousandths of the letters' height: the italic, and the bold of the town picked.
        static readonly int[] Italic = { 748, 715, 742, 805, 713, 644, 798, 859, 392, 380, 743, 695, 994, 815, 804, 653, 804, 740, 589, 735, 778, 734, 1029, 744, 716, 697, 604, 575, 498, 603, 485, 324, 527, 595, 340, 306, 560, 316, 891, 629, 557, 566, 571, 455, 441, 339, 618, 614, 905, 568, 546, 556 };
        static readonly int[] Bold = { 781, 751, 813, 878, 731, 684, 855, 923, 425, 409, 807, 699, 1073, 878, 869, 694, 869, 778, 647, 778, 821, 781, 1212, 840, 745, 730, 585, 658, 571, 674, 604, 422, 584, 681, 360, 330, 668, 356, 1008, 684, 642, 677, 663, 494, 469, 406, 664, 631, 978, 656, 630, 571 };

        readonly HashSet<string> bigNames = new HashSet<string>();
        World bigWorld; int bigSeason = -1;

        static float Width(string s, int[] table, float size)
        {
            float w = 0;
            foreach (char c in s) w += c >= 'A' && c <= 'Z' ? table[c - 'A'] : c >= 'a' && c <= 'z' ? table[26 + c - 'a'] : 480;
            return w * size / 1000;
        }

        bool IsBig(string name)
        {
            var w = App.World;
            if (w != bigWorld || w.Season / 4 != bigSeason)
            {
                bigWorld = w; bigSeason = w.Season / 4; bigNames.Clear();
                foreach (var s in w.Settlements) if (s.Alive && s.Population > BigTown) bigNames.Add(Names.Settlement(w, s.Id));
            }
            return bigNames.Contains(name);
        }

        public override int LabelCount { get { return 80; } }
        public override bool RealmNames { get { return false; } }
        /// <summary>A realm's colour in ink: its own is too pale to read on paper.</summary>
        public override Color RealmNameColor(Color realm) { Color.RGBToHSV(realm, out float h, out float s, out float _); return Color.HSVToRGB(h, Mathf.Min(1, s * 1.5f), 0.42f); }

        public override Vector2 LabelSize(string text, MapLabelKind kind)
        {
            if (kind == MapLabelKind.Selected) return new Vector2(Width(text, Bold, PickedName) + 3, 25);
            float size = IsBig(text) ? BigName : SmallName;
            return new Vector2(Width(text, Italic, size) + 3, size * 1.3f);
        }
        public override float LabelGap(MapLabelKind kind) { return kind == MapLabelKind.Selected ? 0.09f : 0.01f; }
        public override void DressLabel(Label l, MapLabelKind kind, Settlement town)
        {
            if (kind == MapLabelKind.Town && IsBig(l.text)) l.AddToClassList("big");
            if (kind == MapLabelKind.Selected && town != null && Tinted(town)) l.AddToClassList("tinted"); // red can't be read there
        }

        /// <summary>Whether this view washes the land under a town in a colour.</summary>
        bool Tinted(Settlement town)
        {
            switch (App.Map.Mode)
            {
                case MapView.MapMode.Polity: case MapView.MapMode.Wars: return town.PolityId > 0;
                case MapView.MapMode.Faith: return town.MajorityBelief > 0;
                case MapView.MapMode.Technology: case MapView.MapMode.Soil: return true;
                default: return false;
            }
        }

        /// <summary>Inside the frame and clear of the cards.</summary>
        public override bool LabelFits(Rect label, Rect area)
        {
            if (label.xMin < area.xMin + 3 || label.yMin < area.yMin + 2 || label.xMax > area.xMax - 5 || label.yMax > area.yMax - 2) return false;
            if (Ui.PanelsHidden) return true;
            var from = mapArea.worldBound;
            foreach (var card in cards)
            {
                var b = card.worldBound;
                if (!float.IsNaN(b.width) && new Rect(b.x - from.x - 4, b.y - from.y - 4, b.width + 8, b.height + 8).Overlaps(label)) return false;
            }
            return true;
        }

        // ---------- the frame's letters ----------

        float letteredSize, letteredWidth; Vector2 letteredAt;

        void LetterFrame()
        {
            var map = App.Map;
            float w = Shell.layout.width, h = Shell.layout.height;
            if (map == null || map.MapCamera == null || !(w > 0) || !(h > 0) || Screen.width <= 0) return;
            float left = Shell.ClassListContains("menu-open") && !float.IsNaN(mapArea.worldBound.x) ? mapArea.worldBound.x - Shell.worldBound.x : Margin;
            Vector2 a = map.MapToScreen(Vector2.zero), b = map.MapToScreen(Vector2.one);
            if (Mathf.Abs(a.x - letteredAt.x) + Mathf.Abs(a.y - letteredAt.y) < 0.1f && Mathf.Abs(b.x - a.x - letteredSize) < 0.01f && letteredWidth == w + h * 7 + left * 13) return;
            letteredAt = a; letteredSize = b.x - a.x; letteredWidth = w + h * 7 + left * 13;
            float s = AtlasMap.SquareSide(map.Side), kx = w / Screen.width, ky = h / Screen.height; var c = AtlasMap.Corner(map.Side);
            float right = Ui.PanelsHidden ? w - Margin : w - Margin - PageWidth, foot = Ui.PanelsHidden ? h - Margin : h - Margin - RulerHeight;
            for (int i = 0; i < 26; i++)
            {
                var l = Mark(letters, i, AtlasMap.Column(i), "atlas-letter");
                if (l == null) break;
                float x = map.MapToScreen(new Vector2(c.x + (i + 0.5f) * s, 0)).x * kx;
                Show(l, x > left + 14 && x < right - 10); l.style.left = x - 20;
            }
            for (int i = 0; i < 20; i++)
            {
                var l = Mark(figures, i, (i + 1).ToString(Inv), "atlas-figure");
                float y = h - map.MapToScreen(new Vector2(0, c.y - (i + 0.5f) * s)).y * ky;
                Show(l, y > Margin + 10 && y < foot - 10); l.style.top = y - 10;
            }
        }

        Label Mark(List<Label> all, int i, string text, string cls)
        {
            if (i < all.Count) return all[i];
            var l = Words(cls); l.text = text; l.pickingMode = PickingMode.Ignore; frame.Add(l); all.Add(l);
            return l;
        }

        static void Show(VisualElement e, bool on) { e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        // ---------- which page ----------

        int shownTown, shownPerson; ulong shownWhy; bool pressedInBook;

        void Pressed(PointerDownEvent e) { var at = e.target as VisualElement; pressedInBook = at != null && book.Contains(at); }

        /// <summary>Turn to the town or person when another was picked, unless the book asked for it: a chronicle line opens its
        /// Why? and the person in it, a realm's town only shows where it is; and a plan being made keeps its page.</summary>
        void Turn()
        {
            int town = App.SelectedSettlement, person = Ui.PersonFront ? Ui.PersonShown : 0; ulong why = Ui.WhyVisible ? Ui.WhyEventId : 0;
            bool otherTown = town != shownTown && town > 0, otherPerson = person != shownPerson && person > 0, otherWhy = why != shownWhy && why != 0;
            shownTown = town; shownPerson = person; shownWhy = why;
            if (!Ui.BookOpen || otherWhy) return;
            bool planning = playerTab.ClassListContains("selected");
            if (otherPerson || otherTown && !pressedInBook && !planning) Ui.CloseBook();
        }

        /// <summary>Show the page the viewer's state asks for.</summary>
        void Follow()
        {
            page.EnableInClassList("book-open", Ui.BookOpen);
            townTab.EnableInClassList("selected", !Ui.BookOpen);
            string name = Ui.PersonFront ? "Person" : "Town";
            if (townTab.text != name) townTab.text = name;
            Shell.EnableInClassList("atlas-low", Shell.layout.height < 870); // the column would not fit
            bool fast = App.Clock.FastForward; float pace = App.Clock.SeasonsPerSecond;
            one.EnableInClassList("on", !fast && Mathf.Approximately(pace, 1)); four.EnableInClassList("on", !fast && Mathf.Approximately(pace, 4)); most.EnableInClassList("on", fast);
        }

        void OpenLevers(int group)
        {
            Ui.SelectTab(ViewerUI.Tab.Player);
            string name = Ui.LeverGroupTexts.ElementAt(group);
            var scroll = Find<ScrollView>("playerScroll");
            var head = scroll.Query<Label>(null, "faith-group").Where(l => l.text == name).First();
            if (head == null) return;
            for (VisualElement p = head.parent; p != null && p != scroll; p = p.parent) if (p is Foldout f) f.value = true;
            scroll.schedule.Execute(() => { if (scroll.panel != null) scroll.scrollOffset = new Vector2(0, head.worldBound.y - scroll.contentContainer.worldBound.y - 4); }).StartingIn(40);
        }

        // ---------- filling in ----------

        public override void Tick(float dt)
        {
            var w = App.World; int mode = App.Map != null ? (int)App.Map.Mode : -1, season = w != null ? w.Season : -1;
            if (w != filledWorld || season != filledSeason || mode != filledMode || App.SelectedSettlement != filledTown) Refresh(); // also while time stands still
            Turn(); Follow(); LetterFrame(); ShowDate();
        }

        World filledWorld; int filledSeason = -1, filledMode = -1, filledTown = -1;

        string datedBy, countedBy;
        /// <summary>"Year 143, Autumn" as a title and a line under it; or that a world is being made.</summary>
        void ShowDate()
        {
            if ((object)datedBy == date.text && (object)countedBy == stats.text) return; // the same strings: nothing was set since
            datedBy = date.text; countedBy = stats.text;
            int at = datedBy.IndexOf(", ", StringComparison.Ordinal);
            bool plain = datedBy.StartsWith("Year ", StringComparison.Ordinal) && at > 0;
            year.text = plain ? datedBy.Substring(0, at) : "Kleio";
            season.text = plain ? datedBy.Substring(at + 2) + ". " + countedBy : datedBy;
        }

        public override void Refresh()
        {
            var w = App.World;
            filledWorld = w; filledSeason = w != null ? w.Season : -1; filledMode = App.Map != null ? (int)App.Map.Mode : -1; filledTown = App.SelectedSettlement;
            Follow(); ShowDate(); LetterFrame();
            if (w == null) return;
            handInfluence.text = w.Player.Influence.ToString("0", Inv) + " influence";
            handFill.style.width = Length.Percent(w.Player.InfluenceMax > 0 ? Mathf.Clamp01((float)(w.Player.Influence / w.Player.InfluenceMax)) * 100 : 0);
            Show(welfareKey, App.Map != null && App.Map.Mode == MapView.MapMode.State);

            var s = App.SelectedSettlementObject;
            Show(square, s != null); Show(latelyTitle, s != null); Show(lately, s != null);
            if (s == null) { latelyOf = 0; return; }
            square.text = "square " + AtlasMap.SquareOf(App.Map.At(w.Sites[s.SiteId - 1]), App.Map.Side);
            goods.text = s.Goods.ToString("N0", Inv);
            var st = w.Player.Scenario;
            bool aimed = st != null && st.Outcome == 0 && st.Id == Scenarios.City && st.Target == s.Id && st.Goal > 0;
            Show(sparkGoal, aimed);
            if (aimed) sparkGoal.text = "goal " + st.Goal.ToString("N0", Inv) + " by year " + World.YearOf(st.EndSeason);
            int from = w.Year;
            if (App.History.SettlementPopulation.TryGetValue(s.Id, out var past)) for (int i = 0; i < past.Count; i++) if (!float.IsNaN(past[i])) { from = App.History.Years[i]; break; }
            sparkFrom.text = "year " + from; sparkTo.text = w.Year.ToString(Inv);
            Show(sparkYears, w.Year - from >= 2);
            FillLately(w, s);
        }

        // ---------- the town ----------

        static VisualElement Fact(string name, string value)
        {
            var row = Box("atlas-fact"); row.Add(new Label(name));
            var v = Words("atlas-strong"); v.text = value; row.Add(v);
            return row;
        }

        public override VisualElement TownFact(string name, string value, float share, Color c)
        {
            return Fact(name == "Techniques" ? "Techniques known" : name, name == "Soil" ? value + " of its best" : value);
        }

        public override void DrawPlayMark(Painter2D p, Rect r, bool playing) { } // the word is enough

        /// <summary>The curve in red over a pale wash of it, on an ink line; the goal, when this town has one, dashed over it.</summary>
        public override void DrawSpark(Painter2D p, Rect r, SparkLook s)
        {
            float min = float.MaxValue, max = 1;
            foreach (float v in s.Values) { min = Mathf.Min(min, v); max = Mathf.Max(max, v); }
            float lo = min * 0.8f, top = s.Goal > 0 ? 18 : 6, foot = r.height - 1, span = Mathf.Max(1, Mathf.Max(max, s.Goal) - lo);
            int n = s.Values.Count;
            float Y(float v) { return foot - (v - lo) / span * (foot - top); }
            Vector2 At(int i) { return new Vector2(i * r.width / (n - 1), Y(s.Values[i])); }
            var c = Palette.Spark; var ink = Palette.TimeAxis;
            p.fillColor = new Color(c.r, c.g, c.b, 0.14f);
            p.BeginPath(); p.MoveTo(new Vector2(0, foot)); for (int i = 0; i < n; i++) p.LineTo(At(i)); p.LineTo(new Vector2(r.width, foot)); p.ClosePath(); p.Fill();
            p.strokeColor = c; p.lineWidth = 2; p.lineJoin = LineJoin.Round;
            p.BeginPath(); p.MoveTo(At(0)); for (int i = 1; i < n; i++) p.LineTo(At(i)); p.Stroke();
            p.strokeColor = ink; p.lineWidth = 1;
            p.BeginPath(); p.MoveTo(new Vector2(0, foot + 0.5f)); p.LineTo(new Vector2(r.width, foot + 0.5f)); p.Stroke();
            if (s.Goal <= 0) return;
            float y = Y(s.Goal);
            p.BeginPath(); for (float x = 0; x < r.width; x += 7) { p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(Mathf.Min(r.width, x + 4), y)); } p.Stroke();
        }

        const int LatelyShown = 3;
        int latelyOf, latelySeen; World latelyWorld;
        readonly List<ulong> latelyEvents = new List<ulong>(), latelyRows = new List<ulong>(); // newest first

        /// <summary>The last few things to happen in the town, each with its Why? The chronicle is read back once for a town;
        /// after that only what is new.</summary>
        void FillLately(World w, Settlement s)
        {
            var c = w.Chronicle;
            if (latelyWorld != w || latelyOf != s.Id || c.Count < latelySeen) { latelyWorld = w; latelyOf = s.Id; latelySeen = 0; latelyEvents.Clear(); latelyRows.Clear(); lately.Clear(); }
            var found = new List<ulong>();
            for (int i = c.Count - 1; i >= latelySeen && found.Count < LatelyShown; i--)
                if (c[i].Settlement == s.Id && c[i].Season >= 0 && c[i].Type != WorldEventType.Intervention // the hand stays unseen
                    && !(c[i].Type == WorldEventType.Bond && c[i].Detail == "married" && c[i].Causes.Count > 0)) found.Add(c[i].Id); // the decision to marry tells it, with the reason
            latelySeen = c.Count;
            latelyEvents.InsertRange(0, found);
            if (latelyEvents.Count > LatelyShown) latelyEvents.RemoveRange(LatelyShown, latelyEvents.Count - LatelyShown);
            if (latelyEvents.SequenceEqual(latelyRows) && lately.childCount > 0) return;
            latelyRows.Clear(); latelyRows.AddRange(latelyEvents);
            lately.Clear();
            if (latelyEvents.Count == 0) { var none = Words("dim"); none.text = "Nothing worth writing down yet."; lately.Add(none); return; }
            foreach (ulong id in latelyEvents)
            {
                ulong ev = id; var e = MapView.EventById(w, id);
                if (e == null) continue;
                var row = Box("atlas-news"); lately.Add(row);
                var when = Words("atlas-news-year"); when.text = World.YearOf(e.Season).ToString(Inv); row.Add(when);
                var what = Words("atlas-news-text"); what.text = EventText.Sentence(Ui.Story, e, s.Id) + "  <color=#a8321f>Why?</color>"; row.Add(what);
                row.AddManipulator(new Clickable(() => Ui.ShowWhy(ev)));
            }
        }

        // ---------- the ruler's words ----------

        string Caption(ulong id)
        {
            var w = App.World; var e = w != null ? MapView.EventById(w, id) : null;
            if (e == null) return null;
            string place = e.Settlement > 0 ? Names.Settlement(w, e.Settlement) : null;
            switch (e.Type)
            {
                case WorldEventType.Pandemic: return "The great plague";
                case WorldEventType.Plague: return "Plague in " + place;
                case WorldEventType.Famine: return "Famine in " + place;
                case WorldEventType.IdeaFounded: case WorldEventType.Schism: case WorldEventType.Syncretism:
                {
                    var idea = Ui.Story != null ? Ui.Story.IdeaOf(e) : null;
                    return idea != null ? idea.Name + " founded" : null;
                }
                case WorldEventType.Prophet: return "A prophet in " + place;
                case WorldEventType.Riot: return "Riots in " + place;
                case WorldEventType.Faction: return "A rising in " + place;
                case WorldEventType.Secession: return place + " breaks away";
                case WorldEventType.RealmSplit: return "The realm of " + place + " breaks apart";
                case WorldEventType.WarDeclared:
                {
                    var war = e.War > 0 && e.War <= w.Wars.Count ? w.Wars[e.War - 1] : null;
                    int capital = war != null ? w.Polities[war.Defender - 1].Capital : 0;
                    return capital > 0 ? "War on " + Names.Settlement(w, capital) : "War";
                }
                case WorldEventType.Battle: return "Battle of " + place;
                case WorldEventType.Conquest: return "The fall of " + place;
                default: return null;
            }
        }
    }
}
