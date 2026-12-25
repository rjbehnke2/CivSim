using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

namespace CivSim.Core.Player
{
    /// <summary>
    /// Realms (M14, DESIGN 6.25), all instant, each told as a natural event and cited by what it causes:
    /// - RulerDeath (plan.Polity): the ruler falls ill and dies through the ordinary death path (Simulator.Kill, citing
    ///   the Intervention event), so the succession (which cites the death), a dispute, the heir, the end of their
    ///   ambitions and their biography follow as usual; legitimacy - RulerDeathShock x strength. Needs a living ruler.
    /// - Mutiny (plan.Character, a general in an active war): the soldiers kill their general (a Death citing the
    ///   event); the side loses its general (a new one rises at the next battle), the war score swings against it by
    ///   MutinyScore x (0.5 + strength), the realm's legitimacy falls by MutinyLegitimacy x (0.5 + strength), and the
    ///   general's town grows angrier.
    /// - Provoke (plan.Polity, plan.OtherPolity: neighbours sharing a link, not at war with each other): a border
    ///   incident. Enmity both ways + ProvokeEnmity x (0.5 + strength); war urge both ways + ProvokeUrge x (0.5 +
    ///   strength), at most 1. A truce between them is broken only at strength ProvokeTruceBar or more. War is not
    ///   forced: a declaration between them within ProvokeMemoryYears cites the incident (WarSystem.Declare asks
    ///   Incident).
    /// - Omen (plan.Polity, plan.Sign +1 or -1): legitimacy +/- (OmenBase + OmenPerStrength x strength) x (1 +
    ///   OmenFaith x the official faith's share in the capital). Ill: the coup plot rises (the capital's most standing
    ///   notable other than the ruler becomes the plotter if there is none, and a coup they lead cites the omen); good:
    ///   the plot eases and the members' adults calm.
    /// No randomness: none of them draws.
    /// </summary>
    public static class RealmLevers
    {
        public const ulong RealmStreamTag = 0x4EA1; // reserved; the realm levers take no draws

        // ---------- checks ----------

        public static bool Valid(World w, InterventionPlan plan, out string why)
        {
            why = null;
            switch (plan.Kind)
            {
                case LeverKind.RulerDeath:
                {
                    var pol = Pol(w, plan.Polity);
                    if (pol == null) { why = "no such realm"; return false; }
                    if (RulerOf(w, pol) == null) { why = Nm(w, pol) + " has no living ruler"; return false; }
                    return true;
                }
                case LeverKind.Mutiny:
                {
                    if (plan.Character <= 0 || plan.Character > w.Characters.Count) { why = "choose a general"; return false; }
                    var g = w.CharacterById(plan.Character);
                    if (g.Status != CharacterStatus.Active) { why = "they cannot be reached"; return false; }
                    if (WarOf(w, g.Id, out _) == null) { why = Story.Names.Character(w, g.Id) + " leads no army in a war"; return false; }
                    return true;
                }
                case LeverKind.Provoke:
                {
                    var a = Pol(w, plan.Polity); var b = Pol(w, plan.OtherPolity);
                    if (a == null || b == null) { why = "choose two realms"; return false; }
                    if (a.Id == b.Id) { why = "a quarrel needs two realms"; return false; }
                    if (a.Members.Count == 0 || b.Members.Count == 0) { why = "no such realm"; return false; }
                    if (!Neighbours(w, a, b)) { why = Nm(w, a) + " and " + Nm(w, b) + " share no border"; return false; }
                    if (a.AtWar > 0 && a.AtWar == b.AtWar) { why = Nm(w, a) + " and " + Nm(w, b) + " are already at war"; return false; }
                    return true;
                }
                case LeverKind.Omen:
                {
                    var pol = Pol(w, plan.Polity);
                    if (pol == null) { why = "no such realm"; return false; }
                    if (plan.Sign != 1 && plan.Sign != -1) { why = "an omen is good (+1) or ill (-1)"; return false; }
                    if (pol.Capital <= 0 || pol.Members.Count == 0) { why = Nm(w, pol) + " has no seat to see it"; return false; }
                    return true;
                }
            }
            why = "not a lever of realms"; return false;
        }

        // ---------- the intervention ----------

        public static void Begin(World w, Intervention iv, WorldEvent ev)
        {
            var p = w.Params; var plan = iv.Plan;
            double str = Clamp01(plan.Strength);
            switch (plan.Kind)
            {
                case LeverKind.RulerDeath:
                {
                    var pol = w.Polities[plan.Polity - 1];
                    var r = RulerOf(w, pol);
                    ev.CharacterId = r.Id;
                    ev.Detail = "fell ill and died";
                    pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.RulerDeathShock * str);
                    Simulator.Kill(w, w.Settlements[r.Settlement - 1], r, ev, "fell ill and died aged " + r.AgeYears);
                    break;
                }
                case LeverKind.Mutiny:
                {
                    var g = w.CharacterById(plan.Character);
                    var war = WarOf(w, g.Id, out bool attacker);
                    var side = w.Polities[(attacker ? war.Attacker : war.Defender) - 1];
                    ev.War = war.Id; ev.Polity = side.Id;
                    double k = 0.5 + str;
                    if (attacker) war.AttackerGeneral = -1; else war.DefenderGeneral = -1;
                    war.Score = Math.Max(-1, Math.Min(1, war.Score + (attacker ? -1 : 1) * p.MutinyScore * k));
                    side.Legitimacy = Math.Max(0, side.Legitimacy - p.MutinyLegitimacy * k);
                    var s = w.Settlements[g.Settlement - 1];
                    for (int b = p.AdultBandMin; b <= p.AdultBandMax && b < s.BandCount; b++)
                        foreach (var c in s.Bands[b]) c.Grievance = Math.Min(1, c.Grievance + p.MutinyGrievance * str * (1 - c.Grievance));
                    ev.Detail = "the army turned on its general";
                    Simulator.Kill(w, s, g, ev, "killed by their own soldiers aged " + g.AgeYears);
                    break;
                }
                case LeverKind.Provoke:
                {
                    var a = w.Polities[plan.Polity - 1]; var b = w.Polities[plan.OtherPolity - 1];
                    double k = 0.5 + str;
                    AddEnmity(w, a.Id, b.Id, p.ProvokeEnmity * k); AddEnmity(w, b.Id, a.Id, p.ProvokeEnmity * k);
                    AddUrge(a, b.Id, p.ProvokeUrge * k); AddUrge(b, a.Id, p.ProvokeUrge * k);
                    bool truce = WarSystem.Truce(w, a.Id, b.Id);
                    if (truce && str >= p.ProvokeTruceBar - 1e-9) { w.Truces.Remove(TruceKey(a.Id, b.Id)); ev.Detail = "the truce was broken"; }
                    else ev.Detail = truce ? "the truce held" : "a quarrel on the border";
                    break;
                }
                case LeverKind.Omen:
                {
                    var pol = w.Polities[plan.Polity - 1];
                    double d = OmenShift(w, pol, plan);
                    pol.Legitimacy = Math.Max(0, Math.Min(1, pol.Legitimacy + d));
                    if (plan.Sign < 0)
                    {
                        pol.CoupPlot = Math.Min(1, pol.CoupPlot + p.OmenPlot * str);
                        if (pol.Plotter <= 0 || !w.CharacterById(pol.Plotter).Alive)
                        {
                            var pl = Ambitious(w, pol);
                            if (pl != null) { pol.Plotter = pl.Id; pol.PlotEvent = ev.Id; }
                        }
                        ev.Detail = "read as doom";
                    }
                    else
                    {
                        pol.CoupPlot = Math.Max(0, pol.CoupPlot - p.OmenPlot * str);
                        foreach (int id in pol.Members)
                        {
                            var s = w.Settlements[id - 1];
                            for (int b = p.AdultBandMin; b <= p.AdultBandMax && b < s.BandCount; b++)
                                foreach (var c in s.Bands[b]) c.Grievance *= 1 - p.OmenCalm * str;
                            s.Agitation = Math.Min(s.Agitation, 0);
                        }
                        ev.Detail = "read as favour";
                    }
                    break;
                }
            }
        }

        public static void Step(World w, Intervention iv) { }

        public static void End(World w, Intervention iv) { }

        /// <summary>The latest border incident between two realms (either way round) within ProvokeMemoryYears, as its
        /// Intervention event id, or 0. WarSystem.Declare cites it.</summary>
        public static ulong Incident(World w, int a, int b)
        {
            var list = w.Player.Interventions;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var iv = list[i];
                if (w.Season - iv.Season > 4 * w.Params.ProvokeMemoryYears) break; // made in order: the rest are older
                if (iv.Plan.Kind != LeverKind.Provoke) continue;
                if ((iv.Plan.Polity == a && iv.Plan.OtherPolity == b) || (iv.Plan.Polity == b && iv.Plan.OtherPolity == a)) return iv.Event;
            }
            return 0;
        }

        // ---------- forecast ----------

        /// <summary>Plain notes and rough numbers (no state change, no RNG). Unset targets give an empty forecast.</summary>
        public static Forecast Forecast(World w, InterventionPlan plan)
        {
            var f = new Forecast();
            var p = w.Params;
            double str = Clamp01(plan.Strength);
            switch (plan.Kind)
            {
                case LeverKind.RulerDeath:
                {
                    var pol = Pol(w, plan.Polity);
                    var r = pol != null ? RulerOf(w, pol) : null;
                    if (r == null) return f;
                    f.Deaths = 1;
                    f.Notes.Add(Story.Names.Character(w, r.Id) + " will die");
                    switch (pol.Government)
                    {
                        case Government.Chiefdom:
                        {
                            double leg = Math.Max(0, pol.Legitimacy - p.RulerDeathShock * str);
                            double dispute = pol.Dynasty < 0 ? 1 : Math.Min(1, p.SuccessionDispute * (1 - leg));
                            f.UnrestRisk = dispute;
                            f.Notes.Add(dispute >= 0.3 ? "a succession dispute likely (about " + Pct(dispute) + "; the heir's claim is weak)"
                                : "the heir of " + Story.Names.House(w, pol.Dynasty) + " will likely rule (a dispute about " + Pct(dispute) + ")");
                            break;
                        }
                        case Government.Theocracy: f.Notes.Add("a new high priest will lead"); break;
                        default: f.Notes.Add("the council will rule without a leader for a time"); break;
                    }
                    if (w.Realism && PolitySystem.Risk(w, pol, Math.Max(0, pol.Legitimacy - p.RulerDeathShock * str)).Chance is double split && split > 0) // 6.41
                        f.Notes.Add("the realm may break apart over who rules next (about " + Pct(split) + ")");
                    if (pol.AtWar > 0) f.Notes.Add("the war may falter without them");
                    return f;
                }
                case LeverKind.Mutiny:
                {
                    if (plan.Character <= 0 || plan.Character > w.Characters.Count) return f;
                    var war = WarOf(w, plan.Character, out bool attacker);
                    if (war == null) return f;
                    f.Deaths = 1;
                    double swing = p.MutinyScore * (0.5 + str);
                    var side = w.Polities[(attacker ? war.Attacker : war.Defender) - 1];
                    f.Notes.Add(Story.Names.Character(w, plan.Character) + " will be killed by their own soldiers");
                    f.Notes.Add("the war will swing against " + Nm(w, side) + " (score " + Signed(war.Score) + " to " + Signed(Math.Max(-1, Math.Min(1, war.Score + (attacker ? -swing : swing)))) + ")");
                    f.Notes.Add("legitimacy of " + Nm(w, side) + " down about " + (p.MutinyLegitimacy * (0.5 + str)).ToString("0.00"));
                    f.Grievance = p.MutinyGrievance * str * 0.5;
                    return f;
                }
                case LeverKind.Provoke:
                {
                    var a = Pol(w, plan.Polity); var b = Pol(w, plan.OtherPolity);
                    if (a == null || b == null || a.Id == b.Id) return f;
                    int years = p.ProvokeMemoryYears;
                    double k = 0.5 + str;
                    bool truce = WarSystem.Truce(w, a.Id, b.Id), breaks = truce && str >= p.ProvokeTruceBar - 1e-9;
                    double with = WarChance(w, a, b, p.ProvokeEnmity * k, p.ProvokeUrge * k, truce && !breaks, years);
                    double without = WarChance(w, a, b, 0, 0, truce, years);
                    f.Chance = with; f.ChanceWithout = without;
                    f.Notes.Add("chance of war between them within " + years + " years about " + Pct(with) + " (" + Pct(without) + " without)");
                    if (truce) f.Notes.Add(breaks ? "the truce between them will be broken" : "the truce between them will hold (it breaks only at strength " + p.ProvokeTruceBar.ToString("0.##") + ")");
                    return f;
                }
                case LeverKind.Omen:
                {
                    var pol = Pol(w, plan.Polity);
                    if (pol == null || (plan.Sign != 1 && plan.Sign != -1)) return f;
                    double d = OmenShift(w, pol, plan);
                    f.Notes.Add("legitimacy of " + Nm(w, pol) + " " + (d >= 0 ? "up " : "down ") + Math.Abs(d).ToString("0.00") + " (now " + pol.Legitimacy.ToString("0.00") + ")");
                    int faith = PolitySystem.FaithOf(w, pol);
                    if (faith > 0) f.Notes.Add("the faithful of " + w.IdeaById(faith).Name + " will read it keenly");
                    if (plan.Sign < 0)
                    {
                        // A coup this year (PolitySystem's rule): legitimacy under the bar, and someone in the capital
                        // strong enough to lead it (its strongest rebel or general, or the plotter, whom the omen finds
                        // if there is none).
                        double leg = Math.Max(0, pol.Legitimacy + d), plot = Math.Min(1, pol.CoupPlot + p.OmenPlot * str);
                        double bar = p.CoupLegitimacy + p.PlotLegitimacy * plot;
                        var lead = CoupLeader(w, pol);
                        bool able = lead != null && lead.Standing >= p.UniteStanding * (1 - 0.5 * plot);
                        f.UnrestRisk = leg < bar && able ? Math.Min(1, p.CoupRate * lead.Standing * (1 - leg / bar) * (1 + p.PlotCoupRate * plot)) : 0;
                        f.Notes.Add(leg >= bar ? "plots may stir" : able ? "a coup becomes possible" : "a coup would need a leader of standing in the capital");
                    }
                    else { f.Grievance = -p.OmenCalm * str * 0.2; f.Notes.Add("unrest will calm"); }
                    return f;
                }
            }
            return f;
        }

        /// <summary>Chance of a war between a and b (either way) within `years`, with extra enmity and urge added now.
        /// The declaration rate follows WarSystem.Step's terms for the pair (temperament, opportunity, scarcity, faith,
        /// enmity, the trade lure, pacts and merchants holding back, urge); the first roll is this spring's, after the
        /// spring's fading (MindSystem first halves urges by PressureKeep, WarSystem first fades enmity by EnmityDecay),
        /// so the k-th roll sees enmity x EnmityDecay^(k+1) and urge x PressureKeep^(k+1). A realm at war with a third
        /// declares on no one and is declared on by no one: if either is at war now, this spring's roll is lost (wars
        /// mostly outlast a season).</summary>
        private static double WarChance(World w, Polity a, Polity b, double enmity, double urge, bool truce, int years)
        {
            var p = w.Params;
            if (!p.WarEnabled) return 0;
            double sa = WarSystem.Strength(w, a), sb = WarSystem.Strength(w, b);
            double faith = WarSystem.FaithFeud(w, a, b), faithB = WarSystem.FaithFeud(w, b, a);
            double ea0 = WarSystem.Enmity(w, a.Id, b.Id), eb0 = WarSystem.Enmity(w, b.Id, a.Id);
            double ua0 = a.WarUrge.TryGetValue(b.Id, out var x) ? x : 0, ub0 = b.WarUrge.TryGetValue(a.Id, out var y) ? y : 0;
            // The causes that don't move with the incident: faith, scarcity, the trade lure.
            double causeA = p.WarFaith * faith + p.WarScarcity * Scarcity(w, a) + p.WarTrade * TradeSystem.TradeLure(w, a, b);
            double causeB = p.WarFaith * faithB + p.WarScarcity * Scarcity(w, b) + p.WarTrade * TradeSystem.TradeLure(w, b, a);
            double peaceA = TradeSystem.PeaceFactor(w, a, b), peaceB = TradeSystem.PeaceFactor(w, b, a);
            bool busy = a.AtWar > 0 || b.AtWar > 0;
            double peaceful = 1;
            for (int t = 0; t < years; t++)
            {
                if (truce && w.Season + 4 * t < TruceUntil(w, a.Id, b.Id)) continue;
                if (t == 0 && busy) continue;
                double fe = Math.Pow(p.EnmityDecay, t + 1), fu = Math.Pow(p.PressureKeep, t + 1);
                double ra = peaceA * Rate(w, a, sa, sb, causeA, Math.Min(p.EnmityCap, (ea0 + enmity) * fe), Math.Min(1, ua0 + urge) * fu);
                double rb = peaceB * Rate(w, b, sb, sa, causeB, Math.Min(p.EnmityCap, (eb0 + enmity) * fe), Math.Min(1, ub0 + urge) * fu);
                peaceful *= (1 - Math.Min(1, ra)) * (1 - Math.Min(1, rb));
            }
            return Clamp01(1 - peaceful);
        }

        private static double Rate(World w, Polity a, double sa, double sb, double causes, double enmity, double urge)
        {
            var p = w.Params;
            if (sa <= 0) return 0;
            double opp = Math.Pow(2 * sa / (sa + sb + 1e-9), p.WarOpportunity);
            return p.WarRate * Temperament(w, a) * opp * (1 + causes + p.WarEnmity * enmity) * (1 + p.WarUrgeWeight * urge);
        }

        /// <summary>As WarSystem's scarcity: members' prosperity below WarProsperity, and their famine memory.</summary>
        private static double Scarcity(World w, Polity a)
        {
            var p = w.Params;
            double pros = 0, famine = 0; long pop = 0;
            foreach (var id in a.Members) { var s = w.Settlements[id - 1]; long n = s.Population; pros += s.Prosperity * n; famine += Math.Min(1, s.FamineMemory) * n; pop += n; }
            if (pop <= 0) return 0;
            pros /= pop; famine /= pop;
            return Math.Max(0, Math.Min(1, (p.WarProsperity - pros) / 0.3)) + famine;
        }

        /// <summary>As WarSystem's temperament: a chief's ambition and aggression; councils and theocracies calmer.</summary>
        private static double Temperament(World w, Polity a)
        {
            var p = w.Params;
            double calm = a.Government == Government.Council ? p.WarCouncil : a.Government == Government.Theocracy ? p.WarTheocracy : 1;
            if (a.Ruler <= 0 || a.Ruler > w.Characters.Count) return calm * 0.5;
            var r = w.CharacterById(a.Ruler);
            if (!r.Alive || r.BaseAxes == null) return calm * 0.5;
            var ax = r.EffectiveAxes(w.Defs);
            return calm * Math.Exp(p.WarAmbition * Math.Max(-3, Math.Min(3, (ax[DefaultDefs.Ambition] + ax[DefaultDefs.Aggression]) / 2)));
        }

        // ---------- helpers ----------

        private static double OmenShift(World w, Polity pol, InterventionPlan plan)
        {
            var p = w.Params;
            double share = 0;
            int faith = PolitySystem.FaithOf(w, pol);
            if (faith > 0 && pol.Capital > 0 && pol.Capital <= w.Settlements.Count) share = IdeaSystem.Share(w.Settlements[pol.Capital - 1], faith);
            return Math.Sign(plan.Sign) * (p.OmenBase + p.OmenPerStrength * Clamp01(plan.Strength)) * (1 + p.OmenFaith * share);
        }

        /// <summary>The living ruler of a realm, or null.</summary>
        public static Character RulerOf(World w, Polity pol)
        {
            if (pol == null || pol.Ruler <= 0 || pol.Ruler > w.Characters.Count) return null;
            var r = w.CharacterById(pol.Ruler);
            return r.Alive ? r : null;
        }

        /// <summary>The active war a character leads an army in (and which side), or null.</summary>
        public static War WarOf(World w, int general, out bool attacker)
        {
            attacker = false;
            foreach (var war in w.Wars)
            {
                if (war.Ended) continue;
                if (war.AttackerGeneral == general) { attacker = true; return war; }
                if (war.DefenderGeneral == general) return war;
            }
            return null;
        }

        /// <summary>Who would lead a coup after an ill omen (Polity's Coup): the capital's strongest active rebel or
        /// general, or the plotter if they stand higher (the realm's, if active in the capital; else the one the omen
        /// would make).</summary>
        private static Character CoupLeader(World w, Polity pol)
        {
            if (pol.Capital <= 0 || pol.Capital > w.Settlements.Count) return null;
            var cap = w.Settlements[pol.Capital - 1];
            Character best = null;
            foreach (var n in cap.Notables)
                if (n.Status == CharacterStatus.Active && (n.Role == CharacterRole.Rebel || n.Role == CharacterRole.General) && (best == null || n.Standing > best.Standing)) best = n;
            Character pl = pol.Plotter > 0 && w.CharacterById(pol.Plotter).Alive ? w.CharacterById(pol.Plotter) : Ambitious(w, pol);
            if (pl != null && pl.Status == CharacterStatus.Active && pl.Settlement == cap.Id && pl.Id != pol.Ruler && (best == null || pl.Standing > best.Standing)) best = pl;
            return best;
        }

        /// <summary>The most standing active notable of the capital who is not the ruler (a plotter for an ill omen).</summary>
        private static Character Ambitious(World w, Polity pol)
        {
            if (pol.Capital <= 0 || pol.Capital > w.Settlements.Count) return null;
            Character best = null;
            foreach (var c in w.Settlements[pol.Capital - 1].Notables)
                if (c.Status == CharacterStatus.Active && c.Id != pol.Ruler && (best == null || c.Standing > best.Standing)) best = c;
            return best;
        }

        private static bool Neighbours(World w, Polity a, Polity b)
        {
            foreach (var o in WarSystem.Neighbours(w, a)) if (o.Id == b.Id) return true;
            return false;
        }

        private static Polity Pol(World w, int id) { return id > 0 && id <= w.Polities.Count && !w.Polities[id - 1].Ended ? w.Polities[id - 1] : null; }
        private static long TruceKey(int a, int b) { return (long)Math.Min(a, b) * 1_000_000 + Math.Max(a, b); }
        private static int TruceUntil(World w, int a, int b) { return w.Truces.TryGetValue(TruceKey(a, b), out var u) ? u : int.MinValue; }
        private static void AddEnmity(World w, int from, int to, double v) { long k = (long)from * 1_000_000 + to; w.Enmity[k] = WarSystem.Enmity(w, from, to) + v; }
        private static void AddUrge(Polity pol, int target, double v) { pol.WarUrge.TryGetValue(target, out var cur); pol.WarUrge[target] = Math.Min(1, cur + v); }
        private static string Nm(World w, Polity pol) { return Story.Names.Polity(w, pol.Id); }
        private static string Pct(double x) { return (100 * x).ToString("F0") + "%"; }
        private static string Signed(double x) { return (x >= 0 ? "+" : "") + x.ToString("0.00"); }
        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
