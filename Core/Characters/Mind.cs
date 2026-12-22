using System.Collections.Generic;
using CivSim.Core.Definitions;

namespace CivSim.Core.Characters
{
    /// <summary>What a notable needs (M12), each 0 (unmet) .. 1 (met).</summary>
    public enum Need { Safety, Wealth, Status, Belonging }

    /// <summary>A notable's life goal (M12), picked from personality, role and memory, pursued for years.</summary>
    public enum AmbitionKind { None, Power, Wealth, Faith, Revenge, Glory, Protect }

    public enum ActionCategory { Political, Economic, Faith, War }

    /// <summary>What a notable can do with a decision (M12). Order is fixed: Actions.All uses it.</summary>
    public enum ActionKind
    {
        // Political
        PlotCoup, SeekPower, PushLaw, RallyUnrest, BackRuler, Marry, Recruit,
        // Economic
        Invest, LeadSettlers, FundTemple, Hoard, GiveAlms,
        // Faith and ideas
        Preach, FoundFaith, Persecute, Convert,
        // War and violence
        UrgeWar, LeadRaid, Assassinate, Defect,
    }

    /// <summary>
    /// One action and how it suits a character: AxisWeights (personality, per axis, applied to the character's axis
    /// z-scores against their home cohort), TraitBonus (per trait index), AmbitionFit (per AmbitionKind), NeedFit (per
    /// Need: how much doing it serves that need when unmet), Risk (chance-weighted danger to the actor, 0..1) and
    /// MoodBias (positive: more likely in a bad mood). The situational value (is there a target, how good is the
    /// chance) comes from ActionSystem.Evaluate.
    /// </summary>
    public sealed class ActionDef
    {
        public ActionKind Kind;
        public ActionCategory Category;
        /// <summary>Past-tense verb phrase for the chronicle ("plotted against the ruler").</summary>
        public string Verb;
        public double[] AxisWeights = new double[6];
        public double[] TraitBonus = new double[8];
        public double[] AmbitionFit = new double[7];
        public double[] NeedFit = new double[4];
        public double Risk, MoodBias;
    }

    public static class Actions
    {
        public const int Count = 20;
        public static readonly ActionDef[] All = Build();

        public static ActionDef Of(ActionKind k) { return All[(int)k]; }

        private static ActionDef A(ActionKind k, ActionCategory c, string verb, double risk, double mood)
        {
            return new ActionDef { Kind = k, Category = c, Verb = verb, Risk = risk, MoodBias = mood };
        }

        private static ActionDef[] Build()
        {
            const int Amb = DefaultDefs.Ambition, Emp = DefaultDefs.Empathy, Orth = DefaultDefs.Orthodoxy, Cur = DefaultDefs.Curiosity, Agg = DefaultDefs.Aggression, Pat = DefaultDefs.Patience;
            const int Zealot = DefaultDefs.Zealot, Visionary = DefaultDefs.Visionary, Defiant = DefaultDefs.Defiant, Kind = DefaultDefs.Kind, Cruel = DefaultDefs.Cruel, Brave = DefaultDefs.Brave, Craven = DefaultDefs.Craven, Hoarder = DefaultDefs.Hoarder;
            int P = (int)AmbitionKind.Power, W = (int)AmbitionKind.Wealth, F = (int)AmbitionKind.Faith, R = (int)AmbitionKind.Revenge, G = (int)AmbitionKind.Glory, Pr = (int)AmbitionKind.Protect;
            int Sa = (int)Need.Safety, We = (int)Need.Wealth, St = (int)Need.Status, Be = (int)Need.Belonging;
            var a = new ActionDef[Count];
            ActionDef d;

            d = a[(int)ActionKind.PlotCoup] = A(ActionKind.PlotCoup, ActionCategory.Political, "plotted against the ruler", 0.4, 0.5);
            d.AxisWeights[Amb] = 1.0; d.AxisWeights[Agg] = 0.5; d.AxisWeights[Pat] = -0.3; d.TraitBonus[Defiant] = 0.5; d.TraitBonus[Craven] = -0.8;
            d.AmbitionFit[P] = 1.0; d.AmbitionFit[R] = 0.6; d.NeedFit[St] = 0.6;

            d = a[(int)ActionKind.SeekPower] = A(ActionKind.SeekPower, ActionCategory.Political, "sought power", 0.1, 0.1);
            d.AxisWeights[Amb] = 1.0; d.AxisWeights[Pat] = 0.3; d.AmbitionFit[P] = 1.0; d.AmbitionFit[W] = 0.3; d.NeedFit[St] = 0.8;

            d = a[(int)ActionKind.PushLaw] = A(ActionKind.PushLaw, ActionCategory.Political, "pressed for a law", 0.05, 0.0);
            d.AxisWeights[Amb] = 0.3; d.AxisWeights[Emp] = 0.3; d.AxisWeights[Pat] = 0.3; d.AmbitionFit[Pr] = 0.8; d.AmbitionFit[W] = 0.5; d.AmbitionFit[F] = 0.4; d.NeedFit[Sa] = 0.4;

            d = a[(int)ActionKind.RallyUnrest] = A(ActionKind.RallyUnrest, ActionCategory.Political, "stirred up the people", 0.25, 0.8);
            d.AxisWeights[Agg] = 0.8; d.AxisWeights[Amb] = 0.4; d.AxisWeights[Pat] = -0.6; d.TraitBonus[Defiant] = 0.8;
            d.AmbitionFit[P] = 0.6; d.AmbitionFit[R] = 0.5; d.NeedFit[St] = 0.4;

            d = a[(int)ActionKind.BackRuler] = A(ActionKind.BackRuler, ActionCategory.Political, "backed the ruler", 0.0, -0.5);
            d.AxisWeights[Pat] = 0.6; d.AxisWeights[Orth] = 0.4; d.AxisWeights[Agg] = -0.3; d.AmbitionFit[Pr] = 0.5; d.AmbitionFit[W] = 0.3; d.NeedFit[Sa] = 0.6; d.NeedFit[Be] = 0.5;

            d = a[(int)ActionKind.Marry] = A(ActionKind.Marry, ActionCategory.Political, "married into another house", 0.0, -0.2);
            d.AxisWeights[Amb] = 0.4; d.AxisWeights[Pat] = 0.4; d.AxisWeights[Emp] = 0.2; d.AmbitionFit[P] = 0.5; d.AmbitionFit[W] = 0.5; d.NeedFit[Be] = 0.8; d.NeedFit[St] = 0.3;

            d = a[(int)ActionKind.Recruit] = A(ActionKind.Recruit, ActionCategory.Political, "gathered followers", 0.0, 0.0);
            d.AxisWeights[Amb] = 0.8; d.AxisWeights[Emp] = 0.2; d.AmbitionFit[P] = 0.8; d.AmbitionFit[G] = 0.4; d.AmbitionFit[R] = 0.3; d.NeedFit[St] = 0.6; d.NeedFit[Sa] = 0.3;

            d = a[(int)ActionKind.Invest] = A(ActionKind.Invest, ActionCategory.Economic, "invested in a trade venture", 0.1, -0.1);
            d.AxisWeights[Amb] = 0.5; d.AxisWeights[Cur] = 0.4; d.AxisWeights[Pat] = 0.3; d.TraitBonus[Hoarder] = 0.3; d.AmbitionFit[W] = 1.0; d.NeedFit[We] = 1.0;

            d = a[(int)ActionKind.LeadSettlers] = A(ActionKind.LeadSettlers, ActionCategory.Economic, "led settlers to found a new town", 0.2, 0.3);
            d.AxisWeights[Cur] = 0.6; d.AxisWeights[Amb] = 0.5; d.TraitBonus[Brave] = 0.4; d.AmbitionFit[P] = 0.4; d.AmbitionFit[W] = 0.3; d.AmbitionFit[Pr] = 0.3; d.NeedFit[St] = 0.4; d.NeedFit[Sa] = 0.3;

            d = a[(int)ActionKind.FundTemple] = A(ActionKind.FundTemple, ActionCategory.Economic, "endowed the temple", 0.0, -0.3);
            d.AxisWeights[Orth] = 0.8; d.AxisWeights[Emp] = 0.2; d.TraitBonus[Zealot] = 0.6; d.TraitBonus[Hoarder] = -0.5; d.AmbitionFit[F] = 1.0; d.NeedFit[Be] = 0.6; d.NeedFit[St] = 0.3;

            d = a[(int)ActionKind.Hoard] = A(ActionKind.Hoard, ActionCategory.Economic, "hoarded wealth", 0.05, 0.2);
            d.AxisWeights[Emp] = -0.6; d.AxisWeights[Amb] = 0.3; d.TraitBonus[Hoarder] = 1.2; d.TraitBonus[Kind] = -0.6; d.AmbitionFit[W] = 0.7; d.NeedFit[We] = 0.8; d.NeedFit[Sa] = 0.3;

            d = a[(int)ActionKind.GiveAlms] = A(ActionKind.GiveAlms, ActionCategory.Economic, "gave to the poor", 0.0, -0.4);
            d.AxisWeights[Emp] = 1.0; d.TraitBonus[Kind] = 1.0; d.TraitBonus[Hoarder] = -1.0; d.TraitBonus[Cruel] = -0.8; d.AmbitionFit[Pr] = 1.0; d.AmbitionFit[F] = 0.4; d.NeedFit[Be] = 0.6; d.NeedFit[St] = 0.3;

            d = a[(int)ActionKind.Preach] = A(ActionKind.Preach, ActionCategory.Faith, "preached the faith", 0.05, 0.0);
            d.AxisWeights[Orth] = 0.7; d.AxisWeights[Amb] = 0.2; d.TraitBonus[Zealot] = 1.0; d.AmbitionFit[F] = 1.0; d.NeedFit[Be] = 0.5; d.NeedFit[St] = 0.3;

            d = a[(int)ActionKind.FoundFaith] = A(ActionKind.FoundFaith, ActionCategory.Faith, "taught a new way", 0.1, 0.3);
            d.AxisWeights[Cur] = 0.8; d.AxisWeights[Orth] = -0.5; d.TraitBonus[Visionary] = 1.2; d.AmbitionFit[F] = 0.8; d.AmbitionFit[P] = 0.3; d.NeedFit[St] = 0.5; d.NeedFit[Be] = 0.3;

            d = a[(int)ActionKind.Persecute] = A(ActionKind.Persecute, ActionCategory.Faith, "persecuted unbelievers", 0.1, 0.4);
            d.AxisWeights[Orth] = 0.8; d.AxisWeights[Emp] = -0.6; d.AxisWeights[Agg] = 0.4; d.TraitBonus[Zealot] = 0.8; d.TraitBonus[Cruel] = 0.8; d.TraitBonus[Kind] = -0.8;
            d.AmbitionFit[F] = 0.7; d.AmbitionFit[R] = 0.3; d.NeedFit[Be] = 0.4;

            d = a[(int)ActionKind.Convert] = A(ActionKind.Convert, ActionCategory.Faith, "took up the faith of their neighbours", 0.0, 0.2);
            d.AxisWeights[Orth] = -0.6; d.AxisWeights[Cur] = 0.3; d.AmbitionFit[P] = 0.3; d.AmbitionFit[W] = 0.3; d.NeedFit[Be] = 1.0; d.NeedFit[Sa] = 0.3;

            d = a[(int)ActionKind.UrgeWar] = A(ActionKind.UrgeWar, ActionCategory.War, "urged war", 0.1, 0.4);
            d.AxisWeights[Agg] = 1.0; d.AxisWeights[Amb] = 0.4; d.AxisWeights[Emp] = -0.3; d.TraitBonus[Brave] = 0.4; d.TraitBonus[Craven] = -0.6;
            d.AmbitionFit[G] = 1.0; d.AmbitionFit[R] = 1.0; d.AmbitionFit[P] = 0.4; d.AmbitionFit[F] = 0.3; d.NeedFit[St] = 0.4;

            d = a[(int)ActionKind.LeadRaid] = A(ActionKind.LeadRaid, ActionCategory.War, "led a raid", 0.35, 0.6);
            d.AxisWeights[Agg] = 1.0; d.AxisWeights[Emp] = -0.4; d.TraitBonus[Brave] = 0.6; d.TraitBonus[Cruel] = 0.4; d.TraitBonus[Craven] = -0.8;
            d.AmbitionFit[G] = 0.8; d.AmbitionFit[R] = 0.7; d.AmbitionFit[W] = 0.4; d.NeedFit[We] = 0.6; d.NeedFit[St] = 0.4;

            d = a[(int)ActionKind.Assassinate] = A(ActionKind.Assassinate, ActionCategory.War, "had a rival killed", 0.5, 0.8);
            d.AxisWeights[Agg] = 0.6; d.AxisWeights[Emp] = -1.0; d.AxisWeights[Amb] = 0.6; d.TraitBonus[Cruel] = 1.2; d.TraitBonus[Kind] = -1.2;
            d.AmbitionFit[R] = 1.0; d.AmbitionFit[P] = 0.6; d.NeedFit[Sa] = 0.5; d.NeedFit[St] = 0.3;

            d = a[(int)ActionKind.Defect] = A(ActionKind.Defect, ActionCategory.War, "went over to the other side", 0.3, 1.0);
            d.AxisWeights[Amb] = 0.6; d.AxisWeights[Orth] = -0.4; d.AxisWeights[Pat] = -0.3; d.TraitBonus[Craven] = 0.5;
            d.AmbitionFit[P] = 0.5; d.AmbitionFit[R] = 0.5; d.AmbitionFit[W] = 0.3; d.NeedFit[Sa] = 0.8; d.NeedFit[Be] = 0.4;
            return a;
        }
    }

    /// <summary>A grudge (M12): an old wrong a character remembers, against a polity, another character or a raider
    /// band, with its strength (0..1, fading) and the event behind it.</summary>
    public enum GrudgeTarget { Polity, Character, Raiders }

    public sealed class Grudge
    {
        public GrudgeTarget Kind;
        public int Target;
        public double Strength;
        public ulong Cause;
        public int Since;
    }

    /// <summary>Kinds of tie between two characters (flags; a pair can be kin and rivals).</summary>
    [System.Flags]
    public enum Bond { None = 0, Kin = 1, Spouse = 2, Friend = 4, Rival = 8, Patron = 16, Client = 32 }

    /// <summary>A character's tie to another (M12, lazy: created when they first meet or are linked). Opinion -1..1;
    /// Bonds from this character's side (Patron = the other is my patron; Client = the other is my client).</summary>
    public sealed class Relation
    {
        public int Other;
        public double Opinion;
        public Bond Bonds;
        public int Since, LastSeason;
        /// <summary>The event that made or last changed the tie (0 = none).</summary>
        public ulong Cause;
    }
}
