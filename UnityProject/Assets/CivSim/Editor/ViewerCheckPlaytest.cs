using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;
using UnityEngine.UIElements;

namespace CivSim.Editor
{
    /// <summary>What playing the game turned up (docs/qa/reports): one check for each fault mended.</summary>
    public static partial class ViewerCheck
    {
        static void CheckPlaytest(ViewerApp app, ViewerUI ui)
        {
            app.NewWorld(7);
            app.StepSeasons(4 * 90);
            var w = app.World;
            VisualElement top = ui.MapArea; while (top.parent != null) top = top.parent;

            // A click in the list of levers shows the plan it fills (it is above the list, off the screen).
            ui.SelectTab(ViewerUI.Tab.Player);
            var town = w.Settlements.First(s => s.Alive && s.PolityId > 0);
            app.Select(town.Id);
            ui.ScrollToInterventions();
            ui.PickLever(LeverKind.Omen);
            Check(ui.PlanRevealed && ui.Plan.Kind == LeverKind.Omen, "playtest: a lever picked from the list brings its plan and Act into view");
            Check(ui.Plan.Polity == town.PolityId && ui.TargetText.Contains(Names.Polity(w, town.PolityId)), "playtest: a realm's lever is aimed at the selected town's realm: " + ui.TargetText);
            Check(ViewerUI.LeverLine(PlayerSystem.Def(LeverKind.Raise)).Contains("base cost 30"), "playtest: the list calls a lever's base cost by its name: " + ViewerUI.LeverLine(PlayerSystem.Def(LeverKind.Raise)));

            Check(!ViewerUI.ScenarioWords(Scenarios.Def(Scenarios.Unite)).Contains("most") && w.Params.ScenarioUniteShare < 0.5, "playtest: One land does not ask for most of the world: " + ViewerUI.ScenarioWords(Scenarios.Def(Scenarios.Unite)));

            // With a town selected, a lever between two has one end; "click another" then gives the other end.
            var away = w.Settlements.First(s => s.Alive && s.PolityId > 0 && s.PolityId != town.PolityId);
            foreach (var kind in new[] { LeverKind.OpenPass, LeverKind.Provoke })
            {
                app.Select(town.Id);
                ui.PickLever(kind);
                app.Select(away.Id);
                Check(kind == LeverKind.OpenPass ? ui.Plan.Settlement == town.Id && ui.Plan.Other == away.Id : ui.Plan.Polity == town.PolityId && ui.Plan.OtherPolity == away.PolityId,
                    "playtest: the next click on the map gives the other end of " + PlayerSystem.Def(kind).Name + ": " + ui.TargetText);
            }

            ui.PickLever(LeverKind.Omen);
            Check(ui.Plan.OtherPolity == 0 && ui.Plan.Other == 0 && ui.PlanReach.All(id => w.Settlements[id - 1].PolityId == town.PolityId), "playtest: an omen after a border incident touches one realm only (" + ui.PlanReach.Count + " towns ringed)");

            // The dead are shown as dead, and no hand is offered to them.
            var dead = w.Characters.Last(c => c.Status == CharacterStatus.Dead);
            var alive = w.Characters.First(c => c.Status == CharacterStatus.Active);
            var hand = top.Q<VisualElement>("personLevers");
            ui.ShowCharacter(dead.Id);
            Check(ui.CharacterMindText.StartsWith("Died in year ") && hand.ClassListContains("hidden") && !ui.CharacterAmbitionText.Contains("pursuing"),
                "playtest: a dead person's page says so first and offers no levers: " + ui.CharacterMindText.Split('\n')[0]);
            ui.ShowCharacter(alive.Id);
            Check(ui.CharacterMindText.StartsWith("Mood ") && !hand.ClassListContains("hidden"), "playtest: a living person's page offers them again");
            var plan = new InterventionPlan { Kind = LeverKind.Vision, Character = dead.Id, Ambition = AmbitionKind.Faith, Strength = 0.5 };
            Check(!ViewerUI.PlanAddressable(w, plan), "playtest: nothing is forecast for the dead");
            ui.ShowCharacter(-1);

            // Words.
            Check(ViewerUI.ForecastNumbers(new Forecast { Deaths = -3 }).Contains("about 3 fewer deaths;") && ViewerUI.ForecastNumbers(new Forecast { Deaths = 3 }).Contains("about 3 deaths;"),
                "playtest: lives spared are not told as a negative number of deaths");
            var a = w.Polities.Where(p => !p.Ended && p.Members.Count > 0).Take(2).ToArray();
            var war = new War { Id = w.Wars.Count + 1, Attacker = a[0].Id, Defender = a[1].Id, StartSeason = w.Season - 2 };
            var st = new ScenarioState { Id = Scenarios.Peace, Outcome = -1, OutcomeSeason = w.Season - w.Season % 4, Since = 0, Status = "a war broke the peace" };
            war.StartSeason = st.OutcomeSeason - 2;
            st.Region.Add(a[0].Members[0]);
            w.Wars.Add(war);
            string line = ViewerUI.BannerLine(w, st), name = Names.War(w, war.Id);
            w.Wars.Remove(war);
            Check(name.Contains(Names.Polity(w, war.Attacker)) && line.Contains(name.Substring(1) + " broke the peace in year " + World.YearOf(war.StartSeason) + "."),
                "playtest: a broken peace names the war and the year it began: " + line);
            if (Skins.Current.Id != "atlas") return;
            Check(!Skins.Current.Say(SkinWords.GuideSeasons, "The date at the bottom").Contains("at the bottom"), "playtest: the guide tells where the atlas has its date");

            // A marriage decided on is chronicled twice, as the decision and as the bond; the town's page tells it once.
            app.NewWorld(42);
            string twice = null; int weddings = 0;
            for (int year = 0; year < 80; year++)
            {
                app.StepSeasons(4);
                w = app.World;
                var bond = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Bond && e.Detail == "married" && e.Settlement > 0 && e.Season >= w.Season - 4);
                if (bond == null) continue;
                app.Select(bond.Settlement);
                ui.RefreshAll();
                var rows = top.Query<Label>(null, "atlas-news-text").ToList().Select(l => l.text).Where(t => t.Contains(" married ")).ToList();
                weddings += rows.Count;
                foreach (var pair in new[] { new[] { bond.CharacterId, bond.OtherCharacter } })
                {
                    string one = Names.Character(w, pair[0]).Split(' ')[0], other = Names.Character(w, pair[1]).Split(' ')[0];
                    if (rows.Count(t => t.Contains(one) && t.Contains(other)) > 1) twice = twice ?? "year " + w.Year + ": " + string.Join(" | ", rows);
                }
            }
            Check(weddings > 0 && twice == null, "playtest: the atlas's town page tells a marriage once (" + weddings + " told)" + (twice != null ? ", but twice in " + twice : ""));
        }
    }
}
