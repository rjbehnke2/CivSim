using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The game loop around the viewer (M19). The start screen (ShowMenu): the title, a tagline, Continue (the newest of
    /// the manual save and the autosave; hidden when there is none), New game, Load, How to play (the guide) and Quit,
    /// beside a backdrop world that runs slowly. New game: eight cards, the seven scenarios (a goal in plain words and a
    /// difficulty word from the M18 playtest) and Free play, and an optional seed; Start builds the world on a worker
    /// (ViewerApp.NewGameAsync, trying the next seeds when the scenario has no place), then opens the Player tab, selects
    /// the scenario's town and starts the clock, with a first hint. In a game, Esc (or the top bar's Menu button) opens
    /// the pause menu, which stops the clock and restores it on Resume; it holds Save, Load, How to play, New game, Main
    /// menu, Quit and the world's seed with the old "New world" control. When the scenario is won or lost a banner runs
    /// across the top (the clock keeps going); a loaded save whose scenario already ended gets a note instead.
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>
        /// How often the world wins each scenario with no player: the M18 playtest after both merges, 24 seeds, wins with
        /// no player (docs/DESIGN.md section 6.29: "flame 62/62, unite 8/17, dark age 50/54, city 8/62, peace 38/46,
        /// dynasty 25/71, feed 46/62", no player / greedy bot). Redo this table when the playtest is rerun.
        /// One land: 186 worlds under rules 5 (6.42).
        /// </summary>
        public static readonly IReadOnlyDictionary<string, int> NoPlayerWinPct = new Dictionary<string, int>
        {
            { Scenarios.Flame, 62 }, { Scenarios.Unite, 28 }, { Scenarios.DarkAge, 50 }, { Scenarios.City, 8 },
            { Scenarios.Peace, 38 }, { Scenarios.Dynasty, 25 }, { Scenarios.Feed, 46 },
        };

        /// <summary>The Free play card's id (no scenario).</summary>
        public const string FreePlayId = "free";
        public const string FirstHint = "Click a town on the map, choose a way to lend a hand on its card, then Act.";
        public const string ShapingText = "Shaping the world...";

        VisualElement viewerRoot, menuPanel, menuMain, menuNewGame, menuLoad, menuLoadList, menuHistory, menuHistoryList, menuCards, menuCardRow, pauseLayer, pauseMain, pauseLoad, pauseLoadList, pauseSave, pauseSaveList, outcomeBanner, hintBar;
        ScrollView gameCards;
        Button menuButton, menuContinueButton, menuQuitButton, newGameStartButton, pauseQuitButton;
        Label menuContinueNote, menuStatus, menuBackdropNote, gameCardDetail, newGameStatus, menuLoadStatus, menuHistoryTotals, pauseInfo, pauseStatus, outcomeTitle, outcomeText, hintText;
        TextField newGameSeedField;
        readonly List<string> cardIds = new List<string>();
        readonly List<Button> cardButtons = new List<Button>();
        int selectedCard = -1;
        bool pauseWasPlaying;
        ScenarioState seenScenario;
        int seenOutcome;
        bool adoptOutcome = true;
        bool hintIsFirst;
        int hintPlayerActs;
        int escapeFrame = -1;
        int backdropYear = int.MinValue;
        readonly Dictionary<string, (DateTime when, string text)> saveSummaries = new Dictionary<string, (DateTime, string)>();

        // ---------- what the check reads ----------

        /// <summary>The start screen (any of its pages) is open.</summary>
        public bool MenuShown { get { return menuPanel != null && !menuPanel.ClassListContains("hidden"); } }
        /// <summary>"main", "newgame", "load", "history" or "cards".</summary>
        public string MenuPage { get { return !menuNewGame.ClassListContains("hidden") ? "newgame" : !menuLoad.ClassListContains("hidden") ? "load" : !menuHistory.ClassListContains("hidden") ? "history" : !menuCards.ClassListContains("hidden") ? "cards" : "main"; } }
        public void ScrollCards(float to) { Q<ScrollView>("menuCardScroll").scrollOffset = new Vector2(0, to); }
        /// <summary>The sample cards on show (only while their page is open: each holds a texture).</summary>
        public IReadOnlyList<CardView> CardsShown { get { return menuCardRow.Children().OfType<CardView>().ToList(); } }
        /// <summary>The history page: its totals, then each game.</summary>
        public IEnumerable<string> HistoryTexts { get { yield return menuHistoryTotals.text; foreach (var row in menuHistoryList.Children()) yield return string.Join("\n", row.Query<Label>().ToList().Select(l => l.text)); } }
        public bool ContinueShown { get { return !menuContinueButton.ClassListContains("hidden"); } }
        public string ContinueNoteText { get { return menuContinueNote.text; } }
        public bool QuitShown { get { return !menuQuitButton.ClassListContains("hidden"); } }
        public string MenuStatusText { get { return menuStatus.text; } }
        public IReadOnlyList<string> GameCardIds { get { return cardIds; } }
        public IEnumerable<string> GameCardTexts { get { foreach (var b in cardButtons) yield return string.Join("\n", b.Children().OfType<Label>().Select(l => l.text)); } }
        public int SelectedGameCard { get { return selectedCard; } }
        public string GameCardDetailText { get { return gameCardDetail.text; } }
        public string NewGameStatusText { get { return newGameStatus.text; } }
        public bool NewGameStartEnabled { get { return newGameStartButton.enabledSelf; } }
        /// <summary>The rows of the save or load list last opened, or its one note when it has none.</summary>
        public IEnumerable<string> LoadRowTexts { get { return saveRows.Count > 0 ? saveRows.Select(r => r.Main.text) : new[] { NoSavesText }; } }
        public bool PauseShown { get { return pauseLayer != null && !pauseLayer.ClassListContains("hidden"); } }
        public bool PauseLoadShown { get { return !pauseLoad.ClassListContains("hidden"); } }
        public bool PauseSaveShown { get { return !pauseSave.ClassListContains("hidden"); } }
        public string PauseInfoText { get { return pauseInfo.text; } }
        public string PauseStatusText { get { return pauseStatus.text; } }
        public bool BannerShown { get { return !outcomeBanner.ClassListContains("hidden"); } }
        public bool BannerWon { get { return outcomeBanner.ClassListContains("won"); } }
        public string BannerTitleText { get { return outcomeTitle.text; } }
        public string BannerText { get { return outcomeText.text; } }
        public bool HintShown { get { return !hintBar.ClassListContains("hidden"); } }
        public string HintText { get { return hintText.text; } }
        /// <summary>The side panels and the top bar are hidden (the start screen's layout).</summary>
        public bool PanelsHidden { get { return viewerRoot.ClassListContains("menu-open"); } }

        // ---------- building ----------

        void InitMenu()
        {
            viewerRoot = Q<VisualElement>("viewerRoot");
            menuPanel = Q<VisualElement>("menuPanel");
            menuMain = Q<VisualElement>("menuMain");
            menuNewGame = Q<VisualElement>("menuNewGame");
            menuLoad = Q<VisualElement>("menuLoad");
            menuLoadList = Q<VisualElement>("menuLoadList");
            menuHistory = Q<VisualElement>("menuHistory");
            menuHistoryList = Q<VisualElement>("menuHistoryList");
            menuCards = Q<VisualElement>("menuCards");
            menuCardRow = Q<VisualElement>("menuCardRow");
            menuHistoryTotals = Q<Label>("menuHistoryTotals");
            pauseLayer = Q<VisualElement>("pauseLayer");
            pauseMain = Q<VisualElement>("pauseMain");
            pauseLoad = Q<VisualElement>("pauseLoad");
            pauseLoadList = Q<VisualElement>("pauseLoadList");
            pauseSave = Q<VisualElement>("pauseSave");
            pauseSaveList = Q<VisualElement>("pauseSaveList");
            outcomeBanner = Q<VisualElement>("outcomeBanner");
            hintBar = Q<VisualElement>("hintBar");
            gameCards = Q<ScrollView>("gameCards");
            gameCards.contentContainer.style.flexDirection = FlexDirection.Row; // cards in rows of four
            gameCards.contentContainer.style.flexWrap = Wrap.Wrap;
            menuContinueNote = Q<Label>("menuContinueNote");
            menuStatus = Q<Label>("menuStatus");
            menuBackdropNote = Q<Label>("menuBackdropNote");
            gameCardDetail = Q<Label>("gameCardDetail");
            newGameStatus = Q<Label>("newGameStatus");
            menuLoadStatus = Q<Label>("menuLoadStatus");
            pauseInfo = Q<Label>("pauseInfo");
            pauseStatus = Q<Label>("pauseStatus");
            outcomeTitle = Q<Label>("outcomeTitle");
            outcomeText = Q<Label>("outcomeText");
            hintText = Q<Label>("hintText");
            newGameSeedField = Q<TextField>("newGameSeedField");

            menuButton = On("menuButton", ShowPause);
            menuContinueButton = On("menuContinueButton", () => ClickContinue());
            On("menuNewGameButton", ShowNewGame);
            On("menuLoadButton", ShowLoadPage);
            On("menuHistoryButton", ShowHistoryPage);
            On("menuHistoryBackButton", () => ShowMenuPage("main"));
            On("menuCardsButton", () => ShowMenuPage("cards"));
            On("menuCardsBackButton", () => ShowMenuPage("main"));
            On("menuGuideButton", () => ShowGuide());
            menuQuitButton = On("menuQuitButton", () => app.QuitGame());
            newGameStartButton = On("newGameStartButton", () => StartNewGame(newGameSeedField.value));
            On("newGameBackButton", () => ShowMenuPage("main"));
            On("menuLoadBackButton", () => ShowMenuPage("main"));

            On("pauseResumeButton", () => HidePause());
            On("pauseSaveButton", ShowPauseSave);
            On("pauseNewSaveButton", ClickNewSave);
            On("pauseSaveBackButton", ShowPauseMain);
            On("pauseLoadButton", ShowPauseLoad);
            On("pauseLoadBackButton", ShowPauseMain);
            On("pauseGuideButton", () => ShowGuide());
            On("pauseNewGameButton", () => { HidePause(false); app.LeaveGame(); ShowMenu(); ShowNewGame(); });
            On("pauseMainMenuButton", ClickMainMenu);
            pauseQuitButton = On("pauseQuitButton", () => app.QuitGame());
            newWorldButton.clicked += () => HidePause(false); // the old control, now in the pause menu: a fresh world, no goal

            On("outcomeNewGameButton", ClickBannerNewGame);
            On("outcomeDismissButton", ClickBannerPlayOn);
            On("hintCloseButton", HideHint);

            // Esc: every key press in the panel passes the panel's own root first (trickle down), whatever has focus.
            if (root.panel != null) ListenForEscape(root.panel.visualTree);
            root.RegisterCallback<AttachToPanelEvent>(e => ListenForEscape(e.destinationPanel.visualTree));
            BuildGameCards();
        }

        readonly Dictionary<string, Action> menuActions = new Dictionary<string, Action>();

        Button On(string name, Action a)
        {
            var b = Q<Button>(name);
            b.clicked += a;
            menuActions[name] = a;
            return b;
        }

        /// <summary>Do what the named menu button does (the check; a cloned tree has no panel to click in).</summary>
        public void ClickMenuButton(string name) { if (menuActions.TryGetValue(name, out var a)) a(); else throw new ArgumentException("no menu button " + name); }

        void ListenForEscape(VisualElement target)
        {
            target.RegisterCallback<KeyDownEvent>(OnEscapeKey, TrickleDown.TrickleDown);
            target.RegisterCallback<NavigationCancelEvent>(OnEscapeNavigation, TrickleDown.TrickleDown);
        }

        void OnEscapeKey(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Escape) return;
            EscapeOnce();
            e.StopPropagation();
        }

        void OnEscapeNavigation(NavigationCancelEvent e) { EscapeOnce(); e.StopPropagation(); }

        // A press can arrive as both a key and a navigation cancel: act once a frame.
        void EscapeOnce()
        {
            if (Time.frameCount == escapeFrame) return;
            escapeFrame = Time.frameCount;
            OnEscape();
        }

        // ---------- the cards ----------

        /// <summary>The goal in a sentence, in plain words, with the span from the parameters.</summary>
        public static string CardGoal(string id, SimParams p)
        {
            int y = id == FreePlayId ? 0 : Scenarios.Years(p, id);
            switch (id)
            {
                case Scenarios.Flame: return "Help a small faith survive " + y + " years and become the faith of " + p.ScenarioFlameTowns + " towns or more.";
                case Scenarios.Unite: return "Help the largest realm grow until it rules " + Pct(p.ScenarioUniteShare) + " of all towns, and keep it the largest for " + p.ScenarioUniteHoldYears + " years, within " + y + ".";
                case Scenarios.DarkAge: return "Keep a land of learning from forgetting what it knows, for " + y + " years.";
                case Scenarios.City: return "Help the biggest town grow into a great city within " + y + " years.";
                case Scenarios.Peace: return "Keep one land out of war for " + y + " years.";
                case Scenarios.Dynasty: return "Keep one ruling house on a throne for " + y + " years.";
                case Scenarios.Feed: return "Make famine rare in a hungry land for " + y + " years.";
                case FreePlayId: return "No goal. Watch a history unfold, and lend a hand when you like.";
                default: var d = Scenarios.Def(id); return d != null ? ScenarioWords(d) : "";
            }
        }

        /// <summary>Gentle (the world wins half the time or more on its own), Fair (a quarter or more), Hard; "No goal" for free play.</summary>
        public static string Difficulty(string id)
        {
            if (!NoPlayerWinPct.TryGetValue(id, out int pct)) return "No goal";
            return pct >= 50 ? "Gentle" : pct >= 25 ? "Fair" : "Hard";
        }

        /// <summary>"Left to itself, the world does this in 62% of games." ("" for free play.)</summary>
        public static string OddsLine(string id)
        {
            return NoPlayerWinPct.TryGetValue(id, out int pct) ? "Left to itself, the world does this in " + pct + "% of games." : "";
        }

        public static string CardName(string id) { return id == FreePlayId ? "Free play" : Scenarios.Def(id).Name; }

        void BuildGameCards()
        {
            var p = app.World != null ? app.World.Params : new SimParams();
            gameCards.Clear();
            cardIds.Clear(); cardButtons.Clear();
            var ids = Scenarios.All.Select(d => d.Id).Concat(new[] { FreePlayId }).ToList();
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                int index = i;
                var b = new Button(() => SelectGameCard(index)) { text = "" };
                b.AddToClassList("game-card");
                var name = new Label(CardName(id)); name.AddToClassList("game-card-name");
                var goal = new Label(CardGoal(id, p)); goal.AddToClassList("game-card-goal");
                string diff = Difficulty(id);
                var level = new Label(diff); level.AddToClassList("game-card-difficulty"); level.AddToClassList(id == FreePlayId ? "free" : diff.ToLowerInvariant());
                foreach (var l in new[] { name, goal, level }) { l.pickingMode = PickingMode.Ignore; b.Add(l); }
                gameCards.Add(b);
                cardIds.Add(id); cardButtons.Add(b);
            }
            SelectGameCard(selectedCard >= 0 && selectedCard < cardIds.Count ? selectedCard : 0);
        }

        public void SelectGameCard(int i)
        {
            if (i < 0 || i >= cardIds.Count) return;
            selectedCard = i;
            for (int k = 0; k < cardButtons.Count; k++) cardButtons[k].EnableInClassList("selected", k == i);
            string id = cardIds[i];
            var p = app.World != null ? app.World.Params : new SimParams();
            gameCardDetail.text = CardName(id) + ": " + CardGoal(id, p) + (id == FreePlayId ? "" : " " + Difficulty(id) + ". " + OddsLine(id));
        }

        /// <summary>Start the selected card's game (the Start button): the seed typed, or one from the clock when blank.
        /// False (with a message) if the seed is not a number or a world is already being built.</summary>
        public bool StartNewGame(string seedText)
        {
            if (selectedCard < 0) return false;
            ulong seed;
            string t = (seedText ?? "").Trim();
            if (t.Length == 0) seed = ViewerApp.ClockSeed();
            else if (!ulong.TryParse(t, System.Globalization.NumberStyles.Integer, Inv, out seed)) { newGameStatus.text = "The seed must be a whole number, or blank for a random world."; return false; }
            string id = cardIds[selectedCard];
            if (!app.NewGameAsync(id == FreePlayId ? null : id, seed)) { newGameStatus.text = "A world is already being shaped; wait a moment."; return false; }
            newGameStatus.text = ShapingText;
            newGameStartButton.SetEnabled(false);
            return true;
        }

        /// <summary>ViewerApp.StartGame is done: leave the start screen for the Player tab, the scenario's town selected
        /// and shown in the map mode that fits it, the clock running, and the first hint.</summary>
        public void OnGameStarted(string scenarioId, bool started)
        {
            newGameStartButton.SetEnabled(true);
            newGameStatus.text = "";
            HideMenu();
            HidePause(false);
            var w = app.World;
            var st = w.Player.Scenario;
            SetMapMode(ScenarioMapMode(st != null ? st.Id : null));
            if (st != null) scenarioDropdown.SetValueWithoutNotify(Scenarios.Def(st.Id).Name); // the Player tab's picker shows the goal being played
            SelectTab(Tab.Player);
            CloseBook(); // the map first: the town's card has a few levers, and the way to the rest
            int focus = ViewerApp.ScenarioFocus(w, st);
            if (focus > 0) app.Select(focus);
            SyncClockControls();
            ShowHint(scenarioId != null && !started ? "That goal could not start in this world; it runs free. " + FirstHint : FirstHint, true);
            playerKey = null;
            RefreshAll();
        }

        public void OnGameFailed(string why)
        {
            newGameStartButton.SetEnabled(true);
            newWorldButton.SetEnabled(true);
            newGameStatus.text = why ?? "No world could be shaped for that goal.";
            if (MenuShown && !app.InGame) PlayBackdrop();
            RefreshControls();
        }

        /// <summary>A save was loaded as the game (Continue, Load): back to the Player tab with the clock running.</summary>
        public void OnGameLoaded(string path)
        {
            HideMenu();
            HidePause(false);
            var loaded = app.World.Player.Scenario;
            if (loaded != null && Scenarios.Def(loaded.Id) != null) scenarioDropdown.SetValueWithoutNotify(Scenarios.Def(loaded.Id).Name);
            SelectTab(Tab.Player);
            CloseBook();
            SyncClockControls();
            CheckOutcome(); // an ended scenario gets its note here
            if (!HintShown) ShowHint("Loaded " + SaveKind(path).ToLowerInvariant() + ": year " + app.World.Year + ". Press Esc for the menu.", false);
            playerKey = null;
            RefreshAll();
        }

        /// <summary>The map mode that shows a scenario best.</summary>
        public static MapView.MapMode ScenarioMapMode(string id)
        {
            switch (id)
            {
                case Scenarios.Flame: return MapView.MapMode.Faith;
                case Scenarios.Unite: case Scenarios.Dynasty: return MapView.MapMode.Polity;
                case Scenarios.DarkAge: return MapView.MapMode.Technology;
                case Scenarios.Peace: return MapView.MapMode.Wars;
                default: return MapView.MapMode.State;
            }
        }

        // ---------- the start screen ----------

        /// <summary>Open the start screen (its main page) beside the backdrop world, which runs at BackdropSpeed.</summary>
        public void ShowMenu()
        {
            HidePause(false);
            viewerRoot.AddToClassList("menu-open");
            menuPanel.RemoveFromClassList("hidden");
            ShowMenuPage("main");
            PlayBackdrop();
        }

        public void HideMenu()
        {
            viewerRoot.RemoveFromClassList("menu-open");
            menuPanel.AddToClassList("hidden");
            menuPanel.RemoveFromClassList("wide");
            menuPanel.RemoveFromClassList("cards");
            menuCardRow.Clear();
        }

        public void ShowNewGame() { if (!MenuShown) ShowMenu(); ShowMenuPage("newgame"); }
        public void ShowLoadPage() { if (!MenuShown) ShowMenu(); ShowMenuPage("load"); }
        public void ShowHistoryPage() { if (!MenuShown) ShowMenu(); ShowMenuPage("history"); }

        void ShowMenuPage(string page)
        {
            menuMain.EnableInClassList("hidden", page != "main");
            menuNewGame.EnableInClassList("hidden", page != "newgame");
            menuLoad.EnableInClassList("hidden", page != "load");
            menuHistory.EnableInClassList("hidden", page != "history");
            menuCards.EnableInClassList("hidden", page != "cards");
            menuPanel.EnableInClassList("cards", page == "cards");
            menuCardRow.Clear();
            if (page == "cards") ScrollCards(0);
            if (page == "cards") foreach (var card in CardView.Samples) menuCardRow.Add(new CardView(card));
            menuPanel.EnableInClassList("wide", page == "newgame");
            menuStatus.text = "";
            if (page == "main") RefreshMenuMain();
            if (page == "newgame") { BuildGameCards(); newGameStartButton.SetEnabled(!app.Generating); if (!app.Generating) newGameStatus.text = ""; }
            if (page == "load") { menuLoadStatus.text = ""; FillLoadList(menuLoadList, menuLoadStatus); }
            if (page == "history") FillHistory();
        }

        readonly List<GameRecord> historyRows = new List<GameRecord>();

        /// <summary>"3 won, 1 lost.", then a line for each goal played, in the cards' order: "The great city: 2 won, 1 lost, best score 74".</summary>
        public static string HistoryTotals(IReadOnlyList<GameRecord> games)
        {
            string Tally(IEnumerable<GameRecord> of) { return of.Count(g => g.Won) + " won, " + of.Count(g => !g.Won) + " lost"; }
            var order = Scenarios.All.Select(d => d.Id).ToList();
            var goals = games.GroupBy(g => g.Scenario).OrderBy(g => order.IndexOf(g.Key) < 0 ? order.Count : order.IndexOf(g.Key));
            return Tally(games) + "." + string.Concat(goals.Select(g => "\n" + g.Last().Goal + ": " + Tally(g) + ", best score " + g.Max(r => r.Score).ToString("F0", Inv)));
        }

        /// <summary>Play the n-th listed game's world again: a new game with its goal and seed, shaped on the New game page.</summary>
        public bool PlayAgain(int n)
        {
            if (n < 0 || n >= historyRows.Count) return false;
            var g = historyRows[n];
            int card = cardIds.IndexOf(g.Scenario);
            if (card < 0) return false;
            ShowNewGame();
            SelectGameCard(card);
            return StartNewGame(g.Seed.ToString(Inv));
        }

        /// <summary>The finished games, the latest first, under the totals.</summary>
        void FillHistory()
        {
            var games = GameHistory.Load();
            menuHistoryTotals.text = games.Count == 0 ? "No finished games yet. A game is listed here when its goal is won or lost." : HistoryTotals(games);
            menuHistoryList.Clear(); historyRows.Clear();
            for (int i = games.Count - 1; i >= 0; i--)
            {
                var g = games[i];
                var row = new VisualElement(); row.AddToClassList("history-row");
                var result = new Label((g.Won ? "Won: " : "Lost: ") + g.Goal + ", score " + g.Score.ToString("F0", Inv));
                result.AddToClassList("history-result"); result.AddToClassList(g.Won ? "won" : "lost");
                var details = new Label((string.IsNullOrEmpty(g.About) ? "" : Cap(g.About) + ". ") + g.Difficulty + ", year " + g.Year + ", seed " + g.Seed + " (" + g.Ended.ToString("d MMM yyyy", Inv) + ")");
                details.AddToClassList("menu-note");
                var words = new VisualElement(); words.AddToClassList("history-words");
                words.Add(result); words.Add(details);
                row.Add(words);
                int n = historyRows.Count;
                historyRows.Add(g);
                if (cardIds.Contains(g.Scenario))
                {
                    var again = new Button(() => PlayAgain(n)) { text = "Play again", tooltip = "A new game with this goal in this world" };
                    again.AddToClassList("delete-button"); again.AddToClassList("again-button");
                    row.Add(again);
                }
                menuHistoryList.Add(row);
            }
        }

        void RefreshMenuMain()
        {
            bool saving = app.Autosaving && Application.isPlaying; // the game just left: OnAutosaved comes back here
            string newest = saving ? null : ViewerApp.NewestSave();
            menuContinueButton.EnableInClassList("hidden", newest == null && !saving);
            menuContinueNote.EnableInClassList("hidden", newest == null && !saving);
            menuContinueNote.text = newest != null ? SaveSummary(newest) : saving ? "Saving your game..." : "";
            menuQuitButton.EnableInClassList("hidden", Application.isEditor);
            backdropYear = int.MinValue;
            RefreshBackdropNote();
        }

        void RefreshBackdropNote()
        {
            var w = app.World;
            int year = w != null && !app.Generating ? w.Year : int.MinValue + 1;
            if (year == backdropYear) return;
            backdropYear = year;
            if (w == null || app.Generating) { menuBackdropNote.text = "A world is taking shape..."; return; }
            int towns = 0;
            foreach (var s in w.Settlements) if (s.Alive) towns++;
            menuBackdropNote.text = "Beside this menu, a world of " + towns + " towns lives out its own history: year " + w.Year + ".";
        }

        void PlayBackdrop()
        {
            if (app.World == null || app.Generating || app.InGame) return;
            app.Clock.FastForward = false;
            app.Clock.SeasonsPerSecond = ViewerApp.BackdropSpeed;
            app.Clock.Playing = true;
            SyncClockControls();
        }

        void SyncClockControls()
        {
            speedSlider.SetValueWithoutNotify(Mathf.RoundToInt(app.Clock.SeasonsPerSecond));
            fastForwardToggle.SetValueWithoutNotify(app.Clock.FastForward);
            RefreshControls();
        }

        /// <summary>Continue: load the newest save. False (with a message) if there is none or it does not load.</summary>
        public bool ClickContinue()
        {
            if (Application.isPlaying) return LoadThen(null, menuStatus);
            string p = ViewerApp.NewestSave();
            if (p != null && app.LoadGame(p)) return true;
            menuStatus.text = p == null ? "No save yet." : "That save could not be loaded.";
            return false;
        }

        /// <summary>Load a save (null: the newest) as the game played. In the running app this goes on behind a "Loading" note and
        /// true means it began; in the editor check it is done at once.</summary>
        bool LoadThen(string path, Label status)
        {
            const string failed = "That save could not be loaded.";
            status.text = "";
            bool ok = Application.isPlaying ? app.OpenAsync(path, false, true, loaded => { if (!loaded) status.text = failed; }) : app.LoadGame(path);
            if (!ok) status.text = Application.isPlaying ? "A world is being shaped; wait a moment." : failed;
            return ok;
        }

        /// <summary>"Your save" or "Autosave".</summary>
        public static string SaveKind(string path) { return ViewerApp.IsAutosave(path) ? "Autosave" : "Your save"; }

        /// <summary>"Autosave: The great city, year 143 (saved 22 Dec, 14:05)", or the free run; cached by write time.</summary>
        public string SaveSummary(string path)
        {
            if (!File.Exists(path)) return SaveKind(path) + ": none";
            var when = File.GetLastWriteTime(path);
            if (saveSummaries.TryGetValue(path, out var c) && c.when == when) return c.text;
            string what;
            try
            {
                SaveGame g;
                using (var r = new StreamReader(path)) g = SaveGame.ReadHead(r); // not the snapshots: megabytes a file
                string scenario = null;
                foreach (var a in g.Log)
                {
                    if (a.Kind == PlayerActionKind.StartScenario) scenario = a.ScenarioId;
                    else if (a.Kind == PlayerActionKind.StopScenario) scenario = null;
                }
                var d = scenario != null ? Scenarios.Def(scenario) : null;
                what = (d != null ? d.Name : "Free play") + ", year " + World.YearOf(g.Season);
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException || e is InvalidOperationException) { what = "unreadable"; }
            string text = SaveKind(path) + ": " + what + " (saved " + when.ToString("d MMM, HH:mm", Inv) + ")";
            saveSummaries[path] = (when, text);
            return text;
        }

        /// <summary>A save in a list: its line (click to load or replace it) and its Delete button. Replacing and deleting take
        /// a second click on the same button.</summary>
        sealed class SaveRow { public Button Main, Delete; public Action OnMain, OnDelete; }
        readonly List<SaveRow> saveRows = new List<SaveRow>();
        static string NoSavesText { get { return "No saves yet. A game saves itself every " + ViewerApp.AutosaveYears + " years or so and when you leave it."; } }

        void FillLoadList(VisualElement list, Label status) { FillSaves(list, status, false); }

        /// <summary>Fill a list with the saves, newest first: all of them to load, or (replacing) the manual ones to write over.</summary>
        void FillSaves(VisualElement list, Label status, bool replacing)
        {
            list.Clear(); saveRows.Clear();
            foreach (var path in ViewerApp.SaveFiles())
            {
                if (replacing && ViewerApp.IsAutosave(path)) continue;
                string p = path, summary = SaveSummary(p);
                var row = new SaveRow();
                bool armed = false, deleting = false;
                row.OnMain = () =>
                {
                    if (!replacing) { LoadThen(p, status); return; }
                    if (!armed) { armed = true; row.Main.text = "Click again to replace " + summary; return; }
                    SaveAs(p);
                };
                row.OnDelete = () =>
                {
                    if (!deleting) { deleting = true; row.Delete.text = "Sure?"; return; }
                    status.text = app.DeleteSave(p) ? "Deleted " + summary + "." : "That save could not be deleted.";
                    FillSaves(list, status, replacing);
                };
                row.Main = new Button(row.OnMain) { text = summary };
                row.Main.AddToClassList("load-row");
                row.Delete = new Button(row.OnDelete) { text = "Delete" };
                row.Delete.AddToClassList("delete-button");
                var line = new VisualElement(); line.AddToClassList("save-line");
                line.Add(row.Main); line.Add(row.Delete);
                list.Add(line);
                saveRows.Add(row);
            }
            if (saveRows.Count == 0 && !replacing) { var l = new Label(NoSavesText); l.AddToClassList("menu-note"); list.Add(l); }
        }

        /// <summary>Click the n-th row of the open list (the start screen's, or the pause menu's load or save list).</summary>
        public void ClickLoadRow(int n) { if (n >= 0 && n < saveRows.Count) saveRows[n].OnMain(); }
        /// <summary>Click the n-th row's Delete button.</summary>
        public void ClickDeleteRow(int n) { if (n >= 0 && n < saveRows.Count) saveRows[n].OnDelete(); }

        // ---------- the pause menu ----------

        /// <summary>Open the pause menu (Esc, the Menu button): the clock stops until it is closed.</summary>
        public void ShowPause()
        {
            if (PauseShown || MenuShown || app.World == null) return;
            pauseWasPlaying = app.Clock.Playing;
            app.Clock.Playing = false;
            pauseLayer.RemoveFromClassList("hidden");
            Appear(pauseLayer);
            ShowPauseMain();
            pauseStatus.text = "";
            pauseInfo.text = PauseLine(app.World);
            pauseQuitButton.EnableInClassList("hidden", Application.isEditor);
            seedField.SetValueWithoutNotify(app.Seed.ToString(Inv));
            RefreshControls();
        }

        /// <summary>Close the pause menu; with resume, the clock runs again if it was running when the menu opened.</summary>
        public void HidePause(bool resume = true)
        {
            if (!PauseShown) return;
            pauseLayer.AddToClassList("hidden");
            if (resume && !app.Generating) app.Clock.Playing = pauseWasPlaying;
            RefreshControls();
        }

        /// <summary>Esc: closes the guide if it is open; on the start screen goes back a page; else opens or closes the
        /// pause menu (from its load list, back to its main page).</summary>
        public void OnEscape()
        {
            if (app.Opening) return;
            if (GuideShown) { HideGuide(); return; }
            if (SettingsShown) { HideSettings(); return; }
            if (MenuShown) { if (MenuPage != "main") ShowMenuPage("main"); return; }
            if (PauseShown)
            {
                if (PauseLoadShown || PauseSaveShown) ShowPauseMain();
                else HidePause();
                return;
            }
            if (ClearSearch()) return;
            ShowPause();
        }

        /// <summary>"Year 143. The great city: in play, score 40." or "Year 143. Free play."</summary>
        public static string PauseLine(World w)
        {
            var st = w.Player.Scenario;
            var d = st != null ? Scenarios.Def(st.Id) : null;
            return "Year " + w.Year + ". " + (d == null ? "Free play." : d.Name + ": " + OutcomeName(st.Outcome) + ", score " + st.Score.ToString("F0", Inv) + ".");
        }

        void ShowPausePage(VisualElement page)
        {
            foreach (var p in new[] { pauseMain, pauseSave, pauseLoad }) p.EnableInClassList("hidden", p != page);
        }

        void ShowPauseMain() { ShowPausePage(pauseMain); }

        /// <summary>The pause menu's Save page: a new entry, or an earlier one to replace.</summary>
        public void ShowPauseSave()
        {
            if (!PauseShown) ShowPause();
            pauseStatus.text = "";
            ShowPausePage(pauseSave);
            FillSaves(pauseSaveList, pauseStatus, true);
        }

        public void ClickNewSave() { SaveAs(ViewerApp.NewSavePath()); }

        void SaveAs(string path)
        {
            void Say(bool ok) { SaveStatus = pauseStatus.text = ok ? "Saved: " + GameLabel(path) + "." : "Could not save now."; }
            if (!Application.isPlaying) Say(app.SaveTo(path));
            else { pauseStatus.text = "Saving..."; if (!app.SaveAsync(path, Say)) Say(false); }
            ShowPauseMain();
        }

        /// <summary>"The great city, year 143": the world being played, as its save is listed.</summary>
        string GameLabel(string path) { string t = SaveSummary(path); int a = t.IndexOf(": ", StringComparison.Ordinal) + 2; return t.Substring(a, t.LastIndexOf(" (saved", StringComparison.Ordinal) - a); }

        public void ShowPauseLoad()
        {
            if (!PauseShown) ShowPause();
            pauseStatus.text = "";
            ShowPausePage(pauseLoad);
            FillLoadList(pauseLoadList, pauseStatus);
        }

        /// <summary>Main menu: the game is autosaved and the start screen opens, the game's world running on behind it.</summary>
        public void ClickMainMenu()
        {
            HidePause(false);
            app.LeaveGame();
            ShowMenu();
        }

        // ---------- winning and losing ----------

        /// <summary>ResetPlayer (a new or loaded world): no banner, no hint, and the next check takes the scenario as it is,
        /// without a banner; if it has already ended in a game, a note says so instead.</summary>
        void MenuOnNewWorld()
        {
            if (outcomeBanner == null) return;
            adoptOutcome = true;
            outcomeBanner.AddToClassList("hidden");
            HideHint();
            if (MenuShown && !app.InGame) PlayBackdrop();
        }

        /// <summary>Every frame (ViewerApp.Update): the outcome check, the first hint's end, the backdrop's year.</summary>
        public void TickMenu()
        {
            CheckOutcome();
            if (BannerShown && app.Clock.Playing) DismissBanner(); // the player set time going again
            if (hintIsFirst && HintShown && app.World != null && PlayerActs(app.World) > hintPlayerActs) HideHint();
            if (MenuShown && MenuPage == "main") RefreshBackdropNote();
        }

        /// <summary>Show the banner when the scenario being played changes to won or lost (in a game, off the start screen).</summary>
        public void CheckOutcome()
        {
            var w = app.World;
            if (w == null || app.Generating) return;
            var st = w.Player.Scenario;
            int o = st != null ? st.Outcome : 0;
            if (adoptOutcome)
            {
                adoptOutcome = false;
                seenScenario = st; seenOutcome = o;
                if (st != null && o != 0 && app.InGame && !MenuShown) ShowHint(EndedNote(w, st), false);
                return;
            }
            if (st == seenScenario && o == seenOutcome) return;
            bool ended = st != null && o != 0 && (st != seenScenario || seenOutcome == 0);
            if (st != seenScenario && o == 0) outcomeBanner.AddToClassList("hidden"); // a new scenario in play
            seenScenario = st; seenOutcome = o;
            if (!ended || !app.InGame) return;
            GameHistory.Add(GameRecord.Of(w, st, app.GameId));
            if (!MenuShown) ShowBanner(w, st);
        }

        /// <summary>A scenario's description. The built-in one of One land says "most", where the goal is 30%. It is put right here and not there: a save's
        /// snapshots only fit the definitions they were made with, words and all, so a new word there has every old save replayed from its first year.</summary>
        public static string ScenarioWords(ScenarioDef d) { return d.Description.Replace("rule most of", "rule a great share of"); }

        /// <summary>"You won: The great city" or "Lost: The great city".</summary>
        public static string BannerTitle(ScenarioState st) { return (st.Outcome > 0 ? "You won: " : "Lost: ") + Scenarios.Def(st.Id).Name; }

        /// <summary>The war that lost a game of Peace in our time, or null: the scenario looks each spring at the wars of the year before.</summary>
        static War BreakingWar(World w, ScenarioState st)
        {
            if (st.Id != Scenarios.Peace || st.Outcome >= 0) return null;
            bool Holds(int polity) { return st.Region.Any(id => w.Settlements[id - 1].PolityId == polity); }
            return w.Wars.LastOrDefault(x => x.StartSeason >= Math.Max(st.Since, st.OutcomeSeason - 4) && x.StartSeason <= st.OutcomeSeason && (Holds(x.Attacker) || Holds(x.Defender)));
        }

        /// <summary>"Score 74. It became a great city in year 140. Time has stopped: play on, or start a new game."</summary>
        public static string BannerLine(World w, ScenarioState st)
        {
            var war = BreakingWar(w, st);
            if (war != null) return "Score " + st.Score.ToString("F0", Inv) + ". " + Cap(Names.War(w, war.Id)) + " broke the peace in year " + World.YearOf(war.StartSeason) + ". Time has stopped: play on, or start a new game.";
            if (st.Id == Scenarios.Unite) return "Score " + st.Score.ToString("F0", Inv) + ". " + UniteLine(w, st) + " Time has stopped: play on, or start a new game.";
            return "Score " + st.Score.ToString("F0", Inv) + ". " + Cap(string.IsNullOrEmpty(st.Status) ? (st.Outcome > 0 ? "the goal was met" : "the goal was lost") : st.Status)
                + " in year " + World.YearOf(st.OutcomeSeason) + ". Time has stopped: play on, or start a new game.";
        }

        /// <summary>How One land ended, by the realm's name: "The Ulack league united the land in year 175, with 21 of 67 towns (31%)."</summary>
        static string UniteLine(World w, ScenarioState st)
        {
            string realm = Names.Polity(w, st.Target), year = " in year " + World.YearOf(st.OutcomeSeason);
            string towns = st.Value > 0 ? st.Count + " of " + Math.Round(st.Count / st.Value).ToString("F0", Inv) + " towns (" + Pct(st.Value) + ")" : "no towns";
            if (st.Outcome > 0) return Cap(realm) + " united the land" + year + ", with " + towns + ".";
            if (w.Polities[st.Target - 1].Ended && st.Count == 0) return Cap(realm) + " fell" + year + "; it never ruled more than " + Pct(st.Peak) + " of the towns.";
            return "Time ran out" + year + ": " + realm + " ruled " + towns + (st.HoldYears > 0 ? ", and had not held " + Pct(st.Goal) + " as the largest realm for " + st.HoldYears + " years." : ", and needed " + Pct(st.Goal) + ".");
        }

        /// <summary>The note for a loaded save whose scenario had already ended.</summary>
        public static string EndedNote(World w, ScenarioState st)
        {
            return "This game's goal is settled: " + (st.Outcome > 0 ? "you won " : "you lost ") + Scenarios.Def(st.Id).Name + " in year " + World.YearOf(st.OutcomeSeason)
                + " (score " + st.Score.ToString("F0", Inv) + (string.IsNullOrEmpty(st.Status) ? "" : "; " + st.Status) + "). Play on freely, or press Esc for a new game.";
        }

        void ShowBanner(World w, ScenarioState st)
        {
            app.Clock.Playing = false; // it stopped as the season ended (SimClock.StopAtEnding)
            RefreshControls();
            outcomeTitle.text = BannerTitle(st);
            outcomeText.text = BannerLine(w, st);
            outcomeBanner.EnableInClassList("won", st.Outcome > 0);
            outcomeBanner.EnableInClassList("lost", st.Outcome < 0);
            outcomeBanner.RemoveFromClassList("hidden");
            Appear(outcomeBanner);
            app.CueOutcome(st.Outcome > 0);
            if (hintIsFirst) HideHint();
            playerKey = null;
        }

        public void DismissBanner() { outcomeBanner.AddToClassList("hidden"); }

        /// <summary>The banner's Play on: time runs again.</summary>
        public void ClickBannerPlayOn()
        {
            DismissBanner();
            if (!app.Generating) app.Clock.Playing = true;
            RefreshControls();
        }

        public void ClickBannerNewGame()
        {
            DismissBanner();
            HidePause(false);
            app.LeaveGame();
            ShowMenu();
            ShowNewGame();
        }

        // ---------- a world being shaped ----------

        /// <summary>Every frame while a world is being built: how far it has come, with dots that move, so it can be seen to be at work.</summary>
        public void TickGenerating(string progress)
        {
            string dots = new string('.', 1 + (int)(Time.realtimeSinceStartup * 2) % 3);
            string text = (app.Opening ? "Turning back the years" : "Shaping the world") + (progress.Length > 0 ? ": " + progress : "") + dots;
            if (text == generatingText) return;
            generatingText = text;
            if (BusyShown) { busyText.text = progress.Length > 0 ? text.Replace(": " + progress, "\n" + progress) : text; return; } // two lines: one is wider than the box
            if (MenuShown && MenuPage == "newgame") newGameStatus.text = text;
            else if (MenuShown && app.World == null) menuBackdropNote.text = "A world is taking shape" + dots;
            dateLabel.text = text;
        }
        string generatingText = "";

        // ---------- a save being loaded ----------

        VisualElement busyLayer; Label busyText;
        public bool BusyShown { get { return busyLayer != null && !busyLayer.ClassListContains("hidden"); } }

        /// <summary>A save is being loaded or the game rewound: a note over everything until OnOpened, and nothing to press.</summary>
        public void OnOpening()
        {
            if (busyLayer == null)
            {
                busyLayer = new VisualElement { name = "busyLayer" }; busyLayer.AddToClassList("pause-layer");
                var box = new VisualElement(); box.AddToClassList("pause-box"); busyLayer.Add(box);
                busyText = new Label(); busyText.AddToClassList("menu-heading"); busyText.style.whiteSpace = WhiteSpace.Normal; box.Add(busyText);
                viewerRoot.Add(busyLayer);
            }
            busyLayer.BringToFront();
            busyLayer.RemoveFromClassList("hidden");
            generatingText = "";
            TickGenerating("");
        }

        public void OnOpened() { if (busyLayer != null) busyLayer.AddToClassList("hidden"); generatingText = ""; SyncClockControls(); }

        /// <summary>A save has been written on a worker: the start screen can offer it.</summary>
        public void OnAutosaved()
        {
            if (MenuShown && MenuPage == "main") RefreshMenuMain();
            if (MenuShown && MenuPage == "load") FillLoadList(menuLoadList, menuLoadStatus);
            if (PauseShown && PauseLoadShown) FillLoadList(pauseLoadList, pauseStatus);
        }

        /// <summary>Tell the player something went wrong (it stays until closed).</summary>
        public void ShowProblem(string text) { ShowHint(text, false); SyncClockControls(); }

        // ---------- hints ----------

        void ShowHint(string text, bool first)
        {
            hintText.text = text;
            hintIsFirst = first;
            hintPlayerActs = app.World != null ? PlayerActs(app.World) : 0;
            hintBar.RemoveFromClassList("hidden");
        }

        public void HideHint() { if (hintBar != null) hintBar.AddToClassList("hidden"); hintIsFirst = false; }

        static int PlayerActs(World w) { int n = 0; foreach (var iv in w.Player.Interventions) if (!iv.ByStoryteller) n++; return n; }
    }
}
