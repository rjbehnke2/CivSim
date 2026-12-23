using System;
using System.IO;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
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
    /// the clock as it was; a forced win and a forced loss show the banner with the right words while time runs on; a
    /// loaded save whose scenario had ended gets a note; autosave writes every AutosaveYears and Continue and the load
    /// list load the newest. Saves go to a temporary folder (ViewerApp.SaveFolderOverride), never the player's.
    /// </summary>
    public static partial class ViewerCheck
    {
        static void CheckMenu(ViewerApp app, ViewerUI ui)
        {
            string folder = Path.Combine(Path.GetTempPath(), "kleio-viewercheck-saves");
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
            ui.HideMenu();
            Check(!ui.MenuShown && !ui.PanelsHidden, "menu: hiding the start screen brings the panels back");

            // The cards.
            ui.ShowNewGame();
            var ids = Scenarios.All.Select(d => d.Id).Concat(new[] { ViewerUI.FreePlayId }).ToList();
            var texts = ui.GameCardTexts.ToList();
            Check(ui.MenuPage == "newgame" && ui.GameCardIds.SequenceEqual(ids) && texts.Count == 8,
                "menu: New game shows eight cards, Core's seven scenarios in order and Free play: " + string.Join(", ", ids));
            var p = new SimParams();
            string[] expected = { "Gentle", "Hard", "Gentle", "Hard", "Fair", "Fair", "Fair", "No goal" };
            bool cardsOk = true; string badCard = null;
            for (int i = 0; i < ids.Count; i++)
            {
                string want = ViewerUI.CardName(ids[i]) + "\n" + ViewerUI.CardGoal(ids[i], p) + "\n" + expected[i];
                if (texts[i] != want || ViewerUI.Difficulty(ids[i]) != expected[i]) { cardsOk = false; badCard = badCard ?? texts[i].Replace("\n", " / ") + " (want " + expected[i] + ")"; }
            }
            Check(cardsOk, "menu: each card has its name, a one-sentence goal and its difficulty from the M18 wins with no player (62/8/50/8/38/25/46%: " + string.Join(", ", expected) + ")" + (badCard != null ? "; first wrong: " + badCard : ""));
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
            Check(clock.Playing && !ui.PauseShown && clock.Advance(world, 0.5f) == 2 && world.Season == s1 + 2 && ui.BannerShown, "menu: time keeps running under the banner (2 seasons in 0.5 s)");
            ui.ClickMenuButton("outcomeDismissButton");
            app.StepSeasons(4);
            ui.TickMenu();
            Check(!ui.BannerShown, "menu: Dismiss hides the banner and it stays hidden");
            Check(app.StartScenario(Scenarios.City), "menu: the scenario starts again for the loss");
            var st2 = world.Player.Scenario;
            ui.TickMenu();
            st2.Outcome = -1; st2.OutcomeSeason = world.Season; st2.Status = "time ran out";
            ui.TickMenu();
            int s2 = world.Season;
            Check(ui.BannerShown && !ui.BannerWon && ui.BannerTitleText == "Lost: The great city" && ui.BannerText.StartsWith("Score " + st2.Score.ToString("F0") + ". Time ran out in year " + world.Year + ".")
                && clock.Advance(world, 0.5f) == 2 && world.Season == s2 + 2, "menu: a forced loss shows the banner and time runs on: '" + ui.BannerTitleText + "' '" + ui.BannerText + "'");

            // A save whose scenario has ended: a note on loading, not the banner.
            Check(app.SaveTo(ViewerApp.SavePath), "menu: the lost game saves");
            Check(app.LoadGame(ViewerApp.SavePath) && app.World.Player.Scenario != null && app.World.Player.Scenario.Outcome == -1 && !ui.BannerShown && ui.HintShown
                && ui.HintText == ViewerUI.EndedNote(app.World, app.World.Player.Scenario) && app.InGame && clock.Playing,
                "menu: loading it shows a note, not the banner: " + ui.HintText);
            ui.ClickMenuButton("outcomeNewGameButton"); // the banner's New game (it works hidden too)
            Check(ui.MenuShown && ui.MenuPage == "newgame" && !app.InGame && File.Exists(ViewerApp.AutosavePath) && clock.SeasonsPerSecond == ViewerApp.BackdropSpeed,
                "menu: the banner's New game autosaves the game and opens the cards, the old world running on behind them");
            File.Delete(ViewerApp.AutosavePath);
            File.Delete(ViewerApp.SavePath);

            // Autosave, then Continue and Load pick the newest.
            StartCard(app, ui, ViewerUI.FreePlayId, 4300);
            world = app.World;
            int startYear = world.Year;
            app.StepSeasons(4 * (ViewerApp.AutosaveYears - 1));
            bool early = app.MaybeAutosave();
            app.StepSeasons(4);
            bool due = app.MaybeAutosave(), writing = app.Autosaving, again = app.MaybeAutosave(), wrote = app.FinishAutosave();
            int autoSeason = world.Season;
            Check(!early && due && writing && !again && wrote && !app.Autosaving && File.Exists(ViewerApp.AutosavePath) && app.LastAutosaveYear == startYear + ViewerApp.AutosaveYears
                && CivSim.Core.Save.SaveGame.Parse(File.ReadAllText(ViewerApp.AutosavePath)).Season == autoSeason,
                "menu: autosave waits " + ViewerApp.AutosaveYears + " years, then writes on a worker (year " + app.LastAutosaveYear + ")");
            // One due a year past a rewind snapshot comes with it instead, and the two share one copy of the world.
            while (world.Year % ViewerApp.SnapshotYears != ViewerApp.SnapshotYears - 4 || World.SeasonOfYear(world.Season) != 0) app.StepSeasons(1);
            Check(app.SaveTo(ViewerApp.SavePath) && app.LoadGame(ViewerApp.SavePath), "menu: a game loaded 4 years before a rewind snapshot");
            world = app.World;
            int last = app.LastAutosaveYear, shared = 0;
            while (shared == 0 && world.Year < last + 2 * ViewerApp.AutosaveYears) { app.StepSeasons(1); if (app.MaybeAutosave()) shared = world.Year; }
            Check(app.FinishAutosave() && shared == last + ViewerApp.AutosaveYears - 1 && shared % ViewerApp.SnapshotYears == 0 && app.Keeper.Taken[app.Keeper.Taken.Count - 1].Season == world.Season,
                "menu: the autosave due in year " + (last + ViewerApp.AutosaveYears) + " comes with the rewind snapshot of year " + shared);
            var kept = CivSim.Core.Save.SaveGame.Parse(File.ReadAllText(ViewerApp.AutosavePath));
            Check(CivSim.Core.Save.Replay.Load(kept).StateHash() == kept.Hash && !File.Exists(ViewerApp.AutosavePath + ".part"), "menu: an autosave written while the game runs loads to its hash");
            app.StepSeasons(8);
            int manualSeason = world.Season;
            Check(app.SaveTo(ViewerApp.SavePath), "menu: a manual save as well");
            File.SetLastWriteTimeUtc(ViewerApp.AutosavePath, DateTime.UtcNow.AddMinutes(1)); // the autosave is the newer
            app.StepSeasons(8);
            ui.ClickMenuButton("pauseMainMenuButton");
            var autoAgain = app.World.Season; // Main menu autosaved again, at this season
            File.SetLastWriteTimeUtc(ViewerApp.AutosavePath, DateTime.UtcNow.AddMinutes(2));
            Check(ui.MenuShown && !app.InGame && ui.ContinueShown && ui.ContinueNoteText.StartsWith("Autosave: Free play, year " + World.YearOf(autoAgain)),
                "menu: Main menu autosaves; Continue shows the newest save: " + ui.ContinueNoteText);
            Check(ui.ClickContinue() && app.World.Season == autoAgain && app.InGame && !ui.MenuShown && clock.Playing,
                "menu: Continue loads the autosave, the newer (season " + app.World.Season + ")");
            File.SetLastWriteTimeUtc(ViewerApp.SavePath, DateTime.UtcNow.AddMinutes(5));
            Check(ViewerApp.NewestSave() == ViewerApp.SavePath && app.Continue() && app.World.Season == manualSeason, "menu: with the manual save newer, Continue loads it (season " + app.World.Season + ")");
            ui.ShowPauseLoad();
            var rows = ui.LoadRowTexts.ToList();
            Check(ui.PauseShown && ui.PauseLoadShown && rows.Count == 2 && rows[0].StartsWith("Your save: Free play, year " + World.YearOf(manualSeason)) && rows[1].StartsWith("Autosave: Free play, year " + World.YearOf(autoAgain)),
                "menu: the pause menu's Load lists both saves: " + string.Join(" | ", rows));
            ui.OnEscape();
            Check(ui.PauseShown && !ui.PauseLoadShown, "menu: Esc in the load list goes back to the pause menu");
            ui.ShowPauseLoad();
            ui.ClickLoadRow(1);
            Check(app.World.Season == autoAgain && !ui.PauseShown && clock.Playing, "menu: picking the autosave loads it");
            clock.FrameBudgetMs = budget;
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
