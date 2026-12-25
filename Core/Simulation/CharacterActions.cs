using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// What notables' decisions do (M12, DESIGN 6.23). MindSystem picks a character and scores every action by
    /// personality, ambition, needs and mood times Evaluate's situational value; the best one above the bar is
    /// applied. Effects mostly press on the other systems through pressure fields (Polity.CoupPlot, WarUrge, LawUrge,
    /// Support; Settlement.Agitation, PreachIdea and PreachStrength, Zeal), which Decay fades each spring; some act
    /// directly (an assassination, a raid, alms, an endowment, settlers, a defection, a marriage, a follower).
    /// Evaluate is cheap, draws nothing and changes nothing; it returns 0 for what the character cannot do, else about
    /// 0.15..1 (how good the chance is), so the personality fit decides between feasible actions. Apply draws a fixed
    /// five numbers (three uniforms and a seed for a private stream used where the number of draws varies: founding a
    /// town or an idea, casualties), writes the Decision event (Action, Reason, the target in Polity, OtherParty or
    /// OtherCharacter, a short Detail) and does what the action does. Effect sizes are in SimParams.Actions.cs; the
    /// situational values (st = standing, L = legitimacy) are:
    ///   PlotCoup (0.3 + 0.7 (PlotLegitimacyMax - L) / max)(0.4 + 0.6 st), priests x PlotPriest;
    ///   SeekPower 0.4 + 0.6 st where the council's lead is within reach, else 0.1 + 0.25 (1 - st);
    ///   PushLaw (0.25 + 0.5 urgency)(0.4 + 0.6 st), only within two years of the next allowed law change;
    ///   RallyUnrest min(1, grievance / RiotThreshold)(0.3 + 0.7 st), non-rebels x RallyOtherRole;
    ///   BackRuler 0.25 + 0.35 (1 - L) + 0.2 max(0, opinion of the ruler);
    ///   Marry 0.25 + 0.4 st(match) + 0.2 max(0, opinion); Recruit 0.25 + 0.5 (st - st(follower)) + 0.1 st;
    ///   Invest 0.2 + 0.3 merchant drive (+0.1 merchants); LeadSettlers (0.25 + 0.4 crowding)(0.5 + 0.5 st);
    ///   FundTemple 0.3 + 0.4 (1 - authority); Hoard 0.15 + 0.35 (1 - wealth need met); GiveAlms 0.15 + 0.45
    ///   min(1, max(hunger, grievance) / 0.4);
    ///   Preach 0.1 + 0.3 (1 - share where preached), clergy x PreachClergy; FoundFaith FoundFaithValue (0.5 + st),
    ///   visionaries x 2; Persecute 0.15 + 0.35 min(1, 2 x other believers' share); Convert 0.2 + 0.6 (majority share
    ///   above ConvertShare, rescaled) (+0.1 without a belief);
    ///   UrgeWar 0.2 + 0.6 cause (grudge, enmity / EnmityCap, revenge 0.8, glory UrgeGlory); LeadRaid 0.15 + 0.35
    ///   min(1, the target's lure / twice the home's) + 0.3 grudge + 0.2 against a war enemy; Assassinate 0.15 + 0.5
    ///   hate; Defect (DefectBase + 0.4 (1 - L) + 0.2 at war)(1.5 - mean of safety and belonging met), generals and
    ///   merchants x DefectRole.
    /// </summary>
    public static class ActionSystem
    {
        public const ulong ActionStreamTag = 0xAC70;

        // ================= evaluation =================

        /// <summary>How good this action is for this character now (0 = impossible .. 1 = a fine chance), and its
        /// target (a polity, character or settlement id, by action; 0 = none). Must not change state or draw RNG.</summary>
        public static double Evaluate(World w, Character ch, ActionKind kind, out int target)
        {
            target = 0;
            if (ch == null || ch.Status != CharacterStatus.Active || ch.Settlement <= 0 || (w.Params.ActionsOff & (1 << (int)kind)) != 0) return 0;
            var s = w.Settlements[ch.Settlement - 1];
            if (!s.Alive || s.Population <= 0) return 0;
            double v;
            switch (kind)
            {
                case ActionKind.PlotCoup: v = EvalPlot(w, ch, s, out target); break;
                case ActionKind.SeekPower: v = EvalSeek(w, ch, s, out target); break;
                case ActionKind.PushLaw: v = EvalLaw(w, ch, s, out target); break;
                case ActionKind.RallyUnrest: v = EvalRally(w, ch, s, out target); break;
                case ActionKind.BackRuler: v = EvalBack(w, ch, s, out target); break;
                case ActionKind.Marry: v = EvalMarry(w, ch, s, out target); break;
                case ActionKind.Recruit: v = EvalRecruit(w, ch, s, out target); break;
                case ActionKind.Invest: v = EvalInvest(w, ch, s); break;
                case ActionKind.LeadSettlers: v = EvalSettlers(w, ch, s, out target); break;
                case ActionKind.FundTemple: v = EvalFund(w, ch, s); break;
                case ActionKind.Hoard: v = EvalHoard(w, ch, s); break;
                case ActionKind.GiveAlms: v = EvalAlms(w, ch, s); break;
                case ActionKind.Preach: v = EvalPreach(w, ch, s, out target); break;
                case ActionKind.FoundFaith: v = EvalFoundFaith(w, ch, s); break;
                case ActionKind.Persecute: v = EvalPersecute(w, ch, s); break;
                case ActionKind.Convert: v = EvalConvert(w, ch, s); break;
                case ActionKind.UrgeWar: v = EvalUrge(w, ch, s, out target); break;
                case ActionKind.LeadRaid: v = EvalRaid(w, ch, s, out target); break;
                case ActionKind.Assassinate: v = EvalAssassinate(w, ch, s, out target); break;
                case ActionKind.Defect: v = EvalDefect(w, ch, s, out target); break;
                default: v = 0; break;
            }
            if (v <= 0) { target = 0; return 0; }
            return Math.Min(1, v);
        }

        // ---- political ----

        private static double EvalPlot(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null || pol.Government == Government.Council || pol.Capital != s.Id || pol.Ruler == ch.Id) return 0;
            if (pol.Legitimacy >= p.PlotLegitimacyMax) return 0;
            double v = (0.3 + 0.7 * (p.PlotLegitimacyMax - pol.Legitimacy) / p.PlotLegitimacyMax) * (0.4 + 0.6 * ch.Standing);
            if (ch.Role == CharacterRole.Priest) v *= p.PlotPriest;
            target = pol.Id;
            return v;
        }

        private static double EvalSeek(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (ch.Role == CharacterRole.Priest) return 0; // a high priest's standing is the temple's
            var pol = PolitySystem.Of(w, s);
            if (pol != null && pol.Ruler == ch.Id && pol.Government != Government.Council) return 0; // already rules
            if (pol != null) target = pol.Id;
            if (CanLeadCouncil(w, ch, s, pol)) return 0.4 + 0.6 * ch.Standing;
            return 0.1 + 0.25 * (1 - ch.Standing);
        }

        private static bool CanLeadCouncil(World w, Character ch, Settlement s, Polity pol)
        {
            if (pol == null || pol.Government != Government.Council || pol.Capital != s.Id || pol.Ruler == ch.Id) return false;
            if (ch.Standing < w.Params.SeekLead) return false;
            if (pol.Ruler > 0) { var r = w.CharacterById(pol.Ruler); if (r.Alive && r.Standing >= ch.Standing) return false; }
            return true;
        }

        /// <summary>The law this character's town needs (null if none), whether to adopt or repeal it, and how urgently.</summary>
        private static string LawFor(World w, Character ch, Settlement s, Polity pol, out bool adopt, out double urgency)
        {
            var p = w.Params;
            adopt = true; urgency = 0; string law = null;
            if (!pol.StateGranary && s.FamineMemory > p.LawNeedMemory) { law = "the state granary"; urgency = Math.Min(1, s.FamineMemory); }
            if (!pol.Conscription && s.RaidMemory > p.LawNeedMemory && Math.Min(1, s.RaidMemory) > urgency) { law = "conscription"; urgency = Math.Min(1, s.RaidMemory); }
            if (law == null && pol.Conscription && s.RaidMemory < p.ConscriptionRepeal && ch.Role != CharacterRole.General) { law = "conscription"; adopt = false; urgency = 0.5; }
            if (law == null && p.TradeEnabled)
            {
                if (ch.Role == CharacterRole.Merchant && pol.Tolls) { law = "tolls"; adopt = false; urgency = 0.6; }
                else if (pol.Ruler == ch.Id && !pol.Tolls && (s.Market || TradeSystem.MerchantOf(w, s) != null)) { law = "tolls"; adopt = true; urgency = 0.5; }
            }
            return law;
        }

        private static double EvalLaw(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null) return 0;
            // A law can change once in LawYears; pressing for one is pointless until the next change is within two years.
            int wait = 4 * p.LawYears - (w.Season - pol.LawSeason);
            if (wait > 8) return 0;
            string law = LawFor(w, ch, s, pol, out _, out double urgency);
            if (law == null) return 0;
            target = pol.Id;
            return (0.25 + 0.5 * urgency) * (0.4 + 0.6 * ch.Standing);
        }

        private static double EvalRally(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol != null && pol.Ruler == ch.Id) return 0;
            if (ch.Role == CharacterRole.Ruler && pol != null && pol.Ruler == ch.Id) return 0;
            var t = ReligionSystem.TempleOf(w, s);
            if (ch.Role == CharacterRole.Priest && t != null && t.HighPriest == ch.Id) return 0; // the temple keeps order
            double g = Simulator.AdultGrievance(w, s);
            if (g < p.RallyGrievance || s.Agitation >= p.RallyAgitationMax) return 0;
            if (pol != null) target = pol.Id;
            return Math.Min(1, g / p.RiotThreshold) * (0.3 + 0.7 * ch.Standing) * (ch.Role == CharacterRole.Rebel ? 1 : p.RallyOtherRole);
        }

        private static double EvalBack(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null || pol.Ruler <= 0 || pol.Ruler == ch.Id || pol.Plotter == ch.Id || pol.Support >= p.BackSupportMax) return 0;
            var r = w.CharacterById(pol.Ruler);
            if (!r.Alive) return 0;
            double op = RelationSystem.Opinion(ch, r.Id);
            if (op < -0.2 || GrudgeAgainst(ch, GrudgeTarget.Polity, pol.Id) > 0.3 || GrudgeAgainst(ch, GrudgeTarget.Character, r.Id) > 0.3) return 0;
            target = pol.Id;
            return 0.25 + 0.35 * (1 - pol.Legitimacy) + 0.2 * Math.Max(0, op);
        }

        private static bool Unmarried(World w, Character c)
        {
            return Families.Unmarried(w, c);
        }

        private static Character MarriageMatch(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            if (!Unmarried(w, ch) || ch.AgeYears < p.MarryAgeMin || ch.AgeYears > p.MarryAgeMax) return null;
            Character best = null; double bestScore = double.NegativeInfinity;
            foreach (var o in InReach(w, s))
            {
                if (o == ch || o.Status != CharacterStatus.Active || !Unmarried(w, o) || o.AgeYears < p.MarryAgeMin || o.AgeYears > p.MarryAgeMax) continue;
                if (ch.HouseId >= 0 && o.HouseId == ch.HouseId) continue;
                if (RelationSystem.HasBond(ch, o.Id, Bond.Kin) || Families.CloseKin(w, ch, o)) continue;
                double theirs = RelationSystem.Opinion(o, ch.Id);
                if (theirs < p.MarryOpinionMin) continue;
                double score = o.Standing + 0.5 * RelationSystem.Opinion(ch, o.Id) + (o.HouseId >= 0 ? 0.1 : 0) - (o.Settlement != ch.Settlement ? 0.05 : 0);
                if (score > bestScore || (score == bestScore && best != null && o.Id < best.Id)) { best = o; bestScore = score; }
            }
            return best;
        }

        private static double EvalMarry(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var o = MarriageMatch(w, ch, s);
            if (o == null) return 0;
            target = o.Id;
            return 0.25 + 0.4 * o.Standing + 0.2 * Math.Max(0, RelationSystem.Opinion(ch, o.Id));
        }

        private static double EvalRecruit(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (ActiveClients(w, ch) >= p.RecruitMaxClients) return 0;
            var pol = PolitySystem.Of(w, s);
            Character best = null;
            foreach (var o in s.Notables)
            {
                if (o == ch || o.Status != CharacterStatus.Active || o.Standing >= ch.Standing || o.Id == ch.PatronId) continue;
                if (o.PatronId > 0 && w.CharacterById(o.PatronId).Alive) continue;
                if (pol != null && pol.Ruler == o.Id) continue;
                if (RelationSystem.Opinion(o, ch.Id) < 0) continue;
                if (best == null || o.Standing > best.Standing) best = o;
            }
            if (best == null) return 0;
            target = best.Id;
            return 0.25 + 0.5 * (ch.Standing - best.Standing) + 0.1 * ch.Standing;
        }

        // ---- economic ----

        private static double EvalInvest(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            if (ch.Wealth < p.InvestMin || (s.MerchantShare < p.InvestMerchants && !s.Market)) return 0;
            return 0.2 + 0.3 * TradeSystem.MerchantDrive(w, s) + (ch.Role == CharacterRole.Merchant ? 0.1 : 0);
        }

        /// <summary>The empty linked site a crowded town would settle (best land first), or null.</summary>
        private static Site SettlerSite(World w, Settlement a)
        {
            var p = w.Params;
            if (a.Population < p.SettlersMinPop * p.FoundingMinPop || a.Prosperity >= p.FoundingProsperity * p.SettlersProsperity) return null;
            Site best = null; double bestScore = 0;
            foreach (var l in w.Sites[a.SiteId - 1].Links)
            {
                var site = w.Sites[l.To - 1];
                if (site.SettlementId != 0) continue;
                double score = site.Fertility * Map.Access(l.Distance, p);
                if (best == null || score > bestScore) { best = site; bestScore = score; }
            }
            return best;
        }

        private static double EvalSettlers(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (ch.Role == CharacterRole.Merchant || ch.Role == CharacterRole.Landowner || s.Governor == ch.Id || ch.Standing < 0.2) return 0;
            var pol = PolitySystem.Of(w, s);
            if (pol != null && pol.Ruler == ch.Id) return 0;
            var t = ReligionSystem.TempleOf(w, s);
            if (t != null && t.HighPriest == ch.Id) return 0;
            if (ch.Role == CharacterRole.General && pol != null && pol.AtWar > 0) return 0;
            var site = SettlerSite(w, s);
            if (site == null) return 0;
            target = site.Id;
            double crowd = Math.Max(0, Math.Min(1, s.Population / (double)p.FoundingMinPop - p.SettlersMinPop));
            return (0.25 + 0.4 * crowd) * (0.5 + 0.5 * ch.Standing);
        }

        private static double EvalFund(World w, Character ch, Settlement s)
        {
            var t = ReligionSystem.TempleOf(w, s);
            if (t == null || ch.Wealth < w.Params.FundMin || !ch.Ideas.Contains(t.Faith)) return 0;
            return 0.3 + 0.4 * (1 - t.Authority);
        }

        private static double HoardTake(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            return Math.Min(p.HoardMax, p.HoardShare * ch.Standing * Math.Max(0, s.Goods));
        }

        private static double EvalHoard(World w, Character ch, Settlement s)
        {
            if (HoardTake(w, ch, s) < 0.1) return 0;
            return 0.15 + 0.35 * (1 - ch.Needs[(int)Need.Wealth]);
        }

        private static double EvalAlms(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            if (ch.Wealth < p.AlmsMin || s.Agitation <= -p.AlmsCalmMax) return 0;
            double need = Math.Max(1 - s.FoodSatisfaction, Simulator.AdultGrievance(w, s));
            return 0.15 + 0.45 * Math.Min(1, need / 0.4);
        }

        // ---- faith and ideas ----

        private static int BeliefOf(World w, Character ch)
        {
            foreach (var id in ch.Ideas) if (w.IdeaById(id).IsBelief) return id;
            return 0;
        }

        /// <summary>Where preaching does most: home or the linked town where the belief is weakest (a little discounted).</summary>
        private static Settlement PreachWhere(World w, Settlement s, int idea, out double share)
        {
            share = IdeaSystem.Share(s, idea);
            Settlement best = share < 0.85 ? s : null; double bestShare = best != null ? share : 2;
            foreach (var (o, _) in Links.Neighbours(w, s))
            {
                double sh = IdeaSystem.Share(o, idea);
                if (sh + 0.15 < bestShare) { best = o; bestShare = sh + 0.15; share = sh; }
            }
            if (best == s) share = IdeaSystem.Share(s, idea);
            return best;
        }

        private static double EvalPreach(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            int b = BeliefOf(w, ch);
            if (b == 0 || w.IdeaById(b).Extinct) return 0;
            var where = PreachWhere(w, s, b, out double share);
            if (where == null) return 0;
            target = where.Id;
            double v = 0.1 + 0.3 * (1 - share);
            if (ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Prophet) v *= p.PreachClergy;
            return v;
        }

        private static double EvalFoundFaith(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            if (ch.FoundedIdea >= 0 || ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Merchant || ch.Role == CharacterRole.Governor || ch.Role == CharacterRole.Landowner) return 0;
            bool visionary = Array.IndexOf(ch.Traits, DefaultDefs.Visionary) >= 0;
            if (!visionary && Z(w, ch, s, DefaultDefs.Curiosity) < p.FoundFaithCuriosity) return 0;
            return p.FoundFaithValue * (visionary ? 2 : 1) * (0.5 + ch.Standing);
        }

        /// <summary>Share of the town's people holding a belief other than the given faith.</summary>
        private static double OtherBelievers(Settlement s, int faith)
        {
            long pop = s.Population, n = 0;
            if (pop <= 0) return 0;
            foreach (var c in s.AllCohorts) n += c.Ideas.BeliefTotal() - c.Ideas.Get(faith);
            return (double)n / pop;
        }

        private static double EvalPersecute(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            var t = ReligionSystem.TempleOf(w, s);
            if (t == null || !ch.Ideas.Contains(t.Faith) || s.Zeal >= p.PersecuteZealMax) return 0;
            bool zealot = Array.IndexOf(ch.Traits, DefaultDefs.Zealot) >= 0;
            if (!zealot && Z(w, ch, s, DefaultDefs.Orthodoxy) < p.PersecuteOrthodoxy) return 0;
            double other = OtherBelievers(s, t.Faith);
            if (other < p.PersecuteMinority) return 0;
            return 0.15 + 0.35 * Math.Min(1, 2 * other);
        }

        private static double EvalConvert(World w, Character ch, Settlement s)
        {
            var p = w.Params;
            int m = s.MajorityBelief;
            if (m <= 0 || ch.Role == CharacterRole.Priest) return 0;
            int b = BeliefOf(w, ch);
            if (b == m || (b != 0 && ch.FoundedIdea == b)) return 0;
            double share = IdeaSystem.Share(s, m);
            if (share < p.ConvertShare) return 0;
            return 0.2 + 0.6 * (share - p.ConvertShare) / (1 - p.ConvertShare) + (b == 0 ? 0.1 : 0);
        }

        // ---- war and violence ----

        /// <summary>The neighbouring polity at peace this character most wants war with, and why (0..1).</summary>
        private static Polity UrgeTarget(World w, Character ch, Polity pol, out double cause)
        {
            var p = w.Params;
            cause = 0;
            Polity best = null;
            bool glory = ch.Ambition == AmbitionKind.Glory || ch.Role == CharacterRole.General;
            foreach (var b in WarSystem.Neighbours(w, pol))
            {
                if (b.Ended || b.AtWar > 0 || WarSystem.Truce(w, pol.Id, b.Id)) continue;
                double c = Math.Max(GrudgeAgainst(ch, GrudgeTarget.Polity, b.Id), Math.Min(1, WarSystem.Enmity(w, pol.Id, b.Id) / p.EnmityCap));
                if (ch.Ambition == AmbitionKind.Revenge && ch.AmbitionOutcome == 0 && ch.AmbitionTargetKind == GrudgeTarget.Polity && ch.AmbitionTarget == b.Id) c = Math.Max(c, 0.8);
                if (glory) c = Math.Max(c, p.UrgeGlory);
                if (c > cause) { cause = c; best = b; }
            }
            return best;
        }

        private static double EvalUrge(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (!p.WarEnabled) return 0;
            var pol = PolitySystem.Of(w, s);
            if (pol == null || pol.AtWar > 0) return 0;
            var b = UrgeTarget(w, ch, pol, out double cause);
            if (b == null || cause < p.UrgeMinCause) return 0;
            if (pol.WarUrge.TryGetValue(b.Id, out var u) && u >= 1) return 0;
            target = b.Id;
            return 0.2 + 0.6 * cause;
        }

        private static double Lure(World w, Settlement s)
        {
            long pop = s.Population;
            return pop > 0 ? (s.FoodStores + w.Params.GoodsLure * s.Goods) / pop : 0;
        }

        private static Settlement RaidTarget(World w, Character ch, Settlement s, out double value)
        {
            value = 0;
            var pol = PolitySystem.Of(w, s);
            var enemy = pol != null && pol.AtWar > 0 ? WarSystem.Of(w, pol) : null;
            int enemyId = enemy == null ? 0 : enemy.Attacker == pol.Id ? enemy.Defender : enemy.Attacker;
            double home = Math.Max(0.05, Lure(w, s));
            Settlement best = null;
            foreach (var (o, _) in Links.Neighbours(w, s))
            {
                if (pol != null && o.PolityId == pol.Id) continue;
                if (pol != null && o.PolityId > 0 && WarSystem.Truce(w, pol.Id, o.PolityId)) continue;
                double v = 0.35 * Math.Min(1, Lure(w, o) / (2 * home));
                if (o.PolityId > 0) v += 0.3 * GrudgeAgainst(ch, GrudgeTarget.Polity, o.PolityId);
                if (enemyId > 0 && o.PolityId == enemyId) v += 0.2;
                if (best == null || v > value) { best = o; value = v; }
            }
            return best;
        }

        private static double EvalRaid(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Merchant || ch.Role == CharacterRole.Landowner || ch.Role == CharacterRole.Scholar || ch.Standing < p.RaidLeadMinStanding) return 0;
            var pol = PolitySystem.Of(w, s);
            if (pol != null && pol.Ruler == ch.Id) return 0; // rulers make war, not raids
            var o = RaidTarget(w, ch, s, out double value);
            if (o == null) return 0;
            target = o.Id;
            return 0.15 + value;
        }

        /// <summary>The living rival in reach this character hates most (opinion, grudge or a revenge ambition), and how much.</summary>
        private static Character AssassinTarget(World w, Character ch, Settlement s, out double hate)
        {
            var p = w.Params;
            double best = 0;
            Character who = null;
            foreach (var r in ch.Relations) if (r.Opinion <= -p.AssassinHate) Consider(w, ch, s, r.Other, -r.Opinion, ref who, ref best);
            foreach (var g in ch.Grudges) if (g.Kind == GrudgeTarget.Character) Consider(w, ch, s, g.Target, g.Strength, ref who, ref best);
            if (ch.Ambition == AmbitionKind.Revenge && ch.AmbitionOutcome == 0 && ch.AmbitionTargetKind == GrudgeTarget.Character) Consider(w, ch, s, ch.AmbitionTarget, 0.8, ref who, ref best);
            hate = best;
            return who;
        }

        private static void Consider(World w, Character ch, Settlement s, int id, double h, ref Character who, ref double best)
        {
            if (id <= 0 || id == ch.Id || id == ch.SpouseId || h < w.Params.AssassinHate || h <= best || id > w.Characters.Count) return;
            var o = w.CharacterById(id);
            if (o.Status != CharacterStatus.Active || !Reachable(w, s, o.Settlement)) return;
            who = o; best = h;
        }

        private static double EvalAssassinate(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var o = AssassinTarget(w, ch, s, out double hate);
            if (o == null) return 0;
            target = o.Id;
            return 0.15 + 0.5 * hate;
        }

        private static Settlement DefectTarget(World w, Character ch, Settlement s, Polity pol)
        {
            var enemy = pol.AtWar > 0 ? WarSystem.Of(w, pol) : null;
            int enemyId = enemy == null ? 0 : enemy.Attacker == pol.Id ? enemy.Defender : enemy.Attacker;
            Settlement best = null; double bestScore = double.NegativeInfinity;
            foreach (var (o, _) in Links.Neighbours(w, s))
            {
                if (o.PolityId <= 0 || o.PolityId == pol.Id) continue;
                if (ch.Role == CharacterRole.Merchant && TradeSystem.MerchantOf(w, o) != null) continue; // one merchant notable a town
                double score = Math.Min(2, o.Prosperity) + (o.PolityId == enemyId ? 1 : 0) + 0.5 * w.Polities[o.PolityId - 1].Legitimacy;
                if (score > bestScore) { best = o; bestScore = score; }
            }
            return best;
        }

        private static double EvalDefect(World w, Character ch, Settlement s, out int target)
        {
            target = 0;
            var p = w.Params;
            if (ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Landowner) return 0; // land can't be taken along
            var pol = PolitySystem.Of(w, s);
            if (pol == null || pol.Ruler == ch.Id) return 0;
            bool war = pol.AtWar > 0;
            if (!war && pol.Legitimacy >= p.DefectLegitimacy) return 0;
            var o = DefectTarget(w, ch, s, pol);
            if (o == null) return 0;
            target = o.Id;
            double v = (p.DefectBase + 0.4 * (1 - pol.Legitimacy) + (war ? 0.2 : 0)) * (1.5 - 0.5 * (ch.Needs[(int)Need.Safety] + ch.Needs[(int)Need.Belonging]));
            if (ch.Role == CharacterRole.General || ch.Role == CharacterRole.Merchant) v *= p.DefectRole;
            return v;
        }

        // ================= application =================

        /// <summary>Carries out the action: a Decision event (Action = kind, Reason = why, CharacterId = actor, and the
        /// target in Polity, OtherParty or OtherCharacter; cause = the ambition's or grudge's event) and its effects.
        /// Returns the event. Draws exactly five numbers from rng whatever the action and outcome.</summary>
        public static WorldEvent Apply(World w, Character ch, ActionKind kind, int target, string reason, ulong cause, Pcg32 rng)
        {
            double u0 = rng.NextDouble(), u1 = rng.NextDouble(), u2 = rng.NextDouble();
            ulong seed = ((ulong)rng.NextUInt() << 32) | rng.NextUInt();
            var sub = new Pcg32(SeedMix.Of(seed, (ulong)ch.Id, ActionStreamTag));
            var s = w.Settlements[ch.Settlement - 1];
            var ev = w.NewEvent(WorldEventType.Decision, s, 0);
            ev.CharacterId = ch.Id; ev.Action = kind.ToString(); ev.Reason = reason;
            if (cause != 0) ev.Causes.Add(cause);
            switch (kind)
            {
                case ActionKind.PlotCoup: Plot(w, ch, s, target, ev, u0, u1, u2); break;
                case ActionKind.SeekPower: Seek(w, ch, s, target, ev, u0, u1); break;
                case ActionKind.PushLaw: Law(w, ch, s, ev); break;
                case ActionKind.RallyUnrest: Rally(w, ch, s, ev); break;
                case ActionKind.BackRuler: Back(w, ch, s, ev); break;
                case ActionKind.Marry: MarryApply(w, ch, target, ev, u0); break;
                case ActionKind.Recruit: RecruitApply(w, ch, target, ev, u0); break;
                case ActionKind.Invest: Invest(w, ch, s, ev, u0); break;
                case ActionKind.LeadSettlers: Settlers(w, ch, s, target, ev, sub); break;
                case ActionKind.FundTemple: Fund(w, ch, s, ev); break;
                case ActionKind.Hoard: Hoard(w, ch, s, ev); break;
                case ActionKind.GiveAlms: Alms(w, ch, s, ev); break;
                case ActionKind.Preach: Preach(w, ch, s, target, ev); break;
                case ActionKind.FoundFaith: FoundFaith(w, ch, s, ev, sub); break;
                case ActionKind.Persecute: Persecute(w, ch, s, ev); break;
                case ActionKind.Convert: ConvertApply(w, ch, s, ev); break;
                case ActionKind.UrgeWar: Urge(w, ch, s, target, ev); break;
                case ActionKind.LeadRaid: Raid(w, ch, s, target, ev, u0, u1, u2, sub); break;
                case ActionKind.Assassinate: Assassinate(w, ch, s, target, ev, u0, u1, u2); break;
                case ActionKind.Defect: Defect(w, ch, s, target, ev, u0, u1); break;
            }
            return ev;
        }

        // ---- political ----

        private static void Plot(World w, Character ch, Settlement s, int target, WorldEvent ev, double uFound, double uExec, double uYears)
        {
            var p = w.Params;
            var pol = target > 0 && target <= w.Polities.Count ? w.Polities[target - 1] : PolitySystem.Of(w, s);
            if (pol == null || pol.Ended) { ev.Detail = "found no one to plot against"; return; }
            ev.Polity = pol.Id;
            if (pol.Ruler > 0) ev.OtherCharacter = pol.Ruler;
            int backers = Math.Min(p.PlotBackersMax, Backers(w, ch));
            pol.CoupPlot = Math.Min(1, pol.CoupPlot + p.PlotGain * ch.Standing * (1 + p.PlotBacker * backers));
            var lead = pol.Plotter > 0 ? w.CharacterById(pol.Plotter) : null;
            if (lead == null || lead.Status != CharacterStatus.Active || lead.Settlement != s.Id || lead.Standing <= ch.Standing) { pol.Plotter = ch.Id; pol.PlotEvent = ev.Id; }
            if (uFound < p.PlotDiscovery * pol.Legitimacy * (1 + pol.CoupPlot))
            {
                ev.Detail = "discovered";
                pol.CoupPlot *= p.PlotFoundKeep;
                if (pol.Plotter == ch.Id) { pol.Plotter = -1; pol.PlotEvent = 0; }
                if (pol.Ruler > 0 && w.CharacterById(pol.Ruler).Alive) RelationSystem.Change(w, w.CharacterById(pol.Ruler), ch, -0.5, ev.Id);
                Punish(w, s, ch, ev, uExec, uYears, true);
                return;
            }
            ev.Detail = backers > 0 ? "the plot grew, with " + backers + " backers" : "the plot grew";
            Simulator.Remember(s, ev, p);
        }

        private static void Seek(World w, Character ch, Settlement s, int target, WorldEvent ev, double uLead, double uGain)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol != null) ev.Polity = pol.Id;
            if (CanLeadCouncil(w, ch, s, pol) && uLead < p.SeekLeadChance * ch.Standing)
            {
                pol.Ruler = ch.Id;
                var sev = w.NewEvent(WorldEventType.Succession, s, 0);
                sev.Polity = pol.Id; sev.CharacterId = ch.Id; sev.Detail = "took the lead of the council"; sev.Causes.Add(ev.Id);
                ev.Detail = "took the lead of the council";
                ch.Biography.Add("Season " + w.Season + ": took the lead of the council at settlement " + s.Id + " (event " + sev.Id + ").");
                Simulator.Remember(s, ev, p);
                return;
            }
            if (uGain < p.SeekSuccess)
            {
                ch.Standing += p.SeekStanding * (1 - ch.Standing);
                ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
               
                ev.Detail = "gained a following";
                Simulator.Remember(s, ev, p);
            }
            else
            {
                ch.Standing *= 1 - p.SeekSetback;
                ev.Detail = "was rebuffed";
            }
        }

        private static void Law(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null) { ev.Detail = "had no polity to petition"; return; }
            ev.Polity = pol.Id;
            string law = LawFor(w, ch, s, pol, out bool adopt, out _);
            if (law == null) { ev.Detail = "found no law worth pressing"; return; }
            double strength = p.LawPush * (0.5 + ch.Standing) * (pol.Ruler == ch.Id ? p.LawRulerWeight : 1);
            if (pol.LawUrge == law && pol.LawUrgeAdopt == adopt) { pol.LawUrgeStrength = Math.Min(1.5, pol.LawUrgeStrength + strength); pol.LawUrgeEvent = ev.Id; }
            else if (pol.LawUrge == null || pol.LawUrgeStrength < strength) { pol.LawUrge = law; pol.LawUrgeAdopt = adopt; pol.LawUrgeStrength = strength; pol.LawUrgeEvent = ev.Id; }
            else pol.LawUrgeStrength -= strength; // pressing against another's cause
            ev.Detail = (adopt ? "for " : "against ") + law;
        }

        private static void Rally(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol != null) ev.Polity = pol.Id;
            s.Agitation = Math.Min(p.RallyAgitationMax, s.Agitation + p.RallyAgitation * (0.5 + ch.Standing));
            ch.Standing += p.RallyStanding * (1 - ch.Standing);
            ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
           
            ev.Detail = "the people grew restless";
            Simulator.Remember(s, ev, p);
        }

        private static void Back(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null || pol.Ruler <= 0 || !w.CharacterById(pol.Ruler).Alive) { ev.Detail = "found no ruler to back"; return; }
            ev.Polity = pol.Id; ev.OtherCharacter = pol.Ruler;
            pol.Support = Math.Min(p.BackSupportMax, pol.Support + p.BackSupport * (0.5 + ch.Standing));
            RelationSystem.Change(w, ch, w.CharacterById(pol.Ruler), p.BackOpinion, ev.Id);
            ev.Detail = "pledged support";
        }

        private static void MarryApply(World w, Character ch, int target, WorldEvent ev, double uAccept)
        {
            var p = w.Params;
            var o = ValidCharacter(w, target);
            if (o == null || o.Status != CharacterStatus.Active || !Unmarried(w, o) || !Unmarried(w, ch)) { ev.Detail = "found no match"; return; }
            ev.OtherCharacter = o.Id;
            double chance = Math.Max(0.1, Math.Min(0.95, p.MarryAccept + RelationSystem.Opinion(o, ch.Id) + p.MarryStatus * (ch.Standing - o.Standing)));
            if (uAccept >= chance)
            {
                ev.Detail = "was refused";
                RelationSystem.Change(w, ch, o, -0.1, ev.Id, false);
                return;
            }
            RelationSystem.Marry(w, ch, o, ev.Id);
            RelationSystem.Change(w, ch, o, 0.2, ev.Id);
            ev.Detail = "married";
            ch.Biography.Add("Season " + w.Season + ": married " + o.Name + " (event " + ev.Id + ").");
            o.Biography.Add("Season " + w.Season + ": married " + ch.Name + " (event " + ev.Id + ").");
        }

        private static void RecruitApply(World w, Character ch, int target, WorldEvent ev, double uAccept)
        {
            var p = w.Params;
            var o = ValidCharacter(w, target);
            if (o == null || o.Status != CharacterStatus.Active || o.Id == ch.PatronId) { ev.Detail = "found no follower"; return; }
            ev.OtherCharacter = o.Id;
            if (uAccept >= p.RecruitAccept + p.RecruitOpinion * RelationSystem.Opinion(o, ch.Id)) { ev.Detail = "was refused"; return; }
            RelationSystem.SetPatron(w, o, ch, ev.Id);
            RelationSystem.Change(w, ch, o, 0.1, ev.Id);
            ev.Detail = "gained a follower";
        }

        // ---- economic ----

        private static void Invest(World w, Character ch, Settlement s, WorldEvent ev, double u)
        {
            var p = w.Params;
            double stake = Math.Max(0, p.InvestShare * ch.Wealth);
            if (stake <= 0) { ev.Detail = "had nothing to invest"; return; }
            double odds = p.InvestOdds + p.InvestDrive * TradeSystem.MerchantDrive(w, s) + (ch.Role == CharacterRole.Merchant ? p.InvestMerchant : 0);
            if (u < odds)
            {
                ch.Wealth += p.InvestReturn * stake;
                s.Goods += p.InvestSpill * stake; s.MerchantIncomeYear += p.InvestSpill * stake;
                ev.Detail = "the venture prospered";
            }
            else
            {
                ch.Wealth -= p.InvestLoss * stake;
                ev.Detail = "the venture failed";
            }
        }

        private static void Settlers(World w, Character ch, Settlement a, int target, WorldEvent ev, Pcg32 sub)
        {
            var p = w.Params;
            Site site = null;
            if (target > 0 && target <= w.Sites.Count && w.Sites[target - 1].SettlementId == 0)
                foreach (var l in w.Sites[a.SiteId - 1].Links) if (l.To == target) site = w.Sites[target - 1];
            if (site == null) site = SettlerSite(w, a);
            if (site == null) { ev.Detail = "found no land to settle"; return; }
            var s = Found(w, a, site, ev, sub, out long moved);
            ev.OtherParty = s.Id;
            ev.Detail = "with " + moved + " settlers";
            MoveTo(w, ch, a, s);
            ch.Standing += p.SettlersStanding * (1 - ch.Standing); ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
            ch.Biography.Add("Season " + w.Season + ": led " + moved + " settlers from settlement " + a.Id + " to found settlement " + s.Id + " (event " + ev.Id + ").");
        }

        /// <summary>A founding led by a notable, as in Links.Found (which runs for every crowded town and is not
        /// callable for one): FoundingShare of each band leaves with a year's food and their share of goods; the colony
        /// joins its parent's polity. The Founding event names the leader and cites the decision.</summary>
        private static Settlement Found(World w, Settlement a, Site site, WorldEvent decision, Pcg32 rng, out long moved)
        {
            var p = w.Params;
            var s = w.AddSettlement(site, rng);
            s.FoundedSeason = w.Season; s.FoundedFrom = a.Id;
            long before = a.Population;
            var axisShift = new double[w.Defs.Axes.Length];
            axisShift[DefaultDefs.Curiosity] = p.MigrantCuriosity; axisShift[DefaultDefs.Ambition] = p.MigrantAmbition; axisShift[DefaultDefs.Orthodoxy] = p.MigrantOrthodoxy;
            moved = 0;
            for (int b = 0; b < a.BandCount; b++)
            {
                var c = a.Main(b);
                long k = (long)Math.Round(p.FoundingShare * c.Count);
                if (k <= 0 || c.Count <= 1) continue;
                var slice = Splitter.TakeShifted(c, Math.Min(k, c.Count - 1), axisShift, null, rng);
                moved += slice.Count;
                s.Main(b).Absorb(slice);
            }
            double food = Math.Min(a.FoodStores, p.FoundingStoresYears * Simulator.AnnualConsumption(s, p));
            a.FoodStores -= food; s.FoodStores += food;
            TechSystem.Inherit(w, s, a);
            double goods = a.Goods * moved / Math.Max(1, before);
            a.Goods -= goods; s.Goods += goods;
            a.MigrantsOut += moved; s.MigrantsIn += moved;
            var ev = w.NewEvent(WorldEventType.Founding, s, 0);
            ev.OtherParty = a.Id; ev.CharacterId = decision.CharacterId;
            ev.Detail = "founded by " + moved + " settlers";
            ev.Causes.Add(decision.Id);
            PolitySystem.Colony(w, s, a, ev);
            return s;
        }

        private static void Fund(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            var t = ReligionSystem.TempleOf(w, s);
            if (t == null || ch.Wealth <= 0) { ev.Detail = "found no temple to endow"; return; }
            ev.OtherParty = s.Id;
            double give = p.FundShare * ch.Wealth;
            ch.Wealth -= give;
            t.Food += give * Economy.GoodsPrice(w, s);
            t.Authority = Math.Min(1, t.Authority + p.FundAuthority * (0.5 + ch.Standing));
            ch.Standing += p.FundStanding * (1 - ch.Standing); ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
            ev.Detail = "endowed the temple of " + w.IdeaById(t.Faith).Name;
        }

        private static void Hoard(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            double take = HoardTake(w, ch, s);
            s.Goods -= take; ch.Wealth += take;
            s.Agitation = Math.Min(p.RallyAgitationMax, s.Agitation + p.HoardAgitation);
            ev.Detail = take >= 1 ? "took " + Math.Round(take) + " goods" : "took a little";
        }

        private static void Alms(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            double give = p.AlmsShare * Math.Max(0, ch.Wealth);
            ch.Wealth -= give;
            s.FoodStores += give * Economy.GoodsPrice(w, s);
            s.Agitation = Math.Max(-p.AlmsCalmMax, s.Agitation - p.AlmsCalm * (0.5 + ch.Standing));
            ch.Standing += p.AlmsStanding * (1 - ch.Standing); ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
            ev.Detail = s.FoodSatisfaction < 1 ? "fed the hungry" : "eased the people's anger";
        }

        // ---- faith and ideas ----

        private static void Preach(World w, Character ch, Settlement s, int target, WorldEvent ev)
        {
            var p = w.Params;
            int b = BeliefOf(w, ch);
            if (b == 0) { ev.Detail = "had no faith to preach"; return; }
            var at = target > 0 && target <= w.Settlements.Count && w.Settlements[target - 1].Alive ? w.Settlements[target - 1] : s;
            double g = p.PreachGain * (0.5 + ch.Standing);
            if (at.PreachIdea == b) at.PreachStrength = Math.Min(p.PreachMax, at.PreachStrength + g);
            else if (at.PreachStrength < g) { at.PreachIdea = b; at.PreachStrength = Math.Min(p.PreachMax, g); }
            else at.PreachStrength -= g; // drowning out another's preaching
            if (at != s) ev.OtherParty = at.Id;
            ev.Detail = w.IdeaById(b).Name + (at != s ? " in a neighbouring town" : "");
        }

        private static void FoundFaith(World w, Character ch, Settlement s, WorldEvent ev, Pcg32 sub)
        {
            if (ch.FoundedIdea >= 0) { ev.Detail = "had already founded a way"; return; }
            var c = s.Main(Math.Max(0, Math.Min(s.BandCount - 1, ch.AgeYears / AgeBands.Width)));
            var idea = IdeaSystem.Found(w, s, ch, c, sub, true, ev);
            ev.Detail = "founded " + idea.Name;
        }

        private static void Persecute(World w, Character ch, Settlement s, WorldEvent ev)
        {
            var p = w.Params;
            var t = ReligionSystem.TempleOf(w, s);
            if (t == null) { ev.Detail = "found no temple to rouse"; return; }
            s.Zeal = Math.Min(p.PersecuteZealMax, s.Zeal + p.PersecuteZeal * (0.5 + ch.Standing));
            ev.Detail = "for " + w.IdeaById(t.Faith).Name;
            Simulator.Remember(s, ev, p);
        }

        private static void ConvertApply(World w, Character ch, Settlement s, WorldEvent ev)
        {
            int m = s.MajorityBelief;
            if (m <= 0) { ev.Detail = "found no faith to take up"; return; }
            int old = BeliefOf(w, ch);
            for (int i = ch.Ideas.Count - 1; i >= 0; i--) if (w.IdeaById(ch.Ideas[i]).IsBelief) ch.Ideas.RemoveAt(i);
            IdeaSystem.Hold(w, ch, m);
            ev.Detail = "took up " + w.IdeaById(m).Name + (old > 0 ? ", leaving " + w.IdeaById(old).Name : "");
            ch.Biography.Add("Season " + w.Season + ": took up " + w.IdeaById(m).Name + " (event " + ev.Id + ").");
        }

        // ---- war and violence ----

        private static void Urge(World w, Character ch, Settlement s, int target, WorldEvent ev)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            if (pol == null || target <= 0 || target > w.Polities.Count || target == pol.Id) { ev.Detail = "found no foe"; return; }
            ev.Polity = target;
            var b = w.Polities[target - 1];
            if (b.Ruler > 0) ev.OtherCharacter = b.Ruler;
            double gain = p.UrgeGain * (0.5 + ch.Standing) * (pol.Ruler == ch.Id ? p.LawRulerWeight : 1);
            pol.WarUrge.TryGetValue(target, out var cur);
            pol.WarUrge[target] = Math.Min(1, cur + gain);
            ev.Detail = pol.AtWar > 0 ? "but the polity was already at war" : "the call for war grew";
        }

        private static void Raid(World w, Character ch, Settlement s, int target, WorldEvent ev, double uWin, double uSev, double uDeath, Pcg32 sub)
        {
            var p = w.Params;
            var o = target > 0 && target <= w.Settlements.Count ? w.Settlements[target - 1] : null;
            if (o == null || !o.Alive || o.Population <= 0 || o == s) { ev.Detail = "found no one to raid"; return; }
            ev.OtherParty = o.Id;
            if (o.PolityId > 0) ev.Polity = o.PolityId;
            double sa = WarSystem.SettlementStrength(w, s), sb = WarSystem.SettlementStrength(w, o);
            double win = Math.Max(0.1, Math.Min(0.9, p.RaidLeadOdds + p.RaidLeadStrength * sa / Math.Max(1e-9, sa + sb) + p.RaidLeadStanding * ch.Standing));
            if (uWin < win)
            {
                double sev = p.RaidLeadSevMin + (1 - p.RaidLeadSevMin) * uSev;
                double goods = p.RaidLeadLoot * sev * Math.Max(0, o.Goods), food = p.RaidLeadLoot * sev * Math.Max(0, o.FoodStores);
                o.Goods -= goods; o.FoodStores -= food; s.Goods += goods; s.FoodStores += food;
                long killed = 0;
                for (int b = p.AdultBandMin; b <= p.AdultBandMax && b < o.BandCount; b++)
                    foreach (var c in o.Bands[b])
                    {
                        if (c.Count <= 1) continue;
                        long k = Math.Min(c.Count - 1, Simulator.StochasticRound(p.RaidLeadKill * sev * c.Count, sub));
                        if (k <= 0) continue;
                        c.TakeInto(k, sub, null); killed += k;
                    }
                ev.Deaths = killed;
                o.Safety *= 1 - p.RaidLeadSafety * sev;
                o.RaidsThisYear += sev;
                if (o.PolityId > 0 && s.PolityId > 0 && o.PolityId != s.PolityId) AddEnmity(w, o.PolityId, s.PolityId, p.RaidLeadEnmity);
                Simulator.Remember(o, ev, p);
                ch.Standing += p.RaidLeadGlory * (1 - ch.Standing); ch.PeakStanding = Math.Max(ch.PeakStanding, ch.Standing);
                ev.Detail = "took plunder";
                ch.Biography.Add("Season " + w.Season + ": led a raid on settlement " + o.Id + " and took plunder (event " + ev.Id + ").");
                return;
            }
            if (uDeath < p.RaidLeadDeath)
            {
                ev.Detail = "was killed";
                Simulator.Kill(w, s, ch, ev, "killed leading a raid aged " + ch.AgeYears);
                return;
            }
            ch.Standing *= 1 - p.RaidLeadSetback;
            ev.Detail = "was driven off";
        }

        private static void Assassinate(World w, Character ch, Settlement s, int target, WorldEvent ev, double uHit, double uFound, double uExec)
        {
            var p = w.Params;
            var o = ValidCharacter(w, target);
            if (o == null || o.Status != CharacterStatus.Active || o == ch) { ev.Detail = "found no way to strike"; return; }
            ev.OtherCharacter = o.Id;
            var vs = w.Settlements[o.Settlement - 1];
            var vpol = PolitySystem.Of(w, vs);
            double chance = p.AssassinOdds + p.AssassinStanding * (ch.Standing - o.Standing) + p.AssassinBacker * Math.Min(p.PlotBackersMax, Backers(w, ch))
                - (vpol != null && vpol.Ruler == o.Id ? p.AssassinGuard : 0);
            chance = Math.Max(0.05, Math.Min(0.8, chance));
            var a = w.NewEvent(WorldEventType.Assassination, vs, 0);
            a.CharacterId = ch.Id; a.OtherCharacter = o.Id; a.Causes.Add(ev.Id);
            bool killed = uHit < chance;
            bool found = uFound < (killed ? p.AssassinFound : p.AssassinFoundFailed);
            if (found)
            {
                // The victim's kin (and a surviving victim) turn on the plotter.
                foreach (var r in o.Relations)
                {
                    if ((r.Bonds & Bond.Kin) == 0 || r.Other == ch.Id) continue;
                    var kin = w.CharacterById(r.Other);
                    if (kin.Alive) RelationSystem.Change(w, kin, ch, -p.AssassinKinHate, a.Id, false);
                }
                if (!killed) RelationSystem.Change(w, o, ch, -p.AssassinKinHate, a.Id, false);
            }
            if (killed)
            {
                a.Detail = "killed"; a.Deaths = 1;
                ev.Detail = found ? "killed, and it was known" : "killed";
                ch.Biography.Add("Season " + w.Season + ": had " + o.Name + " killed (event " + a.Id + ").");
                Simulator.Kill(w, vs, o, a, "assassinated aged " + o.AgeYears);
                return;
            }
            if (found && uExec < p.AssassinExecute)
            {
                a.Detail = "failed and was executed";
                ev.Detail = "failed and was executed";
                Simulator.Kill(w, s, ch, a, "executed aged " + ch.AgeYears);
                return;
            }
            a.Detail = "failed";
            ev.Detail = found ? "failed, and was found out" : "failed";
        }

        private static void Defect(World w, Character ch, Settlement s, int target, WorldEvent ev, double uCaught, double uYears)
        {
            var p = w.Params;
            var pol = PolitySystem.Of(w, s);
            var o = target > 0 && target <= w.Settlements.Count ? w.Settlements[target - 1] : null;
            if (pol == null || o == null || !o.Alive || o.PolityId <= 0 || o.PolityId == pol.Id) { ev.Detail = "found nowhere to go"; return; }
            ev.Polity = o.PolityId; ev.OtherParty = o.Id;
            var war = WarSystem.Of(w, pol);
            bool enemy = war != null && (war.Attacker == o.PolityId || war.Defender == o.PolityId);
            if (pol.Ruler > 0 && w.CharacterById(pol.Ruler).Alive && pol.Ruler != ch.Id) RelationSystem.Change(w, w.CharacterById(pol.Ruler), ch, -p.DefectOpinion, ev.Id, false);
            if (uCaught < p.DefectCaught * pol.Legitimacy)
            {
                ev.Detail = "was caught";
                Punish(w, s, ch, ev, 1, uYears, false);
                return;
            }
            MoveTo(w, ch, s, o);
            ev.Detail = enemy ? "went over to the enemy" : "went over to a neighbouring polity";
            ch.Biography.Add("Season " + w.Season + ": " + ev.Detail + " at settlement " + o.Id + " (event " + ev.Id + ").");
        }

        // ================= helpers =================

        /// <summary>Each spring, before decisions: pressures fade (PressureKeep a year).</summary>
        public static void Decay(World w)
        {
            double k = w.Params.PressureKeep;
            foreach (var pol in w.Polities)
            {
                pol.CoupPlot *= k; if (pol.CoupPlot < 0.01) { pol.CoupPlot = 0; pol.Plotter = -1; }
                pol.Support *= k; pol.LawUrgeStrength *= k; if (pol.LawUrgeStrength < 0.01) pol.LawUrge = null;
                if (pol.WarUrge.Count > 0)
                {
                    var keys = new List<int>(pol.WarUrge.Keys); keys.Sort();
                    foreach (var key in keys) { double v = pol.WarUrge[key] * k; if (v < 0.01) pol.WarUrge.Remove(key); else pol.WarUrge[key] = v; }
                }
            }
            foreach (var s in w.Settlements)
            {
                s.Agitation *= k; s.Zeal *= k; s.PreachStrength *= k;
                if (s.PreachStrength < 0.01) { s.PreachStrength = 0; s.PreachIdea = 0; }
            }
        }

        private static Character ValidCharacter(World w, int id) { return id > 0 && id <= w.Characters.Count ? w.CharacterById(id) : null; }

        /// <summary>A character's personality z-score on an axis against their home cohort (as MindSystem.Fit).</summary>
        private static double Z(World w, Character ch, Settlement s, int axis)
        {
            var c = s.Main(Math.Max(0, Math.Min(s.BandCount - 1, ch.AgeYears / AgeBands.Width)));
            var eff = ch.EffectiveAxes(w.Defs);
            return Math.Max(-3, Math.Min(3, c.AxisZ(axis, eff[axis])));
        }

        private static double GrudgeAgainst(Character ch, GrudgeTarget kind, int target)
        {
            double best = 0;
            foreach (var g in ch.Grudges) if (g.Kind == kind && g.Target == target && g.Strength > best) best = g.Strength;
            return best;
        }

        private static int ActiveClients(World w, Character ch)
        {
            int n = 0;
            foreach (int id in ch.Clients) { var c = w.CharacterById(id); if (c.Alive && c.PatronId == ch.Id) n++; }
            return n;
        }

        /// <summary>Active followers and friends (opinion >= 0.5) in the same town.</summary>
        private static int Backers(World w, Character ch)
        {
            int n = 0;
            foreach (int id in ch.Clients) { var c = w.CharacterById(id); if (c.Status == CharacterStatus.Active && c.Settlement == ch.Settlement && c.PatronId == ch.Id) n++; }
            foreach (var r in ch.Relations)
            {
                if (r.Opinion < 0.5 || (r.Bonds & Bond.Client) != 0) continue;
                var o = w.CharacterById(r.Other);
                if (o.Status == CharacterStatus.Active && o.Settlement == ch.Settlement) n++;
            }
            return n;
        }

        private static bool Reachable(World w, Settlement s, int other)
        {
            if (other == s.Id) return true;
            foreach (var (o, _) in Links.Neighbours(w, s)) if (o.Id == other) return true;
            return false;
        }

        /// <summary>Notables here and in linked towns.</summary>
        private static IEnumerable<Character> InReach(World w, Settlement s)
        {
            foreach (var c in s.Notables) yield return c;
            foreach (var (o, _) in Links.Neighbours(w, s))
                foreach (var c in o.Notables) yield return c;
        }

        private static void AddEnmity(World w, int from, int to, double v)
        {
            // Same key as WarSystem's (from x 1,000,000 + to); WarSystem.AddEnmity is private.
            long key = (long)from * 1_000_000 + to;
            w.Enmity[key] = WarSystem.Enmity(w, from, to) + v;
        }

        /// <summary>A notable moves to another town (settlers, defectors): the town lists, and the posts that tie them
        /// to the old one (a faction they lead, a war's command, a plot, a council's lead).</summary>
        internal static void MoveTo(World w, Character ch, Settlement from, Settlement to)
        {
            from.Notables.Remove(ch);
            to.Notables.Add(ch);
            ch.Settlement = to.Id;
            var faction = Groups.LeadersFaction(w, ch);
            if (faction != null)
            {
                faction.LeaderId = -1;
                foreach (var bid in faction.Branches) if (w.Groups[bid].LeaderId == ch.Id) w.Groups[bid].LeaderId = -1;
            }
            foreach (var war in w.Wars)
            {
                if (war.Ended) continue;
                if (war.AttackerGeneral == ch.Id) war.AttackerGeneral = -1;
                if (war.DefenderGeneral == ch.Id) war.DefenderGeneral = -1;
            }
            foreach (var pol in w.Polities)
            {
                if (pol.Plotter == ch.Id) { pol.Plotter = -1; pol.PlotEvent = 0; }
                if (pol.Ruler == ch.Id && pol.Government == Government.Council) pol.Ruler = -1;
            }
        }

        /// <summary>A plotter or defector caught. Not a Suppression event (those follow riots): the decision itself is
        /// the record; an execution's Death event cites it, and so does the prisoner's biography. Plotters are executed
        /// with chance ExecutionShare, else (and defectors always) imprisoned PrisonYearsMin..Max years.</summary>
        private static void Punish(World w, Settlement s, Character ch, WorldEvent decision, double uExec, double uYears, bool mayExecute)
        {
            var p = w.Params;
            if (mayExecute && uExec < p.ExecutionShare)
            {
                PolitySystem.Suppressed(w, s, true);
                Simulator.Kill(w, s, ch, decision, "executed aged " + ch.AgeYears);
                return;
            }
            int years = Math.Min(p.PrisonYearsMax, p.PrisonYearsMin + (int)Math.Floor(uYears * (p.PrisonYearsMax - p.PrisonYearsMin + 1)));
            ch.Status = CharacterStatus.Imprisoned;
            ch.ReleaseSeason = w.Season + 4 * years;
            ch.Biography.Add("Season " + w.Season + ": imprisoned for " + years + " years (event " + decision.Id + ").");
        }
    }
}
