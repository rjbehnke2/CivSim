using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;

namespace CivSim.Core.Player
{
    /// <summary>
    /// The storyteller (M13, DESIGN 6.24): an optional automatic director that applies levers by its own rules, through
    /// PlayerSystem.Apply(storyteller: true), from its own pool (PlayerState.StorytellerInfluence), for watching without
    /// playing. Off by default; when Off it does nothing at all (its pool is kept, not refilled).
    ///
    /// Each spring (PlayerSystem.Step) with a mode set: the pool refills by StorytellerRate[mode] (at most
    /// StorytellerMax); then, if its last intervention was at least StorytellerYears[mode] years ago, it lists candidate
    /// plans by its rules, cheapens each until it fits the pool (strength, then years and reach), and applies them in
    /// order until one is accepted, trying at most StorytellerTries a spring. A plan the levers refuse (Apply returns null)
    /// changes nothing and the next is tried.
    ///   Calm   softens crises: eases a plague seen in the past year or on its way (the largest towns first), brings
    ///          good years where hunger looms (an open famine, a famine in the past year (M14), or food satisfaction below StorytellerHunger, the hungriest
    ///          first), enriches exhausted soil (below StorytellerSoil, the poorest first).
    ///   Drama  raises the stakes where tension is already rising, in an order rotated by a draw: a whisper between two
    ///          notables who already dislike each other (opinion at or below -StorytellerRivalry, the most bitter and
    ///          prominent pair first, unless the grudge is already held); a vision for an ambitious notable with no
    ///          ambition (one fitting their role: rulers and generals glory, rebels power, priests and prophets faith,
    ///          merchants wealth); a drought around the capital of a proud realm (high legitimacy, several members) when
    ///          the world's climate isn't already poor. Then (M14) a border incident between neighbouring old enemies
    ///          (enmity at least StorytellerFeud), at peace and under no truce.
    ///   Chaos  in a spring it may act, with chance StorytellerChaosRate: any lever, aimed at random (a living settlement,
    ///          a link or a link two steps away, an active notable; M14: a realm and a neighbour, a sign, a house, a
    ///          general at war, a condition), with random strength, span and reach; never a standing order.
    /// RNG: stream SeedMix.Of(w.Seed, season, StorytellerStreamTag), a fixed Draws draws each spring it is due.
    /// Plan(w) shows the plan it would try first this spring without changing anything.
    /// </summary>
    public static class Storyteller
    {
        public const ulong StorytellerStreamTag = 0x5707;
        /// <summary>Draws taken each spring the storyteller is due (whatever it then does).</summary>
        public const int Draws = 32;

        /// <summary>Each spring (PlayerSystem.Step), when the mode is not Off: refill its pool and maybe intervene.</summary>
        public static void Step(World w)
        {
            var ps = w.Player; var p = w.Params;
            if (ps.Storyteller == StorytellerMode.Off) return;
            ps.StorytellerInfluence = Refilled(w);
            var list = Candidates(w, ps.StorytellerInfluence);
            int tries = 0;
            foreach (var (plan, _) in list)
            {
                if (tries++ >= p.StorytellerTries) break;
                if (PlayerSystem.Cost(w, plan) > ps.StorytellerInfluence + 1e-9) continue;
                if (PlayerSystem.Apply(w, plan, storyteller: true) != null) break;
            }
        }

        /// <summary>The plan the storyteller would try first at this spring's step (w.Season must be a spring), or null
        /// (Off, not due, nothing calls for it, nothing affordable). No state change.</summary>
        public static InterventionPlan Plan(World w) { return Plan(w, out _); }

        /// <summary>As Plan, with the storyteller's reason in plain words ("hunger looms in Velmor").</summary>
        public static InterventionPlan Plan(World w, out string reason)
        {
            reason = null;
            if (w.Player.Storyteller == StorytellerMode.Off || World.SeasonOfYear(w.Season) != 0 || w.Season < 0) return null;
            var list = Candidates(w, Refilled(w));
            if (list.Count == 0) return null;
            reason = list[0].reason;
            return list[0].plan;
        }

        /// <summary>Every plan the storyteller would try this spring, in order, each already fitted to a pool of the given
        /// size (no state change). Empty when not due.</summary>
        public static List<(InterventionPlan plan, string reason)> Candidates(World w, double pool)
        {
            var result = new List<(InterventionPlan, string)>();
            var mode = w.Player.Storyteller;
            if (mode == StorytellerMode.Off || !Due(w)) return result;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, StorytellerStreamTag));
            var u = new double[Draws];
            for (int i = 0; i < Draws; i++) u[i] = rng.NextDouble();
            var raw = new List<(InterventionPlan, string)>();
            switch (mode)
            {
                case StorytellerMode.Calm: Calm(w, raw); break;
                case StorytellerMode.Drama: Drama(w, u, raw); break;
                case StorytellerMode.Chaos: Chaos(w, u, raw); break;
            }
            foreach (var (plan, why) in raw)
                if (Fit(w, plan, pool)) result.Add((plan, why));
            return result;
        }

        /// <summary>Whether the storyteller may intervene this spring: a mode is set and its last intervention was at
        /// least StorytellerYears[mode] years ago.</summary>
        public static bool Due(World w)
        {
            var ps = w.Player;
            if (ps.Storyteller == StorytellerMode.Off) return false;
            int years = w.Params.StorytellerYears[(int)ps.Storyteller];
            for (int i = ps.Interventions.Count - 1; i >= 0; i--)
                if (ps.Interventions[i].ByStoryteller) return w.Season - ps.Interventions[i].Season >= 4 * years;
            return true;
        }

        /// <summary>The pool after this spring's refill.</summary>
        public static double Refilled(World w)
        {
            var ps = w.Player; var p = w.Params;
            if (ps.Storyteller == StorytellerMode.Off) return ps.StorytellerInfluence;
            return Math.Min(p.StorytellerMax, ps.StorytellerInfluence + p.StorytellerRate[(int)ps.Storyteller]);
        }

        // ---------- Calm ----------

        private static void Calm(World w, List<(InterventionPlan, string)> outList)
        {
            var p = w.Params;
            var sick = new List<Settlement>();
            var hungry = new List<Settlement>();
            var tired = new List<Settlement>();
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Population <= 0) continue;
                if (s.PlagueEase <= 0 && (s.PendingOutbreaks.Count > 0 || RecentPlague(w, s))) sick.Add(s);
                if (s.PlayerClimate <= 0 && (s.OpenFamine != null || s.FoodSatisfaction < p.StorytellerHunger || RecentFamine(w, s))) hungry.Add(s);
                if (s.SoilQuality < p.StorytellerSoil) tired.Add(s);
            }
            sick.Sort((a, b) => a.Population != b.Population ? b.Population.CompareTo(a.Population) : a.Id.CompareTo(b.Id));
            hungry.Sort((a, b) =>
            {
                int fa = a.OpenFamine != null ? 0 : 1, fb = b.OpenFamine != null ? 0 : 1;
                if (fa != fb) return fa.CompareTo(fb);
                if (a.FoodSatisfaction != b.FoodSatisfaction) return a.FoodSatisfaction.CompareTo(b.FoodSatisfaction);
                return a.Id.CompareTo(b.Id);
            });
            tired.Sort((a, b) => a.SoilQuality != b.SoilQuality ? a.SoilQuality.CompareTo(b.SoilQuality) : a.Id.CompareTo(b.Id));
            for (int i = 0; i < sick.Count && i < 2; i++)
                outList.Add((new InterventionPlan { Kind = LeverKind.EasePlague, Settlement = sick[i].Id, Strength = 0.6, Years = 1 }, "sickness in " + Story.Names.Settlement(w, sick[i].Id)));
            for (int i = 0; i < hungry.Count && i < 2; i++)
                outList.Add((new InterventionPlan { Kind = LeverKind.Bounty, Settlement = hungry[i].Id, Strength = 0.6, Years = 1 }, "hunger looms in " + Story.Names.Settlement(w, hungry[i].Id)));
            for (int i = 0; i < tired.Count && i < 1; i++)
                outList.Add((new InterventionPlan { Kind = LeverKind.EnrichSoil, Settlement = tired[i].Id, Strength = 0.6, Years = 1 }, "the fields of " + Story.Names.Settlement(w, tired[i].Id) + " are tired"));
        }

        /// <summary>M14: a famine at the town in the past year. Calm reads in spring, when the stores are fullest:
        /// satisfaction is then almost always 1 and no famine is open, so hunger is seen by last year's famine.</summary>
        private static bool RecentFamine(World w, Settlement s)
        {
            foreach (var e in s.Recent) if (e.Type == WorldEventType.Famine && w.Season - e.Season <= 4) return true;
            return false;
        }

        private static bool RecentPlague(World w, Settlement s)
        {
            int window = w.Params.StorytellerPlagueSeasons;
            foreach (var e in s.Recent) if (e.Type == WorldEventType.Plague && w.Season - e.Season <= window) return true;
            return false;
        }

        // ---------- Drama ----------

        private static void Drama(World w, double[] u, List<(InterventionPlan, string)> outList)
        {
            var rules = new List<(InterventionPlan, string)>[3];
            for (int i = 0; i < 3; i++) rules[i] = new List<(InterventionPlan, string)>();
            Whisper(w, rules[0]); Vision(w, rules[1]); Pride(w, rules[2]);
            int start = Math.Min(2, (int)(u[0] * 3));
            for (int k = 0; k < 3; k++) outList.AddRange(rules[(start + k) % 3]);
            Feud(w, outList); // M14: after the three, so it adds to them without reordering
        }

        private static void Whisper(World w, List<(InterventionPlan, string)> outList)
        {
            var p = w.Params;
            Character bestA = null, bestB = null; double best = 0;
            foreach (var a in w.Characters)
            {
                if (a.Status != CharacterStatus.Active) continue;
                foreach (var r in a.Relations)
                {
                    if (r.Opinion > -p.StorytellerRivalry || r.Other <= 0 || r.Other > w.Characters.Count) continue;
                    var b = w.CharacterById(r.Other);
                    if (b.Status != CharacterStatus.Active || HasGrudge(a, b.Id)) continue;
                    double score = -r.Opinion * (0.5 + a.Standing + b.Standing);
                    if (score > best) { best = score; bestA = a; bestB = b; }
                }
            }
            if (bestA == null) return;
            outList.Add((new InterventionPlan { Kind = LeverKind.Whisper, Character = bestA.Id, GrudgeKind = GrudgeTarget.Character, GrudgeTarget = bestB.Id, Strength = 0.5 },
                Story.Names.Character(w, bestA.Id) + " and " + Story.Names.Character(w, bestB.Id) + " are at odds"));
        }

        private static bool HasGrudge(Character a, int other)
        {
            foreach (var g in a.Grudges) if (g.Kind == GrudgeTarget.Character && g.Target == other) return true;
            return false;
        }

        private static void Vision(World w, List<(InterventionPlan, string)> outList)
        {
            var p = w.Params;
            Character best = null; double score = 0;
            foreach (var c in w.Characters)
            {
                if (c.Status != CharacterStatus.Active || c.Ambition != AmbitionKind.None || c.BaseAxes == null) continue;
                double amb = c.BaseAxes[DefaultDefs.Ambition];
                if (amb < p.StorytellerAmbitious || c.Standing < p.StorytellerStanding) continue;
                double sc = amb * c.Standing;
                if (sc > score) { score = sc; best = c; }
            }
            if (best == null) return;
            outList.Add((new InterventionPlan { Kind = LeverKind.Vision, Character = best.Id, Ambition = AmbitionFor(best.Role), Strength = 0.5 },
                Story.Names.Character(w, best.Id) + " hungers for more"));
        }

        /// <summary>The ambition a vision gives, fitting the notable's role.</summary>
        public static AmbitionKind AmbitionFor(CharacterRole role)
        {
            switch (role)
            {
                case CharacterRole.Ruler: case CharacterRole.General: return AmbitionKind.Glory;
                case CharacterRole.Priest: case CharacterRole.Prophet: return AmbitionKind.Faith;
                case CharacterRole.Merchant: case CharacterRole.Landowner: return AmbitionKind.Wealth;
                case CharacterRole.Governor: return AmbitionKind.Power;
                case CharacterRole.Scholar: return AmbitionKind.Glory;
                default: return AmbitionKind.Power;
            }
        }

        private static void Pride(World w, List<(InterventionPlan, string)> outList)
        {
            var p = w.Params;
            if (w.GlobalClimate <= -0.5) return;
            Polity best = null; double score = 0;
            foreach (var pol in w.Polities)
            {
                if (pol.Ended || pol.Legitimacy < p.StorytellerProud || pol.Members.Count < p.StorytellerProudMembers) continue;
                if (pol.Capital <= 0 || pol.Capital > w.Settlements.Count) continue;
                var cap = w.Settlements[pol.Capital - 1];
                if (!cap.Alive || cap.Population <= 0 || cap.PlayerClimate != 0) continue;
                double sc = pol.Legitimacy * pol.Members.Count;
                if (sc > score) { score = sc; best = pol; }
            }
            if (best == null) return;
            outList.Add((new InterventionPlan { Kind = LeverKind.Drought, Settlement = best.Capital, Strength = 0.5, Years = 2, Radius = 1 },
                Story.Names.Polity(w, best.Id) + " has grown proud"));
        }

        // ---------- Chaos ----------

        private static void Chaos(World w, double[] u, List<(InterventionPlan, string)> outList)
        {
            var p = w.Params;
            if (u[0] >= p.StorytellerChaosRate) return;
            var towns = new List<Settlement>();
            foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) towns.Add(s);
            var people = new List<Character>();
            foreach (var c in w.Characters) if (c.Status == CharacterStatus.Active) people.Add(c);
            if (towns.Count == 0) return;
            int n = LeverCount;
            for (int t = 0; t < p.StorytellerTries; t++)
            {
                int o = 1 + 7 * t;
                if (o + 6 >= Draws) break;
                var kind = (LeverKind)Math.Min(n - 1, (int)(u[o] * n));
                var d = PlayerSystem.Def(kind);
                var plan = new InterventionPlan
                {
                    Kind = kind,
                    Strength = p.StorytellerChaosMin + (p.StorytellerChaosMax - p.StorytellerChaosMin) * u[o + 1],
                    Years = d.MaxYears == 0 ? 1 : 1 + Math.Min(Math.Min(3, d.MaxYears) - 1, (int)(u[o + 2] * Math.Min(3, d.MaxYears))),
                    Radius = Math.Min(Math.Min(1, d.MaxRadius), (int)(u[o + 3] * (Math.Min(1, d.MaxRadius) + 1))),
                };
                string at = null;
                if (kind == LeverKind.Contingency) continue; // M14: standing orders are the player's alone
                if (kind == LeverKind.Mutiny)
                {
                    var gens = Generals(w);
                    if (gens.Count == 0) continue;
                    var g = gens[Math.Min(gens.Count - 1, (int)(u[o + 4] * gens.Count))];
                    plan.Character = g.Id; at = Story.Names.Character(w, g.Id);
                }
                else if (d.Target == LeverTarget.Polity)
                {
                    var realms = new List<Polity>();
                    foreach (var pol in w.Polities) if (!pol.Ended && pol.Members.Count > 0 && pol.Capital > 0 && w.Settlements[pol.Capital - 1].Alive) realms.Add(pol);
                    if (realms.Count == 0) continue;
                    var r = realms[Math.Min(realms.Count - 1, (int)(u[o + 4] * realms.Count))];
                    plan.Polity = r.Id; plan.Settlement = r.Capital; at = Story.Names.Polity(w, r.Id); // Settlement: where it is seen (the capital)
                    if (kind == LeverKind.Omen) plan.Sign = u[o + 5] < 0.5 ? -1 : 1;
                    if (kind == LeverKind.Provoke)
                    {
                        var nb = WarSystem.Neighbours(w, r);
                        if (nb.Count == 0) continue;
                        var other = nb[Math.Min(nb.Count - 1, (int)(u[o + 5] * nb.Count))];
                        plan.OtherPolity = other.Id; at += " and " + Story.Names.Polity(w, other.Id);
                    }
                }
                else if (d.Target == LeverTarget.House)
                {
                    var houses = new List<int>();
                    foreach (var c in people) { int h = c.HouseId >= 0 ? c.HouseId : c.Id; if (!houses.Contains(h)) houses.Add(h); }
                    if (houses.Count == 0) continue;
                    houses.Sort();
                    plan.House = houses[Math.Min(houses.Count - 1, (int)(u[o + 4] * houses.Count))];
                    var seat = FateLevers.Seat(w, plan.House);
                    if (seat == null) continue;
                    plan.Settlement = seat.Id; at = Story.Names.House(w, plan.House);
                }
                else if (d.Target == LeverTarget.Character)
                {
                    if (people.Count == 0) continue;
                    var c = people[Math.Min(people.Count - 1, (int)(u[o + 4] * people.Count))];
                    plan.Character = c.Id; at = Story.Names.Character(w, c.Id);
                    if (kind == LeverKind.Vision) plan.Ambition = (AmbitionKind)(1 + Math.Min(5, (int)(u[o + 5] * 6)));
                    if (kind == LeverKind.Whisper)
                    {
                        if (people.Count < 2) continue;
                        int j = Math.Min(people.Count - 2, (int)(u[o + 5] * (people.Count - 1)));
                        var other = people[j >= people.IndexOf(c) ? j + 1 : j];
                        plan.GrudgeKind = GrudgeTarget.Character; plan.GrudgeTarget = other.Id;
                    }
                }
                else
                {
                    var s = towns[Math.Min(towns.Count - 1, (int)(u[o + 4] * towns.Count))];
                    plan.Settlement = s.Id; at = Story.Names.Settlement(w, s.Id);
                    if (kind == LeverKind.Prophecy) plan.Condition = 1 + Math.Min(6, (int)(u[o + 5] * 7)); // M14: any FateCondition
                    if (d.Target == LeverTarget.Link)
                    {
                        var other = kind == LeverKind.OpenPass ? TwoAway(w, s, u[o + 5]) : Neighbour(w, s, u[o + 5]);
                        if (other == null) continue;
                        plan.Other = other.Id; at += " and " + Story.Names.Settlement(w, other.Id);
                    }
                }
                outList.Add((plan, "a whim of fate (" + d.Name + ", " + at + ")"));
            }
        }

        /// <summary>M14: generals leading an army in a war, by id.</summary>
        private static List<Character> Generals(World w)
        {
            var list = new List<Character>();
            foreach (var war in w.Wars)
            {
                if (war.Ended) continue;
                foreach (int id in new[] { war.AttackerGeneral, war.DefenderGeneral })
                    if (id > 0 && w.CharacterById(id).Status == CharacterStatus.Active && !list.Contains(w.CharacterById(id))) list.Add(w.CharacterById(id));
            }
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list;
        }

        // ---------- Drama, M14: old enemies ----------

        /// <summary>A border incident between neighbouring realms that already hate each other (enmity at least
        /// StorytellerFeud both ways' larger), at peace and under no truce; the most bitter pair first.</summary>
        private static void Feud(World w, List<(InterventionPlan, string)> outList)
        {
            Polity bestA = null, bestB = null; double best = 0;
            foreach (var a in w.Polities)
            {
                if (a.Ended || a.Members.Count == 0 || a.AtWar > 0) continue;
                foreach (var b in WarSystem.Neighbours(w, a))
                {
                    if (b.Id < a.Id || b.AtWar > 0 || WarSystem.Truce(w, a.Id, b.Id)) continue;
                    double e = Math.Max(WarSystem.Enmity(w, a.Id, b.Id), WarSystem.Enmity(w, b.Id, a.Id));
                    if (e >= StorytellerFeud && e > best) { best = e; bestA = a; bestB = b; }
                }
            }
            if (bestA == null) return;
            outList.Add((new InterventionPlan { Kind = LeverKind.Provoke, Polity = bestA.Id, OtherPolity = bestB.Id, Settlement = bestA.Capital, Strength = 0.5 },
                Story.Names.Polity(w, bestA.Id) + " and " + Story.Names.Polity(w, bestB.Id) + " are old enemies"));
        }

        /// <summary>Enmity at which Drama stirs old enemies (M14).</summary>
        public const double StorytellerFeud = 1.0;

        private static readonly int LeverCount = Enum.GetValues(typeof(LeverKind)).Length;

        private static Settlement Neighbour(World w, Settlement s, double u)
        {
            var list = new List<Settlement>();
            foreach (var (o, _) in Links.Neighbours(w, s)) list.Add(o);
            if (list.Count == 0) return null;
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list[Math.Min(list.Count - 1, (int)(u * list.Count))];
        }

        /// <summary>A living settlement two links away and not linked directly (where a new pass could open).</summary>
        private static Settlement TwoAway(World w, Settlement s, double u)
        {
            var near = new HashSet<int> { s.Id };
            var first = new List<Settlement>();
            foreach (var (o, _) in Links.Neighbours(w, s)) if (near.Add(o.Id)) first.Add(o);
            var list = new List<Settlement>();
            var seen = new HashSet<int>();
            foreach (var f in first)
                foreach (var (o, _) in Links.Neighbours(w, f))
                    if (!near.Contains(o.Id) && seen.Add(o.Id)) list.Add(o);
            if (list.Count == 0) return null;
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list[Math.Min(list.Count - 1, (int)(u * list.Count))];
        }

        // ---------- fitting to the pool ----------

        /// <summary>Cheapens a plan until it fits the pool: strength down (x 0.6, then 0.15), then one year, then no
        /// reach. False if even the cheapest form is too dear.</summary>
        private static bool Fit(World w, InterventionPlan plan, double pool)
        {
            if (PlayerSystem.Cost(w, plan) <= pool) return true;
            double s0 = plan.Strength;
            foreach (double s in new[] { s0 * 0.6, 0.15 })
            {
                plan.Strength = Math.Min(s0, s);
                if (PlayerSystem.Cost(w, plan) <= pool) return true;
            }
            plan.Years = 1;
            if (PlayerSystem.Cost(w, plan) <= pool) return true;
            plan.Radius = 0;
            return PlayerSystem.Cost(w, plan) <= pool;
        }
    }
}
