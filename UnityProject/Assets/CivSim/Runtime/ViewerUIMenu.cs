using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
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
        /// </summary>
        public static readonly IReadOnlyDictionary<string, int> NoPlayerWinPct = new Dictionary<string, int>
        {
            { Scenarios.Flame, 62 }, { Scenarios.Unite, 8 }, { Scenarios.DarkAge, 50 }, { Scenarios.City, 8 },
            { Scenarios.Peace, 38 }, { Scenarios.Dynasty, 25 }, { Scenarios.Feed, 46 },
        };

        /// <summary>The Free play card's id (no scenario).</summary>
        public const string FreePlayId = "free";
        public const string FirstHint = "Pick a lever on the right, click a town on the map, then Act.";
        public const string ShapingText = "Shaping the world...";

        VisualElement viewerRoot, menuPanel, menuMain, menuNewGame, menuLoad, menuLoadList, pauseLayer, pauseMain, pauseLoad, pauseLoadList, outcomeBanner, hintBar;
        ScrollView gameCards;
        Button menuButton, menuContinueButton, menuQuitButton, newGameStartButton, pauseQuitButton;
        Label menuContinueNote, menuStatus, menuBackdropNote, gameCardDetail, newGameStatus, menuLoadStatus, pauseInfo, pauseStatus, outcomeTitle, outcomeText, hintText;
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
        /// <summary>"main", "newgame" or "load".</summary>
        public string MenuPage { get { return !menuNewGame.ClassListContains("hidden") ? "newgame" : !menuLoad.ClassListContains("hidden") ? "load" : "main"; } }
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
        public IEnumerable<string> LoadRowTexts { get { foreach (var c in (PauseShown ? pauseLoadList : menuLoadList).Children()) yield return c is Button b ? b.text : ((Label)c).text; } }
        public bool PauseShown { get { return pauseLayer != null && !pauseLayer.ClassListContains("hidden"); } }
        public bool PauseLoadShown { get { return !pauseLoad.ClassListContains("hidden"); } }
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
            pauseLayer = Q<VisualElement>("pauseLayer");
            pauseMain = Q<VisualElement>("pauseMain");
            pauseLoad = Q<VisualElement>("pauseLoad");
            pauseLoadList = Q<VisualElement>("pauseLoadList");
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
            On("menuGuideButton", () => ShowGuide());
            menuQuitButton = On("menuQuitButton", () => app.QuitGame());
            newGameStartButton = On("newGameStartButton", () => StartNewGame(newGameSeedField.value));
            On("newGameBackButton", () => ShowMenuPage("main"));
            On("menuLoadBackButton", () => ShowMenuPage("main"));

            On("pauseResumeButton", () => HidePause());
            On("pauseSaveButton", ClickPauseSave);
            On("pauseLoadButton", ShowPauseLoad);
            On("pauseLoadBackButton", () => { pauseLoad.AddToClassList("hidden"); pauseMain.RemoveFromClassList("hidden"); });
            On("pauseGuideButton", () => ShowGuide());
            On("pauseNewGameButton", () => { HidePause(false); app.LeaveGame(); ShowMenu(); ShowNewGame(); });
            On("pauseMainMenuButton", ClickMainMenu);
            pauseQuitButton = On("pauseQuitButton", () => app.QuitGame());
            newWorldButton.clicked += () => HidePause(false); // the old control, now in the pause menu: a fresh world, no goal

            On("outcomeNewGameButton", ClickBannerNewGame);
            On("outcomeDismissButton", DismissBanner);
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
                case Scenarios.Unite: return "Help the largest realm grow until it rules " + Pct(p.ScenarioUniteShare) + " of all towns, within " + y + " years.";
                case Scenarios.DarkAge: return "Keep a land of learning from forgetting what it knows, for " + y + " years.";
                case Scenarios.City: return "Help the biggest town grow into a great city within " + y + " years.";
                case Scenarios.Peace: return "Keep one land out of war for " + y + " years.";
                case Scenarios.Dynasty: return "Keep one ruling house on a throne for " + y + " years.";
                case Scenarios.Feed: return "Make famine rare in a hungry land for " + y + " years.";
                case FreePlayId: return "No goal. Watch a history unfold, and lend a hand when you like.";
                default: var d = Scenarios.Def(id); return d != null ? d.Description : "";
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
        }

        public void ShowNewGame() { if (!MenuShown) ShowMenu(); ShowMenuPage("newgame"); }
        public void ShowLoadPage() { if (!MenuShown) ShowMenu(); ShowMenuPage("load"); }

        void ShowMenuPage(string page)
        {
            menuMain.EnableInClassList("hidden", page != "main");
            menuNewGame.EnableInClassList("hidden", page != "newgame");
            menuLoad.EnableInClassList("hidden", page != "load");
            menuPanel.EnableInClassList("wide", page == "newgame");
            menuStatus.text = "";
            if (page == "main") RefreshMenuMain();
            if (page == "newgame") { BuildGameCards(); newGameStartButton.SetEnabled(!app.Generating); if (!app.Generating) newGameStatus.text = ""; }
            if (page == "load") { menuLoadStatus.text = ""; FillLoadList(menuLoadList, menuLoadStatus); }
        }

        void RefreshMenuMain()
        {
            string newest = ViewerApp.NewestSave();
            menuContinueButton.EnableInClassList("hidden", newest == null);
            menuContinueNote.EnableInClassList("hidden", newest == null);
            menuContinueNote.text = newest != null ? SaveSummary(newest) : "";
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
            string p = ViewerApp.NewestSave();
            if (p != null && app.LoadGame(p)) return true;
            menuStatus.text = p == null ? "No save yet." : "That save could not be loaded.";
            return false;
        }

        /// <summary>"Your save" or "Autosave".</summary>
        public static string SaveKind(string path) { return path == ViewerApp.AutosavePath ? "Autosave" : "Your save"; }

        /// <summary>"Autosave: The great city, year 143 (saved 22 Dec, 14:05)", or the free run; cached by write time.</summary>
        public string SaveSummary(string path)
        {
            if (!File.Exists(path)) return SaveKind(path) + ": none";
            var when = File.GetLastWriteTime(path);
            if (saveSummaries.TryGetValue(path, out var c) && c.when == when) return c.text;
            string what;
            try
            {
                var g = SaveGame.Parse(File.ReadAllText(path));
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

        void FillLoadList(VisualElement list, Label status)
        {
            ViewerApp.WaitForAutosave(); // list what it wrote, not the save before
            list.Clear();
            int n = 0;
            foreach (var path in new[] { ViewerApp.SavePath, ViewerApp.AutosavePath })
            {
                if (!File.Exists(path)) continue;
                string p = path;
                Action load = () => { if (!app.LoadGame(p)) status.text = "That save could not be loaded."; };
                var b = new Button(load) { text = SaveSummary(p), userData = load };
                b.AddToClassList("load-row");
                list.Add(b);
                n++;
            }
            if (n == 0) { var l = new Label("No saves yet. A game saves itself every " + ViewerApp.AutosaveYears + " years and when you quit."); l.AddToClassList("menu-note"); list.Add(l); }
        }

        /// <summary>Click the n-th row of the open load list (the start screen's or the pause menu's).</summary>
        public void ClickLoadRow(int n)
        {
            var list = PauseShown ? pauseLoadList : menuLoadList;
            var rows = list.Children().OfType<Button>().ToList();
            if (n >= 0 && n < rows.Count && rows[n].userData is Action a) a();
        }

        // ---------- the pause menu ----------

        /// <summary>Open the pause menu (Esc, the Menu button): the clock stops until it is closed.</summary>
        public void ShowPause()
        {
            if (PauseShown || MenuShown || app.World == null) return;
            pauseWasPlaying = app.Clock.Playing;
            app.Clock.Playing = false;
            pauseLayer.RemoveFromClassList("hidden");
            pauseMain.RemoveFromClassList("hidden");
            pauseLoad.AddToClassList("hidden");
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
            if (GuideShown) { HideGuide(); return; }
            if (MenuShown) { if (MenuPage != "main") ShowMenuPage("main"); return; }
            if (PauseShown)
            {
                if (PauseLoadShown) { pauseLoad.AddToClassList("hidden"); pauseMain.RemoveFromClassList("hidden"); }
                else HidePause();
                return;
            }
            ShowPause();
        }

        /// <summary>"Year 143. The great city: in play, score 40." or "Year 143. Free play."</summary>
        public static string PauseLine(World w)
        {
            var st = w.Player.Scenario;
            var d = st != null ? Scenarios.Def(st.Id) : null;
            return "Year " + w.Year + ". " + (d == null ? "Free play." : d.Name + ": " + OutcomeName(st.Outcome) + ", score " + st.Score.ToString("F0", Inv) + ".");
        }

        public void ClickPauseSave()
        {
            bool ok = app.SaveTo(ViewerApp.SavePath);
            pauseStatus.text = ok ? "Saved: year " + app.World.Year + "." : "Could not save now.";
            SaveStatus = pauseStatus.text;
        }

        public void ShowPauseLoad()
        {
            if (!PauseShown) ShowPause();
            pauseMain.AddToClassList("hidden");
            pauseLoad.RemoveFromClassList("hidden");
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

        /// <summary>The next outcome check takes the scenario as it is without a banner (a new world, a load); if it has
        /// already ended in a game, a note says so instead.</summary>
        public void MenuAdoptOutcome() { adoptOutcome = true; }

        /// <summary>ResetPlayer (a new or loaded world): no banner, no hint, and the next check adopts the outcome.</summary>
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
            if (ended && app.InGame && !MenuShown) ShowBanner(w, st);
        }

        /// <summary>"You won: The great city" or "Lost: The great city".</summary>
        public static string BannerTitle(ScenarioState st) { return (st.Outcome > 0 ? "You won: " : "Lost: ") + Scenarios.Def(st.Id).Name; }

        /// <summary>"Score 74. It became a great city in year 140. Time runs on: play freely, or start a new game."</summary>
        public static string BannerLine(World w, ScenarioState st)
        {
            return "Score " + st.Score.ToString("F0", Inv) + ". " + Cap(string.IsNullOrEmpty(st.Status) ? (st.Outcome > 0 ? "the goal was met" : "the goal was lost") : st.Status)
                + " in year " + World.YearOf(st.OutcomeSeason) + ". Time runs on: play freely, or start a new game.";
        }

        /// <summary>The note for a loaded save whose scenario had already ended.</summary>
        public static string EndedNote(World w, ScenarioState st)
        {
            return "This game's goal is settled: " + (st.Outcome > 0 ? "you won " : "you lost ") + Scenarios.Def(st.Id).Name + " in year " + World.YearOf(st.OutcomeSeason)
                + " (score " + st.Score.ToString("F0", Inv) + (string.IsNullOrEmpty(st.Status) ? "" : "; " + st.Status) + "). Play on freely, or press Esc for a new game.";
        }

        void ShowBanner(World w, ScenarioState st)
        {
            outcomeTitle.text = BannerTitle(st);
            outcomeText.text = BannerLine(w, st);
            outcomeBanner.EnableInClassList("won", st.Outcome > 0);
            outcomeBanner.EnableInClassList("lost", st.Outcome < 0);
            outcomeBanner.RemoveFromClassList("hidden");
            if (hintIsFirst) HideHint();
            playerKey = null;
        }

        public void DismissBanner() { outcomeBanner.AddToClassList("hidden"); }

        public void ClickBannerNewGame()
        {
            DismissBanner();
            HidePause(false);
            app.LeaveGame();
            ShowMenu();
            ShowNewGame();
        }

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
