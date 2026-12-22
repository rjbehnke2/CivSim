using System.Collections.Generic;
using CivSim.Core.Characters;

namespace CivSim.Core.Player
{
    /// <summary>The player's levers (M13), in four groups, and two more from M14: realms (rulers, armies, borders,
    /// omens) and fate (levers that act later or on a condition). Order is fixed.</summary>
    public enum LeverCategory { Climate, Disease, Land, People, Realm, Fate }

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
        // Realms (M14): a ruler's death, an army's mutiny, a border incident between two polities, an omen for a realm
        RulerDeath, Mutiny, Provoke, Omen,
        // Fate (M14): a prophecy bound to a condition, a curse on a house, a standing order that fires on a condition
        Prophecy, Curse, Contingency,
    }

    /// <summary>What a lever is aimed at: a settlement (and, with Radius, its neighbours), a link between two
    /// settlements, or a character.
    /// M14 adds a polity (with OtherPolity for a pair) and a house.</summary>
    public enum LeverTarget { Settlement, Link, Character, Polity, House }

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
    public sealed partial class InterventionPlan
    {
        public LeverKind Kind;
        public int Settlement, Other, Character;
        public double Strength = 0.5;
        public int Years = 1, Radius;
        public AmbitionKind Ambition;
        public GrudgeTarget GrudgeKind;
        public int GrudgeTarget, Idea, Commodity = -1;
        /// <summary>M14: the polity aimed at (realm levers; a prophecy's or curse's subject where it has one), the other
        /// polity (Provoke), the house (Curse: the founder's character id), a condition code (Prophecy, Contingency;
        /// meaning defined by FateLevers), a sign (Omen: +1 good, -1 ill), and the plan a contingency carries out.</summary>
        public int Polity, OtherPolity, House, Condition;
        public double Sign = 1;
        public InterventionPlan Then;

        public InterventionPlan Clone() { var c = (InterventionPlan)MemberwiseClone(); if (Then != null) c.Then = Then.Clone(); return c; }
    }

    /// <summary>An intervention made: the plan, when, until when (last season in force; = Season for instant levers),
    /// its cost, the chronicle event (WorldEventType.Intervention), the settlements it touches, and who made it.</summary>
    public sealed partial class Intervention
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
    public sealed partial class Forecast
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
        /// <summary>Every choice the player made, in order (M14): what a replay save holds. Apply, SetStoryteller and
        /// Scenarios.Start/Stop record here; the storyteller's own interventions and those a contingency fires do not
        /// (they follow deterministically).</summary>
        public readonly List<PlayerAction> Log = new List<PlayerAction>();
    }

    public enum PlayerActionKind { Intervene, Storyteller, StartScenario, StopScenario }

    /// <summary>One choice of the player's, made between steps at Season (before that season's Step): an intervention
    /// (Plan), a storyteller mode, or a scenario started (ScenarioId, Target) or stopped.</summary>
    public sealed class PlayerAction
    {
        public int Season;
        public PlayerActionKind Kind;
        public InterventionPlan Plan;
        public StorytellerMode Mode;
        public string ScenarioId;
        public int Target;
    }
}
