using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>A war between two polities (M10), fought in seasonal campaigns.</summary>
    public sealed class War
    {
        public int Id;
        public int Attacker, Defender;
        public int StartSeason;
        public ulong StartEvent, LastEvent;
        /// <summary>Why it began: "ambition", "hunger", "faith" or "revenge".</summary>
        public string Cause;
        /// <summary>The attacker's war score, -1..1: battles won push it up, lost ones down.</summary>
        public double Score;
        public int Battles, Conquests;
        public long AttackerDeaths, DefenderDeaths;
        /// <summary>Each side's general (character id), or -1.</summary>
        public int AttackerGeneral = -1, DefenderGeneral = -1;
        /// <summary>The settlement fought over last.</summary>
        public int Front;
        public bool Ended;
        public int EndSeason;
        /// <summary>"conquest", "tribute", "white peace", "exhaustion", "no front" or "a side fell".</summary>
        public string Outcome;
        public int Winner;
    }

    /// <summary>
    /// War and conquest (M10).
    /// Each spring (after polities): tribute is paid, enmity fades, and a polity not at war may declare war on a
    /// neighbouring polity (sharing a link), with chance WarRate x temperament x opportunity x (1 + scarcity + faith +
    /// enmity). Temperament: a chief's ambition and aggression (theocracies and councils are calmer); opportunity: the
    /// ratio of strengths; scarcity: low prosperity and famine memory; faith: different religions and rivalry on the
    /// border; enmity: past wars and lost settlements.
    /// Each season of war: both sides raise levies of farmers when weaker (costing harvests); the attacker campaigns
    /// against the richest defender settlement on the border; a battle is fought with chance BattleRate, won with
    /// probability Sa^k / (Sa^k + Sd^k), where strength counts soldiers and levies, technology, generals and the
    /// defender's walls. Battles kill soldiers and levies, move the war score and raise generals. With the score at
    /// ConquerScore, a won battle takes the settlement: it is sacked (loot, deaths, refugees) and changes hands, and its
    /// people remember the conquest. Taking the capital absorbs the losing polity. Peace comes by exhaustion, a decisive
    /// score (the loser pays tribute) or the war's age. Long wars weigh on grievance and legitimacy.
    /// </summary>
    public static partial class WarSystem
    {
        public const ulong WarStreamTag = 0x3A27, CampaignStreamTag = 0xBA77;

        public static War Of(World w, Polity pol) { return pol != null && pol.AtWar > 0 ? w.Wars[pol.AtWar - 1] : null; }

        private static long Key(int a, int b) { return (long)a * 1_000_000 + b; }

        public static double Enmity(World w, int from, int to) { return w.Enmity.TryGetValue(Key(from, to), out var v) ? v : 0; }

        private static void AddEnmity(World w, int from, int to, double v) { w.Enmity[Key(from, to)] = Enmity(w, from, to) + v; }

        internal static bool Truce(World w, int a, int b)
        {
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            return w.Truces.TryGetValue(Key(lo, hi), out var until) && w.Season < until;
        }

        /// <summary>A ruler's appetite for war: 1 is ordinary, less for a calm one or none (6.41).</summary>
        internal static double Temper(World w, Polity pol) { return Temperament(w, pol); }

        /// <summary>Two parts of a broken realm (6.41): each claims the whole, or they agree to part in peace.</summary>
        internal static void Quarrel(World w, Polity a, Polity b, double enmity) { AddEnmity(w, a.Id, b.Id, enmity); AddEnmity(w, b.Id, a.Id, enmity); }

        internal static void Agree(World w, Polity a, Polity b, int years) { w.Truces[Key(Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id))] = w.Season + 4 * years; }

        // ---------- yearly: tribute, enmity, declarations ----------

        public static void Step(World w)
        {
            var p = w.Params;
            if (w.Season < 0 || !p.WarEnabled) return;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, WarStreamTag));

            // Enmity fades.
            if (w.Enmity.Count > 0)
            {
                var keys = new List<long>(w.Enmity.Keys);
                keys.Sort();
                foreach (var k in keys) { double v = w.Enmity[k] * p.EnmityDecay; if (v < 0.01) w.Enmity.Remove(k); else w.Enmity[k] = v; }
            }

            foreach (var pol in w.Polities)
            {
                if (pol.Ended) continue;
                // Tribute.
                if (pol.TributeTo > 0 && w.Season < pol.TributeUntil)
                {
                    var to = w.Polities[pol.TributeTo - 1];
                    if (to.Ended) pol.TributeTo = 0;
                    else
                    {
                        double g = pol.Treasury * p.TributeShare, f = pol.Granary * p.TributeShare;
                        foreach (var id in pol.Members) { var s = w.Settlements[id - 1]; double x = s.Goods * p.TributeGoods; s.Goods -= x; g += x; }
                        pol.Treasury -= pol.Treasury * p.TributeShare; pol.Granary -= pol.Granary * p.TributeShare;
                        to.Treasury += g; to.Granary += f;
                        pol.TributePaidYear = g + f;
                        pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.TributeLegitimacy);
                    }
                }
                else { pol.TributeTo = 0; pol.TributePaidYear = 0; }
                // Weariness: each year at war costs legitimacy.
                var war = Of(w, pol);
                if (war != null) pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.WarLegitimacy * (1 + (w.Season - war.StartSeason) / 4.0 / p.WarWearyYears));
            }

            // Declarations (fixed draws: two per polity).
            int nP = w.Polities.Count;
            var strength = new double[nP + 1];
            for (int i = 0; i < nP; i++) if (!w.Polities[i].Ended) strength[i + 1] = Strength(w, w.Polities[i]);
            for (int i = 0; i < nP; i++)
            {
                var a = w.Polities[i];
                double u = rng.NextDouble(), uPick = rng.NextDouble();
                if (a.Ended || a.AtWar > 0 || a.Members.Count == 0) continue;
                var cands = new List<(Polity b, double rate, string cause)>();
                double total = 0;
                foreach (var b in Neighbours(w, a))
                {
                    if (b.AtWar > 0 || Truce(w, a.Id, b.Id)) continue;
                    double sa = strength[a.Id], sb = strength[b.Id];
                    if (sa <= 0) continue;
                    double opp = Math.Pow(2 * sa / (sa + sb + 1e-9), p.WarOpportunity);
                    double scarcity = Scarcity(w, a), faith = FaithFeud(w, a, b), enmity = Math.Min(p.EnmityCap, Enmity(w, a.Id, b.Id));
                    double trade = TradeSystem.TradeLure(w, a, b); // M11: markets and deposits it lacks, an embargo against it
                    double rate = p.WarRate * Temperament(w, a) * opp * (1 + p.WarScarcity * scarcity + p.WarFaith * faith + p.WarEnmity * enmity + p.WarTrade * trade)
                        * TradeSystem.PeaceFactor(w, a, b) // M11: pacts and merchants hold back
                        * (1 + p.WarUrgeWeight * (a.WarUrge.TryGetValue(b.Id, out var urge) ? urge : 0)); // M12: notables urging war
                    string cause = "ambition";
                    double best = 0.3; // a cause is named when its term passes this
                    if (p.WarScarcity * scarcity > best) { best = p.WarScarcity * scarcity; cause = "hunger"; }
                    if (p.WarFaith * faith > best) { best = p.WarFaith * faith; cause = "faith"; }
                    if (p.WarEnmity * enmity > best) { best = p.WarEnmity * enmity; cause = "revenge"; }
                    if (p.WarTrade * trade > best) { cause = "trade"; }
                    if (cause == "revenge" && w.Realism && PolitySystem.Claim(w, a, b) != 0) cause = "claim"; // 6.41: the parts of a broken realm
                    cands.Add((b, rate, cause)); total += rate;
                }
                if (cands.Count == 0 || u >= Math.Min(1, total)) continue;
                double pick = uPick * total, acc = 0;
                var c = cands[cands.Count - 1];
                foreach (var x in cands) { acc += x.rate; if (pick < acc) { c = x; break; } }
                var weighed = Weigh(w, a, c.b, strength[a.Id], strength[c.b.Id]);
                Declare(w, a, c.b, c.cause);
                MindSystem.EventById(w, w.Wars[a.AtWar - 1].StartEvent).Weighed = weighed;
            }
        }

        private static void Declare(World w, Polity a, Polity b, string cause)
        {
            var war = new War { Id = w.Wars.Count + 1, Attacker = a.Id, Defender = b.Id, StartSeason = w.Season, Cause = cause };
            w.Wars.Add(war);
            a.AtWar = war.Id; b.AtWar = war.Id;
            var cap = w.Settlements[a.Capital - 1];
            var ev = w.NewEvent(WorldEventType.WarDeclared, cap, 0);
            ev.Polity = a.Id; ev.War = war.Id; ev.OtherParty = b.Capital; ev.Detail = cause;
            if (a.Ruler > 0) ev.CharacterId = a.Ruler;
            ulong why = 0;
            if (cause == "hunger") why = LatestOf(w, a, WorldEventType.Famine);
            else if (cause == "faith") { why = LatestOf(w, a, WorldEventType.Rivalry); if (why == 0) why = LatestOf(w, b, WorldEventType.Rivalry); }
            else if (cause == "claim") why = PolitySystem.Claim(w, a, b);
            else if (cause == "revenge") why = LastWarBetween(w, a.Id, b.Id);
            else if (cause == "trade") why = TradeSystem.TradeWarCause(w, a, b);
            if (why != 0) ev.Causes.Add(why);
            ulong incident = Player.RealmLevers.Incident(w, a.Id, b.Id); // M14: a border incident between them (Provoke) is cited
            if (incident != 0 && incident != why) ev.Causes.Add(incident);
            war.StartEvent = ev.Id; war.LastEvent = ev.Id;
        }

        // ---------- seasonal campaigns ----------

        public static void Campaign(World w)
        {
            var p = w.Params;
            if (w.Season < 0 || !p.WarEnabled) return;
            foreach (var s in w.Settlements) { s.Levy = 0; s.WarBurden = 0; }
            if (w.Wars.Count == 0) return;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, CampaignStreamTag));
            foreach (var war in w.Wars)
            {
                if (war.Ended) continue;
                // Fixed draws per war and season.
                double uBattle = rng.NextDouble(), uWin = rng.NextDouble(), uPeace = rng.NextDouble(), uGenDeath = rng.NextDouble();
                var a = w.Polities[war.Attacker - 1]; var d = w.Polities[war.Defender - 1];
                if (a.Ended || d.Ended) { End(w, war, a.Ended ? d : a, "a side fell", 0); continue; }
                double years = (w.Season - war.StartSeason) / 4.0;

                // Weariness on both sides' members.
                double burden = p.WarGrievance * (1 + years / p.WarWearyYears);
                foreach (var id in a.Members) w.Settlements[id - 1].WarBurden = burden;
                foreach (var id in d.Members) w.Settlements[id - 1].WarBurden = burden;

                // Peace (checked each spring).
                if (World.SeasonOfYear(w.Season) == 0 && years >= 1)
                {
                    if (Math.Abs(war.Score) >= p.PeaceScore) { End(w, war, war.Score > 0 ? a : d, "tribute", 0); continue; }
                    if (years >= p.WarMaxYears) { End(w, war, Math.Abs(war.Score) >= p.TributeScore ? (war.Score > 0 ? a : d) : null, "exhaustion", 0); continue; }
                    double weary = p.PeaceRate * years / p.WarWearyYears * (1 + (1 - a.Legitimacy) + (1 - d.Legitimacy));
                    if (uPeace < weary) { End(w, war, Math.Abs(war.Score) >= p.TributeScore ? (war.Score > 0 ? a : d) : null, Math.Abs(war.Score) >= p.TributeScore ? "tribute" : "white peace", 0); continue; }
                }

                // Levies: the weaker side calls up farmers.
                double sa = Strength(w, a), sd = Strength(w, d);
                if (sa < sd) foreach (var id in a.Members) w.Settlements[id - 1].Levy = p.LevyShare;
                if (sd < sa) foreach (var id in d.Members) w.Settlements[id - 1].Levy = p.LevyShare;

                // The front: the richest defender settlement linked to an attacker settlement.
                Settlement front = null, via = null; double bestValue = -1;
                foreach (var id in d.Members)
                {
                    var s = w.Settlements[id - 1];
                    foreach (var (o, _) in Links.Neighbours(w, s))
                    {
                        if (o.PolityId != a.Id || !o.Alive) continue;
                        double value = (s.FoodStores + s.Goods + 1) / (1 + Men(w, s));
                        if (value > bestValue || (value == bestValue && via != null && Men(w, o) > Men(w, via))) { bestValue = value; front = s; via = o; }
                    }
                }
                if (front == null) { End(w, war, null, "no front", 0); continue; }
                war.Front = front.Id;
                if (uBattle >= p.BattleRate) continue;
                Battle(w, war, a, d, front, via, uWin, uGenDeath, rng);
            }
        }

        private static void Battle(World w, War war, Polity a, Polity d, Settlement front, Settlement via, double uWin, double uGenDeath, Pcg32 rng)
        {
            var p = w.Params;
            EnsureGeneral(w, war, a, via, true, rng);
            EnsureGeneral(w, war, d, front, false, rng);
            double strA = Strength(w, a), local = SettlementStrength(w, front), strD = Strength(w, d);
            double sa = p.CommitShare * strA * GeneralFactor(w, war.AttackerGeneral);
            double walls = TechSystem.Knows(front, Techs.Palisades) ? p.WallsBonus : 0;
            double sd = (local + p.DefendShare * Math.Max(0, strD - local)) * GeneralFactor(w, war.DefenderGeneral) * (1 + walls);
            double ka = Math.Pow(Math.Max(1e-9, sa), p.BattlePower), kd = Math.Pow(Math.Max(1e-9, sd), p.BattlePower);
            double pA = ka / (ka + kd);
            bool attackerWins = uWin < pA;
            double pWinner = attackerWins ? pA : 1 - pA;
            war.Score = Math.Max(-1, Math.Min(1, war.Score + (attackerWins ? 1 : -1) * p.BattleScore * (1.5 - pWinner)));
            war.Battles++;

            // Casualties: the loser's army suffers most. Men committed (not strength) die.
            double menA = p.CommitShare * MenOf(w, a), menD = Men(w, front) + p.DefendShare * Math.Max(0, MenOf(w, d) - Men(w, front));
            long deadA = Simulator.StochasticRound(menA * (attackerWins ? p.WinnerLoss : p.LoserLoss), rng);
            long deadD = Simulator.StochasticRound(menD * (attackerWins ? p.LoserLoss : p.WinnerLoss), rng);
            long killedA = 0, killedD = 0;
            foreach (var id in a.Members) { var s = w.Settlements[id - 1]; double share = MenOf(w, a) > 0 ? Men(w, s) / MenOf(w, a) : 0; killedA += Casualties(w, s, Simulator.StochasticRound(deadA * share, rng), rng); }
            killedD += Casualties(w, front, Simulator.StochasticRound(deadD * (menD > 0 ? Men(w, front) / menD : 1), rng), rng);
            long rest = deadD - killedD;
            if (rest > 0) foreach (var id in d.Members) { if (id == front.Id) continue; var s = w.Settlements[id - 1]; double share = MenOf(w, d) - Men(w, front) > 0 ? Men(w, s) / (MenOf(w, d) - Men(w, front)) : 0; killedD += Casualties(w, s, Simulator.StochasticRound(rest * share, rng), rng); }
            war.AttackerDeaths += killedA; war.DefenderDeaths += killedD;

            var ev = w.NewEvent(WorldEventType.Battle, front, pA);
            ev.War = war.Id; ev.Polity = attackerWins ? a.Id : d.Id; ev.OtherParty = via.Id; ev.Deaths = killedA + killedD;
            ev.Detail = attackerWins ? "the attackers won" : "the defenders held";
            int winGen = attackerWins ? war.AttackerGeneral : war.DefenderGeneral, loseGen = attackerWins ? war.DefenderGeneral : war.AttackerGeneral;
            if (winGen > 0) ev.CharacterId = winGen;
            ev.Causes.Add(war.LastEvent);
            war.LastEvent = ev.Id;
            Simulator.Remember(front, ev, p);

            // Standing: the winning side's general and ruler gain; the loser's lose (a general may fall).
            var winner = attackerWins ? a : d; var loser = attackerWins ? d : a;
            winner.Legitimacy = Math.Min(1, winner.Legitimacy + p.BattleLegitimacy);
            loser.Legitimacy = Math.Max(0, loser.Legitimacy - p.BattleLegitimacy);
            if (winGen > 0) { var g = w.CharacterById(winGen); g.Standing += p.GeneralWinStanding * (1 - g.Standing); g.PeakStanding = Math.Max(g.PeakStanding, g.Standing); g.QuietSeasons = 0; }
            if (loseGen > 0)
            {
                var g = w.CharacterById(loseGen);
                g.Standing *= 1 - p.GeneralLossStanding;
                if (uGenDeath < p.GeneralDeath && g.Alive)
                {
                    var at = w.Settlements[g.Settlement - 1];
                    Simulator.Kill(w, at, g, ev, "fell in battle aged " + g.AgeYears);
                    if (attackerWins) war.DefenderGeneral = -1; else war.AttackerGeneral = -1;
                }
            }

            // Conquest.
            if (attackerWins && war.Score >= p.ConquerScore) Conquer(w, war, a, d, front, via, ev, rng);
        }

        private static void Conquer(World w, War war, Polity a, Polity d, Settlement s, Settlement via, WorldEvent battle, Pcg32 rng)
        {
            var p = w.Params;
            bool capital = s.Id == d.Capital;
            var ev = w.NewEvent(WorldEventType.Conquest, s, 0);
            ev.War = war.Id; ev.Polity = a.Id; ev.OtherParty = d.Id; ev.Causes.Add(battle.Id);
            if (war.AttackerGeneral > 0) ev.CharacterId = war.AttackerGeneral;
            // Sack: loot, deaths, refugees.
            var winCap = w.Settlements[a.Capital - 1];
            double food = s.FoodStores * p.SackLoot, goods = s.Goods * p.SackLoot;
            s.FoodStores -= food; s.Goods -= goods; winCap.FoodStores += food; winCap.Goods += goods;
            long dead = 0;
            for (int b = 0; b < s.BandCount; b++)
                foreach (var c in s.Bands[b])
                {
                    long k = Simulator.StochasticRound(c.Count * p.SackDeaths, rng);
                    if (k <= 0 || c.Count <= k) continue;
                    c.TakeInto(k, rng, null); dead += k;
                }
            ev.Deaths = dead;
            long fled = 0;
            Settlement refuge = null; long bestPop = -1;
            foreach (var (o, _) in Links.Neighbours(w, s)) if (o.Alive && o.PolityId == d.Id && o.Id != s.Id && o.Population > bestPop) { refuge = o; bestPop = o.Population; }
            if (refuge != null && !capital) { fled = Links.MovePeople(w, s, refuge, p.RefugeeShare, new double[w.Defs.Axes.Length], rng); s.MigrantsOut += fled; refuge.MigrantsIn += fled; }
            // The conquered remember it and are angry.
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b]) c.Grievance = Math.Min(1, c.Grievance + p.ConquestGrievance * (1 - c.Grievance));
            s.History.Record(new CohortEvent { Id = ev.Id, Type = DefaultDefs.Conquest, Season = w.Season, Severity = p.ConquestSeverity, OtherParty = a.Id });
            Simulator.Remember(s, ev, p);
            ev.Detail = "sacked: " + (long)Math.Round(food) + " food and " + (long)Math.Round(goods) + " goods taken" + (fled > 0 ? ", " + fled + " fled" : "");
            // The settlement changes hands.
            PolitySystem.Transfer(w, d, a, s);
            war.Conquests++;
            war.Score -= p.ConquerScore * p.ConsolidateShare;
            war.LastEvent = ev.Id;
            AddEnmity(w, d.Id, a.Id, p.ConquestEnmity);
            if (!capital) return;

            // Taking the capital ends the polity: members join the winner or go their own way.
            if (d.Ruler > 0)
            {
                var r = w.CharacterById(d.Ruler);
                if (r.Alive && r.Role == CharacterRole.Ruler) Simulator.Kill(w, w.Settlements[r.Settlement - 1], r, ev, "killed when the capital fell, aged " + r.AgeYears);
            }
            var members = new List<int>(d.Members);
            foreach (var id in members)
            {
                var m = w.Settlements[id - 1];
                double u = rng.NextDouble();
                if (u < p.AbsorbShare) PolitySystem.Transfer(w, d, a, m);
                else PolitySystem.Release(w, d, m);
            }
            var end = w.NewEvent(WorldEventType.PolityEnded, s, 0);
            end.Polity = d.Id; end.War = war.Id; end.Detail = "conquered"; end.Causes.Add(ev.Id);
            d.Ended = true; d.EndSeason = w.Season; d.AtWar = 0;
            End(w, war, a, "conquest", ev.Id);
        }

        private static void End(World w, War war, Polity winner, string outcome, ulong cause)
        {
            var p = w.Params;
            war.Ended = true; war.EndSeason = w.Season; war.Outcome = outcome; war.Winner = winner != null ? winner.Id : 0;
            var a = w.Polities[war.Attacker - 1]; var d = w.Polities[war.Defender - 1];
            if (a.AtWar == war.Id) a.AtWar = 0;
            if (d.AtWar == war.Id) d.AtWar = 0;
            int lo = Math.Min(a.Id, d.Id), hi = Math.Max(a.Id, d.Id);
            w.Truces[Key(lo, hi)] = w.Season + 4 * p.TruceYears;
            var loser = winner == null ? null : winner.Id == a.Id ? d : a;
            if (loser != null && !loser.Ended && outcome != "conquest")
            {
                if (outcome == "tribute" || outcome == "exhaustion") { loser.TributeTo = winner.Id; loser.TributeUntil = w.Season + 4 * p.TributeYears; }
                AddEnmity(w, loser.Id, winner.Id, p.DefeatEnmity);
            }
            var settlement = w.Settlements[(winner ?? a).Capital - 1];
            var ev = w.NewEvent(WorldEventType.Peace, settlement, 0);
            ev.War = war.Id; ev.Polity = winner != null ? winner.Id : 0; ev.OtherParty = loser != null ? loser.Id : 0;
            ev.Detail = outcome == "tribute" || (outcome == "exhaustion" && loser != null) ? outcome + " for " + p.TributeYears + " years" : outcome;
            ev.Causes.Add(cause != 0 ? cause : war.LastEvent);
            war.LastEvent = ev.Id;
            // Generals go home; their standing fades without war.
        }

        // ---------- generals ----------

        private static void EnsureGeneral(World w, War war, Polity pol, Settlement at, bool attacker, Pcg32 rng)
        {
            var p = w.Params;
            int id = attacker ? war.AttackerGeneral : war.DefenderGeneral;
            if (id > 0 && w.CharacterById(id).Status == CharacterStatus.Active) return;
            if (!NotableBudget.Allow(w, at, CharacterRole.General)) return;
            Cohort from = null;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in at.Bands[b]) if (c.Key.Occupation == Economy.Soldier && c.Count > 1 && (from == null || c.Count > from.Count)) from = c;
            if (from == null) return;
            from = Offices.Pick(w, at, CharacterRole.General, from, c => c.Key.Occupation == Economy.Soldier ? c.Count : 0, out int minAge, out int maxAge);
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = war.LastEvent, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.General(w.Defs), MinAge = minAge, MaxAge = maxAge,
            };
            var ch = w.Promoter.Promote(from, req);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = CharacterRole.General; ch.Settlement = at.Id; ch.RoseSeason = w.Season;
            ch.Standing = ch.PeakStanding = p.GeneralInitialStanding;
            w.Characters.Add(ch); at.Notables.Add(ch); w.LivingNotables++; NotableBudget.Admitted(w, ch);
            Families.Household(w, ch);
            if (attacker) war.AttackerGeneral = ch.Id; else war.DefenderGeneral = ch.Id;
            var ev = w.NewEvent(WorldEventType.General, at, 0);
            ev.CharacterId = ch.Id; ev.War = war.Id; ev.Polity = pol.Id; ev.Causes.Add(war.LastEvent);
            ev.Detail = attacker ? "leads the attack" : "leads the defense";
            ch.Biography.Add("Season " + w.Season + ": took command of the army of settlement " + at.Id + " in war " + war.Id + " (event " + ev.Id + ").");
        }

        private static double GeneralFactor(World w, int id)
        {
            if (id <= 0) return 1;
            var g = w.CharacterById(id);
            if (g.Status != CharacterStatus.Active) return 1;
            return 1 + w.Params.GeneralBonus * (g.Standing + g.SkillLevels[DefaultDefs.Combat] / w.Defs.SkillMax);
        }

        // ---------- strength and casualties ----------

        /// <summary>Fighting men in a settlement: adult soldiers, plus levied farmers when a levy is raised.</summary>
        public static double Men(World w, Settlement s)
        {
            var p = w.Params;
            double men = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
            {
                men += s.CountInOccupation(b, Economy.Soldier);
                if (s.Levy > 0) men += s.Levy * s.CountInOccupation(b, Economy.Farmer);
            }
            return men;
        }

        private static double MenOf(World w, Polity pol)
        {
            double n = 0;
            foreach (var id in pol.Members) n += Men(w, w.Settlements[id - 1]);
            return n;
        }

        /// <summary>A settlement's fighting strength: soldiers (levies at LevyStrength) x technology.</summary>
        public static double SettlementStrength(World w, Settlement s)
        {
            var p = w.Params;
            double soldiers = 0, levies = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
            {
                soldiers += s.CountInOccupation(b, Economy.Soldier);
                if (s.Levy > 0) levies += s.Levy * s.CountInOccupation(b, Economy.Farmer);
            }
            return (soldiers + p.LevyStrength * levies) * (1 + p.WarTech * s.TechDefense);
        }

        public static double Strength(World w, Polity pol)
        {
            double n = 0;
            foreach (var id in pol.Members) n += SettlementStrength(w, w.Settlements[id - 1]);
            return n;
        }

        /// <summary>Kills up to n adults, soldiers first, then farmers (levies). Returns the number killed.</summary>
        private static long Casualties(World w, Settlement s, long n, Pcg32 rng)
        {
            var p = w.Params;
            long done = 0;
            foreach (int occ in new[] { Economy.Soldier, Economy.Farmer })
            {
                if (done >= n) break;
                long total = 0;
                for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++) total += s.CountInOccupation(b, occ);
                if (total <= 0) continue;
                long want = Math.Min(n - done, occ == Economy.Farmer ? (long)(s.Levy * total) : total);
                if (want <= 0) continue;
                for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                    foreach (var c in s.Bands[b])
                    {
                        if (c.Key.Occupation != occ || c.Count <= 1) continue;
                        long k = Math.Min(c.Count - 1, Simulator.StochasticRound(want * (double)c.Count / total, rng));
                        if (k <= 0) continue;
                        c.TakeInto(k, rng, null); done += k;
                    }
            }
            return done;
        }

        // ---------- declaration terms ----------

        internal static List<Polity> Neighbours(World w, Polity a)
        {
            var seen = new HashSet<int>();
            var list = new List<Polity>();
            foreach (var id in a.Members)
                foreach (var (o, _) in Links.Neighbours(w, w.Settlements[id - 1]))
                    if (o.Alive && o.PolityId > 0 && o.PolityId != a.Id && seen.Add(o.PolityId)) list.Add(w.Polities[o.PolityId - 1]);
            list.Sort((x, y) => x.Id.CompareTo(y.Id));
            return list;
        }

        private static double Temperament(World w, Polity a)
        {
            var p = w.Params;
            double calm = a.Government == Government.Council ? p.WarCouncil : a.Government == Government.Theocracy ? p.WarTheocracy : 1;
            if (a.Ruler <= 0) return calm * 0.5;
            var r = w.CharacterById(a.Ruler);
            if (!r.Alive) return calm * 0.5;
            var ax = r.EffectiveAxes(w.Defs);
            return calm * Math.Exp(p.WarAmbition * Math.Max(-3, Math.Min(3, (ax[DefaultDefs.Ambition] + ax[DefaultDefs.Aggression]) / 2)));
        }

        private static double Scarcity(World w, Polity a)
        {
            var p = w.Params;
            double pros = 0, famine = 0; long pop = 0;
            foreach (var id in a.Members) { var s = w.Settlements[id - 1]; long n = s.Population; pros += s.Prosperity * n; famine += Math.Min(1, s.FamineMemory) * n; pop += n; }
            if (pop <= 0) return 0;
            pros /= pop; famine /= pop;
            return Math.Max(0, Math.Min(1, (p.WarProsperity - pros) / 0.3)) + famine;
        }

        internal static double FaithFeud(World w, Polity a, Polity b)
        {
            int fa = PolitySystem.FaithOf(w, a), fb = PolitySystem.FaithOf(w, b);
            double feud = fa != 0 && fb != 0 && fa != fb && w.IdeaById(fa).Temples > 0 && w.IdeaById(fb).Temples > 0 ? 1 : 0;
            double rivalry = 0; int n = 0;
            foreach (var id in a.Members) { rivalry += w.Settlements[id - 1].Rivalry; n++; }
            return feud + (n > 0 ? rivalry / n : 0);
        }

        internal static ulong LatestOf(World w, Polity pol, WorldEventType type)
        {
            WorldEvent best = null;
            foreach (var id in pol.Members)
                foreach (var e in w.Settlements[id - 1].Recent)
                    if (e.Type == type && (best == null || e.Id > best.Id)) best = e;
            return best != null ? best.Id : 0;
        }

        internal static ulong LastWarBetween(World w, int x, int y)
        {
            for (int i = w.Wars.Count - 1; i >= 0; i--)
            {
                var war = w.Wars[i];
                if (war.Ended && ((war.Attacker == x && war.Defender == y) || (war.Attacker == y && war.Defender == x))) return war.LastEvent;
            }
            return 0;
        }
    }
}
