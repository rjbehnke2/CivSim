namespace CivSim.Core.Player
{
    /// <summary>
    /// What a fate lever keeps while it waits (M14, FateLevers). None of it is saved: a replay save rebuilds it by
    /// replaying the log, and every field follows from the world and the plan.
    /// </summary>
    public sealed partial class Intervention
    {
        /// <summary>Chronicle index scanned up to for the condition (Prophecy, Contingency).</summary>
        public int Cursor;
        /// <summary>The seer (Prophecy: character id, or -1 when the seer is nameless) and their faith (idea id, or 0).</summary>
        public int Seer = -1, Faith;
        /// <summary>The polity a war or a ruler's fall is watched for (the settlement's when set), or 0.</summary>
        public int Subject;
        /// <summary>The settlement's people when set (the Growth condition).</summary>
        public long BasePopulation;
        /// <summary>0 waiting; 1 fulfilled (Prophecy) or fired (Contingency); -1 lapsed unfulfilled.</summary>
        public int Outcome;
        /// <summary>The event that met the condition (0 for growth), and what followed: the prophet's acclaim
        /// (WorldEventType.Prophet) or the contingency's own Intervention event (0 if it came to nothing).</summary>
        public ulong Trigger, OutcomeEvent;
        /// <summary>Influence held for a contingency's Then (prepaid; refunded when it fires or lapses).</summary>
        public double Reserved;
        /// <summary>Curse: misfortunes so far, and members it killed.</summary>
        public int Misfortunes, CurseDeaths;
    }

    /// <summary>M14: the chance (0..1) of what a fate or realm lever waits on or provokes: the foretold or ordered
    /// condition within the span, or (Provoke) a war between the two realms within ProvokeMemoryYears. -1 = not
    /// applicable.</summary>
    public sealed partial class Forecast
    {
        public double Chance = -1;
    }
}
