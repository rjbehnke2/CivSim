using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;

namespace CivSim.Core.Simulation
{
    /// <summary>What a rule weighed when it decided something (WorldEvent.Weighed). Kept in snapshots by number: only
    /// append.</summary>
    public enum WeighedKind
    {
        /// <summary>War: the declarer's strength over the other's (Size); its ruler's (A) warlike temper; want at home;
        /// the two courts' rival faiths (A its own, B the other's); rival temples along the border; old enmity; the
        /// other's embargo; its market town (A); its deposit (B) of a good (A) the declarer is short of; notables urging it.</summary>
        Strength, Temper, Want, RivalFaith, BorderFaith, Enmity, Embargo, Market, Lack, Urging,
        /// <summary>Breaking away: how angry the town was; how little its realm was trusted (Size: its legitimacy); and
        /// what fed the anger then: a conquest (A: its event), hunger, fear, persecution, taxes and levies, war, envy of the rich, agitators.</summary>
        Anger, Mistrust, Conquered, Hunger, Fear, Persecution, Taxes, WarWeary, Envy, Agitators,
        /// <summary>Joining: the ruler's (A) reach; a shared faith (A); trade with the realm; raids; trust in the realm.</summary>
        Reach, SharedFaith, Trade, Raids, Trust,
        /// <summary>Famine: the last harvest against a year's need; how the weather changed that harvest (a factor); worn
        /// soil (its quality); a raid or a sack (A: its event) that took food within the year.</summary>
        Harvest, Weather, Soil, Looted,
        /// <summary>A realm breaking apart (with Mistrust): the heirs passed over (A: how many) or, without any, strong rivals (A);
        /// other faiths than its court's (Size: the share of its people); ways grown apart; towns lately conquered (Size: the
        /// share, A: how many); its size (A: its towns).</summary>
        Heirs, Rivals, OtherFaiths, OtherWays, Conquests, Overgrown,
    }

    /// <summary>One thing a rule weighed: how much (Size: a ratio, a share or the raise in the chance, by kind) and what it was about
    /// (A, B: ids by kind; 0 if none).</summary>
    public struct WeighedReason
    {
        public WeighedKind Kind;
        public double Size;
        public int A, B;
    }

    /// <summary>Gathers the reasons, the heaviest first. Pure reading: nothing here changes the world or draws a number,
    /// so games under any rules may record them.</summary>
    internal sealed class Weighing
    {
        private readonly List<(WeighedReason reason, double weight)> _list = new List<(WeighedReason, double)>();

        /// <summary>weight: how much it moved the decision, only to order them.</summary>
        public void Add(WeighedKind kind, double size, double weight, int a = 0, int b = 0)
        {
            int i = _list.Count;
            while (i > 0 && _list[i - 1].weight < weight) i--;
            _list.Insert(i, (new WeighedReason { Kind = kind, Size = size, A = a, B = b }, weight));
        }

        public WeighedReason[] Result()
        {
            if (_list.Count == 0) return null;
            var r = new WeighedReason[_list.Count];
            for (int i = 0; i < r.Length; i++) r[i] = _list[i].reason;
            return r;
        }
    }

    public static partial class WarSystem
    {
        /// <summary>A term that raised the chance of war by less than this is not worth telling.</summary>
        internal const double Telling = 0.1;

        /// <summary>What Step weighed when a went to war on b: every term that raised the chance by a tenth or more, and
        /// the strengths whatever they were.</summary>
        internal static WeighedReason[] Weigh(World w, Polity a, Polity b, double sa, double sb)
        {
            var p = w.Params;
            var r = new Weighing();
            r.Add(WeighedKind.Strength, Math.Min(99, sa / Math.Max(1e-9, sb)), Math.Pow(2 * sa / (sa + sb + 1e-9), p.WarOpportunity) - 1);
            double calm = a.Government == Government.Council ? p.WarCouncil : a.Government == Government.Theocracy ? p.WarTheocracy : 1;
            double temper = Temperament(w, a) / calm - 1;
            if (temper >= Telling) r.Add(WeighedKind.Temper, temper, temper, a.Ruler);
            double want = p.WarScarcity * Scarcity(w, a);
            if (want >= Telling) r.Add(WeighedKind.Want, want, want);
            double faith = p.WarFaith * FaithFeud(w, a, b);
            if (faith >= Telling)
            {
                int fa = PolitySystem.FaithOf(w, a), fb = PolitySystem.FaithOf(w, b);
                bool courts = fa != 0 && fb != 0 && fa != fb && w.IdeaById(fa).Temples > 0 && w.IdeaById(fb).Temples > 0;
                if (courts) r.Add(WeighedKind.RivalFaith, faith, faith, fa, fb); else r.Add(WeighedKind.BorderFaith, faith, faith);
            }
            double enmity = p.WarEnmity * Math.Min(p.EnmityCap, Enmity(w, a.Id, b.Id));
            if (enmity >= Telling) r.Add(WeighedKind.Enmity, enmity, enmity);
            double lure = p.WarTrade * TradeSystem.TradeLure(w, a, b, out int town, out int good, out bool embargo);
            if (lure >= Telling)
            {
                if (embargo) r.Add(WeighedKind.Embargo, lure, lure);
                if (town > 0 && good >= 0) r.Add(WeighedKind.Lack, lure, lure, good, town);
                if (town > 0 && w.Settlements[town - 1].Market) r.Add(WeighedKind.Market, lure, lure, town);
            }
            double urge = p.WarUrgeWeight * (a.WarUrge.TryGetValue(b.Id, out var u) ? u : 0);
            if (urge >= Telling) r.Add(WeighedKind.Urging, urge, urge);
            return r.Result();
        }
    }

    public static partial class PolitySystem
    {
        /// <summary>What Secede weighed: the anger and the realm's standing, and what was feeding that anger (the terms of
        /// the season's grievance, Simulator 4, that alone would keep up a tenth or more of it).</summary>
        internal static WeighedReason[] WeighSecession(World w, Polity pol, Settlement s, double anger)
        {
            var p = w.Params;
            var r = new Weighing();
            r.Add(WeighedKind.Anger, anger, 0);
            r.Add(WeighedKind.Mistrust, pol.Legitimacy, -1);
            // Taken by force: the anger of a conquest (ConquestGrievance) is mostly gone after three years.
            if (w.Season - s.JoinedSeason <= 12)
                for (int i = s.Recent.Count - 1; i >= 0; i--)
                    if (s.Recent[i].Type == WorldEventType.Conquest && s.Recent[i].Settlement == s.Id && s.Recent[i].Polity == pol.Id) { r.Add(WeighedKind.Conquered, p.ConquestGrievance, p.ConquestGrievance, (int)s.Recent[i].Id); break; }
            void Feed(WeighedKind k, double gain) { if (gain >= 0.1 * p.GrievanceDecay) r.Add(k, gain, gain); }
            double persecuted = 0; long adults = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b]) { persecuted += c.Count * ReligionSystem.Persecution(w, s, c); adults += c.Count; }
            Feed(WeighedKind.Hunger, p.GrievanceFromHunger * (1 - s.FoodSatisfaction));
            Feed(WeighedKind.Fear, p.GrievanceFromInsecurity * (1 - s.Safety));
            Feed(WeighedKind.Persecution, adults > 0 ? persecuted / adults : 0);
            Feed(WeighedKind.Taxes, s.PolityBurden);
            Feed(WeighedKind.WarWeary, s.WarBurden);
            Feed(WeighedKind.Envy, p.InequalityGrievance * s.Inequality);
            Feed(WeighedKind.Agitators, s.Agitation);
            return r.Result();
        }

        /// <summary>What Join weighed when s joined pol through its member via: the terms that raised the chance by a
        /// tenth or more, and the realm's standing where it was trusted.</summary>
        internal static WeighedReason[] WeighJoining(World w, Settlement s, Polity pol, Settlement via)
        {
            var p = w.Params;
            var r = new Weighing();
            double rule = pol.Ruler > 0 ? p.AnnexRate / Math.Max(1e-9, p.JoinRate) * RulerStanding(w, pol) : 0;
            if (rule >= WarSystem.Telling) r.Add(WeighedKind.Reach, rule, rule, pol.Ruler);
            int faith = FaithOf(w, pol);
            if (s.MajorityBelief != 0 && s.MajorityBelief == faith && p.JoinFaith >= WarSystem.Telling) r.Add(WeighedKind.SharedFaith, p.JoinFaith, p.JoinFaith, faith);
            double trade = p.JoinTrade * TradeShare(w, s, via), raids = p.JoinThreat * Math.Min(1, s.RaidMemory);
            if (trade >= WarSystem.Telling) r.Add(WeighedKind.Trade, trade, trade, via.Id);
            if (raids >= WarSystem.Telling) r.Add(WeighedKind.Raids, raids, raids);
            if (pol.Legitimacy > 0.5) r.Add(WeighedKind.Trust, pol.Legitimacy, 0);
            return r.Result();
        }

        /// <summary>How much two neighbours traded over the year (0..1), as Join weighs it.</summary>
        private static double TradeShare(World w, Settlement s, Settlement o)
        {
            var p = w.Params;
            return Math.Min(1, (o.FoodTradedYear + o.GoodsTradedYear + s.FoodTradedYear + s.GoodsTradedYear) / Math.Max(1, 0.1 * (Simulator.AnnualConsumption(s, p) + Simulator.AnnualConsumption(o, p))));
        }
    }

    /// <summary>What lay behind a famine when it began.</summary>
    internal static class Hunger
    {
        internal static WeighedReason[] Weigh(World w, Settlement s)
        {
            var r = new Weighing();
            double need = Simulator.AnnualConsumption(s, w.Params), harvest = need > 0 ? s.LastHarvest / need : 1;
            if (s.LastHarvest > 0) r.Add(WeighedKind.Harvest, harvest, 1); // enough or not: stores can still run out
            if (s.LastHarvest > 0 && harvest < 1)
            {
                if (s.HarvestWeather > 0 && s.HarvestWeather <= 0.95) r.Add(WeighedKind.Weather, s.HarvestWeather, 1 - s.HarvestWeather);
                if (s.SoilQuality <= 0.9) r.Add(WeighedKind.Soil, s.SoilQuality, 1 - s.SoilQuality);
            }
            for (int i = s.Recent.Count - 1; i >= 0; i--)
            {
                var e = s.Recent[i];
                if (e.Settlement != s.Id || w.Season - e.Season > 4) continue;
                double loot = e.Type == WorldEventType.Raid ? w.Params.RaidLoot * e.Severity : e.Type == WorldEventType.Conquest ? w.Params.SackLoot : 0;
                if (loot >= 0.05) { r.Add(WeighedKind.Looted, loot, loot, (int)e.Id); break; }
            }
            return r.Result();
        }
    }
}
