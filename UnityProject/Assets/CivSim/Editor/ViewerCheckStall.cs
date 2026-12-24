using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// What keeps the game from freezing, or from seeming to (6.37): frames in step with the screen; loading, rewinding and
    /// saving on a worker, with a note on the screen, giving what the waiting kind gives; a save that does not replay changing
    /// nothing; a fault in one part of a frame not stopping the others, and one in the world stopping time and saves; a game
    /// asked for while the start screen's world is still being built; the watchdog's log. Alone, in half a minute:
    /// -executeMethod CivSim.Editor.ViewerCheck.RunStallBatch
    /// </summary>
    public static partial class ViewerCheck
    {
        public static void RunStallBatch()
        {
            ok = true;
            try
            {
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(ViewerSceneBuilder.ScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
                var app = UnityEngine.Object.FindAnyObjectByType<ViewerApp>();
                app.NewWorld(2024);
                var ui = app.BindUI(app.Document.visualTreeAsset.CloneTree());
                CheckStalls(app, ui);
            }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static void CheckStalls(ViewerApp app, ViewerUI ui)
        {
            string was = ViewerApp.SaveFolderOverride, folder = Path.Combine(Path.GetTempPath(), "kleio-stall-check-" + Process.GetCurrentProcess().Id);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            ViewerApp.SaveFolderOverride = folder;
            try
            {
                CheckPacing();
                CheckHeld(app);
                CheckOpening(app, ui, folder);
                CheckFaults(app, ui);
                CheckWatchdog(Path.Combine(folder, "logs"));
            }
            finally { ViewerApp.SaveFolderOverride = was; Directory.Delete(folder, true); }
        }

        // Remote play thinks between moves (6.40): time held stands still and is not owed after; let go, it runs on.
        static void CheckHeld(ViewerApp app)
        {
            var c = new SimClock { Playing = true, SeasonsPerSecond = 4, Held = true };
            int season = app.World.Season, held = 0;
            for (int i = 0; i < 20; i++) held += c.Advance(app.World, 1f);
            bool stood = held == 0 && app.World.Season == season && c.Playing;
            c.Held = false;
            int ran = c.Advance(app.World, 0.3f);
            Check(stood && ran == 1, "a held clock stands still (" + held + " seasons in 20 s), then goes on (" + ran + " in 0.3 s)");
        }

        static void CheckPacing()
        {
            int level = QualitySettings.GetQualityLevel(), least = int.MaxValue;
            for (int i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i, false); least = Math.Min(least, QualitySettings.vSyncCount); }
            QualitySettings.SetQualityLevel(level, false);
            int vsync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            ViewerApp.PaceFrames();
            Check(least >= 1 && QualitySettings.vSyncCount >= 1 && Application.targetFrameRate == ViewerApp.MostFrames,
                "frames wait for the screen: at least " + least + " refresh in every quality level, " + QualitySettings.vSyncCount + " once the app has started, and at most " + Application.targetFrameRate + " a second");
            QualitySettings.vSyncCount = vsync; Application.targetFrameRate = rate;
        }

        static void CheckOpening(ViewerApp app, ViewerUI ui, string folder)
        {
            app.NewWorld(77);
            app.StepSeasons(4 * 45);
            string file = Path.Combine(folder, "kleio-save-1.json");
            bool saved = false;
            app.SaveAsync(file, x => saved = x);
            bool writing = app.Autosaving;
            app.FinishAutosave();
            Check(writing && saved && File.Exists(file), "a manual save is written on a worker and reported when it is done");
            ulong hash = app.World.StateHash();

            app.LoadFrom(file, true);
            var years = app.History.Years.ToList(); var people = app.History.Population.ToList();
            bool sameSync = app.World.StateHash() == hash;
            app.StepSeasons(8);
            var before = app.World;
            bool? heard = null;
            var sw = Stopwatch.StartNew();
            bool began = app.OpenAsync(file, true, false, x => heard = x);
            double held = sw.Elapsed.TotalMilliseconds;
            bool noted = ui.BusyShown && app.Generating && app.World == before && heard == null && !app.SaveTo(file);
            ui.OnEscape();
            noted &= !ui.PauseShown;
            app.Frame(0.02f); // it waits without holding the window up
            app.WaitForOpening();
            Check(began && noted && held < 200, "a load with history goes on behind a note, the window held up " + held.ToString("0") + " ms, the old world shown meanwhile and not saved, Esc doing nothing");
            Check(heard == true && !ui.BusyShown && sameSync && app.World.StateHash() == hash && app.History.Years.SequenceEqual(years) && app.History.Population.SequenceEqual(people),
                "it gives the same world and history as loading at once (" + years.Count + " years)");

            int year = app.World.Year;
            app.RewindTo(year - 7);
            ulong back = app.World.StateHash();
            app.LoadFrom(file);
            heard = null;
            began = app.RewindAsync(year - 7, x => heard = x);
            app.WaitForOpening();
            Check(began && heard == true && app.World.Year == year - 7 && app.World.StateHash() == back, "a rewind on a worker gives the same world as one at once (year " + app.World.Year + ")");

            // A save whose choices no longer apply (another build's, or damaged): nothing changes, nothing is thrown.
            app.LoadFrom(file);
            var bad = app.Save(); bad.Snapshots.Clear(); bad.Hash = 0;
            bad.Log.Insert(0, new PlayerAction { Season = 4, Kind = PlayerActionKind.Intervene, Plan = new InterventionPlan { Kind = LeverKind.Drought, Settlement = 9999, Strength = 1, Years = 1 } });
            var kept = app.World; bool threw = false, loaded = true;
            try { loaded = app.Load(bad); } catch (Exception) { threw = true; }
            Check(!threw && !loaded && app.World == kept && !app.Generating, "a save whose choices no longer apply is refused and the world kept");

            // Leaving a game for its oldest autosave: writing the game left must not crowd that file out.
            app.LoadGame(file);
            for (int i = 0; i < ViewerApp.AutosavesKept; i++)
            {
                string auto = Path.Combine(folder, "kleio-autosave-2000010" + i + "-000000.json");
                File.Copy(file, auto); File.SetLastWriteTimeUtc(auto, new DateTime(2000, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc));
            }
            app.StepSeasons(4);
            string oldest = Path.Combine(folder, "kleio-autosave-20000100-000000.json");
            app.OpenAsync(oldest, false, true, x => heard = x);
            app.WaitForOpening();
            Check(heard == true && File.Exists(oldest) && app.GameId == "20000100-000000", "the oldest autosave can be loaded from a game that autosaves as it is left");
            app.LeaveGame(); app.FinishAutosave();

            app.NewWorldAsync(5, true);
            heard = null;
            began = app.OpenAsync(null, false, true, x => heard = x);
            app.WaitForOpening();
            Check(began && heard == true && app.InGame, "Continue works while the start screen's world is still being built");
            app.LeaveGame(); app.FinishAutosave();
            app.NewWorldAsync(5, true);
            began = app.NewGameAsync(null, 6);
            string progress = "";
            var wait = Stopwatch.StartNew();
            while (progress.Length == 0 && wait.Elapsed.TotalSeconds < 60) { progress = app.BuildProgress; Thread.Sleep(1); }
            app.FinishGenerating();
            Check(began && app.Seed == 6 && app.InGame && progress.Length > 0, "so does New game, which says how far it is ('" + progress + "')");
            app.LeaveGame(); app.FinishAutosave();
        }

        static void CheckFaults(ViewerApp app, ViewerUI ui)
        {
            app.NewWorld(2024);
            app.Clock.Playing = true; app.Clock.FastForward = false; app.Clock.SeasonsPerSecond = 10;
            int season = app.World.Season, faults = app.Faults; bool threw = false;
            var map = app.Map; app.Map = null; // everything about the map fails
            try { for (int i = 0; i < 20 && app.World.Season < season + 5; i++) app.Frame(0.11f); } catch (Exception) { threw = true; } // a busy machine skips a turn now and then
            app.Map = map;
            Check(!threw && app.World.Season >= season + 5 && app.Faults > faults && !app.WorldBroken, "faults in drawing the map are logged and time runs on (" + (app.World.Season - season) + " seasons)");

            string file = Path.Combine(ViewerApp.SaveFolder, "kleio-save-2.json");
            app.SaveTo(file);
            season = app.World.Season;
            var after = app.Clock.AfterStep;
            app.Clock.AfterStep = _ => throw new InvalidOperationException("the check's fault");
            app.Clock.Playing = true; threw = false;
            try { for (int i = 0; i < 5; i++) app.Frame(0.11f); } catch (Exception) { threw = true; }
            Check(!threw && app.WorldBroken && !app.Clock.Playing && ui.HintShown && ui.HintText.Contains("went wrong") && !app.SaveTo(file) && app.World.Season == season + 1,
                "a fault in the world stops time at once and says so, and that world is not saved: '" + ui.HintText + "'");
            app.Clock.AfterStep = after;
            Check(app.LoadGame(file) && !app.WorldBroken && app.World.Season == season, "the save made before it loads and plays on");
            app.LeaveGame(); app.FinishAutosave();
            app.Clock.Playing = false;
        }

        static void CheckWatchdog(string folder)
        {
            Directory.CreateDirectory(folder);
            string killed = Path.Combine(folder, "session-20000101-000000-999999.log");
            File.WriteAllText(killed, "00:00:00  Kleio\n");
            Watchdog.Start(folder, 0.6, false);
            string log = Watchdog.LogPath;
            for (int i = 0; i < 5; i++) { Watchdog.Beat(42, 81); Thread.Sleep(50); }
            int calm = Watchdog.Stalls;
            Watchdog.Doing = "the check's stall";
            for (int i = 0; i < 50; i++) Debug.LogWarning("[CivSim] the same warning");
            Thread.Sleep(1500);
            Watchdog.Beat(42, 81);
            Thread.Sleep(600);
            Watchdog.Away(); Thread.Sleep(1200);
            int stalls = Watchdog.Stalls;
            Watchdog.Stop();
            string text = File.ReadAllText(log);
            int warned = text.Split(new[] { "the same warning" }, StringSplitOptions.None).Length - 1;
            Check(calm == 0 && stalls == 1 && text.Contains("STALL") && text.Contains("while the check's stall") && text.Contains("seed 42, season 81 (year 20)") && text.Contains("the stall ended"),
                "the watchdog logs a stall with what was being done, the seed and the season, once, and none while the app is away");
            Check(warned >= 1 && warned <= 2 && text.TrimEnd().EndsWith("closed") && Watchdog.UnclosedBefore == killed && text.Contains("did not close by itself"),
                "its log counts repeated warnings instead of repeating them, closes, and names the earlier session that did not");
        }
    }
}
