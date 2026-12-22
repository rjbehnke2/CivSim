using CivSim.Core.Characters;

namespace CivSim.Core.Simulation
{
    /// <summary>Budget parameters (M13, section 6.24).</summary>
    public sealed partial class SimParams
    {
        /// <summary>Switches the scaled budget, the role reserves and the promotion-storm caps on. Off, only the hard cap
        /// (NotableBudget, living notables) holds, as before M13. NotableBudget stays the hard cap either way: no one
        /// rises past it, not the state and not the player.</summary>
        public bool BudgetEnabled = true;

        /// <summary>The world's living-notable budget: max(BudgetMin, BudgetPerSettlement x living settlements), never
        /// above NotableBudget. A default world (50 settlements, about 69 living by year 300) holds about 77 living
        /// notables, peak about 120 (1.1-1.8 a settlement), so 4 a settlement (riot leaders up to 70% of it, 2.8 a
        /// settlement) bites only in crowded worlds. The floor of 60 keeps small worlds (cheap anyway) out of it: a
        /// 10-settlement famine world peaks near 37.</summary>
        public double BudgetPerSettlement = 4;
        public int BudgetMin = 60;

        /// <summary>Living notables in one settlement: a role in the reserve (below) may rise there only while the
        /// settlement holds fewer than share x BudgetPerTown. The busiest town of a default or famine world holds 8-11 (riot leaders may take the 11th place).</summary>
        public int BudgetPerTown = 16;

        /// <summary>Promotion-storm caps: in one year (spring to spring) at most max(BudgetYearMin,
        /// BudgetYearPerSettlement x living settlements) promotions world-wide, and BudgetTownYear in one settlement.
        /// A default world raises 2 a year (p90 5, p99 10, the busiest year 20-23: a riot wave or a run of high priests),
        /// so the quota (about 17 at 69 settlements; riot leaders 70% of it) bites only in storms. In a town 2 in a year is
        /// p99 and 4 the most; riot leaders may take places 1-3 of 5 (one riot every two years at most anyway), so a
        /// town's cap bites when a plague keeps killing its high priests.</summary>
        public double BudgetYearPerSettlement = 0.25;
        public int BudgetYearMin = 12;
        public int BudgetTownYear = 5;

        /// <summary>Priorities, by CharacterRole (Rebel, Priest, Prophet, Ruler, General, Merchant): a role may take the
        /// n-th place of a limit L only while n &lt;= share x L, so as a limit fills the low-priority roles are refused first
        /// (riot leaders at 70%, merchants at 80%, prophets at 90%, high priests up to the limit). Rulers and generals
        /// (the state needs them), and the high priest of a theocracy's capital, are outside the scaled budget and the storm
        /// caps: only the hard cap stops them. They still count toward every limit.</summary>
        public double[] BudgetRoleShare = { 0.7, 1.0, 0.9, 1.0, 1.0, 0.8 };

        /// <summary>The state's roles: exempt from the scaled budget and the storm caps.</summary>
        public static bool BudgetStateRole(CharacterRole r) { return r == CharacterRole.Ruler || r == CharacterRole.General; }
    }
}
