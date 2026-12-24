using System;
using System.Linq;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;

namespace CivSim.Editor
{
    /// <summary>
    /// The night sky layout: the book opens on a tab or a Why? and closes; the card shows a town or the person opened
    /// last; the search box finds towns, realms, faiths and people and opens them; a quick lever opens Your hand aimed
    /// at what the card shows and spends nothing; the timeline's marks are the significant events, each of a known kind.
    /// </summary>
    public static partial class ViewerCheck
    {
        static void CheckSky(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            int selected = app.SelectedSettlement;
            ui.CloseBook();
            bool closed = !ui.BookOpen;
            bool every = true;
            foreach (ViewerUI.Tab t in Enum.GetValues(typeof(ViewerUI.Tab))) { ui.CloseBook(); ui.SelectTab(t); every &= ui.BookOpen && ui.BookTitleText == ViewerUI.TabName(t); }
            ui.CloseBook();
            ui.ShowWhy(w.Chronicle[w.Chronicle.Count - 1].Id);
            bool why = ui.BookOpen && ui.WhyVisible;
            ui.CloseWhy(); ui.CloseBook();
            Check(closed && every && why, "night sky: the book closes, and opens on each tab under its name and on a Why?");

            var town = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).ThenBy(s => s.Id).First();
            ui.SearchText = Names.Settlement(w, town.Id).ToUpperInvariant();
            string first = ui.SearchResultTexts.FirstOrDefault() ?? "";
            ui.ClickSearchResult(0);
            Check(first.StartsWith(Names.Settlement(w, town.Id) + ", a town of ") && app.SelectedSettlement == town.Id && ui.InspectorShown && !ui.PersonFront && ui.SearchText == "" && ui.SearchResultTexts.Count == 0,
                "search: a town's name (in capitals) finds it first, and picking it selects it and empties the box: '" + first + "'");

            var who = w.Characters.Where(c => c.Alive && c.Settlement > 0 && c.Settlement != town.Id).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).FirstOrDefault();
            if (who != null)
            {
                string name = Names.Character(w, who.Id);
                ui.SearchText = name;
                var texts = ui.SearchResultTexts;
                int at = texts.ToList().FindIndex(t => t.StartsWith(name + ","));
                ui.ClickSearchResult(at);
                Check(at >= 0 && ui.PersonShown == who.Id && ui.PersonFront && app.SelectedSettlement == who.Settlement, "search: " + name + " opens on the card, with their town selected");
                double before = w.Player.Influence; int log = w.Player.Log.Count;
                ui.ClickQuickLever(LeverKind.Whisper, true);
                Check(ui.BookOpen && ui.BookTitleText == "Your hand" && ui.Plan.Kind == LeverKind.Whisper && ui.Plan.Character == who.Id && w.Player.Influence == before && w.Player.Log.Count == log,
                    "quick lever on a person: opens Your hand on it, aimed at them, and nothing is spent");
                app.Select(town.Id);
                Check(!ui.PersonFront, "selecting a town brings its card to the front");
            }
            double had = w.Player.Influence; int did = w.Player.Log.Count;
            ui.CloseBook();
            ui.ClickQuickLever(LeverKind.EnrichSoil, false);
            Check(ui.BookOpen && ui.Plan.Kind == LeverKind.EnrichSoil && ui.Plan.Settlement == town.Id && w.Player.Influence == had && w.Player.Log.Count == did,
                "quick lever on a town: opens Your hand on it, aimed there, and nothing is spent");

            var realm = w.Polities.FirstOrDefault(p => !p.Ended);
            var faith = w.Ideas.FirstOrDefault(i => !i.Extinct && i.IsBelief);
            ui.SearchText = realm != null ? Names.Polity(w, realm.Id) : "";
            bool realmFound = realm == null || ui.SearchResultTexts.Any(t => t.IndexOf(Names.Polity(w, realm.Id) + ", ", StringComparison.OrdinalIgnoreCase) == 0);
            ui.SearchText = faith != null ? faith.Name : "";
            bool faithFound = faith == null || ui.SearchResultTexts.Contains(faith.Name + ", a faith");
            ui.SearchText = "e";
            bool capped = ui.SearchResultTexts.Count <= ViewerUI.SearchResultsShown;
            ui.SearchText = "zzqx";
            bool none = ui.SearchResultTexts.Count == 0;
            ui.SearchText = "";
            Check(realmFound && faithFound && capped && none, "search: finds a realm and a faith by name, lists at most " + ViewerUI.SearchResultsShown + ", and nothing for a name no one has");

            ui.RefreshAll();
            var x = new StoryIndex(w);
            var want = w.Chronicle.Where(e => e.Season >= 0 && SkinTimeline.KindOf(e.Type) != null && Timeline.Significance(x, e) >= ViewerUI.MarkSignificance).Select(e => e.Id).ToList();
            var strip = ui.DockTimeline;
            var have = strip.Marks.Select(m => m.Id).ToList();
            // An event is weighed when it is first seen, and an open famine or a young faith can still grow after that.
            Check(have.Distinct().Count() == have.Count && have.All(id => w.Chronicle.Any(e => e.Id == id)) && strip.NowYear == w.Year && strip.ToYear >= w.Year && strip.PeopleSamples > 0 && (want.Count == 0 || have.Count > 0),
                "timeline: " + have.Count + " marks (" + want.Count + " events weigh enough now), each a chronicle event once, the present at year " + strip.NowYear + ", " + strip.PeopleSamples + " population samples");
            Check(ui.GoalTitleText.Length > 0 && (w.Player.Scenario == null) == (ui.GoalTitleText == "Free play") && ui.GoalFill >= 0 && ui.GoalFill <= 1 || w.Player.Scenario == null, "goal card: '" + ui.GoalTitleText + "' '" + ui.GoalText + "'");
            if (selected > 0) app.Select(selected);
        }
    }
}
