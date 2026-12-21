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
                + "top ideas' holders, every settlement's population, food stores and majority belief); " + mismatched + " differ" + (firstMismatch != null ? ", first " + firstMismatch : ""));
            Debug.Log("[CivSim] viewer check: stepped to year " + w.Year + " in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s: " + w.Ideas.Count
                + " ideas, " + w.Chronicle.Count + " events");
            CheckTimeline(app, ui);
            CheckFaith(app, ui);
            CheckSettlementIdeas(app, ui);
            CheckFaithsTab(app, ui);
            CheckReligionMap(app, ui);
            CheckTemplePanel(app, ui);
            CheckHistory(app, ui);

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
            Check(app.Map.transform.childCount == 6 && app.SelectedSettlement == 0, "new world leaves only Edges, Rivalries, Sites, Temples, HolySites and Selection under the map and clears the selection");
            Check(app.History.Count == 0 && app.History.StartYear == app.World.Year && app.History.IdeaHolders.Count == 0 && app.History.SettlementPopulation.Count == 0,
                "new world resets the history (" + app.History.Count + " samples, start year " + app.History.StartYear + ")");
            ui.SelectTab(ViewerUI.Tab.History);
            Check(ui.WorldPopulationChart.SampleCount == 0 && ui.WorldPopulationChart.ReadoutText == "no data yet", "History tab of a new world is empty: '" + ui.WorldPopulationChart.ReadoutText + "'");
            app.StepSeasons(4);
            Check(app.History.Count == 1 && ui.WorldPopulationChart.SampleCount == 1, "one year later the history has 1 sample (" + app.History.Count + ") and the chart shows it");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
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

        /// <summary>Notables are grouped by role (rebels, priests, prophets) and each sits under its own role.</summary>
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
                    ViewerUI.TempleFaithLine(w, t), "Founded year " + World.YearOf(t.FoundedSeason), "Authority " + (t.Authority * 100).ToString("0", Inv) + "%",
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
            }
            return null;
        }

        static void CheckHistory(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int years = w.Year - h.StartYear;
            bool lengths = h.Count == years && h.Stride == 1 && h.Spans.All(x => x == 1)
                && new[] { h.Population, h.Settlements, h.Temples, h.Famines, h.Riots, h.Raids }.All(l => l.Count == years)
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

            // Charts: the History tab draws every series, and its readouts match the samples.
            var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
            app.Select(big.Id);
            ui.SelectTab(ViewerUI.Tab.History);
            var top = h.TopTrackedIdeas(ViewerUI.HistoryIdeas);
            var topNow = HistoryRecorder.TopIdeas(w, ViewerUI.HistoryIdeas).Select(i => i.Id).ToList();
            Check(ui.IdeasChart.Lines.Select(l => l.Name).SequenceEqual(top.Select(id => w.IdeaById(id).Name)) && top.SequenceEqual(topNow) && top.Count > 0,
                "ideas chart draws the " + top.Count + " most held ideas: " + string.Join(", ", ui.IdeasChart.Lines.Select(l => l.Name)));
            Check(ui.SettlementHistoryVisible && ui.HistoryCharts.All(c => c.SampleCount == h.Count) && ui.SettlementFaithChart.IsStrip,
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
