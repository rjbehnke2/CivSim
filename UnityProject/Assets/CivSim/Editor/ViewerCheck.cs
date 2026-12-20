using System;
using System.Diagnostics;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace CivSim.Editor
{
    /// <summary>
    /// Phase 5 viewer check: opens Viewer.unity, builds a world through the scene's ViewerApp, steps it 100 seasons in
    /// code, and checks the map (one object per site and per link, colours match settlement state), the panels (bound
    /// to a clone of Viewer.uxml), picking and the clock. Menu: CivSim > Run Viewer Check.
    /// Batch: -executeMethod CivSim.Editor.ViewerCheck.RunBatch
    /// </summary>
    public static class ViewerCheck
    {
        static bool ok;

        [MenuItem("CivSim/Run Viewer Check")]
        public static void RunMenu()
        {
            bool passed = Run();
            EditorUtility.DisplayDialog("CivSim viewer check", passed ? "Passed. See the Console for details." : "FAILED. See the Console.", "OK");
        }

        public static void RunBatch()
        {
            bool passed;
            try { passed = Run(); }
            catch (Exception e) { Debug.LogException(e); passed = false; }
            EditorApplication.Exit(passed ? 0 : 1);
        }

        static void Check(bool condition, string what)
        {
            if (condition) Debug.Log("[CivSim] viewer check ok: " + what);
            else { Debug.LogError("[CivSim] viewer check FAILED: " + what); ok = false; }
        }

        public static bool Run()
        {
            ok = true;
            EditorSceneManager.OpenScene(ViewerSceneBuilder.ScenePath, OpenSceneMode.Single);
            var app = Object.FindAnyObjectByType<ViewerApp>();
            Check(app != null, "scene has a ViewerApp");
            if (app == null) return false;
            Check(app.Map != null && app.Map.MapCamera != null && app.Map.MapCamera.orthographic, "ViewerApp has a MapView with an orthographic camera");
            var doc = app.Document;
            Check(doc != null && doc.panelSettings != null && doc.visualTreeAsset != null && doc.panelSettings.themeStyleSheet != null,
                "UIDocument has PanelSettings (with a theme) and Viewer.uxml");
            if (!ok) return false;

            app.NewWorld(2024);
            var w = app.World;
            Debug.Log("[CivSim] viewer check: world seed 2024 built in " + app.LastCreateMs.ToString("0") + " ms: " + w.Sites.Count + " sites, "
                + w.Edges.Count + " edges, " + w.Settlements.Count + " settlements, year " + w.Year);
            var ui = app.BindUI(doc.visualTreeAsset.CloneTree());
            CheckMap(app, "after build");

            int start = w.Season;
            var sw = Stopwatch.StartNew();
            app.StepSeasons(100);
            double ms = sw.Elapsed.TotalMilliseconds;
            Check(w.Season == start + 100, "stepped 100 seasons (season " + start + " -> " + w.Season + ", " + (ms / 100).ToString("0.00") + " ms per season)");
            CheckMap(app, "after 100 seasons");
            Check(ui.DateText == "Year " + w.Year + ", " + new[] { "Spring", "Summer", "Autumn", "Winter" }[World.SeasonOfYear(w.Season)], "date label reads '" + ui.DateText + "'");

            // Chronicle: newest first, capped.
            int expected = Math.Min(ViewerUI.ChronicleLimit, w.Chronicle.Count);
            bool newestFirst = true;
            for (int i = 1; i < ui.ChronicleItems.Count; i++) if (ui.ChronicleItems[i].Id >= ui.ChronicleItems[i - 1].Id) newestFirst = false;
            Check(ui.ChronicleItems.Count == expected && expected > 0 && newestFirst && ui.ChronicleItems[0] == w.Chronicle[w.Chronicle.Count - 1],
                "chronicle lists " + ui.ChronicleItems.Count + " of " + w.Chronicle.Count + " events, newest first");

            // Select the settlement with the most notables (ties: most people); check the settlement panel and the filter.
            Settlement pick = null;
            foreach (var s in w.Settlements)
                if (s.Alive && (pick == null || s.Notables.Count > pick.Notables.Count || (s.Notables.Count == pick.Notables.Count && s.Population > pick.Population))) pick = s;
            var site = w.Sites[pick.SiteId - 1];
            int picked = app.Map.PickSettlement(w, new Vector2((float)site.X, (float)site.Y));
            Check(picked == pick.Id, "clicking settlement " + pick.Id + "'s disc picks it (got " + picked + ")");
            Check(app.Map.PickSettlement(w, new Vector2(-5, -5)) == 0, "clicking off the map picks nothing");
            app.Select(picked);
            Check(app.SelectedSettlement == pick.Id && ui.SettlementStatsText.Contains("Population " + pick.Population.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
                "settlement panel shows settlement " + pick.Id + ": " + ui.SettlementStatsText.Replace("\n", " | "));
            Check(ui.SettlementStatsText.Contains("artisans") && ui.SettlementStatsText.Contains("Goods") && ui.SettlementStatsText.Contains("Food"),
                "settlement panel shows food, jobs and goods");
            Check(ui.NotableButtonCount == Math.Max(1, pick.Notables.Count), "notables list has " + ui.NotableButtonCount + " entries for " + pick.Notables.Count + " notables");

            ui.FilterBySelection = true;
            int here = 0;
            foreach (var e in w.Chronicle) if (e.Settlement == pick.Id) here++;
            bool allHere = true;
            foreach (var e in ui.ChronicleItems) if (e.Settlement != pick.Id) allHere = false;
            Check(allHere && ui.ChronicleItems.Count == Math.Min(ViewerUI.ChronicleLimit, here), "filtered chronicle: " + ui.ChronicleItems.Count + " events, all in settlement " + pick.Id);
            ui.FilterBySelection = false;

            // Biography: a notable here, or the most recently promoted character anywhere.
            int charId = pick.Notables.Count > 0 ? pick.Notables[0].Id : w.Characters.Count;
            if (charId > 0)
            {
                ui.ShowCharacter(charId);
                var ch = w.CharacterById(charId);
                Check(ui.CharacterText.Contains("Biography") && (ch.Biography.Count == 0 || ui.CharacterText.Contains(ch.Biography[ch.Biography.Count - 1])),
                    "character panel shows " + ViewerUI.NameOf(ch) + "'s biography (" + ch.Biography.Count + " lines)");
            }
            else Debug.LogWarning("[CivSim] viewer check: no characters yet, biography not checked");

            // Clock: 0.5 s at 4 seasons/s is 2 seasons; fast-forward is bounded.
            var clock = app.Clock;
            double budget = clock.FrameBudgetMs;
            clock.FrameBudgetMs = 1e6; // the step count, not this machine's speed, is under test
            clock.Playing = true; clock.FastForward = false; clock.SeasonsPerSecond = 4;
            int s0 = w.Season;
            int n1 = clock.Advance(w, 0.5f);
            clock.FastForward = true;
            int n2 = clock.Advance(w, 0.016f);
            clock.Playing = false; clock.FastForward = false; clock.FrameBudgetMs = budget;
            Check(n1 == 2 && n2 >= 1 && n2 <= clock.FastForwardMaxSteps && w.Season == s0 + n1 + n2, "clock: 0.5 s at 4/s stepped " + n1 + ", one fast-forward frame stepped " + n2);
            Check(clock.Advance(w, 1f) == 0, "clock: paused steps nothing");

            // A new world replaces the map rather than adding to it.
            app.NewWorld(2025);
            CheckMap(app, "after new world (seed 2025)");
            Check(app.Map.transform.childCount == 3 && app.SelectedSettlement == 0, "new world leaves only Edges, Sites and Selection under the map and clears the selection");

            Debug.Log("[CivSim] Viewer check " + (ok ? "PASSED" : "FAILED"));
            return ok;
        }

        static void CheckMap(ViewerApp app, string when)
        {
            var w = app.World;
            var map = app.Map;
            Check(map.SiteObjectCount == w.Sites.Count && map.EdgeObjectCount == w.Edges.Count,
                "map objects " + when + ": " + map.SiteObjectCount + " sites / " + map.EdgeObjectCount + " edges, world has " + w.Sites.Count + " / " + w.Edges.Count);
            int empty = 0, normal = 0, famine = 0, riot = 0, wrong = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var sr = map.SitesRoot.GetChild(i).GetComponent<SpriteRenderer>();
                var s = MapView.SettlementAt(w, w.Sites[i]);
                Color expect;
                if (s == null) { expect = MapView.EmptyColor; empty++; }
                else
                {
                    expect = MapView.StateColor(w, s);
                    var st = MapView.StateOf(w, s);
                    if (st == MapView.SettlementState.Famine) famine++; else if (st == MapView.SettlementState.RecentRiot) riot++; else normal++;
                }
                if (sr == null || sr.color != expect || sr.transform.localScale.x <= 0) wrong++;
            }
            Check(wrong == 0, "site discs " + when + " coloured by state: " + normal + " normal, " + famine + " famine, " + riot + " recent riot, " + empty + " empty (" + wrong + " wrong)");
        }
    }
}
