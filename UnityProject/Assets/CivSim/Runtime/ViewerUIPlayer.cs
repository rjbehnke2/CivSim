using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// Player agency (M13) in the viewer. The Player tab: influence (Influence of InfluenceMax, refilling
    /// PlayerInfluenceRate each spring) as a bar; the storyteller's mode (Off, Calm, Drama, Chaos) and its own pool; the
    /// scenario (picked from Scenarios.All, started with Scenarios.Start, described by Scenarios.Describe, with its
    /// score, progress and status); the lever palette by group (name, description, base cost, subtlety, longest span,
    /// widest reach); and the plan editor: a lever, its target (the selected settlement; for a pass, two settlements
    /// picked in turn on the map; for people levers, the character shown in the character panel), strength, years and
    /// reach, and the vision's ambition, the whisper's target, the inspiration's idea or a deposit's commodity. The
    /// plan's cost (PlayerSystem.Cost), whether it can be done and why not (PlayerSystem.Check), its reach (rings on
    /// the map, PlayerSystem.Reach) and its forecast (PlayerSystem.Preview, in Consequences.DescribeForecast's
    /// words, then in numbers) update as it is edited; Act carries it out through PlayerSystem.Apply between seasons
    /// (ViewerApp.Act). Below, every intervention (the player's and the storyteller's, in force or ended), newest first,
    /// with its cost and consequence report (Consequences.Of: summary, counts, direct and indirect events, each opening
    /// Why?). The "Show your hand" toggle marks, in the chronicle and the Why? panel, the events whose cause chain reaches
    /// an intervention (Consequences.Roots), and tells the chronicle and Why? in the player's voice (EventText and
    /// Explain.Why with playerView); otherwise interventions read as natural events. The storyteller's next plan
    /// (Storyteller.Plan) is shown beside its mode. History charts: influence, interventions per year by group, deaths
    /// traced to the player (Consequences.Hand), and the scenario's own record (ScenarioState.History).
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>Interventions listed (newest first); events listed under an opened report (direct, then indirect).</summary>
        public const int InterventionsShown = 30, ReportDirectShown = 10, ReportIndirectShown = 15;
        /// <summary>Notables and ideas offered as a whisper's or an inspiration's target.</summary>
        public const int WhisperPeopleShown = 40, InspireIdeasShown = 30;
        public const string HandSuffix = "  [your hand]";
        public static readonly string[] CategoryNames = { "Climate and weather", "Disease", "Resources and land", "Nudging people", "Realms", "Fate" };
        /// <summary>The commodities a deposit lever can name: the built-in ones with deposits, then any a data pack adds (M16).</summary>
        public static int[] DepositCommodities
        {
            get
            {
                var list = new List<int> { (int)Commodity.Salt, (int)Commodity.Copper, (int)Commodity.Tin, (int)Commodity.Iron };
                for (int k = Commodities.BuiltinCount; k < Commodities.Count; k++) list.Add(k);
                return list.ToArray();
            }
        }

        static List<string> CommodityChoices() { return new[] { "the land decides" }.Concat(DepositCommodities.Select(Commodities.Name)).ToList(); }

        Button playerTabButton, actButton, useSelectionButton, otherEndButton, useCharacterButton, scenarioStartButton;
        readonly Button[] storytellerButtons = new Button[4];
        VisualElement playerTab, leverList, interventionList, influenceFill, planExtras;
        ScrollView playerScroll;
        Toggle playerViewToggle;
        Label playerHeader, influenceText, storytellerText, scenarioText, planTitle, targetText, costText, checkText, forecastText, actText;
        Slider strengthSlider;
        SliderInt yearsSlider, radiusSlider, rewindSlider;
        Label saveText;
        /// <summary>What the last save, load or rewind did (the Saves section).</summary>
        public string SaveStatus = "";

        // The Saves section's buttons. The app does them on a worker, the window alive meanwhile.
        void SaysSaves(string text) { SaveStatus = text; RefreshSaves(); }

        void ClickSaveHere()
        {
            SaysSaves("Saving...");
            void Done(bool ok) { SaysSaves(ok ? "Saved: year " + app.World.Year + ", " + app.World.Player.Log.Count + " choices." : "Could not save now."); }
            if (!app.SaveAsync(ViewerApp.NewSavePath(), Done)) Done(false);
        }

        void ClickLoadHere(bool full)
        {
            string p = ViewerApp.NewestManualSave();
            void Done(bool ok) { SaysSaves(!ok ? "No save to load, or it does not replay." : "Loaded: year " + app.World.Year + " (" + app.LastLoad + ")" + (full ? ", with the whole history." : "; the charts start there.")); }
            if (p == null || !app.OpenAsync(p, full, false, Done)) Done(false);
        }

        void ClickRewind()
        {
            int y = rewindSlider.value;
            void Done(bool ok) { SaysSaves(ok ? "Back at year " + y + "; what you do now is a new branch." : "Nothing to rewind to."); }
            if (!app.RewindAsync(y, Done)) Done(false);
        }

        /// <summary>The Saves section: the rewind range (year 0 to now), the last action's result.</summary>
        void RefreshSaves()
        {
            RefreshDataPacks(); // M15
            var w = app.World;
            if (w == null || rewindSlider == null) return;
            int now = Math.Max(1, w.Year);
            if (rewindSlider.highValue != now) { rewindSlider.highValue = now; if (rewindSlider.value > now) rewindSlider.value = now; }
            saveText.text = (SaveStatus.Length > 0 ? SaveStatus + "\n" : "") + w.Player.Log.Count + " choices so far. Load takes your newest save; the menu (Esc) lists them all.";
        }
        DropdownField ambitionDropdown, grudgeKindDropdown, grudgeTargetDropdown, ideaDropdown, commodityDropdown, scenarioDropdown;
        LineChart influenceChart, interventionsChart, handDeathsChart, scenarioChart;

        InterventionPlan plan = new InterventionPlan { Kind = LeverKind.Drought, Years = 1 };
        int linkEnd; // 0: the next map click sets plan.Settlement, 1: plan.Other (pass levers)
        int expandedIntervention;
        string playerKey, choicesKey;
        double planCost, prepaidCost;
        bool planOk;
        string planWhy;
        readonly List<int> planReach = new List<int>();
        Forecast planForecast;
        string forecastShown = "", actShown = "";
        readonly List<LeverKind> leverKinds = new List<LeverKind>();
        readonly List<Button> leverRows = new List<Button>();
        readonly List<int> interventionIds = new List<int>();
        readonly List<Label> interventionRows = new List<Label>();
        readonly List<string> reportTexts = new List<string>();
        readonly List<ulong> reportEventIds = new List<ulong>();
        readonly List<Label> reportEventRows = new List<Label>();
        readonly List<int> grudgeTargetIds = new List<int>();
        readonly List<int> ideaIds = new List<int>();
        static IReadOnlyList<ScenarioDef> ScenarioCatalogue { get { return Scenarios.All; } }
        static readonly AmbitionKind[] VisionKinds = ((AmbitionKind[])Enum.GetValues(typeof(AmbitionKind))).Where(k => k != AmbitionKind.None).ToArray();
        // Consequence reports and "your hand" for the story index they were built from.
        StoryIndex handStory;
        readonly Dictionary<int, ConsequenceReport> reports = new Dictionary<int, ConsequenceReport>();
        readonly Dictionary<ulong, int> rootCache = new Dictionary<ulong, int>();
        Label whyHandRow;
        string whyHandText = "";
        int whyHandIntervention;

        // ---------- what the check reads ----------

        public InterventionPlan Plan { get { return plan.Clone(); } }
        public string PlayerHeaderText { get { return playerHeader.text; } }
        public string InfluenceText { get { return influenceText.text; } }
        public float InfluenceFill { get { return influenceFill.style.width.value.value / 100f; } }
        public string StorytellerText { get { return storytellerText.text; } }
        public string ScenarioText { get { return scenarioText.text; } }
        public IReadOnlyList<string> ScenarioChoices { get { return scenarioDropdown.choices; } }
        public int ScenarioIndex { get { return scenarioDropdown.index; } set { scenarioDropdown.index = value; } }
        public IReadOnlyList<LeverKind> LeverRowKinds { get { return leverKinds; } }
        public IEnumerable<string> LeverRowTexts { get { foreach (var b in leverRows) yield return b.text; } }
        public IEnumerable<string> LeverGroupTexts { get { foreach (var c in leverList.Children()) if (c.ClassListContains("faith-group")) yield return ((Label)c).text; } }
        public string PlanTitleText { get { return planTitle.text; } }
        public string TargetText { get { return targetText.text; } }
        public double PlanCost { get { return planCost; } }
        /// <summary>M15: a standing order's follow-up prepaid (PlayerSystem.Cost of plan.Then; 0 for other levers).</summary>
        public double PrepaidCost { get { return prepaidCost; } }
        public string CostText { get { return costText.text; } }
        public bool PlanAllowed { get { return planOk; } }
        public string PlanWhy { get { return planWhy; } }
        public string CheckText { get { return checkText.text; } }
        public IReadOnlyList<int> PlanReach { get { return planReach; } }
        public Forecast PlanForecast { get { return planForecast; } }
        public string ForecastShownText { get { return forecastShown; } }
        public string ActText { get { return actShown; } }
        public bool ActEnabled { get { return actButton.enabledSelf; } }
        /// <summary>Which plan fields the editor shows for the lever: years, reach, the other end, the character, ambition, whisper, idea, commodity.</summary>
        public bool YearsShown { get { return !yearsSlider.ClassListContains("hidden"); } }
        public bool RadiusShown { get { return !radiusSlider.ClassListContains("hidden"); } }
        public bool AmbitionShown { get { return !ambitionDropdown.ClassListContains("hidden"); } }
        public bool WhisperShown { get { return !grudgeKindDropdown.ClassListContains("hidden"); } }
        public bool IdeaShown { get { return !ideaDropdown.ClassListContains("hidden"); } }
        public bool CommodityShown { get { return !commodityDropdown.ClassListContains("hidden"); } }
        public IReadOnlyList<int> GrudgeTargetChoiceIds { get { return grudgeTargetIds; } }
        public IReadOnlyList<int> IdeaChoiceIds { get { return ideaIds; } }
        /// <summary>Interventions tab section: ids listed (newest first), row texts, report texts (summary and counts, one
        /// per listed intervention), and the opened report's event rows.</summary>
        public IReadOnlyList<int> InterventionIds { get { return interventionIds; } }
        public IEnumerable<string> InterventionRowTexts { get { foreach (var l in interventionRows) yield return l.text; } }
        public IReadOnlyList<string> ReportTexts { get { return reportTexts; } }
        public int ExpandedIntervention { get { return expandedIntervention; } }
        public IReadOnlyList<ulong> ReportEventIds { get { return reportEventIds; } }
        public IEnumerable<string> ReportEventTexts { get { foreach (var l in reportEventRows) yield return l.text; } }
        public bool PlayerView { get { return playerViewToggle.value; } set { playerViewToggle.value = value; } }
        /// <summary>Why? in player view: the line naming the intervention the shown event traces back to ("" for none) and its id.</summary>
        public string WhyHandText { get { return whyHandText; } }
        public int WhyHandIntervention { get { return whyHandIntervention; } }
        public LineChart InfluenceChart { get { return influenceChart; } }
        public LineChart InterventionsChart { get { return interventionsChart; } }
        public LineChart HandDeathsChart { get { return handDeathsChart; } }
        public LineChart ScenarioChart { get { return scenarioChart; } }

        // ---------- building ----------

        void InitPlayer()
        {
            playerTabButton = Q<Button>("playerTabButton");
            playerTab = Q<VisualElement>("playerTab");
            playerHeader = Q<Label>("playerHeader");
            playerScroll = Q<ScrollView>("playerScroll");
            playerViewToggle = Q<Toggle>("playerViewToggle");
            playerTabButton.clicked += () => SelectTab(Tab.Player);
            playerViewToggle.RegisterValueChangedCallback(_ => OnPlayerViewChanged());

            Section("Influence");
            influenceText = Text("");
            var track = new VisualElement();
            track.AddToClassList("bar-track");
            track.AddToClassList("influence-track");
            influenceFill = new VisualElement();
            influenceFill.AddToClassList("bar-fill");
            influenceFill.style.width = Length.Percent(0);
            track.Add(influenceFill);
            playerScroll.Add(track);

            Section("Storyteller");
            var bar = new VisualElement();
            bar.AddToClassList("sort-bar");
            for (int i = 0; i < 4; i++)
            {
                var mode = (StorytellerMode)i;
                var b = new Button(() => SetStoryteller(mode)) { text = mode.ToString() };
                b.AddToClassList("mode-button");
                storytellerButtons[i] = b;
                bar.Add(b);
            }
            playerScroll.Add(bar);
            storytellerText = Text("");

            Section("Scenario");
            scenarioDropdown = new DropdownField("Scenario", new List<string>(), -1);
            scenarioDropdown.AddToClassList("player-field");
            scenarioDropdown.RegisterValueChangedCallback(_ => RefreshScenario());
            playerScroll.Add(scenarioDropdown);
            scenarioStartButton = new Button(StartSelectedScenario) { text = "Start this scenario" };
            scenarioStartButton.AddToClassList("small-button");
            playerScroll.Add(scenarioStartButton);
            scenarioText = Text("");

            Section("Saves");
            var saveRow = new VisualElement(); saveRow.AddToClassList("button-row");
            var saveButton = new Button(ClickSaveHere) { text = "Save" };
            var loadButton = new Button(() => ClickLoadHere(false)) { text = "Load" };
            // M16: a full load replays every season from the start, so the history charts cover the whole run (slower)
            var fullLoadButton = new Button(() => ClickLoadHere(true)) { text = "Load with history" };
            rewindSlider = new SliderInt("Rewind to year", 0, 1) { value = 0, showInputField = true };
            rewindSlider.AddToClassList("player-field");
            var rewindButton = new Button(ClickRewind) { text = "Rewind" };
            foreach (var b in new[] { saveButton, loadButton, fullLoadButton, rewindButton }) { b.AddToClassList("small-button"); saveRow.Add(b); }
            playerScroll.Add(rewindSlider);
            playerScroll.Add(saveRow);
            saveText = Text("");
            InitDataPacks(); // M15

            Section("Levers");
            leverList = new VisualElement();
            playerScroll.Add(leverList);
            for (int c = 0; c < CategoryNames.Length; c++)
            {
                var head = new Label(CategoryNames[c]);
                head.AddToClassList("faith-group");
                CategoryTint(head, c, false);
                leverList.Add(head);
                foreach (var d in PlayerSystem.Defs)
                {
                    if ((int)d.Category != c) continue;
                    var kind = d.Kind;
                    var b = new Button(() => PickLever(kind)) { text = LeverLine(d) };
                    b.AddToClassList("notable-button");
                    b.AddToClassList("lever-row");
                    CategoryTint(b, c, true);
                    leverList.Add(b);
                    leverKinds.Add(kind); leverRows.Add(b);
                }
            }

            Section("Plan");
            planTitle = Text("");
            planTitle.AddToClassList("plan-title");
            targetText = Text("");
            var row = new VisualElement();
            row.AddToClassList("sort-bar");
            row.AddToClassList("plan-buttons");
            useSelectionButton = new Button(() => { if (app.SelectedSettlement > 0) SetPlanSettlement(app.SelectedSettlement); }) { text = "Use selected" };
            otherEndButton = new Button(() => { if (app.SelectedSettlement > 0) SetPlanOther(app.SelectedSettlement); }) { text = "Selected as other end" };
            useCharacterButton = new Button(() => { if (shownCharacter > 0) SetPlanCharacter(shownCharacter); }) { text = "Use shown person" };
            foreach (var b in new[] { useSelectionButton, otherEndButton, useCharacterButton }) { b.AddToClassList("mode-button"); row.Add(b); }
            playerScroll.Add(row);
            strengthSlider = new Slider("Strength", 0f, 1f) { value = (float)plan.Strength, showInputField = false };
            strengthSlider.AddToClassList("player-field");
            strengthSlider.RegisterValueChangedCallback(e => SetPlanStrength(Math.Round(e.newValue, 2)));
            playerScroll.Add(strengthSlider);
            yearsSlider = new SliderInt("Years", 1, 5) { value = 1, showInputField = true };
            yearsSlider.AddToClassList("player-field");
            yearsSlider.RegisterValueChangedCallback(e => SetPlanYears(e.newValue));
            playerScroll.Add(yearsSlider);
            radiusSlider = new SliderInt("Reach", 0, 2) { value = 0, showInputField = true };
            radiusSlider.AddToClassList("player-field");
            radiusSlider.RegisterValueChangedCallback(e => SetPlanRadius(e.newValue));
            playerScroll.Add(radiusSlider);
            planExtras = new VisualElement();
            playerScroll.Add(planExtras);
            ambitionDropdown = new DropdownField("Ambition", VisionKinds.Select(AmbitionName).ToList(), 0);
            ambitionDropdown.RegisterValueChangedCallback(_ => { if (ambitionDropdown.index >= 0) SetPlanAmbition(VisionKinds[ambitionDropdown.index]); });
            grudgeKindDropdown = new DropdownField("Against a", new List<string> { "polity", "person" }, 0);
            grudgeKindDropdown.RegisterValueChangedCallback(_ => SetPlanGrudge(grudgeKindDropdown.index == 1 ? GrudgeTarget.Character : GrudgeTarget.Polity, 0));
            grudgeTargetDropdown = new DropdownField("Whom", new List<string>(), -1);
            grudgeTargetDropdown.RegisterValueChangedCallback(_ => { int i = grudgeTargetDropdown.index; if (i >= 0 && i < grudgeTargetIds.Count) SetPlanGrudge(plan.GrudgeKind, grudgeTargetIds[i]); });
            ideaDropdown = new DropdownField("Idea", new List<string>(), -1);
            ideaDropdown.RegisterValueChangedCallback(_ => { int i = ideaDropdown.index; if (i >= 0 && i < ideaIds.Count) SetPlanIdea(ideaIds[i]); });
            commodityDropdown = new DropdownField("Commodity", CommodityChoices(), 0);
            commodityDropdown.RegisterValueChangedCallback(_ => { int i = commodityDropdown.index; SetPlanCommodity(i <= 0 ? -1 : DepositCommodities[i - 1]); });
            foreach (var d in new[] { ambitionDropdown, grudgeKindDropdown, grudgeTargetDropdown, ideaDropdown, commodityDropdown }) { d.AddToClassList("player-field"); planExtras.Add(d); }
            InitFateControls(); // M15: condition, omen sign, an order's follow-up
            costText = Text("");
            checkText = Text("");
            forecastText = Text("");
            forecastText.AddToClassList("forecast");
            actButton = new Button(() => Act()) { text = "Act" };
            actButton.AddToClassList("bar-button");
            actButton.AddToClassList("act-button");
            playerScroll.Add(actButton);
            actText = Text("");

            Section("Interventions");
            interventionList = new VisualElement();
            playerScroll.Add(interventionList);
            ShowPlanFields();
            InitMenu(); // M19: the start screen, pause menu, banner and hints (ViewerUIMenu.cs)
        }

        void Section(string title)
        {
            var l = new Label(title);
            l.AddToClassList("section-title");
            playerScroll.Add(l);
        }

        Label Text(string text)
        {
            var l = new Label(text);
            l.AddToClassList("panel-text");
            playerScroll.Add(l);
            return l;
        }

        /// <summary>A new world: a fresh plan on the same lever, no expanded report, nothing cached.</summary>
        void ResetPlayer()
        {
            var kind = plan.Kind;
            plan = new InterventionPlan { Kind = kind, Years = PlayerSystem.Def(kind).MaxYears == 0 ? 0 : 1 };
            thenDraft = null; thenOwnTarget = false; editThen = false; // M15
            if (kind == LeverKind.Prophecy || kind == LeverKind.Contingency) plan.Condition = (int)FateCondition.Famine;
            if (kind == LeverKind.Contingency) { thenDraft = plan.Then = new InterventionPlan { Kind = DefaultThenKind, Years = 1 }; }
            linkEnd = 0;
            expandedIntervention = 0;
            playerKey = choicesKey = null;
            handStory = null;
            reports.Clear(); rootCache.Clear();
            actShown = "";
            if (actText != null) actText.text = "";
            interventionIds.Clear(); interventionRows.Clear(); reportTexts.Clear(); reportEventIds.Clear(); reportEventRows.Clear();
            planReach.Clear(); planForecast = null;
            if (interventionList != null) interventionList.Clear();
            // A data pack (M15) may have renamed or repriced the levers: the palette and the follow-up choices follow Core's table.
            for (int i = 0; i < leverRows.Count; i++) leverRows[i].text = LeverLine(PlayerSystem.Def(leverKinds[i]));
            RefreshThenChoices();
            ShowPlanFields();
            MenuOnNewWorld(); // M19: no banner or hint carried over; the outcome is adopted afresh
        }

        // ---------- shared text (the check uses these too) ----------

        public static string CategoryName(LeverCategory c) { return CategoryNames[(int)c]; }

        /// <summary>"drought: dry years: poor harvests (cost 8, subtlety 90%, up to 5 years, reach up to 2)".</summary>
        public static string LeverLine(LeverDef d)
        {
            return d.Name + ": " + d.Description + " (base cost " + d.BaseCost.ToString("0.#", Inv) + ", subtlety " + Pct(d.Subtlety)
                + (d.MaxYears > 0 ? ", up to " + d.MaxYears + (d.MaxYears == 1 ? " year" : " years") : ", at once")
                + (d.MaxRadius > 0 ? ", reach up to " + d.MaxRadius : "") + ")";
        }

        public static string InfluenceLine(World w)
        {
            var ps = w.Player;
            return "Influence " + F1(ps.Influence) + " of " + F1(ps.InfluenceMax) + ", refilling " + F1(w.Params.PlayerInfluenceRate) + " each spring";
        }

        public static string StorytellerLine(World w)
        {
            var ps = w.Player;
            int made = ps.Interventions.Count(iv => iv.ByStoryteller);
            return "Storyteller: " + ps.Storyteller + (ps.Storyteller == StorytellerMode.Off ? " (you alone act)" : "") + "; its pool " + F1(ps.StorytellerInfluence)
                + " influence; " + made + (made == 1 ? " intervention" : " interventions") + " so far";
        }

        /// <summary>What the storyteller would do at this spring's step (Storyteller.Plan, no state change), or "" when it
        /// is off; outside spring it says when it next acts.</summary>
        public static string StorytellerPlanLine(World w)
        {
            if (w.Player.Storyteller == StorytellerMode.Off) return "";
            var plan = Storyteller.Plan(w, out string reason);
            if (plan == null) return World.SeasonOfYear(w.Season) != 0 ? "It acts each spring." : "The storyteller sees nothing to do this spring.";
            return "The storyteller is considering " + PlayerSystem.Def(plan.Kind).Name + " " + PlaceLine(w, plan) + (string.IsNullOrEmpty(reason) ? "" : ": " + reason) + ".";
        }

        public static string OutcomeName(int outcome) { return outcome > 0 ? "won" : outcome < 0 ? "lost" : "in play"; }

        /// <summary>The scenario being played (Scenarios.Describe, then score, progress and status), or the free run with
        /// the picked entry's description (and why it cannot be played here, if Scenarios.Available says so).</summary>
        public static string ScenarioLine(World w, ScenarioDef picked)
        {
            var st = w.Player.Scenario;
            if (st == null)
            {
                var sb0 = new StringBuilder("No scenario: the world runs free.");
                if (picked != null)
                {
                    sb0.Append("\n").Append(picked.Name).Append(": ").Append(ScenarioWords(picked));
                    if (!Scenarios.Available(w, picked.Id, out string why)) sb0.Append("\nNot available here: ").Append(why);
                }
                return sb0.ToString();
            }
            return Scenarios.Describe(w, st).TrimEnd() + "\nScore " + st.Score.ToString("0.##", Inv) + "; progress " + Pct(st.Progress) + "; "
                + (string.IsNullOrEmpty(st.Status) ? OutcomeName(st.Outcome) : st.Status) + "; " + st.History.Count + (st.History.Count == 1 ? " record" : " records")
                + (st.Region.Count > 0 ? "\nOn the map, the region's " + st.Region.Count + " towns are ringed in teal" + (st.Id == Scenarios.DarkAge ? " (orange: lost a technique it knew)" : "") + "." : ""); // M17
        }

        static bool SettlementInRange(World w, int id) { return id > 0 && id <= w.Settlements.Count; }
        static bool CharacterInRange(World w, int id) { return id > 0 && id <= w.Characters.Count; }

        /// <summary>Whether the plan names targets Reach and Preview can be asked about (in range; not necessarily valid).</summary>
        public static bool PlanAddressable(World w, InterventionPlan p)
        {
            var d = PlayerSystem.Def(p.Kind);
            if (d.Target == LeverTarget.Character) return CharacterInRange(w, p.Character) && w.CharacterById(p.Character).Alive && SettlementInRange(w, w.CharacterById(p.Character).Settlement);
            if (d.Target == LeverTarget.Link) return SettlementInRange(w, p.Settlement) && SettlementInRange(w, p.Other);
            if (d.Target == LeverTarget.Polity) return p.Polity > 0 && p.Polity <= w.Polities.Count;
            if (d.Target == LeverTarget.House) return p.House > 0 && p.House <= w.Characters.Count;
            return SettlementInRange(w, p.Settlement);
        }

        static string Realm(World w, int id) { return id > 0 && id <= w.Polities.Count ? Names.Polity(w, id) : null; }

        /// <summary>What the plan is aimed at, in words: "Target: Velmor", "Between Velmor and Ulby", "Person: Aldo Venn
        /// in Velmor", with a hint when something is still to be picked.</summary>
        public static string TargetLine(World w, InterventionPlan p)
        {
            var d = PlayerSystem.Def(p.Kind);
            string S(int id) { return SettlementInRange(w, id) ? Names.Settlement(w, id) : "?"; }
            if (d.Target == LeverTarget.Character)
                return CharacterInRange(w, p.Character) ? "Person: " + Names.Character(w, p.Character) + " in " + S(w.CharacterById(p.Character).Settlement)
                    : "Person: none (open someone from a town's card, the search box or the People page)";
            if (d.Target == LeverTarget.Link)
                return "Between " + (SettlementInRange(w, p.Settlement) ? S(p.Settlement) : "(click a settlement)") + " and "
                    + (SettlementInRange(w, p.Other) ? S(p.Other) : "(click another)");
            if (d.Target == LeverTarget.Polity)
                return "Realm: " + (Realm(w, p.Polity) ?? "none (click a settlement of a realm)")
                    + (p.Kind == LeverKind.Provoke ? " against " + (Realm(w, p.OtherPolity) ?? "(click a settlement of another realm)") : "");
            if (d.Target == LeverTarget.House)
                return "House: " + (p.House > 0 && p.House <= w.Characters.Count ? "the house of " + Names.Character(w, p.House) : "none (open a member of a house)");
            string line = "Target: " + (SettlementInRange(w, p.Settlement) ? S(p.Settlement) : "none (click a settlement on the map)");
            if (p.Kind == LeverKind.Contingency && p.Then != null && p.Then.Kind != LeverKind.Contingency) line += "\nWhat follows: " + TargetLine(w, p.Then); // M15
            return line;
        }

        public static string CostLine(World w, double cost) { return "Costs " + F1(cost) + " influence (you have " + F1(w.Player.Influence) + ")"; }

        /// <summary>The plan's cost (PlayerSystem.Cost); for a standing order the holding fee and, beside it, what
        /// follows prepaid (PlayerSystem.Cost of its Then, refunded if it never fires) and the two together.</summary>
        public static string CostLine(World w, InterventionPlan p)
        {
            double cost = PlayerSystem.Cost(w, p);
            if (p.Kind != LeverKind.Contingency || p.Then == null) return CostLine(w, cost);
            double pre = PlayerSystem.Cost(w, p.Then);
            return "Costs " + F1(cost) + " influence to hold the order, and " + F1(pre) + " prepaid for what follows (refunded if it never comes): "
                + F1(cost + pre) + " in all (you have " + F1(w.Player.Influence) + ")";
        }

        public static string CheckLine(bool ok, string why) { return ok ? "Can be done now." : "Cannot be done: " + (why ?? "no reason given"); }

        /// <summary>A forecast in numbers: deaths, change in famine risk, grievance, unrest risk.</summary>
        public static string ForecastNumbers(Forecast f) { return ForecastNumbers(f, null); }

        /// <summary>The numbers, and (M15) Forecast.Chance as a percentage when Core gives one (not -1), named for the
        /// lever: what is foretold coming true, the order firing, war after an incident, a death from a curse.</summary>
        public static string ForecastNumbers(Forecast f, LeverKind? kind)
        {
            if (f == null) return "Forecast: none.";
            var sb = new StringBuilder("Forecast: about ").Append(Math.Abs(Math.Round(f.Deaths)).ToString("N0", Inv)).Append(Math.Round(f.Deaths) < 0 ? " fewer" : "").Append(" deaths; famine risk ")
                .Append(SignedShare(f.FamineRisk)).Append("; grievance ").Append(SignedF2(f.Grievance)).Append("; unrest risk ").Append(Pct(f.UnrestRisk));
            if (f.Chance >= 0) sb.Append("; ").Append(ChanceName(kind)).Append(' ').Append(Pct(f.Chance));
            if (f.Chance >= 0 && f.ChanceWithout >= 0) sb.Append(" (").Append(Pct(f.ChanceWithout)).Append(" without)"); // M15: the forecast track's chance without the lever
            return sb.ToString(); // Core's notes are in DescribeForecast's words, shown above
        }

        /// <summary>What Forecast.Chance is the chance of, for the lever.</summary>
        public static string ChanceName(LeverKind? kind)
        {
            switch (kind)
            {
                case LeverKind.Prophecy: return "chance it comes true";
                case LeverKind.Contingency: return "chance it fires";
                case LeverKind.Provoke: return "chance of war";
                case LeverKind.Curse: return "chance of a death";
                default: return "chance";
            }
        }

        /// <summary>The forecast as shown: the story layer's words (Consequences.DescribeForecast), then the numbers.</summary>
        public static string ForecastLine(World w, InterventionPlan p, Forecast f)
        {
            if (f == null) return "Forecast: pick a target first.";
            return Consequences.DescribeForecast(f, PlayerSystem.Def(p.Kind)) + "\n" + ForecastNumbers(f, p.Kind);
        }

        /// <summary>A change in a probability: "+15%", "-3%", "+0%".</summary>
        public static string SignedShare(double v) { double r = Math.Round(100 * v, MidpointRounding.AwayFromZero); return (r >= 0 ? "+" : "-") + Math.Abs(r).ToString("0", Inv) + "%"; }

        static string Plural(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }

        /// <summary>The place and extras of an intervention: "on Velmor", "between Velmor and Ulby", "for Aldo Venn
        /// (ambition power)".</summary>
        public static string PlaceLine(World w, InterventionPlan p)
        {
            var d = PlayerSystem.Def(p.Kind);
            string S(int id) { return SettlementInRange(w, id) ? Names.Settlement(w, id) : "?"; }
            if (d.Target == LeverTarget.Link) return "between " + S(p.Settlement) + " and " + S(p.Other);
            if (d.Target == LeverTarget.Polity) return "on " + (Realm(w, p.Polity) ?? "?") + (p.Kind == LeverKind.Provoke ? " against " + (Realm(w, p.OtherPolity) ?? "?") : "")
                + (p.Kind == LeverKind.Omen ? (p.Sign < 0 ? " (ill)" : " (good)") : "");
            if (d.Target == LeverTarget.House) return "on the house of " + (p.House > 0 && p.House <= w.Characters.Count ? Names.Character(w, p.House) : "?");
            if (d.Target == LeverTarget.Character)
            {
                string who = CharacterInRange(w, p.Character) ? Names.Character(w, p.Character) : "?";
                string extra = p.Kind == LeverKind.Vision ? " (ambition " + AmbitionName(p.Ambition) + ")"
                    : p.Kind == LeverKind.Whisper ? " (against " + (GrudgeTargetName(w, p.GrudgeKind, p.GrudgeTarget) ?? "someone") + ")"
                    : p.Kind == LeverKind.Inspire ? " (" + (p.Idea > 0 && p.Idea <= w.Ideas.Count ? "the idea " + w.IdeaById(p.Idea).Name : "a new idea") + ")" : "";
                return "for " + who + extra;
            }
            string deposit = (p.Kind == LeverKind.RevealDeposit || p.Kind == LeverKind.ExhaustDeposit) && p.Commodity >= 0 ? " (" + (p.Commodity < Commodities.Count ? Commodities.Name(p.Commodity) : "?") + ")" : "";
            if (p.Kind == LeverKind.Prophecy) return "in " + S(p.Settlement) + " (foretelling " + ConditionPhrase(w, p) + ")"; // M15
            if (p.Kind == LeverKind.Contingency)
                return "on " + S(p.Settlement) + " (if " + ConditionPhrase(w, p) + ", then " + (p.Then != null && p.Then.Kind != LeverKind.Contingency ? PlayerSystem.Def(p.Then.Kind).Name + " " + PlaceLine(w, p.Then) : "nothing chosen") + ")";
            return (p.Kind == LeverKind.Raise ? "in " : "on ") + S(p.Settlement) + deposit;
        }

        /// <summary>"Y112 Spring  drought on Velmor, strength 50%, 3 years, reach 1; cost 12.4; in force until year 115; by you".</summary>
        public static string InterventionLine(World w, Intervention iv)
        {
            var d = PlayerSystem.Def(iv.Plan.Kind);
            var sb = new StringBuilder("Y").Append(World.YearOf(iv.Season)).Append(' ').Append(SeasonNames[World.SeasonOfYear(iv.Season)]).Append("  ")
                .Append(d.Name).Append(' ').Append(PlaceLine(w, iv.Plan)).Append(", strength ").Append(Pct(iv.Plan.Strength));
            if (d.MaxYears > 0) sb.Append(", ").Append(Plural(iv.Plan.Years, "year", "years"));
            if (iv.Plan.Radius > 0) sb.Append(", reach ").Append(iv.Plan.Radius);
            sb.Append("; cost ").Append(F1(iv.Cost)).Append("; ");
            if (d.MaxYears == 0) sb.Append("at once");
            else sb.Append(iv.Ended ? "ended in year " : "in force until year ").Append(World.YearOf(iv.EndSeason));
            sb.Append(FateLine(w, iv));
            sb.Append("; ").Append(iv.ByStoryteller ? "by the storyteller" : "by you");
            return sb.ToString();
        }

        /// <summary>A consequence report: its summary (or a note that nothing is traced yet), then deaths and counts.</summary>
        public static string ReportLine(ConsequenceReport r)
        {
            string summary = string.IsNullOrEmpty(r.Summary) ? "No consequences traced yet." : r.Summary;
            return summary + "\nDeaths " + r.Deaths.ToString("N0", Inv) + "; famines " + r.Famines + ", plagues " + r.Plagues + ", riots " + r.Riots + ", wars " + r.Wars
                + ", migrations " + r.Migrations + ", risings " + r.Risings + ", foundings " + r.Foundings + "; " + r.Direct.Count + " direct and " + r.Indirect.Count + " indirect events";
        }

        /// <summary>An event in the player's voice (EventText.Sentence with playerView): interventions are told as the
        /// player's (or the storyteller's) doing.</summary>
        public static string PlayerVoiceText(StoryIndex x, WorldEvent e, int context = -1) { return EventText.Sentence(x, e, context, playerView: true); }

        // ---------- your hand ----------

        /// <summary>Forget reports and traced roots when the story index changes.</summary>
        void EnsureHand()
        {
            var x = Story;
            if (x == handStory) return;
            handStory = x;
            reports.Clear(); rootCache.Clear();
        }

        /// <summary>The consequence report shown for an intervention (Consequences.Of over the current story index).</summary>
        public ConsequenceReport ReportOf(Intervention iv)
        {
            EnsureHand();
            if (!reports.TryGetValue(iv.Id, out var r)) reports[iv.Id] = r = Consequences.Of(Story, iv);
            return r;
        }

        /// <summary>Whether an event is an intervention or its cause chain reaches one (Consequences.Roots).</summary>
        public bool IsYourHand(WorldEvent e) { return HandOrigin(e.Id) > 0; }

        /// <summary>The intervention (id) an event traces back to: the nearest of Consequences.Roots (the event itself if
        /// it is one), 0 for none.</summary>
        public int HandOrigin(ulong eventId)
        {
            EnsureHand();
            var x = handStory;
            if (x == null || x.InterventionEvents == 0) return 0;
            if (rootCache.TryGetValue(eventId, out int id)) return id;
            var roots = Consequences.Roots(x, eventId);
            var iv = roots.Count > 0 ? PlayerSystem.ByEvent(x.World, roots[0].Id) : null;
            rootCache[eventId] = id = iv != null ? iv.Id : 0;
            return id;
        }

        /// <summary>The chronicle line in player view (the toggle on): interventions in the player's voice, events traced back to one marked.</summary>
        string PlayerChronicleText(StoryIndex x, WorldEvent e, int context)
        {
            return PlayerVoiceText(x, e, context) + (e.Type != WorldEventType.Intervention && IsYourHand(e) ? HandSuffix : "");
        }

        void OnPlayerViewChanged()
        {
            RefreshChronicle(true);
            if (WhyVisible && whyEvent != 0) RenderWhy(whyEvent);
        }

        /// <summary>After Why? is drawn: in player view, a line naming the intervention it traces back to (opening its
        /// Why?), and the lines about events traced back to one marked.</summary>
        void DecorateWhy(ulong eventId)
        {
            whyHandRow = null; whyHandText = ""; whyHandIntervention = 0;
            if (!PlayerView || app.World == null) return;
            var w = app.World;
            int ivId = HandOrigin(eventId);
            if (ivId > 0 && ivId <= w.Player.Interventions.Count)
            {
                var iv = w.Player.Interventions[ivId - 1];
                whyHandIntervention = iv.Id;
                whyHandText = (iv.Event == eventId ? "Your hand: this was " : "Your hand: this traces back to ") + (iv.ByStoryteller ? "the storyteller's " : "your ")
                    + PlayerSystem.Def(iv.Plan.Kind).Name + " " + PlaceLine(w, iv.Plan) + " in year " + World.YearOf(iv.Season) + ".";
                whyHandRow = new Label(whyHandText);
                whyHandRow.AddToClassList("why-line");
                whyHandRow.AddToClassList("your-hand");
                ulong target = iv.Event;
                if (target != eventId)
                {
                    Action open = () => ShowWhy(target);
                    whyHandRow.userData = open;
                    whyHandRow.AddToClassList("link");
                    whyHandRow.AddManipulator(new Clickable(open));
                }
                whyScroll.Insert(0, whyHandRow);
            }
            foreach (var child in whyScroll.Children())
            {
                if (child == whyHandRow || !(child is Label l)) continue;
                var m = EventIdPattern.Match(l.text);
                if (m.Success && ulong.TryParse(m.Groups[1].Value, out ulong id) && HandOrigin(id) > 0) l.AddToClassList("your-hand");
            }
        }

        /// <summary>Click the Why? panel's "your hand" line (opens the intervention's own Why?).</summary>
        public void ClickWhyHand() { if (whyHandRow != null && whyHandRow.userData is Action a) a(); }

        // ---------- plan editing (the editor's controls and the check both call these) ----------

        /// <summary>A click in the list of levers: the plan stands above the list, so show it, or the click seems to do nothing.</summary>
        public void PickLever(LeverKind kind) { SelectLever(kind); ScrollToPlan(); }
        /// <summary>Whether the plan was what the page last scrolled to.</summary>
        public bool PlanRevealed { get { return Revealed == planTitle; } }

        /// <summary>Which end of a lever between two the next click on the map gives: the second (1) once the first is known, as the plan's words ask.</summary>
        static int EndToGive(InterventionPlan p)
        {
            if (p.Kind == LeverKind.Provoke) return p.Polity > 0 && p.OtherPolity <= 0 ? 1 : 0;
            return PlayerSystem.Def(p.Kind).Target == LeverTarget.Link && p.Settlement > 0 && p.Other <= 0 ? 1 : 0;
        }

        /// <summary>A lever with one end keeps nothing of the last lever's other end, which would count as touched too.</summary>
        static void DropOtherEnd(InterventionPlan p)
        {
            if (p.Kind != LeverKind.Provoke) p.OtherPolity = 0;
            if (p.Kind != LeverKind.Provoke && PlayerSystem.Def(p.Kind).Target != LeverTarget.Link) p.Other = 0;
        }

        /// <summary>The lever of the plan (the order itself: picking from the palette stops editing a follow-up).</summary>
        public void SelectLever(LeverKind kind)
        {
            var d = PlayerSystem.Def(kind);
            plan.Kind = kind;
            plan.Years = d.MaxYears == 0 ? 0 : Mathf.Clamp(plan.Years, 1, d.MaxYears);
            plan.Radius = Mathf.Clamp(plan.Radius, 0, d.MaxRadius);
            DropOtherEnd(plan);
            if (d.Target != LeverTarget.Character && plan.Settlement <= 0 && app.SelectedSettlement > 0) plan.Settlement = app.SelectedSettlement;
            if (d.Target == LeverTarget.Polity && plan.Polity <= 0 && app.World != null && SettlementInRange(app.World, plan.Settlement))
                plan.Polity = app.World.Settlements[plan.Settlement - 1].PolityId; // the realm of the town aimed at, as a click on the map gives
            if (d.Target == LeverTarget.Character && plan.Character <= 0 && shownCharacter > 0) plan.Character = shownCharacter;
            if (kind == LeverKind.Vision && plan.Ambition == AmbitionKind.None) plan.Ambition = VisionKinds[0];
            // M15: a prophecy or order starts on famine; an order carries its follow-up (kept while editing other levers).
            if ((kind == LeverKind.Prophecy || kind == LeverKind.Contingency) && plan.Condition == 0) plan.Condition = (int)FateCondition.Famine;
            if (kind == LeverKind.Contingency)
            {
                if (thenDraft == null) { thenDraft = new InterventionPlan { Kind = DefaultThenKind, Years = 1 }; thenOwnTarget = false; }
                plan.Then = thenDraft;
                FollowOrder(thenDraft);
            }
            else plan.Then = null;
            editThen = false;
            linkEnd = EndToGive(plan);
            ShowPlanFields();
            RefreshPlan();
        }

        /// <summary>The target settlement of the plan being edited (the order's, or while EditingThen what follows); a
        /// realm lever takes the settlement's realm. An order's follow-up keeps to the order's place until given its own.</summary>
        public void SetPlanSettlement(int id)
        {
            var e = Edited;
            e.Settlement = id; linkEnd = 1;
            var w = app.World;
            if (w != null && PlayerSystem.Def(e.Kind).Target == LeverTarget.Polity) e.Polity = SettlementInRange(w, id) ? w.Settlements[id - 1].PolityId : 0; // M14: a realm by one of its settlements
            if (e != plan) thenOwnTarget = true;
            else if (plan.Then != null) FollowOrder(plan.Then);
            RefreshPlan();
        }
        public void SetPlanOther(int id)
        {
            var e = Edited;
            e.Other = id; linkEnd = 0;
            var w = app.World;
            if (w != null && SettlementInRange(w, id) && e.Kind == LeverKind.Provoke) e.OtherPolity = w.Settlements[id - 1].PolityId;
            if (e != plan) thenOwnTarget = true;
            RefreshPlan();
        }
        /// <summary>M14: the house a curse falls on (its founder's character id).</summary>
        public void SetPlanHouse(int founder) { Edited.House = founder; RefreshPlan(); }
        /// <summary>M15: an omen's sign (+1 favour, -1 doom; the "Ill omen" toggle).</summary>
        public void SetPlanSign(double sign) { Edited.Sign = sign; RefreshPlan(); }
        /// <summary>M15: what a prophecy foretells or an order waits on (FateCondition code 1-7; the condition dropdown).</summary>
        public void SetPlanCondition(int condition) { plan.Condition = condition; RefreshPlan(); }
        public void SetPlanCharacter(int id)
        {
            var e = Edited;
            e.Character = id; choicesKey = null;
            var w = app.World; // M14: and the house a curse would fall on
            if (w != null && CharacterInRange(w, id)) { var ch = w.CharacterById(id); e.House = ch.HouseId > 0 ? ch.HouseId : 0; }
            RefreshPlan();
        }
        public void SetPlanStrength(double v) { Edited.Strength = v; strengthSlider.SetValueWithoutNotify((float)v); RefreshPlan(); }
        public void SetPlanYears(int v) { Edited.Years = v; yearsSlider.SetValueWithoutNotify(v); RefreshPlan(); }
        public void SetPlanRadius(int v) { Edited.Radius = v; radiusSlider.SetValueWithoutNotify(v); RefreshPlan(); }
        public void SetPlanAmbition(AmbitionKind k) { Edited.Ambition = k; RefreshPlan(); }
        public void SetPlanGrudge(GrudgeTarget kind, int target)
        {
            var e = Edited;
            bool changed = e.GrudgeKind != kind;
            e.GrudgeKind = kind; e.GrudgeTarget = target;
            if (changed) choicesKey = null;
            RefreshPlan();
        }
        public void SetPlanIdea(int idea) { Edited.Idea = idea; RefreshPlan(); }
        public void SetPlanCommodity(int commodity) { Edited.Commodity = commodity; RefreshPlan(); }

        /// <summary>Map selection while the Player tab is open: a settlement lever's target; for a pass, the two ends in turn.</summary>
        void PlayerOnSelection()
        {
            int sel = app.SelectedSettlement;
            if (sel <= 0 || app.World == null) return;
            var e = Edited;
            var d = PlayerSystem.Def(e.Kind);
            if (d.Target == LeverTarget.Character) return;
            if (d.Target == LeverTarget.Link || e.Kind == LeverKind.Provoke)
            {
                if (tab != Tab.Player) return;
                if (linkEnd == 0) SetPlanSettlement(sel); else SetPlanOther(sel);
                return;
            }
            SetPlanSettlement(sel);
        }

        /// <summary>A character opened in the character panel becomes the people levers' target.</summary>
        void PlayerOnCharacter(int id)
        {
            var e = Edited;
            if (id <= 0 || e.Character == id) return;
            e.Character = id;
            var hw = app.World; // M14: a curse falls on the house of whoever is opened
            if (hw != null && CharacterInRange(hw, id)) { var ch = hw.CharacterById(id); e.House = ch.HouseId > 0 ? ch.HouseId : 0; }
            choicesKey = null;
            if (tab == Tab.Player) RefreshPlan();
        }

        void ShowPlanFields()
        {
            if (yearsSlider == null) return;
            var od = PlayerSystem.Def(plan.Kind);
            var e = Edited; // the sliders, targets and extras below are the edited plan's (M15: an order's follow-up while EditingThen)
            var d = PlayerSystem.Def(e.Kind);
            for (int i = 0; i < leverRows.Count; i++) leverRows[i].EnableInClassList("selected", leverKinds[i] == plan.Kind);
            planTitle.text = "Lever: " + od.Name + " (" + CategoryName(od.Category).ToLowerInvariant() + ")" + (e != plan ? "; editing what follows: " + d.Name : "");
            yearsSlider.EnableInClassList("hidden", d.MaxYears == 0);
            if (d.MaxYears > 0) { yearsSlider.highValue = d.MaxYears; yearsSlider.lowValue = 1; yearsSlider.SetValueWithoutNotify(e.Years); }
            radiusSlider.EnableInClassList("hidden", d.MaxRadius == 0);
            if (d.MaxRadius > 0) { radiusSlider.highValue = d.MaxRadius; radiusSlider.lowValue = 0; radiusSlider.SetValueWithoutNotify(e.Radius); }
            strengthSlider.SetValueWithoutNotify((float)e.Strength);
            useSelectionButton.text = d.Target == LeverTarget.Link ? "Selected as one end" : "Use selected";
            useSelectionButton.EnableInClassList("hidden", d.Target == LeverTarget.Character || d.Target == LeverTarget.House);
            otherEndButton.EnableInClassList("hidden", d.Target != LeverTarget.Link && e.Kind != LeverKind.Provoke);
            useCharacterButton.EnableInClassList("hidden", d.Target != LeverTarget.Character && d.Target != LeverTarget.House && e.Kind != LeverKind.Mutiny);
            ambitionDropdown.EnableInClassList("hidden", e.Kind != LeverKind.Vision);
            grudgeKindDropdown.EnableInClassList("hidden", e.Kind != LeverKind.Whisper);
            grudgeTargetDropdown.EnableInClassList("hidden", e.Kind != LeverKind.Whisper);
            ideaDropdown.EnableInClassList("hidden", e.Kind != LeverKind.Inspire);
            commodityDropdown.EnableInClassList("hidden", e.Kind != LeverKind.RevealDeposit && e.Kind != LeverKind.ExhaustDeposit);
            if (commodityDropdown.choices.Count != DepositCommodities.Length + 1) commodityDropdown.choices = CommodityChoices(); // M16: a pack may add commodities
            ShowFateFields();
        }

        /// <summary>Whisper targets (standing polities, or living notables other than the plan's person) and ideas
        /// (most held first, after "a new idea"), refreshed when the world moves on.</summary>
        void RefreshPlanChoices(World w)
        {
            var e = Edited;
            string key = w.GetHashCode() + ":" + w.Season + ":" + w.Chronicle.Count + ":" + e.GrudgeKind + ":" + e.Character + ":" + (e != plan);
            if (key == choicesKey) return;
            choicesKey = key;
            grudgeTargetIds.Clear();
            var names = new List<string>();
            if (e.GrudgeKind == GrudgeTarget.Character)
                foreach (var c in w.Characters.Where(c => c.Alive && c.Id != e.Character).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).Take(WhisperPeopleShown))
                { grudgeTargetIds.Add(c.Id); names.Add(Names.Character(w, c.Id)); }
            else
                foreach (var pol in StandingPolities(w)) { grudgeTargetIds.Add(pol.Id); names.Add(Names.Polity(w, pol.Id)); }
            grudgeTargetDropdown.choices = names;
            ideaIds.Clear();
            var ideas = new List<string> { "a new idea" };
            ideaIds.Add(0);
            foreach (var idea in w.Ideas.Where(i => !i.Extinct).OrderByDescending(i => i.Holders).ThenBy(i => i.Id).Take(InspireIdeasShown)) { ideaIds.Add(idea.Id); ideas.Add(idea.Name); }
            ideaDropdown.choices = ideas;
        }

        void ShowPlanValues(World w)
        {
            var e = Edited;
            grudgeKindDropdown.SetValueWithoutNotify(e.GrudgeKind == GrudgeTarget.Character ? "person" : "polity");
            grudgeTargetDropdown.SetValueWithoutNotify(e.GrudgeTarget > 0 ? GrudgeTargetName(w, e.GrudgeKind, e.GrudgeTarget) ?? "" : "");
            ideaDropdown.SetValueWithoutNotify(e.Idea > 0 && e.Idea <= w.Ideas.Count ? w.IdeaById(e.Idea).Name : "a new idea");
            ambitionDropdown.SetValueWithoutNotify(e.Ambition == AmbitionKind.None ? "" : AmbitionName(e.Ambition));
            commodityDropdown.SetValueWithoutNotify(e.Commodity < 0 || e.Commodity >= Commodities.Count ? "the land decides" : Commodities.Name(e.Commodity));
            ShowFateValues(w);
        }

        /// <summary>Recompute the plan's cost, check, reach and forecast through Core, and show them (reach on the map while the tab is open).</summary>
        public void RefreshPlan()
        {
            var w = app.World;
            if (w == null || costText == null) return;
            RefreshPlanChoices(w);
            ShowPlanValues(w);
            targetText.text = TargetLine(w, plan);
            planCost = PlayerSystem.Cost(w, plan);
            prepaidCost = plan.Kind == LeverKind.Contingency && plan.Then != null ? PlayerSystem.Cost(w, plan.Then) : 0;
            costText.text = CostLine(w, plan);
            planOk = PlayerSystem.Check(w, plan, out planWhy);
            checkText.text = CheckLine(planOk, planWhy);
            checkText.EnableInClassList("refused", !planOk);
            planReach.Clear();
            planForecast = null;
            if (PlanAddressable(w, plan))
            {
                planReach.AddRange(PlayerSystem.Reach(w, plan));
                try { planForecast = PlayerSystem.Preview(w, plan); }
                catch (Exception e) { Debug.LogWarning("[CivSim viewer] forecast failed: " + e.Message); planForecast = null; }
            }
            forecastShown = ForecastLine(w, plan, planForecast);
            forecastText.text = forecastShown;
            if (thenText != null) thenText.text = plan.Kind == LeverKind.Contingency ? ThenLine(w, plan) : "";
            actButton.SetEnabled(planOk && !app.Generating);
            ShowReachOnMap();
        }

        void ShowReachOnMap()
        {
            var map = app.Map;
            if (map == null || app.World == null) return;
            var want = tab == Tab.Player && BookOpen ? planReach : (IReadOnlyList<int>)Array.Empty<int>();
            if (map.ReachShown.SequenceEqual(want) && map.ReachAllowed == planOk) return;
            map.ReachShown.Clear();
            map.ReachShown.AddRange(want);
            map.ReachAllowed = planOk;
            map.Refresh(app.World, app.SelectedSettlement);
        }

        /// <summary>Carry out the plan now through PlayerSystem.Apply (ViewerApp.Act, between seasons). Returns the
        /// intervention, or null if Core refused it (nothing changes then).</summary>
        public Intervention Act()
        {
            var w = app.World;
            if (w == null) return null;
            bool ok = PlayerSystem.Check(w, plan, out string why);
            var iv = ok ? app.Act(plan) : null;
            actShown = iv != null ? "Done: " + InterventionLine(w, iv) : "Refused: " + (why ?? (app.Generating ? "a world is being built" : "not now"));
            actText.text = actShown;
            if (iv != null) expandedIntervention = iv.Id;
            playerKey = null;
            RefreshAll();
            return iv;
        }

        public void SetStoryteller(StorytellerMode mode) { app.SetStoryteller(mode); playerKey = null; RefreshAll(); }

        void StartSelectedScenario()
        {
            int i = scenarioDropdown.index;
            if (i < 0 || i >= ScenarioCatalogue.Count) return;
            app.StartScenario(ScenarioCatalogue[i].Id);
            playerKey = null;
            RefreshAll();
        }

        /// <summary>Start the scenario at index i of the catalogue (as the Start button does); false if Core refused or has none.</summary>
        public bool StartScenario(int i)
        {
            if (i < 0 || i >= ScenarioCatalogue.Count) return false;
            scenarioDropdown.index = i;
            bool started = app.StartScenario(ScenarioCatalogue[i].Id);
            playerKey = null;
            RefreshAll();
            return started;
        }

        // ---------- the tab ----------

        void RefreshPlayerTab(bool force)
        {
            RefreshSaves();
            var w = app.World;
            if (w == null) return;
            var ps = w.Player;
            string key = w.GetHashCode() + ":" + w.Season + ":" + w.Chronicle.Count + ":" + ps.Interventions.Count + ":" + ps.Influence + ":" + ps.Storyteller + ":"
                + (ps.Scenario != null ? ps.Scenario.Id + ps.Scenario.Score + ps.Scenario.Outcome + ps.Scenario.Progress : "-") + ":" + expandedIntervention;
            if (!force && key == playerKey) return;
            playerKey = key;
            int inForce = ps.Interventions.Count(iv => !iv.Ended);
            playerHeader.text = "You are an unseen force: no one in the world knows you. " + Plural(ps.Interventions.Count, "intervention", "interventions") + " so far, "
                + inForce + " in force. Pick a lever, aim it (click the map; open a person for people levers), then Act.";
            influenceText.text = InfluenceLine(w);
            influenceFill.style.width = Length.Percent(ps.InfluenceMax > 0 ? 100f * Mathf.Clamp01((float)(ps.Influence / ps.InfluenceMax)) : 0f);
            for (int i = 0; i < 4; i++) storytellerButtons[i].EnableInClassList("selected", (int)ps.Storyteller == i);
            string considering = StorytellerPlanLine(w);
            storytellerText.text = StorytellerLine(w) + (considering.Length > 0 ? "\n" + considering : "");
            RefreshScenario();
            RefreshPlan();
            RefreshInterventionList(w);
        }

        void RefreshScenario()
        {
            var w = app.World;
            if (w == null) return;
            var cat = ScenarioCatalogue;
            var names = cat.Select(d => d.Name).ToList();
            if (!scenarioDropdown.choices.SequenceEqual(names))
            {
                int keep = scenarioDropdown.index;
                scenarioDropdown.choices = names;
                scenarioDropdown.SetValueWithoutNotify(names.Count == 0 ? "" : names[Mathf.Clamp(keep, 0, names.Count - 1)]);
            }
            // M19: while a scenario is in play the picker shows it (a new game starts one before the choices are filled).
            var playing = w.Player.Scenario != null ? cat.FirstOrDefault(d => d.Id == w.Player.Scenario.Id) : null;
            if (playing != null && scenarioDropdown.value != playing.Name) scenarioDropdown.SetValueWithoutNotify(playing.Name);
            bool any = cat.Count > 0;
            scenarioDropdown.EnableInClassList("hidden", !any);
            scenarioStartButton.EnableInClassList("hidden", !any);
            int sel = scenarioDropdown.index;
            var picked = any && sel >= 0 && sel < cat.Count ? cat[sel] : null;
            scenarioStartButton.SetEnabled(picked != null && w.Player.Scenario == null && Scenarios.Available(w, picked.Id, out _));
            scenarioText.text = (any ? "" : "No scenarios in this build.\n") + ScenarioLine(w, picked);
        }

        /// <summary>The interventions shown: newest first, at most InterventionsShown.</summary>
        public static List<Intervention> InterventionsListed(World w)
        {
            var l = new List<Intervention>();
            for (int i = w.Player.Interventions.Count - 1; i >= 0 && l.Count < InterventionsShown; i--) l.Add(w.Player.Interventions[i]);
            return l;
        }

        void RefreshInterventionList(World w)
        {
            interventionList.Clear();
            interventionIds.Clear(); interventionRows.Clear(); reportTexts.Clear(); reportEventIds.Clear(); reportEventRows.Clear();
            var all = w.Player.Interventions;
            if (all.Count == 0) { AddInterventionNote("None yet."); return; }
            var x = Story;
            var listed = InterventionsListed(w);
            if (all.Count > listed.Count) AddInterventionNote("The newest " + listed.Count + " of " + all.Count + ":");
            foreach (var iv in listed)
            {
                var d = PlayerSystem.Def(iv.Plan.Kind);
                var row = new Label(InterventionLine(w, iv));
                row.AddToClassList("tech-row");
                row.AddToClassList("intervention-row");
                row.style.borderLeftColor = MapView.CategoryColor(d.Category);
                row.EnableInClassList("inactive", iv.Ended);
                int id = iv.Id;
                MakeLink(row, () => ClickIntervention(id));
                interventionList.Add(row);
                interventionIds.Add(iv.Id); interventionRows.Add(row);
                var report = ReportOf(iv);
                string text = ReportLine(report);
                reportTexts.Add(text);
                var rl = new Label(text);
                rl.AddToClassList("tech-row");
                rl.AddToClassList("report-text");
                interventionList.Add(rl);
                if (iv.Id != expandedIntervention) continue;
                AddReportEvent(x, x.Event(iv.Event), "the intervention: ");
                if (report.Direct.Count > 0) AddInterventionNote("Directly (" + report.Direct.Count + (report.Direct.Count > ReportDirectShown ? ", first " + ReportDirectShown + " shown" : "") + "):");
                foreach (var e in report.Direct.Take(ReportDirectShown)) AddReportEvent(x, e, "");
                if (report.Indirect.Count > 0) AddInterventionNote("Further on (" + report.Indirect.Count + (report.Indirect.Count > ReportIndirectShown ? ", first " + ReportIndirectShown + " shown" : "") + "):");
                foreach (var e in report.Indirect.Take(ReportIndirectShown)) AddReportEvent(x, e, "");
            }
        }

        void AddReportEvent(StoryIndex x, WorldEvent e, string prefix)
        {
            if (e == null) return;
            ulong id = e.Id;
            var row = new Label("    " + prefix + "Y" + World.YearOf(e.Season) + " " + SeasonNames[World.SeasonOfYear(e.Season)] + "  "
                + (e.Type == WorldEventType.Intervention ? PlayerVoiceText(x, e) : EventText.Sentence(x, e)));
            row.AddToClassList("tech-row");
            row.AddToClassList("your-hand");
            MakeLink(row, () => ShowWhy(id));
            interventionList.Add(row);
            reportEventIds.Add(id); reportEventRows.Add(row);
        }

        void AddInterventionNote(string text)
        {
            var l = new Label(text);
            l.AddToClassList("tech-row");
            l.AddToClassList("mind-note");
            interventionList.Add(l);
        }

        /// <summary>Click intervention row: open (or close) its report and show its Why?.</summary>
        public void ClickIntervention(int id)
        {
            var w = app.World;
            if (w == null || id <= 0 || id > w.Player.Interventions.Count) return;
            expandedIntervention = expandedIntervention == id ? 0 : id;
            if (expandedIntervention == id) ShowWhy(w.Player.Interventions[id - 1].Event);
            RefreshPlayerTab(true);
        }

        public void ClickInterventionRow(int i) { ((Action)interventionRows[i].userData)(); }
        public void ClickReportEvent(int i) { ((Action)reportEventRows[i].userData)(); }

        public void ScrollToInterventions() { Reveal(playerScroll, interventionList.childCount > 0 ? interventionList[0] : (VisualElement)interventionList); }
        /// <summary>Act first, then the plan's first line: where both fit, both are in sight, and where they don't, the plan starts at the top.</summary>
        public void ScrollToPlan() { Reveal(playerScroll, actButton); Reveal(playerScroll, planTitle); }

        // ---------- history ----------

        static Color InfluenceColor { get { return Skins.Palette.LineInfluence; } }
        static Color PoolColor { get { return Skins.Palette.LinePool; } }
        static Color HandDeathColor { get { return Skins.Palette.LineHandDeaths; } }
        static Color ScoreColor { get { return Skins.Palette.LineScore; } }

        void BuildPlayerCharts(VisualElement parent)
        {
            influenceChart = AddChart("Influence: yours and the storyteller's pool", parent);
            interventionsChart = AddChart("Interventions per year by lever group (yours and the storyteller's)", parent);
            handDeathsChart = AddChart("Deaths in events traced back to your interventions (running total, each event once)", parent);
            scenarioChart = AddChart("Scenario score and progress (%), from the scenario's own record", parent);
        }

        void RefreshPlayerHistory(HistoryRecorder h, int n, Func<int, int> year)
        {
            influenceChart.SetLines(n, year, new[] { L("influence", InfluenceColor, i => h.Influence[i]), L("storyteller", PoolColor, i => h.StorytellerPool[i]) });
            var lines = new List<LineChart.Line>();
            for (int c = 0; c < h.Interventions.Length; c++)
            {
                var series = h.Interventions[c];
                lines.Add(L(((LeverCategory)c).ToString().ToLowerInvariant(), MapView.CategoryColors[c], i => h.PerYear(series, i)));
            }
            interventionsChart.SetLines(n, year, lines);
            handDeathsChart.SetLines(n, year, new[] { L("dead", HandDeathColor, i => h.InterventionDeaths[i]) });
            var st = app.World != null ? app.World.Player.Scenario : null;
            if (st == null) scenarioChart.SetLines(0, year, new LineChart.Line[0]);
            else
            {
                var rec = st.History;
                scenarioChart.SetLines(rec.Count, i => World.YearOf(rec[i].Season), new[]
                {
                    L("score", ScoreColor, i => (float)rec[i].Score),
                    L("progress", InfluenceColor, i => 100f * (float)rec[i].Progress),
                });
            }
        }

        public void ScrollHistoryToPlayer() { Reveal(historyScroll, scenarioChart.ReadoutLabel); }
    }
}
