using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;

namespace CivSim.Core.Player
{
    /// <summary>
    /// The player as an unseen force (M13, DESIGN 6.24). The player spends influence (refilling each spring) on levers;
    /// each costs BaseCost x (0.5 + strength) x reach x duration x (1 + PlayerBlatant x (1 - subtlety)), so natural-
    /// looking interventions are cheap and blatant ones dear. An intervention is a chronicle event
    /// (WorldEventType.Intervention: Action = the lever, Reason = "player" or "storyteller", Severity = strength), so
    /// every later event that cites it, directly or down a chain, can be traced back to the player; the story layer
    /// tells it as a natural event in the chronicle. Environment levers live in Levers (climate, disease, land), people
    /// levers in PeopleLevers; Storyteller applies levers by its own rules from its own pool; Scenarios keeps goals and
    /// a score. Step runs first in every Simulator.Step.
    /// </summary>
    public static class PlayerSystem
    {
        public static readonly LeverDef[] Defs = BuildDefs();

        public static LeverDef Def(LeverKind k) { return Defs[(int)k]; }

        private static LeverDef D(LeverKind k, LeverCategory c, string name, string desc, LeverTarget t, double cost, double subtle, int years, int radius)
        {
            return new LeverDef { Kind = k, Category = c, Name = name, Description = desc, Target = t, BaseCost = cost, Subtlety = subtle, MaxYears = years, MaxRadius = radius };
        }

        private static LeverDef[] BuildDefs()
        {
            var S = LeverTarget.Settlement; var L = LeverTarget.Link; var C = LeverTarget.Character;
            return new[]
            {
                D(LeverKind.Drought, LeverCategory.Climate, "drought", "dry years: poor harvests", S, 8, 0.9, 5, 2),
                D(LeverKind.Bounty, LeverCategory.Climate, "good years", "kind weather: rich harvests", S, 8, 0.9, 5, 2),
                D(LeverKind.HarshWinter, LeverCategory.Climate, "harsh winter", "bitter cold: deaths among the old and young, poor harvests", S, 6, 0.8, 3, 2),
                D(LeverKind.Flood, LeverCategory.Climate, "flood", "a river floods: stores spoiled, fields drowned, some drowned", S, 10, 0.7, 0, 1),
                D(LeverKind.Plague, LeverCategory.Disease, "plague", "a sickness breaks out", S, 20, 0.5, 0, 1),
                D(LeverKind.EasePlague, LeverCategory.Disease, "ease sickness", "a sickness spares more than it should", S, 15, 0.6, 3, 1),
                D(LeverKind.RevealDeposit, LeverCategory.Land, "reveal a deposit", "a vein of salt, copper, tin or iron is found", S, 15, 0.5, 0, 0),
                D(LeverKind.ExhaustDeposit, LeverCategory.Land, "exhaust a deposit", "a mine runs dry", S, 15, 0.5, 0, 0),
                D(LeverKind.EnrichSoil, LeverCategory.Land, "enrich the soil", "silt and rest restore the fields", S, 10, 0.7, 0, 1),
                D(LeverKind.ExhaustSoil, LeverCategory.Land, "exhaust the soil", "the fields tire", S, 10, 0.7, 0, 1),
                D(LeverKind.OpenPass, LeverCategory.Land, "open a pass", "a way opens between two places", L, 30, 0.3, 0, 0),
                D(LeverKind.ClosePass, LeverCategory.Land, "close a pass", "a landslide or flood cuts a road", L, 20, 0.5, 20, 0),
                D(LeverKind.Vision, LeverCategory.People, "a vision", "a notable dreams of a life's goal", C, 25, 0.3, 0, 0),
                D(LeverKind.Whisper, LeverCategory.People, "a whisper", "a notable comes to resent someone", C, 15, 0.6, 0, 0),
                D(LeverKind.Inspire, LeverCategory.People, "an inspiration", "a notable is struck by an idea, old or new", C, 20, 0.4, 0, 0),
                D(LeverKind.Raise, LeverCategory.People, "raise someone", "an ordinary person rises to notice", S, 30, 0.3, 0, 0),
            };
        }

        // ---------- cost and checks ----------

        /// <summary>Influence an intervention costs: BaseCost x (0.5 + strength) x (1 + PlayerRadiusCost x radius) x
        /// years^PlayerYearsPower (at least 1) x (1 + PlayerBlatant x (1 - subtlety)).</summary>
        public static double Cost(World w, InterventionPlan plan)
        {
            var p = w.Params; var d = Def(plan.Kind);
            double years = Math.Max(1, d.MaxYears == 0 ? 1 : plan.Years);
            return d.BaseCost * (0.5 + Clamp01(plan.Strength)) * (1 + p.PlayerRadiusCost * Math.Max(0, plan.Radius)) * Math.Pow(years, p.PlayerYearsPower) * (1 + p.PlayerBlatant * (1 - d.Subtlety));
        }

        /// <summary>Whether a plan can be carried out now, and if not why ("not enough influence", "no such settlement",
        /// the lever's own reason).</summary>
        public static bool Check(World w, InterventionPlan plan, out string why, bool storyteller = false)
        {
            var d = Def(plan.Kind);
            why = null;
            if (plan.Strength < 0 || plan.Strength > 1) { why = "strength must be within 0..1"; return false; }
            if (plan.Radius < 0 || plan.Radius > d.MaxRadius) { why = "reach must be within 0.." + d.MaxRadius; return false; }
            if (d.MaxYears == 0 ? plan.Years > 1 : plan.Years < 1 || plan.Years > d.MaxYears) { why = d.MaxYears == 0 ? "this happens at once" : "it can last 1.." + d.MaxYears + " years"; return false; }
            if (d.Target != LeverTarget.Character && (plan.Settlement <= 0 || plan.Settlement > w.Settlements.Count || !w.Settlements[plan.Settlement - 1].Alive)) { why = "no such settlement"; return false; }
            if (d.Target == LeverTarget.Character && (plan.Character <= 0 || plan.Character > w.Characters.Count || w.CharacterById(plan.Character).Status != Characters.CharacterStatus.Active)) { why = "no such person, or they cannot be reached"; return false; }
            double pool = storyteller ? w.Player.StorytellerInfluence : w.Player.Influence;
            if (Cost(w, plan) > pool + 1e-9) { why = "not enough influence"; return false; }
            return d.Category == LeverCategory.People ? PeopleLevers.Valid(w, plan, out why) : Levers.Valid(w, plan, out why);
        }

        /// <summary>The settlements an intervention touches: the target, and those within Radius links (BFS over
        /// links, ids in ascending order). For links: both ends; for people: the character's settlement.</summary>
        public static List<int> Reach(World w, InterventionPlan plan)
        {
            var d = Def(plan.Kind);
            var list = new List<int>();
            if (d.Target == LeverTarget.Character) { list.Add(w.CharacterById(plan.Character).Settlement); return list; }
            if (d.Target == LeverTarget.Link) { list.Add(Math.Min(plan.Settlement, plan.Other)); list.Add(Math.Max(plan.Settlement, plan.Other)); return list; }
            var seen = new HashSet<int> { plan.Settlement };
            var frontier = new List<int> { plan.Settlement };
            for (int r = 0; r < plan.Radius; r++)
            {
                var next = new List<int>();
                foreach (int id in frontier)
                    foreach (var (o, _) in Links.Neighbours(w, w.Settlements[id - 1]))
                        if (o.Alive && seen.Add(o.Id)) next.Add(o.Id);
                next.Sort(); frontier = next;
            }
            list.AddRange(seen); list.Sort();
            return list;
        }

        /// <summary>A rough preview of the likely effects (no state change, no RNG).</summary>
        public static Forecast Preview(World w, InterventionPlan plan)
        {
            return Def(plan.Kind).Category == LeverCategory.People ? PeopleLevers.Forecast(w, plan) : Levers.Forecast(w, plan);
        }

        // ---------- applying ----------

        /// <summary>Carries out a plan now (between seasons): pays, writes the Intervention event, records it and starts
        /// it. Returns null (and changes nothing) if Check fails.</summary>
        public static Intervention Apply(World w, InterventionPlan plan, bool storyteller = false)
        {
            if (!Check(w, plan, out _, storyteller)) return null;
            var d = Def(plan.Kind);
            double cost = Cost(w, plan);
            if (storyteller) w.Player.StorytellerInfluence -= cost; else w.Player.Influence -= cost;
            var iv = new Intervention
            {
                Id = w.Player.Interventions.Count + 1, Plan = plan.Clone(), Season = w.Season, Cost = cost, ByStoryteller = storyteller,
                EndSeason = d.MaxYears == 0 ? w.Season : w.Season + 4 * plan.Years - 1,
            };
            iv.Settlements.AddRange(Reach(w, plan));
            var at = d.Target == LeverTarget.Character ? w.Settlements[w.CharacterById(plan.Character).Settlement - 1] : w.Settlements[plan.Settlement - 1];
            var ev = w.NewEvent(WorldEventType.Intervention, at, plan.Strength);
            ev.Action = plan.Kind.ToString(); ev.Reason = storyteller ? "storyteller" : "player";
            if (d.Target == LeverTarget.Character) ev.CharacterId = plan.Character;
            if (d.Target == LeverTarget.Link) ev.OtherParty = plan.Other;
            if (d.MaxYears > 0) ev.EndSeason = iv.EndSeason;
            iv.Event = ev.Id;
            w.Player.Interventions.Add(iv);
            if (d.Category == LeverCategory.People) PeopleLevers.Begin(w, iv, ev);
            else Levers.Begin(w, iv, ev);
            if (d.MaxYears == 0 && d.Category != LeverCategory.People) { Levers.End(w, iv); iv.Ended = true; }
            if (d.Category == LeverCategory.People) iv.Ended = true;
            return iv;
        }

        /// <summary>First in every season: in spring, influence refills (PlayerInfluenceRate a year, at most
        /// PlayerInfluenceMax), then the storyteller acts and the scenario is scored; every season, interventions in force
        /// set their hooks (Levers.Step), and those past their span end (Levers.End).</summary>
        public static void Step(World w)
        {
            var p = w.Params; var ps = w.Player;
            if (World.SeasonOfYear(w.Season) == 0 && w.Season >= 0)
            {
                ps.InfluenceMax = p.PlayerInfluenceMax;
                ps.Influence = Math.Min(ps.InfluenceMax, ps.Influence + p.PlayerInfluenceRate);
                Storyteller.Step(w);
                Scenarios.Step(w);
            }
            foreach (var iv in ps.Interventions)
            {
                if (iv.Ended) continue;
                if (w.Season > iv.EndSeason) { Levers.End(w, iv); iv.Ended = true; continue; }
                Levers.Step(w, iv);
            }
        }

        /// <summary>The intervention behind an event id, or null.</summary>
        public static Intervention ByEvent(World w, ulong ev)
        {
            foreach (var iv in w.Player.Interventions) if (iv.Event == ev) return iv;
            return null;
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
