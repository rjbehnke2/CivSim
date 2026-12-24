using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's ninth pass: player agency (M13). Everything is compared with Core as it is, so the checks hold
    /// whether Core's levers, storyteller, scenarios and consequence reports are still stubs (every lever refused, empty
    /// reports, no scenarios) or filled in. On the main world (no interventions yet) and then on a second world played
    /// through the viewer: the Player tab (influence and its bar, storyteller, scenario, the lever palette in Core's
    /// order), the plan editor for every lever (cost, check and its reason, reach and its rings on the map, forecast
    /// numbers, the fields shown, refusals for a missing target and an out-of-range reach), the interventions list
    /// against Core's interventions and Consequences.Of, the intervention badges on the map, "your hand" in the
    /// chronicle and Why?, and the player history series; none of the viewing changes the state hash. Playing: a twin
    /// world built from the same seed gets the same plans through PlayerSystem.Apply directly while the viewer's world
    /// gets them through the plan editor's Act (and the same storyteller mode and scenario); after each and after
    /// stepping on, the two state hashes must agree.
    /// </summary>
    public static partial class ViewerCheck
    {
        static string F1(double v) { return v.ToString("#,0.0", Inv); }

        /// <summary>The player part of a history sample against the world when it was taken.</summary>
        static string PlayerSampleMismatch(World w, HistoryRecorder h)
        {
            int i = h.Count - 1;
            if (h.Influence.Count != h.Count || h.StorytellerPool.Count != h.Count || h.InterventionDeaths.Count != h.Count || h.ScenarioScore.Count != h.Count || h.ScenarioProgress.Count != h.Count
                || h.Interventions.Any(l => l.Count != h.Count)) return "player series lengths";
            if (h.Influence[i] != (float)w.Player.Influence) return "influence " + h.Influence[i] + " vs " + w.Player.Influence;
            if (h.StorytellerPool[i] != (float)w.Player.StorytellerInfluence) return "storyteller pool";
            float score = w.Player.Scenario != null ? (float)w.Player.Scenario.Score : float.NaN;
            if (!SameF(h.ScenarioScore[i], score)) return "scenario score " + h.ScenarioScore[i] + " vs " + score;
            float progress = w.Player.Scenario != null ? (float)w.Player.Scenario.Progress : float.NaN;
            if (!SameF(h.ScenarioProgress[i], progress)) return "scenario progress " + h.ScenarioProgress[i] + " vs " + progress;
            long deaths = w.Player.Interventions.Count > 0 ? Consequences.Hand(new StoryIndex(w)).Deaths : 0;
            if (h.InterventionDeaths[i] != (float)deaths) return "reported deaths " + h.InterventionDeaths[i] + " vs " + deaths;
            return null;
        }

        static LeverCategory? CategoryOfIntervention(WorldEvent e)
        {
            if (e.Type != WorldEventType.Intervention) return null;
            foreach (LeverKind k in Enum.GetValues(typeof(LeverKind))) if (k.ToString() == e.Action) return PlayerSystem.Defs[(int)k].Category;
            return null;
        }

        /// <summary>A target for a lever on this world: the largest live settlement (and its first live neighbour for a
        /// pass), or the most standing active notable; with extras for people and deposit levers.</summary>
        static void AimPlan(ViewerApp app, ViewerUI ui, LeverKind k, int round)
        {
            var w = app.World;
            var d = PlayerSystem.Def(k);
            ui.SelectLever(k);
            var live = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).ThenBy(s => s.Id).ToList();
            var at = live.Count > 0 ? live[round % Math.Min(live.Count, 5)] : null;
            if (d.Target == LeverTarget.Character)
            {
                var people = w.Characters.Where(c => c.Status == CharacterStatus.Active).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).ToList();
                var who = people.Count > 0 ? people[round % Math.Min(people.Count, 5)] : null;
                ui.ShowCharacter(who != null ? who.Id : -1);
                if (who != null) ui.SetPlanCharacter(who.Id);
            }
            else if (at != null)
            {
                app.Select(at.Id); // the Player tab takes the selection as the target (a pass: the first end)
                if (ui.Plan.Settlement != at.Id) ui.SetPlanSettlement(at.Id);
                if (d.Target == LeverTarget.Link)
                {
                    var other = k == LeverKind.OpenPass ? TwoLinksAway(w, at)
                        : Links.Neighbours(w, at).Select(t => t.Item1).Where(o => o.Alive).OrderBy(o => o.Id).FirstOrDefault();
                    other = other ?? live.FirstOrDefault(s => s.Id != at.Id);
                    if (other != null) app.Select(other.Id); // ... and the next click the other end
                    if (other != null && ui.Plan.Other != other.Id) ui.SetPlanOther(other.Id);
                }
            }
            ui.SetPlanStrength(new[] { 0.3, 0.5, 0.8 }[round % 3]);
            if (d.MaxYears > 0) ui.SetPlanYears(1 + round % Math.Max(1, Math.Min(3, d.MaxYears)));
            if (d.MaxRadius > 0) ui.SetPlanRadius(round % (d.MaxRadius + 1));
            if (k == LeverKind.Vision) ui.SetPlanAmbition(new[] { AmbitionKind.Power, AmbitionKind.Faith, AmbitionKind.Glory }[round % 3]);
            if (k == LeverKind.Whisper)
            {
                var pols = ViewerUI.StandingPolities(w);
                if (pols.Count > 0) ui.SetPlanGrudge(GrudgeTarget.Polity, pols[0].Id);
                else
                {
                    ui.SetPlanGrudge(GrudgeTarget.Character, 0);
                    if (ui.GrudgeTargetChoiceIds.Count > 0) ui.SetPlanGrudge(GrudgeTarget.Character, ui.GrudgeTargetChoiceIds[0]);
                }
            }
            if (k == LeverKind.Inspire) ui.SetPlanIdea(round % 2 == 0 || ui.IdeaChoiceIds.Count < 2 ? 0 : ui.IdeaChoiceIds[1]);
            if (k == LeverKind.RevealDeposit || k == LeverKind.ExhaustDeposit) ui.SetPlanCommodity(round % 2 == 0 ? -1 : (int)Commodity.Copper);
        }

        /// <summary>A live settlement two links from s and not linked to it (lowest id), or null: a pass can open there.</summary>
        static Settlement TwoLinksAway(World w, Settlement s)
        {
            var near = new HashSet<int>(Links.Neighbours(w, s).Select(t => t.Item1.Id)) { s.Id };
            return Links.Neighbours(w, s).SelectMany(t => Links.Neighbours(w, t.Item1)).Select(t => t.Item1)
                .Where(o => o.Alive && !near.Contains(o.Id) && w.EdgeIndex(s.SiteId, o.SiteId) < 0).OrderBy(o => o.Id).FirstOrDefault();
        }

        /// <summary>Closed passes on the map against Levers.ClosedBy for every link; returns the number drawn, -1 on a mismatch.</summary>
        static int ClosedPassesMismatch(ViewerApp app, out string bad)
        {
            var w = app.World;
            bad = null;
            int shown = 0;
            if (app.Map.EdgeLayerCount != w.Edges.Count) { bad = "closed-pass layer has " + app.Map.EdgeLayerCount + " links, world " + w.Edges.Count; return -1; }
            for (int i = 0; i < w.Edges.Count; i++)
            {
                ulong by = Levers.ClosedBy(w, Links.At(w, w.Edges[i].A), Links.At(w, w.Edges[i].B));
                if (app.Map.ClosedPassShown(i) != (by != 0) || app.Map.ClosedPassEvent(i) != by) { bad = "link " + i + " drawn " + app.Map.ClosedPassShown(i) + " vs closed by #" + by; return -1; }
                if (by != 0) shown++;
            }
            return shown;
        }

        /// <summary>Open a pass and close one through the plan editor (influence topped up through PlayerState, a public
        /// field): the map grows a link (every layer rebuilt, trade lines still drawn as the Trade check draws them), and
        /// the closed link is drawn while the pass is in force and not after.</summary>
        static void CheckPasses(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            w.Player.Influence = 10000;
            ui.SelectTab(ViewerUI.Tab.Player);
            var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).ThenBy(s => s.Id).First();
            var far = TwoLinksAway(w, big);
            Check(far != null, "a settlement two links from " + Names.Settlement(w, big.Id) + " for a pass: " + (far != null ? Names.Settlement(w, far.Id) : "none"));
            if (far == null) return;
            int edges = w.Edges.Count, rebuilds = app.Map.LinkRebuilds;
            ui.SelectLever(LeverKind.OpenPass);
            app.Select(big.Id); app.Select(far.Id);
            string pm = PlanMismatch(app, ui);
            var open = ui.Act();
            Check(pm == null && open != null && w.Edges.Count == edges + 1 && w.Routes.Count == w.Edges.Count && w.EdgeIndex(big.SiteId, far.SiteId) == edges
                && app.Map.LinkRebuilds == rebuilds + 1 && app.Map.EdgeObjectCount == w.Edges.Count && app.Map.EdgeLayerCount == w.Edges.Count && app.Map.TradeLinksRoot.childCount == w.Edges.Count,
                "opening a pass between " + Names.Settlement(w, big.Id) + " and " + Names.Settlement(w, far.Id) + " through the viewer adds link " + edges + " and the map rebuilds its layers for "
                + w.Edges.Count + " links ('" + ui.ActText + "'" + (pm != null ? "; plan: " + pm : "") + ")");
            CheckMap(app, "after a pass opened");
            app.StepSeasons(4);
            ui.SetMapMode(MapView.MapMode.Trade);
            double max = w.Routes.Count > 0 ? w.Routes.Max(r => r.Level) : 0;
            int wrong = 0, lines = 0;
            for (int i = 0; i < w.Edges.Count; i++)
            {
                var r = w.Routes[i];
                double t = max > 0 && r.Level > 0 ? Math.Min(1, r.Level / max) : 0;
                bool line = !r.Road && t >= MapView.TradeShownMin;
                if (line) lines++;
                if (app.Map.TradeLineShown(i) != line) wrong++;
            }
            Check(wrong == 0 && lines > 0, "a year after the pass opened the Trade map still draws every link's trade (" + lines + " lines, the new link's level "
                + w.Routes[edges].Level.ToString("0.0", Inv) + ", " + wrong + " wrong)");
            ui.SetMapMode(MapView.MapMode.State);

            var nb = Links.Neighbours(w, big).Select(t => t.Item1).Where(o => o.Alive && o.Id != far.Id).OrderBy(o => o.Id).First();
            ui.SelectLever(LeverKind.ClosePass);
            app.Select(big.Id); app.Select(nb.Id);
            ui.SetPlanYears(1);
            pm = PlanMismatch(app, ui);
            var close = ui.Act();
            int edge = w.EdgeIndex(big.SiteId, nb.SiteId);
            int shown = ClosedPassesMismatch(app, out string bad);
            Check(pm == null && close != null && Levers.Closed(w, big, nb) && shown >= 1 && app.Map.ClosedPassShown(edge) && app.Map.ClosedPassEvent(edge) == close.Event,
                "closing the pass between " + Names.Settlement(w, big.Id) + " and " + Names.Settlement(w, nb.Id) + " draws link " + edge + " closed (" + shown + " closed links, as Levers.ClosedBy says; '"
                + ui.ActText + "'" + (bad != null ? "; " + bad : "") + (pm != null ? "; plan: " + pm : "") + ")");
            app.StepSeasons(2);
            int mid = ClosedPassesMismatch(app, out string bad2);
            Check(mid >= 1 && app.Map.ClosedPassShown(edge), "the pass stays drawn closed while in force (" + mid + " closed" + (bad2 != null ? "; " + bad2 : "") + ")");
            app.StepSeasons(4);
            int after = ClosedPassesMismatch(app, out string bad3);
            Check(after >= 0 && !app.Map.ClosedPassShown(edge) && !Levers.Closed(w, big, nb) && close.Ended, "after its year the pass is open again and no longer drawn closed"
                + (bad3 != null ? "; " + bad3 : ""));
        }

        /// <summary>The plan editor's shown values against Core for the plan as it stands; returns a mismatch or null.</summary>
        static string PlanMismatch(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var p = ui.Plan;
            var d = PlayerSystem.Def(p.Kind);
            double cost = PlayerSystem.Cost(w, p);
            if (ui.PlanCost != cost) return "cost " + ui.PlanCost + " vs " + cost;
            // M15: a standing order shows its holding fee and, beside it, its follow-up prepaid.
            double pre = p.Kind == LeverKind.Contingency && p.Then != null ? PlayerSystem.Cost(w, p.Then) : 0;
            if (ui.PrepaidCost != pre) return "prepaid " + ui.PrepaidCost + " vs " + pre;
            string costWant = p.Kind == LeverKind.Contingency && p.Then != null
                ? "Costs " + F1(cost) + " influence to hold the order, and " + F1(pre) + " prepaid for what follows (refunded if it never comes): " + F1(cost + pre) + " in all (you have " + F1(w.Player.Influence) + ")"
                : "Costs " + F1(cost) + " influence (you have " + F1(w.Player.Influence) + ")";
            if (ui.CostText != costWant) return "cost text '" + ui.CostText + "' vs '" + costWant + "'";
            bool ok = PlayerSystem.Check(w, p, out string why);
            if (ui.PlanAllowed != ok || ui.PlanWhy != why) return "check " + ui.PlanAllowed + " '" + ui.PlanWhy + "' vs " + ok + " '" + why + "'";
            if (ui.CheckText != (ok ? "Can be done now." : "Cannot be done: " + why)) return "check text '" + ui.CheckText + "'";
            if (ui.ActEnabled != ok) return "Act enabled " + ui.ActEnabled;
            bool addressable = d.Target == LeverTarget.Character ? p.Character > 0 && p.Character <= w.Characters.Count
                : d.Target == LeverTarget.Link ? p.Settlement > 0 && p.Settlement <= w.Settlements.Count && p.Other > 0 && p.Other <= w.Settlements.Count
                : d.Target == LeverTarget.Polity ? p.Polity > 0 && p.Polity <= w.Polities.Count  // M14
                : d.Target == LeverTarget.House ? p.House > 0 && p.House <= w.Characters.Count
                : p.Settlement > 0 && p.Settlement <= w.Settlements.Count;
            var reach = addressable ? PlayerSystem.Reach(w, p) : new List<int>();
            if (!ui.PlanReach.SequenceEqual(reach)) return "reach [" + string.Join(",", ui.PlanReach) + "] vs [" + string.Join(",", reach) + "]";
            var sites = new HashSet<int>(reach.Where(id => id > 0 && id <= w.Settlements.Count).Select(id => w.Settlements[id - 1].SiteId - 1));
            for (int i = 0; i < w.Sites.Count; i++)
            {
                bool want = ui.CurrentTab == ViewerUI.Tab.Player && sites.Contains(i);
                if (app.Map.ReachRingShown(i) != want) return "reach ring at site " + (i + 1) + " shown " + app.Map.ReachRingShown(i);
                if (want && app.Map.ReachRingColor(i) != (ok ? MapView.ReachColor : MapView.ReachBlockedColor)) return "reach ring colour at site " + (i + 1);
            }
            if (addressable)
            {
                var f = PlayerSystem.Preview(w, p);
                var shown = ui.PlanForecast;
                if (shown == null || shown.Deaths != f.Deaths || shown.FamineRisk != f.FamineRisk || shown.Grievance != f.Grievance || shown.UnrestRisk != f.UnrestRisk
                    || shown.Chance != f.Chance || !shown.Notes.SequenceEqual(f.Notes)) return "forecast numbers differ from Preview";
                string words = Consequences.DescribeForecast(w, p);
                if (ui.ForecastShownText != words + "\n" + ViewerUI.ForecastNumbers(f, p.Kind)) return "forecast text '" + ui.ForecastShownText + "' vs '" + words + "'";
                // M15: Forecast.Chance as a percentage, when Core gives one.
                string chance = "; " + ViewerUI.ChanceName(p.Kind) + " " + (f.Chance * 100).ToString("0", Inv) + "%"
                    + (f.ChanceWithout >= 0 ? " (" + (f.ChanceWithout * 100).ToString("0", Inv) + "% without)" : "");
                if (f.Chance >= 0 != ui.ForecastShownText.EndsWith(chance)) return "forecast chance " + f.Chance + " shown as '" + ui.ForecastShownText + "'";
                if (!ui.ForecastShownText.Contains("\nForecast: about " + Math.Abs(Math.Round(f.Deaths)).ToString("N0", Inv) + (Math.Round(f.Deaths) < 0 ? " fewer deaths" : " deaths"))) return "forecast deaths";
            }
            else if (ui.PlanForecast != null) return "a forecast with no target";
            var e = ui.EditingThen ? p.Then : p; // M15: the fields are the edited plan's (an order's follow-up while editing it)
            var de = PlayerSystem.Def(e.Kind);
            if (ui.YearsShown != (de.MaxYears > 0) || ui.RadiusShown != (de.MaxRadius > 0) || ui.AmbitionShown != (e.Kind == LeverKind.Vision)
                || ui.WhisperShown != (e.Kind == LeverKind.Whisper) || ui.IdeaShown != (e.Kind == LeverKind.Inspire)
                || ui.CommodityShown != (e.Kind == LeverKind.RevealDeposit || e.Kind == LeverKind.ExhaustDeposit)) return "fields shown for " + e.Kind;
            bool fate = p.Kind == LeverKind.Prophecy || p.Kind == LeverKind.Contingency;
            if (ui.ConditionShown != (fate && !ui.EditingThen) || ui.OmenShown != (e.Kind == LeverKind.Omen) || ui.FollowUpShown != (p.Kind == LeverKind.Contingency)) return "fate fields shown for " + p.Kind;
            if (ui.ConditionValue != (p.Condition >= 1 && p.Condition <= ViewerUI.ConditionNames.Length ? ViewerUI.ConditionNames[p.Condition - 1] : "")) return "condition shown '" + ui.ConditionValue + "' for " + p.Condition;
            if (ui.OmenIll != (e.Sign < 0)) return "omen toggle " + ui.OmenIll + " for sign " + e.Sign;
            if (!ui.PlanTitleText.Contains(d.Name)) return "plan title '" + ui.PlanTitleText + "'";
            if (d.Target == LeverTarget.Settlement && addressable && !ui.TargetText.Contains(Names.Settlement(w, p.Settlement))) return "target text '" + ui.TargetText + "'";
            if (d.Target == LeverTarget.Character && addressable && !ui.TargetText.Contains(Names.Character(w, p.Character))) return "target text '" + ui.TargetText + "'";
            return null;
        }

        /// <summary>The Player tab, plan editor (every lever), interventions list, map badges, your-hand marks and player
        /// history on the world as it is; viewing must leave the state hash unchanged.</summary>
        static void CheckPlayerViews(ViewerApp app, ViewerUI ui, string label)
        {
            var w = app.World;
            var ps = w.Player;
            ulong hashBefore = w.StateHash();
            ui.SelectTab(ViewerUI.Tab.Player);
            Check(ui.CurrentTab == ViewerUI.Tab.Player && ui.InfluenceText == "Influence " + F1(ps.Influence) + " of " + F1(ps.InfluenceMax) + ", refilling "
                + F1(w.Params.PlayerInfluenceRate) + " each spring" && Mathf.Abs(ui.InfluenceFill - (ps.InfluenceMax > 0 ? Mathf.Clamp01((float)(ps.Influence / ps.InfluenceMax)) : 0f)) < 1e-4f,
                label + ": Player tab shows influence and its bar: '" + ui.InfluenceText + "' (" + ui.InfluenceFill.ToString("0.00", Inv) + " full)");
            int byTeller = ps.Interventions.Count(iv => iv.ByStoryteller);
            Check(ui.StorytellerText.StartsWith("Storyteller: " + ps.Storyteller) && ui.StorytellerText.Contains("its pool " + F1(ps.StorytellerInfluence))
                && ui.StorytellerText.Contains(byTeller + (byTeller == 1 ? " intervention" : " interventions")), label + ": storyteller line: '" + ui.StorytellerText.Replace("\n", " | ") + "'");
            string tellerWhy = null;
            InterventionPlan tellerPlan = null;
            if (ps.Storyteller != StorytellerMode.Off) tellerPlan = Storyteller.Plan(w, out tellerWhy);
            Check(ps.Storyteller == StorytellerMode.Off ? !ui.StorytellerText.Contains("considering") && !ui.StorytellerText.Contains("\n")
                : tellerPlan == null ? !ui.StorytellerText.Contains("is considering " ) : ui.StorytellerText.Contains("is considering " + PlayerSystem.Def(tellerPlan.Kind).Name) && (string.IsNullOrEmpty(tellerWhy) || ui.StorytellerText.Contains(tellerWhy)),
                label + ": the storyteller's next plan is Storyteller.Plan's (" + (tellerPlan != null ? tellerPlan.Kind + ", '" + tellerWhy + "'" : "none") + ")");
            var cat = Scenarios.All;
            Check(ui.ScenarioChoices.SequenceEqual(cat.Select(d => d.Name)) && cat.Length > 0
                && (ps.Scenario == null ? ui.ScenarioText.Contains("No scenario: the world runs free.")
                    : ui.ScenarioText.StartsWith(Scenarios.Describe(w, ps.Scenario).TrimEnd()) && ui.ScenarioText.Contains("Score " + ps.Scenario.Score.ToString("0.##", Inv) + "; progress " + (ps.Scenario.Progress * 100).ToString("0", Inv) + "%")),
                label + ": scenario control lists Core's " + cat.Length + " scenarios and the one played: '" + ui.ScenarioText.Replace("\n", " | ") + "'");

            // Palette: Core's levers grouped by category in Core's order.
            var expectKinds = PlayerSystem.Defs.OrderBy(d => (int)d.Category).ThenBy(d => (int)d.Kind).Select(d => d.Kind).ToList();
            var texts = ui.LeverRowTexts.ToList();
            bool palette = ui.LeverRowKinds.SequenceEqual(expectKinds) && expectKinds.Count == Enum.GetValues(typeof(LeverKind)).Length
                && ui.LeverRowKinds.Select((k, i) => { var d = PlayerSystem.Def(k); return texts[i].StartsWith(d.Name + ": " + d.Description) && texts[i].Contains("cost " + d.BaseCost.ToString("0.#", Inv))
                    && texts[i].Contains("subtlety " + (d.Subtlety * 100).ToString("0", Inv) + "%"); }).All(b => b)
                && ui.LeverGroupTexts.SequenceEqual(ViewerUI.CategoryNames);
            Check(palette, label + ": lever palette lists Core's " + expectKinds.Count + " levers in " + ViewerUI.CategoryNames.Length + " groups with name, description, base cost and subtlety, e.g. '" + texts.FirstOrDefault() + "'");

            // The plan editor for every lever, with a target, then without one, then with too wide a reach.
            int allowed = 0, checkedPlans = 0;
            string bad = null;
            var reasons = new Dictionary<string, int>();
            for (int k = 0; k < PlayerSystem.Defs.Length && bad == null; k++)
            {
                var kind = (LeverKind)k;
                AimPlan(app, ui, kind, k);
                string m = PlanMismatch(app, ui);
                checkedPlans++;
                if (m != null) { bad = kind + ": " + m; break; }
                if (ui.PlanAllowed) allowed++;
                else { reasons.TryGetValue(ui.PlanWhy ?? "-", out int n); reasons[ui.PlanWhy ?? "-"] = n + 1; }
                var d = PlayerSystem.Def(kind);
                if (d.MaxRadius >= 0 && d.Target == LeverTarget.Settlement)
                {
                    int r = ui.Plan.Radius;
                    ui.SetPlanRadius(d.MaxRadius + 1);
                    m = PlanMismatch(app, ui);
                    checkedPlans++;
                    if (m == null && (ui.PlanAllowed || ui.PlanWhy != "reach must be within 0.." + d.MaxRadius)) m = "too wide a reach is not refused as Core says: '" + ui.PlanWhy + "'";
                    if (m != null) { bad = kind + " (reach " + (d.MaxRadius + 1) + "): " + m; break; }
                    ui.SetPlanRadius(r);
                }
                if (d.Target == LeverTarget.Character) ui.SetPlanCharacter(0); else if (d.Target == LeverTarget.House) ui.SetPlanHouse(0); else ui.SetPlanSettlement(0);
                m = PlanMismatch(app, ui);
                checkedPlans++;
                string missing = d.Target == LeverTarget.Character ? "no such person, or they cannot be reached" : d.Target == LeverTarget.Polity ? "no such realm"
                    : d.Target == LeverTarget.House ? "no such house" : "no such settlement";
                if (m == null && (ui.PlanAllowed || ui.PlanWhy != missing)) m = "a missing target is not refused as Core says: '" + ui.PlanWhy + "'";
                if (m != null) { bad = kind + " (no target): " + m; break; }
            }
            Check(bad == null, label + ": plan editor matches Core for every lever (" + checkedPlans + " plans: cost, check and reason, reach and its map rings, forecast, fields); "
                + allowed + " of " + PlayerSystem.Defs.Length + " aimed levers possible now" + (reasons.Count > 0 ? ", refusals: " + string.Join("; ", reasons.Select(kv => "'" + kv.Key + "' x" + kv.Value)) : "")
                + (bad != null ? "; first mismatch " + bad : ""));

            // Whisper and inspiration choices.
            ui.SelectLever(LeverKind.Whisper);
            ui.SetPlanGrudge(GrudgeTarget.Polity, 0);
            var pols = ViewerUI.StandingPolities(w).Select(p => p.Id).ToList();
            bool polityChoices = ui.GrudgeTargetChoiceIds.SequenceEqual(pols);
            ui.SetPlanGrudge(GrudgeTarget.Character, 0);
            var people = w.Characters.Where(c => c.Alive && c.Id != ui.Plan.Character).OrderByDescending(c => c.Standing).ThenBy(c => c.Id).Take(ViewerUI.WhisperPeopleShown).Select(c => c.Id).ToList();
            bool personChoices = ui.GrudgeTargetChoiceIds.SequenceEqual(people);
            var ideas = new[] { 0 }.Concat(w.Ideas.Where(i => !i.Extinct).OrderByDescending(i => i.Holders).ThenBy(i => i.Id).Take(ViewerUI.InspireIdeasShown).Select(i => i.Id)).ToList();
            Check(polityChoices && personChoices && ui.IdeaChoiceIds.SequenceEqual(ideas), label + ": a whisper offers the " + pols.Count + " standing polities or " + people.Count
                + " living notables, an inspiration a new idea or the " + (ideas.Count - 1) + " most held");
            ui.SetPlanGrudge(GrudgeTarget.Polity, 0);

            // Interventions and their reports.
            var x = new StoryIndex(w);
            var listed = ps.Interventions.AsEnumerable().Reverse().Take(ViewerUI.InterventionsShown).ToList();
            var rows = ui.InterventionRowTexts.ToList();
            bool listOk = ui.InterventionIds.SequenceEqual(listed.Select(iv => iv.Id)) && rows.Count == listed.Count;
            bool rowsOk = listOk && listed.Select((iv, i) => rows[i] == ViewerUI.InterventionLine(w, iv) && rows[i].Contains(PlayerSystem.Def(iv.Plan.Kind).Name)
                && rows[i].Contains("cost " + F1(iv.Cost)) && rows[i].EndsWith(iv.ByStoryteller ? "by the storyteller" : "by you")
                && (PlayerSystem.Def(iv.Plan.Kind).MaxYears == 0 ? rows[i].Contains("at once") : rows[i].Contains((iv.Ended ? "ended in year " : "in force until year ") + World.YearOf(iv.EndSeason)))).All(b => b);
            var fresh = listed.Select(iv => Consequences.Of(x, iv)).ToList();
            bool reportsOk = listOk && ui.ReportTexts.SequenceEqual(fresh.Select(ViewerUI.ReportLine))
                && listed.Select((iv, i) => { var r = ui.ReportOf(iv); return r.Deaths == fresh[i].Deaths && r.Direct.Select(e => e.Id).SequenceEqual(fresh[i].Direct.Select(e => e.Id))
                    && r.Indirect.Select(e => e.Id).SequenceEqual(fresh[i].Indirect.Select(e => e.Id)) && r.Summary == fresh[i].Summary; }).All(b => b);
            Check(listOk && rowsOk && reportsOk, label + ": interventions list shows Core's " + ps.Interventions.Count + " interventions newest first (" + listed.Count
                + " listed) with cost, span and maker, and each report as Consequences.Of gives it" + (rows.Count > 0 ? ", e.g. '" + rows[0] + "' / '" + ui.ReportTexts[0].Replace("\n", " | ") + "'" : " (none yet: '" + "None yet." + "')"));
            if (listed.Count > 0)
            {
                var iv0 = listed[0];
                if (ui.ExpandedIntervention == iv0.Id) ui.ClickIntervention(iv0.Id); // closed
                ui.ClickInterventionRow(0);
                var r0 = fresh[0];
                var expect = new[] { iv0.Event }.Concat(r0.Direct.Take(ViewerUI.ReportDirectShown).Select(e => e.Id)).Concat(r0.Indirect.Take(ViewerUI.ReportIndirectShown).Select(e => e.Id)).ToList();
                bool opened = ui.ExpandedIntervention == iv0.Id && ui.ReportEventIds.SequenceEqual(expect) && ui.WhyVisible && ui.WhyEventId == iv0.Event;
                int pick = ui.ReportEventIds.Count - 1;
                ulong target = ui.ReportEventIds[pick];
                ui.ClickReportEvent(pick);
                Check(opened && ui.WhyEventId == target, label + ": clicking the newest intervention opens its Why? and its report's " + (expect.Count - 1) + " events, each opening Why?");
                ui.CloseWhy();
            }

            // Map badges: interventions in force or made within the last year.
            var expectBadge = new int[w.Sites.Count];
            foreach (var iv in ps.Interventions)
                if (!iv.Ended || w.Season - iv.Season < MapView.RecentInterventionSeasons)
                    foreach (int id in iv.Settlements) expectBadge[w.Settlements[id - 1].SiteId - 1] = iv.Id;
            int badges = 0, wrongBadges = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                bool want = expectBadge[i] > 0;
                if (want) badges++;
                if (app.Map.InterventionBadgeShown(i) != want || app.Map.InterventionBadgeOf(i) != expectBadge[i]) { wrongBadges++; continue; }
                if (want && app.Map.InterventionBadgeColor(i) != MapView.CategoryColor(PlayerSystem.Def(ps.Interventions[expectBadge[i] - 1].Plan.Kind).Category)) wrongBadges++;
            }
            Check(wrongBadges == 0, label + ": map marks " + badges + " settlements touched by interventions in force or of the last year, in their lever group's colour (" + wrongBadges + " wrong)");

            // Your hand: events whose cause chain reaches an intervention (Consequences.Roots), in the chronicle and Why?.
            var hand = new HashSet<ulong>();
            var origin = new Dictionary<ulong, int>();
            foreach (var e in ui.ChronicleItems)
            {
                var roots = Consequences.Roots(x, e.Id);
                var iv = roots.Count > 0 ? PlayerSystem.ByEvent(w, roots[0].Id) : null;
                if (iv != null) { hand.Add(e.Id); origin[e.Id] = iv.Id; }
            }
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            ui.PlayerView = false;
            bool plain = ui.ChronicleItems.All(e => ui.ChronicleLine(e) == "Y" + World.YearOf(e.Season) + " " + new[] { "Spring", "Summer", "Autumn", "Winter" }[World.SeasonOfYear(e.Season)] + "  " + EventText.Sentence(x, e));
            ui.PlayerView = true;
            int marked = 0, voiced = 0;
            bool handOk = true;
            foreach (var e in ui.ChronicleItems)
            {
                string line = ui.ChronicleLine(e);
                bool mine = hand.Contains(e.Id);
                string prefix = "Y" + World.YearOf(e.Season) + " " + new[] { "Spring", "Summer", "Autumn", "Winter" }[World.SeasonOfYear(e.Season)] + "  ";
                if (e.Type == WorldEventType.Intervention) { voiced++; if (line != prefix + EventText.Sentence(x, e, -1, playerView: true)) handOk = false; }
                else if (line != prefix + EventText.Sentence(x, e, -1, playerView: true) + (mine ? ViewerUI.HandSuffix : "")) handOk = false;
                else if (mine) marked++;
                if (ui.IsYourHand(e) != mine) handOk = false;
            }
            Check(plain && handOk, label + ": with 'Show your hand' off the chronicle reads as natural events; on, " + voiced + " interventions speak in the player's voice and "
                + marked + " events traced back to one are marked (" + hand.Count + " of the " + ui.ChronicleItems.Count + " rows reach an intervention)");
            ulong whyId = 0;
            foreach (var e in ui.ChronicleItems) if (hand.Contains(e.Id) && e.Type != WorldEventType.Intervention) { whyId = e.Id; break; }
            if (whyId == 0) foreach (var e in ui.ChronicleItems) if (e.Type == WorldEventType.Intervention) { whyId = e.Id; break; }
            if (whyId != 0)
            {
                ui.ShowWhy(whyId);
                int ivId = origin[whyId];
                var iv = ps.Interventions[ivId - 1];
                bool whyOk = ui.WhyText == Explain.Why(x, whyId, playerView: true) && ui.WhyHandIntervention == ivId && ui.WhyHandText.Contains(PlayerSystem.Def(iv.Plan.Kind).Name)
                    && ui.WhyHandText.Contains("year " + World.YearOf(iv.Season));
                if (iv.Event != whyId) { ui.ClickWhyHand(); whyOk &= ui.WhyEventId == iv.Event; }
                ui.PlayerView = false;
                ui.ShowWhy(whyId);
                whyOk &= ui.WhyHandText == "" && ui.WhyHandIntervention == 0 && ui.WhyText == Explain.Why(x, whyId);
                Check(whyOk, label + ": in player view Why? names the intervention an event traces back to and opens it; off, it says nothing of the player");
                ui.CloseWhy();
            }
            else
            {
                ui.ShowWhy(w.Chronicle[w.Chronicle.Count - 1].Id);
                Check(ui.WhyHandText == "" && ui.WhyHandIntervention == 0, label + ": with no interventions Why? in player view names none");
                ui.CloseWhy();
            }
            ui.PlayerView = false;

            // History.
            var h = app.History;
            ui.SelectTab(ViewerUI.Tab.History);
            int first = h.Count > 0 ? h.Years[0] - h.Spans[0] + 1 : int.MaxValue, last = h.Count > 0 ? h.Years[h.Count - 1] : int.MinValue;
            var perCat = new int[HistoryRecorder.Categories];
            foreach (var e in w.Chronicle)
            {
                var c = CategoryOfIntervention(e);
                int y = World.YearOf(e.Season);
                if (c.HasValue && y >= first && y <= last) perCat[(int)c.Value]++;
            }
            bool totals = Enumerable.Range(0, HistoryRecorder.Categories).All(c => (int)h.Interventions[c].Sum() == perCat[c]);
            bool chartsOk = ui.InfluenceChart.SampleCount == h.Count && ui.InterventionsChart.Lines.Count == HistoryRecorder.Categories && ui.HandDeathsChart.SampleCount == h.Count && ui.ScenarioChart.SampleCount == (ps.Scenario != null ? ps.Scenario.History.Count : 0)
                && (h.Count == 0 || ui.InfluenceChart.Lines[0].Value(h.Count - 1) == h.Influence[h.Count - 1]);
            Check(totals && chartsOk, label + ": player history: interventions per group over the samples ["
                + string.Join(", ", perCat) + "] match the chronicle, influence now " + F1(ps.Influence) + ", reported deaths " + (h.Count > 0 ? h.InterventionDeaths[h.Count - 1] : 0)
                + "; charts drawn (" + h.Count + " samples)");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            Check(w.StateHash() == hashBefore, label + ": the Player tab, plan editor, interventions, your hand and player history leave the state hash unchanged (" + hashBefore.ToString("x16") + ")");
        }

        /// <summary>The ninth pass: views on the main world, then a twin-world game played through the viewer.</summary>
        /// <summary>Saves (M14) on the played world: saving and loading through the viewer replays to the same world as
        /// Core's Replay does, refilling the history; rewinding gives the world Replay.To gives; the played world is
        /// loaded back at the end for the checks that follow.</summary>
        static void CheckSaves(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ulong h = w.StateHash(); int season = w.Season, choices = w.Player.Log.Count;
            var g = app.Save();
            var direct = Replay.Load(SaveGame.Parse(g.Write()));
            Check(direct.StateHash() == h && choices > 0, "saves: the played world's save (" + choices + " choices, year " + w.Year + ") replays in Core to the same hash");
            string path = Path.Combine(Path.GetTempPath(), "civsim-viewercheck-save-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
            bool saved = app.SaveTo(path), loaded = app.LoadFrom(path);
            var l = app.World;
            Check(saved && loaded && l != w && l.StateHash() == h && l.Season == season && l.Player.Log.Count == choices && l.Player.Interventions.Count == w.Player.Interventions.Count,
                "saves: saving and loading through the viewer gives the same world (hash " + l.StateHash().ToString("x16") + ")");
            Check(g.Snapshots.Count > 0 && g.Snapshots[g.Snapshots.Count - 1].Season == season && app.LastLoad != null && app.LastLoad.StartsWith("snapshot at year " + l.Year + ", then replayed 0 seasons"),
                "saves: the save carries a snapshot of now (" + g.Snapshots.Count + " in all, kept every " + ViewerApp.SnapshotYears + " years), and loading restores it: " + app.LastLoad);
            // M18: the years before the snapshot are replayed on a worker and joined in front of the history.
            bool backfilling = app.Backfilling, joined = app.FinishBackfill();
            var fastYears = app.History.Years.ToList(); var fastPop = app.History.Population.ToList(); var fastScore = app.History.ScenarioScore.ToList();
            int fastStart = app.History.StartYear;
            Check(app.LoadFrom(path, full: true) && app.World.StateHash() == h && app.LastLoad.StartsWith("replayed " + season + " seasons") && app.History.Count > 0 && PlayerSampleMismatch(app.World, app.History) == null,
                "saves: a full load replays every season and refills the history charts (" + app.History.Count + " samples): " + app.LastLoad);
            Check(backfilling && joined && fastStart == app.History.StartYear && fastYears.SequenceEqual(app.History.Years) && fastPop.SequenceEqual(app.History.Population)
                && fastScore.Select(x => float.IsNaN(x) ? -1 : x).SequenceEqual(app.History.ScenarioScore.Select(x => float.IsNaN(x) ? -1 : x)),
                "saves: after a fast load the history before the snapshot is replayed on a worker and matches a full load's (" + fastYears.Count + " samples from year " + fastStart + "): " + app.LastBackfill);
            l = app.World;
            int year = Math.Max(0, l.Year - 10);
            var expect = Replay.To(g, 4 * year);
            var kept = app.Keeper.Taken.Where(t => t.Season <= 4 * year).Select(t => t.Season).DefaultIfEmpty(-1).Max();
            bool rewound = app.RewindTo(year);
            Check(rewound && (kept < 0 ? app.LastLoad.StartsWith("replayed") : app.LastLoad.StartsWith("snapshot at year " + World.YearOf(kept) + ", then replayed " + (4 * year - kept) + " seasons")),
                "saves: rewinding starts from the nearest snapshot kept before it: " + app.LastLoad);
            Check(rewound && app.World.StateHash() == expect.StateHash() && app.World.Season == 4 * year && app.World.Player.Log.Count == expect.Player.Log.Count,
                "saves: rewinding to year " + year + " through the viewer gives the world Replay.To gives (" + app.World.Player.Log.Count + " of " + choices + " choices kept)");
            Check(!app.RewindTo(app.World.Year + 1), "saves: there is no rewinding into the future");
            ui.SelectTab(ViewerUI.Tab.Player);
            Check(ui.SaveStatus != null, "saves: the Saves section shows");
            Check(app.LoadFrom(path) && app.World.StateHash() == h, "saves: the played world loads back");
            File.Delete(path);
        }

        static void CheckPlayer(ViewerApp app, ViewerUI ui)
        {
            CheckPlayerViews(app, ui, "main world");

            const ulong seed = 2026;
            app.NewWorld(seed);
            var w = app.World;
            var twin = World.Create(DefaultDefs.Create(), new SimParams(), seed);
            Check(w.StateHash() == twin.StateHash() && w.Player.Influence == twin.Player.Influence,
                "twin worlds (seed " + seed + ") start alike, influence " + F1(w.Player.Influence));
            var h = app.History;
            Func<int, string> stepBoth = n =>
            {
                string bad = null;
                int samples = h.Count;
                for (int i = 0; i < n; i++)
                {
                    app.Clock.Step(w);
                    Simulator.Step(twin);
                    if (h.Count != samples) { samples = h.Count; bad = bad ?? PlayerSampleMismatch(w, h); }
                }
                app.StepSeasons(0);
                return bad;
            };
            string sampleBad = stepBoth(40);
            Check(w.StateHash() == twin.StateHash(), "twin worlds agree after 40 seasons (year " + w.Year + ")");

            ui.SelectTab(ViewerUI.Tab.Player);
            var mode = StorytellerMode.Drama;
            ui.SetStoryteller(mode);
            PlayerSystem.SetStoryteller(twin, mode);
            Check(w.Player.Storyteller == mode && ui.StorytellerText.StartsWith("Storyteller: Drama"), "the storyteller control sets Core's mode: '" + ui.StorytellerText + "'");
            var cat = Scenarios.All;
            int pick = Array.FindIndex(cat, d => Scenarios.Available(w, d.Id, out _));
            Check(pick >= 0, "a scenario is available on this world (" + (pick >= 0 ? cat[pick].Id : "none") + " of " + cat.Length + ")");
            if (pick >= 0)
            {
                bool viaUi = ui.StartScenario(pick);
                bool direct = Scenarios.Start(twin, cat[pick].Id) != null;
                var st = w.Player.Scenario;
                Check(viaUi && direct && w.StateHash() == twin.StateHash() && st != null && st.Id == cat[pick].Id && st.Target == twin.Player.Scenario.Target
                    && ui.ScenarioText.StartsWith(Scenarios.Describe(w, st).TrimEnd()),
                    "starting scenario '" + cat[pick].Name + "' through the viewer matches Scenarios.Start on the twin (target " + (st != null ? st.Target : 0) + "): '" + ui.ScenarioText.Replace("\n", " | ") + "'");
            }

            // M17: a regional scenario rings its region's towns on the map; switching back clears the rings.
            {
                int dark = Array.FindIndex(cat, d => d.Id == Scenarios.DarkAge);
                if (dark >= 0 && Scenarios.Available(w, Scenarios.DarkAge, out _))
                {
                    ui.StartScenario(dark);
                    Scenarios.Start(twin, Scenarios.DarkAge);
                    app.StepSeasons(0);
                    var rs = w.Player.Scenario;
                    var sites = new HashSet<int>(rs.Region.Select(id => w.Settlements[id - 1].SiteId - 1));
                    bool ringsMatch = rs.Region.Count > 0 && Enumerable.Range(0, w.Sites.Count).All(i => app.Map.ScenarioRegionShown(i) == sites.Contains(i));
                    bool coloursMatch = Enumerable.Range(0, rs.Region.Count).All(k =>
                    {
                        int site = w.Settlements[rs.Region[k] - 1].SiteId - 1;
                        return app.Map.ScenarioRegionColor(site) == (MapView.RegionTownLost(w, rs, k) ? MapView.RegionLostColor : MapView.RegionColor);
                    });
                    Check(ringsMatch && coloursMatch && ui.ScenarioText.Contains("the lands"),
                        "No dark age rings its region's " + rs.Region.Count + " towns on the map (" + Scenarios.RegionName(w, rs) + ")");
                    if (pick >= 0) { ui.StartScenario(pick); Scenarios.Start(twin, cat[pick].Id); }
                    app.StepSeasons(0);
                    bool regional = w.Player.Scenario != null && w.Player.Scenario.Region.Count > 0;
                    Check((regional || Enumerable.Range(0, w.Sites.Count).All(i => !app.Map.ScenarioRegionShown(i))) && w.StateHash() == twin.StateHash(),
                        "back on '" + (pick >= 0 ? cat[pick].Name : "none") + "', the region rings are gone and the twins agree");
                }
            }

            // A refused plan changes nothing.
            ui.SelectLever(LeverKind.Drought);
            ui.SetPlanSettlement(0);
            ulong before = w.StateHash();
            int count = w.Player.Interventions.Count;
            var none = ui.Act();
            Check(none == null && w.StateHash() == before && w.Player.Interventions.Count == count && ui.ActText == "Refused: no such settlement",
                "Act on a plan Core refuses does nothing: '" + ui.ActText + "'");

            // Play every lever through the viewer, and the same plans directly on the twin.
            int applied = 0, refused = 0, rounds = 0;
            string mismatch = null;
            for (int k = 0; k < PlayerSystem.Defs.Length; k++)
            {
                var kind = (LeverKind)k;
                AimPlan(app, ui, kind, k);
                var plan = ui.Plan;
                string pm = PlanMismatch(app, ui);
                var ivTwin = PlayerSystem.Apply(twin, plan.Clone());
                var iv = ui.Act();
                rounds++;
                if (iv != null) applied++; else refused++;
                if (pm != null) mismatch = mismatch ?? kind + ": " + pm;
                if ((iv == null) != (ivTwin == null)) mismatch = mismatch ?? kind + ": viewer " + (iv != null) + " vs direct " + (ivTwin != null);
                else if (iv != null && (iv.Id != ivTwin.Id || iv.Cost != ivTwin.Cost || iv.EndSeason != ivTwin.EndSeason || !iv.Settlements.SequenceEqual(ivTwin.Settlements)
                    || iv.Event != ivTwin.Event || w.Player.Interventions[iv.Id - 1] != iv)) mismatch = mismatch ?? kind + ": the interventions differ";
                if (iv != null && ui.ActText != "Done: " + ViewerUI.InterventionLine(w, iv)) mismatch = mismatch ?? kind + ": act text '" + ui.ActText + "'";
                if (iv == null && !ui.ActText.StartsWith("Refused: ")) mismatch = mismatch ?? kind + ": act text '" + ui.ActText + "'";
                if (w.StateHash() != twin.StateHash()) mismatch = mismatch ?? kind + ": hashes differ after acting";
                string sb = stepBoth(k % 4 == 3 ? 4 : 2);
                sampleBad = sampleBad ?? sb;
                if (w.StateHash() != twin.StateHash()) mismatch = mismatch ?? kind + ": hashes differ after stepping on";
            }
            Check(mismatch == null, "acting through the viewer goes through PlayerSystem.Apply: " + rounds + " plans, " + applied + " applied and " + refused
                + " refused alike on both worlds, and the twin hashes agree after each and after stepping on (" + w.StateHash().ToString("x16") + ")" + (mismatch != null ? "; first mismatch " + mismatch : ""));
            string more = stepBoth(4 * 30);
            sampleBad = sampleBad ?? more;
            Check(w.StateHash() == twin.StateHash() && sampleBad == null, "30 more years with the storyteller on Drama: twins agree (year " + w.Year + ", " + w.Player.Interventions.Count
                + " interventions, " + w.Player.Interventions.Count(iv => iv.ByStoryteller) + " by the storyteller), and every player history sample matches the world" + (sampleBad != null ? ": " + sampleBad : ""));
            CheckPlayerViews(app, ui, "played world");
            CheckSaves(app, ui);
            ui.SetStoryteller(StorytellerMode.Off);
            CheckPasses(app, ui);
            CheckPlayerSynthetic(app, ui);
            CheckFateControls(app, ui); // M15, the eleventh pass (ViewerCheckFate.cs)
            CheckDataPacks(app, ui);
        }

        /// <summary>Synthetic interventions written through Core's public types on the played world (it is replaced
        /// next), so the list, badges, player voice and Why? marking are exercised even while Core's levers refuse
        /// everything: a drought in force on the largest settlement (reach 1), an instant vision by the storyteller this
        /// season, and a pass closed long ago and ended.</summary>
        static void CheckPlayerSynthetic(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var ps = w.Player;
            var big = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
            Intervention Add(InterventionPlan p, int season, int end, bool teller, bool ended, Settlement at, int character)
            {
                var ev = w.NewEvent(WorldEventType.Intervention, at, p.Strength);
                ev.Action = p.Kind.ToString(); ev.Reason = teller ? "storyteller" : "player";
                if (character > 0) ev.CharacterId = character;
                if (PlayerSystem.Def(p.Kind).Target == LeverTarget.Link) ev.OtherParty = p.Other;
                if (PlayerSystem.Def(p.Kind).MaxYears > 0) ev.EndSeason = end;
                var iv = new Intervention { Id = ps.Interventions.Count + 1, Plan = p, Season = season, EndSeason = end, Cost = PlayerSystem.Cost(w, p), Event = ev.Id, ByStoryteller = teller, Ended = ended };
                iv.Settlements.AddRange(PlayerSystem.Reach(w, p));
                ps.Interventions.Add(iv);
                return iv;
            }
            var drought = Add(new InterventionPlan { Kind = LeverKind.Drought, Settlement = big.Id, Strength = 0.5, Years = 2, Radius = 1 }, w.Season, w.Season + 7, false, false, big, 0);
            var who = w.Characters.Where(c => c.Status == CharacterStatus.Active).OrderByDescending(c => c.Standing).FirstOrDefault();
            Intervention vision = null;
            if (who != null)
                vision = Add(new InterventionPlan { Kind = LeverKind.Vision, Character = who.Id, Ambition = AmbitionKind.Glory, Years = 0 }, w.Season, w.Season, true, true, w.Settlements[who.Settlement - 1], who.Id);
            var other = Links.Neighbours(w, big).Select(t => t.Item1).Where(o => o.Alive).OrderBy(o => o.Id).FirstOrDefault();
            Intervention pass = null;
            if (other != null)
                pass = Add(new InterventionPlan { Kind = LeverKind.ClosePass, Settlement = big.Id, Other = other.Id, Strength = 0.4, Years = 1 }, w.Season - 8, w.Season - 5, false, true, big, 0);
            app.StepSeasons(0);
            ui.SelectTab(ViewerUI.Tab.Player);
            var x = new StoryIndex(w);
            int site = big.SiteId - 1;
            Check(app.Map.InterventionBadgeShown(site) && app.Map.InterventionBadgeColor(site) == MapView.CategoryColor(LeverCategory.Climate)
                && drought.Settlements.All(id => app.Map.InterventionBadgeShown(w.Settlements[id - 1].SiteId - 1))
                && (vision == null || app.Map.InterventionBadgeOf(w.Settlements[who.Settlement - 1].SiteId - 1) != 0)
                && ui.InterventionIds.SequenceEqual(ps.Interventions.AsEnumerable().Reverse().Select(iv => iv.Id)),
                "synthetic interventions: " + ps.Interventions.Count + " listed newest first and marked on the map (the drought on " + Names.Settlement(w, big.Id) + " and its "
                + (drought.Settlements.Count - 1) + " neighbours in the climate colour" + (vision != null ? ", the vision's town" : "") + (pass != null ? "; the old ended pass not marked" : "") + ")");
            var rows = ui.InterventionRowTexts.ToList();
            string droughtRow = rows[ui.InterventionIds.ToList().IndexOf(drought.Id)];
            Check(droughtRow.Contains("drought on " + Names.Settlement(w, big.Id)) && droughtRow.Contains("strength 50%") && droughtRow.Contains("2 years") && droughtRow.Contains("reach 1")
                && droughtRow.Contains("in force until year " + World.YearOf(drought.EndSeason)) && droughtRow.EndsWith("by you")
                && (vision == null || rows[ui.InterventionIds.ToList().IndexOf(vision.Id)].Contains("ambition glory") && rows[ui.InterventionIds.ToList().IndexOf(vision.Id)].EndsWith("by the storyteller")),
                "synthetic interventions read in the list: '" + droughtRow + "'" + (vision != null ? " / '" + rows[ui.InterventionIds.ToList().IndexOf(vision.Id)] + "'" : ""));
            var ev = x.Event(drought.Event);
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            ui.PlayerView = false;
            string natural = ui.ChronicleLine(ev);
            ui.PlayerView = true;
            string voiced = ui.ChronicleLine(ev);
            Check(!natural.Contains("your hand") && !natural.Contains("By your hand") && voiced.Contains(ViewerUI.PlayerVoiceText(x, ev)) && natural != voiced,
                "an intervention reads as a natural event in the chronicle ('" + natural + "') and in the player's voice with 'Show your hand' ('" + voiced + "')");
            ui.PlayerView = false;
            CheckPlayerViews(app, ui, "synthetic interventions");
        }
    }
}
