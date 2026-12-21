using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// Binds Viewer.uxml to a ViewerApp: time controls, seed and new world; the settlement panel (with its beliefs and
    /// customs) and notables; the character panel (Story.Biography); the right panel's tabs (chronicle, timeline,
    /// faiths) and the "Why?" panel (Story.Explain) with links between events and a back button; the map mode
    /// (state or faith) with its legend, settlement name labels and hover text. Everything is named through
    /// Story.Names. Plain class over a root element, so it also works on a cloned tree with no panel (ViewerCheck).
    /// </summary>
    public sealed class ViewerUI
    {
        public const int ChronicleLimit = 300;
        /// <summary>Entries the timeline asks for (TimelineOptions.MaxEntries).</summary>
        public const int TimelineEntries = 60;
        /// <summary>Ideas listed in the Faiths tab.</summary>
        public const int FaithsShown = 20;
        /// <summary>Settlements named on the map (the largest), besides the selected one.</summary>
        public const int MapLabelCount = 10;

        public enum Tab { Chronicle, Timeline, Faiths }

        static readonly string[] SeasonNames = { "Spring", "Summer", "Autumn", "Winter" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex EventIdPattern = new Regex(@"#(\d+)", RegexOptions.Compiled);
        const string StateLegend = "green: normal   red: famine   yellow: recent riot   grey: empty site";
        const string FaithLegend = "colour = majority belief, grey = no majority";

        readonly ViewerApp app;
        readonly VisualElement root, mapArea, mapLabels, faithLegend, notablesList, characterPanel,
            chronicleTab, timelineTab, faithsTab, whyPanel;
        readonly Button playButton, stepButton, newWorldButton, closeCharacterButton, stateModeButton, faithModeButton,
            chronicleTabButton, timelineTabButton, faithsTabButton, whyBackButton, whyCloseButton;
        readonly SliderInt speedSlider;
        readonly Toggle fastForwardToggle, chronicleFilterToggle;
        readonly TextField seedField;
        readonly Label dateLabel, speedLabel, settlementTitle, settlementNote, settlementStats, settlementIdeas, characterTitle, characterBody,
            chronicleCount, worldStats, legendLabel, hoverLabel, timelineHeader, faithsHeader, whyTitle;
        readonly ListView chronicleList;
        readonly ScrollView timelineScroll, faithsScroll, whyScroll;

        readonly List<WorldEvent> chronicleItems = new List<WorldEvent>();
        readonly List<(int id, double share)> settlementIdeaShares = new List<(int, double)>();
        readonly List<TimelineSection> timelineSections = new List<TimelineSection>();
        readonly List<VisualElement> timelineRows = new List<VisualElement>();
        readonly List<int> faithIds = new List<int>();
        readonly List<VisualElement> faithRows = new List<VisualElement>();
        readonly List<ulong> whyLinkIds = new List<ulong>();
        readonly List<VisualElement> whyLinkRows = new List<VisualElement>();
        readonly Stack<ulong> whyHistory = new Stack<ulong>();
        readonly List<string> mapLabelTexts = new List<string>();

        StoryIndex story;
        World storyWorld;
        int storySeason = int.MinValue, storyEvents = -1;
        int chronicleSeen = -1, chronicleFilterFor = -1;
        string timelineKey, faithsKey, notablesKey;
        int shownCharacter = -1;
        ulong whyEvent;
        string whyText = "";
        Tab tab = Tab.Chronicle;
        float refreshTimer;
        bool dirty;

        public IReadOnlyList<WorldEvent> ChronicleItems { get { return chronicleItems; } }
        public int NotableButtonCount { get { return notablesList.childCount; } }
        public IEnumerable<string> NotableTexts { get { foreach (var c in notablesList.Children()) if (c is TextElement t) yield return t.text; } }
        public string SettlementTitleText { get { return settlementTitle.text; } }
        public string SettlementStatsText { get { return settlementStats.text; } }
        public string SettlementIdeasText { get { return settlementIdeas.text; } }
        /// <summary>The ideas listed for the selected settlement, as shown: id and settlement-wide share.</summary>
        public IReadOnlyList<(int id, double share)> SettlementIdeaShares { get { return settlementIdeaShares; } }
        public string CharacterTitleText { get { return characterTitle.text; } }
        public string CharacterText { get { return characterBody.text; } }
        public string DateText { get { return dateLabel.text; } }
        public VisualElement MapArea { get { return mapArea; } }
        public Tab CurrentTab { get { return tab; } }
        public IReadOnlyList<TimelineSection> TimelineSections { get { return timelineSections; } }
        public int TimelineRowCount { get { return timelineRows.Count; } }
        public IReadOnlyList<int> FaithIds { get { return faithIds; } }
        public IEnumerable<string> FaithTexts { get { foreach (var r in faithRows) yield return ((Label)r[1]).text; } }
        public bool WhyVisible { get { return !whyPanel.ClassListContains("hidden"); } }
        public ulong WhyEventId { get { return whyEvent; } }
        public string WhyText { get { return whyText; } }
        public string WhyTitleText { get { return whyTitle.text; } }
        /// <summary>Event ids the "Why?" panel links to, in display order.</summary>
        public IReadOnlyList<ulong> WhyLinkIds { get { return whyLinkIds; } }
        public int WhyHistoryDepth { get { return whyHistory.Count; } }
        public IReadOnlyList<string> MapLabelTexts { get { return mapLabelTexts; } }
        public string LegendText { get { return legendLabel.text; } }

        /// <summary>The story lookups for the world as it is now (rebuilt when the season or the chronicle changes).</summary>
        public StoryIndex Story
        {
            get
            {
                var w = app.World;
                if (w == null) return null;
                if (story == null || storyWorld != w || storySeason != w.Season || storyEvents != w.Chronicle.Count)
                {
                    story = new StoryIndex(w);
                    storyWorld = w; storySeason = w.Season; storyEvents = w.Chronicle.Count;
                }
                return story;
            }
        }

        public ViewerUI(VisualElement root, ViewerApp app)
        {
            this.root = root;
            this.app = app;
            playButton = Q<Button>("playButton");
            stepButton = Q<Button>("stepButton");
            newWorldButton = Q<Button>("newWorldButton");
            closeCharacterButton = Q<Button>("closeCharacterButton");
            stateModeButton = Q<Button>("stateModeButton");
            faithModeButton = Q<Button>("faithModeButton");
            chronicleTabButton = Q<Button>("chronicleTabButton");
            timelineTabButton = Q<Button>("timelineTabButton");
            faithsTabButton = Q<Button>("faithsTabButton");
            whyBackButton = Q<Button>("whyBackButton");
            whyCloseButton = Q<Button>("whyCloseButton");
            speedSlider = Q<SliderInt>("speedSlider");
            fastForwardToggle = Q<Toggle>("fastForwardToggle");
            chronicleFilterToggle = Q<Toggle>("chronicleFilterToggle");
            seedField = Q<TextField>("seedField");
            dateLabel = Q<Label>("dateLabel");
            speedLabel = Q<Label>("speedLabel");
            settlementTitle = Q<Label>("settlementTitle");
            settlementNote = Q<Label>("settlementNote");
            settlementStats = Q<Label>("settlementStats");
            settlementIdeas = Q<Label>("settlementIdeas");
            characterTitle = Q<Label>("characterTitle");
            characterBody = Q<Label>("characterBody");
            chronicleCount = Q<Label>("chronicleCount");
            worldStats = Q<Label>("worldStats");
            legendLabel = Q<Label>("legendLabel");
            hoverLabel = Q<Label>("hoverLabel");
            timelineHeader = Q<Label>("timelineHeader");
            faithsHeader = Q<Label>("faithsHeader");
            whyTitle = Q<Label>("whyTitle");
            mapArea = Q<VisualElement>("mapArea");
            mapLabels = Q<VisualElement>("mapLabels");
            faithLegend = Q<VisualElement>("faithLegend");
            notablesList = Q<VisualElement>("notablesList");
            characterPanel = Q<VisualElement>("characterPanel");
            chronicleTab = Q<VisualElement>("chronicleTab");
            timelineTab = Q<VisualElement>("timelineTab");
            faithsTab = Q<VisualElement>("faithsTab");
            whyPanel = Q<VisualElement>("whyPanel");
            chronicleList = Q<ListView>("chronicleList");
            timelineScroll = Q<ScrollView>("timelineScroll");
            faithsScroll = Q<ScrollView>("faithsScroll");
            whyScroll = Q<ScrollView>("whyScroll");

            playButton.clicked += () => { if (!app.Generating) app.Clock.Playing = !app.Clock.Playing; RefreshControls(); };
            stepButton.clicked += () => app.StepSeasons(1);
            newWorldButton.clicked += OnNewWorldClicked;
            closeCharacterButton.clicked += () => ShowCharacter(-1);
            stateModeButton.clicked += () => SetMapMode(MapView.MapMode.State);
            faithModeButton.clicked += () => SetMapMode(MapView.MapMode.Faith);
            chronicleTabButton.clicked += () => SelectTab(Tab.Chronicle);
            timelineTabButton.clicked += () => SelectTab(Tab.Timeline);
            faithsTabButton.clicked += () => SelectTab(Tab.Faiths);
            whyBackButton.clicked += WhyBack;
            whyCloseButton.clicked += CloseWhy;
            speedSlider.value = Mathf.RoundToInt(app.Clock.SeasonsPerSecond);
            speedSlider.RegisterValueChangedCallback(e => { app.Clock.SeasonsPerSecond = e.newValue; RefreshControls(); });
            fastForwardToggle.RegisterValueChangedCallback(e => { app.Clock.FastForward = e.newValue; RefreshControls(); });
            chronicleFilterToggle.RegisterValueChangedCallback(e => { RefreshChronicle(true); RefreshTab(true); });
            seedField.value = app.Seed.ToString(Inv);

            chronicleList.itemsSource = chronicleItems;
            chronicleList.makeItem = () =>
            {
                var l = new Label();
                l.AddToClassList("chronicle-item");
                l.AddManipulator(new Clickable(() => { if (l.userData is int i) ClickChronicleRow(i); }));
                return l;
            };
            chronicleList.bindItem = (el, i) =>
            {
                var e = chronicleItems[i];
                var l = (Label)el;
                l.userData = i;
                l.text = ChronicleLine(e);
                l.EnableInClassList("with-character", e.CharacterId >= 0);
            };

            mapArea.RegisterCallback<PointerDownEvent>(OnMapPointerDown);
            mapArea.RegisterCallback<PointerMoveEvent>(OnMapPointerMove);
            mapArea.RegisterCallback<PointerLeaveEvent>(_ => hoverLabel.AddToClassList("hidden"));
            mapArea.RegisterCallback<GeometryChangedEvent>(_ => { app.OnMapAreaResized(); RefreshMapLabels(); });
        }

        T Q<T>(string name) where T : VisualElement
        {
            var e = root.Q<T>(name);
            if (e == null) throw new InvalidOperationException("Viewer.uxml has no " + typeof(T).Name + " named '" + name + "'");
            return e;
        }

        // ---------- refresh ----------

        /// <summary>Called every frame; panels refresh at most a few times a second unless forced.</summary>
        public void Tick(float dt, bool worldChanged)
        {
            refreshTimer -= dt;
            dirty |= worldChanged;
            if (!dirty || refreshTimer > 0) return;
            refreshTimer = 0.2f;
            dirty = false;
            RefreshAll();
        }

        /// <summary>The chronicle's and timeline's "selected settlement only" filter.</summary>
        public bool FilterBySelection
        {
            get { return chronicleFilterToggle.value; }
            set { chronicleFilterToggle.SetValueWithoutNotify(value); RefreshChronicle(true); RefreshTab(true); }
        }

        public void RefreshAll()
        {
            RefreshControls();
            RefreshSettlement();
            RefreshChronicle(false);
            RefreshTab(false);
            RefreshLegend();
            RefreshMapLabels();
            if (shownCharacter >= 0) ShowCharacter(shownCharacter);
        }

        /// <summary>A world is being built in the background: say so and block a second request.</summary>
        public void OnGenerating(ulong seed)
        {
            newWorldButton.SetEnabled(false);
            RefreshControls();
            dateLabel.text = "Building world " + seed.ToString(Inv) + "...";
        }

        /// <summary>A new world was made: forget per-world state and redraw everything.</summary>
        public void OnNewWorld()
        {
            newWorldButton.SetEnabled(true);
            chronicleSeen = -1;
            notablesKey = timelineKey = faithsKey = null;
            story = null;
            shownCharacter = -1;
            characterPanel.AddToClassList("hidden");
            CloseWhy();
            chronicleList.ClearSelection();
            seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
            RefreshAll();
        }

        public void OnSelectionChanged()
        {
            notablesKey = null;
            RefreshSettlement();
            RefreshChronicle(false);
            RefreshTab(false);
            RefreshMapLabels();
        }

        void RefreshControls()
        {
            var w = app.World;
            playButton.text = app.Clock.Playing ? "Pause" : "Play";
            speedLabel.text = app.Clock.FastForward ? "max" : app.Clock.SeasonsPerSecond.ToString("0", Inv);
            if (app.Generating) { dateLabel.text = "Building world " + seedField.value + "..."; return; }
            if (w == null) return;
            dateLabel.text = "Year " + w.Year + ", " + SeasonNames[World.SeasonOfYear(w.Season)];
            int alive = 0;
            foreach (var s in w.Settlements) if (s.Alive) alive++;
            int ideas = 0;
            foreach (var i in w.Ideas) if (!i.Extinct) ideas++;
            worldStats.text = "Population " + N(w.Population) + " in " + alive + " settlements (" + w.Sites.Count + " sites)   "
                + "notables " + w.LivingNotables + "   ideas " + ideas + "   events " + N(w.Chronicle.Count) + "   last step "
                + app.Clock.LastStepMs.ToString("0.0", Inv) + " ms";
        }

        // ---------- settlement ----------

        void RefreshSettlement()
        {
            var w = app.World;
            var s = app.SelectedSettlementObject;
            settlementIdeaShares.Clear();
            if (w == null || s == null)
            {
                settlementTitle.text = "No settlement selected";
                settlementNote.text = "";
                settlementStats.text = "Click a settlement on the map.";
                settlementIdeas.text = "";
                SetNotables(w, null);
                return;
            }
            var state = MapView.StateOf(w, s);
            settlementTitle.text = Names.Settlement(w, s.Id) + (s.Alive ? "" : " (abandoned)")
                + (state == MapView.SettlementState.Famine ? "  [famine]" : state == MapView.SettlementState.RecentRiot ? "  [riot]" : "");
            settlementNote.text = Timeline.SettlementNote(Story, s.Id);

            var sb = new StringBuilder();
            var p = w.Params;
            double need = Simulator.AnnualConsumption(s, p);
            sb.Append("Site ").Append(s.SiteId).Append(", fertility ").Append(F2(w.Sites[s.SiteId - 1].Fertility))
              .Append(", materials ").Append(F2(s.Materials)).Append('\n');
            sb.Append("Population ").Append(N(s.Population)).Append('\n');
            sb.Append("Food: ").Append(Pct(s.FoodSatisfaction)).Append(" of need met, stores ")
              .Append(need > 0 ? (s.FoodStores / need).ToString("0.00", Inv) : "-").Append(" years, prosperity ").Append(F2(s.Prosperity)).Append('\n');
            sb.Append("Safety ").Append(Pct(s.Safety)).Append(", raid pressure ").Append(F2(s.RaidPressure)).Append('\n');
            sb.Append("Goods ").Append(s.Goods.ToString("N0", Inv)).Append(" (").Append(Economy.GoodsPerCapita(s).ToString("0.00", Inv)).Append(" per head)\n");
            sb.Append("Jobs (people / labor):\n");
            foreach (int occ in Economy.Occupations)
            {
                long people = 0;
                for (int b = 0; b < s.BandCount; b++) people += s.CountInOccupation(b, occ);
                sb.Append("  ").Append(Economy.Name(occ)).Append("s ").Append(N(people)).Append(" / ").Append(Economy.Labor(w, s, occ).ToString("N0", Inv)).Append('\n');
            }
            sb.Append("Groups ").Append(s.GroupIds.Count).Append(", migrants in/out ").Append(N(s.MigrantsIn)).Append(" / ").Append(N(s.MigrantsOut));
            if (s.FoundedFrom > 0) sb.Append("\nFounded year ").Append(World.YearOf(s.FoundedSeason)).Append(" from ").Append(Names.Settlement(w, s.FoundedFrom));
            settlementStats.text = sb.ToString();
            settlementIdeas.text = IdeasHere(w, s);
            SetNotables(w, s);
        }

        /// <summary>The beliefs and customs held in a settlement, largest share first, with the majority belief.</summary>
        string IdeasHere(World w, Settlement s)
        {
            foreach (var idea in w.Ideas)
            {
                double share = IdeaSystem.Share(s, idea.Id);
                if (share > 0) settlementIdeaShares.Add((idea.Id, share));
            }
            settlementIdeaShares.Sort((a, b) => a.share != b.share ? b.share.CompareTo(a.share) : a.id.CompareTo(b.id));
            var sb = new StringBuilder();
            sb.Append(s.MajorityBelief > 0 ? "Majority belief: " + w.IdeaById(s.MajorityBelief).Name : "No belief holds a majority here.");
            foreach (var kind in new[] { IdeaKind.Belief, IdeaKind.Custom })
            {
                var parts = new List<string>();
                foreach (var (id, share) in settlementIdeaShares)
                    if (w.IdeaById(id).Kind == kind) parts.Add(IdeaShareText(w, id, share));
                sb.Append('\n').Append(kind == IdeaKind.Belief ? "Beliefs: " : "Customs: ").Append(parts.Count > 0 ? string.Join(", ", parts) : "none");
            }
            return sb.ToString();
        }

        /// <summary>"Velarism 54%": how the settlement panel shows one idea's share.</summary>
        public static string IdeaShareText(World w, int id, double share) { return w.IdeaById(id).Name + " " + SharePct(share); }

        public static string SharePct(double share)
        {
            return share > 0 && share < 0.005 ? "<1%" : Math.Round(100 * share, MidpointRounding.AwayFromZero).ToString("0", Inv) + "%";
        }

        /// <summary>Rebuild the notable buttons only when the set changes, so a click in progress is not lost.</summary>
        void SetNotables(World w, Settlement s)
        {
            var key = new StringBuilder();
            if (s != null) foreach (var ch in s.Notables) key.Append(ch.Id).Append(ch.Status == CharacterStatus.Active ? 'a' : 'i').Append(',');
            string k = (s != null ? s.Id : 0) + ":" + key;
            if (k == notablesKey)
            {
                // Same people: just update standing in the labels.
                if (s != null) for (int i = 0; i < s.Notables.Count && i < notablesList.childCount; i++) ((Button)notablesList[i]).text = NotableLine(w, s.Notables[i]);
                return;
            }
            notablesKey = k;
            notablesList.Clear();
            if (s == null) return;
            if (s.Notables.Count == 0) { notablesList.Add(new Label("(none)")); return; }
            foreach (var ch in s.Notables)
            {
                int id = ch.Id;
                var b = new Button(() => ShowCharacter(id)) { text = NotableLine(w, ch) };
                b.AddToClassList("notable-button");
                b.EnableInClassList("inactive", ch.Status != CharacterStatus.Active);
                notablesList.Add(b);
            }
        }

        static string NotableLine(World w, Character ch)
        {
            return Names.CharacterIn(w, ch.Id, ch.Settlement) + ", " + ch.AgeYears + (ch.Status == CharacterStatus.Imprisoned ? ", imprisoned" : "")
                + (ch.FactionGroup >= 0 ? ", faction leader" : "") + (ch.FoundedIdea > 0 ? ", founder of " + w.IdeaById(ch.FoundedIdea).Name : "")
                + "  (standing " + ch.Standing.ToString("0.00", Inv) + ")";
        }

        // ---------- chronicle ----------

        void RefreshChronicle(bool force)
        {
            var w = app.World;
            if (w == null) return;
            int filterFor = chronicleFilterToggle.value ? app.SelectedSettlement : 0;
            if (!force && chronicleSeen == w.Chronicle.Count && filterFor == chronicleFilterFor) return;
            chronicleSeen = w.Chronicle.Count;
            chronicleFilterFor = filterFor;

            chronicleItems.Clear();
            int matched = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (filterFor > 0 && e.Settlement != filterFor) continue;
                matched++;
                if (chronicleItems.Count < ChronicleLimit) chronicleItems.Add(e);
            }
            chronicleCount.text = (chronicleFilterToggle.value
                    ? (app.SelectedSettlement > 0 ? Names.Settlement(w, app.SelectedSettlement) + ": " : "No settlement selected: ")
                    : "All settlements: ")
                + N(matched) + " events" + (matched > chronicleItems.Count ? ", newest " + chronicleItems.Count + " shown" : "")
                + ". Click an event to ask why; blue rows also open the person.";
            chronicleList.ClearSelection();
            chronicleList.RefreshItems();
        }

        /// <summary>A chronicle row: "Y112 Spring  The Red Jackals raided Velmor: 181 dead."</summary>
        public string ChronicleLine(WorldEvent e)
        {
            var x = Story;
            if (x == null) return "";
            return "Y" + World.YearOf(e.Season) + " " + SeasonNames[World.SeasonOfYear(e.Season)] + "  "
                + EventText.Sentence(x, e, chronicleFilterFor > 0 ? chronicleFilterFor : -1);
        }

        /// <summary>A click on chronicle row i: explain the event, and open the person it names.</summary>
        public void ClickChronicleRow(int i)
        {
            if (i < 0 || i >= chronicleItems.Count) return;
            var e = chronicleItems[i];
            ShowWhy(e.Id);
            if (e.CharacterId >= 0) ShowCharacter(e.CharacterId);
        }

        // ---------- tabs ----------

        public void SelectTab(Tab t)
        {
            tab = t;
            chronicleTab.EnableInClassList("hidden", t != Tab.Chronicle);
            timelineTab.EnableInClassList("hidden", t != Tab.Timeline);
            faithsTab.EnableInClassList("hidden", t != Tab.Faiths);
            chronicleTabButton.EnableInClassList("selected", t == Tab.Chronicle);
            timelineTabButton.EnableInClassList("selected", t == Tab.Timeline);
            faithsTabButton.EnableInClassList("selected", t == Tab.Faiths);
            RefreshTab(false);
        }

        void RefreshTab(bool force)
        {
            if (tab == Tab.Timeline) RefreshTimeline(force);
            else if (tab == Tab.Faiths) RefreshFaiths(force);
        }

        /// <summary>The timeline of the world, or of the selected settlement when the filter is on. Rebuilt once a year.</summary>
        void RefreshTimeline(bool force)
        {
            var w = app.World;
            if (w == null) return;
            int settlement = chronicleFilterToggle.value ? app.SelectedSettlement : 0;
            string key = w.GetHashCode() + ":" + w.Year + ":" + settlement;
            if (!force && key == timelineKey) return;
            timelineKey = key;
            var x = Story;
            timelineSections.Clear();
            timelineSections.AddRange(Timeline.Build(x, new TimelineOptions { Settlement = settlement, MaxEntries = TimelineEntries }));
            timelineScroll.Clear();
            timelineRows.Clear();
            int entries = 0, events = 0;
            foreach (var s in timelineSections) { entries += s.Entries.Count; events += s.EventCount; }
            timelineHeader.text = timelineSections.Count == 0 ? "Nothing to tell yet: no full year has passed."
                : (settlement > 0 ? Timeline.SettlementNote(x, settlement) + "\n" : "A history of the world. ")
                  + entries + " notable events of " + N(events) + " recorded. Click one to ask why.";
            foreach (var s in timelineSections)
            {
                var head = new Label((s.FromYear == s.ToYear ? "Year " + s.FromYear : "Years " + s.FromYear + "-" + s.ToYear) + ": " + s.Summary + ".");
                head.AddToClassList("timeline-section");
                timelineScroll.Add(head);
                foreach (var entry in s.Entries)
                {
                    ulong id = entry.Event.Id;
                    var row = new Label(World.YearOf(entry.Event.Season) + "  " + entry.Text);
                    row.AddToClassList("story-row");
                    row.AddToClassList("link");
                    Action open = () => ShowWhy(id);
                    row.userData = open;
                    row.AddManipulator(new Clickable(open));
                    timelineScroll.Add(row);
                    timelineRows.Add(row);
                }
            }
        }

        /// <summary>Timeline row i's event id; clicking it (same handler as the pointer) opens its "Why?".</summary>
        public ulong TimelineRowEvent(int i)
        {
            int k = 0;
            foreach (var s in timelineSections) foreach (var e in s.Entries) if (k++ == i) return e.Event.Id;
            return 0;
        }

        public void ClickTimelineRow(int i) { ((Action)timelineRows[i].userData)(); }

        /// <summary>The most held ideas: holders, where they are held, where they hold a majority, and who founded them.</summary>
        void RefreshFaiths(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Year + ":" + w.Ideas.Count;
            if (!force && key == faithsKey) return;
            faithsKey = key;
            faithsScroll.Clear();
            faithRows.Clear();
            faithIds.Clear();
            var live = new List<Idea>();
            int extinct = 0;
            foreach (var i in w.Ideas) if (i.Extinct) extinct++; else live.Add(i);
            live.Sort((a, b) => a.Holders != b.Holders ? b.Holders.CompareTo(a.Holders) : a.Id.CompareTo(b.Id));
            faithsHeader.text = w.Ideas.Count == 0 ? "No ideas yet. They begin with discontent and take a century or more to appear."
                : live.Count + " ideas held, " + extinct + " died out. Most held first; click one to see how it began.";
            for (int k = 0; k < live.Count && k < FaithsShown; k++)
            {
                var idea = live[k];
                faithIds.Add(idea.Id);
                var row = new VisualElement();
                row.AddToClassList("faith-row");
                var swatch = new VisualElement();
                swatch.AddToClassList("faith-swatch");
                swatch.style.backgroundColor = idea.IsBelief ? MapView.FaithColor(idea.Id) : new Color(0, 0, 0, 0);
                row.Add(swatch);
                var text = new Label(FaithLine(w, idea));
                text.AddToClassList("faith-row-text");
                row.Add(text);
                ulong ev = idea.FoundedEvent;
                Action open = () => { if (ev != 0) ShowWhy(ev); };
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                faithsScroll.Add(row);
                faithRows.Add(row);
            }
        }

        public void ClickFaithRow(int i) { ((Action)faithRows[i].userData)(); }

        public static string FaithLine(World w, Idea idea)
        {
            int held = 0, majority = 0;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                if (IdeaSystem.Share(s, idea.Id) >= 0.1) held++;
                if (s.MajorityBelief == idea.Id) majority++;
            }
            string origin;
            if (idea.FounderId > 0) origin = "founded by " + Names.Character(w, idea.FounderId);
            else if (idea.Parents.Count == 2) origin = "a blend of " + w.IdeaById(idea.Parents[0]).Name + " and " + w.IdeaById(idea.Parents[1]).Name;
            else if (idea.Parents.Count == 1) origin = "a variant of " + w.IdeaById(idea.Parents[0]).Name;
            else origin = "of unknown origin";
            return idea.Name + " (" + (idea.IsBelief ? "belief" : "custom") + ", year " + World.YearOf(idea.FoundedSeason) + ")\n"
                + N(idea.Holders) + " holders; held by 10%+ in " + held + " settlements" + (idea.IsBelief ? ", majority in " + majority : "")
                + " (peak " + idea.PeakSettlements + "); " + origin + " in " + Names.Settlement(w, idea.OriginSettlement);
        }

        // ---------- why ----------

        /// <summary>Open the "Why?" panel on an event; the previous one (if any) goes on the back stack.</summary>
        public void ShowWhy(ulong eventId)
        {
            if (app.World == null) return;
            if (WhyVisible && whyEvent != 0 && whyEvent != eventId) whyHistory.Push(whyEvent);
            RenderWhy(eventId);
        }

        public void WhyBack()
        {
            if (whyHistory.Count == 0) return;
            RenderWhy(whyHistory.Pop());
        }

        public void CloseWhy()
        {
            whyHistory.Clear();
            whyEvent = 0;
            whyText = "";
            whyLinkIds.Clear();
            whyLinkRows.Clear();
            whyScroll.Clear();
            whyPanel.AddToClassList("hidden");
        }

        void RenderWhy(ulong eventId)
        {
            var x = Story;
            whyEvent = eventId;
            whyText = Explain.Why(x, eventId);
            whyLinkIds.Clear();
            whyLinkRows.Clear();
            whyScroll.Clear();
            var e = x.Event(eventId);
            whyTitle.text = e != null ? "Why? " + Cap(EventText.Short(x, e)) : "Why?";
            foreach (var raw in whyText.Split('\n'))
            {
                string line = raw.TrimEnd();
                var row = new Label(line.Length == 0 ? " " : line);
                row.AddToClassList("why-line");
                // A line naming another event links to it (the first id on the line is the line's own event).
                ulong target = 0;
                foreach (Match m in EventIdPattern.Matches(line))
                {
                    ulong id = ulong.Parse(m.Groups[1].Value, Inv);
                    if (id != eventId && x.Event(id) != null) { target = id; break; }
                    if (id == eventId) break;
                }
                if (target != 0)
                {
                    ulong t = target;
                    Action follow = () => ShowWhy(t);
                    row.userData = follow;
                    row.AddToClassList("link");
                    row.AddManipulator(new Clickable(follow));
                    whyLinkIds.Add(t);
                    whyLinkRows.Add(row);
                }
                whyScroll.Add(row);
            }
            whyBackButton.SetEnabled(whyHistory.Count > 0);
            whyPanel.RemoveFromClassList("hidden");
            whyScroll.scrollOffset = Vector2.zero;
        }

        /// <summary>Follow link i in the "Why?" panel (the same handler a click runs).</summary>
        public void ClickWhyLink(int i) { ((Action)whyLinkRows[i].userData)(); }

        // ---------- character ----------

        /// <summary>Show a character's biography (id &lt; 0 hides the panel).</summary>
        public void ShowCharacter(int id)
        {
            var w = app.World;
            if (id <= 0 || w == null || id > w.Characters.Count)
            {
                shownCharacter = -1;
                characterPanel.AddToClassList("hidden");
                return;
            }
            shownCharacter = id;
            characterPanel.RemoveFromClassList("hidden");
            var ch = w.CharacterById(id);
            characterTitle.text = Names.Character(w, id);

            var sb = new StringBuilder();
            sb.Append(ch.Status).Append(", age ").Append(ch.AgeYears).Append(", in ").Append(Names.Settlement(w, ch.Settlement))
              .Append("; standing ").Append(F2(ch.Standing)).Append(" (peak ").Append(F2(ch.PeakStanding)).Append(")\n");
            if (ch.Ideas.Count > 0)
            {
                var names = new List<string>();
                foreach (var i in ch.Ideas) names.Add(w.IdeaById(i).Name);
                sb.Append("Holds ").Append(string.Join(", ", names)).Append('\n');
            }
            sb.Append('\n').Append(Biography.Of(Story, id));
            characterBody.text = sb.ToString().TrimEnd();
        }

        // ---------- map ----------

        public void SetMapMode(MapView.MapMode mode)
        {
            app.SetMapMode(mode);
            stateModeButton.EnableInClassList("selected", mode == MapView.MapMode.State);
            faithModeButton.EnableInClassList("selected", mode == MapView.MapMode.Faith);
            RefreshLegend();
        }

        /// <summary>In faith mode, a swatch for each belief holding a majority somewhere (most settlements first).</summary>
        void RefreshLegend()
        {
            var w = app.World;
            bool faith = app.Map != null && app.Map.Mode == MapView.MapMode.Faith;
            legendLabel.text = faith ? FaithLegend : StateLegend;
            faithLegend.EnableInClassList("hidden", !faith);
            faithLegend.Clear();
            if (!faith || w == null) return;
            var count = new Dictionary<int, int>();
            foreach (var s in w.Settlements)
                if (s.Alive && s.MajorityBelief > 0) { count.TryGetValue(s.MajorityBelief, out int n); count[s.MajorityBelief] = n + 1; }
            var ids = new List<int>(count.Keys);
            ids.Sort((a, b) => count[a] != count[b] ? count[b].CompareTo(count[a]) : a.CompareTo(b));
            for (int k = 0; k < ids.Count && k < 8; k++) AddLegendItem(MapView.FaithColor(ids[k]), w.IdeaById(ids[k]).Name + " (" + count[ids[k]] + ")");
            if (ids.Count == 0) AddLegendItem(MapView.NoFaithColor, "no belief holds a majority anywhere yet");
        }

        void AddLegendItem(Color c, string text)
        {
            var item = new VisualElement();
            item.AddToClassList("faith-legend-item");
            item.pickingMode = PickingMode.Ignore;
            var sw = new VisualElement();
            sw.AddToClassList("faith-swatch");
            sw.style.backgroundColor = c;
            sw.pickingMode = PickingMode.Ignore;
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("legend-label");
            item.Add(sw);
            item.Add(l);
            faithLegend.Add(item);
        }

        /// <summary>Name the largest settlements (and the selected one) beside their discs.</summary>
        void RefreshMapLabels()
        {
            var w = app.World;
            mapLabels.Clear();
            mapLabelTexts.Clear();
            if (w == null || app.Map == null || app.Map.SiteObjectCount != w.Sites.Count) return;
            var live = new List<Settlement>();
            foreach (var s in w.Settlements) if (s.Alive) live.Add(s);
            live.Sort((a, b) => a.Population != b.Population ? b.Population.CompareTo(a.Population) : a.Id.CompareTo(b.Id));
            var named = new List<Settlement>();
            for (int i = 0; i < live.Count && i < MapLabelCount; i++) named.Add(live[i]);
            var sel = app.SelectedSettlementObject;
            if (sel != null && sel.Alive && !named.Contains(sel)) named.Add(sel);
            bool placeable = CanPlace();
            foreach (var s in named)
            {
                string name = Names.Settlement(w, s.Id);
                mapLabelTexts.Add(name);
                var l = new Label(name) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("map-label");
                if (placeable)
                {
                    int site = s.SiteId - 1;
                    float r = app.Map.DiscDiameter(site) * 0.5f;
                    var p = MapToLocal(app.Map.DiscCentre(site) + new Vector2(r + 0.05f, r * 0.3f));
                    l.style.left = p.x;
                    l.style.top = p.y - 8;
                }
                mapLabels.Add(l);
            }
        }

        bool CanPlace()
        {
            var rb = root.worldBound; var mb = mapArea.worldBound;
            return app.Map.MapCamera != null && rb.width > 0 && rb.height > 0 && mb.width > 0 && !float.IsNaN(mb.x) && Screen.width > 0 && Screen.height > 0;
        }

        /// <summary>A map point to coordinates local to the map area (panel units).</summary>
        Vector2 MapToLocal(Vector2 mapPoint)
        {
            var sp = app.Map.MapToScreen(mapPoint);
            var rb = root.worldBound; var mb = mapArea.worldBound;
            float px = rb.x + sp.x / Screen.width * rb.width;
            float py = rb.y + (Screen.height - sp.y) / Screen.height * rb.height;
            return new Vector2(px - mb.x, py - mb.y);
        }

        /// <summary>What hovering over a settlement shows: name, people and faith.</summary>
        public string HoverText(int settlementId)
        {
            var w = app.World;
            if (w == null || settlementId <= 0 || settlementId > w.Settlements.Count) return "";
            var s = w.Settlements[settlementId - 1];
            return Names.Settlement(w, s.Id) + ": " + N(s.Population) + " people"
                + (s.MajorityBelief > 0 ? ", most hold " + w.IdeaById(s.MajorityBelief).Name : "")
                + (s.OpenFamine != null ? ", in famine" : "");
        }

        // ---------- input ----------

        void OnNewWorldClicked()
        {
            if (!ulong.TryParse(seedField.value.Trim(), NumberStyles.Integer, Inv, out ulong seed))
            {
                seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
                return;
            }
            app.NewWorldAsync(seed);
        }

        Vector2? PanelToScreen(Vector2 panel)
        {
            // Panel coordinates (origin top left, panel scale) to screen pixels (origin bottom left).
            var rb = root.worldBound;
            if (rb.width <= 0 || rb.height <= 0) return null;
            float x = (panel.x - rb.x) / rb.width * Screen.width;
            float y = Screen.height - (panel.y - rb.y) / rb.height * Screen.height;
            return new Vector2(x, y);
        }

        void OnMapPointerDown(PointerDownEvent e)
        {
            if (e.button != 0 || e.target != mapArea) return;
            var p = PanelToScreen(e.position);
            if (p.HasValue) app.OnMapClicked(p.Value);
        }

        void OnMapPointerMove(PointerMoveEvent e)
        {
            var w = app.World;
            var p = e.target == mapArea ? PanelToScreen(e.position) : null;
            int id = p.HasValue && w != null && app.Map.MapCamera != null ? app.Map.PickSettlement(w, app.Map.ScreenToMap(p.Value)) : 0;
            if (id <= 0) { hoverLabel.AddToClassList("hidden"); return; }
            hoverLabel.text = HoverText(id);
            var mb = mapArea.worldBound;
            hoverLabel.style.left = e.position.x - mb.x + 14;
            hoverLabel.style.top = e.position.y - mb.y + 10;
            hoverLabel.RemoveFromClassList("hidden");
        }

        /// <summary>The map area in normalized screen coordinates (origin bottom left), for the camera's viewport.</summary>
        public Rect MapViewport()
        {
            var rb = root.worldBound;
            var mb = mapArea.worldBound;
            if (rb.width <= 0 || rb.height <= 0 || mb.width <= 0 || mb.height <= 0) return new Rect(0, 0, 1, 1);
            return new Rect((mb.x - rb.x) / rb.width, 1 - (mb.yMax - rb.y) / rb.height, mb.width / rb.width, mb.height / rb.height);
        }

        // ---------- formatting ----------

        static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
        static string N(long v) { return v.ToString("N0", Inv); }
        static string F2(double v) { return v.ToString("0.00", Inv); }
        static string Pct(double v) { return (v * 100).ToString("0", Inv) + "%"; }
    }
}
