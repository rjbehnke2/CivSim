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
    /// Faith map mode, each settlement's ideas against IdeaSystem.Share, and the Faiths tab.
    /// Menu: CivSim > Run Viewer Check.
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
                string bio = Biography.Of(ui.Story, charId).TrimEnd();
                Check(ui.CharacterTitleText == Names.Character(w, charId) && ui.CharacterText.EndsWith(bio) && bio.Length > 0,
                    "character panel shows " + ui.CharacterTitleText + "'s Biography text (" + bio.Split('\n').Length + " lines): "
                    + bio.Split('\n')[0]);
            }
            else Debug.LogWarning("[CivSim] viewer check: no characters yet, biography not checked");

            CheckNames(app, ui, pick);
            CheckWhy(app, ui);

            // Run on to 160 years after creation, so ideas exist and the timeline covers a century and more.
            int target = start + 4 * 160;
            sw.Restart();
            app.StepSeasons(target - w.Season);
            Debug.Log("[CivSim] viewer check: stepped to year " + w.Year + " in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s: " + w.Ideas.Count
                + " ideas, " + w.Chronicle.Count + " events");
            CheckTimeline(app, ui);
            CheckFaith(app, ui);
            CheckSettlementIdeas(app, ui);
            CheckFaithsTab(app, ui);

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
            Check(!ui.WhyVisible && ui.WhyHistoryDepth == 0, "new world closes the Why? panel");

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
                && pick.Notables.Select((c, i) => notables[i].StartsWith(Names.Given(w, c.Id)) && !RawId.IsMatch(notables[i])).All(b => b);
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
                var sr = map.SitesRoot.GetChild(i).GetComponent<SpriteRenderer>();
                var expect = s.MajorityBelief > 0 ? MapView.FaithColor(s.MajorityBelief) : MapView.NoFaithColor;
                if (s.MajorityBelief > 0) faiths.Add(s.MajorityBelief); else none++;
                if (sr.color != expect) wrong++;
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
            for (int i = 1; i < ids.Count; i++) if (w.IdeaById(ids[i]).Holders > w.IdeaById(ids[i - 1]).Holders) sorted = false;
            bool content = true;
            for (int i = 0; i < ids.Count; i++)
            {
                var idea = w.IdeaById(ids[i]);
                if (!texts[i].StartsWith(idea.Name) || !texts[i].Contains(idea.Holders.ToString("N0", Inv) + " holders")
                    || (idea.FounderId > 0 && !texts[i].Contains("founded by " + Names.Character(w, idea.FounderId))) || RawId.IsMatch(texts[i])) content = false;
            }
            Check(ids.Count == Math.Min(ViewerUI.FaithsShown, live.Count) && ids.Count > 0 && sorted && content,
                "Faiths tab lists " + ids.Count + " of " + live.Count + " live ideas, most held first, with holders, settlements and founder; top: "
                + (texts.Count > 0 ? texts[0].Replace("\n", " | ") : "-"));
            ui.ClickFaithRow(0);
            var top = w.IdeaById(ids[0]);
            Check(ui.WhyVisible && ui.WhyEventId == top.FoundedEvent, "clicking " + top.Name + " opens the Why? of its founding #" + top.FoundedEvent + ": '" + ui.WhyTitleText + "'");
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
                if (sr == null || sr.color != expect || sr.transform.localScale.x <= 0) wrong++;
            }
            Check(wrong == 0, "site discs " + when + " coloured by " + map.Mode + " (state counts: " + normal + " normal, " + famine + " famine, " + riot + " recent riot, " + empty + " empty, " + wrong + " wrong)");
        }
    }
}
