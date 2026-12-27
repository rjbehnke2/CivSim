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
    /// Soil map modes with legends, and technology and soil series in the History tab. Polities (M9): a Polity
    /// section in the settlement panel (polity, government, capital, joining, ruler and house, legitimacy and its
    /// terms, laws, treasury, the tax burden here), a Polities tab (standing and ended polities; a click rings the
    /// members on the map and opens a detail view of members and the polity's chronicle), a Polity map mode with its
    /// legend, and polity series in the History tab. Wars (M10): a War section in the settlement panel (the war, side,
    /// cause, score, battles, front, levy and weariness here, the side's general, tribute, and the battles and
    /// conquests fought here), a Wars tab (going on and ended; a click opens a detail view of sides, strength,
    /// generals and the war's chronicle, and rings both sides on the map), the current war, tribute, truces and
    /// enmities in the polity detail view, a Wars map mode with its legend, and war series in the History tab. Event
    /// rows go through Story.EventText, so event types added later show without changes here. Trade (M11): see
    /// ViewerUITrade.cs (a Trade section, a Trade tab, Trade and Resources map modes and legends, trade history).
    /// Character AI (M12): see ViewerUIMinds.cs (Mind and Relationships in the character panel, a People tab, the People
    /// map mode's legend, character history). Player agency (M13): see ViewerUIPlayer.cs (the Player tab with influence,
    /// storyteller, scenario, lever palette, plan editor, forecast and interventions with their consequence reports;
    /// the "your hand" marking in the chronicle and Why?; player history).
    /// Plain class over a root element, so it also works on a cloned tree with no panel (ViewerCheck).
    /// </summary>
    public sealed partial class ViewerUI
    {
        public const int ChronicleLimit = 300;
        /// <summary>Entries the timeline asks for (TimelineOptions.MaxEntries).</summary>
        public const int TimelineEntries = 60;
        /// <summary>Ideas listed in the Faiths tab.</summary>
        public const int FaithsShown = 20;
        /// <summary>Settlements named on the map (the largest), besides the selected one.</summary>
        public const int MapLabelCount = 22;

        public enum Tab { Chronicle, Timeline, Faiths, Technology, History, Polities, Wars, Trade, People, Player }
        /// <summary>Ended polities listed in the Polities tab (most recently ended first), and chronicle events in the
        /// polity detail view (newest first).</summary>
        public const int EndedPolitiesShown = 15, PolityEventsShown = 15;
        /// <summary>Standing polities given a swatch in the Polity legend.</summary>
        public const int LegendPolityCount = 10;
        /// <summary>Ended wars in the Wars tab (most recently ended first), events in the war detail view (newest first),
        /// battles and conquests in the settlement panel (newest first), and active wars in the Wars legend.</summary>
        public const int EndedWarsShown = 20, WarEventsShown = 20, SettlementBattlesShown = 6, LegendWarCount = 8;
        /// <summary>Inventions the settlement panel lists as likely this year.</summary>
        public const int LikelyInventions = 3;
        /// <summary>Lines in the ideas chart.</summary>
        public const int HistoryIdeas = 5;

        static readonly string[] SeasonNames = { "Spring", "Summer", "Autumn", "Winter" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex EventIdPattern = new Regex(@"#(\d+)", RegexOptions.Compiled);
        const string StateLegend = "green: doing fine, red: famine, yellow: recent riot, small dots: empty sites";
        const string FaithLegend = "colour = majority belief, pale = no majority";
        const string TechLegend = "colour = techniques known (of " + "{0}" + "); towns at each level";
        const string SoilLegend = "colour = soil quality (worn land yields less); towns in each band";
        const string PolityLegend = "colour = realm, pale = independent; squares mark capitals, bright lines join a realm's towns";
        const string WarLegend = "colour = realm, bright when at war and muted at peace; rings mark the sides";

        readonly ViewerApp app;
        readonly VisualElement root, mapArea, mapLabels, faithLegend, notablesList, characterPanel,
            chronicleTab, timelineTab, faithsTab, historyTab, whyPanel, techTab, settlementTechList, techLegendBox, polityTab, polityDetail,
            warTab, warDetail, settlementBattleList;
        readonly Button playButton, stepButton, newWorldButton, closeCharacterButton, stateModeButton, faithModeButton,
            chronicleTabButton, timelineTabButton, faithsTabButton, historyTabButton, whyBackButton, whyCloseButton, highPriestButton,
            techModeButton, soilModeButton, techTabButton, polityModeButton, polityTabButton, polityButton, rulerButton, polityDetailCloseButton,
            warModeButton, warTabButton, warButton, warGeneralButton, warDetailCloseButton;
        readonly SliderInt speedSlider;
        readonly Toggle fastForwardToggle, chronicleFilterToggle;
        readonly TextField seedField;
        readonly Label dateLabel, speedLabel, settlementTitle, settlementNote, settlementStats, settlementIdeas, characterTitle, characterBody,
            chronicleCount, worldStats, legendLabel, hoverLabel, timelineHeader, faithsHeader, whyTitle, settlementTemple, settlementRivals, historyHeader,
            settlementTech, settlementSoil, settlementTechTitle, techHeader, settlementPolity, settlementPolityTitle, polityHeader, polityDetailTitle,
            settlementWar, settlementWarTitle, warHeader, warDetailTitle;
        readonly ListView chronicleList;
        readonly ScrollView timelineScroll, faithsScroll, whyScroll, historyScroll, settlementScroll, techScroll, polityScroll, polityDetailScroll,
            warScroll, warDetailScroll;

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
        string techKey, settlementTechKey, polityKey;
        LineChart politiesChart, polityShareChart, sPolityChart;
        readonly List<int> polityTabIds = new List<int>();
        readonly List<VisualElement> polityTabRows = new List<VisualElement>();
        readonly List<Label> polityTabTexts = new List<Label>();
        readonly List<Label> polityFoundedRows = new List<Label>();
        readonly List<int> polityMemberIds = new List<int>();
        readonly List<Label> polityMemberRows = new List<Label>();
        readonly List<ulong> polityEventIds = new List<ulong>();
        readonly List<Label> polityEventRows = new List<Label>();
        readonly List<int> legendPolities = new List<int>();
        int polityShown, rulerShown = -1, selectedPolity;
        // Wars (M10).
        LineChart warsChart, battleDeathsChart, battlesChart, sWarChart;
        readonly List<int> warTabIds = new List<int>();
        readonly List<VisualElement> warTabRows = new List<VisualElement>();
        readonly List<Label> warTabTexts = new List<Label>();
        readonly List<ulong> settlementBattleIds = new List<ulong>();
        readonly List<Label> settlementBattleRows = new List<Label>();
        readonly List<ulong> warEventIds = new List<ulong>();
        readonly List<Label> warEventRows = new List<Label>();
        readonly List<int> warSideIds = new List<int>();
        readonly List<Label> warSideRows = new List<Label>();
        readonly List<int> warGeneralIds = new List<int>();
        readonly List<Button> warGeneralRows = new List<Button>();
        readonly List<int> legendWars = new List<int>();
        int warShown, warGeneralShown = -1, selectedWar, polityWarShown;
        Label polityWarRow;
        string warKey, warDetailText = "";
        string polityDetailText = "";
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
        public Sprite HolyLegendSprite { get { return faithLegend.Q(className: "holy")?.style.backgroundImage.value.sprite; } }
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

        /// <summary>Settlement panel, Polity section: the polity it links to (0: independent), its button and text, and
        /// the ruler button (-1: none shown).</summary>
        public int PolityShown { get { return polityShown; } }
        public string PolityButtonText { get { return polityButton.text; } }
        public string SettlementPolityText { get { return settlementPolity.text; } }
        public int RulerShown { get { return rulerShown; } }
        public string RulerText { get { return rulerButton.text; } }
        /// <summary>Polities tab: polity ids in display order (standing, then ended), row texts and founding lines.</summary>
        public IReadOnlyList<int> PolityTabIds { get { return polityTabIds; } }
        public IEnumerable<string> PolityTabTexts { get { foreach (var l in polityTabTexts) yield return l.text; } }
        public IEnumerable<string> PolityFoundedTexts { get { foreach (var l in polityFoundedRows) yield return l.text; } }
        public string PolityHeaderText { get { return polityHeader.text; } }
        /// <summary>The polity open in the detail view and ringed on the map (0: none), with its members and events.</summary>
        public int SelectedPolity { get { return selectedPolity; } }
        public bool PolityDetailVisible { get { return !polityDetail.ClassListContains("hidden"); } }
        public string PolityDetailTitle { get { return polityDetailTitle.text; } }
        public string PolityDetailText { get { return polityDetailText; } }
        public IReadOnlyList<int> PolityMemberIds { get { return polityMemberIds; } }
        public IEnumerable<string> PolityMemberTexts { get { foreach (var l in polityMemberRows) yield return l.text; } }
        public IReadOnlyList<ulong> PolityEventIds { get { return polityEventIds; } }
        public IEnumerable<string> PolityEventTexts { get { foreach (var l in polityEventRows) yield return l.text; } }
        /// <summary>Polity legend: the standing polities given a swatch, in order.</summary>
        public IReadOnlyList<int> LegendPolities { get { return legendPolities; } }
        public LineChart PolitiesChart { get { return politiesChart; } }
        public LineChart PolityShareChart { get { return polityShareChart; } }
        public LineChart SettlementPolityChart { get { return sPolityChart; } }

        /// <summary>Settlement panel, War section: the war it links to (0: at peace), its button and text, the side's
        /// general (-1: none shown), and the battles and conquests listed here (event ids and row texts).</summary>
        public int WarShown { get { return warShown; } }
        public string WarButtonText { get { return warButton.text; } }
        public string SettlementWarText { get { return settlementWar.text; } }
        public int WarGeneralShown { get { return warGeneralShown; } }
        public string WarGeneralText { get { return warGeneralButton.text; } }
        public IReadOnlyList<ulong> SettlementBattleIds { get { return settlementBattleIds; } }
        public IEnumerable<string> SettlementBattleTexts { get { foreach (var l in settlementBattleRows) yield return l.text; } }
        /// <summary>Wars tab: war ids in display order (going on, then ended) and their texts; the header.</summary>
        public IReadOnlyList<int> WarTabIds { get { return warTabIds; } }
        public IEnumerable<string> WarTabTexts { get { foreach (var l in warTabTexts) yield return l.text; } }
        public string WarHeaderText { get { return warHeader.text; } }
        /// <summary>The war open in the detail view and ringed on the map (0: none): its sides (polity ids), generals
        /// (character ids) and chronicle (event ids), with their texts.</summary>
        public int SelectedWar { get { return selectedWar; } }
        public bool WarDetailVisible { get { return !warDetail.ClassListContains("hidden"); } }
        public string WarDetailTitle { get { return warDetailTitle.text; } }
        public string WarDetailText { get { return warDetailText; } }
        public IReadOnlyList<int> WarSideIds { get { return warSideIds; } }
        public IEnumerable<string> WarSideTexts { get { foreach (var l in warSideRows) yield return l.text; } }
        public IReadOnlyList<int> WarGeneralIds { get { return warGeneralIds; } }
        public IEnumerable<string> WarGeneralTexts { get { foreach (var b in warGeneralRows) yield return b.text; } }
        public IReadOnlyList<ulong> WarEventIds { get { return warEventIds; } }
        public IEnumerable<string> WarEventTexts { get { foreach (var l in warEventRows) yield return l.text; } }
        /// <summary>Polity detail view: the war it links to (0: none).</summary>
        public int PolityWarShown { get { return polityWarShown; } }
        /// <summary>Wars legend: the active wars given a swatch, in order.</summary>
        public IReadOnlyList<int> LegendWars { get { return legendWars; } }
        public LineChart WarsChart { get { return warsChart; } }
        public LineChart BattleDeathsChart { get { return battleDeathsChart; } }
        public LineChart BattlesChart { get { return battlesChart; } }
        public LineChart SettlementWarChart { get { return sWarChart; } }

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
            polityModeButton = Q<Button>("polityModeButton");
            polityTabButton = Q<Button>("polityTabButton");
            polityButton = Q<Button>("polityButton");
            rulerButton = Q<Button>("rulerButton");
            polityDetailCloseButton = Q<Button>("polityDetailCloseButton");
            warModeButton = Q<Button>("warModeButton");
            warTabButton = Q<Button>("warTabButton");
            warButton = Q<Button>("warButton");
            warGeneralButton = Q<Button>("warGeneralButton");
            warDetailCloseButton = Q<Button>("warDetailCloseButton");
            settlementWar = Q<Label>("settlementWar");
            settlementWarTitle = Q<Label>("settlementWarTitle");
            settlementBattleList = Q<VisualElement>("settlementBattleList");
            warHeader = Q<Label>("warHeader");
            warDetailTitle = Q<Label>("warDetailTitle");
            warTab = Q<VisualElement>("warTab");
            warDetail = Q<VisualElement>("warDetail");
            warScroll = Q<ScrollView>("warScroll");
            warDetailScroll = Q<ScrollView>("warDetailScroll");
            settlementPolity = Q<Label>("settlementPolity");
            settlementPolityTitle = Q<Label>("settlementPolityTitle");
            polityHeader = Q<Label>("polityHeader");
            polityDetailTitle = Q<Label>("polityDetailTitle");
            polityTab = Q<VisualElement>("polityTab");
            polityDetail = Q<VisualElement>("polityDetail");
            polityScroll = Q<ScrollView>("polityScroll");
            polityDetailScroll = Q<ScrollView>("polityDetailScroll");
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
            polityModeButton.clicked += () => SetMapMode(MapView.MapMode.Polity);
            polityTabButton.clicked += () => SelectTab(Tab.Polities);
            polityButton.clicked += ClickPolityButton;
            rulerButton.clicked += ClickRuler;
            polityDetailCloseButton.clicked += ClosePolity;
            warModeButton.clicked += () => SetMapMode(MapView.MapMode.Wars);
            warTabButton.clicked += () => SelectTab(Tab.Wars);
            warButton.clicked += ClickWarButton;
            warGeneralButton.clicked += ClickWarGeneral;
            warDetailCloseButton.clicked += CloseWar;
            chronicleTabButton.clicked += () => SelectTab(Tab.Chronicle);
            timelineTabButton.clicked += () => SelectTab(Tab.Timeline);
            faithsTabButton.clicked += () => SelectTab(Tab.Faiths);
            historyTabButton.clicked += () => SelectTab(Tab.History);
            highPriestButton.clicked += ClickHighPriest;
            InitTrade();
            InitMinds();
            InitPlayer();
            InitSky(); // the night sky layout (ViewerUISky.cs)
            InitSound();
            InitGuide(); // M19: the How to play guide (ViewerUIGuide.cs)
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
                l.EnableInClassList("your-hand", PlayerView && IsYourHand(e));
            };

            mapArea.RegisterCallback<PointerDownEvent>(OnMapPointerDown);
            mapArea.RegisterCallback<PointerMoveEvent>(OnMapPointerMove);
            mapArea.RegisterCallback<PointerLeaveEvent>(_ => hoverLabel.AddToClassList("hidden"));
            mapArea.RegisterCallback<GeometryChangedEvent>(_ => { app.OnMapAreaResized(); RefreshMapLabels(); });
            InitSkin(); // the skin, over all of it (Skins/ViewerUISkin.cs)
        }

        T Q<T>(string name) where T : VisualElement
        {
            var e = root.Q<T>(name);
            if (e == null) throw new InvalidOperationException("Viewer.uxml has no " + typeof(T).Name + " named '" + name + "'");
            return e;
        }

        // ---------- refresh ----------

        /// <summary>Called every frame; panels refresh at most a few times a second unless forced. Hold: not in this frame;
        /// true if they were due, and so want the next.</summary>
        public bool Tick(float dt, bool worldChanged, bool hold = false)
        {
            refreshTimer -= dt;
            dirty |= worldChanged;
            if (!dirty || refreshTimer > 0) return false;
            if (hold) return true;
            dirty = false;
            var took = System.Diagnostics.Stopwatch.StartNew();
            RefreshAll();
            // In an old world a page can take long to fill (the Timeline weighs every event): then it is filled less often,
            // so the panels never take more than about a fifth of the time.
            refreshTimer = Mathf.Max(0.2f, (float)took.Elapsed.TotalSeconds * 4);
            return false;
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
            RefreshSky();
            // A periodic refresh keeps the Mind rows unless the world moved on, so a click in progress is not lost.
            if (shownCharacter >= 0) { mindLazy = true; ShowCharacter(shownCharacter); mindLazy = false; }
            if (panels != null) panels.Refresh();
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
            notablesKey = timelineKey = faithsKey = historyKey = techKey = settlementTechKey = polityKey = warKey = tradeKey = peopleKey = null;
            if (app.Map != null) { app.Map.HighlightTech = -1; app.Map.HighlightPolity = 0; app.Map.HighlightWar = 0; }
            ResetPeopleFilters();
            selectedPolity = 0;
            selectedWar = 0;
            polityDetail.AddToClassList("hidden");
            warDetail.AddToClassList("hidden");
            story = null;
            shownCharacter = -1;
            characterPanel.AddToClassList("hidden");
            CloseWhy();
            chronicleList.ClearSelection();
            seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
            ResetPlayer();
            RefreshAll();
        }

        public void OnSelectionChanged()
        {
            notablesKey = null;
            personFront = false;
            PlayerOnSelection();
            RefreshSettlement();
            RefreshChronicle(false);
            RefreshTab(false);
            RefreshMapLabels();
            RefreshSky();
        }

        void RefreshControls()
        {
            var w = app.World;
            playButton.text = app.Clock.Playing ? "Pause" : "Play";
            speedLabel.text = app.Clock.FastForward ? "As fast as it can" : app.Clock.SeasonsPerSecond.ToString("0", Inv) + (app.Clock.SeasonsPerSecond < 1.5f ? " season a second" : " seasons a second");
            playButton.MarkDirtyRepaint(); // its mark
            if (app.Generating) { dateLabel.text = "Building world " + seedField.value + "..."; return; }
            if (w == null) return;
            dateLabel.text = "Year " + w.Year + ", " + SeasonNames[World.SeasonOfYear(w.Season)];
            int alive = 0;
            foreach (var s in w.Settlements) if (s.Alive) alive++;
            worldStats.text = N(w.Population) + " people in " + alive + (alive == 1 ? " town" : " towns");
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
                RefreshPolitySection(w, null);
                RefreshWarSection(w, null);
                RefreshTradeSection(w, null);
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
            RefreshPolitySection(w, s);
            RefreshWarSection(w, s);
            RefreshTradeSection(w, s);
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
                sb.Append("Founded ").Append(When(t.FoundedSeason)).Append('\n');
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
                SetHighPriest(t.HighPriest, "High priest: " + Names.Character(w, t.HighPriest) + ", " + hp.AgeAt(hp.Alive ? w.Season : hp.EndSeason) + (hp.Alive ? "" : " (" + hp.Status.ToString().ToLowerInvariant() + ")"));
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
        public void ScrollToTemple() { Reveal(settlementScroll, settlementRivals); }

        /// <summary>Scroll the History tab down to the selected settlement's charts.</summary>
        public void ScrollHistoryToSettlement() { Reveal(historyScroll, sFaithChart.ReadoutLabel); }

        /// <summary>Scroll the History tab to the polity charts.</summary>
        public void ScrollHistoryToPolities() { Reveal(historyScroll, polityShareChart.ReadoutLabel); }

        /// <summary>Scroll the settlement panel so the Polity section is in view.</summary>
        public void ScrollToPolity() { Reveal(settlementScroll, rulerButton.ClassListContains("hidden") ? (VisualElement)settlementPolity : rulerButton); }

        /// <summary>Scroll the History tab to the war charts.</summary>
        public void ScrollHistoryToWars() { Reveal(historyScroll, battlesChart.ReadoutLabel); }

        /// <summary>Scroll the settlement panel so the War section is in view.</summary>
        public void ScrollToWar() { Reveal(settlementScroll, settlementBattleList); }

        /// <summary>Scroll the History tab to the technology and soil charts.</summary>
        public void ScrollHistoryToTechnology() { Reveal(historyScroll, techEventsChart.ReadoutLabel); }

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
            foreach (var role in new[] { CharacterRole.Rebel, CharacterRole.Priest, CharacterRole.Prophet, CharacterRole.Ruler, CharacterRole.General, CharacterRole.Merchant, CharacterRole.Governor, CharacterRole.Landowner, CharacterRole.Scholar })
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
            return role == CharacterRole.Priest ? "Priests" : role == CharacterRole.Prophet ? "Prophets" : role == CharacterRole.Ruler ? "Rulers" : role == CharacterRole.General ? "Generals" : role == CharacterRole.Merchant ? "Merchants"
                : role == CharacterRole.Governor ? "Governors" : role == CharacterRole.Landowner ? "Landowners" : role == CharacterRole.Scholar ? "Scholars" : "Rebels";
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
            else if (ch.Role == CharacterRole.General) role = ", general";
            else if (ch.Role == CharacterRole.Merchant) role = ", merchant";
            else if (ch.Role == CharacterRole.Governor) role = ch.Settlement > 0 && w.Settlements[ch.Settlement - 1].Governor == ch.Id ? ", governor" : ", former governor";
            else if (ch.Role == CharacterRole.Landowner) role = ", landowner";
            else if (ch.Role == CharacterRole.Scholar) role = ", scholar";
            else if (ch.Role == CharacterRole.Ruler)
            {
                var s = ch.Settlement > 0 ? w.Settlements[ch.Settlement - 1] : null;
                var pol = PolitySystem.Of(w, s);
                role = pol != null && pol.Ruler == ch.Id ? ", ruler of " + Names.Polity(w, pol.Id) : ", former ruler";
            }
            return Names.CharacterIn(w, ch.Id, ch.Settlement) + ", " + ch.AgeAt(ch.Alive ? w.Season : ch.EndSeason) + role + (ch.Status == CharacterStatus.Imprisoned ? ", imprisoned" : "")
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
            return Techs.All[t].Name + ": " + When(s.TechSince[t]) + ", " + where;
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
        public void ScrollToTechnology() { Reveal(settlementScroll, settlementTechTitle); }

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

        // ---------- polities ----------

        public static string GovernmentName(Government g) { return g == Government.Chiefdom ? "chiefdom" : g == Government.Council ? "council" : "theocracy"; }

        /// <summary>A live settlement's standing polity, or null.</summary>
        public static Polity StandingPolityOf(World w, Settlement s)
        {
            int id = s != null ? HistoryRecorder.PolityOfLive(w, s) : 0;
            return id > 0 ? w.Polities[id - 1] : null;
        }

        /// <summary>"official faith Velarism, conscription, state granary" or "none".</summary>
        public static string LawsText(World w, Polity pol)
        {
            var parts = new List<string>();
            if (pol.OfficialFaith > 0) parts.Add("official faith " + w.IdeaById(pol.OfficialFaith).Name);
            if (pol.Conscription) parts.Add("conscription");
            if (pol.StateGranary) parts.Add("state granary");
            return parts.Count > 0 ? string.Join(", ", parts) : "none";
        }

        /// <summary>A legitimacy term as a signed number: "+0.05", "-0.12".</summary>
        public static string Signed(double v) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0.00", Inv); }

        /// <summary>Where legitimacy is heading: LegitBase plus the four terms, clamped to 0..1 (as Core computes it).</summary>
        public static double LegitimacyTarget(World w, Polity pol)
        {
            double t = w.Params.LegitBase + pol.Performance + pol.FaithTerm + pol.LineageTerm + pol.FairnessTerm;
            return t < 0 ? 0 : t > 1 ? 1 : t;
        }

        /// <summary>"Legitimacy 47%, heading for 52%: performance +0.05, faith +0.03, lineage and time +0.04, fairness -0.05".</summary>
        public static string LegitimacyText(World w, Polity pol)
        {
            return "Legitimacy " + Pct(pol.Legitimacy) + ", heading for " + Pct(LegitimacyTarget(w, pol)) + ": performance " + Signed(pol.Performance)
                + ", faith " + Signed(pol.FaithTerm) + ", lineage and time " + Signed(pol.LineageTerm) + ", fairness " + Signed(pol.FairnessTerm);
        }

        /// <summary>When the current ruler took power: their latest founding, succession or coup event in this polity
        /// (the polity's founding if none is found).</summary>
        public static int RulerSince(StoryIndex x, Polity pol)
        {
            int since = pol.FoundedSeason;
            if (pol.Ruler <= 0) return since;
            foreach (var e in x.OfCharacter(pol.Ruler))
                if (e.Polity == pol.Id && (e.Type == WorldEventType.PolityFounded || e.Type == WorldEventType.Succession || e.Type == WorldEventType.Coup) && e.Season >= since)
                    since = e.Season;
            return since;
        }

        /// <summary>"Ruler Asha of Velmor, 12 years in power; the house of Taren since year 80", or how a rulerless polity is run.</summary>
        public static string RulerLine(StoryIndex x, Polity pol)
        {
            var w = x.World;
            string house = pol.Government == Government.Chiefdom && pol.Dynasty > 0 ? Names.House(w, pol.Dynasty) + " since " + When(pol.DynastySince) : null;
            if (pol.Ended) return "Ended year " + World.YearOf(pol.EndSeason);
            if (pol.Ruler <= 0)
                return (pol.Government == Government.Council ? "Ruled by a council of elders" : "No ruler at present") + (house != null ? "; " + house : "");
            var r = w.CharacterById(pol.Ruler);
            int years = (w.Season - RulerSince(x, pol)) / 4;
            return (pol.Government == Government.Theocracy ? "Led by the high priest " : "Ruler ") + Names.Character(w, pol.Ruler)
                + (r != null && !r.Alive ? " (dead)" : "") + ", " + years + (years == 1 ? " year" : " years") + " in power" + (house != null ? "; " + house : "");
        }

        /// <summary>The settlement panel's Polity section: polity, government, capital, joining, house, legitimacy, laws,
        /// treasury and granary, and the tax burden here.</summary>
        void RefreshPolitySection(World w, Settlement s)
        {
            var pol = StandingPolityOf(w, s);
            polityShown = pol != null ? pol.Id : 0;
            polityButton.EnableInClassList("hidden", pol == null);
            if (s == null) { settlementPolity.text = ""; SetRuler(-1, ""); return; }
            if (pol == null)
            {
                polityButton.text = "";
                settlementPolity.text = s.Alive ? "Independent: part of no polity." : "Abandoned.";
                SetRuler(-1, "");
                return;
            }
            var x = Story;
            polityButton.text = Cap(Names.Polity(w, pol.Id)) + " (" + GovernmentName(pol.Government) + ")";
            settlementPolity.text = PolitySectionText(x, pol, s);
            if (pol.Ruler > 0)
            {
                var r = w.CharacterById(pol.Ruler);
                SetRuler(pol.Ruler, (pol.Government == Government.Theocracy ? "Led by: " : "Ruler: ") + Names.Character(w, pol.Ruler) + ", " + r.AgeAt(r.Alive ? w.Season : r.EndSeason)
                    + (r.Alive ? "" : " (dead)") + (pol.Government == Government.Chiefdom && pol.Dynasty > 0 ? ", of " + Names.House(w, pol.Dynasty) : ""));
            }
            else SetRuler(-1, "");
        }

        /// <summary>The Polity section's text for a member settlement.</summary>
        public static string PolitySectionText(StoryIndex x, Polity pol, Settlement s)
        {
            var w = x.World;
            var sb = new StringBuilder();
            sb.Append("Capital: ").Append(Names.Settlement(w, pol.Capital)).Append(pol.Capital == s.Id ? " (here)" : "").Append('\n');
            sb.Append(pol.Members.Count).Append(pol.Members.Count == 1 ? " member, " : " members, ").Append(N(PolitySystem.Population(w, pol))).Append(" people; founded ")
              .Append(When(pol.FoundedSeason)).Append('\n');
            sb.Append(s.Id == pol.Origin && s.JoinedSeason == pol.FoundedSeason ? "Founding member, " : "Member since ").Append(When(s.JoinedSeason)).Append('\n');
            sb.Append(RulerLine(x, pol)).Append('\n');
            sb.Append(LegitimacyText(w, pol)).Append('\n');
            sb.Append("Laws: ").Append(LawsText(w, pol));
            if (pol.LawSeason > int.MinValue / 4) sb.Append(" (last change year ").Append(World.YearOf(pol.LawSeason)).Append(')');
            sb.Append('\n');
            sb.Append("Treasury ").Append(N((long)Math.Round(pol.Treasury))).Append(" goods, granary ").Append(N((long)Math.Round(pol.Granary))).Append(" food; this year taxes ")
              .Append(N((long)Math.Round(pol.TaxYear))).Append(" goods, relief ").Append(N((long)Math.Round(pol.ReliefYear))).Append(" food\n");
            sb.Append("Tax burden here: ").Append(BurdenText(s.PolityBurden)).Append(" grievance a season")
              .Append(s.Id == pol.Capital ? " (the capital pays half)" : "").Append(pol.Conscription ? ", conscription included" : "");
            return sb.ToString();
        }

        /// <summary>A seasonal grievance burden: "+0.0030".</summary>
        public static string BurdenText(double b) { return "+" + b.ToString("0.0000", Inv); }

        void SetRuler(int id, string text)
        {
            rulerShown = id;
            rulerButton.text = text;
            rulerButton.EnableInClassList("hidden", id <= 0);
        }

        /// <summary>The ruler button: open their biography. The polity button: open the polity in the Polities tab.</summary>
        public void ClickRuler() { if (rulerShown > 0) ShowCharacter(rulerShown); }
        public void ClickPolityButton() { if (polityShown > 0) OpenPolity(polityShown); }

        /// <summary>Show a polity in the Polities tab's detail view and ring its members on the map.</summary>
        public void OpenPolity(int id)
        {
            SelectTab(Tab.Polities);
            SelectPolity(id);
        }

        /// <summary>Ring a polity's members and open its detail view (0 closes both).</summary>
        public void SelectPolity(int id)
        {
            var w = app.World;
            selectedPolity = w != null && id > 0 && id <= w.Polities.Count ? id : 0;
            if (app.Map != null)
            {
                app.Map.HighlightPolity = selectedPolity;
                if (w != null) app.Map.Refresh(w, app.SelectedSettlement);
            }
            for (int i = 0; i < polityTabRows.Count; i++) polityTabRows[i].EnableInClassList("selected", polityTabIds[i] == selectedPolity);
            RenderPolityDetail();
            RefreshLegend();
        }

        public void ClosePolity() { SelectPolity(0); }

        /// <summary>Click Polities-tab row i (ring and open it; again to close), or its founding line (Why?).</summary>
        public void ClickPolityRow(int i) { ((Action)polityTabRows[i].userData)(); }
        public void ClickPolityFounded(int i) { ((Action)polityFoundedRows[i].userData)(); }
        /// <summary>Click member row i (select the settlement) or event row i (Why?) of the detail view.</summary>
        public void ClickPolityMember(int i) { ((Action)polityMemberRows[i].userData)(); }
        public void ClickPolityEvent(int i) { ((Action)polityEventRows[i].userData)(); }

        /// <summary>Standing polities by members (most first; ties: more people, then lower id).</summary>
        public static List<Polity> StandingPolities(World w)
        {
            var list = new List<Polity>();
            var pop = new Dictionary<int, long>();
            foreach (var p in w.Polities) if (!p.Ended) { list.Add(p); pop[p.Id] = PolitySystem.Population(w, p); }
            list.Sort((a, b) => a.Members.Count != b.Members.Count ? b.Members.Count.CompareTo(a.Members.Count)
                : pop[a.Id] != pop[b.Id] ? pop[b.Id].CompareTo(pop[a.Id]) : a.Id.CompareTo(b.Id));
            return list;
        }

        /// <summary>Ended polities, most recently ended first (ties: higher id), at most max.</summary>
        public static List<Polity> EndedPolities(World w, int max)
        {
            var list = new List<Polity>();
            foreach (var p in w.Polities) if (p.Ended) list.Add(p);
            list.Sort((a, b) => a.EndSeason != b.EndSeason ? b.EndSeason.CompareTo(a.EndSeason) : b.Id.CompareTo(a.Id));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        /// <summary>A Polities-tab entry: name, government, founding; members, people, capital; ruler and house;
        /// legitimacy, treasury, granary and laws.</summary>
        public static string PolityLine(StoryIndex x, Polity pol)
        {
            var w = x.World;
            var sb = new StringBuilder();
            sb.Append(Cap(Names.Polity(w, pol.Id))).Append(" (").Append(GovernmentName(pol.Government)).Append(", ").Append(When(pol.FoundedSeason));
            if (pol.Ended) sb.Append("-").Append(World.YearOf(pol.EndSeason));
            sb.Append(")\n");
            if (pol.Ended) sb.Append("At its peak ").Append(pol.PeakMembers).Append(pol.PeakMembers == 1 ? " member" : " members").Append("; capital ").Append(Names.Settlement(w, pol.Capital)).Append('\n');
            else sb.Append(pol.Members.Count).Append(pol.Members.Count == 1 ? " member, " : " members, ").Append(N(PolitySystem.Population(w, pol))).Append(" people; capital ")
                   .Append(Names.Settlement(w, pol.Capital)).Append(" (peak ").Append(pol.PeakMembers).Append(")\n");
            sb.Append(RulerLine(x, pol)).Append('\n');
            sb.Append("Legitimacy ").Append(Pct(pol.Legitimacy)).Append(", treasury ").Append(N((long)Math.Round(pol.Treasury))).Append(" goods, granary ")
              .Append(N((long)Math.Round(pol.Granary))).Append(" food; laws: ").Append(LawsText(w, pol));
            return sb.ToString();
        }

        /// <summary>"Founded year 34 at Ulby. Why?"</summary>
        public static string FoundedLine(World w, Polity pol)
        {
            return "Founded " + When(pol.FoundedSeason) + " at " + Names.Settlement(w, pol.Origin) + (pol.FoundedEvent != 0 ? ". Why?" : ".");
        }

        /// <summary>The Polities tab: standing polities by size, then recently ended ones. Rebuilt once a year.</summary>
        void RefreshPolityTab(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Year + ":" + w.Polities.Count;
            if (!force && key == polityKey) return;
            polityKey = key;
            polityScroll.Clear();
            polityTabIds.Clear();
            polityTabRows.Clear();
            polityTabTexts.Clear();
            polityFoundedRows.Clear();
            var x = Story;
            var standing = StandingPolities(w);
            int ended = w.Polities.Count - standing.Count;
            polityHeader.text = w.Polities.Count == 0 ? "No polities yet. They form from colonies, strong leaders and unions."
                : standing.Count + " polities standing, " + ended + " ended; " + SharePct(HistoryRecorder.ShareInPolity(w)) + " of settlements belong to one"
                  + (standing.Count > 0 ? ", mean legitimacy " + Pct(HistoryRecorder.MeanPolityLegitimacy(w)) : "")
                  + ". Click a polity to ring its members and see its story; click its founding to ask why.";
            if (standing.Count > 0) AddPolityGroup("Standing (" + standing.Count + ")");
            foreach (var pol in standing) AddPolityRow(x, pol);
            var gone = EndedPolities(w, EndedPolitiesShown);
            if (gone.Count > 0) AddPolityGroup("Ended (" + ended + (ended > gone.Count ? ", latest " + gone.Count + " shown" : "") + ")");
            foreach (var pol in gone) AddPolityRow(x, pol);
            RenderPolityDetail();
        }

        void AddPolityGroup(string text)
        {
            var head = new Label(text);
            head.AddToClassList("faith-group");
            polityScroll.Add(head);
        }

        void AddPolityRow(StoryIndex x, Polity pol)
        {
            var w = x.World;
            int id = pol.Id;
            var row = new VisualElement();
            row.AddToClassList("faith-row");
            row.AddToClassList("polity-row");
            row.EnableInClassList("selected", selectedPolity == id);
            var swatch = new VisualElement();
            swatch.AddToClassList("faith-swatch");
            swatch.style.backgroundColor = pol.Ended ? MapView.IndependentColor : MapView.PolityColor(id);
            row.Add(swatch);
            var text = new Label(PolityLine(x, pol));
            text.AddToClassList("faith-row-text");
            row.Add(text);
            Action open = () => SelectPolity(selectedPolity == id ? 0 : id);
            row.userData = open;
            row.AddManipulator(new Clickable(open));
            polityScroll.Add(row);
            var founded = new Label(FoundedLine(w, pol));
            founded.AddToClassList("tech-first");
            ulong ev = pol.FoundedEvent;
            Action why = () => { if (ev != 0) ShowWhy(ev); };
            founded.userData = why;
            if (ev != 0) { founded.AddToClassList("link"); founded.AddManipulator(new Clickable(why)); }
            polityScroll.Add(founded);
            polityTabIds.Add(id);
            polityTabRows.Add(row);
            polityTabTexts.Add(text);
            polityFoundedRows.Add(founded);
        }

        /// <summary>The chronicle events naming a polity (WorldEvent.Polity), newest first: every type, so ones added
        /// later show too.</summary>
        public static List<WorldEvent> PolityEvents(World w, int polityId, out int total)
        {
            var list = new List<WorldEvent>();
            total = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (e.Polity != polityId) continue;
                total++;
                if (list.Count < PolityEventsShown) list.Add(e);
            }
            return list;
        }

        /// <summary>The detail view: summary and legitimacy, members (click to select), and the polity's chronicle (click: Why?).</summary>
        void RenderPolityDetail()
        {
            var w = app.World;
            polityDetailScroll.Clear();
            polityMemberIds.Clear();
            polityMemberRows.Clear();
            polityEventIds.Clear();
            polityEventRows.Clear();
            polityWarShown = 0;
            if (w == null || selectedPolity <= 0 || selectedPolity > w.Polities.Count)
            {
                polityDetailText = "";
                polityDetailTitle.text = "";
                polityDetail.AddToClassList("hidden");
                return;
            }
            var x = Story;
            var pol = w.Polities[selectedPolity - 1];
            polityDetailTitle.text = Cap(Names.Polity(w, pol.Id));
            string relations = PolityWarText(w, pol);
            polityDetailText = PolityLine(x, pol) + (pol.Ended ? "" : "\n" + LegitimacyText(w, pol)) + (relations.Length > 0 ? "\n" + relations : "");
            var summary = new Label(polityDetailText);
            summary.AddToClassList("why-line");
            polityDetailScroll.Add(summary);
            var current = pol.Ended ? null : WarSystem.Of(w, pol);
            polityWarShown = current != null ? current.Id : 0;
            polityWarRow = null;
            if (current != null)
            {
                int wid = current.Id;
                polityWarRow = new Label("Open " + Names.War(w, wid));
                polityWarRow.AddToClassList("tech-row");
                polityWarRow.AddToClassList("link");
                polityWarRow.AddManipulator(new Clickable(() => OpenWar(wid)));
                polityDetailScroll.Add(polityWarRow);
            }
            if (pol.Members.Count > 0)
            {
                var head = new Label("Members (" + pol.Members.Count + ")");
                head.AddToClassList("polity-sub");
                polityDetailScroll.Add(head);
            }
            foreach (int m in pol.Members)
            {
                var s = w.Settlements[m - 1];
                int sid = m;
                var row = new Label(Names.Settlement(w, m) + (m == pol.Capital ? " (capital)" : "") + ": " + N(s.Population) + " people, joined " + When(s.JoinedSeason));
                row.AddToClassList("tech-row");
                row.AddToClassList("link");
                Action select = () => app.Select(sid);
                row.userData = select;
                row.AddManipulator(new Clickable(select));
                polityDetailScroll.Add(row);
                polityMemberIds.Add(m);
                polityMemberRows.Add(row);
            }
            var events = PolityEvents(w, pol.Id, out int total);
            var eh = new Label("Its chronicle (" + total + (total > events.Count ? " events, newest " + events.Count + " shown" : total == 1 ? " event" : " events") + ")");
            eh.AddToClassList("polity-sub");
            polityDetailScroll.Add(eh);
            foreach (var e in events)
            {
                ulong id = e.Id;
                var row = new Label("Y" + World.YearOf(e.Season) + "  " + EventText.Sentence(x, e, -1));
                row.AddToClassList("story-row");
                row.AddToClassList("link");
                Action open = () => ShowWhy(id);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                polityDetailScroll.Add(row);
                polityEventIds.Add(id);
                polityEventRows.Add(row);
            }
            polityDetail.RemoveFromClassList("hidden");
        }

        /// <summary>Polity legend: capital and realm markers, the largest standing polities, and the independents.</summary>
        void PolityLegendItems(World w)
        {
            var markers = LegendRow(null);
            AddMarker(markers, "capital", "capital (square)");
            AddMarker(markers, "realm", "link within a realm");
            var standing = StandingPolities(w);
            if (standing.Count > 0)
            {
                var row = LegendRow("Realms:");
                for (int k = 0; k < standing.Count && k < LegendPolityCount; k++)
                {
                    var pol = standing[k];
                    legendPolities.Add(pol.Id);
                    AddLegendItem(MapView.PolityColor(pol.Id), PolityLegendText(w, pol), row);
                }
                if (standing.Count > LegendPolityCount) AddLegendItem(new Color(0, 0, 0, 0), "and " + (standing.Count - LegendPolityCount) + " more", row);
            }
            int independent = 0;
            foreach (var s in w.Settlements) if (s.Alive && HistoryRecorder.PolityOfLive(w, s) == 0) independent++;
            AddLegendItem(MapView.IndependentColor, "independent (" + independent + ")", LegendRow(null));
        }

        /// <summary>"The kingdom of Ulby (chiefdom, 5 towns)".</summary>
        public static string PolityLegendText(World w, Polity pol)
        {
            return Cap(Names.Polity(w, pol.Id)) + " (" + GovernmentName(pol.Government) + ", " + pol.Members.Count + (pol.Members.Count == 1 ? " town)" : " towns)");
        }

        // ---------- wars ----------

        /// <summary>"+0.32 (favours the attackers)", "-0.10 (favours the defenders)", "+0.00 (even)".</summary>
        public static string ScoreText(double score)
        {
            return Signed(score) + (score > 0 ? " (favours the attackers)" : score < 0 ? " (favours the defenders)" : " (even)");
        }

        /// <summary>Live members of a polity (0 for an ended one).</summary>
        public static int LiveMembers(World w, int polityId)
        {
            if (polityId <= 0 || polityId > w.Polities.Count) return 0;
            int n = 0;
            foreach (int id in w.Polities[polityId - 1].Members) if (w.Settlements[id - 1].Alive) n++;
            return n;
        }

        /// <summary>The settlement panel's War section: the war its polity is in, or peace with tribute and truces.</summary>
        void RefreshWarSection(World w, Settlement s)
        {
            var pol = s != null ? StandingPolityOf(w, s) : null;
            var war = pol != null ? WarSystem.Of(w, pol) : null;
            warShown = war != null ? war.Id : 0;
            warButton.EnableInClassList("hidden", war == null);
            warButton.text = war != null ? Cap(Names.War(w, war.Id)) : "";
            if (w == null || s == null) { settlementWar.text = ""; SetWarGeneral(-1, ""); SetBattleRows(w, null); return; }
            settlementWar.text = war != null ? WarSectionText(w, war, pol, s) : PeaceText(w, pol, s);
            int g = war == null ? -1 : pol.Id == war.Attacker ? war.AttackerGeneral : war.DefenderGeneral;
            if (g > 0 && g <= w.Characters.Count)
            {
                var ch = w.CharacterById(g);
                SetWarGeneral(g, "Its general: " + Names.Character(w, g) + ", " + ch.AgeAt(ch.Alive ? w.Season : ch.EndSeason) + (ch.Alive ? "" : " (" + ch.Status.ToString().ToLowerInvariant() + ")")
                    + ", standing " + F2(ch.Standing));
            }
            else SetWarGeneral(-1, "");
            SetBattleRows(w, s);
        }

        /// <summary>The War section's text for a settlement whose polity is at war.</summary>
        public static string WarSectionText(World w, War war, Polity pol, Settlement s)
        {
            bool att = war.Attacker == pol.Id;
            var sb = new StringBuilder();
            sb.Append("Side: ").Append(att ? "attacker" : "defender").Append(", against ").Append(Names.Polity(w, att ? war.Defender : war.Attacker)).Append('\n');
            sb.Append("Cause: ").Append(war.Cause).Append("; began year ").Append(World.YearOf(war.StartSeason)).Append('\n');
            sb.Append("Score ").Append(ScoreText(war.Score)).Append('\n');
            sb.Append("Battles ").Append(war.Battles).Append(", conquests ").Append(war.Conquests).Append("; dead: attackers ").Append(N(war.AttackerDeaths))
              .Append(", defenders ").Append(N(war.DefenderDeaths)).Append('\n');
            sb.Append("Front: ").Append(war.Front == s.Id ? "here (under attack)" : war.Front > 0 ? Names.Settlement(w, war.Front) : "none yet").Append('\n');
            sb.Append("Levy this season: ").Append(s.Levy > 0 ? SharePct(s.Levy) + " of farmers called up" : "none").Append('\n');
            sb.Append("War weariness here: ").Append(BurdenText(s.WarBurden)).Append(" grievance a season");
            foreach (var line in TributeLines(w, pol)) sb.Append('\n').Append(line);
            return sb.ToString();
        }

        /// <summary>The War section at peace: tribute paid or received and truces.</summary>
        public static string PeaceText(World w, Polity pol, Settlement s)
        {
            if (!s.Alive) return "Abandoned.";
            if (pol == null) return "At peace: independent settlements fight no wars.";
            var sb = new StringBuilder("At peace.");
            foreach (var line in TributeLines(w, pol)) sb.Append('\n').Append(line);
            var truces = TruceTexts(w, pol);
            if (truces.Count > 0) sb.Append("\nTruces: ").Append(string.Join(", ", truces));
            return sb.ToString();
        }

        /// <summary>"Pays tribute to X until year Y (N paid last year)" and "Receives tribute from Z until year Y".</summary>
        public static List<string> TributeLines(World w, Polity pol)
        {
            var lines = new List<string>();
            if (pol == null) return lines;
            if (MapView.TributeActive(w, pol))
                lines.Add("Pays tribute to " + Names.Polity(w, pol.TributeTo) + " until year " + World.YearOf(pol.TributeUntil) + " (" + N((long)Math.Round(pol.TributePaidYear)) + " paid last year)");
            foreach (var q in w.Polities)
                if (q != pol && q.TributeTo == pol.Id && MapView.TributeActive(w, q))
                    lines.Add("Receives tribute from " + Names.Polity(w, q.Id) + " until year " + World.YearOf(q.TributeUntil));
            return lines;
        }

        /// <summary>Truces with a polity still in force (World.Truces), by polity id: "the Ulby league until year 140".</summary>
        public static List<string> TruceTexts(World w, Polity pol)
        {
            var list = new List<(int other, int until)>();
            foreach (var kv in w.Truces)
            {
                int lo = (int)(kv.Key / 1_000_000), hi = (int)(kv.Key % 1_000_000);
                if ((lo != pol.Id && hi != pol.Id) || w.Season >= kv.Value) continue;
                list.Add((lo == pol.Id ? hi : lo, kv.Value));
            }
            list.Sort((a, b) => a.other.CompareTo(b.other));
            return list.Select(t => Names.Polity(w, t.other) + " until year " + World.YearOf(t.until)).ToList();
        }

        /// <summary>Enmity a polity holds (from it) or is held in (towards it), strongest first (ties: lower id).</summary>
        public static List<(int other, double v)> Enmities(World w, int polityId, bool held)
        {
            var list = new List<(int, double)>();
            foreach (var key in w.Enmity.Keys)
            {
                int from = (int)(key / 1_000_000), to = (int)(key % 1_000_000);
                if (held && from == polityId) list.Add((to, WarSystem.Enmity(w, from, to)));
                else if (!held && to == polityId) list.Add((from, WarSystem.Enmity(w, from, to)));
            }
            list.Sort((a, b) => a.Item2 != b.Item2 ? b.Item2.CompareTo(a.Item2) : a.Item1.CompareTo(b.Item1));
            return list;
        }

        /// <summary>The polity detail view's war lines: current war or peace, truces, tribute and enmities.</summary>
        public static string PolityWarText(World w, Polity pol)
        {
            if (pol.Ended) return "";
            var sb = new StringBuilder();
            var war = WarSystem.Of(w, pol);
            if (war != null) sb.Append("At war: ").Append(Names.War(w, war.Id)).Append(", as the ").Append(war.Attacker == pol.Id ? "attacker" : "defender")
                .Append(" since year ").Append(World.YearOf(war.StartSeason)).Append("; score ").Append(ScoreText(war.Score));
            else sb.Append("At peace");
            var truces = TruceTexts(w, pol);
            if (truces.Count > 0) sb.Append("\nTruces: ").Append(string.Join(", ", truces));
            foreach (var line in TributeLines(w, pol)) sb.Append('\n').Append(line);
            var holds = Enmities(w, pol.Id, true);
            var held = Enmities(w, pol.Id, false);
            if (holds.Count == 0 && held.Count == 0) sb.Append("\nNo enmities.");
            if (holds.Count > 0) sb.Append("\nEnmity it holds: ").Append(string.Join(", ", holds.Select(e => Names.Polity(w, e.other) + " " + F2(e.v))));
            if (held.Count > 0) sb.Append("\nEnmity held against it: ").Append(string.Join(", ", held.Select(e => Names.Polity(w, e.other) + " " + F2(e.v))));
            return sb.ToString();
        }

        void SetWarGeneral(int id, string text)
        {
            warGeneralShown = id;
            warGeneralButton.text = text;
            warGeneralButton.EnableInClassList("hidden", id <= 0);
        }

        /// <summary>The settlement panel's war button (open the war in the Wars tab) and general button (biography).</summary>
        public void ClickWarButton() { if (warShown > 0) OpenWar(warShown); }
        public void ClickWarGeneral() { if (warGeneralShown > 0) ShowCharacter(warGeneralShown); }
        /// <summary>The polity detail view's war row: open the war.</summary>
        public void ClickPolityWar() { if (polityWarShown > 0) OpenWar(polityWarShown); }

        /// <summary>Battles and conquests at a settlement (WorldEvent.Settlement), newest first, at most max; total counts all.</summary>
        public static List<WorldEvent> SettlementBattles(World w, int settlementId, int max, out int total)
        {
            var list = new List<WorldEvent>();
            total = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (e.Settlement != settlementId || (e.Type != WorldEventType.Battle && e.Type != WorldEventType.Conquest)) continue;
                total++;
                if (list.Count < max) list.Add(e);
            }
            return list;
        }

        void SetBattleRows(World w, Settlement s)
        {
            settlementBattleList.Clear();
            settlementBattleIds.Clear();
            settlementBattleRows.Clear();
            if (w == null || s == null) return;
            var x = Story;
            var events = SettlementBattles(w, s.Id, SettlementBattlesShown, out int total);
            var head = new Label(total == 0 ? "No battles fought here." : "Battles and conquests here (" + total + (total > events.Count ? ", newest " + events.Count + " shown" : "") + "):");
            head.AddToClassList("tech-domain");
            settlementBattleList.Add(head);
            foreach (var e in events)
            {
                ulong id = e.Id;
                var row = new Label("Y" + World.YearOf(e.Season) + "  " + EventText.Sentence(x, e, s.Id));
                row.AddToClassList("tech-row");
                row.AddToClassList("link");
                Action open = () => ShowWhy(id);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                settlementBattleList.Add(row);
                settlementBattleIds.Add(id);
                settlementBattleRows.Add(row);
            }
        }

        /// <summary>Click battle row i of the settlement panel (Why?).</summary>
        public void ClickSettlementBattle(int i) { ((Action)settlementBattleRows[i].userData)(); }

        /// <summary>Wars going on, newest first (ties: higher id).</summary>
        public static List<War> ActiveWars(World w)
        {
            var list = new List<War>();
            foreach (var war in w.Wars) if (!war.Ended) list.Add(war);
            list.Sort((a, b) => a.StartSeason != b.StartSeason ? b.StartSeason.CompareTo(a.StartSeason) : b.Id.CompareTo(a.Id));
            return list;
        }

        /// <summary>Ended wars, most recently ended first (ties: higher id), at most max.</summary>
        public static List<War> EndedWars(World w, int max)
        {
            var list = new List<War>();
            foreach (var war in w.Wars) if (war.Ended) list.Add(war);
            list.Sort((a, b) => a.EndSeason != b.EndSeason ? b.EndSeason.CompareTo(a.EndSeason) : b.Id.CompareTo(a.Id));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        /// <summary>A Wars-tab entry: name; cause and years; battles, conquests and deaths each side; outcome and winner
        /// (or the score and front of a war going on).</summary>
        public static string WarLine(World w, War war)
        {
            var sb = new StringBuilder();
            sb.Append(Cap(Names.War(w, war.Id))).Append('\n');
            sb.Append("Cause: ").Append(war.Cause).Append(", ").Append(war.Ended ? "years " + World.YearOf(war.StartSeason) + "-" + World.YearOf(war.EndSeason) : "since year " + World.YearOf(war.StartSeason)).Append('\n');
            sb.Append("Battles ").Append(war.Battles).Append(", conquests ").Append(war.Conquests).Append("; dead: attackers ").Append(N(war.AttackerDeaths))
              .Append(", defenders ").Append(N(war.DefenderDeaths)).Append('\n');
            if (war.Ended) sb.Append("Outcome: ").Append(war.Outcome).Append(war.Winner > 0 ? ", won by " + Names.Polity(w, war.Winner) : ", no winner");
            else sb.Append("Going on: score ").Append(ScoreText(war.Score)).Append(", front ").Append(war.Front > 0 ? Names.Settlement(w, war.Front) : "none yet");
            return sb.ToString();
        }

        /// <summary>The Wars tab: wars going on, then recently ended ones. Rebuilt each season.</summary>
        void RefreshWarTab(bool force)
        {
            var w = app.World;
            if (w == null) return;
            string key = w.GetHashCode() + ":" + w.Season + ":" + w.Wars.Count;
            if (!force && key == warKey) return;
            warKey = key;
            warScroll.Clear();
            warTabIds.Clear();
            warTabRows.Clear();
            warTabTexts.Clear();
            var active = ActiveWars(w);
            int ended = w.Wars.Count - active.Count, battles = 0, conquests = 0;
            long dead = 0;
            foreach (var war in w.Wars) { battles += war.Battles; conquests += war.Conquests; dead += war.AttackerDeaths + war.DefenderDeaths; }
            warHeader.text = w.Wars.Count == 0 ? "No wars yet. Polities go to war over ambition, hunger, faith and revenge."
                : active.Count + (active.Count == 1 ? " war" : " wars") + " going on, " + ended + " ended; " + N(battles) + " battles, " + N(conquests) + " settlements conquered, "
                  + N(dead) + " killed in battle. Click a war to see its sides and story and ring them on the map.";
            if (active.Count > 0) AddWarGroup("Going on (" + active.Count + ")");
            foreach (var war in active) AddWarRow(w, war);
            var gone = EndedWars(w, EndedWarsShown);
            if (gone.Count > 0) AddWarGroup("Ended (" + ended + (ended > gone.Count ? ", latest " + gone.Count + " shown" : "") + ")");
            foreach (var war in gone) AddWarRow(w, war);
            RenderWarDetail();
        }

        void AddWarGroup(string text)
        {
            var head = new Label(text);
            head.AddToClassList("faith-group");
            warScroll.Add(head);
        }

        void AddWarRow(World w, War war)
        {
            int id = war.Id;
            var row = new VisualElement();
            row.AddToClassList("faith-row");
            row.AddToClassList("polity-row");
            row.EnableInClassList("selected", selectedWar == id);
            var swatch = new VisualElement();
            swatch.AddToClassList("faith-swatch");
            swatch.style.backgroundColor = war.Ended ? MapView.IndependentColor : MapView.AttackerColor;
            row.Add(swatch);
            var text = new Label(WarLine(w, war));
            text.AddToClassList("faith-row-text");
            row.Add(text);
            Action open = () => SelectWar(selectedWar == id ? 0 : id);
            row.userData = open;
            row.AddManipulator(new Clickable(open));
            warScroll.Add(row);
            warTabIds.Add(id);
            warTabRows.Add(row);
            warTabTexts.Add(text);
        }

        /// <summary>Click Wars-tab row i (ring both sides and open it; again to close).</summary>
        public void ClickWarRow(int i) { ((Action)warTabRows[i].userData)(); }
        /// <summary>Click side row i (open the polity), general i (biography) or event row i (Why?) of the war detail view.</summary>
        public void ClickWarSide(int i) { ((Action)warSideRows[i].userData)(); }
        public void ClickWarGeneralRow(int i) { ((Action)warGeneralRows[i].userData)(); }
        public void ClickWarEvent(int i) { ((Action)warEventRows[i].userData)(); }

        /// <summary>Show a war in the Wars tab's detail view and ring its sides on the map.</summary>
        public void OpenWar(int id)
        {
            SelectTab(Tab.Wars);
            SelectWar(id);
        }

        /// <summary>Ring a war's sides and open its detail view (0 closes both).</summary>
        public void SelectWar(int id)
        {
            var w = app.World;
            selectedWar = w != null && id > 0 && id <= w.Wars.Count ? id : 0;
            if (app.Map != null)
            {
                app.Map.HighlightWar = selectedWar;
                if (w != null) app.Map.Refresh(w, app.SelectedSettlement);
            }
            for (int i = 0; i < warTabRows.Count; i++) warTabRows[i].EnableInClassList("selected", warTabIds[i] == selectedWar);
            RenderWarDetail();
            RefreshLegend();
        }

        public void CloseWar() { SelectWar(0); }

        /// <summary>The events of a war (WorldEvent.War), newest first, at most max; total counts all. Only the span of
        /// the chronicle from the declaration on is read.</summary>
        public static List<WorldEvent> WarEvents(World w, War war, int max, out int total)
        {
            var list = new List<WorldEvent>();
            total = 0;
            for (int i = w.Chronicle.Count - 1; i >= 0; i--)
            {
                var e = w.Chronicle[i];
                if (e.Id < war.StartEvent) break;
                if (e.War != war.Id) continue;
                total++;
                if (list.Count < max) list.Add(e);
            }
            return list;
        }

        /// <summary>"Attacker: The chiefdom of Ulby, 5 members, strength 320 now" (or when it fell), and the winner.</summary>
        public static string WarSideLine(World w, War war, bool attacker)
        {
            int id = attacker ? war.Attacker : war.Defender;
            var pol = w.Polities[id - 1];
            return (attacker ? "Attacker: " : "Defender: ") + Cap(Names.Polity(w, id))
                + (pol.Ended ? ", fell year " + World.YearOf(pol.EndSeason) : ", " + LiveMembers(w, id) + (LiveMembers(w, id) == 1 ? " member" : " members") + ", strength " + N((long)Math.Round(WarSystem.Strength(w, pol))) + " now")
                + (war.Ended && war.Winner == id ? "; the winner" : "");
        }

        /// <summary>The war detail view: summary, sides with strength (click: polity), generals (click: biography) and
        /// the war's chronicle (click: Why?).</summary>
        void RenderWarDetail()
        {
            var w = app.World;
            warDetailScroll.Clear();
            warSideIds.Clear(); warSideRows.Clear();
            warGeneralIds.Clear(); warGeneralRows.Clear();
            warEventIds.Clear(); warEventRows.Clear();
            if (w == null || selectedWar <= 0 || selectedWar > w.Wars.Count)
            {
                warDetailText = "";
                warDetailTitle.text = "";
                warDetail.AddToClassList("hidden");
                return;
            }
            var x = Story;
            var war = w.Wars[selectedWar - 1];
            warDetailTitle.text = Cap(Names.War(w, war.Id));
            warDetailText = WarLine(w, war);
            var summary = new Label(warDetailText);
            summary.AddToClassList("why-line");
            warDetailScroll.Add(summary);

            var sh = new Label("Sides");
            sh.AddToClassList("polity-sub");
            warDetailScroll.Add(sh);
            foreach (bool attacker in new[] { true, false })
            {
                int pid = attacker ? war.Attacker : war.Defender;
                var row = new Label(WarSideLine(w, war, attacker));
                row.AddToClassList("tech-row");
                row.AddToClassList("link");
                row.AddToClassList(attacker ? "attacker" : "defender");
                Action open = () => OpenPolity(pid);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                warDetailScroll.Add(row);
                warSideIds.Add(pid);
                warSideRows.Add(row);
            }

            var gh = new Label("Generals");
            gh.AddToClassList("polity-sub");
            warDetailScroll.Add(gh);
            foreach (bool attacker in new[] { true, false })
            {
                int g = attacker ? war.AttackerGeneral : war.DefenderGeneral;
                if (g <= 0 || g > w.Characters.Count) continue;
                var ch = w.CharacterById(g);
                int gid = g;
                Action open = () => ShowCharacter(gid);
                var b = new Button(open)
                {
                    text = (attacker ? "Attackers: " : "Defenders: ") + Names.Character(w, g) + ", " + ch.AgeAt(ch.Alive ? w.Season : ch.EndSeason) + (ch.Alive ? "" : " (" + ch.Status.ToString().ToLowerInvariant() + ")")
                        + ", standing " + F2(ch.Standing)
                };
                b.userData = open;
                b.AddToClassList("notable-button");
                warDetailScroll.Add(b);
                warGeneralIds.Add(g);
                warGeneralRows.Add(b);
            }
            if (warGeneralIds.Count == 0) warDetailScroll.Add(new Label("No general leads either side yet.") { name = "noGenerals" });

            var events = WarEvents(w, war, WarEventsShown, out int total);
            var eh = new Label("Its chronicle (" + total + (total > events.Count ? " events, newest " + events.Count + " shown" : total == 1 ? " event" : " events") + ")");
            eh.AddToClassList("polity-sub");
            warDetailScroll.Add(eh);
            foreach (var e in events)
            {
                ulong id = e.Id;
                var row = new Label("Y" + World.YearOf(e.Season) + " " + SeasonNames[World.SeasonOfYear(e.Season)] + "  " + EventText.Sentence(x, e, -1));
                row.AddToClassList("story-row");
                row.AddToClassList("link");
                Action open = () => ShowWhy(id);
                row.userData = open;
                row.AddManipulator(new Clickable(open));
                warDetailScroll.Add(row);
                warEventIds.Add(id);
                warEventRows.Add(row);
            }
            warDetail.RemoveFromClassList("hidden");
        }

        /// <summary>Wars legend: markers, then the wars going on.</summary>
        void WarLegendItems(World w)
        {
            int conquered = MapView.RecentlyConquered(w).Count, tribute = 0;
            foreach (var pol in w.Polities) if (MapView.TributeActive(w, pol)) tribute++;
            var markers = LegendRow(null);
            AddMarker(markers, "attacker", "attacking side");
            AddMarker(markers, "defender", "defending side");
            AddMarker(markers, "front", "front (cross; line from the attackers)");
            AddMarker(markers, "conquered", "conquered in the last " + MapView.RecentConquestYears + " years (" + conquered + ")");
            AddMarker(markers, "tribute", "tribute, payer to receiver (" + tribute + ")");
            var active = ActiveWars(w);
            var row = LegendRow("Wars:");
            for (int k = 0; k < active.Count && k < LegendWarCount; k++)
            {
                legendWars.Add(active[k].Id);
                AddLegendItem(MapView.PolityColor(active[k].Attacker), WarLegendText(w, active[k]), row);
            }
            if (active.Count > LegendWarCount) AddLegendItem(new Color(0, 0, 0, 0), "and " + (active.Count - LegendWarCount) + " more", row);
            if (active.Count == 0) AddLegendItem(new Color(0, 0, 0, 0), "no wars going on", row);
        }

        /// <summary>"The war of A against B (since year 59, 3 battles, score +0.21)".</summary>
        public static string WarLegendText(World w, War war)
        {
            return Cap(Names.War(w, war.Id)) + " (since year " + World.YearOf(war.StartSeason) + ", " + war.Battles + (war.Battles == 1 ? " battle" : " battles")
                + ", score " + Signed(war.Score) + ")";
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
                + ". Click an event to ask why; coloured rows also open the person.";
            chronicleList.ClearSelection();
            chronicleList.RefreshItems();
        }

        /// <summary>A chronicle row: "Y112 Spring  The Red Jackals raided Velmor: 181 dead."</summary>
        public string ChronicleLine(WorldEvent e)
        {
            var x = Story;
            if (x == null) return "";
            int context = chronicleFilterFor > 0 ? chronicleFilterFor : -1;
            return "Y" + World.YearOf(e.Season) + " " + SeasonNames[World.SeasonOfYear(e.Season)] + "  "
                + (PlayerView ? PlayerChronicleText(x, e, context) : EventText.Sentence(x, e, context));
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
            OpenBook();
            chronicleTab.EnableInClassList("hidden", t != Tab.Chronicle);
            timelineTab.EnableInClassList("hidden", t != Tab.Timeline);
            faithsTab.EnableInClassList("hidden", t != Tab.Faiths);
            historyTab.EnableInClassList("hidden", t != Tab.History);
            techTab.EnableInClassList("hidden", t != Tab.Technology);
            polityTab.EnableInClassList("hidden", t != Tab.Polities);
            warTab.EnableInClassList("hidden", t != Tab.Wars);
            tradeTab.EnableInClassList("hidden", t != Tab.Trade);
            tradeTabButton.EnableInClassList("selected", t == Tab.Trade);
            peopleTab.EnableInClassList("hidden", t != Tab.People);
            peopleTabButton.EnableInClassList("selected", t == Tab.People);
            chronicleFilterToggle.EnableInClassList("hidden", t == Tab.People); // it has a town filter of its own
            playerTab.EnableInClassList("hidden", t != Tab.Player);
            playerTabButton.EnableInClassList("selected", t == Tab.Player);
            warTabButton.EnableInClassList("selected", t == Tab.Wars);
            polityTabButton.EnableInClassList("selected", t == Tab.Polities);
            techTabButton.EnableInClassList("selected", t == Tab.Technology);
            historyTabButton.EnableInClassList("selected", t == Tab.History);
            chronicleTabButton.EnableInClassList("selected", t == Tab.Chronicle);
            timelineTabButton.EnableInClassList("selected", t == Tab.Timeline);
            faithsTabButton.EnableInClassList("selected", t == Tab.Faiths);
            RefreshTab(false);
            ShowReachOnMap();
        }

        void RefreshTab(bool force)
        {
            if (tab == Tab.Timeline) RefreshTimeline(force);
            else if (tab == Tab.Faiths) RefreshFaiths(force);
            else if (tab == Tab.History) RefreshHistory(force);
            else if (tab == Tab.Technology) RefreshTechTab(force);
            else if (tab == Tab.Polities) RefreshPolityTab(force);
            else if (tab == Tab.Wars) RefreshWarTab(force);
            else if (tab == Tab.Trade) RefreshTradeTab(force);
            else if (tab == Tab.People) RefreshPeopleTab(force);
            else if (tab == Tab.Player) RefreshPlayerTab(force);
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
            return idea.Name + " (" + (IsReligion(idea) ? "religion" : idea.IsBelief ? "belief" : "custom") + ", " + When(idea.FoundedSeason) + ")\n"
                + N(idea.Holders) + " holders; held by 10%+ in " + held + " settlements" + (idea.IsBelief ? ", majority in " + majority : "")
                + " (peak " + idea.PeakSettlements + "); " + origin + " in " + Names.Settlement(w, idea.OriginSettlement) + religion;
        }

        /// <summary>A religion is a live idea with temples (M7).</summary>
        public static bool IsReligion(Idea idea) { return !idea.Extinct && idea.Temples > 0; }

        // ---------- history ----------

        static Color PopColor { get { return Skins.Palette.LinePeople; } }
        static Color SettlementsColor { get { return Skins.Palette.LineTowns; } }
        static Color TemplesColor { get { return Skins.Palette.LineTemples; } }
        static Color FoodColor { get { return Skins.Palette.LineFood; } }
        static Color TechLineColor { get { return Skins.Palette.LineTech; } }
        static Color SoilLineColor { get { return Skins.Palette.LineSoil; } }
        static Color InventionColor { get { return Skins.Palette.LineInvention; } }
        static Color LossColor { get { return Skins.Palette.LineLoss; } }
        static Color PolitiesColor { get { return Skins.Palette.LineRealms; } }
        static Color LegitimacyColor { get { return Skins.Palette.LineLegitimacy; } }
        static Color ConquestLineColor { get { return Skins.Palette.LineConquest; } }
        public static Color StripWarColor { get { return Skins.Palette.StripWar; } }
        public static Color StripConquestColor { get { return Skins.Palette.StripConquest; } }
        public static Color StripPeaceColor { get { return Skins.Palette.StripPeace; } }

        /// <summary>The settlement war strip: red in a year it was conquered, orange while its polity was at war, dim at
        /// peace, nothing before it was founded or once abandoned.</summary>
        public static Color WarStripColor(float war, float conquests, float population)
        {
            if (float.IsNaN(war)) return new Color(0, 0, 0, 0);
            if (conquests > 0) return StripConquestColor;
            if (war > 0) return StripWarColor;
            return population > 0 ? StripPeaceColor : new Color(0, 0, 0, 0);
        }

        /// <summary>The war strip's readout: "conquered (2 times); at war: the war of ...", "at war: ...", "at peace".</summary>
        public static string WarStripText(World w, float war, float conquests, float population)
        {
            if (float.IsNaN(war)) return "not yet founded";
            string at = war > 0 ? "at war: " + Names.War(w, (int)war) : null;
            if (conquests > 0) return "conquered" + (conquests > 1 ? " (" + ((int)conquests).ToString(Inv) + " times)" : "") + (at != null ? "; " + at : "");
            if (at != null) return at;
            return population > 0 ? "at peace" : "abandoned";
        }

        /// <summary>The settlement polity strip's readout: "not yet founded", "abandoned", "independent" or the polity's name.</summary>
        public static string PolityStripText(World w, float polity, float population)
        {
            if (float.IsNaN(polity)) return "not yet founded";
            if (polity <= 0) return population > 0 ? "independent" : "abandoned";
            return Cap(Names.Polity(w, (int)polity));
        }

        void BuildHistoryCharts()
        {
            worldPopChart = AddChart("World population", historyScroll);
            settlementsChart = AddChart("Settlements and standing temples", historyScroll);
            eventsChart = AddChart("Famines, riots and raids begun per year", historyScroll);
            ideasChart = AddChart("Holders of the five most held ideas", historyScroll);
            techsChart = AddChart("Techniques known per settlement (mean)", historyScroll);
            soilChart = AddChart("Soil quality (median settlement)", historyScroll);
            techEventsChart = AddChart("Inventions and techniques lost per year", historyScroll);
            politiesChart = AddChart("Polities standing", historyScroll);
            polityShareChart = AddChart("Settlements in a polity and mean legitimacy (%)", historyScroll);
            warsChart = AddChart("Wars going on", historyScroll);
            battleDeathsChart = AddChart("Battle deaths per year", historyScroll);
            battlesChart = AddChart("Battles and conquests per year", historyScroll);
            BuildTradeCharts(historyScroll);
            BuildMindCharts(historyScroll);
            BuildPlayerCharts(historyScroll);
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
            sPolityChart = AddChart("Polity", historySettlementBox);
            sPolityChart.AddToClassList("strip");
            sWarChart = AddChart("War and conquest", historySettlementBox);
            sWarChart.AddToClassList("strip");
            BuildTradeSettlementCharts(historySettlementBox);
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
                L("raids", Skins.Palette.LineRaids, i => h.PerYear(h.Raids, i)),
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
            politiesChart.SetLines(n, year, new[] { L("polities", PolitiesColor, i => h.PolitiesStanding[i]) });
            polityShareChart.SetLines(n, year, new[]
            {
                L("in a polity", PolitiesColor, i => 100f * h.InPolityShare[i]),
                L("legitimacy", LegitimacyColor, i => 100f * h.MeanLegitimacy[i]),
            }, "%");
            warsChart.SetLines(n, year, new[] { L("wars", MapView.AttackerColor, i => h.WarsActive[i]) });
            battleDeathsChart.SetLines(n, year, new[] { L("dead", MapView.FrontColor, i => h.PerYear(h.BattleDeaths, i)) });
            battlesChart.SetLines(n, year, new[]
            {
                L("battles", MapView.AttackerColor, i => h.PerYear(h.Battles, i)),
                L("conquests", ConquestLineColor, i => h.PerYear(h.Conquests, i)),
            });
            RefreshTradeHistory(h, n, year);
            RefreshMindHistory(h, n, year);
            RefreshPlayerHistory(h, n, year);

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
                var polity = h.SettlementPolity[s.Id];
                sPolityChart.SetStrip(n, year,
                    i => float.IsNaN(polity[i]) || (polity[i] == 0 && pop[i] <= 0) ? new Color(0, 0, 0, 0) : MapView.PolityColor((int)polity[i]),
                    i => PolityStripText(w, polity[i], pop[i]));
                var war = h.SettlementWar[s.Id];
                var taken = h.SettlementConquests[s.Id];
                sWarChart.SetStrip(n, year, i => WarStripColor(war[i], taken[i], pop[i]), i => WarStripText(w, war[i], taken[i], pop[i]));
                RefreshTradeSettlementHistory(h, n, year, s, pop);
            }
        }

        // ---------- why ----------

        /// <summary>Open the "Why?" panel on an event; the previous one (if any) goes on the back stack.</summary>
        public void ShowWhy(ulong eventId)
        {
            if (app.World == null) return;
            if (WhyVisible && whyEvent != 0 && whyEvent != eventId) whyHistory.Push(whyEvent);
            OpenBook(); // Why? is a page of it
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
            whyHandText = ""; whyHandIntervention = 0; whyHandRow = null;
            whyLinkIds.Clear();
            whyLinkRows.Clear();
            whyScroll.Clear();
            whyPanel.AddToClassList("hidden");
        }

        void RenderWhy(ulong eventId)
        {
            var x = Story;
            whyEvent = eventId;
            whyText = Explain.Why(x, eventId, playerView: PlayerView);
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
            DecorateWhy(eventId);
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
                RefreshCharacterMind(w, null);
                SetMapCharacter(0);
                ShowPage();
                return;
            }
            bool another = shownCharacter != id;
            shownCharacter = id;
            if (!mindLazy) personFront = true;
            characterPanel.RemoveFromClassList("hidden");
            var ch = w.CharacterById(id);
            characterTitle.text = Names.Character(w, id);

            var sb = new StringBuilder();
            sb.Append(ch.Status).Append(", age ").Append(ch.AgeAt(ch.Alive ? w.Season : ch.EndSeason)).Append(", in ").Append(Names.Settlement(w, ch.Settlement))
              .Append("; standing ").Append(F2(ch.Standing)).Append(" (peak ").Append(F2(ch.PeakStanding)).Append(")\n");
            if (ch.Ideas.Count > 0)
            {
                var names = new List<string>();
                foreach (var i in ch.Ideas) names.Add(w.IdeaById(i).Name);
                sb.Append("Holds ").Append(string.Join(", ", names)).Append('\n');
            }
            sb.Append('\n').Append(Biography.Of(Story, id));
            characterBody.text = sb.ToString().TrimEnd();
            RefreshCharacterMind(w, ch);
            SetMapCharacter(id);
            PlayerOnCharacter(id);
            if (another) FillQuickLevers(personLevers, panels.PersonLevers, true);
            ShowPage();
        }

        // ---------- map ----------

        public void SetMapMode(MapView.MapMode mode)
        {
            app.SetMapMode(mode);
            stateModeButton.EnableInClassList("selected", mode == MapView.MapMode.State);
            faithModeButton.EnableInClassList("selected", mode == MapView.MapMode.Faith);
            techModeButton.EnableInClassList("selected", mode == MapView.MapMode.Technology);
            soilModeButton.EnableInClassList("selected", mode == MapView.MapMode.Soil);
            polityModeButton.EnableInClassList("selected", mode == MapView.MapMode.Polity);
            warModeButton.EnableInClassList("selected", mode == MapView.MapMode.Wars);
            tradeModeButton.EnableInClassList("selected", mode == MapView.MapMode.Trade);
            resourceModeButton.EnableInClassList("selected", mode == MapView.MapMode.Resources);
            peopleModeButton.EnableInClassList("selected", mode == MapView.MapMode.People);
            RefreshLegend();
            RefreshMapLabels(); // realm names come and go
        }

        /// <summary>In faith mode, a swatch for each belief holding a majority somewhere (most settlements first).</summary>
        void RefreshLegend()
        {
            var w = app.World;
            var mode = app.Map != null ? app.Map.Mode : MapView.MapMode.State;
            int hl = HighlightedTech;
            Func<SkinWords, string, string> say = Skins.Current.Say;
            legendLabel.text = mode == MapView.MapMode.Faith ? say(SkinWords.LegendFaiths, FaithLegend) : mode == MapView.MapMode.Technology ? string.Format(Inv, TechLegend, Techs.Count)
                : mode == MapView.MapMode.Soil ? SoilLegend : mode == MapView.MapMode.Polity ? say(SkinWords.LegendRealms, PolityLegend) : mode == MapView.MapMode.Wars ? say(SkinWords.LegendWars, WarLegend)
                : mode == MapView.MapMode.Trade ? TradeLegend : mode == MapView.MapMode.Resources ? say(SkinWords.LegendGoods, ResourceLegend)
                : mode == MapView.MapMode.People ? say(SkinWords.LegendPeople, PeopleLegend) : say(SkinWords.LegendWelfare, StateLegend);
            int hp = app.Map != null ? app.Map.HighlightPolity : 0;
            int hw = app.Map != null ? app.Map.HighlightWar : 0;
            bool box = mode != MapView.MapMode.State || hl >= 0 || hp > 0 || hw > 0;
            faithLegend.EnableInClassList("hidden", !box);
            faithLegend.Clear();
            legendReligions.Clear();
            legendBeliefs.Clear();
            legendTechLevels.Clear();
            legendPolities.Clear();
            legendWars.Clear();
            if (w == null) return;
            if (mode == MapView.MapMode.Faith) FaithLegendItems(w);
            else if (mode == MapView.MapMode.Technology) TechLegendItems(w);
            else if (mode == MapView.MapMode.Soil) SoilLegendItems(w);
            else if (mode == MapView.MapMode.Polity) PolityLegendItems(w);
            else if (mode == MapView.MapMode.Wars) WarLegendItems(w);
            else if (mode == MapView.MapMode.Trade) TradeLegendItems(w);
            else if (mode == MapView.MapMode.Resources) ResourceLegendItems(w);
            else if (mode == MapView.MapMode.People) PeopleLegendItems(w);
            if (hw > 0 && hw <= w.Wars.Count)
            {
                var war = w.Wars[hw - 1];
                var row = LegendRow(Cap(Names.War(w, hw)) + ":");
                AddMarker(row, "attacker", "attackers: " + Names.Polity(w, war.Attacker) + " (" + LiveMembers(w, war.Attacker) + ")");
                AddMarker(row, "defender", "defenders: " + Names.Polity(w, war.Defender) + " (" + LiveMembers(w, war.Defender) + ")");
                if (!war.Ended && war.Front > 0) AddMarker(row, "front", "front: " + Names.Settlement(w, war.Front));
            }
            if (hp > 0 && hp <= w.Polities.Count)
            {
                var pol = w.Polities[hp - 1];
                AddMarker(LegendRow(null), "member", "members of " + Names.Polity(w, hp) + " (" + pol.Members.Count + ")");
            }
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
            var star = AddMarker(markers, "holy", "holy site (star)");
            star.style.backgroundImage = new StyleBackground(app.Map.StarSprite);
            star.style.unityBackgroundImageTintColor = MapView.HolySiteColor;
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

        static VisualElement AddMarker(VisualElement row, string kind, string text)
        {
            var item = new VisualElement { pickingMode = PickingMode.Ignore };
            item.AddToClassList("faith-legend-item");
            var mark = new VisualElement { pickingMode = PickingMode.Ignore };
            mark.AddToClassList("legend-mark");
            mark.AddToClassList(kind);
            TintMark(mark, kind);
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("legend-label");
            item.Add(mark);
            item.Add(l);
            row.Add(item);
            return mark;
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
        public void RefreshMapLabels()
        {
            var w = app.World;
            mapLabels.Clear();
            mapLabelTexts.Clear();
            if (panels == null || w == null || app.Map == null || app.Map.SiteObjectCount != w.Sites.Count) return;
            var live = new List<Settlement>();
            foreach (var s in w.Settlements) if (s.Alive) live.Add(s);
            live.Sort((a, b) => a.Population != b.Population ? b.Population.CompareTo(a.Population) : a.Id.CompareTo(b.Id));
            var named = new List<Settlement>();
            for (int i = 0; i < live.Count && i < panels.LabelCount; i++) named.Add(live[i]);
            var sel = app.SelectedSettlementObject;
            if (sel != null && sel.Alive && !named.Contains(sel)) named.Add(sel);
            bool placeable = CanPlace();
            var taken = new List<Rect>();
            if (placeable) foreach (var s in live) { float r = app.Map.DiscDiameter(s.SiteId - 1) * 0.5f; var a = MapToLocal(app.Map.DiscCentre(s.SiteId - 1) + new Vector2(-r, r)); var b = MapToLocal(app.Map.DiscCentre(s.SiteId - 1) + new Vector2(r, -r)); taken.Add(Rect.MinMaxRect(a.x, a.y, b.x, b.y)); }
            if (sel != null && named.Remove(sel)) named.Insert(0, sel); // it has first pick of a place
            if (app.Map.Mode == MapView.MapMode.Polity && placeable && panels.RealmNames)
                foreach (var pol in w.Polities.Where(p => !p.Ended && p.Members.Count > 1).OrderByDescending(p => p.Members.Count))
                {
                    string name = Names.Polity(w, pol.Id);
                    name = (name.StartsWith("the ", StringComparison.Ordinal) ? name.Substring(4) : name).ToUpperInvariant();
                    foreach (int m in pol.Members) // beside the first of its towns with room
                    {
                        int site = w.Settlements[m - 1].SiteId - 1;
                        var l = AddMapLabel(name, MapLabelKind.Realm, true, app.Map.DiscCentre(site), app.Map.DiscDiameter(site) * 0.5f, taken, false);
                        if (l == null) continue;
                        l.style.color = panels.RealmNameColor(MapView.PolityColor(pol.Id));
                        panels.DressLabel(l, MapLabelKind.Realm, null);
                        break;
                    }
                }
            foreach (var s in named)
            {
                string name = Names.Settlement(w, s.Id);
                mapLabelTexts.Add(name);
                int site = s.SiteId - 1;
                bool chosen = s == sel;
                var kind = chosen ? MapLabelKind.Selected : MapLabelKind.Town;
                var l = AddMapLabel(name, kind, placeable, app.Map.DiscCentre(site), app.Map.DiscDiameter(site) * 0.5f, taken, chosen);
                if (l != null) panels.DressLabel(l, kind, s);
            }
        }

        /// <summary>Put a name beside a map point: right, left, below or above it, the first that is clear of the discs and
        /// the names placed so far. With no clear place it is left out, unless it must be shown.</summary>
        Label AddMapLabel(string text, MapLabelKind kind, bool placeable, Vector2 at, float radius, List<Rect> taken, bool must)
        {
            var size = panels.LabelSize(text, kind);
            radius += panels.LabelGap(kind);
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("map-label");
            if (kind != MapLabelKind.Town) l.AddToClassList(kind == MapLabelKind.Realm ? "realm" : "selected");
            if (placeable)
            {
                var c = MapToLocal(at);
                float r = Mathf.Abs(MapToLocal(at + new Vector2(radius, 0)).x - c.x) + 3;
                var spots = new[]
                {
                    new Rect(c.x + r, c.y - size.y / 2, size.x, size.y), new Rect(c.x - r - size.x, c.y - size.y / 2, size.x, size.y),
                    new Rect(c.x - size.x / 2, c.y + r, size.x, size.y), new Rect(c.x - size.x / 2, c.y - r - size.y, size.x, size.y),
                };
                var area = new Rect(0, 0, mapLabels.layout.width, mapLabels.layout.height);
                Func<Rect, bool> inside = q => panels.LabelFits(q, area);
                int k = Array.FindIndex(spots, q => inside(q) && !taken.Any(t => t.Overlaps(q)));
                if (k < 0 && !must) return null;
                if (k < 0) k = Array.FindIndex(spots, q => inside(q));
                var spot = spots[Math.Max(0, k)];
                taken.Add(spot);
                l.style.left = spot.x; l.style.top = spot.y;
                l.style.width = size.x; l.style.height = size.y;
                l.style.unityTextAlign = k == 1 ? TextAnchor.MiddleRight : k > 1 ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
                l.style.overflow = Overflow.Visible; l.style.whiteSpace = WhiteSpace.NoWrap;
            }
            mapLabels.Add(l);
            return l;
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
                + (s.Alive && s.Market ? ", market town" : "")
                + (s.OpenFamine != null ? ", in famine" : "")
                + (HistoryRecorder.PolityOfLive(w, s) > 0 ? ", " + Names.Polity(w, s.PolityId) : s.Alive ? ", independent" : "")
                + (HistoryRecorder.WarOfLive(w, s) > 0 ? ", at war" + (MapView.FrontWarOf(w, s) != null ? " (the front)" : "") : "")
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

        /// <summary>What a click in the middle of a town's disc lands on: null when it is the map, as it should be, else the
        /// element in the way. Needs the panels laid out (a player, not the headless checks).</summary>
        public VisualElement InTheWay(int site)
        {
            var hit = root.panel.Pick(mapArea.worldBound.position + MapToLocal(app.Map.DiscCentre(site)));
            return hit == mapArea ? null : hit ?? root;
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
            float foot = mapFoot.worldBound.height; // the legend and hint keep the foot of it
            float free = foot > 0 && foot < mb.height * 0.6f && !PanelsHidden ? mb.height - foot : mb.height;
            var usual = new Rect((mb.x - rb.x) / rb.width, 1 - (mb.y + free - rb.y) / rb.height, mb.width / rb.width, free / rb.height);
            return panels != null && !PanelsHidden ? panels.MapSpace(usual) : usual;
        }

        // ---------- formatting ----------

        static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
        /// <summary>"year 40", or "before memory" for what a world began with (Beginnings).</summary>
        public static string When(int season) { return season < 0 ? EventText.BeforeMemory : "year " + World.YearOf(season); }
        static string N(long v) { return v.ToString("N0", Inv); }
        static string F2(double v) { return v.ToString("0.00", Inv); }
        static string Pct(double v) { return (v * 100).ToString("0", Inv) + "%"; }
    }
}
