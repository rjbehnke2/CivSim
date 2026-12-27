using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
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
    /// to a clone of Viewer.uxml), picking and the clock; then the story layer (names instead of ids, "Why?" from a
    /// chronicle click with navigation and back, biographies, map labels), and after 160 years the timeline, the
    /// Faith map mode, each settlement's ideas against IdeaSystem.Share, and the Faiths tab. Third pass: after 220 years
    /// (religions exist), the religion layers on the map (temple and holy-site markers, rivalry lines), the temple
    /// panel, notables by role, religions in the Faiths tab and legend, and the History tab's recorder (sampled every
    /// year while stepping, checked against the world at each sample) and charts (drawn into an offscreen Painter2D).
    /// Fourth pass: technology and soil (Core's tech bookkeeping against the chronicle, cached multipliers, the
    /// Technology and Soil map modes and legends, every settlement's Technology section, the Technology tab and its
    /// map highlight, technology and soil history series), and that none of it changes the state hash. Fifth pass:
    /// polities (Core's membership bookkeeping, the Polity map mode with capitals, realm lines and legend, every
    /// settlement's Polity section, the Polities tab with its detail view, member rings and Why? links, polity history
    /// series), again without changing the state hash. Sixth pass: wars (after the 220-year checks the world runs on,
    /// still sampling, until two wars are going on and a tribute is owed): Core's war bookkeeping against the
    /// chronicle, levies and weariness, the Wars map mode (colours, side rings, fronts and front lines, recent
    /// conquests, tribute lines, legend), every settlement's War section and battle list, the Wars tab with its detail
    /// view (sides, strength, generals, chronicle, map highlight), war relations in every polity's detail view, and
    /// the war history series; again without changing the state hash. Seventh pass: trade (ViewerCheckTrade.cs). Eighth pass: character AI (ViewerCheckMinds.cs).
    /// Ninth pass: player agency (ViewerCheckPlayer.cs); tenth: saves. Eleventh pass: the M14 levers' controls and data packs (ViewerCheckFate.cs).
    /// Menu: CivSim > Run Viewer Check.
    /// Batch: -executeMethod CivSim.Editor.ViewerCheck.RunBatch
    /// </summary>
    public static partial class ViewerCheck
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

        /// <summary>Only the start screen, new game, pause, banner and autosave: a quick check while working on them.</summary>
        public static void RunMenuBatch()
        {
            ok = true;
            try
            {
                EditorSceneManager.OpenScene(ViewerSceneBuilder.ScenePath, OpenSceneMode.Single);
                var app = Object.FindAnyObjectByType<ViewerApp>();
                app.UseSkin(Skins.Asked() ?? Skins.Default);
                app.NewWorld(2024);
                CheckMenu(app, app.BindUI(app.Document.visualTreeAsset.CloneTree()));
            }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>Only the faith legend's star, the Trade views and the levers of fate: a quick check while working on them.</summary>
        public static void RunTradeFateBatch()
        {
            ok = true;
            try
            {
                EditorSceneManager.OpenScene(ViewerSceneBuilder.ScenePath, OpenSceneMode.Single);
                var app = Object.FindAnyObjectByType<ViewerApp>();
                app.UseSkin(Skins.Asked() ?? Skins.Default);
                app.NewWorld(2024);
                var ui = app.BindUI(app.Document.visualTreeAsset.CloneTree());
                app.StepSeasons(4 * 100);
                ui.SetMapMode(MapView.MapMode.Faith);
                CheckStar(app, ui);
                CheckTrade(app, ui);
                CheckFateControls(app, ui);
            }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>The faith legend's holy site is the map's own star, not a dot.</summary>
        static void CheckStar(ViewerApp app, ViewerUI ui)
        {
            Check(app.Map.StarSprite != null && ui.HolyLegendSprite == app.Map.StarSprite && ui.LegendItemTexts.Contains("holy site (star)"), "the faith legend marks holy sites with the map's star");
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

            app.UseSkin(Skins.Asked() ?? Skins.Default); // -kleioSkin <id>
            Debug.Log("[CivSim] viewer check: in the skin " + Skins.Current.Name);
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
            int picked = app.Map.PickSettlement(w, app.Map.At(site));
            Check(picked == pick.Id, "clicking settlement " + pick.Id + "'s disc picks it (got " + picked + ")");
            Check(app.Map.PickSettlement(w, new Vector2(-5, -5)) == 0, "clicking off the map picks nothing");
            app.Select(picked);
            Check(app.SelectedSettlement == pick.Id && ui.SettlementStatsText.Contains("Population " + pick.Population.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
                "settlement panel shows settlement " + pick.Id + ": " + ui.SettlementStatsText.Replace("\n", " | "));
            Check(ui.SettlementStatsText.Contains("artisans") && ui.SettlementStatsText.Contains("Goods") && ui.SettlementStatsText.Contains("Food"),
                "settlement panel shows food, jobs and goods");
            Check(ui.NotableButtonCount == Math.Max(1, pick.Notables.Count), "notables list has " + ui.NotableButtonCount + " entries for " + pick.Notables.Count + " notables");
            CheckNotableRoles(app, ui, pick);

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
                string bio = Biography.Of(ui.Story, charId).TrimEnd();
                Check(ui.CharacterTitleText == Names.Character(w, charId) && ui.CharacterText.EndsWith(bio) && bio.Length > 0,
                    "character panel shows " + ui.CharacterTitleText + "'s Biography text (" + bio.Split('\n').Length + " lines): "
                    + bio.Split('\n')[0]);
            }
            else Debug.LogWarning("[CivSim] viewer check: no characters yet, biography not checked");

            CheckNames(app, ui, pick);
            CheckWhy(app, ui);

            // Run on to 220 years after creation, so religions exist and the timeline covers two centuries. Step season
            // by season through the clock (as play does) and check each history sample against the world as it is taken.
            int target = start + 4 * 220;
            sw.Restart();
            var h = app.History;
            int samples = h.Count, compared = 0, mismatched = 0;
            string firstMismatch = null;
            while (w.Season < target)
            {
                app.Clock.Step(w);
                if (h.Count == samples) continue;
                samples = h.Count;
                compared++;
                string bad = SampleMismatch(w, h);
                if (bad != null) { mismatched++; if (firstMismatch == null) firstMismatch = "year " + h.Years[h.Count - 1] + ": " + bad; }
            }
            app.StepSeasons(0);
            Check(compared > 0 && mismatched == 0, "history: " + compared + " samples checked against the world when taken (population, settlements, temples, "
                + "top ideas' holders, mean techniques known, median soil, polities standing, share in a polity, mean legitimacy, every settlement's population, food stores, majority belief, techniques, soil and polity); " + mismatched + " differ" + (firstMismatch != null ? ", first " + firstMismatch : ""));
            Debug.Log("[CivSim] viewer check: stepped to year " + w.Year + " in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s: " + w.Ideas.Count
                + " ideas, " + w.Chronicle.Count + " events");
            CheckTimeline(app, ui);
            CheckFaith(app, ui);
            CheckSettlementIdeas(app, ui);
            CheckFaithsTab(app, ui);
            CheckReligionMap(app, ui);
            CheckTemplePanel(app, ui);
            CheckHistory(app, ui);
            CheckTechnology(app, ui);
            CheckPolities(app, ui);
            StepToWars(app, ui);
            CheckWars(app, ui);
            CheckTrade(app, ui);
            CheckMinds(app, ui);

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

            // Synthetic minds on this world (it is replaced next).
            CheckMindsSynthetic(app, ui);

            // Player agency: views on this world, then a twin-world game through the viewer (on a world of its own).
            CheckPlayer(app, ui);

            // A new world replaces the map rather than adding to it.
            app.NewWorld(2025);
            CheckMap(app, "after new world (seed 2025)");
            Check(app.Map.transform.childCount == 30 && app.Map.ReachShown.Count == 0 && ui.Plan.Settlement == 0 && ui.InterventionIds.Count == 0 && app.Map.HighlightCharacter == 0 && app.SelectedSettlement == 0 && app.Map.HighlightTech == -1 && app.Map.HighlightPolity == 0 && ui.SelectedPolity == 0
                  && app.Map.HighlightWar == 0 && ui.SelectedWar == 0 && !ui.WarDetailVisible,
                "new world leaves only Edges, Rivalries, Realms, Sites, Temples, HolySites, TechRings, Capitals, PolityRings, WarRings, FrontLines, Fronts, Conquests, Tributes, TradeLinks, Roads, Dangers, Accords, Markets, Deposits, Ties, People, Interventions, Reach, ScenarioRegion, ClosedPasses and Selection under the map and clears the selection, highlights, the plan's reach and target");
            Check(app.History.Count == 0 && app.History.StartYear == app.World.Year && app.History.IdeaHolders.Count == 0 && app.History.SettlementPopulation.Count == 0,
                "new world resets the history (" + app.History.Count + " samples, start year " + app.History.StartYear + ")");
            ui.SelectTab(ViewerUI.Tab.History);
            Check(ui.WorldPopulationChart.SampleCount == 0 && ui.WorldPopulationChart.ReadoutText == "no data yet", "History tab of a new world is empty: '" + ui.WorldPopulationChart.ReadoutText + "'");
            app.StepSeasons(4);
            Check(app.History.Count == 1 && ui.WorldPopulationChart.SampleCount == 1, "one year later the history has 1 sample (" + app.History.Count + ") and the chart shows it");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            Check(!ui.WhyVisible && ui.WhyHistoryDepth == 0, "new world closes the Why? panel");
            CheckMenu(app, ui); // M19: the start screen, new game, pause, banner and autosave (ViewerCheckMenu.cs)

            CheckGuide(app, ui); // M19: the How to play guide (ViewerCheckGuide.cs)
            CheckPlaytest(app, app.UI); // faults found by playing (ViewerCheckPlaytest.cs)
            CheckStalls(app, app.UI); // what keeps the game from freezing; it makes worlds of its own (ViewerCheckStall.cs)

            Debug.Log("[CivSim] Viewer check " + (ok ? "PASSED" : "FAILED"));
            return ok;
        }

        static readonly Regex RawId = new Regex(@"#\d|[Ss]ettlement \d|[Cc]haracter \d|band \d");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Names, not ids: settlement title, chronicle rows, notables, map labels and hover text.</summary>
        static void CheckNames(ViewerApp app, ViewerUI ui, Settlement pick)
        {
            var w = app.World;
            string name = Names.Settlement(w, pick.Id);
            Check(ui.SettlementTitleText.StartsWith(name) && !RawId.IsMatch(ui.SettlementTitleText), "settlement panel title is its name: '" + ui.SettlementTitleText + "'");
            int raw = 0, named = 0;
            string sample = null;
            for (int i = 0; i < ui.ChronicleItems.Count; i++)
            {
                string line = ui.ChronicleLine(ui.ChronicleItems[i]);
                if (RawId.IsMatch(line) || line.Length < 10) raw++;
                var e = ui.ChronicleItems[i];
                if (e.Settlement > 0 && line.Contains(Names.Settlement(w, e.Settlement))) { named++; if (sample == null) sample = line; }
            }
            Check(raw == 0 && named > 0, "chronicle rows use names, no '#id' or 'settlement N' (" + ui.ChronicleItems.Count + " rows, " + named
                + " name their settlement, " + raw + " raw), e.g. '" + sample + "'");
            int raids = 0, banded = 0;
            foreach (var e in w.Chronicle)
                if (e.Type == WorldEventType.Raid && e.OtherParty >= 0)
                {
                    raids++;
                    if (ui.ChronicleLine(e).Contains(Names.Raiders(w, e.OtherParty).Substring(4))) banded++;
                }
            Check(raids == 0 || banded == raids, "raids name their band (" + banded + " of " + raids + ")");
            var notables = ui.NotableTexts.ToList();
            bool notablesNamed = pick.Notables.Count == 0 || notables.Count == pick.Notables.Count
                && ui.NotableIds.Select((id, i) => notables[i].StartsWith(Names.Given(w, id)) && !RawId.IsMatch(notables[i])).All(b => b);
            Check(notablesNamed, "notables are named: " + string.Join(" | ", notables.Take(3)));
            bool labelsOk = ui.MapLabelTexts.Count > 0 && ui.MapLabelTexts.Contains(name)
                && ui.MapLabelTexts.All(t => w.Settlements.Any(s => Names.Settlement(w, s.Id) == t));
            Check(labelsOk, "map labels name the " + ui.MapLabelTexts.Count + " largest settlements and the selected one: " + string.Join(", ", ui.MapLabelTexts));
            string hover = ui.HoverText(pick.Id);
            Check(hover.StartsWith(name + ":") && hover.Contains(pick.Population.ToString("N0", Inv)), "hover text: '" + hover + "'");
        }

        /// <summary>Clicking a chronicle event opens its explanation; following a cause and going back work.</summary>
        static void CheckWhy(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var x = ui.Story;
            int row = -1;
            for (int i = 0; i < ui.ChronicleItems.Count && row < 0; i++)
                foreach (var c in ui.ChronicleItems[i].Causes) if (x.Event(c) != null) { row = i; break; }
            Check(row >= 0, "the chronicle has an event with a recorded cause (row " + row + ")");
            if (row < 0) return;
            var e = ui.ChronicleItems[row];
            ui.ClickChronicleRow(row);
            Check(ui.WhyVisible && ui.WhyEventId == e.Id && ui.WhyText == Explain.Why(x, e.Id) && ui.WhyText.Contains("Why:"),
                "clicking chronicle row " + row + " opens Why? for #" + e.Id + ": '" + ui.WhyTitleText + "' (" + ui.WhyText.Split('\n').Length + " lines)");
            int link = -1;
            for (int i = 0; i < ui.WhyLinkIds.Count; i++) if (e.Causes.Contains(ui.WhyLinkIds[i])) { link = i; break; }
            Check(link >= 0, "the explanation links to a direct cause (" + ui.WhyLinkIds.Count + " links: #" + string.Join(", #", ui.WhyLinkIds.Take(8)) + ")");
            if (link < 0) return;
            ulong cause = ui.WhyLinkIds[link];
            ui.ClickWhyLink(link);
            Check(ui.WhyEventId == cause && ui.WhyText == Explain.Why(x, cause) && ui.WhyHistoryDepth == 1,
                "following link #" + cause + " shows its explanation: '" + ui.WhyTitleText + "'");
            ui.WhyBack();
            Check(ui.WhyEventId == e.Id && ui.WhyHistoryDepth == 0, "Back returns to #" + e.Id);
            ui.CloseWhy();
            Check(!ui.WhyVisible, "Close hides the Why? panel");
        }

        /// <summary>The timeline is bounded, non-empty, spans the run, and opens Why? on click.</summary>
        static void CheckTimeline(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ui.FilterBySelection = false;
            ui.SelectTab(ViewerUI.Tab.Timeline);
            int entries = ui.TimelineSections.Sum(s => s.Entries.Count);
            int span = ui.TimelineSections.Count > 0 ? ui.TimelineSections[ui.TimelineSections.Count - 1].ToYear - ui.TimelineSections[0].FromYear + 1 : 0;
            Check(w.Year >= 100 && entries > 0 && entries <= ViewerUI.TimelineEntries && ui.TimelineRowCount == entries && span >= 100,
                "world timeline at year " + w.Year + ": " + ui.TimelineSections.Count + " sections over " + span + " years, " + entries
                + " entries (cap " + ViewerUI.TimelineEntries + "), " + ui.TimelineRowCount + " rows");
            bool raw = ui.TimelineSections.Any(s => s.Entries.Any(en => RawId.IsMatch(en.Text)));
            Check(!raw, "timeline entries use names");
            int pickRow = entries / 2;
            ulong id = ui.TimelineRowEvent(pickRow);
            ui.ClickTimelineRow(pickRow);
            Check(ui.WhyVisible && ui.WhyEventId == id && id != 0, "clicking timeline entry " + pickRow + " opens Why? for #" + id + ": '" + ui.WhyTitleText + "'");
            ui.CloseWhy();

            // Settlement timeline: the largest settlement.
            var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
            app.Select(big.Id);
            ui.FilterBySelection = true;
            int local = ui.TimelineSections.Sum(s => s.Entries.Count);
            bool inScope = ui.TimelineSections.All(s => s.Entries.All(en => Timeline.InScope(en.Event, big.Id)));
            Check(local > 0 && local <= ViewerUI.TimelineEntries && inScope && ui.TimelineRowCount == local,
                "timeline for " + Names.Settlement(w, big.Id) + ": " + local + " entries, all about it");
            ui.FilterBySelection = false;
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        /// <summary>Faith map mode: each disc has its majority belief's colour (grey for none); distinct beliefs differ.</summary>
        static void CheckFaith(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var map = app.Map;
            ui.SetMapMode(MapView.MapMode.Faith);
            int wrong = 0, none = 0, live = 0;
            var faiths = new HashSet<int>();
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                if (s == null) continue;
                live++;
                var expect = s.MajorityBelief > 0 ? MapView.FaithColor(s.MajorityBelief) : MapView.NoFaithColor;
                if (s.MajorityBelief > 0) faiths.Add(s.MajorityBelief); else none++;
                if (map.TownColor(i) != expect) wrong++;
            }
            var colours = faiths.Select(f => MapView.FaithColor(f)).ToList();
            bool distinct = colours.Distinct().Count() == colours.Count && !colours.Contains(MapView.NoFaithColor);
            Check(wrong == 0 && faiths.Count > 0 && distinct && MapView.FaithColor(faiths.First()) == MapView.FaithColor(faiths.First()),
                "Faith map: " + live + " discs match MajorityBelief (" + faiths.Count + " majority beliefs: "
                + string.Join(", ", faiths.Select(f => w.IdeaById(f).Name)) + "; " + none + " grey; " + wrong + " wrong; colours distinct " + distinct + ")");
            Check(ui.LegendText.Contains("majority belief"), "legend explains the faith colours: '" + ui.LegendText + "'");
            CheckMap(app, "in faith mode");
            ui.SetMapMode(MapView.MapMode.State);
            CheckMap(app, "back in state mode");
        }

        /// <summary>Each live settlement's ideas list matches IdeaSystem.Share, and names the majority belief.</summary>
        static void CheckSettlementIdeas(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            int settlements = 0, bad = 0, listed = 0;
            Settlement richest = null;
            int richestCount = -1;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                settlements++;
                app.Select(s.Id);
                var expect = w.Ideas.Where(i => IdeaSystem.Share(s, i.Id) > 0).Select(i => i.Id).OrderBy(i => i).ToList();
                var shown = ui.SettlementIdeaShares.Select(r => r.id).OrderBy(i => i).ToList();
                bool same = expect.SequenceEqual(shown);
                foreach (var (id, share) in ui.SettlementIdeaShares)
                {
                    double truth = IdeaSystem.Share(s, id);
                    if (Math.Abs(truth - share) > 1e-9 || !ui.SettlementIdeasText.Contains(ViewerUI.IdeaShareText(w, id, truth))) same = false;
                }
                bool majority = s.MajorityBelief > 0 ? ui.SettlementIdeasText.StartsWith("Majority belief: " + w.IdeaById(s.MajorityBelief).Name)
                    : ui.SettlementIdeasText.StartsWith("No belief holds a majority");
                if (!same || !majority) bad++;
                listed += shown.Count;
                if (shown.Count > richestCount) { richestCount = shown.Count; richest = s; }
            }
            Check(bad == 0 && listed > 0, "ideas lists of " + settlements + " settlements match IdeaSystem.Share (" + listed + " idea entries, " + bad + " wrong)");
            if (richest != null)
            {
                app.Select(richest.Id);
                Debug.Log("[CivSim] viewer check: ideas in " + Names.Settlement(w, richest.Id) + ": " + ui.SettlementIdeasText.Replace("\n", " | "));
            }
        }

        /// <summary>The Faiths tab lists the most held ideas with holders, settlements and founder, and opens their founding.</summary>
        static void CheckFaithsTab(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ui.SelectTab(ViewerUI.Tab.Faiths);
            var live = w.Ideas.Where(i => !i.Extinct).ToList();
            var ids = ui.FaithIds;
            var texts = ui.FaithTexts.ToList();
            bool sorted = true;
            for (int i = 1; i < ids.Count; i++)
            {
                bool r0 = ViewerUI.IsReligion(w.IdeaById(ids[i - 1])), r1 = ViewerUI.IsReligion(w.IdeaById(ids[i]));
                if (r1 && !r0) sorted = false; // religions come first
                if (r0 == r1 && w.IdeaById(ids[i]).Holders > w.IdeaById(ids[i - 1]).Holders) sorted = false;
            }
            int religionRows = 0;
            bool marked = ui.FaithIsReligion.Count == ids.Count;
            for (int i = 0; i < ids.Count && marked; i++)
            {
                var idea = w.IdeaById(ids[i]);
                bool religion = idea.Temples > 0;
                if (ui.FaithIsReligion[i] != religion) marked = false;
                if (religion)
                {
                    religionRows++;
                    string want = "Religion: " + idea.Temples + (idea.Temples == 1 ? " temple" : " temples") + (idea.HolySite > 0 ? ", holy site " + Names.Settlement(w, idea.HolySite) : "");
                    if (!texts[i].Contains(want)) marked = false;
                }
                else if (texts[i].Contains("Religion:")) marked = false;
            }
            int religionsLive = live.Count(i => i.Temples > 0);
            Check(marked && religionRows == Math.Min(religionsLive, ViewerUI.FaithsShown) && religionRows > 0,
                "Faiths tab marks " + religionRows + " religions (of " + religionsLive + ") with their temples and holy site, before " + (ids.Count - religionRows)
                + " plain beliefs and customs; first: " + texts[0].Replace("\n", " | "));
            bool content = true;
            for (int i = 0; i < ids.Count; i++)
            {
                var idea = w.IdeaById(ids[i]);
                if (!texts[i].StartsWith(idea.Name) || !texts[i].Contains(idea.Holders.ToString("N0", Inv) + " holders")
                    || (idea.FounderId > 0 && !texts[i].Contains("founded by " + Names.Character(w, idea.FounderId))) || RawId.IsMatch(texts[i])) content = false;
            }
            Check(ids.Count == Math.Min(ViewerUI.FaithsShown, live.Count) && ids.Count > 0 && sorted && content,
                "Faiths tab lists " + ids.Count + " of " + live.Count + " live ideas, religions first, most held first in each group, with holders, settlements and founder; top: "
                + (texts.Count > 0 ? texts[0].Replace("\n", " | ") : "-"));
            ui.ClickFaithRow(0);
            var top = w.IdeaById(ids[0]);
            Check(ui.WhyVisible && ui.WhyEventId == top.FoundedEvent, "clicking " + top.Name + " opens the Why? of its founding #" + top.FoundedEvent + ": '" + ui.WhyTitleText + "'");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        // ---------- third pass: religion and history ----------

        /// <summary>Notables are grouped by role (rebels, priests, prophets, rulers) and each sits under its own role.</summary>
        static void CheckNotableRoles(ViewerApp app, ViewerUI ui, Settlement s)
        {
            var ids = ui.NotableIds;
            var groups = ui.NotableGroups;
            bool same = s.Notables.Select(c => c.Id).OrderBy(i => i).SequenceEqual(ids.OrderBy(i => i));
            bool roles = true, ordered = true;
            for (int i = 0; i < ids.Count; i++)
            {
                if (app.World.CharacterById(ids[i]).Role != groups[i]) roles = false;
                if (i > 0 && groups[i] < groups[i - 1]) ordered = false;
            }
            var heads = ui.NotableGroupTexts.ToList();
            var expectHeads = groups.Distinct().Select(g => ViewerUI.RoleGroup(g) + " (" + groups.Count(x => x == g) + ")").ToList();
            Check(same && roles && ordered && heads.SequenceEqual(expectHeads),
                "notables of " + Names.Settlement(app.World, s.Id) + " grouped by role: " + string.Join(", ", heads) + (s.Notables.Count == 0 ? " (none here)" : ""));
        }

        /// <summary>Settlement ids with a live settlement and a standing temple.</summary>
        static Temple StandingTempleOf(World w, Settlement s)
        {
            if (s == null || !s.Alive || s.TempleId <= 0) return null;
            var t = w.Temples[s.TempleId - 1];
            return t.Closed ? null : t;
        }

        static void CheckReligionMap(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var map = app.Map;
            int religions = w.Ideas.Count(i => !i.Extinct && i.Temples > 0);
            int standing = w.Temples.Count(t => !t.Closed);
            Check(religions > 0 && standing > 0, "year " + w.Year + ": " + religions + " religions, " + standing + " standing temples, "
                + w.Characters.Count(c => c.Role == Core.Characters.CharacterRole.Priest) + " priests, " + w.Characters.Count(c => c.Role == Core.Characters.CharacterRole.Prophet) + " prophets");
            foreach (var mode in new[] { MapView.MapMode.Faith, MapView.MapMode.State })
            {
                ui.SetMapMode(mode);
                int shown = 0, wrong = 0;
                float size = 0;
                for (int i = 0; i < w.Sites.Count; i++)
                {
                    var s = MapView.SettlementAt(w, w.Sites[i]);
                    var t = StandingTempleOf(w, s);
                    bool on = map.TempleMarkerShown(i);
                    if (on) { shown++; size = map.TempleMarkerSize(i); }
                    if (on != (t != null) || (t != null && map.TempleMarkerColor(i) != MapView.FaithColor(t.Faith))) wrong++;
                }
                Check(wrong == 0 && shown == standing && map.TemplesRoot.childCount == w.Sites.Count,
                    mode + " map: " + shown + " temple markers for " + standing + " standing temples, each in its faith's colour (" + wrong + " wrong, marker size " + size.ToString("0.00", Inv) + ")");
            }
            ui.SetMapMode(MapView.MapMode.Faith);
            float faithSize = 0, stateSize = 0;
            int any = Enumerable.Range(0, w.Sites.Count).First(i => map.TempleMarkerShown(i));
            faithSize = map.TempleMarkerSize(any);
            ui.SetMapMode(MapView.MapMode.State);
            stateSize = map.TempleMarkerSize(any);
            ui.SetMapMode(MapView.MapMode.Faith);
            Check(faithSize > stateSize, "temples are larger in Faith mode (" + faithSize.ToString("0.00", Inv) + " vs " + stateSize.ToString("0.00", Inv) + ")");

            CheckStar(app, ui);
            // Holy sites: one marker per live settlement that is a religion's holy site.
            var holy = new HashSet<int>(w.Ideas.Where(i => !i.Extinct && i.Temples > 0 && i.HolySite > 0 && w.Settlements[i.HolySite - 1].Alive).Select(i => i.HolySite));
            var marked = new HashSet<int>();
            for (int i = 0; i < w.Sites.Count; i++) if (map.HolySiteMarkerShown(i)) marked.Add(w.Sites[i].SettlementId);
            Check(holy.Count > 0 && holy.SetEquals(marked) && map.HolySitesRoot.childCount == w.Sites.Count,
                "holy-site markers on " + marked.Count + " settlements = religions' holy sites: " + string.Join(", ", holy.Select(id => Names.Settlement(w, id))));

            // Rivalry lines: links whose live ends have standing temples of different faiths, width by strength.
            int lines = 0, wrongLines = 0, expected = 0;
            double strongest = 0;
            var perSettlement = new Dictionary<int, double>();
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var e = w.Edges[i];
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                var ta = StandingTempleOf(w, a); var tb = StandingTempleOf(w, b);
                bool rival = ta != null && tb != null && ta.Faith != tb.Faith;
                if (rival) expected++;
                bool on = map.RivalryLineShown(i);
                if (on) lines++;
                if (on != rival) { wrongLines++; continue; }
                if (!rival) continue;
                double k = Map.Access(e.Distance, w.Params) * Math.Min(ta.Authority, tb.Authority);
                strongest = Math.Max(strongest, k);
                if (Math.Abs(map.RivalryLineWidth(i) - MapView.RivalryWidth(k)) > 1e-5f) wrongLines++;
                perSettlement.TryGetValue(a.Id, out double ra); perSettlement[a.Id] = ra + k;
                perSettlement.TryGetValue(b.Id, out double rb); perSettlement[b.Id] = rb + k;
            }
            Check(wrongLines == 0 && lines == expected && expected > 0 && map.RivalriesRoot.childCount == w.Edges.Count,
                "rivalry lines on " + lines + " links = linked pairs whose temples serve different faiths (" + expected + " expected, " + wrongLines
                + " wrong), width by strength (strongest " + strongest.ToString("0.00", Inv) + ")");
            int agree = perSettlement.Count(kv => Math.Abs(w.Settlements[kv.Key - 1].Rivalry - kv.Value) < 1e-9);
            Debug.Log("[CivSim] viewer check: rivalry lines vs Core's Settlement.Rivalry (summed at the last spring): " + agree + " of " + perSettlement.Count + " settlements agree");

            // Legend: religions apart from plain beliefs.
            var religionIds = w.Ideas.Where(i => !i.Extinct && i.Temples > 0).OrderByDescending(i => i.Temples).ThenBy(i => i.Id).Take(8).Select(i => i.Id).ToList();
            var plainMajority = w.Settlements.Where(s => s.Alive && s.MajorityBelief > 0 && w.IdeaById(s.MajorityBelief).Temples == 0).Select(s => s.MajorityBelief).Distinct().ToList();
            Check(ui.LegendReligions.SequenceEqual(religionIds) && ui.LegendBeliefs.All(id => plainMajority.Contains(id)) && ui.LegendBeliefs.Count == Math.Min(6, plainMajority.Count),
                "faith legend lists " + ui.LegendReligions.Count + " religions (" + string.Join(", ", ui.LegendReligions.Select(id => w.IdeaById(id).Name)) + ") apart from "
                + ui.LegendBeliefs.Count + " plain majority beliefs (" + string.Join(", ", ui.LegendBeliefs.Select(id => w.IdeaById(id).Name)) + ")");
            CheckMap(app, "with religion layers");
        }

        static string N0(double v) { return ((long)Math.Round(v)).ToString("N0", Inv); }

        static void CheckTemplePanel(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            int checkedTemples = 0, bad = 0, withPriest = 0, withRivals = 0;
            string firstBad = null;
            Settlement show = null;
            foreach (var s in w.Settlements)
            {
                if (!s.Alive) continue;
                var t = StandingTempleOf(w, s);
                app.Select(s.Id);
                if (t == null)
                {
                    if (!ui.TempleText.StartsWith("No temple") || ui.HighPriestShown != -1) { bad++; firstBad = firstBad ?? Names.Settlement(w, s.Id) + ": '" + ui.TempleText + "'"; }
                    continue;
                }
                checkedTemples++;
                double need = Simulator.AnnualConsumption(s, w.Params);
                string text = ui.TempleText;
                var want = new List<string>
                {
                    ViewerUI.TempleFaithLine(w, t), "Founded " + ViewerUI.When(t.FoundedSeason), "Authority " + (t.Authority * 100).ToString("0", Inv) + "%",
                    "Stores " + N0(t.Food) + " food", "Relief given " + N0(t.ReliefGiven) + " food", "Tithe this year " + N0(s.TitheYear) + " food",
                    "Pilgrims' offerings this year " + N0(s.PilgrimGoodsYear) + " goods",
                };
                foreach (var idea in w.Ideas) if (!idea.Extinct && idea.Temples > 0 && idea.HolySite == s.Id) want.Add("Holy site of");
                var missing = want.Where(x => !text.Contains(x)).ToList();
                bool priestOk = t.HighPriest > 0 ? ui.HighPriestShown == t.HighPriest && ui.HighPriestText.Contains(Names.Character(w, t.HighPriest)) : ui.HighPriestShown == -1;
                var rivals = new List<int>();
                foreach (var e in w.Edges)
                {
                    Settlement other = Links.At(w, e.A) == s ? Links.At(w, e.B) : Links.At(w, e.B) == s ? Links.At(w, e.A) : null;
                    var ot = StandingTempleOf(w, other);
                    if (ot != null && ot.Faith != t.Faith) rivals.Add(other.Id);
                }
                bool rivalsOk = rivals.OrderBy(i => i).SequenceEqual(ui.TempleRivalIds.OrderBy(i => i)) && rivals.All(r => ui.RivalsText.Contains(Names.Settlement(w, r)));
                if (t.HighPriest > 0) withPriest++;
                if (rivals.Count > 0) withRivals++;
                if (missing.Count > 0 || !priestOk || !rivalsOk)
                {
                    bad++;
                    firstBad = firstBad ?? Names.Settlement(w, s.Id) + ": missing [" + string.Join("; ", missing) + "], priest " + priestOk + ", rivals " + rivalsOk;
                }
                if (show == null || (rivals.Count > 0 && t.HighPriest > 0 && ui.TempleRivalIds.Count > ViewerUI.Rivals(w, show).Count)) show = s;
            }
            Check(checkedTemples > 0 && bad == 0, "temple panel matches the Temple fields in " + checkedTemples + " settlements with temples (" + withPriest
                + " with a high priest, " + withRivals + " with rivals) and says 'No temple' elsewhere; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : ""));
            if (show == null) return;
            app.Select(show.Id);
            Debug.Log("[CivSim] viewer check: temple panel of " + Names.Settlement(w, show.Id) + ": " + ui.TempleText.Replace("\n", " | ") + " | " + ui.HighPriestText
                + " | " + ui.RivalsText.Replace("\n", " | "));
            int hp = ui.HighPriestShown;
            if (hp > 0)
            {
                ui.ClickHighPriest();
                Check(ui.CharacterTitleText == Names.Character(w, hp) && w.CharacterById(hp).Role == Core.Characters.CharacterRole.Priest,
                    "clicking the high priest opens " + ui.CharacterTitleText + "'s biography (role " + w.CharacterById(hp).Role + ")");
                ui.ShowCharacter(-1);
            }
            CheckNotableRoles(app, ui, show);
        }

        /// <summary>Null if the recorder's last sample matches the world now, else what differs.</summary>
        static string SampleMismatch(World w, HistoryRecorder h)
        {
            int i = h.Count - 1;
            if (h.Years[i] != w.Year - 1) return "sample year " + h.Years[i] + " vs " + (w.Year - 1);
            if (h.Population[i] != (float)w.Population) return "population " + h.Population[i] + " vs " + w.Population;
            int alive = w.Settlements.Count(s => s.Alive);
            if (h.Settlements[i] != alive) return "settlements " + h.Settlements[i] + " vs " + alive;
            int temples = w.Temples.Count(t => !t.Closed);
            if (h.Temples[i] != temples) return "temples " + h.Temples[i] + " vs " + temples;
            var alive2 = w.Settlements.Where(s => s.Alive).ToList();
            float mean = alive2.Count > 0 ? (float)(alive2.Sum(s => KnownN(s)) / (double)alive2.Count) : 0f;
            if (h.MeanTechs[i] != mean) return "mean techniques " + h.MeanTechs[i] + " vs " + mean;
            var q = alive2.Select(s => s.SoilQuality).OrderBy(x => x).ToList();
            float median = q.Count == 0 ? float.NaN : (float)(q.Count % 2 == 1 ? q[q.Count / 2] : (q[q.Count / 2 - 1] + q[q.Count / 2]) / 2);
            if (!(h.MedianSoil[i] == median || (float.IsNaN(median) && float.IsNaN(h.MedianSoil[i])))) return "median soil " + h.MedianSoil[i] + " vs " + median;
            int pols = w.Polities.Count(p => !p.Ended);
            if (h.PolitiesStanding[i] != pols) return "polities " + h.PolitiesStanding[i] + " vs " + pols;
            float share = alive2.Count > 0 ? (float)(alive2.Count(s => s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended) / (double)alive2.Count) : 0f;
            if (h.InPolityShare[i] != share) return "share in a polity " + h.InPolityShare[i] + " vs " + share;
            float legit = pols > 0 ? (float)(w.Polities.Where(p => !p.Ended).Sum(p => p.Legitimacy) / pols) : float.NaN;
            if (!(h.MeanLegitimacy[i] == legit || (float.IsNaN(legit) && float.IsNaN(h.MeanLegitimacy[i])))) return "mean legitimacy " + h.MeanLegitimacy[i] + " vs " + legit;
            int wars = w.Wars.Count(x => !x.Ended);
            if (h.WarsActive[i] != wars) return "wars going on " + h.WarsActive[i] + " vs " + wars;
            foreach (var idea in HistoryRecorder.TopIdeas(w, ViewerUI.HistoryIdeas))
                if (!h.IdeaHolders.TryGetValue(idea.Id, out var l) || l[i] != (float)idea.Holders) return idea.Name + " holders";
            foreach (var s in w.Settlements)
            {
                if (!h.SettlementPopulation.TryGetValue(s.Id, out var pop)) return Names.Settlement(w, s.Id) + " not recorded";
                if (pop.Count != h.Count) return Names.Settlement(w, s.Id) + " series length";
                double need = s.Alive ? Simulator.AnnualConsumption(s, w.Params) : 0;
                if (pop[i] != (s.Alive ? (float)s.Population : 0f)) return Names.Settlement(w, s.Id) + " population";
                if (h.SettlementFood[s.Id][i] != (need > 0 ? (float)(s.FoodStores / need) : 0f)) return Names.Settlement(w, s.Id) + " food";
                if (h.SettlementFaith[s.Id][i] != (s.Alive ? s.MajorityBelief : 0)) return Names.Settlement(w, s.Id) + " faith";
                if (h.SettlementTechs[s.Id][i] != (s.Alive ? KnownN(s) : 0)) return Names.Settlement(w, s.Id) + " techniques";
                float soil = h.SettlementSoil[s.Id][i];
                if (s.Alive ? soil != (float)s.SoilQuality : !float.IsNaN(soil)) return Names.Settlement(w, s.Id) + " soil";
                int sp = s.Alive && s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended ? s.PolityId : 0;
                if (h.SettlementPolity[s.Id][i] != sp) return Names.Settlement(w, s.Id) + " polity";
                int sw = sp > 0 ? w.Polities[sp - 1].AtWar : 0;
                if (h.SettlementWar[s.Id][i] != sw) return Names.Settlement(w, s.Id) + " war";
            }
            return TradeSampleMismatch(w, h) ?? MindSampleMismatch(w, h) ?? PlayerSampleMismatch(w, h);
        }

        static void CheckHistory(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int years = w.Year - h.StartYear;
            bool lengths = h.Count == years && h.Stride == 1 && h.Spans.All(x => x == 1)
                && new[] { h.Population, h.Settlements, h.Temples, h.Famines, h.Riots, h.Raids, h.Inventions, h.Losses, h.MeanTechs, h.MedianSoil, h.PolitiesStanding, h.InPolityShare, h.MeanLegitimacy }.All(l => l.Count == years)
                && h.SettlementPolity.Values.All(l => l.Count == years)
                && h.SettlementTechs.Values.All(l => l.Count == years) && h.SettlementSoil.Values.All(l => l.Count == years)
                && h.IdeaHolders.Values.All(l => l.Count == years) && h.SettlementPopulation.Values.All(l => l.Count == years)
                && h.SettlementFood.Values.All(l => l.Count == years) && h.SettlementFaith.Values.All(l => l.Count == years);
            Check(lengths && years >= 200, "history series: " + h.Count + " samples for " + years + " simulated years (years " + h.StartYear + "-" + (w.Year - 1) + "), every series the same length; "
                + h.IdeaHolders.Count + " ideas tracked, " + h.SettlementPopulation.Count + " settlements");
            Check(h.Years.Select((y, i) => y == h.StartYear + i).All(b => b), "history samples are years " + h.StartYear + ".." + h.Years.Last() + " in order");

            // Event counts per year against the chronicle.
            int wrong = 0;
            long famines = 0, riots = 0, raids = 0;
            for (int i = 0; i < h.Count; i++)
            {
                int y = h.Years[i];
                int f = w.Chronicle.Count(e => e.Type == WorldEventType.Famine && World.YearOf(e.Season) == y);
                int r = w.Chronicle.Count(e => e.Type == WorldEventType.Riot && World.YearOf(e.Season) == y);
                int x = w.Chronicle.Count(e => e.Type == WorldEventType.Raid && World.YearOf(e.Season) == y);
                if (h.Famines[i] != f || h.Riots[i] != r || h.Raids[i] != x) wrong++;
                famines += f; riots += r; raids += x;
            }
            Check(wrong == 0 && raids > 0, "famines, riots and raids per year match the chronicle in all " + h.Count + " years (" + famines + " famines, " + riots + " riots, " + raids + " raids; " + wrong + " wrong)");
            int techWrong = 0;
            long inventions = 0, losses = 0;
            for (int i = 0; i < h.Count; i++)
            {
                int y = h.Years[i];
                int a = w.Chronicle.Count(e => e.Type == WorldEventType.TechInvented && World.YearOf(e.Season) == y);
                int b = w.Chronicle.Count(e => e.Type == WorldEventType.TechLost && World.YearOf(e.Season) == y);
                if (h.Inventions[i] != a || h.Losses[i] != b) techWrong++;
                inventions += a; losses += b;
            }
            Check(techWrong == 0 && inventions > 0, "inventions and losses per year match the chronicle in all " + h.Count + " years (" + inventions + " inventions, " + losses + " losses; " + techWrong + " wrong); "
                + "mean techniques known " + h.MeanTechs[0].ToString("0.00", Inv) + " -> " + h.MeanTechs[h.Count - 1].ToString("0.00", Inv) + ", median soil "
                + h.MedianSoil[0].ToString("0.000", Inv) + " -> " + h.MedianSoil[h.Count - 1].ToString("0.000", Inv));

            // Charts: the History tab draws every series, and its readouts match the samples.
            var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
            app.Select(big.Id);
            ui.SelectTab(ViewerUI.Tab.History);
            var top = h.TopTrackedIdeas(ViewerUI.HistoryIdeas);
            var topNow = HistoryRecorder.TopIdeas(w, ViewerUI.HistoryIdeas).Select(i => i.Id).ToList();
            Check(ui.IdeasChart.Lines.Select(l => l.Name).SequenceEqual(top.Select(id => w.IdeaById(id).Name)) && top.SequenceEqual(topNow) && top.Count > 0,
                "ideas chart draws the " + top.Count + " most held ideas: " + string.Join(", ", ui.IdeasChart.Lines.Select(l => l.Name)));
            Check(ui.SettlementHistoryVisible && ui.HistoryCharts.All(c => c == ui.ScenarioChart || c.SampleCount == h.Count) && ui.SettlementFaithChart.IsStrip,
                "History tab: " + ui.HistoryCharts.Count + " charts with " + h.Count + " samples each, including " + Names.Settlement(w, big.Id) + "'s population, food and faith");
            int k = h.Count / 2;
            ui.WorldPopulationChart.SetHover(k);
            string pop = ui.WorldPopulationChart.ReadoutText;
            ui.EventsChart.SetHover(k);
            string ev = ui.EventsChart.ReadoutText;
            ui.SettlementFaithChart.SetHover(h.Count - 1);
            string faith = ui.SettlementFaithChart.ReadoutText;
            string faithWant = big.MajorityBelief > 0 ? w.IdeaById(big.MajorityBelief).Name : "no majority belief";
            Check(pop == "Y" + h.Years[k] + ": people " + ((long)h.Population[k]).ToString("N0", Inv)
                  && ev.StartsWith("Y" + h.Years[k] + ": famines ") && faith == "Y" + h.Years[h.Count - 1] + ": " + faithWant,
                "hover readouts: '" + pop + "', '" + ev + "', '" + faith + "'");
            int idx = ui.WorldPopulationChart.IndexAtFraction(0.5f);
            Check(idx == Mathf.RoundToInt(0.5f * (h.Count - 1)) && ui.WorldPopulationChart.IndexAtFraction(2f) == -1, "hover position to sample: middle -> " + idx + ", off the chart -> none");
            int last = h.Count - 1;
            ui.TechsChart.SetHover(last); ui.SoilChart.SetHover(last); ui.TechEventsChart.SetHover(k); ui.SettlementTechsChart.SetHover(last); ui.SettlementSoilChart.SetHover(last);
            string techR = ui.TechsChart.ReadoutText, soilR = ui.SoilChart.ReadoutText, evR = ui.TechEventsChart.ReadoutText, sTechR = ui.SettlementTechsChart.ReadoutText, sSoilR = ui.SettlementSoilChart.ReadoutText;
            Check(techR.StartsWith("Y" + h.Years[last] + ": techniques ") && soilR.StartsWith("Y" + h.Years[last] + ": soil ") && evR.StartsWith("Y" + h.Years[k] + ": inventions ")
                  && evR.Contains("lost ") && sTechR == "Y" + h.Years[last] + ": techniques " + KnownN(big).ToString("N0", Inv) && sSoilR.StartsWith("Y" + h.Years[last] + ": soil "),
                "technology charts: '" + techR + "', '" + soilR + "', '" + evR + "', " + Names.Settlement(w, big.Id) + " '" + sTechR + "', '" + sSoilR + "'");

            int drawn = 0;
            string error = null;
            foreach (var c in ui.HistoryCharts)
            {
                c.SetHover(c.SampleCount / 3);
                var painter = new Painter2D();
                var image = ScriptableObject.CreateInstance<VectorImage>();
                try
                {
                    c.Draw(painter, 420, 132);
                    if (!painter.SaveToVectorImage(image)) error = error ?? c.Title + ": SaveToVectorImage returned false";
                    else drawn++;
                }
                catch (Exception e) { error = error ?? c.Title + ": " + e.GetType().Name + " " + e.Message; }
                finally { painter.Dispose(); Object.DestroyImmediate(image); }
            }
            Check(error == null && drawn == ui.HistoryCharts.Count, "all " + drawn + " charts render into an offscreen Painter2D without exceptions" + (error != null ? " (" + error + ")" : ""));
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        // ---------- fourth pass: technology and soil ----------

        static bool[] KnownOf(Settlement s) { return s.Techs ?? new bool[Techs.Count]; }
        static int KnownN(Settlement s) { return KnownOf(s).Count(b => b); }
        static string Pc(double v) { return (v * 100).ToString("0", Inv) + "%"; }

        static void CheckTechnology(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var map = app.Map;
            ulong hashBefore = w.StateHash();
            var live = w.Settlements.Where(s => s.Alive).ToList();

            // Core's own bookkeeping, recomputed from the chronicle: inventions, losses and first inventions per technique.
            int bookBad = 0;
            for (int t = 0; t < Techs.Count; t++)
            {
                string name = Techs.All[t].Name;
                var inv = w.Chronicle.Where(e => e.Type == WorldEventType.TechInvented && e.Detail == name).ToList();
                int lost = w.Chronicle.Count(e => e.Type == WorldEventType.TechLost && e.Detail == name);
                ulong first = inv.Count > 0 ? inv.Min(e => e.Id) : 0;
                if (inv.Count != w.TechInventions[t] || lost != w.TechLosses[t] || first != w.TechFirst[t]) bookBad++;
            }
            int totalInv = w.TechInventions.Sum(), totalLost = w.TechLosses.Sum();
            Check(bookBad == 0 && totalInv > 0, "technology at year " + w.Year + ": " + totalInv + " inventions, " + totalLost + " losses, "
                + w.TechFirst.Count(f => f != 0) + " of " + Techs.Count + " techniques invented somewhere; TechInventions, TechLosses and TechFirst agree with the chronicle (" + bookBad + " differ)");

            // Cached effect multipliers against the known techniques. With trade (M11) metalworking works in proportion
            // to its metals' supply (at least MetalFloor) and salt cuts spoilage.
            int cacheBad = 0;
            var tp = w.Params;
            foreach (var s in live)
            {
                var k = KnownOf(s);
                bool trade = tp.TradeEnabled && s.Supply != null;
                double y = 1, c = 1, sp = 1, pl = 1, inv = 1, dg = 1, def = 0;
                for (int t = 0; t < Techs.Count; t++)
                    if (k[t])
                    {
                        var d = Techs.All[t];
                        double m = 1;
                        if (trade && (t == Techs.Bronze || t == Techs.BronzeArms)) m = tp.MetalFloor + (1 - tp.MetalFloor) * Math.Min(s.Supply[(int)Commodity.Copper], s.Supply[(int)Commodity.Tin]);
                        else if (trade && t == Techs.Iron) m = tp.MetalFloor + (1 - tp.MetalFloor) * s.Supply[(int)Commodity.Iron];
                        y *= 1 + m * (d.Yield - 1); c *= 1 + m * (d.Craft - 1); sp *= d.Spoilage; pl *= d.Plague; inv *= d.Invention; dg *= d.Degrade; def += m * d.Defense;
                    }
                if (trade) sp *= 1 - tp.SaltPreserve * s.Supply[(int)Commodity.Salt];
                if (Math.Abs(y - s.TechYield) > 1e-12 || Math.Abs(c - s.TechCraft) > 1e-12 || Math.Abs(sp - s.TechSpoilage) > 1e-12 || Math.Abs(pl - s.TechPlague) > 1e-12
                    || Math.Abs(inv - s.TechInvention) > 1e-12 || Math.Abs(dg - s.TechDegrade) > 1e-12 || Math.Abs(def - s.TechDefense) > 1e-12) cacheBad++;
            }
            Check(cacheBad == 0, "cached effect multipliers of " + live.Count + " settlements equal the products of their known techniques' effects, metals and salt scaled by supply (" + cacheBad + " differ)");

            // Technology map mode.
            ui.SetMapMode(MapView.MapMode.Technology);
            int wrong = 0;
            var levels = new SortedSet<int> { 0 };
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                if (s == null) continue;
                int n = KnownN(s);
                levels.Add(n);
                if (map.TownColor(i) != MapView.TechColor(n)) wrong++;
            }
            var ramp = Enumerable.Range(0, Techs.Count + 1).Select(MapView.TechColor).ToList();
            bool up = Lum(ramp[Techs.Count]) > Lum(ramp[0]); // on a pale map more is darker
            bool rising = Enumerable.Range(1, Techs.Count).All(k => Lum(ramp[k]) > Lum(ramp[k - 1]) == up && ramp[k] != ramp[k - 1]);
            Check(wrong == 0 && levels.Count > 1 && rising, "Technology map: " + live.Count + " discs coloured by known techniques (levels " + string.Join(",", levels)
                + ", " + wrong + " wrong; scale goes one way with every technique " + rising + ")");
            Check(ui.LegendTechLevels.SequenceEqual(levels) && ui.LegendText.Contains("techniques known"),
                "Technology legend: '" + ui.LegendText + "' with swatches for " + string.Join(", ", ui.LegendTechLevels));
            CheckMap(app, "in technology mode");

            // Soil map mode.
            ui.SetMapMode(MapView.MapMode.Soil);
            wrong = 0;
            double minQ = 1, maxQ = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                if (s == null) continue;
                minQ = Math.Min(minQ, s.SoilQuality); maxQ = Math.Max(maxQ, s.SoilQuality);
                if (map.TownColor(i) != MapView.SoilColor(s.SoilQuality)) wrong++;
            }
            bool soilRamp = MapView.SoilColor(0.5) != MapView.SoilColor(1.0) && MapView.SoilColor(0.3) == MapView.SoilColor(0.5) && MapView.SoilColor(1.2) == MapView.SoilColor(1.0);
            int banded = ViewerUI.SoilBands().Sum(b => live.Count(s => s.SoilQuality >= b.lo && (s.SoilQuality < b.hi || b.hi >= 1)));
            Check(wrong == 0 && soilRamp && banded == live.Count && minQ >= w.Params.SoilFloor && maxQ <= 1,
                "Soil map: discs coloured by SoilQuality (" + minQ.ToString("0.00", Inv) + "-" + maxQ.ToString("0.00", Inv) + ", " + wrong + " wrong); legend bands hold all " + banded + " settlements: '" + ui.LegendText + "'");
            CheckMap(app, "in soil mode");
            ui.SetMapMode(MapView.MapMode.State);

            CheckSettlementTech(app, ui, live);
            CheckTechTab(app, ui, live);
            Check(w.StateHash() == hashBefore, "the technology views change no state (hash " + hashBefore.ToString("x16") + " before and after)");
        }

        static float Lum(Color c) { return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b; }

        static void CheckSettlementTech(ViewerApp app, ViewerUI ui, List<Settlement> live)
        {
            var w = app.World;
            var p = w.Params;
            int bad = 0, rows = 0, here = 0, elsewhere = 0, lostListed = 0;
            string firstBad = null;
            Settlement richest = null;
            foreach (var s in live)
            {
                app.Select(s.Id);
                var k = KnownOf(s);
                var expect = Enumerable.Range(0, Techs.Count).Where(t => k[t]).OrderBy(t => (int)Techs.All[t].Domain).ThenBy(t => t).ToList();
                var texts = ui.SettlementTechRowTexts.ToList();
                var why = new List<string>();
                if (!ui.SettlementTechIds.SequenceEqual(expect)) why.Add("ids");
                var domains = expect.Select(t => Techs.All[t].Domain.ToString()).Distinct().ToList();
                if (!ui.SettlementTechDomainTexts.SequenceEqual(domains)) why.Add("domains");
                for (int i = 0; i < expect.Count && i < texts.Count; i++)
                {
                    int t = expect[i];
                    string want = Techs.All[t].Name + ": " + ViewerUI.When(s.TechSince[t]) + ", ";
                    bool self = s.TechFrom[t] == s.Id;
                    if (self) here++; else elsewhere++;
                    if (!texts[i].StartsWith(want) || (self ? !texts[i].EndsWith("invented here") : !texts[i].EndsWith("from " + Names.Settlement(w, s.TechFrom[t])))) why.Add("row " + texts[i]);
                }
                rows += texts.Count;
                string tech = ui.SettlementTechText;
                if (!tech.StartsWith(expect.Count == 0 ? "Knows no techniques" : "Knows " + expect.Count + " of " + Techs.Count)) why.Add("count");
                var effects = new List<string>();
                if (s.TechYield != 1) effects.Add("harvests " + ViewerUI.SignedPct(s.TechYield));
                if (s.TechCraft != 1) effects.Add("goods made " + ViewerUI.SignedPct(s.TechCraft));
                if (s.TechSpoilage != 1) effects.Add("food spoilage " + ViewerUI.SignedPct(s.TechSpoilage));
                if (s.TechPlague != 1) effects.Add("plague deaths " + ViewerUI.SignedPct(s.TechPlague));
                if (s.TechDefense != 0) effects.Add("raid defense +" + s.TechDefense.ToString("0.00", Inv));
                if (s.TechInvention != 1) effects.Add("invention " + ViewerUI.SignedPct(s.TechInvention));
                if (s.TechDegrade != 1) effects.Add("soil wear " + ViewerUI.SignedPct(s.TechDegrade));
                if (!tech.Contains("Effects: " + (effects.Count > 0 ? string.Join(", ", effects) : "none yet") + ".")) why.Add("effects");
                string soil = ui.SettlementSoilText;
                var soilWant = new List<string>
                {
                    "Soil quality " + Pc(s.SoilQuality), "worked at " + Pc(s.SoilIntensity), "the " + Pc(p.SoilSustainable) + " it can bear",
                    "Land " + N0(s.Land) + (s.LandBase > 0 ? " of an original " + N0(s.LandBase) : ""),
                    "Hardships remembered: famine " + s.FamineMemory.ToString("0.00", Inv) + ", raids " + s.RaidMemory.ToString("0.00", Inv) + ", plague " + s.PlagueMemory.ToString("0.00", Inv),
                };
                if (soilWant.Any(x => !soil.Contains(x))) why.Add("soil " + soilWant.First(x => !soil.Contains(x)));
                // Likeliest inventions: Core's InventionRate for every technique not known with its prerequisites known.
                var rates = Enumerable.Range(0, Techs.Count).Select(t => (t, r: s.Techs != null ? TechSystem.InventionRate(w, s, t) : 0)).Where(x => x.r > 0)
                    .OrderByDescending(x => x.r).ThenBy(x => x.t).Take(ViewerUI.LikelyInventions).ToList();
                bool prereqOk = rates.All(x => !k[x.t] && Techs.All[x.t].Prereqs.All(q => k[q]));
                if (!prereqOk || (rates.Count > 0) != soil.Contains("Likeliest inventions this year: ")
                    || rates.Any(x => !soil.Contains(Techs.All[x.t].Name + " " + ViewerUI.RatePct(x.r)))) why.Add("likely");
                int lost = w.Chronicle.Count(e => e.Type == WorldEventType.TechLost && e.Settlement == s.Id);
                int lostShown = soil.Contains("Lost here: ") ? soil.Substring(soil.IndexOf("Lost here: ")).Split(new[] { "(year " }, StringSplitOptions.None).Length - 1 : 0;
                if (lost != lostShown) why.Add("lost " + lost + " vs " + lostShown);
                lostListed += lostShown;
                if (why.Count > 0) { bad++; firstBad = firstBad ?? Names.Settlement(w, s.Id) + ": " + string.Join("; ", why); }
                if (richest == null || expect.Count > KnownN(richest)) richest = s;
            }
            Check(bad == 0 && rows > 0, "Technology section of " + live.Count + " settlements matches Core: " + rows + " technique rows by domain (" + here + " invented here, "
                + elsewhere + " from elsewhere) with year and source, effects, soil, land, hardships, likeliest inventions (TechSystem.InventionRate) and "
                + lostListed + " losses; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : ""));

            app.Select(richest.Id);
            Debug.Log("[CivSim] viewer check: technology of " + Names.Settlement(w, richest.Id) + ": " + ui.SettlementTechText.Replace("\n", " | ") + " | "
                + string.Join(" | ", ui.SettlementTechRowTexts) + " | " + ui.SettlementSoilText.Replace("\n", " | "));

            // Clicking a technique learned elsewhere selects its source; one invented here opens its Why?.
            Settlement learner = null; int row = -1;
            foreach (var s in live)
            {
                app.Select(s.Id);
                for (int i = 0; i < ui.SettlementTechIds.Count; i++)
                {
                    int t = ui.SettlementTechIds[i], from = s.TechFrom[t];
                    if (from != s.Id && from > 0) { learner = s; row = i; break; }
                }
                if (learner != null) break;
            }
            if (learner != null)
            {
                app.Select(learner.Id);
                int t = ui.SettlementTechIds[row], from = learner.TechFrom[t];
                ui.ClickSettlementTechRow(row);
                Check(app.SelectedSettlement == from, "clicking " + Techs.All[t].Name + " in " + Names.Settlement(w, learner.Id) + " selects " + Names.Settlement(w, from) + ", where it came from");
            }
            else Check(false, "some settlement learned a technique from elsewhere");
            Settlement inventor = live.FirstOrDefault(s => Enumerable.Range(0, Techs.Count).Any(t => KnownOf(s)[t] && s.TechFrom[t] == s.Id && s.TechEvent[t] != 0));
            if (inventor != null)
            {
                app.Select(inventor.Id);
                int i = Enumerable.Range(0, ui.SettlementTechIds.Count).First(j => inventor.TechFrom[ui.SettlementTechIds[j]] == inventor.Id && inventor.TechEvent[ui.SettlementTechIds[j]] != 0);
                int t = ui.SettlementTechIds[i];
                ulong ev = inventor.TechEvent[t];
                ui.ClickSettlementTechRow(i);
                var e = ui.Story.Event(ev);
                Check(ui.WhyVisible && ui.WhyEventId == ev && e != null && e.Type == WorldEventType.TechInvented && e.Settlement == inventor.Id && e.Detail == Techs.All[t].Name,
                    "clicking " + Techs.All[t].Name + " (invented in " + Names.Settlement(w, inventor.Id) + ") opens its Why?: '" + ui.WhyTitleText + "'");
                ui.CloseWhy();
            }
            else Debug.LogWarning("[CivSim] viewer check: no live settlement still knows a technique it invented; row click not checked");
        }

        static void CheckTechTab(ViewerApp app, ViewerUI ui, List<Settlement> live)
        {
            var w = app.World;
            var map = app.Map;
            ui.SelectTab(ViewerUI.Tab.Technology);
            var ids = ui.TechTabIds;
            var texts = ui.TechTabTexts.ToList();
            var firsts = ui.TechFirstTexts.ToList();
            var order = Enumerable.Range(0, Techs.Count).OrderBy(t => (int)Techs.All[t].Domain).ThenBy(t => t).ToList();
            int bad = 0;
            string firstBad = null;
            for (int i = 0; i < ids.Count && i < texts.Count; i++)
            {
                int t = ids[i];
                var d = Techs.All[t];
                int knowers = live.Count(s => KnownOf(s)[t]);
                var want = new List<string>
                {
                    "(tier " + d.Tier + ")", "Effects: " + ViewerUI.TechEffects(d) + ".",
                    "Known in " + knowers + " of " + live.Count + " settlements (" + ViewerUI.SharePct(live.Count > 0 ? knowers / (double)live.Count : 0) + ")",
                    "invented " + (w.TechInventions[t] == 1 ? "once" : w.TechInventions[t] + " times"), "lost " + (w.TechLosses[t] == 1 ? "once" : w.TechLosses[t] + " times"),
                    d.Prereqs.Length == 0 ? "Needs nothing first" : "Needs " + string.Join(" and ", d.Prereqs.Select(q => Techs.All[q].Name)),
                };
                var e = w.TechFirst[t] != 0 ? w.Chronicle.First(x => x.Id == w.TechFirst[t]) : null;
                string firstWant = e == null ? "Not yet invented anywhere." : "First invented in " + Names.Settlement(w, e.Settlement) + ", year " + World.YearOf(e.Season) + ".";
                var missing = want.Where(x => !texts[i].Contains(x)).ToList();
                if (!texts[i].ToLowerInvariant().StartsWith(d.Name.ToLowerInvariant()) || missing.Count > 0 || !firsts[i].StartsWith(firstWant))
                {
                    bad++;
                    firstBad = firstBad ?? d.Name + ": missing [" + string.Join("; ", missing) + "], first '" + firsts[i] + "' vs '" + firstWant + "'";
                }
            }
            Check(ids.SequenceEqual(order) && texts.Count == Techs.Count && bad == 0, "Technology tab lists all " + ids.Count + " techniques by domain with tier, prerequisites, effects, "
                + "first inventor, inventions, losses and share of live settlements knowing it; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : "") + "; e.g. '"
                + (texts.Count > 0 ? texts[0].Replace("\n", " | ") + " | " + firsts[0] : "") + "'");
            Check(ui.TechHeaderText.Contains(HistoryRecorder.MeanTechsKnown(w).ToString("0.0", Inv) + " known per settlement")
                && Math.Abs(HistoryRecorder.MeanTechsKnown(w) - live.Average(s => (double)KnownN(s))) < 1e-12,
                "Technology tab header: '" + ui.TechHeaderText + "'");

            // The most widely known invented technique: open its first invention, then ring its knowers.
            int pick = Enumerable.Range(0, ids.Count).Where(i => w.TechFirst[ids[i]] != 0).OrderByDescending(i => live.Count(s => KnownOf(s)[ids[i]])).First();
            int tech = ids[pick];
            ui.ClickTechFirst(pick);
            Check(ui.WhyVisible && ui.WhyEventId == w.TechFirst[tech] && ui.WhyText == Explain.Why(ui.Story, w.TechFirst[tech]),
                "clicking the first invention of " + Techs.All[tech].Name + " opens its Why?: '" + ui.WhyTitleText + "'");
            ui.CloseWhy();
            ui.ClickTechRow(pick);
            var firstEv = w.Chronicle.First(x => x.Id == w.TechFirst[tech]);
            int rings = 0, wrongRings = 0;
            bool firstGold = false;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                bool knows = s != null && KnownOf(s)[tech];
                bool isFirst = s != null && s.Id == firstEv.Settlement;
                bool on = map.TechRingShown(i);
                if (on) rings++;
                if (on != (knows || isFirst)) wrongRings++;
                else if (on && map.TechRingColor(i) != (isFirst ? MapView.FirstInventorRingColor : MapView.KnowerRingColor)) wrongRings++;
                if (on && isFirst) firstGold = map.TechRingSize(i) > map.DiscDiameter(i) + 0.15f;
            }
            int knowersNow = live.Count(s => KnownOf(s)[tech]);
            bool firstAlive = w.Settlements[firstEv.Settlement - 1].Alive;
            Check(ui.HighlightedTech == tech && wrongRings == 0 && rings == knowersNow + (firstAlive && !KnownOf(w.Settlements[firstEv.Settlement - 1])[tech] ? 1 : 0)
                && (!firstAlive || firstGold) && map.TechRingsRoot.childCount == w.Sites.Count,
                "clicking " + Techs.All[tech].Name + " rings its " + knowersNow + " knowers on the map (" + rings + " rings, " + wrongRings + " wrong; first inventor "
                + Names.Settlement(w, firstEv.Settlement) + (firstAlive ? " ringed in gold" : " (abandoned)") + ")");
            var legendItems = ui.LegendItemTexts.ToList();
            string firstName = Names.Settlement(w, firstEv.Settlement);
            Check(legendItems.Contains("known (" + knowersNow + ")") && legendItems.Any(t => t.StartsWith("first invented: " + firstName)),
                "legend while highlighting: " + string.Join(", ", legendItems));
            ui.ClickTechRow(pick);
            Check(ui.HighlightedTech == -1 && Enumerable.Range(0, w.Sites.Count).All(i => !map.TechRingShown(i)), "clicking it again clears the rings");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        // ---------- fifth pass: polities ----------

        static Polity StandingOf(World w, Settlement s)
        {
            if (s == null || !s.Alive || s.PolityId <= 0) return null;
            var p = w.Polities[s.PolityId - 1];
            return p.Ended ? null : p;
        }

        static string Gov(Government g) { return g == Government.Chiefdom ? "chiefdom" : g == Government.Council ? "council" : "theocracy"; }
        static string Sg(double v) { return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0.00", Inv); }

        static string LawsOf(World w, Polity pol)
        {
            var parts = new List<string>();
            if (pol.OfficialFaith > 0) parts.Add("official faith " + w.IdeaById(pol.OfficialFaith).Name);
            if (pol.Conscription) parts.Add("conscription");
            if (pol.StateGranary) parts.Add("state granary");
            return parts.Count > 0 ? string.Join(", ", parts) : "none";
        }

        static string CapS(string s) { return char.ToUpperInvariant(s[0]) + s.Substring(1); }

        static void CheckPolities(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var map = app.Map;
            ulong hashBefore = w.StateHash();
            var live = w.Settlements.Where(s => s.Alive).ToList();
            var standing = w.Polities.Where(p => !p.Ended).ToList();

            // Core's membership bookkeeping: members and PolityId agree, the capital is a member, ended polities are empty.
            int bookBad = 0;
            foreach (var pol in w.Polities)
            {
                var claim = w.Settlements.Where(s => s.PolityId == pol.Id).Select(s => s.Id).OrderBy(i => i).ToList();
                if (pol.Ended) { if (claim.Count > 0) bookBad++; continue; }
                if (!claim.SequenceEqual(pol.Members.OrderBy(i => i)) || !pol.Members.Contains(pol.Capital) || pol.Members.Any(m => !w.Settlements[m - 1].Alive)) bookBad++;
            }
            int inside = live.Count(s => StandingOf(w, s) != null);
            Check(standing.Count > 0 && bookBad == 0, "polities at year " + w.Year + ": " + w.Polities.Count + " founded, " + standing.Count + " standing ("
                + standing.Count(p => p.Government == Government.Chiefdom) + " chiefdoms, " + standing.Count(p => p.Government == Government.Council) + " councils, "
                + standing.Count(p => p.Government == Government.Theocracy) + " theocracies), " + inside + " of " + live.Count + " settlements inside; Members, "
                + "Settlement.PolityId and capitals agree (" + bookBad + " differ)");

            // Polity map mode: disc colours, capitals, realm lines; rivalry lines hidden.
            ui.SetMapMode(MapView.MapMode.Polity);
            int wrong = 0, capitals = 0, capWrong = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                var pol = StandingOf(w, s);
                if (s != null && map.TownColor(i) != (pol != null ? MapView.PolityColor(pol.Id) : MapView.IndependentColor)) wrong++;
                bool cap = pol != null && pol.Capital == s.Id;
                if (cap) capitals++;
                if (map.CapitalMarkerShown(i) != cap || (cap && map.CapitalMarkerColor(i) != MapView.PolityColor(pol.Id))) capWrong++;
            }
            var colours = standing.Select(p => MapView.PolityColor(p.Id)).ToList();
            bool distinct = colours.Distinct().Count() == colours.Count && !colours.Contains(MapView.IndependentColor);
            Check(wrong == 0 && distinct && MapView.PolityColor(0) == MapView.IndependentColor,
                "Polity map: " + live.Count + " discs coloured by standing polity, independents grey (" + wrong + " wrong); the " + colours.Count + " polity colours are distinct: " + distinct);
            Check(capWrong == 0 && capitals == standing.Count && map.CapitalsRoot.childCount == w.Sites.Count,
                "capital markers on exactly the " + capitals + " capitals of standing polities, each in its polity's colour (" + capWrong + " wrong)");
            int realm = 0, realmWrong = 0, rivalShown = 0;
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var e = w.Edges[i];
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                var pa = StandingOf(w, a); var pb = StandingOf(w, b);
                bool same = pa != null && pb != null && pa == pb;
                bool on = map.RealmLineShown(i);
                if (on) realm++;
                if (on != same || (same && (map.RealmLineColor(i) != MapView.PolityColor(pa.Id) || Math.Abs(map.RealmLineWidth(i) - MapView.RealmWidth) > 1e-6f))) realmWrong++;
                if (map.RivalryLineShown(i)) rivalShown++;
            }
            Check(realmWrong == 0 && realm > 0 && map.RealmsRoot.childCount == w.Edges.Count && rivalShown == 0,
                "realm lines on " + realm + " links = links between two live members of the same polity, in its colour and wider than plain links ("
                + realmWrong + " wrong); rivalry lines hidden in this mode (" + rivalShown + " shown)");

            // Legend: standing polities by members, with government and towns; then the independents.
            var order = standing.OrderByDescending(p => p.Members.Count).ThenByDescending(p => PolitySystem.Population(w, p)).ThenBy(p => p.Id).ToList();
            var legend = ui.LegendItemTexts.ToList();
            bool legendOk = ui.LegendPolities.SequenceEqual(order.Take(ViewerUI.LegendPolityCount).Select(p => p.Id))
                && order.Take(ViewerUI.LegendPolityCount).All(p => legend.Contains(CapS(Names.Polity(w, p.Id)) + " (" + Gov(p.Government) + ", " + p.Members.Count
                    + (p.Members.Count == 1 ? " town" : " towns") + ")"))
                && legend.Contains("independent (" + (live.Count - inside) + ")") && ui.LegendText.StartsWith("colour = realm");
            Check(legendOk, "Polity legend: '" + ui.LegendText + "' " + string.Join(", ", legend.Take(6)) + (legend.Count > 6 ? ", ..." : ""));
            CheckMap(app, "in polity mode");
            ui.SetMapMode(MapView.MapMode.State);
            Check(Enumerable.Range(0, w.Edges.Count).All(i => !map.RealmLineShown(i)) && Enumerable.Range(0, w.Sites.Count).All(i => !map.CapitalMarkerShown(i)),
                "realm lines and capitals are hidden outside Polity mode");

            CheckPolitySection(app, ui, live);
            CheckPolityTab(app, ui, order);
            Check(w.StateHash() == hashBefore, "the polity views change no state (hash " + hashBefore.ToString("x16") + " before and after)");
        }

        static void CheckPolitySection(ViewerApp app, ViewerUI ui, List<Settlement> live)
        {
            var w = app.World;
            var p = w.Params;
            int bad = 0, members = 0, ruled = 0, independents = 0;
            string firstBad = null;
            Settlement show = null;
            foreach (var s in live)
            {
                app.Select(s.Id);
                var pol = StandingOf(w, s);
                var why = new List<string>();
                if (pol == null)
                {
                    independents++;
                    if (ui.PolityShown != 0 || ui.RulerShown != -1 || !ui.SettlementPolityText.StartsWith("Independent")) why.Add("independent");
                }
                else
                {
                    members++;
                    string text = ui.SettlementPolityText;
                    double target = Math.Max(0, Math.Min(1, p.LegitBase + pol.Performance + pol.FaithTerm + pol.LineageTerm + pol.FairnessTerm));
                    var want = new List<string>
                    {
                        "Capital: " + Names.Settlement(w, pol.Capital) + (pol.Capital == s.Id ? " (here)" : ""),
                        pol.Members.Count + (pol.Members.Count == 1 ? " member, " : " members, ") + PolitySystem.Population(w, pol).ToString("N0", Inv) + " people; founded " + ViewerUI.When(pol.FoundedSeason),
                        ViewerUI.When(s.JoinedSeason),
                        "Legitimacy " + Pc(pol.Legitimacy) + ", heading for " + Pc(target) + ": performance " + Sg(pol.Performance) + ", faith " + Sg(pol.FaithTerm)
                            + ", lineage and time " + Sg(pol.LineageTerm) + ", fairness " + Sg(pol.FairnessTerm),
                        "Laws: " + LawsOf(w, pol),
                        "Treasury " + N0(pol.Treasury) + " goods, granary " + N0(pol.Granary) + " food; this year taxes " + N0(pol.TaxYear) + " goods, relief " + N0(pol.ReliefYear) + " food",
                        "Tax burden here: +" + s.PolityBurden.ToString("0.0000", Inv) + " grievance a season",
                    };
                    if (pol.Government == Government.Chiefdom && pol.Dynasty > 0) want.Add(Names.House(w, pol.Dynasty) + " since " + ViewerUI.When(pol.DynastySince));
                    if (pol.Government == Government.Council && pol.Ruler <= 0) want.Add("council of elders");
                    var missing = want.Where(x => !text.Contains(x)).ToList();
                    if (missing.Count > 0) why.Add("missing [" + string.Join("; ", missing) + "]");
                    // The burden Core charged matches its rule (tax, half in the capital, plus conscription).
                    double burden = p.TaxGrievance * (s.Id == pol.Capital ? p.CapitalTaxShare : 1) + (pol.Conscription ? p.ConscriptionGrievance : 0);
                    if (Math.Abs(burden - s.PolityBurden) > 1e-12) why.Add("burden " + s.PolityBurden + " vs " + burden);
                    if (ui.PolityShown != pol.Id || ui.PolityButtonText != CapS(Names.Polity(w, pol.Id)) + " (" + Gov(pol.Government) + ")") why.Add("button '" + ui.PolityButtonText + "'");
                    if (pol.Ruler > 0) { ruled++; if (ui.RulerShown != pol.Ruler || !ui.RulerText.Contains(Names.Character(w, pol.Ruler))) why.Add("ruler"); }
                    else if (ui.RulerShown != -1) why.Add("ruler shown");
                    if (show == null || (pol.Ruler > 0 && pol.Members.Count > (StandingOf(w, show)?.Members.Count ?? 0))) show = s;
                }
                if (why.Count > 0) { bad++; firstBad = firstBad ?? Names.Settlement(w, s.Id) + ": " + string.Join("; ", why); }
            }
            Check(bad == 0 && members > 0, "Polity section of " + live.Count + " settlements matches Core (" + members + " members, " + ruled + " with a ruler, " + independents
                + " independent): name, government, capital, joining, house, legitimacy and its four terms, laws, treasury, granary and the tax burden; " + bad + " wrong"
                + (firstBad != null ? ", first " + firstBad : ""));
            if (show == null) return;
            app.Select(show.Id);
            var sp = StandingOf(w, show);
            Debug.Log("[CivSim] viewer check: polity section of " + Names.Settlement(w, show.Id) + ": " + ui.PolityButtonText + " | " + ui.SettlementPolityText.Replace("\n", " | ") + " | " + ui.RulerText);
            if (sp.Ruler > 0)
            {
                ui.ClickRuler();
                Check(ui.CharacterTitleText == Names.Character(w, sp.Ruler), "clicking the ruler opens " + ui.CharacterTitleText + "'s biography (role " + w.CharacterById(sp.Ruler).Role + ")");
                ui.ShowCharacter(-1);
            }
            ui.ClickPolityButton();
            Check(ui.CurrentTab == ViewerUI.Tab.Polities && ui.SelectedPolity == sp.Id && ui.PolityDetailVisible && ui.PolityDetailTitle == CapS(Names.Polity(w, sp.Id)) && app.Map.HighlightPolity == sp.Id,
                "clicking the polity's name opens " + ui.PolityDetailTitle + " in the Polities tab and rings it on the map");
            ui.ClosePolity();
            Check(!ui.PolityDetailVisible && app.Map.HighlightPolity == 0 && Enumerable.Range(0, w.Sites.Count).All(i => !app.Map.PolityRingShown(i)), "Close hides the detail view and clears the rings");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        static void CheckPolityTab(ViewerApp app, ViewerUI ui, List<Polity> order)
        {
            var w = app.World;
            var map = app.Map;
            var x = ui.Story;
            ui.SelectTab(ViewerUI.Tab.Polities);
            var ended = w.Polities.Where(p => p.Ended).OrderByDescending(p => p.EndSeason).ThenByDescending(p => p.Id).Take(ViewerUI.EndedPolitiesShown).ToList();
            var ids = ui.PolityTabIds;
            var texts = ui.PolityTabTexts.ToList();
            var founded = ui.PolityFoundedTexts.ToList();
            bool sameOrder = ids.SequenceEqual(order.Select(p => p.Id).Concat(ended.Select(p => p.Id)));
            int bad = 0;
            string firstBad = null;
            for (int i = 0; i < ids.Count && i < texts.Count; i++)
            {
                var pol = w.Polities[ids[i] - 1];
                var want = new List<string>
                {
                    CapS(Names.Polity(w, pol.Id)) + " (" + Gov(pol.Government) + ", " + ViewerUI.When(pol.FoundedSeason),
                    "Legitimacy " + Pc(pol.Legitimacy) + ", treasury " + N0(pol.Treasury) + " goods, granary " + N0(pol.Granary) + " food; laws: " + LawsOf(w, pol),
                };
                if (!pol.Ended)
                {
                    want.Add(pol.Members.Count + (pol.Members.Count == 1 ? " member, " : " members, ") + PolitySystem.Population(w, pol).ToString("N0", Inv) + " people; capital " + Names.Settlement(w, pol.Capital));
                    if (pol.Ruler > 0)
                    {
                        // Years in power: from the ruler's latest founding, succession or coup in this polity.
                        int since = w.Chronicle.Where(e => e.Polity == pol.Id && e.CharacterId == pol.Ruler && (e.Type == WorldEventType.PolityFounded || e.Type == WorldEventType.Succession || e.Type == WorldEventType.Coup))
                            .Select(e => e.Season).DefaultIfEmpty(pol.FoundedSeason).Max();
                        int years = (w.Season - Math.Max(since, pol.FoundedSeason)) / 4;
                        want.Add(Names.Character(w, pol.Ruler));
                        want.Add(years + (years == 1 ? " year" : " years") + " in power");
                    }
                    if (pol.Government == Government.Chiefdom && pol.Dynasty > 0) want.Add(Names.House(w, pol.Dynasty) + " since " + ViewerUI.When(pol.DynastySince));
                }
                else want.Add("-" + World.YearOf(pol.EndSeason) + ")");
                var missing = want.Where(s => !texts[i].Contains(s)).ToList();
                string fw = "Founded " + ViewerUI.When(pol.FoundedSeason) + " at " + Names.Settlement(w, pol.Origin);
                if (missing.Count > 0 || !founded[i].StartsWith(fw) || RawId.IsMatch(texts[i])) { bad++; firstBad = firstBad ?? pol.Id + ": missing [" + string.Join("; ", missing) + "] / '" + founded[i] + "'"; }
            }
            Check(sameOrder && bad == 0 && texts.Count == ids.Count && ids.Count > 0,
                "Polities tab lists " + order.Count + " standing polities by size, then " + ended.Count + " of " + w.Polities.Count(p => p.Ended) + " ended, with government, capital, members, "
                + "population, ruler and house with years in power, legitimacy, treasury, granary, laws and founding; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : "")
                + "; top: '" + (texts.Count > 0 ? texts[0].Replace("\n", " | ") : "-") + "'");
            Check(ui.PolityHeaderText.StartsWith(order.Count + " polities standing, " + w.Polities.Count(p => p.Ended) + " ended"), "Polities tab header: '" + ui.PolityHeaderText + "'");

            // Founding: Why?
            ui.ClickPolityFounded(0);
            var top = w.Polities[ids[0] - 1];
            var fe = x.Event(top.FoundedEvent);
            Check(ui.WhyVisible && ui.WhyEventId == top.FoundedEvent && fe != null && fe.Type == WorldEventType.PolityFounded && fe.Polity == top.Id && ui.WhyText == Explain.Why(x, top.FoundedEvent),
                "clicking the founding of " + Names.Polity(w, top.Id) + " opens its Why?: '" + ui.WhyTitleText + "'");
            ui.CloseWhy();

            // The polity with the longest chronicle among the standing: ring it and open its detail view.
            int pickRow = Enumerable.Range(0, order.Count).OrderByDescending(i => w.Chronicle.Count(e => e.Polity == ids[i])).First();
            var pick = w.Polities[ids[pickRow] - 1];
            ui.ClickPolityRow(pickRow);
            int rings = 0, ringWrong = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                bool isMember = s != null && s.PolityId == pick.Id;
                bool on = map.PolityRingShown(i);
                if (on) rings++;
                if (on != isMember) ringWrong++;
            }
            Check(ui.SelectedPolity == pick.Id && map.HighlightPolity == pick.Id && ringWrong == 0 && rings == pick.Members.Count && map.PolityRingsRoot.childCount == w.Sites.Count,
                "clicking " + Names.Polity(w, pick.Id) + " rings its " + pick.Members.Count + " members on the map (" + rings + " rings, " + ringWrong + " wrong)");
            var all = w.Chronicle.Where(e => e.Polity == pick.Id).OrderByDescending(e => e.Id).ToList();
            var expectEv = all.Take(ViewerUI.PolityEventsShown).Select(e => e.Id).ToList();
            var evTexts = ui.PolityEventTexts.ToList();
            bool evOk = ui.PolityEventIds.SequenceEqual(expectEv) && evTexts.Count == expectEv.Count
                && expectEv.Select((id, i) => evTexts[i] == "Y" + World.YearOf(x.Event(id).Season) + "  " + EventText.Sentence(x, x.Event(id), -1) && !RawId.IsMatch(evTexts[i])).All(b => b);
            var memTexts = ui.PolityMemberTexts.ToList();
            bool memOk = ui.PolityMemberIds.SequenceEqual(pick.Members) && pick.Members.Select((m, i) => memTexts[i].StartsWith(Names.Settlement(w, m))
                && memTexts[i].Contains("joined " + ViewerUI.When(w.Settlements[m - 1].JoinedSeason))).All(b => b);
            var types = all.GroupBy(e => e.Type).Select(g => g.Key + " " + g.Count());
            Check(ui.PolityDetailVisible && ui.PolityDetailTitle == CapS(Names.Polity(w, pick.Id)) && memOk && evOk && ui.PolityDetailText.Contains("Legitimacy "),
                "detail view of " + ui.PolityDetailTitle + ": " + ui.PolityMemberIds.Count + " members (joining year) and the newest " + ui.PolityEventIds.Count + " of " + all.Count
                + " events naming it, newest first, in EventText's words (" + string.Join(", ", types) + ")");
            var legend = ui.LegendItemTexts.ToList();
            Check(legend.Contains("members of " + Names.Polity(w, pick.Id) + " (" + pick.Members.Count + ")"), "legend while a polity is selected: " + string.Join(", ", legend));
            if (ui.PolityEventIds.Count > 0)
            {
                int k = ui.PolityEventIds.Count - 1;
                ulong ev = ui.PolityEventIds[k];
                ui.ClickPolityEvent(k);
                Check(ui.WhyVisible && ui.WhyEventId == ev && ui.WhyText == Explain.Why(x, ev), "clicking a chronicle row of the detail view opens its Why?: '" + ui.WhyTitleText + "'");
                ui.CloseWhy();
            }
            int member = pick.Members[pick.Members.Count - 1];
            ui.ClickPolityMember(pick.Members.Count - 1);
            Check(app.SelectedSettlement == member && ui.PolityDetailVisible && ui.SelectedPolity == pick.Id, "clicking a member selects " + Names.Settlement(w, member) + " and keeps the detail open");

            // Every polity event type, including ones Core may add later, gets a sentence with names.
            int poorly = 0;
            foreach (var e in w.Chronicle.Where(e => e.Polity > 0)) { string t = EventText.Sentence(x, e, -1); if (string.IsNullOrEmpty(t) || RawId.IsMatch(t)) poorly++; }
            Check(poorly == 0, "all " + w.Chronicle.Count(e => e.Polity > 0) + " events naming a polity read as sentences with names (" + poorly + " not)");

            ui.ClickPolityRow(pickRow);
            Check(ui.SelectedPolity == 0 && !ui.PolityDetailVisible && Enumerable.Range(0, w.Sites.Count).All(i => !map.PolityRingShown(i)), "clicking it again closes the detail and clears the rings");
            ui.SelectTab(ViewerUI.Tab.Chronicle);

            // History: polity series and the selected settlement's polity strip.
            var h = app.History;
            int last = h.Count - 1;
            var cap = w.Settlements[pick.Capital - 1];
            app.Select(cap.Id);
            ui.SelectTab(ViewerUI.Tab.History);
            ui.PolitiesChart.SetHover(last); ui.PolityShareChart.SetHover(last); ui.SettlementPolityChart.SetHover(last);
            string pr = ui.PolitiesChart.ReadoutText, sr = ui.PolityShareChart.ReadoutText, str = ui.SettlementPolityChart.ReadoutText;
            Check(pr == "Y" + h.Years[last] + ": polities " + h.PolitiesStanding[last].ToString("N0", Inv) && sr.StartsWith("Y" + h.Years[last] + ": in a polity ") && sr.Contains("legitimacy ")
                  && ui.SettlementPolityChart.IsStrip && ui.SettlementPolityChart.SampleCount == h.Count,
                "polity charts: '" + pr + "', '" + sr + "', " + Names.Settlement(w, cap.Id) + " '" + str + "'");
            int changes = 0;
            var series = h.SettlementPolity[cap.Id];
            for (int i = 1; i < series.Count; i++) if (series[i] != series[i - 1] && !float.IsNaN(series[i - 1])) changes++;
            Debug.Log("[CivSim] viewer check: " + Names.Settlement(w, cap.Id) + "'s polity strip has " + changes + " changes of polity over " + h.Count + " samples");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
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
                    expect = MapView.ColorFor(w, s, map.Mode);
                    var st = MapView.StateOf(w, s);
                    if (st == MapView.SettlementState.Famine) famine++; else if (st == MapView.SettlementState.RecentRiot) riot++; else normal++;
                }
                if (sr == null || map.TownColor(i) != expect || sr.transform.localScale.x <= 0) wrong++;
            }
            Check(wrong == 0, "site discs " + when + " coloured by " + map.Mode + " (state counts: " + normal + " normal, " + famine + " famine, " + riot + " recent riot, " + empty + " empty, " + wrong + " wrong)");
        }
    }
}
