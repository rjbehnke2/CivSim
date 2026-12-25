using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// Player agency (M13, DESIGN 6.24): Budget tests.
public static partial class Program
{
    static void BudgetTests()
    {
        Run("Budget: Allow changes nothing", Test_BudgetAllowPure);
        Run("Budget: the year's quota refuses low-priority roles first and resets each spring", Test_BudgetYearQuota);
        Run("Budget: per-settlement caps", Test_BudgetTownCaps);
        Run("Budget: rulers and generals are still appointed under pressure", Test_BudgetState);
        Run("Budget: the player's Raise", Test_BudgetPlayer);
        Run("Budget: living notables never exceed the caps; a storm stays under the yearly quotas", Test_BudgetStorm);
        Run("Budget: defaults barely change a normal world", Test_BudgetDefaults);
        Run("Budget: determinism", Test_BudgetDeterminism);
    }

    static readonly CharacterRole[] AllRoles = { CharacterRole.Rebel, CharacterRole.Priest, CharacterRole.Prophet, CharacterRole.Ruler, CharacterRole.General, CharacterRole.Merchant };

    /// <summary>A small world at year 0 with the living budget out of the way (tests set the limit they look at).</summary>
    static World BudgetWorld(Action<SimParams> tweak = null)
    {
        return SmallWorld(7, 10, p => { p.BurnInYears = 20; p.BudgetPerSettlement = 100; p.BudgetPerTown = 100; p.BudgetTownYear = 100; p.BudgetYearPerSettlement = 0; p.BudgetYearMin = 100; tweak?.Invoke(p); }, 3); // rules 3: no ruler from before memory in the ledger
    }

    /// <summary>A staged notable of a role, admitted to the ledger as a promotion would be.</summary>
    static Character Admit(World w, Settlement s, CharacterRole role)
    {
        var ch = MakeNotable(w, s);
        ch.Role = role;
        NotableBudget.Admitted(w, ch);
        return ch;
    }

    static void Test_BudgetAllowPure()
    {
        var w = SmallWorld(31, 12, p => { p.BudgetYearMin = 2; p.BudgetYearPerSettlement = 0; p.BudgetTownYear = 1; });
        Simulator.Run(w, 4 * 60 + 1);
        ulong before = w.StateHash();
        int living = w.LivingNotables, year = w.Budget.ThisYear(w);
        int asked = 0, allowed = 0, refused = 0;
        foreach (var s in w.Settlements)
            foreach (var r in AllRoles)
                foreach (bool pl in new[] { false, true })
                {
                    asked++;
                    if (NotableBudget.Allow(w, s, r, pl)) allowed++; else refused++;
                    NotableBudget.Why(w, s, r, pl);
                }
        Check(w.StateHash() == before && w.LivingNotables == living && w.Budget.ThisYear(w) == year, "asking " + asked + " times changes nothing (" + allowed + " allowed, " + refused + " refused)");
        Check(NotableBudget.Cap(w) == NotableBudget.Cap(w) && NotableBudget.YearQuota(w) == 2, "the limits are read, not kept");
    }

    static void Test_BudgetYearQuota()
    {
        var w = BudgetWorld(p => { p.BudgetYearMin = 10; });
        var ss = w.Settlements.Where(x => x.Alive).ToList();
        Check(NotableBudget.YearQuota(w) == 10, "quota 10 (" + NotableBudget.YearQuota(w) + ")");
        // Places 1..7 are open to riot leaders (0.7 x 10), 8 to merchants, 9 to prophets, 10 to high priests.
        for (int i = 0; i < 6; i++) Admit(w, ss[i % ss.Count], CharacterRole.Priest);
        Check(NotableBudget.Allow(w, ss[0], CharacterRole.Rebel), "the 7th place is open to a riot leader");
        Admit(w, ss[6 % ss.Count], CharacterRole.Rebel);
        Check(!NotableBudget.Allow(w, ss[0], CharacterRole.Rebel) && NotableBudget.Allow(w, ss[0], CharacterRole.Merchant), "the 8th: riot leaders refused first, merchants still allowed");
        Check(NotableBudget.Why(w, ss[0], CharacterRole.Rebel) == "too many have risen this year", "the reason says so");
        Admit(w, ss[7 % ss.Count], CharacterRole.Merchant);
        Check(!NotableBudget.Allow(w, ss[0], CharacterRole.Merchant) && NotableBudget.Allow(w, ss[0], CharacterRole.Prophet), "the 9th: merchants refused, prophets allowed");
        Admit(w, ss[8 % ss.Count], CharacterRole.Prophet);
        Check(!NotableBudget.Allow(w, ss[0], CharacterRole.Prophet) && NotableBudget.Allow(w, ss[0], CharacterRole.Priest), "the 10th: prophets refused, high priests allowed");
        Admit(w, ss[9 % ss.Count], CharacterRole.Priest);
        Check(!NotableBudget.Allow(w, ss[0], CharacterRole.Priest), "the quota is full: high priests refused too");
        Check(w.Budget.ThisYear(w) == 10 && w.Budget.ByRole[(int)CharacterRole.Priest] == 7, "the ledger counts by role (" + w.Budget.ThisYear(w) + ")");
        // A new year: the quota is open again even before the spring step, and Step rolls the ledger over.
        w.Season += 4;
        Check(w.Budget.ThisYear(w) == 0 && NotableBudget.Allow(w, ss[0], CharacterRole.Rebel), "a new year opens the quota");
        NotableBudget.Step(w);
        Check(w.Budget.Year == w.Year && w.Budget.Year1 == 0 && w.Budget.LastYear == 10 && w.Budget.PeakYear == 10 && w.Budget.Total == 10, "the spring step resets the year and keeps last year's count");
        Check(w.Budget.ByRole.All(x => x == 0) && w.Budget.TotalByRole[(int)CharacterRole.Priest] == 7, "counts by role reset, totals kept");
    }

    static void Test_BudgetTownCaps()
    {
        var w = BudgetWorld(p => { p.BudgetTownYear = 3; p.BudgetPerTown = 5; });
        var ss = w.Settlements.Where(x => x.Alive).ToList();
        Settlement a = ss[0], b = ss[1];
        // A year: 3 a town; riot leaders take places 1-2 (0.7 x 3), high priests all 3.
        Admit(w, a, CharacterRole.Priest); Admit(w, a, CharacterRole.Priest);
        Check(!NotableBudget.Allow(w, a, CharacterRole.Rebel) && NotableBudget.Allow(w, a, CharacterRole.Priest), "the town's third place this year: high priests only");
        Check(NotableBudget.Allow(w, b, CharacterRole.Rebel), "another town is not affected");
        Check(NotableBudget.Why(w, a, CharacterRole.Rebel) == "too many have risen here this year", "the reason says so");
        Admit(w, a, CharacterRole.Priest);
        Check(!NotableBudget.Allow(w, a, CharacterRole.Priest) && NotableBudget.Allow(w, a, CharacterRole.General), "full for this year, but the state still appoints");
        // Living in one town: 5; riot leaders up to 3 (0.7 x 5), merchants 4, high priests 5.
        w.Season += 4; NotableBudget.Step(w);
        while (a.Notables.Count < 3) MakeNotable(w, a);
        while (a.Notables.Count > 3) { var x = a.Notables.Last(); a.Notables.Remove(x); x.Status = CharacterStatus.Dead; w.LivingNotables--; }
        Check(!NotableBudget.Allow(w, a, CharacterRole.Rebel) && NotableBudget.Allow(w, a, CharacterRole.Merchant), "3 living here: riot leaders refused, merchants allowed");
        Check(NotableBudget.Why(w, a, CharacterRole.Rebel) == "there are already many notables here", "the reason says so");
        MakeNotable(w, a); MakeNotable(w, a);
        Check(!NotableBudget.Allow(w, a, CharacterRole.Priest) && NotableBudget.Allow(w, a, CharacterRole.Ruler) && NotableBudget.Allow(w, b, CharacterRole.Rebel), "5 living here: only the state; elsewhere open");
    }

    static void Test_BudgetState()
    {
        // The scaled budget full (max(BudgetMin, 0) = living now), the quotas full: the state still appoints; the hard cap stops everyone.
        var w = BudgetWorld(p => { p.BudgetPerSettlement = 0; p.BudgetYearMin = 1; p.BudgetTownYear = 1; });
        w.Params.BudgetMin = w.LivingNotables;
        var s = w.Settlements.First(x => x.Alive);
        Admit(w, s, CharacterRole.Priest);
        foreach (var r in AllRoles)
        {
            bool state = r == CharacterRole.Ruler || r == CharacterRole.General;
            Check(NotableBudget.Allow(w, s, r) == state, r + (state ? " still appointed" : " refused") + " over the budget and past the quotas");
        }
        Check(NotableBudget.Why(w, s, CharacterRole.Merchant) == "there are already many notables in the world", "the reason names the world's budget");
        w.Params.NotableBudget = w.LivingNotables;
        Check(AllRoles.All(r => !NotableBudget.Allow(w, s, r)), "at the hard cap no one rises");

        // In a loop with tight caps: polities still get rulers and wars generals, while others are refused.
        // Grown 150 years under the default budget, then 100 more under tight caps (one place a year, one living per 2 towns).
        var tight = SmallWorld(95, 24, p => { p.UniteStanding = 0.3; p.UniteRate = 0.3; p.JoinRate = 0.03; });
        Simulator.Run(tight, 4 * 150);
        int before = tight.Characters.Count;
        var tp0 = tight.Params; tp0.BudgetYearMin = 1; tp0.BudgetYearPerSettlement = 0; tp0.BudgetPerSettlement = 0.5; tp0.BudgetMin = 1;
        Simulator.Run(tight, 4 * 100 + 1); // ends on a spring step, after successions
        // At a spring, after successions: every chiefdom has a ruler, every theocracy its high priest.
        var pols = tight.Polities.Where(x => !x.Ended && x.Government != Government.Council).ToList();
        int ruled = pols.Count(x => x.Ruler > 0 && tight.CharacterById(x.Ruler).Alive);
        var late = tight.Characters.Skip(before).ToList();
        int rulers = late.Count(c => c.Role == CharacterRole.Ruler), generals = late.Count(c => c.Role == CharacterRole.General);
        int others = late.Count(c => !SimParams.BudgetStateRole(c.Role));
        Check(pols.Count > 0 && ruled == pols.Count, "every chiefdom and theocracy has a living ruler under tight caps (" + ruled + "/" + pols.Count + "; " + rulers + " rulers, " + generals + " generals rose)");
        Check(others <= 101 && rulers + generals > 0, "others held to the quota (" + others + " in 100 years)");
        var s0 = tight.Settlements.FirstOrDefault(x => x.Alive && PolitySystem.Of(tight, x) is Polity tp && tp.Government == Government.Theocracy && tp.Capital == x.Id);
        if (s0 != null) Check(NotableBudget.State(tight, s0, CharacterRole.Priest), "a theocracy's high priest is the state's");
    }

    static void Test_BudgetPlayer()
    {
        var w = BudgetWorld(p => { p.BudgetYearMin = 1; p.BudgetTownYear = 1; });
        var s = w.Settlements.First(x => x.Alive);
        Admit(w, s, CharacterRole.Priest);
        Check(!NotableBudget.Allow(w, s, CharacterRole.Rebel) && NotableBudget.Allow(w, s, CharacterRole.Rebel, player: true), "the quotas refuse a riot leader; the player's Raise is still allowed");
        var raised = Admit(w, s, CharacterRole.Rebel);
        Check(w.Budget.ThisYear(w) == 2 && w.Budget.ThisYearIn(w, s.Id) == 2, "the raised person counts toward the year's quotas");
        w.Params.NotableBudget = w.LivingNotables;
        Check(!NotableBudget.Allow(w, s, CharacterRole.Rebel, player: true) && NotableBudget.Why(w, s, CharacterRole.Rebel, true) == "the world holds as many notables as it can", "the hard cap stops the player too");
        w.Params.NotableBudget = 2000; w.Params.BudgetEnabled = false;
        Check(AllRoles.All(r => NotableBudget.Allow(w, s, r)), "with the budget off only the hard cap holds");
    }

    static void Test_BudgetStorm()
    {
        // A storm: a scarce world with five times the plagues, and tight caps (2 a year world-wide, 1 a town; 12 living).
        var w = ScarceWorld(19, p => { p.PlagueRate *= 5; p.PandemicRate *= 5; p.BudgetYearMin = 2; p.BudgetYearPerSettlement = 0; p.BudgetTownYear = 1; p.BudgetMin = 12; p.BudgetPerSettlement = 0; });
        var off = ScarceWorld(19, p => { p.PlagueRate *= 5; p.PandemicRate *= 5; p.BudgetEnabled = false; });
        int maxNonState = 0; bool hardOk = true; var seen = new HashSet<int>(w.Characters.Select(c => c.Id));
        var perYear = new Dictionary<int, int>(); var perTownYear = new Dictionary<(int, int), int>();
        for (int i = 0; i < 4 * 200; i++)
        {
            Simulator.Step(w); Simulator.Step(off);
            int nonState = 0;
            foreach (var s in w.Settlements) foreach (var c in s.Notables) if (!SimParams.BudgetStateRole(c.Role)) nonState++;
            maxNonState = Math.Max(maxNonState, nonState);
            if (w.LivingNotables > w.Params.NotableBudget) hardOk = false;
            foreach (var c in w.Characters)
            {
                if (!seen.Add(c.Id) || SimParams.BudgetStateRole(c.Role)) continue;
                int home = w.Settlements[c.Settlement - 1].PolityId; // a theocracy's high priest is the state too (BudgetRoleShare)
                if (c.Role == CharacterRole.Priest && home > 0 && w.Polities[home - 1].Government == Government.Theocracy && w.Polities[home - 1].Capital == c.Settlement) continue;
                int y = World.YearOf(c.RoseSeason);
                perYear[y] = perYear.TryGetValue(y, out var k) ? k + 1 : 1;
                perTownYear[(c.Settlement, y)] = perTownYear.TryGetValue((c.Settlement, y), out var k2) ? k2 + 1 : 1;
            }
        }
        Check(hardOk && maxNonState <= 12, "living notables outside the state never exceed the budget of 12 (max " + maxNonState + ")");
        int maxYear = perYear.Values.DefaultIfEmpty(0).Max(), maxTown = perTownYear.Values.DefaultIfEmpty(0).Max();
        Check(maxYear <= 2 && maxTown <= 1, "promotions per year stay under the caps (max " + maxYear + " a year, " + maxTown + " a town)");
        int risenOn = w.Characters.Count(c => c.RoseSeason >= 0), risenOff = off.Characters.Count(c => c.RoseSeason >= 0);
        var offYear = off.Characters.Where(c => c.RoseSeason >= 0).GroupBy(c => World.YearOf(c.RoseSeason)).Select(g => g.Count()).DefaultIfEmpty(0).Max();
        Check(risenOn < risenOff && offYear > 2, "the caps bit: " + risenOn + " rose against " + risenOff + " without them (busiest year " + offYear + " without)");
        int rebelsOn = w.Characters.Count(c => c.Role == CharacterRole.Rebel && c.RoseSeason >= 0), rebelsOff = off.Characters.Count(c => c.Role == CharacterRole.Rebel && c.RoseSeason >= 0);
        int priestsOn = w.Characters.Count(c => c.Role == CharacterRole.Priest), priestsOff = off.Characters.Count(c => c.Role == CharacterRole.Priest);
        Check(rebelsOn < rebelsOff && (double)rebelsOn / Math.Max(1, rebelsOff) <= (double)priestsOn / Math.Max(1, priestsOff) + 1e-9,
            "riot leaders lose more than high priests (rebels " + rebelsOn + "/" + rebelsOff + ", priests " + priestsOn + "/" + priestsOff + ")");
    }

    static void Test_BudgetDefaults()
    {
        // Several default-sized worlds (shorter runs to keep the suite quick): living notables with the budget on and off.
        double on = 0, offSum = 0; int same = 0, n = 0;
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var a = SmallWorld(seed, 30, p => { p.PopulationPerSettlement = 20_000; });
            var b = SmallWorld(seed, 30, p => { p.PopulationPerSettlement = 20_000; p.BudgetEnabled = false; });
            double la = 0, lb = 0;
            for (int y = 0; y < 150; y++) { Simulator.Run(a, 4); Simulator.Run(b, 4); la += a.LivingNotables; lb += b.LivingNotables; }
            on += la / 150; offSum += lb / 150; n++;
            if (a.Characters.Count == b.Characters.Count) same++;
        }
        Check(Math.Abs(on - offSum) <= 0.1 * offSum, "mean living notables within 10% (" + (on / n).ToString("F1") + " on, " + (offSum / n).ToString("F1") + " off; identical in " + same + " of " + n + " worlds)");
    }

    static void Test_BudgetDeterminism()
    {
        Func<(ulong, int, int)> run = () =>
        {
            var w = ScarceWorld(6, p => { p.PlagueRate *= 5; p.BudgetYearMin = 2; p.BudgetYearPerSettlement = 0; p.BudgetTownYear = 1; });
            Simulator.Run(w, 4 * 120);
            return (w.StateHash(), w.Budget.Total, w.Budget.PeakYear);
        };
        var r1 = run(); var r2 = run();
        Check(r1 == r2 && r1.Item2 > 0, "same seed, same hash and ledger (" + r1.Item2 + " promotions, busiest year " + r1.Item3 + ")");
    }
}
