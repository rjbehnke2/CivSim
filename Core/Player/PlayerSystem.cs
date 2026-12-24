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
            var S = LeverTarget.Settlement; var L = LeverTarget.Link; var C = LeverTarget.Character; var P = LeverTarget.Polity; var H = LeverTarget.House;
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
                D(LeverKind.EnrichSoil, LeverCategory.Land, "enrich the soil", "silt and rest restore the fields", S, 18, 0.7, 0, 1), // M14 playtest: 10 paid 3x any other lever
                D(LeverKind.ExhaustSoil, LeverCategory.Land, "exhaust the soil", "the fields tire", S, 10, 0.7, 0, 1),
                D(LeverKind.OpenPass, LeverCategory.Land, "open a pass", "a way opens between two places", L, 30, 0.3, 0, 0),
                D(LeverKind.ClosePass, LeverCategory.Land, "close a pass", "a landslide or flood cuts a road", L, 20, 0.5, 20, 0),
                D(LeverKind.Vision, LeverCategory.People, "a vision", "a notable dreams of a life's goal", C, 25, 0.3, 0, 0),
                D(LeverKind.Whisper, LeverCategory.People, "a whisper", "a notable comes to resent someone", C, 15, 0.6, 0, 0),
                D(LeverKind.Inspire, LeverCategory.People, "an inspiration", "a notable is struck by an idea, old or new", C, 20, 0.4, 0, 0),
                D(LeverKind.Raise, LeverCategory.People, "raise someone", "an ordinary person rises to notice", S, 30, 0.3, 0, 0),
                // M14 (RealmLevers, FateLevers). At strength 0.5: a ruler's death 82, a mutiny 57, an incident 32, an omen 12; a
                // prophecy over 10 years 40, a 5-year curse 41, a 10-year standing order 22 (plus its Then, prepaid).
                D(LeverKind.RulerDeath, LeverCategory.Realm, "a ruler's death", "a ruler falls ill and dies", P, 40, 0.3, 0, 0),
                D(LeverKind.Mutiny, LeverCategory.Realm, "a mutiny", "an army turns on its general", C, 30, 0.4, 0, 0),
                D(LeverKind.Provoke, LeverCategory.Realm, "a border incident", "a quarrel on the border sets two realms against each other", P, 20, 0.6, 0, 0),
                D(LeverKind.Omen, LeverCategory.Realm, "an omen", "a sign in the sky, read as favour or doom for a realm", P, 8, 0.7, 0, 0),
                D(LeverKind.Prophecy, LeverCategory.Fate, "a prophecy", "a seer foretells what will come; if it does, faith follows", S, 4, 0.6, 20, 0),
                D(LeverKind.Curse, LeverCategory.Fate, "a curse", "ill luck follows a house", H, 6, 0.4, 20, 0),
                D(LeverKind.Contingency, LeverCategory.Fate, "if this, then that", "a standing order: when a condition comes about, a lever acts", S, 2, 0.5, 20, 0),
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
            if (!InRange(plan, out why)) return false;
            var d = Def(plan.Kind);
            if (d.Target == LeverTarget.Polity && (plan.Polity <= 0 || plan.Polity > w.Polities.Count || w.Polities[plan.Polity - 1].Ended)) { why = "no such realm"; return false; }
            if (d.Target == LeverTarget.House && plan.House <= 0) { why = "no such house"; return false; }
            if ((d.Target == LeverTarget.Settlement || d.Target == LeverTarget.Link) && (plan.Settlement <= 0 || plan.Settlement > w.Settlements.Count || !w.Settlements[plan.Settlement - 1].Alive)) { why = "no such settlement"; return false; }
            if (d.Target == LeverTarget.Character && (plan.Character <= 0 || plan.Character > w.Characters.Count || w.CharacterById(plan.Character).Status != Characters.CharacterStatus.Active)) { why = "no such person, or they cannot be reached"; return false; }
            double pool = storyteller ? w.Player.StorytellerInfluence : w.Player.Influence;
            if (Cost(w, plan) > pool + 1e-9) { why = "not enough influence"; return false; }
            switch (d.Category)
            {
                case LeverCategory.People: return PeopleLevers.Valid(w, plan, out why);
                case LeverCategory.Realm: return RealmLevers.Valid(w, plan, out why);
                case LeverCategory.Fate: return FateLevers.Valid(w, plan, out why);
                default: return Levers.Valid(w, plan, out why);
            }
        }

        /// <summary>Whether a plan's strength, reach and span are within its lever's limits, whatever the world, and if not
        /// why. Written so that a strength that is not a number is refused too.</summary>
        private static bool InRange(InterventionPlan plan, out string why)
        {
            var d = Def(plan.Kind);
            why = null;
            if (!(plan.Strength >= 0 && plan.Strength <= 1)) { why = "strength must be within 0..1"; return false; }
            if (plan.Radius < 0 || plan.Radius > d.MaxRadius) { why = "reach must be within 0.." + d.MaxRadius; return false; }
            if (d.MaxYears == 0 ? plan.Years > 1 : plan.Years < 1 || plan.Years > d.MaxYears) { why = d.MaxYears == 0 ? "this happens at once" : "it can last 1.." + d.MaxYears + " years"; return false; }
            return true;
        }

        /// <summary>The settlements an intervention touches: the target, and those within Radius links (BFS over
        /// links, ids in ascending order). For links: both ends; for people: the character's settlement.</summary>
        public static List<int> Reach(World w, InterventionPlan plan)
        {
            var d = Def(plan.Kind);
            var list = new List<int>();
            // A plan still being made (the viewer asks as it is edited) may not have its target yet: reach nothing.
            if (d.Target == LeverTarget.Character && (plan.Character <= 0 || plan.Character > w.Characters.Count)) return list;
            if (d.Target == LeverTarget.Polity && (plan.Polity <= 0 || plan.Polity > w.Polities.Count)) return list;
            if ((d.Target == LeverTarget.Settlement || d.Target == LeverTarget.Link) && (plan.Settlement <= 0 || plan.Settlement > w.Settlements.Count)) return list;
            if (d.Target == LeverTarget.Link && (plan.Other <= 0 || plan.Other > w.Settlements.Count)) return list;
            if (d.Target == LeverTarget.Character) { list.Add(w.CharacterById(plan.Character).Settlement); return list; }
            if (d.Target == LeverTarget.Polity)
            {
                list.AddRange(w.Polities[plan.Polity - 1].Members);
                if (plan.OtherPolity > 0 && plan.OtherPolity <= w.Polities.Count) foreach (int m in w.Polities[plan.OtherPolity - 1].Members) if (!list.Contains(m)) list.Add(m);
                list.Sort(); return list;
            }
            if (d.Target == LeverTarget.House) { var hs = HouseSeat(w, plan.House); if (hs != null) list.Add(hs.Id); return list; }
            if (d.Target == LeverTarget.Link) { list.Add(Math.Min(plan.Settlement, plan.Other)); list.Add(Math.Max(plan.Settlement, plan.Other)); return list; }
            var seen = new HashSet<int> { plan.Settlement };
            var frontier = new List<int> { plan.Settlement };
            for (int r = 0; r < plan.Radius && frontier.Count > 0; r++)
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

        /// <summary>A rough preview of the likely effects (no state change, no RNG). A plan outside its lever's limits gets
        /// only a note saying so: a forecast runs the plan's whole span and reach, however long or wide.</summary>
        public static Forecast Preview(World w, InterventionPlan plan)
        {
            if (!InRange(plan, out string why)) { var f = new Forecast(); f.Notes.Add("not possible: " + why); return f; }
            switch (Def(plan.Kind).Category)
            {
                case LeverCategory.People: return PeopleLevers.Forecast(w, plan);
                case LeverCategory.Realm: return RealmLevers.Forecast(w, plan);
                case LeverCategory.Fate: return FateLevers.Forecast(w, plan);
                default: return Levers.Forecast(w, plan);
            }
        }

        // ---------- applying ----------

        /// <summary>Carries out a plan now (between seasons): pays, writes the Intervention event, records it and starts
        /// it. Returns null (and changes nothing) if Check fails.</summary>
        public static Intervention Apply(World w, InterventionPlan plan, bool storyteller = false) { return Apply(w, plan, storyteller, !storyteller, 0); }

        /// <summary>As Apply; record = whether it goes in the player's Log (a contingency's firing does not: it follows
        /// from the logged contingency); cause = an event the Intervention event cites (the contingency's).</summary>
        public static Intervention Apply(World w, InterventionPlan plan, bool storyteller, bool record, ulong cause)
        {
            if (!Check(w, plan, out _, storyteller)) return null;
            if (record) w.Player.Log.Add(new PlayerAction { Season = w.Season, Kind = PlayerActionKind.Intervene, Plan = plan.Clone() });
            var d = Def(plan.Kind);
            double cost = Cost(w, plan);
            if (storyteller) w.Player.StorytellerInfluence -= cost; else w.Player.Influence -= cost;
            var iv = new Intervention
            {
                Id = w.Player.Interventions.Count + 1, Plan = plan.Clone(), Season = w.Season, Cost = cost, ByStoryteller = storyteller,
                EndSeason = d.MaxYears == 0 ? w.Season : w.Season + 4 * plan.Years - 1,
            };
            iv.Settlements.AddRange(Reach(w, plan));
            var at = AtSettlement(w, plan);
            var ev = w.NewEvent(WorldEventType.Intervention, at, plan.Strength);
            if (cause != 0) ev.Causes.Add(cause);
            if (plan.Polity > 0) ev.Polity = plan.Polity;
            ev.Action = plan.Kind.ToString(); ev.Reason = storyteller ? "storyteller" : "player";
            if (d.Target == LeverTarget.Character) ev.CharacterId = plan.Character;
            if (d.Target == LeverTarget.Link) ev.OtherParty = plan.Other;
            if (d.MaxYears > 0) ev.EndSeason = iv.EndSeason;
            iv.Event = ev.Id;
            w.Player.Interventions.Add(iv);
            switch (d.Category)
            {
                case LeverCategory.People: PeopleLevers.Begin(w, iv, ev); iv.Ended = true; break;
                case LeverCategory.Realm: RealmLevers.Begin(w, iv, ev); if (d.MaxYears == 0) { RealmLevers.End(w, iv); iv.Ended = true; } break;
                case LeverCategory.Fate: FateLevers.Begin(w, iv, ev); if (d.MaxYears == 0) { FateLevers.End(w, iv); iv.Ended = true; } break;
                default: Levers.Begin(w, iv, ev); if (d.MaxYears == 0) { Levers.End(w, iv); iv.Ended = true; } break;
            }
            return iv;
        }

        /// <summary>The settlement an intervention's event is placed at: the target, the character's town, a realm's
        /// capital, a house's seat (the founder's settlement, else the last member's).</summary>
        public static Settlement AtSettlement(World w, InterventionPlan plan)
        {
            switch (Def(plan.Kind).Target)
            {
                case LeverTarget.Character: return w.Settlements[w.CharacterById(plan.Character).Settlement - 1];
                case LeverTarget.Polity: { var pol = w.Polities[plan.Polity - 1]; return pol.Capital > 0 ? w.Settlements[pol.Capital - 1] : null; }
                case LeverTarget.House: return HouseSeat(w, plan.House);
                default: return w.Settlements[plan.Settlement - 1];
            }
        }

        /// <summary>The living settlement holding the house founded by character `house` (M14: also a living founder's
        /// house), or null.</summary>
        public static Settlement HouseSeat(World w, int house)
        {
            foreach (var s in w.Settlements) if (s.Alive) foreach (var h in s.Houses) if (h.Id == house) return s;
            // Settlement.Houses remembers houses whose founder has ended; a living founder's house is seated where they
            // are, else where its first living member is.
            if (house > 0 && house <= w.Characters.Count)
            {
                var f = w.CharacterById(house);
                if (f.Alive && f.Settlement > 0 && w.Settlements[f.Settlement - 1].Alive) return w.Settlements[f.Settlement - 1];
                foreach (var ch in w.Characters) if (ch.Alive && ch.HouseId == house && ch.Settlement > 0 && w.Settlements[ch.Settlement - 1].Alive) return w.Settlements[ch.Settlement - 1];
            }
            return null;
        }

        /// <summary>The player sets the storyteller's mode (recorded in the Log).</summary>
        public static void SetStoryteller(World w, StorytellerMode mode)
        {
            if (w.Player.Storyteller == mode) return;
            w.Player.Storyteller = mode;
            w.Player.Log.Add(new PlayerAction { Season = w.Season, Kind = PlayerActionKind.Storyteller, Mode = mode });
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
            for (int i = 0, n = ps.Interventions.Count; i < n; i++) // those added meanwhile (a contingency firing) start next season
            {
                var iv = ps.Interventions[i];
                if (iv.Ended) continue;
                var cat = Def(iv.Plan.Kind).Category;
                if (w.Season > iv.EndSeason)
                {
                    if (cat == LeverCategory.Realm) RealmLevers.End(w, iv); else if (cat == LeverCategory.Fate) FateLevers.End(w, iv); else Levers.End(w, iv);
                    iv.Ended = true; continue;
                }
                if (cat == LeverCategory.Realm) RealmLevers.Step(w, iv); else if (cat == LeverCategory.Fate) FateLevers.Step(w, iv); else Levers.Step(w, iv);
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
