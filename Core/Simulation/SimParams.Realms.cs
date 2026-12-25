namespace CivSim.Core.Simulation
{
    /// <summary>How realms break apart and what they keep out (DESIGN 6.41, rules 4): PolitySystem in
    /// RealmSplits.cs.</summary>
    public sealed partial class SimParams
    {
        // ---- Disputed successions that split a realm ----
        /// <summary>When a ruler is gone (in a league without one, when its leading elder dies: once in SplitElderYears on
        /// average), a realm of at least SplitMinTowns towns breaks apart with chance size x age x (SplitBase + SplitRivals x
        /// rivals + SplitWeak x (1 - legitimacy) + SplitFaiths x the share of its people in towns of another faith + SplitWays
        /// x how far its towns' ways are from the capital's + SplitConquests x the share of its towns taken in war within
        /// SplitConquestYears - SplitHeir x how clear the heir is), at most SplitMax. Size grows to 1 at SplitBigTowns
        /// towns, age to 1 at SplitAgeYears; rivals counts to 1 at SplitRivalCount of them: grown heirs
        /// passed over, and notables of standing SplitRivalStanding or more.</summary>
        public int SplitMinTowns = 12, SplitBigTowns = 44, SplitAgeYears = 60, SplitElderYears = 25, SplitConquestYears = 25, SplitRivalCount = 3;
        public double SplitBase = 0.05, SplitRivals = 0.25, SplitWeak = 0.35, SplitFaiths = 0.3, SplitWays = 0.2, SplitConquests = 0.4, SplitHeir = 0.25, SplitMax = 0.8;
        public double SplitRivalStanding = 0.35, SplitWaysReference = 0.6;
        /// <summary>It breaks into 2 parts, and one more for every SplitPartTowns towns, at most SplitMaxParts, each of at
        /// least SplitMinPart towns. Parts gather round strong towns far from each other (one with a claimant, or of
        /// another faith than the nearest, counts SplitSeedBonus more), along links that count SplitFaithDistance longer
        /// into a town of another faith.</summary>
        public int SplitPartTowns = 15, SplitMaxParts = 5, SplitMinPart = 4;
        public double SplitSeedBonus = 0.5, SplitFaithDistance = 0.5;
        /// <summary>The old realm's legitimacy falls to SplitLegitimacy at most; its parts begin there. A new ruler
        /// disputes the whole realm with chance SplitClaim x their ambition and aggression (as in WarAmbition): enmity
        /// SplitEnmity both ways. Otherwise the two agree to part, and keep the peace for SplitPeaceYears.</summary>
        public double SplitLegitimacy = 0.45, SplitClaim = 0.5, SplitEnmity = 2.0;
        public int SplitPeaceYears = 30;

        // ---- Raids and strong realms ----
        /// <summary>A realm keeps up to RaidGuard of raids away: x order (its legitimacy from RaidGuardFloor to
        /// RaidGuardFull) x size (to 1 at RaidGuardTowns towns) x garrisons (half, and half by how far its treasury can pay
        /// soldiers sent to its towns: AidTreasury) x place (RaidGuardEdge in a town with no neighbour of the realm, to 1
        /// where all are), half as much while it is at war.</summary>
        public double RaidGuard = 0.95, RaidGuardFloor = 0.1, RaidGuardFull = 0.4, RaidGuardEdge = 0.4;
        public int RaidGuardTowns = 3;
    }
}
