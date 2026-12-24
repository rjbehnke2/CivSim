using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>
    /// M19: a self-test run inside a built player, from the command line:
    /// <c>Kleio.app/Contents/MacOS/Kleio -kleioSelfTest &lt;report.txt&gt; [-logFile &lt;log&gt;]</c>.
    /// It makes a world from a fixed seed, steps it, starts a scenario, acts with one lever, saves to the persistent
    /// data folder, loads that save fully and then fast (from its snapshot), checks the state hash after each load
    /// against the saved world's, waits for the history backfill of the fast load, lists the packs folder and plays
    /// the built-in template pack, then writes one PASS or FAIL line per check to the report and quits (0 if all
    /// passed, 1 otherwise). A plain static class (one MonoBehaviour per file in a player build); ViewerApp.Start
    /// calls TryStart right after binding the UI.
    /// </summary>
    public static class PlayerSelfTest
    {
        public const string Flag = "-kleioSelfTest";
        public const ulong Seed = 2026;

        /// <summary>True (and the test started) when the command line asks for it; ViewerApp.Start then does nothing else.</summary>
        public static bool TryStart(ViewerApp app)
        {
            string report = Arg(Flag);
            if (report == null || app == null) return false;
            Application.runInBackground = true; // it must not stall when the window is not in front
            app.StartCoroutine(Run(app, report));
            return true;
        }

        sealed class Report
        {
            public readonly StringBuilder Text = new StringBuilder();
            public int Passed, Failed;
            public void Check(bool ok, string what)
            {
                if (ok) Passed++; else Failed++;
                Line((ok ? "PASS " : "FAIL ") + what);
            }
            public void Line(string s) { Text.AppendLine(s); Debug.Log("[Kleio self-test] " + s); }
        }

        static IEnumerator Run(ViewerApp app, string reportPath)
        {
            var r = new Report();
            float firstFrame = Time.realtimeSinceStartup;
            r.Line("Kleio self-test, " + Application.productName + " " + Application.version + " (" + Application.companyName + ", " + Application.identifier + "), "
                + Application.platform + ", scripting " + Backend() + ", Unity " + Application.unityVersion);
            r.Line("startup: first frame " + firstFrame.ToString("F2") + " s after the process started; window " + Screen.width + "x" + Screen.height + ", " + Screen.fullScreenMode);
            yield return null;

            var st = new State();
            var steps = new Action<ViewerApp, Report, State>[] { MakeWorld, PlayScenario, SaveAndLoadFull, LoadFast };
            foreach (var step in steps)
            {
                if (!Safe(step, app, r, st)) break;
                yield return null;
            }

            // The fast load's backfill runs on a worker; Update joins it.
            if (st.FastLoaded)
            {
                var wait = Stopwatch.StartNew();
                while (app.Backfilling && wait.Elapsed.TotalSeconds < 300) yield return null;
                Safe(CheckBackfill, app, r, st);
                yield return null;
            }
            Safe(Packs, app, r, st);
            yield return null;
            Safe(Folder, app, r, st);
            try { if (st.SavePath != null && File.Exists(st.SavePath)) File.Delete(st.SavePath); } catch (Exception) { }

            r.Line((r.Failed == 0 ? "PASSED" : "FAILED") + ": " + r.Passed + " passed, " + r.Failed + " failed, in " + (Time.realtimeSinceStartup - firstFrame).ToString("F1") + " s");
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(reportPath, r.Text.ToString());
            }
            catch (Exception e) { Debug.LogError("[Kleio self-test] could not write the report " + reportPath + ": " + e.Message); r.Failed++; }
            for (int i = 0; i < 5; i++) yield return null;
            Application.Quit(r.Failed == 0 ? 0 : 1);
        }

        sealed class State
        {
            public ulong FreshHash, SavedHash;
            public int StartYear, FullCount, SavedSeason;
            public string SavePath;
            public bool FastLoaded;
        }

        static bool Safe(Action<ViewerApp, Report, State> step, ViewerApp app, Report r, State st)
        {
            try { step(app, r, st); return true; }
            catch (Exception e) { Debug.LogException(e); r.Check(false, step.Method.Name + " threw " + e.GetType().Name + ": " + e.Message); return false; }
        }

        static void MakeWorld(ViewerApp app, Report r, State st)
        {
            var sw = Stopwatch.StartNew();
            app.NewWorld(Seed);
            var w = app.World;
            st.FreshHash = w.StateHash();
            st.StartYear = app.History.StartYear;
            r.Check(w != null && w.Settlements.Count > 0 && app.Map.SiteObjectCount > 0,
                "a world from seed " + Seed + ": " + w.Settlements.Count + " settlements, " + app.Map.SiteObjectCount + " map sites, built in " + sw.ElapsedMilliseconds + " ms (hash " + st.FreshHash.ToString("x16") + ")");
            sw.Restart();
            app.StepSeasons(4 * 30);
            r.Check(w.Year >= 30 && app.History.Count > 0 && app.Keeper.Taken.Count > 0,
                "30 years stepped in " + sw.ElapsedMilliseconds + " ms: year " + w.Year + ", " + app.History.Count + " history samples, " + app.Keeper.Taken.Count + " snapshots kept");
        }

        static void PlayScenario(ViewerApp app, Report r, State st)
        {
            var w = app.World;
            string id = null;
            foreach (var d in Scenarios.All) if (Scenarios.Available(w, d.Id, out _)) { id = d.Id; break; }
            bool started = id != null && app.StartScenario(id);
            r.Check(started && w.Player.Scenario != null && w.Player.Scenario.Id == id, "scenario started: " + (id ?? "none available") + " (target " + (w.Player.Scenario != null ? w.Player.Scenario.Target : 0) + ")");
            app.StepSeasons(4);

            Settlement big = null;
            foreach (var s in w.Settlements) if (s.Alive && (big == null || s.Population > big.Population)) big = s;
            Intervention iv = null;
            foreach (var k in new[] { LeverKind.Drought, LeverKind.Plague, LeverKind.Bounty })
            {
                if (big == null) break;
                iv = app.Act(new InterventionPlan { Kind = k, Settlement = big.Id, Strength = 0.5, Years = 1 });
                if (iv != null) break;
            }
            r.Check(iv != null && w.Player.Interventions.Count > 0 && w.Player.Log.Count > 0,
                "a lever acted: " + (iv != null ? iv.Plan.Kind + " on settlement " + iv.Plan.Settlement : "every lever refused") + "; " + w.Player.Log.Count + " choices in the log");
            app.StepSeasons(4 * 3);
            st.SavedHash = w.StateHash();
            st.SavedSeason = w.Season;
        }

        static void SaveAndLoadFull(ViewerApp app, Report r, State st)
        {
            st.SavePath = Path.Combine(Application.persistentDataPath, "kleio-selftest-save.json");
            Directory.CreateDirectory(Application.persistentDataPath);
            bool saved = app.SaveTo(st.SavePath);
            long bytes = saved && File.Exists(st.SavePath) ? new FileInfo(st.SavePath).Length : 0;
            r.Check(saved && bytes > 0, "saved year " + app.World.Year + " to " + st.SavePath + " (" + bytes / 1024 + " KB)");
            var sw = Stopwatch.StartNew();
            bool loaded = app.LoadFrom(st.SavePath, full: true);
            st.FullCount = app.History.Count;
            r.Check(loaded && app.World.StateHash() == st.SavedHash && app.World.Season == st.SavedSeason && app.LastLoad.StartsWith("replayed"),
                "full load in " + sw.ElapsedMilliseconds + " ms: hash " + app.World.StateHash().ToString("x16") + " = saved " + st.SavedHash.ToString("x16") + "; " + app.LastLoad
                + "; " + st.FullCount + " history samples");
        }

        static void LoadFast(ViewerApp app, Report r, State st)
        {
            var sw = Stopwatch.StartNew();
            bool loaded = app.LoadFrom(st.SavePath);
            st.FastLoaded = loaded;
            r.Check(loaded && app.World.StateHash() == st.SavedHash && app.World.Season == st.SavedSeason && app.LastLoad.StartsWith("snapshot at year"),
                "fast load in " + sw.ElapsedMilliseconds + " ms: hash " + app.World.StateHash().ToString("x16") + " = saved; " + app.LastLoad + "; backfilling " + app.Backfilling);
        }

        static void CheckBackfill(ViewerApp app, Report r, State st)
        {
            r.Check(!app.Backfilling && app.LastBackfill != null && app.History.StartYear == st.StartYear && app.History.Count == st.FullCount
                && app.World.StateHash() == st.SavedHash,
                "history backfill finished: " + app.LastBackfill + "; charts from year " + app.History.StartYear + ", " + app.History.Count + " samples (a full load had " + st.FullCount + ")");
        }

        static void Packs(ViewerApp app, Report r, State st)
        {
            string folder = ViewerApp.EnsureUserPackFolder();
            string template = Path.Combine(folder, "builtin-template.json");
            var files = ViewerApp.PackFiles();
            var names = new List<string>();
            foreach (var f in files) names.Add(Path.GetFileName(f));
            // A player inside the repository (Builds/Kleio.app) also finds the repository's data folder above it; elsewhere there is none.
            r.Check(File.Exists(template) && files.Contains(template),
                "packs folder " + folder + " made with builtin-template.json; packs listed [" + string.Join(", ", names) + "] (a data folder above the app: " + (ViewerApp.PackFolder ?? "none") + ")");
            bool used = app.UsePackFile(template, Seed, out string why);
            r.Check(used && DataPack.Current != null && app.World.StateHash() == st.FreshHash,
                "template pack loaded: " + (used ? "a world of seed " + Seed + " with hash " + app.World.StateHash().ToString("x16") + " (the built-in world's " + st.FreshHash.ToString("x16") + ")" : why));
            bool reset = app.ResetPack(Seed);
            r.Check(reset && DataPack.Current == null && app.World.StateHash() == st.FreshHash, "back to the built-in definitions");
        }

        static void Folder(ViewerApp app, Report r, State st)
        {
            string p = Application.persistentDataPath.Replace('\\', '/');
            // Unity uses the bundle id where there is no company/product folder yet.
            r.Check(p.EndsWith("/Application Support/" + Application.companyName + "/" + Application.productName) || p.EndsWith("/Application Support/" + Application.identifier), "persistentDataPath " + Application.persistentDataPath);
        }

        static string Backend()
        {
#if ENABLE_IL2CPP
            return "IL2CPP";
#elif ENABLE_MONO
            return "Mono";
#else
            return "?";
#endif
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
