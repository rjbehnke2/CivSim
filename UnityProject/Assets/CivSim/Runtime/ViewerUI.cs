using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    /// Story.Names. Religion (M7): the settlement's temple (faith, authority, stores, relief, high priest, tithe,
    /// pilgrims' offerings, rivals), notables grouped by role, religions marked apart in the Faiths tab and the faith
    /// legend. The History tab charts the viewer's own HistoryRecorder (world and selected settlement). Technology (M8):
    /// a Technology section in the settlement panel (techniques by domain with when and where from, their effects,
    /// soil, hardship memories, likely inventions, losses), a Technology tab (every technique with its tier,
    /// prerequisites, effects, first inventor, counts and reach; a click rings its knowers on the map), Technology and
    /// Soil map modes with legends, and technology and soil series in the History tab.
    /// Plain class over a root element, so it also works on a cloned tree with no panel (ViewerCheck).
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

        public enum Tab { Chronicle, Timeline, Faiths, Technology, History }
        /// <summary>Inventions the settlement panel lists as likely this year.</summary>
        public const int LikelyInventions = 3;
        /// <summary>Lines in the ideas chart.</summary>
        public const int HistoryIdeas = 5;

        static readonly string[] SeasonNames = { "Spring", "Summer", "Autumn", "Winter" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex EventIdPattern = new Regex(@"#(\d+)", RegexOptions.Compiled);
        const string StateLegend = "green: normal   red: famine   yellow: recent riot   grey: empty site";
        const string FaithLegend = "colour = majority belief, grey = no majority; markers beside discs:";
        const string TechLegend = "colour = techniques known (of " + "{0}" + "); settlements at each level:";
        const string SoilLegend = "colour = soil quality (worn land yields less); settlements in each band:";

        readonly ViewerApp app;
        readonly VisualElement root, mapArea, mapLabels, faithLegend, notablesList, characterPanel,
            chronicleTab, timelineTab, faithsTab, historyTab, whyPanel, techTab, settlementTechList, techLegendBox;
        readonly Button playButton, stepButton, newWorldButton, closeCharacterButton, stateModeButton, faithModeButton,
            chronicleTabButton, timelineTabButton, faithsTabButton, historyTabButton, whyBackButton, whyCloseButton, highPriestButton,
            techModeButton, soilModeButton, techTabButton;
        readonly SliderInt speedSlider;
        readonly Toggle fastForwardToggle, chronicleFilterToggle;
        readonly TextField seedField;
        readonly Label dateLabel, speedLabel, settlementTitle, settlementNote, settlementStats, settlementIdeas, characterTitle, characterBody,
            chronicleCount, worldStats, legendLabel, hoverLabel, timelineHeader, faithsHeader, whyTitle, settlementTemple, settlementRivals, historyHeader,
            settlementTech, settlementSoil, settlementTechTitle, techHeader;
        readonly ListView chronicleList;
        readonly ScrollView timelineScroll, faithsScroll, whyScroll, historyScroll, settlementScroll, techScroll;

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
        readonly List<Label> faithTextLabels = new List<Label>();
        readonly List<bool> faithIsReligion = new List<bool>();
        readonly List<Button> notableButtons = new List<Button>();
        readonly List<int> notableIds = new List<int>();
        readonly List<CharacterRole> notableGroups = new List<CharacterRole>();
        readonly List<int> templeRivalIds = new List<int>();
        readonly List<int> legendReligions = new List<int>();
        readonly List<int> legendBeliefs = new List<int>();
        readonly List<LineChart> historyCharts = new List<LineChart>();
        LineChart worldPopChart, settlementsChart, eventsChart, ideasChart, sPopChart, sFoodChart, sFaithChart,
            techsChart, soilChart, techEventsChart, sTechsChart, sSoilChart;
        readonly List<int> settlementTechIds = new List<int>();
        readonly List<Label> settlementTechRows = new List<Label>();
        readonly List<int> techTabIds = new List<int>();
        readonly List<Label> techTabRows = new List<Label>();
        readonly List<Label> techFirstRows = new List<Label>();
        readonly List<int> legendTechLevels = new List<int>();
        string techKey, settlementTechKey;
        Label historySettlementHeader;
        VisualElement historySettlementBox;
        string historyKey;
        int highPriestShown = -1;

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
        /// <summary>Notable buttons (1 for the "(none)" label when there are none).</summary>
        public int NotableButtonCount { get { return notableButtons.Count > 0 ? notableButtons.Count : notablesList.childCount; } }
        public IEnumerable<string> NotableTexts { get { foreach (var b in notableButtons) yield return b.text; } }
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
        public IEnumerable<string> FaithTexts { get { foreach (var l in faithTextLabels) yield return l.text; } }
        /// <summary>Per Faiths row: is it marked as a religion (it has temples)?</summary>
        public IReadOnlyList<bool> FaithIsReligion { get { return faithIsReligion; } }
        /// <summary>Notable ids in display order, and the role group each sits under.</summary>
        public IReadOnlyList<int> NotableIds { get { return notableIds; } }
        public IReadOnlyList<CharacterRole> NotableGroups { get { return notableGroups; } }
        /// <summary>Group headings shown in the notables list ("Priests (2)").</summary>
        public IEnumerable<string> NotableGroupTexts { get { foreach (var c in notablesList.Children()) if (c.ClassListContains("notable-group")) yield return ((Label)c).text; } }
        public string TempleText { get { return settlementTemple.text; } }
        public string RivalsText { get { return settlementRivals.text; } }
        /// <summary>The high priest the temple panel links to (-1: none shown).</summary>
        public int HighPriestShown { get { return highPriestShown; } }
        public string HighPriestText { get { return highPriestButton.text; } }
        /// <summary>Settlements listed as rivals of the selected one.</summary>
        public IReadOnlyList<int> TempleRivalIds { get { return templeRivalIds; } }
        /// <summary>Faith legend: religions and plain majority beliefs listed.</summary>
        public IReadOnlyList<int> LegendReligions { get { return legendReligions; } }
        public IReadOnlyList<int> LegendBeliefs { get { return legendBeliefs; } }
        public IReadOnlyList<LineChart> HistoryCharts { get { return historyCharts; } }
        /// <summary>Settlement panel, Technology section: the summary (count and effects), the soil/hardship text, and
        /// the technique rows (Techs.All indices in display order, grouped by domain).</summary>
        public string SettlementTechText { get { return settlementTech.text; } }
        public string SettlementSoilText { get { return settlementSoil.text; } }
        public IReadOnlyList<int> SettlementTechIds { get { return settlementTechIds; } }
        public IEnumerable<string> SettlementTechRowTexts { get { foreach (var l in settlementTechRows) yield return l.text; } }
        public IEnumerable<string> SettlementTechDomainTexts { get { foreach (var c in settlementTechList.Children()) if (c.ClassListContains("tech-domain")) yield return ((Label)c).text; } }
        /// <summary>Technology tab: techniques in display order, their texts and first-invention lines.</summary>
        public IReadOnlyList<int> TechTabIds { get { return techTabIds; } }
        public IEnumerable<string> TechTabTexts { get { foreach (var l in techTabRows) yield return l.text; } }
        public IEnumerable<string> TechFirstTexts { get { foreach (var l in techFirstRows) yield return l.text; } }
        public string TechHeaderText { get { return techHeader.text; } }
        /// <summary>Technology legend: the technique counts given a swatch.</summary>
        public IReadOnlyList<int> LegendTechLevels { get { return legendTechLevels; } }
        /// <summary>Every label in the map's legend box (swatch and marker captions), in order.</summary>
        public IEnumerable<string> LegendItemTexts { get { return faithLegend.Query<Label>(className: "legend-label").ToList().Select(l => l.text); } }
        public int HighlightedTech { get { return app.Map != null ? app.Map.HighlightTech : -1; } }
        public LineChart TechsChart { get { return techsChart; } }
        public LineChart SoilChart { get { return soilChart; } }
        public LineChart TechEventsChart { get { return techEventsChart; } }
        public LineChart SettlementTechsChart { get { return sTechsChart; } }
        public LineChart SettlementSoilChart { get { return sSoilChart; } }
        public LineChart WorldPopulationChart { get { return worldPopChart; } }
        public LineChart SettlementsChart { get { return settlementsChart; } }
        public LineChart EventsChart { get { return eventsChart; } }
        public LineChart IdeasChart { get { return ideasChart; } }
        public LineChart SettlementPopulationChart { get { return sPopChart; } }
        public LineChart SettlementFoodChart { get { return sFoodChart; } }
        public LineChart SettlementFaithChart { get { return sFaithChart; } }
        public bool SettlementHistoryVisible { get { return !historySettlementBox.ClassListContains("hidden"); } }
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
            historyTabButton = Q<Button>("historyTabButton");
            highPriestButton = Q<Button>("highPriestButton");
            techModeButton = Q<Button>("techModeButton");
            soilModeButton = Q<Button>("soilModeButton");
            techTabButton = Q<Button>("techTabButton");
            techTab = Q<VisualElement>("techTab");
            techScroll = Q<ScrollView>("techScroll");
            techHeader = Q<Label>("techHeader");
            settlementTech = Q<Label>("settlementTech");
            settlementTechTitle = Q<Label>("settlementTechTitle");
            settlementSoil = Q<Label>("settlementSoil");
            settlementTechList = Q<VisualElement>("settlementTechList");
            settlementTemple = Q<Label>("settlementTemple");
            settlementRivals = Q<Label>("settlementRivals");
            historyHeader = Q<Label>("historyHeader");
            historyTab = Q<VisualElement>("historyTab");
            historyScroll = Q<ScrollView>("historyScroll");
            settlementScroll = Q<ScrollView>("settlementScroll");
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
            techModeButton.clicked += () => SetMapMode(MapView.MapMode.Technology);
            soilModeButton.clicked += () => SetMapMode(MapView.MapMode.Soil);
            techTabButton.clicked += () => SelectTab(Tab.Technology);
            chronicleTabButton.clicked += () => SelectTab(Tab.Chronicle);
            timelineTabButton.clicked += () => SelectTab(Tab.Timeline);
            faithsTabButton.clicked += () => SelectTab(Tab.Faiths);
            historyTabButton.clicked += () => SelectTab(Tab.History);
            highPriestButton.clicked += ClickHighPriest;
            BuildHistoryCharts();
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
            notablesKey = timelineKey = faithsKey = historyKey = techKey = settlementTechKey = null;
            if (app.Map != null) app.Map.HighlightTech = -1;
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
                settlementTemple.text = "";
                settlementRivals.text = "";
                templeRivalIds.Clear();
                SetHighPriest(-1, "");
                RefreshTechnology(w, null);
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
            RefreshTemple(w, s);
            RefreshTechnology(w, s);
            SetNotables(w, s);
        }

        /// <summary>The temple panel: faith, authority, stores, relief, high priest, tithe, offerings, holy site, rivals.</summary>
        void RefreshTemple(World w, Settlement s)
        {
            templeRivalIds.Clear();
            var t = MapView.StandingTemple(w, s);
            var sb = new StringBuilder();
            double need = s.Alive ? Simulator.AnnualConsumption(s, w.Params) : 0;
            if (t == null) sb.Append("No temple stands here.");
            else
            {
                sb.Append(TempleFaithLine(w, t)).Append('\n');
                sb.Append("Founded year ").Append(World.YearOf(t.FoundedSeason)).Append('\n');
                sb.Append("Authority ").Append(Pct(t.Authority)).Append('\n');
                sb.Append("Stores ").Append(N((long)Math.Round(t.Food))).Append(" food");
                if (need > 0) sb.Append(" (").Append((t.Food / need).ToString("0.00", Inv)).Append(" years of need)");
                sb.Append('\n');
                sb.Append("Relief given ").Append(N((long)Math.Round(t.ReliefGiven))).Append(" food in all\n");
                sb.Append("Tithe this year ").Append(N((long)Math.Round(s.TitheYear))).Append(" food");
            }
            if (s.PilgrimGoodsYear > 0 || t != null) sb.Append("\nPilgrims' offerings this year ").Append(N((long)Math.Round(s.PilgrimGoodsYear))).Append(" goods");
            var holy = new List<string>();
            foreach (var idea in w.Ideas) if (!idea.Extinct && idea.Temples > 0 && idea.HolySite == s.Id) holy.Add(idea.Name);
            if (holy.Count > 0) sb.Append("\nHoly site of ").Append(string.Join(", ", holy));
            settlementTemple.text = sb.ToString();

            if (t != null && t.HighPriest > 0 && t.HighPriest <= w.Characters.Count)
            {
                var hp = w.CharacterById(t.HighPriest);
                SetHighPriest(t.HighPriest, "High priest: " + Names.Character(w, t.HighPriest) + ", " + hp.AgeYears + (hp.Alive ? "" : " (" + hp.Status.ToString().ToLowerInvariant() + ")"));
            }
            else SetHighPriest(-1, "");

            var rivals = new StringBuilder();
            foreach (var (other, k) in Rivals(w, s))
            {
                templeRivalIds.Add(other.Id);
                var ot = MapView.StandingTemple(w, other);
                rivals.Append("\n  ").Append(Names.Settlement(w, other.Id)).Append(" (").Append(w.IdeaById(ot.Faith).Name).Append("), strength ").Append(F2(k));
            }
            settlementRivals.text = t == null ? "" : templeRivalIds.Count == 0 ? "No rivals among its neighbours."
                : "Rivals (rivalry " + F2(s.Rivalry) + " this year):" + rivals;
        }

        /// <summary>"Temple of Velarism (a religion of 12 temples)".</summary>
        public static string TempleFaithLine(World w, Temple t)
        {
            var faith = w.IdeaById(t.Faith);
            return "Temple of " + faith.Name + " (a religion of " + faith.Temples + (faith.Temples == 1 ? " temple)" : " temples)");
        }

        /// <summary>Linked settlements whose standing temple serves another faith, with the rivalry's strength.</summary>
        public static List<(Settlement s, double k)> Rivals(World w, Settlement s)
        {
            var list = new List<(Settlement, double)>();
            foreach (var e in w.Edges)
            {
                Settlement other = null;
                if (Links.At(w, e.A) == s) other = Links.At(w, e.B);
                else if (Links.At(w, e.B) == s) other = Links.At(w, e.A);
                if (other == null) continue;
                double k = MapView.RivalryStrength(w, e);
                if (k >= 0) list.Add((other, k));
            }
            list.Sort((a, b) => a.Item2 != b.Item2 ? b.Item2.CompareTo(a.Item2) : a.Item1.Id.CompareTo(b.Item1.Id));
            return list;
        }

        void SetHighPriest(int id, string text)
        {
            highPriestShown = id;
            highPriestButton.text = text;
            highPriestButton.EnableInClassList("hidden", id <= 0);
        }

        /// <summary>The high priest's button: open their biography.</summary>
        public void ClickHighPriest() { if (highPriestShown > 0) ShowCharacter(highPriestShown); }

        /// <summary>Scroll the settlement panel so the temple section is in view.</summary>
        public void ScrollToTemple() { settlementScroll.ScrollTo(settlementRivals); }

        /// <summary>Scroll the History tab down to the selected settlement's charts.</summary>
        public void ScrollHistoryToSettlement() { historyScroll.ScrollTo(sFaithChart.ReadoutLabel); }

        /// <summary>Scroll the History tab to the technology and soil charts.</summary>
        public void ScrollHistoryToTechnology() { historyScroll.ScrollTo(techEventsChart.ReadoutLabel); }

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
                for (int i = 0; i < notableButtons.Count; i++) notableButtons[i].text = NotableLine(w, w.CharacterById(notableIds[i]));
                return;
            }
            notablesKey = k;
            notablesList.Clear();
            notableButtons.Clear();
            notableIds.Clear();
            notableGroups.Clear();
            if (s == null) return;
            if (s.Notables.Count == 0) { notablesList.Add(new Label("(none)")); return; }
            foreach (var role in new[] { CharacterRole.Rebel, CharacterRole.Priest, CharacterRole.Prophet, CharacterRole.Ruler })
            {
                int n = 0;
                foreach (var ch in s.Notables) if (ch.Role == role) n++;
                if (n == 0) continue;
                var head = new Label(RoleGroup(role) + " (" + n + ")");
                head.AddToClassList("notable-group");
                notablesList.Add(head);
                foreach (var ch in s.Notables)
                {
                    if (ch.Role != role) continue;
                    int id = ch.Id;
                    var b = new Button(() => ShowCharacter(id)) { text = NotableLine(w, ch) };
                    b.AddToClassList("notable-button");
                    b.EnableInClassList("inactive", ch.Status != CharacterStatus.Active);
                    notablesList.Add(b);
                    notableButtons.Add(b);
                    notableIds.Add(id);
                    notableGroups.Add(role);
                }
            }
        }

        public static string RoleGroup(CharacterRole role)
        {
            return role == CharacterRole.Priest ? "Priests" : role == CharacterRole.Prophet ? "Prophets" : role == CharacterRole.Ruler ? "Rulers" : "Rebels";
        }

        static string NotableLine(World w, Character ch)
        {
            string role = "";
            if (ch.Role == CharacterRole.Priest)
            {
                var s = ch.Settlement > 0 ? w.Settlements[ch.Settlement - 1] : null;
                var t = s != null ? MapView.StandingTemple(w, s) : null;
                role = t != null && t.HighPriest == ch.Id ? ", high priest of " + w.IdeaById(t.Faith).Name : ", priest";
            }
            else if (ch.Role == CharacterRole.Prophet) role = ", prophet";
            else if (ch.Role == CharacterRole.Ruler)
            {
                var s = ch.Settlement > 0 ? w.Settlements[ch.Settlement - 1] : null;
                var pol = PolitySystem.Of(w, s);
                role = pol != null && pol.Ruler == ch.Id ? ", ruler of " + Names.Polity(w, pol.Id) : ", former ruler";
            }
            return Names.CharacterIn(w, ch.Id, ch.Settlement) + ", " + ch.AgeYears + role + (ch.Status == CharacterStatus.Imprisoned ? ", imprisoned" : "")
                + (ch.FactionGroup >= 0 ? ", faction leader" : "") + (ch.FoundedIdea > 0 ? ", founder of " + w.IdeaById(ch.FoundedIdea).Name : "")
                + "  (standing " + ch.Standing.ToString("0.00", Inv) + ")";
        }

        // ---------- technology ----------

        /// <summary>The settlement panel's Technology section: known techniques by domain, effects, soil and hardships.</summary>
        void RefreshTechnology(World w, Settlement s)
        {
            if (w == null || s == null)
            {
                settlementTech.text = "";
                settlementSoil.text = "";
                SetTechRows(w, null);
                return;
            }
            int known = TechSystem.KnownCount(s);
            settlementTech.text = (known == 0 ? "Knows no techniques yet." : "Knows " + known + " of " + Techs.Count + " techniques.")
                + "\nEffects: " + EffectsText(s.TechYield, s.TechCraft, s.TechSpoilage, s.TechPlague, s.TechDefense, s.TechInvention, s.TechDegrade, "none yet") + ".";
            SetTechRows(w, s);
            settlementSoil.text = SoilText(w, s);
        }

        /// <summary>One row per known technique, under its domain; rebuilt only when the set or its sources change.</summary>
        void SetTechRows(World w, Settlement s)
        {
            var key = new StringBuilder(s != null ? s.Id.ToString(Inv) : "-");
            if (s != null && s.Techs != null)
                for (int t = 0; t < Techs.Count; t++) if (s.Techs[t]) key.Append(',').Append(t).Append(':').Append(s.TechSince[t]).Append(':').Append(s.TechFrom[t]);
            if (key.ToString() == settlementTechKey) return;
            settlementTechKey = key.ToString();
            settlementTechList.Clear();
            settlementTechIds.Clear();
            settlementTechRows.Clear();
            if (s == null || s.Techs == null) return;
            foreach (TechDomain domain in Enum.GetValues(typeof(TechDomain)))
            {
                bool any = false;
                for (int t = 0; t < Techs.Count; t++)
                {
                    var d = Techs.All[t];
                    if (d.Domain != domain || !s.Techs[t]) continue;
                    if (!any)
                    {
                        any = true;
                        var head = new Label(DomainName(domain));
                        head.AddToClassList("tech-domain");
                        settlementTechList.Add(head);
                    }
                    var row = new Label(TechRowText(w, s, t));
                    row.AddToClassList("tech-row");
                    int tech = t, from = s.TechFrom[t], self = s.Id;
                    ulong ev = s.TechEvent[t];
                    // From elsewhere: select the source; invented here: ask why.
                    Action open = from > 0 && from != self ? (Action)(() => app.Select(from)) : () => { if (ev != 0) ShowWhy(ev); };
                    row.AddToClassList("link");
                    row.userData = open;
                    row.AddManipulator(new Clickable(open));
                    settlementTechList.Add(row);
                    settlementTechIds.Add(tech);
                    settlementTechRows.Add(row);
                }
            }
        }

        /// <summary>Click technique row i of the settlement panel (the same handler as the pointer).</summary>
        public void ClickSettlementTechRow(int i) { ((Action)settlementTechRows[i].userData)(); }

        /// <summary>"the plough: year 34, invented here" / "...: year 80, from Velmor" / "...: year 90, brought by its founders from Velmor".</summary>
        public static string TechRowText(World w, Settlement s, int t)
        {
            int from = s.TechFrom[t];
            string where = from == s.Id ? "invented here"
                : from == s.FoundedFrom && s.TechSince[t] == s.FoundedSeason ? "brought by its founders from " + Names.Settlement(w, from)
                : from > 0 ? "from " + Names.Settlement(w, from) : "known";
            return Techs.All[t].Name + ": year " + World.YearOf(s.TechSince[t]) + ", " + where;
        }

        public static string DomainName(TechDomain d) { return d.ToString(); }

        /// <summary>Effects as plain words: "harvests +15%, goods made +10%, raid defense +0.08", or the fallback when there are none.</summary>
        public static string EffectsText(double yield, double craft, double spoilage, double plague, double defense, double invention, double degrade, string none)
        {
            var parts = new List<string>();
            if (yield != 1) parts.Add("harvests " + SignedPct(yield));
            if (craft != 1) parts.Add("goods made " + SignedPct(craft));
            if (spoilage != 1) parts.Add("food spoilage " + SignedPct(spoilage));
            if (plague != 1) parts.Add("plague deaths " + SignedPct(plague));
            if (defense != 0) parts.Add("raid defense +" + defense.ToString("0.00", Inv));
            if (invention != 1) parts.Add("invention " + SignedPct(invention));
            if (degrade != 1) parts.Add("soil wear " + SignedPct(degrade));
            return parts.Count > 0 ? string.Join(", ", parts) : none;
        }

        public static string TechEffects(TechDef d) { return EffectsText(d.Yield, d.Craft, d.Spoilage, d.Plague, d.Defense, d.Invention, d.Degrade, "no direct effect"); }

        /// <summary>A multiplier as a signed percentage change: 1.15 -> "+15%", 0.8 -> "-20%".</summary>
        public static string SignedPct(double m)
        {
            double v = Math.Round(100 * (m - 1), MidpointRounding.AwayFromZero);
            return (v >= 0 ? "+" : "") + v.ToString("0", Inv) + "%";
        }

        /// <summary>Soil, land, hardship memories, the likeliest inventions this year, and techniques lost here.</summary>
        string SoilText(World w, Settlement s)
        {
            var p = w.Params;
            var sb = new StringBuilder();
            sb.Append("Soil quality ").Append(Pct(s.SoilQuality)).Append(", worked at ").Append(Pct(s.SoilIntensity)).Append(" of its potential (")
              .Append(s.SoilIntensity > p.SoilSustainable ? "above" : "within").Append(" the ").Append(Pct(p.SoilSustainable)).Append(" it can bear, so it ")
              .Append(s.SoilIntensity > p.SoilSustainable ? "is wearing out" : s.SoilQuality < 1 ? "is recovering" : "holds").Append(")\n");
            if (s.LandBase > 0) sb.Append("Land ").Append(N((long)Math.Round(s.Land))).Append(" of an original ").Append(N((long)Math.Round(s.LandBase)))
                .Append(" (").Append(Pct(s.Land / s.LandBase)).Append(")\n");
            else sb.Append("Land ").Append(N((long)Math.Round(s.Land))).Append('\n');
            sb.Append("Hardships remembered: famine ").Append(F2(s.FamineMemory)).Append(", raids ").Append(F2(s.RaidMemory)).Append(", plague ").Append(F2(s.PlagueMemory));
            var likely = LikelyInventionsOf(w, s);
            if (likely.Count > 0)
            {
                var parts = new List<string>();
                foreach (var (t, rate) in likely) parts.Add(Techs.All[t].Name + " " + RatePct(rate));
                sb.Append("\nLikeliest inventions this year: ").Append(string.Join(", ", parts));
            }
            var lost = new List<string>();
            foreach (var e in w.Chronicle) if (e.Type == WorldEventType.TechLost && e.Settlement == s.Id) lost.Add(e.Detail + " (year " + World.YearOf(e.Season) + ")");
            if (lost.Count > 0) sb.Append("\nLost here: ").Append(string.Join(", ", lost));
            return sb.ToString();
        }

        /// <summary>The techniques a live settlement is likeliest to invent this year (TechSystem.InventionRate), most likely first.</summary>
        public static List<(int t, double rate)> LikelyInventionsOf(World w, Settlement s)
        {
            var list = new List<(int, double)>();
            // InventionRate allocates the arrays of a settlement with none, so only ask settlements that have them.
            if (!s.Alive || s.Population <= 0 || s.Techs == null) return list;
            for (int t = 0; t < Techs.Count; t++)
            {
                double r = TechSystem.InventionRate(w, s, t);
                if (r > 0) list.Add((t, r));
            }
            list.Sort((a, b) => a.Item2 != b.Item2 ? b.Item2.CompareTo(a.Item2) : a.Item1.CompareTo(b.Item1));
            if (list.Count > LikelyInventions) list.RemoveRange(LikelyInventions, list.Count - LikelyInventions);
            return list;
        }

        /// <summary>A yearly chance as a percentage: "1.2%", "0.04%", or "<0.01%".</summary>
        public static string RatePct(double r) { return r < 0.0001 ? "<0.01%" : (100 * r).ToString(r < 0.01 ? "0.00" : "0.0", Inv) + "%"; }

        /// <summary>Scroll the settlement panel so the Technology section is in view.</summary>
        public void ScrollToTechnology() { settlementScroll.ScrollTo(settlementTechTitle); }

        /// <summary>The Technology tab: every technique with tier, prerequisites, effects, first inventor, counts and reach.</summary>
        void RefreshTechTab(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Year + ":" + HighlightedTech;
            if (!force && key == techKey) return;
            techKey = key;
            techScroll.Clear();
            techTabIds.Clear();
            techTabRows.Clear();
            techFirstRows.Clear();
            int invented = 0;
            for (int t = 0; t < Techs.Count; t++) if (w.TechFirst[t] != 0) invented++;
            techHeader.text = Techs.Count + " techniques, " + invented + " invented somewhere; " + HistoryRecorder.MeanTechsKnown(w).ToString("0.0", Inv)
                + " known per settlement on average, median soil quality " + Pct(HistoryRecorder.MedianSoilQuality(w))
                + ". Click a technique to ring the settlements that know it (gold: first inventor); click its first invention to ask why.";
            var x = Story;
            foreach (TechDomain domain in Enum.GetValues(typeof(TechDomain)))
            {
                var head = new Label(DomainName(domain));
                head.AddToClassList("faith-group");
                techScroll.Add(head);
                for (int t = 0; t < Techs.Count; t++)
                {
                    if (Techs.All[t].Domain != domain) continue;
                    int tech = t;
                    var row = new Label(TechLine(w, t));
                    row.AddToClassList("tech-tab-row");
                    row.EnableInClassList("selected", HighlightedTech == t);
                    Action highlight = () => HighlightTech(HighlightedTech == tech ? -1 : tech);
                    row.userData = highlight;
                    row.AddManipulator(new Clickable(highlight));
                    techScroll.Add(row);
                    var first = new Label(FirstLine(x, t));
                    first.AddToClassList("tech-first");
                    ulong ev = w.TechFirst[t];
                    Action why = () => { if (ev != 0) ShowWhy(ev); };
                    first.userData = why;
                    if (ev != 0) { first.AddToClassList("link"); first.AddManipulator(new Clickable(why)); }
                    techScroll.Add(first);
                    techTabIds.Add(t);
                    techTabRows.Add(row);
                    techFirstRows.Add(first);
                }
            }
        }

        /// <summary>Click Technology-tab row i (highlight its knowers; again to clear), or its first-invention line (Why?).</summary>
        public void ClickTechRow(int i) { ((Action)techTabRows[i].userData)(); }
        public void ClickTechFirst(int i) { ((Action)techFirstRows[i].userData)(); }

        /// <summary>Ring the settlements that know a technique on the map (-1 clears).</summary>
        public void HighlightTech(int tech)
        {
            if (app.Map == null) return;
            app.Map.HighlightTech = tech >= 0 && tech < Techs.Count ? tech : -1;
            if (app.World != null) app.Map.Refresh(app.World, app.SelectedSettlement);
            for (int i = 0; i < techTabRows.Count; i++) techTabRows[i].EnableInClassList("selected", techTabIds[i] == app.Map.HighlightTech);
            techKey = null;
            RefreshLegend();
            if (tab == Tab.Technology) RefreshTechTab(true);
        }

        /// <summary>A Technology-tab entry: name, tier, what it needs and spurs it, effects, counts and reach.</summary>
        public static string TechLine(World w, int t)
        {
            var d = Techs.All[t];
            int alive = 0, knowers = 0;
            foreach (var s in w.Settlements) if (s.Alive) { alive++; if (TechSystem.Knows(s, t)) knowers++; }
            var pre = new List<string>();
            foreach (var q in d.Prereqs) pre.Add(Techs.All[q].Name);
            string spur = d.Need == TechNeed.Famine ? "spurred by famine" : d.Need == TechNeed.Raid ? "spurred by raids" : d.Need == TechNeed.Plague ? "spurred by plague" : "";
            string res = d.Resource == TechResource.Fertility ? "likelier on fertile land" : d.Resource == TechResource.Materials ? "likelier where materials are rich" : "";
            string drivers = spur.Length > 0 && res.Length > 0 ? spur + ", " + res : spur + res;
            return Cap(d.Name) + " (tier " + d.Tier + ")" + (drivers.Length > 0 ? ", " + drivers : "")
                + "\nNeeds " + (pre.Count > 0 ? string.Join(" and ", pre) : "nothing first") + ". Effects: " + TechEffects(d) + "."
                + "\nKnown in " + knowers + " of " + alive + " settlements (" + SharePct(alive > 0 ? knowers / (double)alive : 0) + "); invented "
                + Times(w.TechInventions[t]) + ", lost " + Times(w.TechLosses[t]);
        }

        static string Times(int n) { return n == 1 ? "once" : n + " times"; }

        /// <summary>"First invented in Velmor, year 12. Why?" or "Not yet invented anywhere."</summary>
        public static string FirstLine(StoryIndex x, int t)
        {
            var w = x.World;
            var e = w.TechFirst[t] != 0 ? x.Event(w.TechFirst[t]) : null;
            if (e == null) return "Not yet invented anywhere.";
            return "First invented in " + Names.Settlement(w, e.Settlement) + ", year " + World.YearOf(e.Season) + ". Why?";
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
            historyTab.EnableInClassList("hidden", t != Tab.History);
            techTab.EnableInClassList("hidden", t != Tab.Technology);
            techTabButton.EnableInClassList("selected", t == Tab.Technology);
            historyTabButton.EnableInClassList("selected", t == Tab.History);
            chronicleTabButton.EnableInClassList("selected", t == Tab.Chronicle);
            timelineTabButton.EnableInClassList("selected", t == Tab.Timeline);
            faithsTabButton.EnableInClassList("selected", t == Tab.Faiths);
            RefreshTab(false);
        }

        void RefreshTab(bool force)
        {
            if (tab == Tab.Timeline) RefreshTimeline(force);
            else if (tab == Tab.Faiths) RefreshFaiths(force);
            else if (tab == Tab.History) RefreshHistory(force);
            else if (tab == Tab.Technology) RefreshTechTab(force);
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
            faithTextLabels.Clear();
            faithIsReligion.Clear();
            var live = new List<Idea>();
            int extinct = 0, religions = 0;
            foreach (var i in w.Ideas) if (i.Extinct) extinct++; else { live.Add(i); if (IsReligion(i)) religions++; }
            // Religions first, then the other ideas; most held first within each.
            live.Sort((a, b) => IsReligion(a) != IsReligion(b) ? (IsReligion(a) ? -1 : 1)
                : a.Holders != b.Holders ? b.Holders.CompareTo(a.Holders) : a.Id.CompareTo(b.Id));
            faithsHeader.text = w.Ideas.Count == 0 ? "No ideas yet. They begin with discontent and take a century or more to appear."
                : live.Count + " ideas held (" + religions + " religions with temples), " + extinct + " died out. Religions first, then the other "
                  + "beliefs and customs, most held first; click one to see how it began.";
            bool? group = null;
            for (int k = 0; k < live.Count && k < FaithsShown; k++)
            {
                var idea = live[k];
                bool religion = IsReligion(idea);
                if (group != religion)
                {
                    group = religion;
                    var head = new Label(religion ? "Religions (" + religions + ")" : "Beliefs and customs without temples");
                    head.AddToClassList("faith-group");
                    faithsScroll.Add(head);
                }
                faithIds.Add(idea.Id);
                faithIsReligion.Add(religion);
                var row = new VisualElement();
                row.AddToClassList("faith-row");
                var swatch = new VisualElement();
                swatch.AddToClassList("faith-swatch");
                swatch.style.backgroundColor = idea.IsBelief ? MapView.FaithColor(idea.Id) : new Color(0, 0, 0, 0);
                row.Add(swatch);
                var tag = new Label(religion ? "RELIGION" : idea.IsBelief ? "belief" : "custom");
                tag.AddToClassList("faith-tag");
                tag.EnableInClassList("belief", !religion);
                row.Add(tag);
                var text = new Label(FaithLine(w, idea));
                text.AddToClassList("faith-row-text");
                row.Add(text);
                faithTextLabels.Add(text);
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
            string religion = "";
            if (IsReligion(idea))
                religion = "\nReligion: " + idea.Temples + (idea.Temples == 1 ? " temple" : " temples")
                    + (idea.HolySite > 0 ? ", holy site " + Names.Settlement(w, idea.HolySite) : ", no holy site");
            return idea.Name + " (" + (IsReligion(idea) ? "religion" : idea.IsBelief ? "belief" : "custom") + ", year " + World.YearOf(idea.FoundedSeason) + ")\n"
                + N(idea.Holders) + " holders; held by 10%+ in " + held + " settlements" + (idea.IsBelief ? ", majority in " + majority : "")
                + " (peak " + idea.PeakSettlements + "); " + origin + " in " + Names.Settlement(w, idea.OriginSettlement) + religion;
        }

        /// <summary>A religion is a live idea with temples (M7).</summary>
        public static bool IsReligion(Idea idea) { return !idea.Extinct && idea.Temples > 0; }

        // ---------- history ----------

        static readonly Color PopColor = new Color(0.55f, 0.8f, 0.95f);
        static readonly Color SettlementsColor = new Color(0.42f, 0.78f, 0.45f);
        static readonly Color TemplesColor = new Color(1f, 0.84f, 0.3f);
        static readonly Color FoodColor = new Color(0.85f, 0.7f, 0.4f);
        static readonly Color TechLineColor = new Color(0.45f, 0.9f, 1f);
        static readonly Color SoilLineColor = new Color(0.8f, 0.66f, 0.3f);
        static readonly Color InventionColor = new Color(0.55f, 0.82f, 0.5f);
        static readonly Color LossColor = new Color(0.93f, 0.45f, 0.35f);

        void BuildHistoryCharts()
        {
            worldPopChart = AddChart("World population", historyScroll);
            settlementsChart = AddChart("Settlements and standing temples", historyScroll);
            eventsChart = AddChart("Famines, riots and raids begun per year", historyScroll);
            ideasChart = AddChart("Holders of the five most held ideas", historyScroll);
            techsChart = AddChart("Techniques known per settlement (mean)", historyScroll);
            soilChart = AddChart("Soil quality (median settlement)", historyScroll);
            techEventsChart = AddChart("Inventions and techniques lost per year", historyScroll);
            historySettlementHeader = new Label("");
            historySettlementHeader.AddToClassList("history-section");
            historyScroll.Add(historySettlementHeader);
            historySettlementBox = new VisualElement();
            historyScroll.Add(historySettlementBox);
            sPopChart = AddChart("Population", historySettlementBox);
            sFoodChart = AddChart("Food stores (years of need)", historySettlementBox);
            sFaithChart = AddChart("Majority belief", historySettlementBox);
            sFaithChart.AddToClassList("strip");
            sTechsChart = AddChart("Techniques known", historySettlementBox);
            sSoilChart = AddChart("Soil quality", historySettlementBox);
        }

        LineChart AddChart(string title, VisualElement parent)
        {
            var c = new LineChart(title);
            parent.Add(c);
            parent.Add(c.Legend);
            parent.Add(c.ReadoutLabel);
            historyCharts.Add(c);
            return c;
        }

        static LineChart.Line L(string name, Color c, Func<int, float> v) { return new LineChart.Line { Name = name, Color = c, Value = v }; }

        /// <summary>Redraw the History tab's charts when the recorder has new samples or the selection changed.</summary>
        void RefreshHistory(bool force)
        {
            var w = app.World;
            var h = app.History;
            string key = (w != null ? w.GetHashCode() : 0) + ":" + h.Version + ":" + app.SelectedSettlement;
            if (!force && key == historyKey) return;
            historyKey = key;
            int n = h.Count;
            Func<int, int> year = i => h.Years[i];
            historyHeader.text = n == 0 ? "The viewer records a sample each simulated year; run the world to see its history."
                : "Recorded by the viewer since year " + h.StartYear + ": " + n + " samples, " + (h.Stride == 1 ? "one per year" : "now one per " + h.Stride + " years")
                  + ". Point at a chart to read it.";
            worldPopChart.SetLines(n, year, new[] { L("people", PopColor, i => h.Population[i]) });
            settlementsChart.SetLines(n, year, new[] { L("settlements", SettlementsColor, i => h.Settlements[i]), L("temples", TemplesColor, i => h.Temples[i]) });
            eventsChart.SetLines(n, year, new[]
            {
                L("famines", MapView.FamineColor, i => h.PerYear(h.Famines, i)),
                L("riots", MapView.RiotColor, i => h.PerYear(h.Riots, i)),
                L("raids", new Color(0.7f, 0.55f, 0.95f), i => h.PerYear(h.Raids, i)),
            });
            var ideaLines = new List<LineChart.Line>();
            if (w != null)
                foreach (int id in h.TopTrackedIdeas(HistoryIdeas))
                {
                    var series = h.IdeaHolders[id];
                    ideaLines.Add(L(w.IdeaById(id).Name, MapView.FaithColor(id), i => series[i]));
                }
            ideasChart.SetLines(n, year, ideaLines);
            techsChart.SetLines(n, year, new[] { L("techniques", TechLineColor, i => h.MeanTechs[i]) });
            soilChart.SetLines(n, year, new[] { L("soil", SoilLineColor, i => h.MedianSoil[i]) });
            techEventsChart.SetLines(n, year, new[]
            {
                L("inventions", InventionColor, i => h.PerYear(h.Inventions, i)),
                L("lost", LossColor, i => h.PerYear(h.Losses, i)),
            });

            var s = app.SelectedSettlementObject;
            bool show = s != null && h.SettlementPopulation.ContainsKey(s.Id);
            historySettlementBox.EnableInClassList("hidden", !show);
            historySettlementHeader.text = s == null ? "Select a settlement to see its own history."
                : !show ? Names.Settlement(w, s.Id) + ": no samples yet." : Names.Settlement(w, s.Id) + " over time";
            if (show)
            {
                var pop = h.SettlementPopulation[s.Id];
                var food = h.SettlementFood[s.Id];
                var faith = h.SettlementFaith[s.Id];
                sPopChart.SetLines(n, year, new[] { L("people", PopColor, i => pop[i]) });
                sFoodChart.SetLines(n, year, new[] { L("stores", FoodColor, i => food[i]) }, " years");
                sFaithChart.SetStrip(n, year,
                    i => float.IsNaN(faith[i]) ? new Color(0, 0, 0, 0) : MapView.FaithColor((int)faith[i]),
                    i => float.IsNaN(faith[i]) ? "not yet founded" : faith[i] > 0 ? w.IdeaById((int)faith[i]).Name : "no majority belief");
                var techs = h.SettlementTechs[s.Id];
                var soil = h.SettlementSoil[s.Id];
                sTechsChart.SetLines(n, year, new[] { L("techniques", TechLineColor, i => techs[i]) });
                sSoilChart.SetLines(n, year, new[] { L("soil", SoilLineColor, i => soil[i]) });
            }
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
            techModeButton.EnableInClassList("selected", mode == MapView.MapMode.Technology);
            soilModeButton.EnableInClassList("selected", mode == MapView.MapMode.Soil);
            RefreshLegend();
        }

        /// <summary>In faith mode, a swatch for each belief holding a majority somewhere (most settlements first).</summary>
        void RefreshLegend()
        {
            var w = app.World;
            var mode = app.Map != null ? app.Map.Mode : MapView.MapMode.State;
            int hl = HighlightedTech;
            legendLabel.text = mode == MapView.MapMode.Faith ? FaithLegend : mode == MapView.MapMode.Technology ? string.Format(Inv, TechLegend, Techs.Count)
                : mode == MapView.MapMode.Soil ? SoilLegend : StateLegend;
            bool box = mode != MapView.MapMode.State || hl >= 0;
            faithLegend.EnableInClassList("hidden", !box);
            faithLegend.Clear();
            legendReligions.Clear();
            legendBeliefs.Clear();
            legendTechLevels.Clear();
            if (w == null) return;
            if (mode == MapView.MapMode.Faith) FaithLegendItems(w);
            else if (mode == MapView.MapMode.Technology) TechLegendItems(w);
            else if (mode == MapView.MapMode.Soil) SoilLegendItems(w);
            if (hl >= 0)
            {
                var row = LegendRow(Cap(Techs.All[hl].Name) + ":");
                int knowers = 0;
                foreach (var s in w.Settlements) if (s.Alive && TechSystem.Knows(s, hl)) knowers++;
                AddMarker(row, "knower", "known (" + knowers + ")");
                int first = MapView.FirstInventor(w, hl);
                AddMarker(row, "first", first > 0 ? "first invented: " + Names.Settlement(w, first) + (w.Settlements[first - 1].Alive ? "" : " (abandoned)") : "not yet invented");
            }
        }

        /// <summary>Technology legend: a swatch per technique count held by some live settlement (0 always shown), with how many.</summary>
        void TechLegendItems(World w)
        {
            var count = new int[Techs.Count + 1];
            foreach (var s in w.Settlements) if (s.Alive) count[TechSystem.KnownCount(s)]++;
            var row = LegendRow(null);
            for (int k = 0; k <= Techs.Count; k++)
            {
                if (count[k] == 0 && k != 0) continue;
                legendTechLevels.Add(k);
                AddLegendItem(MapView.TechColor(k), k + " (" + count[k] + ")", row);
            }
        }

        /// <summary>Soil legend: bands of 0.1 from SoilScaleMin to 1, with how many live settlements fall in each.</summary>
        void SoilLegendItems(World w)
        {
            var row = LegendRow(null);
            foreach (var (lo, hi) in SoilBands())
            {
                int n = 0;
                foreach (var s in w.Settlements) if (s.Alive && s.SoilQuality >= lo && (s.SoilQuality < hi || hi >= 1)) n++;
                AddLegendItem(MapView.SoilColor((lo + hi) / 2), Pct(lo) + "-" + Pct(hi) + " (" + n + ")", row);
            }
        }

        /// <summary>The soil legend's bands: [0.5, 0.6), ..., [0.9, 1.0] (the last includes 1).</summary>
        public static IEnumerable<(double lo, double hi)> SoilBands()
        {
            for (int i = 0; i < 5; i++) yield return (MapView.SoilScaleMin + 0.1 * i, MapView.SoilScaleMin + 0.1 * (i + 1));
        }

        void FaithLegendItems(World w)
        {
            var markers = LegendRow(null);
            AddMarker(markers, "temple", "temple (its faith's colour)");
            AddMarker(markers, "holy", "holy site (star)");
            AddMarker(markers, "rivalry", "rivalry (thicker = stronger)");

            var count = new Dictionary<int, int>();
            foreach (var s in w.Settlements)
                if (s.Alive && s.MajorityBelief > 0) { count.TryGetValue(s.MajorityBelief, out int n); count[s.MajorityBelief] = n + 1; }
            // Religions: every live belief with temples, by temples; plain beliefs: those holding a majority somewhere.
            var religions = new List<Idea>();
            foreach (var idea in w.Ideas) if (IsReligion(idea)) religions.Add(idea);
            religions.Sort((a, b) => a.Temples != b.Temples ? b.Temples.CompareTo(a.Temples) : a.Id.CompareTo(b.Id));
            var plain = new List<int>();
            foreach (var id in count.Keys) if (!IsReligion(w.IdeaById(id))) plain.Add(id);
            plain.Sort((a, b) => count[a] != count[b] ? count[b].CompareTo(count[a]) : a.CompareTo(b));
            if (religions.Count > 0)
            {
                var row = LegendRow("Religions:");
                for (int k = 0; k < religions.Count && k < 8; k++)
                {
                    var r = religions[k];
                    count.TryGetValue(r.Id, out int maj);
                    legendReligions.Add(r.Id);
                    AddLegendItem(MapView.FaithColor(r.Id), r.Name + " (" + r.Temples + (r.Temples == 1 ? " temple" : " temples") + ", majority in " + maj + ")", row);
                }
            }
            if (plain.Count > 0)
            {
                var row = LegendRow("Plain beliefs:");
                for (int k = 0; k < plain.Count && k < 6; k++)
                {
                    legendBeliefs.Add(plain[k]);
                    AddLegendItem(MapView.FaithColor(plain[k]), w.IdeaById(plain[k]).Name + " (majority in " + count[plain[k]] + ")", row);
                }
            }
            if (count.Count == 0) AddLegendItem(MapView.NoFaithColor, "no belief holds a majority anywhere yet", LegendRow(null));
        }

        VisualElement LegendRow(string title)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("faith-legend-row");
            if (title != null)
            {
                var l = new Label(title) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("faith-legend-group");
                row.Add(l);
            }
            faithLegend.Add(row);
            return row;
        }

        static void AddMarker(VisualElement row, string kind, string text)
        {
            var item = new VisualElement { pickingMode = PickingMode.Ignore };
            item.AddToClassList("faith-legend-item");
            var mark = new VisualElement { pickingMode = PickingMode.Ignore };
            mark.AddToClassList("legend-mark");
            mark.AddToClassList(kind);
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("legend-label");
            item.Add(mark);
            item.Add(l);
            row.Add(item);
        }

        void AddLegendItem(Color c, string text, VisualElement parent)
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
            parent.Add(item);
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
                + (MapView.StandingTemple(w, s) != null ? ", temple of " + w.IdeaById(MapView.StandingTemple(w, s).Faith).Name : "")
                + (s.OpenFamine != null ? ", in famine" : "")
                + ", " + TechSystem.KnownCount(s) + (TechSystem.KnownCount(s) == 1 ? " technique" : " techniques") + ", soil " + Pct(s.SoilQuality);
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
