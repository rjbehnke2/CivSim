using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The night sky layout (D118): the map fills the window and everything else floats over it. The rail on the left
    /// picks what the map shows; the book (rightPanel: the ten tabs and Why?) opens beside it on demand; the inspector
    /// on the right (leftPanel) shows the selected town or, over it, a person; the goal card and the search box sit at
    /// the top and the dock (clock and timeline) at the bottom. This file holds what the layout added: the book's
    /// opening and closing, the goal card, the search, a town at a glance, the quick levers and the timeline.
    /// </summary>
    public sealed partial class ViewerUI
    {
        public const int SearchResultsShown = 8;
        /// <summary>The least Timeline.Significance of an event marked on the dock's timeline.</summary>
        public const double MarkSignificance = 2.0;
        static readonly LeverKind[] TownLevers = { LeverKind.Bounty, LeverKind.EnrichSoil, LeverKind.Raise };
        static readonly LeverKind[] PersonLevers = { LeverKind.Vision, LeverKind.Whisper, LeverKind.Inspire };
        static readonly Color Gold = new Color(1f, 0.82f, 0.48f), Ink = new Color(0.08f, 0.11f, 0.27f);

        VisualElement topBar, mapFoot, bookPanel, inspector, goalCard, goalTrack, goalFill, goalFoot, searchResults, townGlance, townSpark, townBars, townLevers, personLevers;
        Label bookTitle, goalTitle, goalText, goalNow, goalEnd, searchHint, townPeople, townPeak, settlementBrief, notablesTitle;
        TextField searchField;
        Button viewDetailsButton;
        SkyTimeline timeline;
        bool personFront;

        // ---------- what the check reads ----------

        public bool BookOpen { get { return bookPanel != null && !bookPanel.ClassListContains("hidden"); } }
        public string BookTitleText { get { return bookTitle.text; } }
        /// <summary>The person on the card, 0 for none.</summary>
        public int PersonShown { get { return shownCharacter; } }
        public bool PersonFront { get { return inspector.ClassListContains("person-open"); } }
        public bool InspectorShown { get { return !inspector.ClassListContains("empty"); } }
        public string GoalTitleText { get { return goalTitle.text; } }
        public string GoalText { get { return goalText.text; } }
        public string GoalNowText { get { return goalNow.text; } }
        public string GoalEndText { get { return goalEnd.text; } }
        public float GoalFill { get { return goalFill.style.width.value.value / 100f; } }
        public string TownPeopleText { get { return townPeople.text; } }
        public SkyTimeline DockTimeline { get { return timeline; } }
        public string SearchText { get { return searchField.value; } set { searchField.SetValueWithoutNotify(value); RefreshSearch(); } }
        public IReadOnlyList<string> SearchResultTexts { get { return found.Select(f => f.text).ToList(); } }
        public void ClickSearchResult(int i) { PickFound(i); }
        /// <summary>Click a quick lever on the town's card, or (person) on the person's.</summary>
        public void ClickQuickLever(LeverKind kind, bool person) { QuickLever(kind, person); }

        void InitSky()
        {
            topBar = Q<VisualElement>("topBar"); mapFoot = Q<VisualElement>("mapFoot");
            topBar.RegisterCallback<GeometryChangedEvent>(_ => FitPanels());
            mapFoot.RegisterCallback<GeometryChangedEvent>(_ => { app.OnMapAreaResized(); RefreshMapLabels(); });
            bookPanel = Q<VisualElement>("rightPanel");
            inspector = Q<VisualElement>("leftPanel");
            bookTitle = Q<Label>("bookTitle");
            goalCard = Q<VisualElement>("goalCard"); goalTrack = Q<VisualElement>("goalTrack"); goalFill = Q<VisualElement>("goalFill"); goalFoot = Q<VisualElement>("goalFoot");
            goalTitle = Q<Label>("goalTitle"); goalText = Q<Label>("goalText"); goalNow = Q<Label>("goalNow"); goalEnd = Q<Label>("goalEnd");
            searchField = Q<TextField>("searchField"); searchHint = Q<Label>("searchHint"); searchResults = Q<VisualElement>("searchResults");
            townGlance = Q<VisualElement>("townGlance"); townSpark = Q<VisualElement>("townSpark"); townBars = Q<VisualElement>("townBars");
            townPeople = Q<Label>("townPeople"); townPeak = Q<Label>("townPeak");
            townLevers = Q<VisualElement>("townLevers"); personLevers = Q<VisualElement>("personLevers");
            settlementBrief = Q<Label>("settlementBrief"); notablesTitle = Q<Label>("notablesTitle");
            viewDetailsButton = Q<Button>("viewDetailsButton");

            Q<Button>("bookCloseButton").clicked += CloseBook;
            Q<Button>("chronicleBookButton").clicked += () => ToggleBook(Tab.Chronicle);
            Q<Button>("handBookButton").clicked += () => ToggleBook(Tab.Player);
            Q<Button>("chartsBookButton").clicked += () => ToggleBook(Tab.History);
            // With the book open it turns to what the map now shows, unless a plan is being made in it.
            foreach (var b in new[] { stateModeButton, polityModeButton, faithModeButton, techModeButton, soilModeButton, warModeButton, tradeModeButton, resourceModeButton, peopleModeButton })
                b.clicked += () => { if (BookOpen && tab != Tab.Player) SelectTab(TabFor(app.Map.Mode)); };
            viewDetailsButton.clicked += () => SelectTab(TabFor(app.Map.Mode));
            goalCard.AddManipulator(new Clickable(() => { SelectTab(Tab.Player); Reveal(playerScroll, scenarioDropdown); }));

            // The list hangs over the map and the cards (they come later in the tree than the search box), under the menus.
            var shell = Q<VisualElement>("viewerRoot"); var box = Q<VisualElement>("searchBox");
            shell.Insert(shell.IndexOf(Q<VisualElement>("pauseLayer")), searchResults);
            box.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var at = shell.WorldToLocal(box.worldBound);
                searchResults.style.left = at.x; searchResults.style.top = at.yMax + 6; searchResults.style.width = at.width;
            });

            searchField.RegisterValueChangedCallback(e => { if (e.target == searchField) RefreshSearch(); });
            searchField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                if (found.Count > 0) PickFound(0);
                e.StopPropagation();
            }, TrickleDown.TrickleDown);

            playButton.generateVisualContent += DrawPlayMark;
            townSpark.generateVisualContent += DrawSpark;
            timeline = new SkyTimeline
            {
                Describe = id => { var e = MapView.EventById(app.World, id); return e == null ? "" : "Year " + World.YearOf(e.Season) + ". " + EventText.Sentence(Story, e); },
                Clicked = ShowWhy,
            };
            Q<VisualElement>("timelineHost").Add(timeline);
            FoldPlayerSections();
            ShowPage();
        }

        /// <summary>The inspector and the map reach up beside the goal card and under the search box; how far depends on how
        /// many lines the goal takes.</summary>
        void FitPanels()
        {
            float h = topBar.layout.height;
            bool on = h > 0 && !PanelsHidden;
            inspector.style.marginTop = on ? 18 - h : new StyleLength(StyleKeyword.Null);
            mapArea.style.marginTop = on ? 68 - h : new StyleLength(StyleKeyword.Null);
        }

        // ---------- the book ----------

        /// <summary>The book's names for the tabs (the tab enum keeps the older ones).</summary>
        public static string TabName(Tab t)
        {
            return t == Tab.Technology ? "Learning" : t == Tab.Polities ? "Realms" : t == Tab.Player ? "Your hand" : t == Tab.History ? "Charts" : t.ToString();
        }

        /// <summary>The tab that tells more about what the map shows.</summary>
        public static Tab TabFor(MapView.MapMode m)
        {
            switch (m)
            {
                case MapView.MapMode.Faith: return Tab.Faiths;
                case MapView.MapMode.Technology: case MapView.MapMode.Soil: return Tab.Technology;
                case MapView.MapMode.Polity: return Tab.Polities;
                case MapView.MapMode.Wars: return Tab.Wars;
                case MapView.MapMode.Trade: case MapView.MapMode.Resources: return Tab.Trade;
                case MapView.MapMode.People: return Tab.People;
                default: return Tab.Chronicle;
            }
        }

        void OpenBook()
        {
            if (!BookOpen) { bookPanel.RemoveFromClassList("hidden"); Appear(bookPanel); }
            ShowBookButtons();
        }

        public void CloseBook()
        {
            bookPanel.AddToClassList("hidden");
            ShowReachOnMap(); // the plan's rings go with its page
            ShowBookButtons();
        }

        void ToggleBook(Tab t) { if (BookOpen && tab == t) CloseBook(); else SelectTab(t); }

        void ShowBookButtons()
        {
            bookTitle.text = TabName(tab);
            Q<Button>("chronicleBookButton").EnableInClassList("open", BookOpen && tab == Tab.Chronicle);
            Q<Button>("handBookButton").EnableInClassList("open", BookOpen && tab == Tab.Player);
            Q<Button>("chartsBookButton").EnableInClassList("open", BookOpen && tab == Tab.History);
        }

        /// <summary>Your hand in folds, what is used most first: the plan and the levers open, the rest a click away.</summary>
        void FoldPlayerSections()
        {
            var box = playerScroll.contentContainer;
            var folds = new List<Foldout>();
            var loose = new List<VisualElement>();
            Foldout into = null;
            foreach (var e in box.Children().ToList())
            {
                if (e is Label l && l.ClassListContains("section-title")) { into = new Foldout { text = l.text, value = false }; folds.Add(into); continue; }
                if (into == null) loose.Add(e); else into.Add(e);
            }
            box.Clear();
            foreach (var e in loose) box.Add(e);
            string[] first = { "Influence", "Plan", "Levers", "Interventions", "Scenario", "Storyteller", "Saves" };
            foreach (var f in folds.OrderBy(f => { int i = Array.IndexOf(first, f.text); return i < 0 ? first.Length : i; }))
            {
                f.value = f.text == "Influence" || f.text == "Plan" || f.text == "Levers";
                box.Add(f);
            }
        }

        /// <summary>Scroll to an element, opening the folds it is in.</summary>
        static void Reveal(ScrollView scroll, VisualElement e)
        {
            for (var p = e.parent; p != null && p != scroll; p = p.parent) if (p is Foldout f) f.value = true;
            scroll.schedule.Execute(() => { if (scroll.panel != null && scroll.Contains(e)) scroll.ScrollTo(e); }).StartingIn(30);
        }

        // ---------- the inspector ----------

        /// <summary>The town's page, or over it the person's when one is open and was opened last.</summary>
        void ShowPage()
        {
            bool person = personFront && shownCharacter > 0, town = app.SelectedSettlementObject != null;
            int subject = person ? -shownCharacter : app.SelectedSettlement;
            if (subject != pageShown) { pageShown = subject; Appear(inspector); }
            inspector.EnableInClassList("person-open", person);
            inspector.EnableInClassList("empty", !person && !town);
            townGlance.EnableInClassList("hidden", !town);
            townLevers.EnableInClassList("hidden", !town);
        }

        int pageShown;

        void RefreshSky()
        {
            FitPanels();
            RefreshGoal();
            RefreshGlance();
            RefreshTimelineStrip();
            ShowPage();
        }

        static float Fraction(double v) { return double.IsNaN(v) ? 0 : Mathf.Clamp01((float)v); }

        void RefreshGoal()
        {
            var w = app.World;
            if (w == null) return;
            var st = w.Player.Scenario;
            goalTrack.EnableInClassList("hidden", st == null);
            goalFoot.EnableInClassList("hidden", st == null);
            if (st == null) { goalTitle.text = "Free play"; goalText.text = "No goal. Click here to choose one."; return; }
            goalTitle.text = Scenarios.Def(st.Id).Name;
            string line = Scenarios.Describe(w, st).Split('\n')[0];
            goalText.text = line.Substring(line.IndexOf(": ", StringComparison.Ordinal) + 2);
            int left = Math.Max(0, World.YearOf(st.EndSeason) - w.Year);
            goalEnd.text = st.Outcome > 0 ? "won in year " + World.YearOf(st.OutcomeSeason) : st.Outcome < 0 ? "lost in year " + World.YearOf(st.OutcomeSeason)
                : left + (left == 1 ? " year to go" : " years to go");
            // A town's growth reads best as people of the goal; the others as the scenario's own progress.
            bool city = st.Id == Scenarios.City && st.Goal > 0;
            double people = city ? st.Outcome == 0 && st.Target > 0 && st.Target <= w.Settlements.Count ? w.Settlements[st.Target - 1].Population : st.Value : 0;
            goalNow.text = city ? N((long)people) + " of " + N((long)st.Goal) : Pct(st.Progress) + " there";
            goalFill.style.width = Length.Percent(100 * Fraction(city ? people / st.Goal : st.Progress));
        }

        readonly List<float> spark = new List<float>();

        void RefreshGlance()
        {
            var w = app.World; var s = app.SelectedSettlementObject;
            spark.Clear();
            notablesTitle.EnableInClassList("hidden", s == null);
            if (w == null || s == null) { settlementBrief.text = ""; return; }
            int pol = HistoryRecorder.PolityOfLive(w, s);
            settlementBrief.text = !s.Alive ? "No one lives here now." : (pol > 0 ? "Part of " + Names.Polity(w, pol) + ". " : "Independent. ")
                + (s.MajorityBelief > 0 ? "Follows " + w.IdeaById(s.MajorityBelief).Name + "." : "Of many beliefs.");
            townPeople.text = N(s.Population) + " people";
            townPeak.text = "";
            if (app.History.SettlementPopulation.TryGetValue(s.Id, out var pop))
            {
                int best = -1;
                for (int i = 0; i < pop.Count; i++) if (!float.IsNaN(pop[i]) && (best < 0 || pop[i] > pop[best])) best = i;
                if (best >= 0 && pop[best] > s.Population) townPeak.text = "peak " + N((long)pop[best]) + " in year " + app.History.Years[best];
                spark.AddRange(pop.Where(v => !float.IsNaN(v)));
            }
            spark.Add(s.Population);
            townSpark.EnableInClassList("hidden", spark.Count < 3); // a world just made has no past to draw
            townSpark.MarkDirtyRepaint();

            townBars.Clear();
            GlanceBar("Food", s.FoodSatisfaction, Pct(s.FoodSatisfaction) + " of need", new Color(1f, 0.7f, 0.42f));
            GlanceBar("Soil", s.SoilQuality, Pct(s.SoilQuality), new Color(0.5f, 0.88f, 0.69f));
            GlanceBar("Techniques", TechSystem.KnownCount(s) / (double)Techs.Count, TechSystem.KnownCount(s) + " of " + Techs.Count, SkyTimeline.PeopleColor);
            FillQuickLevers(townLevers, TownLevers, false);
            if (shownCharacter > 0) FillQuickLevers(personLevers, PersonLevers, true);
        }

        void GlanceBar(string name, double share, string value, Color c)
        {
            var box = new VisualElement(); box.AddToClassList("glance-bar");
            var line = new VisualElement(); line.AddToClassList("spread");
            line.Add(new Label(name));
            var v = new Label(value); v.AddToClassList("dim"); line.Add(v);
            var track = new VisualElement(); track.AddToClassList("bar-track");
            var fill = new VisualElement(); fill.AddToClassList("bar-fill");
            fill.style.width = Length.Percent(100 * Fraction(share)); fill.style.backgroundColor = c;
            track.Add(fill); box.Add(line); box.Add(track); townBars.Add(box);
        }

        /// <summary>"Lend a hand": a few levers for this town or person with their cost, and the way to all of them. Built
        /// once a target; later refreshes change only the numbers, so a click in progress is not lost.</summary>
        void FillQuickLevers(VisualElement box, LeverKind[] kinds, bool person)
        {
            var w = app.World;
            if (box.childCount == 0)
            {
                var head = new VisualElement(); head.AddToClassList("spread");
                var title = new Label("Lend a hand"); title.AddToClassList("quick-title"); head.Add(title);
                var have = new Label { name = "quickInfluence" }; have.AddToClassList("quick-influence"); head.Add(have);
                box.Add(head);
                foreach (var kind in kinds)
                {
                    var k = kind;
                    var b = new Button(() => QuickLever(k, person)) { name = "quick" + k }; b.AddToClassList("quick-lever");
                    b.Add(new Label(Cap(PlayerSystem.Def(k).Name)) { pickingMode = PickingMode.Ignore });
                    var cost = new Label { name = "cost", pickingMode = PickingMode.Ignore }; cost.AddToClassList("quick-cost"); b.Add(cost);
                    box.Add(b);
                }
                var all = new Button(() => { SelectTab(Tab.Player); Reveal(playerScroll, leverList); }) { text = "All " + PlayerSystem.Defs.Length + " levers" }; all.AddToClassList("quick-all");
                box.Add(all);
            }
            box.Q<Label>("quickInfluence").text = w.Player.Influence.ToString("0", Inv) + " influence";
            foreach (var k in kinds)
            {
                var p = new InterventionPlan { Kind = k, Strength = plan.Strength, Years = PlayerSystem.Def(k).MaxYears == 0 ? 0 : 1, Settlement = person ? 0 : app.SelectedSettlement, Character = person ? shownCharacter : 0 };
                box.Q<Button>("quick" + k).Q<Label>("cost").text = PlayerSystem.Cost(w, p).ToString("0", Inv);
            }
        }

        /// <summary>A quick lever opens Your hand on that lever, aimed here: the cost, the forecast and Act are there.</summary>
        void QuickLever(LeverKind kind, bool person)
        {
            int town = app.SelectedSettlement, who = shownCharacter;
            SelectTab(Tab.Player);
            SelectLever(kind);
            if (person) SetPlanCharacter(who); else SetPlanSettlement(town);
            Reveal(playerScroll, planTitle);
        }

        void DrawSpark(MeshGenerationContext ctx)
        {
            var r = townSpark.contentRect;
            if (spark.Count < 2 || float.IsNaN(r.width) || r.width < 10) return;
            float min = spark.Min(), max = spark.Max(), lo = min * 0.8f, span = Math.Max(1, max - lo);
            Func<int, Vector2> at = i => new Vector2(4 + i * (r.width - 8) / (spark.Count - 1), r.height - 2 - (spark[i] - lo) / span * (r.height - 10));
            var p = ctx.painter2D;
            p.fillColor = new Color(Gold.r, Gold.g, Gold.b, 0.05f);
            p.BeginPath(); p.MoveTo(new Vector2(4, r.height - 2));
            for (int i = 0; i < spark.Count; i++) p.LineTo(at(i));
            p.LineTo(new Vector2(r.width - 4, r.height - 2)); p.ClosePath(); p.Fill();
            p.strokeColor = Gold; p.lineWidth = 2;
            p.BeginPath(); p.MoveTo(at(0));
            for (int i = 1; i < spark.Count; i++) p.LineTo(at(i));
            p.Stroke();
            p.fillColor = Gold; p.BeginPath(); p.Arc(at(spark.Count - 1), 4, 0, 360); p.Fill();
        }

        void DrawPlayMark(MeshGenerationContext ctx)
        {
            var c = playButton.contentRect.center; var p = ctx.painter2D;
            p.fillColor = Ink;
            if (app.Clock.Playing)
                foreach (float x in new[] { -9f, 3f })
                {
                    p.BeginPath(); p.MoveTo(c + new Vector2(x, -12)); p.LineTo(c + new Vector2(x + 6, -12)); p.LineTo(c + new Vector2(x + 6, 12)); p.LineTo(c + new Vector2(x, 12)); p.ClosePath(); p.Fill();
                }
            else { p.BeginPath(); p.MoveTo(c + new Vector2(-8, -13)); p.LineTo(c + new Vector2(14, 0)); p.LineTo(c + new Vector2(-8, 13)); p.ClosePath(); p.Fill(); }
        }

        // ---------- the timeline ----------

        readonly List<SkyTimeline.Mark> timelineMarks = new List<SkyTimeline.Mark>();
        World timelineWorld;
        int timelineSeen, timelineSeason = int.MinValue, timelineHistory = -1;

        /// <summary>Weigh the events since the last look (an event is weighed once) and show them.</summary>
        void RefreshTimelineStrip()
        {
            var w = app.World;
            if (w == null) return;
            if (w != timelineWorld || w.Chronicle.Count < timelineSeen) { timelineWorld = w; timelineMarks.Clear(); timelineSeen = 0; timelineSeason = int.MinValue; }
            if (w.Season == timelineSeason && w.Chronicle.Count == timelineSeen && app.History.Version == timelineHistory) return;
            timelineSeason = w.Season; timelineHistory = app.History.Version;
            var x = timelineSeen < w.Chronicle.Count ? Story : null;
            for (; timelineSeen < w.Chronicle.Count; timelineSeen++)
            {
                var e = w.Chronicle[timelineSeen];
                var kind = SkyTimeline.KindOf(e.Type);
                if (kind == null || e.Season < 0) continue;
                double k = Timeline.Significance(x, e);
                if (k >= MarkSignificance || e.Type == WorldEventType.WarDeclared) // every war begun is marked
                    timelineMarks.Add(new SkyTimeline.Mark { Year = World.YearOf(e.Season), Id = e.Id, Kind = kind.Value, Weight = k });
            }
            var h = app.History;
            var st = w.Player.Scenario;
            int to = st != null && World.YearOf(st.EndSeason) > w.Year ? World.YearOf(st.EndSeason) : Math.Max(20, w.Year);
            timeline.Set(0, to, w.Year, Enumerable.Range(0, h.Count).Where(i => h.Years[i] >= 0).Select(i => (h.Years[i], h.Population[i])).Concat(new[] { (w.Year, (float)w.Population) }), timelineMarks);
        }

        // ---------- the search ----------

        readonly List<(string text, Action open)> found = new List<(string, Action)>();

        void RefreshSearch()
        {
            string q = searchField.value.Trim();
            searchHint.EnableInClassList("hidden", searchField.value.Length > 0);
            found.Clear(); searchResults.Clear();
            searchResults.EnableInClassList("hidden", q.Length == 0);
            var w = app.World;
            if (q.Length == 0 || w == null) return;
            var hits = new List<(int rank, double weight, string text, Action open)>();
            // Names that start with the words come before names that hold them; then towns, realms, faiths, people.
            void Try(string name, int kind, double weight, string text, Action open)
            {
                int at = name.IndexOf(q, StringComparison.OrdinalIgnoreCase);
                if (at >= 0) hits.Add(((at == 0 ? 0 : 10) + kind, weight, text, open));
            }
            foreach (var s in w.Settlements)
                if (s.Alive) { int id = s.Id; Try(Names.Settlement(w, id), 0, s.Population, Names.Settlement(w, id) + ", a town of " + N(s.Population), () => { app.Select(id); FrontTown(); }); }
            foreach (var pol in w.Polities)
                if (!pol.Ended) { int id = pol.Id; string name = Names.Polity(w, id); Try(Bare(name).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ? Bare(name) : name, 1, pol.Members.Count, Cap(name) + ", " + pol.Members.Count + (pol.Members.Count == 1 ? " town" : " towns"), () => { SetMapMode(MapView.MapMode.Polity); OpenPolity(id); OpenBook(); }); }
            foreach (var idea in w.Ideas)
                if (!idea.Extinct && idea.IsBelief) Try(idea.Name, 2, idea.PeakSettlements, idea.Name + ", a faith", () => { SetMapMode(MapView.MapMode.Faith); SelectTab(Tab.Faiths); });
            foreach (var c in w.Characters)
                if (c.Alive) { int id = c.Id; Try(Names.Character(w, id), 3, c.Standing, Names.Character(w, id) + ", " + RoleName(c.Role) + (c.CohortOrigin.Settlement != c.Settlement ? " in " + Names.Settlement(w, c.Settlement) : ""), () => GoToPerson(id)); }
            foreach (var f in hits.OrderBy(f => f.rank).ThenByDescending(f => f.weight).Take(SearchResultsShown))
            {
                int i = found.Count;
                found.Add((f.text, f.open));
                var b = new Button(() => PickFound(i)) { text = f.text }; b.AddToClassList("search-row");
                searchResults.Add(b);
            }
            if (found.Count == 0) searchResults.Add(new Label("No one and nothing by that name."));
        }

        /// <summary>A realm's name without "the", "kingdom of" and the like, so typing its place finds it at the start.</summary>
        static string Bare(string realm)
        {
            foreach (var lead in new[] { "the chiefdom of ", "the kingdom of ", "the holy realm of ", "the " }) if (realm.StartsWith(lead, StringComparison.Ordinal)) return realm.Substring(lead.Length);
            return realm;
        }

        void PickFound(int i)
        {
            if (i < 0 || i >= found.Count) return;
            var open = found[i].open;
            ClearSearch();
            open();
        }

        /// <summary>Empty the search box and hide its list. False if it was empty.</summary>
        bool ClearSearch()
        {
            if (searchField.value.Length == 0) return false;
            searchField.SetValueWithoutNotify("");
            RefreshSearch();
            searchField.Blur();
            return true;
        }

        void FrontTown() { personFront = false; ShowPage(); }

        /// <summary>Open a person and select their town, so the map shows where they are.</summary>
        void GoToPerson(int id)
        {
            var w = app.World;
            if (w == null || id <= 0 || id > w.Characters.Count) return;
            int town = w.CharacterById(id).Settlement;
            if (town > 0 && town != app.SelectedSettlement) app.Select(town);
            ShowCharacter(id);
        }
    }
}
