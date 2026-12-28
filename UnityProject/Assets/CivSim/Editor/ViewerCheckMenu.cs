using System;
using System.IO;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's M19 pass: the game loop (ViewerUIMenu.cs, ViewerApp's game section). The menu is not shown in
    /// the check; the start screen shows and hides (its layout hides the panels, the backdrop runs at BackdropSpeed,
    /// Continue only with a save); the eight cards (seven scenarios with Core's catalogue and the M18 difficulty words,
    /// and Free play) each start their game in some world after the warm-up (the Player tab, the clock running, the
    /// scenario's town selected, the first hint, the warm-up years backfilled into the history); Esc pauses and resumes
    /// the clock as it was; a forced win and a forced loss show the banner with the right words and time stops until Play on; a
    /// loaded save whose scenario had ended gets a note; autosave writes every AutosaveYears and Continue and the load
    /// list load the newest. Saves go to a temporary folder (ViewerApp.SaveFolderOverride), never the player's.
    /// </summary>
    public static partial class ViewerCheck
    {
        static void CheckMenu(ViewerApp app, ViewerUI ui)
        {
            string folder = Path.Combine(Path.GetTempPath(), "kleio-viewercheck-saves-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            ViewerApp.SaveFolderOverride = folder;
            try { CheckMenuIn(app, ui); }
            finally
            {
                ui.HidePause(false); ui.HideMenu(); ui.HideHint(); ui.DismissBanner();
                app.Clock.Playing = false;
                ViewerApp.SaveFolderOverride = null;
                try { Directory.Delete(folder, true); } catch (IOException) { }
            }
        }

        static void CheckMenuIn(ViewerApp app, ViewerUI ui)
        {
            Check(app.ShowMenuOnStart && !ui.MenuShown && !ui.PauseShown && !ui.BannerShown && !ui.HintShown && !ui.PanelsHidden && !app.InGame,
                "menu: the check never sees the start screen (only Start shows it, when ShowMenuOnStart; capture and self-test turn it off)");

            // The start screen.
            ui.ShowMenu();
            Check(ui.MenuShown && ui.PanelsHidden && ui.MenuPage == "main" && !ui.ContinueShown && !ui.QuitShown,
                "menu: the start screen shows on its main page, the side panels and top bar hidden, no Continue without a save, no Quit in the editor");
            Check(app.Clock.Playing && app.Clock.SeasonsPerSecond == ViewerApp.BackdropSpeed && !app.Clock.FastForward,
                "menu: the backdrop world runs behind it at " + ViewerApp.BackdropSpeed + " seasons a second");
            ui.ClickMenuButton("menuGuideButton");
            Check(ui.GuideShown, "menu: How to play opens the guide");
            ui.OnEscape();
            Check(!ui.GuideShown && ui.MenuShown, "menu: Esc closes the guide and leaves the start screen open");
            ui.ShowLoadPage();
            Check(ui.MenuPage == "load" && ui.LoadRowTexts.Count() == 1 && ui.LoadRowTexts.First().StartsWith("No saves yet"), "menu: the load page says there are no saves yet: " + ui.LoadRowTexts.FirstOrDefault());
            ui.OnEscape();
            Check(ui.MenuShown && ui.MenuPage == "main", "menu: Esc on a page of the start screen goes back to its main page");
            ui.ClickMenuButton("menuHistoryButton");
            Check(ui.MenuPage == "history" && ui.HistoryTexts.Count() == 1 && ui.HistoryTexts.First().StartsWith("No finished games yet"), "history: empty before a game is finished");
            ui.OnEscape();
            ui.ClickMenuButton("menuCardsButton");
            var cards = ui.CardsShown;
            if (cards.Count > 0) cards[0].Turn();
            Check(ui.MenuPage == "cards" && cards.Count == CardView.Samples.Length && cards.All(c => c.Ready) && cards[0].Turned && !cards[1].Turned, "cards: the trial page shows every sample card with their pictures, and one turns over");
            ui.OnEscape();
            Check(ui.MenuPage == "main" && ui.CardsShown.Count == 0, "cards: leaving the page lets them go");
            ui.HideMenu();
            Check(!ui.MenuShown && !ui.PanelsHidden, "menu: hiding the start screen brings the panels back");

            // The cards.
            ui.ShowNewGame();
            var ids = Scenarios.All.Select(d => d.Id).Concat(new[] { ViewerUI.FreePlayId }).ToList();
            var texts = ui.GameCardTexts.ToList();
            Check(ui.MenuPage == "newgame" && ui.GameCardIds.SequenceEqual(ids) && texts.Count == 8,
                "menu: New game shows eight cards, Core's seven scenarios in order and Free play: " + string.Join(", ", ids));
            var p = new SimParams();
            string[] expected = { "Gentle", "Fair", "Gentle", "Hard", "Fair", "Fair", "Fair", "No goal" };
            bool cardsOk = true; string badCard = null;
            for (int i = 0; i < ids.Count; i++)
            {
                string want = ViewerUI.CardName(ids[i]) + "\n" + ViewerUI.CardGoal(ids[i], p) + "\n" + expected[i];
                if (texts[i] != want || ViewerUI.Difficulty(ids[i]) != expected[i]) { cardsOk = false; badCard = badCard ?? texts[i].Replace("\n", " / ") + " (want " + expected[i] + ")"; }
            }
            Check(cardsOk, "menu: each card has its name, a one-sentence goal and its difficulty from the wins with no player (62/28/50/8/38/25/46%: " + string.Join(", ", expected) + ")" + (badCard != null ? "; first wrong: " + badCard : ""));
            Check(texts.Take(7).All(t => t.Split('\n')[1].EndsWith(".") && t.Split('\n')[1].Split('.').Length == 2), "menu: every goal is one sentence: " + texts[3].Split('\n')[1]);
            ui.SelectGameCard(3);
            Check(ui.SelectedGameCard == 3 && ui.GameCardDetailText.Contains("8% of games"), "menu: a picked card's detail tells the odds: " + ui.GameCardDetailText);
            Check(!ui.StartNewGame("twelve") && ui.NewGameStatusText.Contains("seed") && !app.Generating, "menu: a seed that is not a number is refused: " + ui.NewGameStatusText);

            // Each card starts its game in some world.
            var tries = new System.Collections.Generic.List<string>();
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                ui.ShowNewGame();
                ui.SelectGameCard(i);
                ulong seed = 4100 + 37 * (ulong)i;
                bool started = ui.StartNewGame(seed.ToString());
                bool shaping = app.Generating && ui.NewGameStatusText == ViewerUI.ShapingText && !ui.NewGameStartEnabled;
                bool built = app.FinishGenerating();
                var w = app.World;
                var st = w.Player.Scenario;
                bool scenarioOk = id == ViewerUI.FreePlayId ? st == null : st != null && st.Id == id && st.Outcome == 0;
                int focus = ViewerApp.ScenarioFocus(w, st);
                bool backfilled = app.Backfilling && app.FinishBackfill() && app.History.Count > 0 && app.History.Years[0] <= 1;
                Check(started && shaping && built && scenarioOk && w.Season == 4 * ViewerApp.WarmupYears && w.Seed >= seed && w.Seed < seed + (ulong)ViewerApp.NewGameTries,
                    "menu: the " + ViewerUI.CardName(id) + " card says '" + ViewerUI.ShapingText + "' and starts its game at year " + w.Year + " after the warm-up (seed " + w.Seed + ", "
                    + app.LastGameTries + (app.LastGameTries == 1 ? " try" : " tries") + ")" + (st != null ? ": " + Scenarios.Describe(w, st).Split('\n')[0] : ""));
                Check(!ui.MenuShown && app.InGame && ui.CurrentTab == ViewerUI.Tab.Player && app.Clock.Playing && app.Clock.SeasonsPerSecond == ViewerApp.PlaySpeed
                    && ui.HintShown && ui.HintText == ViewerUI.FirstHint && app.Map.Mode == ViewerUI.ScenarioMapMode(st != null ? st.Id : null)
                    && (focus == 0 ? id == ViewerUI.FreePlayId || id == Scenarios.Dynasty : app.SelectedSettlement == focus) && backfilled,
                    "menu: then the Player tab, " + app.Map.Mode + " map, the clock running at " + ViewerApp.PlaySpeed + " seasons a second, the first hint, "
                    + (focus > 0 ? "the scenario's town " + CivSim.Core.Story.Names.Settlement(w, focus) + " selected, " : "no town to select, ") + "and the warm-up years in the history (from year " + (app.History.Count > 0 ? app.History.Years[0] : -1) + ")");
                ui.SelectTab(ViewerUI.Tab.Player);
                string shown = ui.ScenarioIndex >= 0 && ui.ScenarioIndex < ui.ScenarioChoices.Count ? ui.ScenarioChoices[ui.ScenarioIndex] : "(none)";
                if (st != null) Check(shown == Scenarios.Def(id).Name, "menu: the Player tab's scenario picker shows the goal being played: " + shown);
                tries.Add(id + " " + app.LastGameTries);
            }
            Debug.Log("[CivSim] viewer check: new-game tries per card: " + string.Join(", ", tries));

            // A game of The great city for the rest.
            StartCard(app, ui, Scenarios.City, 4200);
            var clock = app.Clock;
            double budget = clock.FrameBudgetMs;
            clock.FrameBudgetMs = 1e6;

            // The first hint goes once the player acts.
            var world = app.World;
            ui.SelectLever(LeverKind.Bounty);
            ui.SetPlanSettlement(app.SelectedSettlement);
            var iv = ui.Act();
            ui.TickMenu();
            Check(iv != null ? !ui.HintShown : ui.HintShown, "menu: the first hint goes away once the player acts (" + (iv != null ? "acted: " + ui.ActText : "the act was refused: " + ui.ActText) + ")");

            // Esc pauses and resumes.
            clock.Playing = true;
            ui.OnEscape();
            int s0 = world.Season;
            Check(ui.PauseShown && !clock.Playing && clock.Advance(world, 0.5f) == 0 && world.Season == s0 && ui.PauseInfoText == ViewerUI.PauseLine(world) && ui.PauseInfoText.StartsWith("Year " + world.Year + ". The great city: in play"),
                "menu: Esc opens the pause menu and the clock stops: " + ui.PauseInfoText);
            ui.ClickMenuButton("pauseGuideButton");
            ui.OnEscape();
            Check(!ui.GuideShown && ui.PauseShown, "menu: the pause menu's How to play opens the guide, and Esc closes the guide first");
            ui.OnEscape();
            Check(!ui.PauseShown && clock.Playing && clock.Advance(world, 0.5f) == 2, "menu: Esc again closes it and the clock runs as before (0.5 s stepped 2 seasons)");
            clock.Playing = false;
            ui.ClickMenuButton("menuButton");
            Check(ui.PauseShown && !clock.Playing, "menu: the top bar's Menu button opens it too");
            ui.ClickMenuButton("pauseResumeButton");
            Check(!ui.PauseShown && !clock.Playing, "menu: Resume leaves a stopped clock stopped");
            clock.Playing = true;

            // A forced win, then a forced loss.
            var st1 = world.Player.Scenario;
            ui.TickMenu();
            Check(!ui.BannerShown, "menu: no banner while the scenario is in play");
            st1.Outcome = 1; st1.OutcomeSeason = world.Season; st1.Status = "it became a great city";
            ui.TickMenu();
            Check(ui.BannerShown && ui.BannerWon && ui.BannerTitleText == "You won: The great city" && ui.BannerText.StartsWith("Score " + st1.Score.ToString("F0") + ". It became a great city in year " + world.Year + "."),
                "menu: a forced win shows the banner: '" + ui.BannerTitleText + "' '" + ui.BannerText + "'");
            int s1 = world.Season;
            Check(!clock.Playing && !ui.PauseShown && clock.Advance(world, 0.5f) == 0 && world.Season == s1 && ui.BannerShown, "menu: time stands still under the banner");
            ui.ClickMenuButton("outcomeDismissButton");
            Check(!ui.BannerShown && clock.Playing && clock.Advance(world, 0.5f) == 2 && world.Season == s1 + 2, "menu: Play on hides the banner and time runs again");
            app.StepSeasons(4);
            ui.TickMenu();
            Check(!ui.BannerShown, "menu: the banner stays hidden after Play on");
            Check(app.StartScenario(Scenarios.City), "menu: the scenario starts again for the loss");
            var st2 = world.Player.Scenario;
            ui.TickMenu();
            st2.Outcome = -1; st2.OutcomeSeason = world.Season; st2.Status = "time ran out";
            ui.TickMenu();
            int s2 = world.Season;
            Check(ui.BannerShown && !ui.BannerWon && ui.BannerTitleText == "Lost: The great city" && ui.BannerText.StartsWith("Score " + st2.Score.ToString("F0") + ". Time ran out in year " + world.Year + ".")
                && !clock.Playing && world.Season == s2, "menu: a forced loss shows the banner and time stops: '" + ui.BannerTitleText + "' '" + ui.BannerText + "'");
            clock.Playing = true;
            ui.TickMenu();
            Check(!ui.BannerShown, "menu: pressing Play instead puts the banner away too");

            // A real ending at full speed: time stops in the very season, not at the end of the frame's seasons.
            Check(app.StartScenario(Scenarios.City), "menu: the scenario starts again for a real ending");
            var real = world.Player.Scenario;
            ui.TickMenu();
            real.Goal = 1; // any town is a great city now: won the next spring
            bool fast = clock.FastForward;
            clock.FastForward = true; clock.Playing = true;
            int ran = clock.Advance(world, 0.5f);
            for (int i = 0; i < 8 && clock.Playing; i++) ran += clock.Advance(world, 0.5f);
            clock.FastForward = fast;
            Check(real.Outcome > 0 && !clock.Playing && ran <= 4 && world.Season <= real.OutcomeSeason + 1, "menu: at full speed time stops in the season the game is won (" + ran + " seasons run, won in season " + real.OutcomeSeason + ", now " + world.Season + ")");
            ui.TickMenu();
            Check(ui.BannerShown && ui.BannerWon && !clock.Playing, "menu: and the banner shows over the world it was won in");

            var hold = new ScenarioState { Id = Scenarios.Unite, HoldYears = 10, Holding = true, HeldSince = world.Season - 14 };
            Check(ViewerUI.HoldLine(world, hold) == "hold for 7 more years", "menu: One land's goal counts the years down: " + ViewerUI.HoldLine(world, hold));

            // One land's banner names the realm and what it held.
            var realm = world.Polities.First(p => !p.Ended && p.Members.Count > 0);
            var land = new ScenarioState { Id = Scenarios.Unite, Target = realm.Id, Outcome = 1, OutcomeSeason = world.Season, Status = "the land was united", Goal = 0.3, Value = 21 / 67.0, Peak = 21 / 67.0, Count = 21 };
            string named = Names.Polity(world, realm.Id).Substring(1), won = ViewerUI.BannerLine(world, land);
            land.Outcome = -1; land.Status = "time ran out";
            string lost = ViewerUI.BannerLine(world, land);
            Check(won.Contains(named + " united the land in year " + world.Year + ", with 21 of 67 towns (31%).") && lost.Contains("Time ran out in year " + world.Year + ": ") && lost.Contains(named + " ruled 21 of 67 towns"),
                "menu: One land's banner names the realm and its towns: " + won + " / " + lost);

            // A new game lost before the first outcome check of a frame still gets its banner.
            StartCard(app, ui, Scenarios.City, 4200);
            world = app.World;
            var st3 = world.Player.Scenario;
            st3.Outcome = -1; st3.OutcomeSeason = world.Season; st3.Status = "it fell at once";
            ui.TickMenu();
            Check(ui.BannerShown && !ui.BannerWon, "menu: a game lost in its first season shows the banner, not the note: '" + ui.BannerTitleText + "'");

            // A save whose scenario has ended: a note on loading, not the banner.
            string manual = ViewerApp.NewSavePath();
            Check(app.SaveTo(manual), "menu: the lost game saves");
            Check(app.LoadGame(manual) && app.World.Player.Scenario != null && app.World.Player.Scenario.Outcome == -1 && !ui.BannerShown && ui.HintShown
                && ui.HintText == ViewerUI.EndedNote(app.World, app.World.Player.Scenario) && app.InGame && clock.Playing,
                "menu: loading it shows a note, not the banner: " + ui.HintText);
            app.StepSeasons(1);
            ui.ClickMenuButton("outcomeNewGameButton"); // the banner's New game (it works hidden too)
            Check(ui.MenuShown && ui.MenuPage == "newgame" && !app.InGame && File.Exists(app.AutosavePath) && clock.SeasonsPerSecond == ViewerApp.BackdropSpeed,
                "menu: the banner's New game autosaves the game and opens the cards, the old world running on behind them");
            CheckGameHistory(app, ui);
            foreach (var f in ViewerApp.SaveFiles()) app.DeleteSave(f);
            Check(ViewerApp.NewestSave() == null && !ViewerApp.SaveFiles().Any(), "menu: every save deletes");

            // Autosave, then Continue and Load pick the newest.
            StartCard(app, ui, ViewerUI.FreePlayId, 4300);
            world = app.World;
            int startYear = world.Year;
            app.StepSeasons(4 * (ViewerApp.AutosaveYears - 1));
            bool early = app.MaybeAutosave();
            app.StepSeasons(4);
            bool due = app.MaybeAutosave(), writing = app.Autosaving, again = app.MaybeAutosave(), wrote = app.FinishAutosave();
            int autoSeason = world.Season;
            Check(!early && due && writing && !again && wrote && !app.Autosaving && File.Exists(app.AutosavePath) && app.LastAutosaveYear == startYear + ViewerApp.AutosaveYears
                && CivSim.Core.Save.SaveGame.Parse(File.ReadAllText(app.AutosavePath)).Season == autoSeason,
                "menu: autosave waits " + ViewerApp.AutosaveYears + " years, then writes on a worker (year " + app.LastAutosaveYear + ")");
            // One due a year past a rewind snapshot comes with it instead, and the two share one copy of the world.
            while (world.Year % ViewerApp.SnapshotYears != ViewerApp.SnapshotYears - 4 || World.SeasonOfYear(world.Season) != 0) app.StepSeasons(1);
            string gameId = app.GameId; manual = ViewerApp.NewSavePath();
            Check(app.SaveTo(manual) && app.LoadGame(manual) && app.GameId == gameId, "menu: a game loaded 4 years before a rewind snapshot");
            world = app.World;
            int last = app.LastAutosaveYear, shared = 0;
            while (shared == 0 && world.Year < last + 2 * ViewerApp.AutosaveYears) { app.StepSeasons(1); if (app.MaybeAutosave()) shared = world.Year; }
            Check(app.FinishAutosave() && shared == last + ViewerApp.AutosaveYears - 1 && shared % ViewerApp.SnapshotYears == 0 && app.Keeper.Taken[app.Keeper.Taken.Count - 1].Season == world.Season,
                "menu: the autosave due in year " + (last + ViewerApp.AutosaveYears) + " comes with the rewind snapshot of year " + shared);
            var kept = CivSim.Core.Save.SaveGame.Parse(File.ReadAllText(app.AutosavePath));
            Check(CivSim.Core.Save.Replay.Load(kept).StateHash() == kept.Hash && !File.Exists(app.AutosavePath + ".part"), "menu: an autosave written while the game runs loads to its hash");
            app.StepSeasons(8);
            int manualSeason = world.Season;
            Check(app.SaveTo(manual), "menu: a manual save as well");
            File.SetLastWriteTimeUtc(app.AutosavePath, DateTime.UtcNow.AddMinutes(1)); // the autosave is the newer
            app.StepSeasons(8);
            ui.ClickMenuButton("pauseMainMenuButton");
            var autoAgain = app.World.Season; // Main menu autosaved again, at this season
            File.SetLastWriteTimeUtc(app.AutosavePath, DateTime.UtcNow.AddMinutes(2));
            Check(ui.MenuShown && !app.InGame && ui.ContinueShown && ui.ContinueNoteText.StartsWith("Autosave: Free play, year " + World.YearOf(autoAgain)),
                "menu: Main menu autosaves; Continue shows the newest save: " + ui.ContinueNoteText);
            Check(ui.ClickContinue() && app.World.Season == autoAgain && app.InGame && !ui.MenuShown && clock.Playing,
                "menu: Continue loads the autosave, the newer (season " + app.World.Season + ")");
            File.SetLastWriteTimeUtc(manual, DateTime.UtcNow.AddMinutes(5));
            Check(ViewerApp.NewestSave() == manual && app.Continue() && app.World.Season == manualSeason, "menu: with the manual save newer, Continue loads it (season " + app.World.Season + ")");
            ui.ShowPauseLoad();
            var rows = ui.LoadRowTexts.ToList();
            Check(ui.PauseShown && ui.PauseLoadShown && rows.Count == 2 && rows[0].StartsWith("Your save: Free play, year " + World.YearOf(manualSeason)) && rows[1].StartsWith("Autosave: Free play, year " + World.YearOf(autoAgain)),
                "menu: the pause menu's Load lists both saves: " + string.Join(" | ", rows));
            ui.OnEscape();
            Check(ui.PauseShown && !ui.PauseLoadShown, "menu: Esc in the load list goes back to the pause menu");
            ui.ShowPauseLoad();
            ui.ClickLoadRow(1);
            Check(app.World.Season == autoAgain && !ui.PauseShown && clock.Playing, "menu: picking the autosave loads it");
            CheckSaveSlots(app, ui);
            clock.FrameBudgetMs = budget;
        }

        /// <summary>Several saves: new entries, replacing, deleting, an autosave for each game, the old files' names.</summary>
        static void CheckSaveSlots(ViewerApp app, ViewerUI ui)
        {
            foreach (var f in ViewerApp.SaveFiles()) app.DeleteSave(f);
            StartCard(app, ui, Scenarios.City, 4200);
            string first = app.GameId, firstAuto = app.AutosavePath;
            ui.ShowPauseSave();
            Check(ui.PauseSaveShown && !ui.LoadRowTexts.First().StartsWith("Your save"), "saves: the pause menu's Save page opens, with nothing to replace yet");
            ui.ClickMenuButton("pauseNewSaveButton");
            Check(ui.PauseShown && !ui.PauseSaveShown && ui.PauseStatusText == "Saved: The great city, year " + app.World.Year + ".", "saves: New save says what it saved: " + ui.PauseStatusText);
            int y1 = app.World.Year;
            app.StepSeasons(8);
            ui.ShowPauseSave(); ui.ClickNewSave();
            int y2 = app.World.Year;
            Check(ViewerApp.SaveFiles().Count == 2, "saves: a second New save keeps the first");
            app.StepSeasons(8);
            int y3 = app.World.Year;
            ui.ShowPauseSave();
            int old = ui.LoadRowTexts.ToList().FindIndex(t => t.Contains("year " + y1 + " "));
            ui.ClickLoadRow(old);
            Check(ViewerApp.SaveFiles().Count == 2 && ui.PauseSaveShown && ui.LoadRowTexts.ElementAt(old).StartsWith("Click again to replace"), "saves: replacing one asks for a second click");
            ui.ClickLoadRow(old);
            ui.ShowPauseLoad();
            var rows = ui.LoadRowTexts.ToList();
            Check(rows.Count == 2 && rows[0].StartsWith("Your save: The great city, year " + y3 + " ") && rows[1].StartsWith("Your save: The great city, year " + y2 + " "),
                "saves: then it holds the new year and lists first: " + string.Join(" | ", rows));
            ui.ClickDeleteRow(1);
            Check(ViewerApp.SaveFiles().Count == 2, "saves: Delete asks for a second click");
            ui.ClickDeleteRow(1);
            Check(ViewerApp.SaveFiles().Count == 1 && ui.LoadRowTexts.Count() == 1 && ui.PauseStatusText.StartsWith("Deleted"), "saves: and then deletes: " + ui.PauseStatusText);
            ui.OnEscape(); ui.OnEscape();

            // A second game leaves the first's autosave alone, and loading across games loses neither's last years.
            string manual = ViewerApp.SaveFiles()[0];
            app.StepSeasons(4);
            ulong h1 = app.World.StateHash();
            app.LeaveGame();
            StartCard(app, ui, ViewerUI.FreePlayId, 4300);
            string second = app.GameId, secondAuto = app.AutosavePath;
            app.StepSeasons(4);
            ulong h2 = app.World.StateHash();
            Check(second != first && File.Exists(firstAuto) && !File.Exists(secondAuto) && app.LoadGame(firstAuto) && app.World.StateHash() == h1 && app.GameId == first && File.Exists(secondAuto),
                "saves: a second game has its own autosave; loading the first's autosaves the second and goes on as the first");
            Check(app.LoadGame(secondAuto) && app.World.StateHash() == h2 && app.GameId == second, "saves: and back, with nothing lost");
            // Looking into an old manual save and leaving doesn't replace its game's later autosave.
            Check(app.LoadGame(manual) && app.GameId == first, "saves: a manual save belongs to its game");
            app.LeaveGame();
            Check(app.LoadGame(firstAuto) && app.World.StateHash() == h1, "saves: leaving it untouched keeps that game's later autosave");
            // New world, from inside a game.
            app.StepSeasons(4);
            h1 = app.World.StateHash();
            app.NewWorldAsync(4301); app.FinishGenerating();
            Check(app.InGame && app.GameId != first && app.LastAutosaveYear == app.World.Year, "saves: a new world in a game is another game");
            app.StepSeasons(1);
            Check(app.LoadGame(firstAuto) && app.World.StateHash() == h1, "saves: and the game left was autosaved as it stood");

            // The files of before: kept, listed, and the old autosave goes on in its own file.
            foreach (var f in ViewerApp.SaveFiles()) if (f != firstAuto) app.DeleteSave(f);
            string legacyAuto = Path.Combine(ViewerApp.SaveFolder, "kleio-autosave.json"), legacy = Path.Combine(ViewerApp.SaveFolder, "kleio-save.json");
            File.Copy(firstAuto, legacyAuto); File.Copy(firstAuto, legacy);
            Check(ViewerApp.SaveFiles().Count == 3 && app.LoadGame(legacyAuto) && app.World.StateHash() == h1 && app.AutosavePath == legacyAuto, "saves: files named as before are listed, and the old autosave stays its game's autosave");
            app.DeleteSave(legacy); app.DeleteSave(firstAuto);
            File.WriteAllText(legacy, "{ \"format\": \"civsim-save\" }");
            ui.ShowPauseLoad();
            int bad = ui.LoadRowTexts.ToList().FindIndex(t => t.Contains("unreadable"));
            if (bad >= 0) ui.ClickLoadRow(bad);
            Check(bad >= 0 && ui.PauseLoadShown && ui.PauseStatusText.Contains("could not be loaded"), "saves: a damaged file is listed as unreadable and refused: " + ui.PauseStatusText);
            ui.OnEscape(); ui.OnEscape();
            app.DeleteSave(legacy);

            // Only the last games' autosaves are kept; manual saves are never cleared.
            Check(app.SaveTo(ViewerApp.NewSavePath()), "saves: a manual save beside them");
            for (int i = 0; i < ViewerApp.AutosavesKept + 1; i++)
            {
                File.SetLastWriteTimeUtc(i == 0 ? legacyAuto : app.AutosavePath, DateTime.UtcNow.AddMinutes(i - 60));
                app.NewWorldAsync(4310 + (ulong)i); app.FinishGenerating();
                app.StepSeasons(1); app.Autosave();
            }
            var left = ViewerApp.SaveFiles();
            Check(left.Count(ViewerApp.IsAutosave) == ViewerApp.AutosavesKept && left.Count(f => !ViewerApp.IsAutosave(f)) == 1 && File.Exists(app.AutosavePath) && !File.Exists(legacyAuto),
                "saves: the last " + ViewerApp.AutosavesKept + " games' autosaves are kept, the oldest cleared, the manual save untouched");
        }

        /// <summary>The history page after the endings above: a win, a loss, a win, and a loss in another game that was then
        /// loaded again; then an ending replaced, and a damaged file.</summary>
        static void CheckGameHistory(ViewerApp app, ViewerUI ui)
        {
            ui.ShowHistoryPage();
            var rows = ui.HistoryTexts.ToList();
            var games = GameHistory.Load();
            Check(rows.Count == games.Count + 1 && rows[0] == ViewerUI.HistoryTotals(games) && games.Any(g => g.Won) && games.Any(g => !g.Won)
                && rows[1].StartsWith("Lost: The great city, score ") && rows[1].Contains("seed " + games[games.Count - 1].Seed),
                "history: finished games are listed, the latest first: " + string.Join(" | ", rows).Replace("\n", " / "));
            var some = new[] { (Scenarios.City, true, 40.0), (Scenarios.Flame, false, 12.0), (Scenarios.City, false, 74.0) }
                .Select(x => new GameRecord { Scenario = x.Item1, Goal = Scenarios.Def(x.Item1).Name, Won = x.Item2, Score = x.Item3 }).ToList();
            Check(ViewerUI.HistoryTotals(some) == "1 won, 2 lost.\nKeep the flame: 0 won, 1 lost, best score 12\nThe great city: 1 won, 1 lost, best score 74", "history: totals and best score by goal");
            var last = games[games.Count - 1];
            Check(games.Count(last.SameGame) == 1, "history: loading a finished game does not list it again");
            last.Won = true;
            Check(GameHistory.Add(last) && GameHistory.Load().Count == games.Count && GameHistory.Load().Last().Won, "history: the same game ended again replaces its entry");
            File.WriteAllText(GameHistory.FilePath, "{ broken");
            Check(GameHistory.Add(last) && GameHistory.Load().Count == 1 && Directory.GetFiles(ViewerApp.SaveFolder, "kleio-history-damaged-*").Length == 1,
                "history: a damaged file is set aside and a new one begun");
            string was = app.GameId;
            ui.ShowHistoryPage();
            bool began = ui.PlayAgain(0) && ui.MenuPage == "newgame";
            app.FinishGenerating();
            if (app.Backfilling) app.FinishBackfill();
            var st = app.World.Player.Scenario;
            Check(began && app.InGame && !ui.MenuShown && app.GameId != was && app.Seed == last.Seed && app.World.Year == ViewerApp.WarmupYears && st != null && st.Id == last.Scenario && st.Outcome == 0,
                "history: Play again starts a new game with the same goal and seed (" + app.Seed + ")");
        }

        /// <summary>Start a card's game through the start screen and wait for it.</summary>
        static void StartCard(ViewerApp app, ViewerUI ui, string id, ulong seed)
        {
            ui.ShowNewGame();
            ui.SelectGameCard(ui.GameCardIds.ToList().IndexOf(id));
            ui.StartNewGame(seed.ToString());
            app.FinishGenerating();
            if (app.Backfilling) app.FinishBackfill();
        }
    }
}
