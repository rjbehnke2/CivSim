namespace CivSim.Core.Simulation
{
    /// <summary>Second-pass lever parameters (M14, section 6.25): realms (Player/RealmLevers.cs) and fate
    /// (Player/FateLevers.cs).</summary>
    public sealed partial class SimParams
    {
        // ---- Realms ----
        /// <summary>A ruler's death: the realm is shaken, legitimacy - RulerDeathShock x strength at once (the death
        /// itself, the succession and any dispute follow the ordinary paths).</summary>
        public double RulerDeathShock = 0.1;
        /// <summary>A mutiny: the general is killed by their soldiers; the war score swings against their side by
        /// MutinyScore x (0.5 + strength); their realm's legitimacy falls by MutinyLegitimacy x (0.5 + strength) (war
        /// weariness); the adults of the general's town grow angrier by MutinyGrievance x strength x (1 - grievance).</summary>
        public double MutinyScore = 0.2, MutinyLegitimacy = 0.04, MutinyGrievance = 0.08;
        /// <summary>A border incident: each realm's enmity for the other rises by ProvokeEnmity x (0.5 + strength), and
        /// each realm's war urge against the other by ProvokeUrge x (0.5 + strength) (at most 1). A truce between them is
        /// broken only at strength ProvokeTruceBar or more. A war declared between them within ProvokeMemoryYears cites
        /// the incident.</summary>
        public double ProvokeEnmity = 1.0, ProvokeUrge = 0.6, ProvokeTruceBar = 0.8;
        public int ProvokeMemoryYears = 5;
        /// <summary>An omen: legitimacy +/- (OmenBase + OmenPerStrength x strength) x (1 + OmenFaith x the official
        /// faith's share in the capital) (the faithful read it more keenly). An ill omen raises the coup plot by OmenPlot
        /// x strength (and the most standing notable of the capital, not the ruler, becomes the plotter if there is none);
        /// a good one lowers the plot by as much and calms the members' adults (grievance x (1 - OmenCalm x strength)).</summary>
        public double OmenBase = 0.03, OmenPerStrength = 0.12, OmenFaith = 0.5, OmenPlot = 0.4, OmenCalm = 0.15;

        // ---- Fate ----
        /// <summary>A prophecy: the seer rises with standing SeerStanding x (0.5 + strength), held at least SeerHold while
        /// the prophecy waits. Fulfilled: the seer gains SeerGain x (1 - standing); FulfilConvert x (0.5 + strength) of
        /// the unbelieving people of the town take up the seer's faith (each ring of neighbours x LeverRingFalloff, out to
        /// FulfilRadius links), and the town preaches it (PreachStrength + FulfilPreach x strength). Unfulfilled: the
        /// seer's standing x (1 - SeerLoss), and FailLapse x strength of the town's believers fall away.</summary>
        public double SeerStanding = 0.4, SeerHold = 0.2, SeerGain = 0.5, SeerLoss = 0.6, FulfilConvert = 0.15, FulfilPreach = 0.5, FailLapse = 0.05;
        public int FulfilRadius = 1;
        /// <summary>Growth, as a condition: the town's people reach (1 + ConditionGrowth) x what they were when it was set.</summary>
        public double ConditionGrowth = 0.2;
        /// <summary>A curse, each spring for every living member of the house: a death with chance CurseDeathBase +
        /// CurseDeathPerStrength x strength (on top of ordinary dangers); otherwise a failed venture with chance
        /// CurseVentureBase + CurseVenturePerStrength x strength (wealth x (1 - CurseWealth), standing - CurseStandingHit
        /// x strength, mood down). Every season, members' standing x (1 - CurseFade x strength). When a member dies of it,
        /// their living kin of the house take a grudge of CurseKinGrudge against the dead one's rival, if any.</summary>
        public double CurseDeathBase = 0.01, CurseDeathPerStrength = 0.06, CurseVentureBase = 0.2, CurseVenturePerStrength = 0.4;
        public double CurseWealth = 0.3, CurseStandingHit = 0.1, CurseFade = 0.01, CurseKinGrudge = 0.4;
        /// <summary>Forecast base rates: events of the kind at the place over the last FateBaseYears years (at least 10
        /// years of record), as a yearly rate.</summary>
        public int FateBaseYears = 60;
    }
}
