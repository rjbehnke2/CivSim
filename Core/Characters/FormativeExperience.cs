namespace CivSim.Core.Characters
{
    /// <summary>
    /// One cohort event that deeply marked a character in their formative years. Structured so the chronicle
    /// can link causes (EventId) and later systems (grievance, mood) can read it; Biography holds the prose.
    /// </summary>
    public sealed class FormativeExperience
    {
        public ulong EventId;
        /// <summary>Index into WorldDefs.Events.</summary>
        public int EventType;
        public int Season;
        public int AgeYears;
        public double Severity;
        /// <summary>The fraction of the cohort the event marked (p). Rarer marks are more distinctive.</summary>
        public double Exposure;
        /// <summary>The conqueror, the taxing polity... -1 when not applicable. Basis for future grievances.</summary>
        public int OtherParty = -1;
        /// <summary>Shift applied to base axes by this event, in absolute axis units.</summary>
        public double[] AxisShift;
        /// <summary>Shift applied to skill levels by this event (before clamping), in skill points.</summary>
        public double[] SkillShift;
        /// <summary>Trait odds multiplier this event applied (normalized; 1 = none).</summary>
        public double[] TraitFactor;
        /// <summary>True if this experience was chosen for the biography text.</summary>
        public bool InBiography;
    }
}
