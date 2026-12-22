using System.Collections.Generic;
using CivSim.Core.Characters;

namespace CivSim.Core.Player
{
    /// <summary>The player's levers (M13), in four groups. Order is fixed: Levers.All uses it.</summary>
    public enum LeverCategory { Climate, Disease, Land, People }

    public enum LeverKind
    {
        // Climate and weather
        Drought, Bounty, HarshWinter, Flood,
        // Disease
        Plague, EasePlague,
        // Resources and land
        RevealDeposit, ExhaustDeposit, EnrichSoil, ExhaustSoil, OpenPass, ClosePass,
        // Nudging people
        Vision, Whisper, Inspire, Raise,
    }

    /// <summary>What a lever is aimed at: a settlement (and, with Radius, its neighbours), a link between two
    /// settlements, or a character.</summary>
    public enum LeverTarget { Settlement, Link, Character }

    /// <summary>
    /// One lever: its group, names, what it aims at, its base cost in influence, its subtlety (1 = looks wholly natural,
    /// like a dry year; 0 = blatant, like a vision; blatant levers cost more), the most years it may last (0 = instant),
    /// the widest radius it may reach (0 = one settlement), and whether it takes a strength.
    /// </summary>
    public sealed class LeverDef
    {
        public LeverKind Kind;
        public LeverCategory Category;
        public string Name, Description;
        public LeverTarget Target;
        public double BaseCost, Subtlety;
        public int MaxYears, MaxRadius;
    }

    /// <summary>
    /// What the player asks for. Settlement: the target (or one end of a link); Other: the link's other end; Character:
    /// for people levers. Strength 0..1; Years (0 for instant levers); Radius 0..MaxRadius (links away). People levers
    /// also take: Ambition (Vision), GrudgeKind and GrudgeTarget (Whisper: a polity or a character id), Idea (Inspire:
    /// an existing idea id, or 0 for a new one); land levers take Commodity (deposits).
    /// </summary>
    public sealed class InterventionPlan
    {
        public LeverKind Kind;
        public int Settlement, Other, Character;
        public double Strength = 0.5;
        public int Years = 1, Radius;
        public AmbitionKind Ambition;
        public GrudgeTarget GrudgeKind;
        public int GrudgeTarget, Idea, Commodity = -1;

        public InterventionPlan Clone() { return (InterventionPlan)MemberwiseClone(); }
    }

    /// <summary>An intervention made: the plan, when, until when (last season in force; = Season for instant levers),
    /// its cost, the chronicle event (WorldEventType.Intervention), the settlements it touches, and who made it.</summary>
    public sealed class Intervention
    {
        public int Id;
        public InterventionPlan Plan;
        public int Season, EndSeason;
        public double Cost;
        public ulong Event;
        public readonly List<int> Settlements = new List<int>();
        public bool ByStoryteller, Ended;
    }

    /// <summary>A rough preview of an intervention's likely effects (Forecast): expected deaths, change in famine risk
    /// (probability of a famine in the target over its span), change in mean grievance, chance of unrest (a riot), and
    /// plain notes ("bronze working may falter without tin").</summary>
    public sealed class Forecast
    {
        public double Deaths, FamineRisk, Grievance, UnrestRisk;
        public readonly List<string> Notes = new List<string>();
    }

    public enum StorytellerMode { Off, Calm, Drama, Chaos }

    /// <summary>The player's state (World.Player): influence (refills each spring), every intervention made, the
    /// storyteller's mode and own pool, and the scenario being played (null = none; Scenarios.cs).</summary>
    public sealed class PlayerState
    {
        public double Influence, InfluenceMax;
        public readonly List<Intervention> Interventions = new List<Intervention>();
        public StorytellerMode Storyteller = StorytellerMode.Off;
        public double StorytellerInfluence;
        public ScenarioState Scenario;
    }
}
