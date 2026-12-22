namespace CivSim.Core.Simulation
{
    /// <summary>Relationship parameters (M12, section 6.23): meetings, opinion, friends and rivals, kin, marriage,
    /// feuds and patronage (RelationSystem).</summary>
    public sealed partial class SimParams
    {
        public bool RelationsEnabled = true;

        // ---- Opinion ----
        /// <summary>Opinion at which two characters count as friends (above) or rivals (below minus this). A bond ends
        /// only when the pair's mean opinion falls back BondHysteresis inside the bar (friends below 0.5 - 0.2).</summary>
        public double FriendOpinion = 0.5, BondHysteresis = 0.2;
        /// <summary>Personality fit, the baseline an opinion drifts to: FitAxis x (FitAxisMean - mean absolute
        /// difference of the two characters' effective axes; two notables differ by about 1.2 at the median), FitFaith for
        /// sharing a belief, minus FaithClash for holding only different beliefs, minus TraitClash per clashing trait
        /// pair (kind and cruel, brave and craven, zealot and visionary), plus TraitShare per trait both hold.</summary>
        public double FitAxis = 0.4, FitAxisMean = 1.2, FitFaith = 0.2, FaithClash = 0.15, TraitClash = 0.2, TraitShare = 0.05;
        /// <summary>Competing ambitions (same ambition and target, e.g. revenge on one character) push the baseline down
        /// by AmbitionClash; two seekers of power in one polity by PowerClash.</summary>
        public double AmbitionClash = 0.35, PowerClash = 0.25;
        /// <summary>Baseline warmth for kin (KinWarmth; a spouse another SpouseWarmth) and between patron and client.</summary>
        public double KinWarmth = 0.35, SpouseWarmth = 0.15, PatronWarmth = 0.15;
        /// <summary>First meeting: a Gaussian "chemistry" of std Chemistry on top of the baseline (one draw per pair).</summary>
        public double Chemistry = 0.2;
        /// <summary>Yearly drift of an opinion toward its baseline: DriftDown when above it, DriftUp when below (old
        /// wrongs fade more slowly than old favours).</summary>
        public double DriftDown = 0.12, DriftUp = 0.05;

        // ---- Meetings ----
        /// <summary>Notables of one settlement who meet each year (the strongest; caps pairs per town), and the standing
        /// a member town's notable needs to attend the ruler's court.</summary>
        public int TownMeetCap = 8;
        public double CourtStanding = 0.3;
        /// <summary>At most this many ties per character; past it the weakest tie to the dead or long unseen (else the
        /// weakest plain tie) is dropped. Kin, spouse, patron and client ties are kept. Unseen = ForgetYears.</summary>
        public int MaxTies = 12, ForgetYears = 10;

        // ---- Shared events (last year's chronicle) ----
        /// <summary>Opposing generals in a war (each year), a battle's loser of its winner, the winners' ruler and general
        /// at peace (mutual), a suppressed leader of the ruler who suppressed them (and their kin and friends, KinShare
        /// of that).</summary>
        public double WarFoeOpinion = -0.1, BattleOpinion = -0.1, VictoryOpinion = 0.15, SuppressedOpinion = -0.35, KinShare = 0.5;

        // ---- Houses, marriage and feuds ----
        /// <summary>Opinion gained by members of two houses joined by a marriage (mutual), and by kin when a member rises.</summary>
        public double MarriageOpinion = 0.2, KinOpinion = 0.3;
        /// <summary>A killed character's kin lose KillOpinion of the killer (the victim's own opinion becomes -1).</summary>
        public double KillOpinion = 0.6;
        /// <summary>Feuds: a member of a house who died or faded in the last FeudYears with an opinion of someone at or
        /// below FeudOpinion leaves the house a feud; a new member inherits FeudInherit x that opinion (the other side
        /// half of it), toward the wrongdoer if alive, else their house's living members (at most FeudTargets people).</summary>
        public double FeudOpinion = -0.6, FeudInherit = 0.7;
        public int FeudYears = 60, FeudTargets = 3;

        // ---- Patrons and clients ----
        /// <summary>Each spring a patron with at least FavourMin wealth gives FavourShare of it to their clients (each
        /// client +FavourOpinion of the patron); one who cannot loses UnpaidOpinion, and one weaker than the client
        /// another WeakPatronOpinion. A client whose opinion falls below BetrayOpinion leaves (Bond "betrayed"; the patron
        /// loses BetrayedOpinion of them); an unpaid client who dislikes the patron leaves quietly with ClientLeave a year.</summary>
        public double FavourMin = 1.0, FavourShare = 0.1, FavourOpinion = 0.08, UnpaidOpinion = 0.06, WeakPatronOpinion = 0.05;
        public double BetrayOpinion = -0.3, BetrayedOpinion = -0.3, ClientLeave = 0.2;

        // ---- Chronicle ----
        /// <summary>Friends, rivals, reconciliations and patronage are chronicled only for notable pairs: both at peak
        /// standing BondStanding, or a ruler with someone at RulerBondStanding; kin rivalries always.</summary>
        public double BondStanding = 0.5, RulerBondStanding = 0.4;
    }
}
