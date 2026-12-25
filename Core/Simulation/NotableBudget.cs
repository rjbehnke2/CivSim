using System;
using System.Collections.Generic;
using CivSim.Core.Characters;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// The notable budget (DESIGN 6.24): how many fully simulated characters the world may hold, and how fast they may
    /// rise. Every promotion asks Allow first (it changes nothing) and reports Admitted after; the player's Raise lever
    /// asks with player = true.
    /// Rules, in order (Why gives the first that refuses):
    /// 1. The hard cap: no one rises while SimParams.NotableBudget notables live (the state and the player included).
    /// 2. The player's Raise is allowed under the hard cap (an unseen force does not wait for room); it still counts
    ///    toward this year's quotas, so it crowds out natural promotions that year.
    /// 3. Rulers, generals and the high priest of a theocracy's capital (the state needs them) are allowed under the
    ///    hard cap; they too count.
    /// 4. Everyone else (high priests, prophets, merchants, riot leaders, local figures) must fit, with their role's share
    ///    (BudgetRoleShare: the n-th place of a limit L is open to a role only while n &lt;= share x L), under each of:
    ///    the scaled budget (living notables, BudgetPerSettlement x living settlements), the settlement's living
    ///    notables (BudgetPerTown), this year's promotions world-wide (BudgetYearPerSettlement x living settlements)
    ///    and in the settlement (BudgetTownYear). So in a storm riot leaders are refused first, then merchants, then
    ///    prophets, and high priests last.
    /// The year runs spring to spring (World.Year): counts belong to the year they were made in, so a new year's counts
    /// start at zero even before Step rolls the ledger over. Nobody is pushed out to make room: when the world is over
    /// budget (settlements abandoned) new rises wait until notables die or fade back as usual.
    /// </summary>
    public static class NotableBudget
    {
        /// <summary>May a notable of this role rise in this settlement now? Changes nothing.</summary>
        public static bool Allow(World w, Settlement s, CharacterRole role, bool player = false)
        {
            return Why(w, s, role, player) == null;
        }

        /// <summary>Why a notable of this role may not rise here now (null if they may). Changes nothing.</summary>
        public static string Why(World w, Settlement s, CharacterRole role, bool player = false)
        {
            var p = w.Params;
            if (w.LivingNotables >= p.NotableBudget) return "the world holds as many notables as it can";
            if (player || !p.BudgetEnabled || State(w, s, role)) return null;
            double share = Share(p, role);
            if (!Fits(w.LivingNotables, share, Cap(w))) return "there are already many notables in the world";
            if (s != null && !Fits(s.Notables.Count, share, p.BudgetPerTown)) return "there are already many notables here";
            var led = w.Budget;
            if (!Fits(led.ThisYear(w), share, YearQuota(w))) return "too many have risen this year";
            if (s != null && !Fits(led.ThisYearIn(w, s.Id), share, p.BudgetTownYear)) return "too many have risen here this year";
            return null;
        }

        /// <summary>The scaled budget of living notables: max(BudgetMin, BudgetPerSettlement x living settlements), at
        /// most the hard cap.</summary>
        public static int Cap(World w)
        {
            var p = w.Params;
            int c = Math.Max(p.BudgetMin, (int)Math.Ceiling(p.BudgetPerSettlement * Alive(w)));
            return Math.Min(c, p.NotableBudget);
        }

        /// <summary>The year's promotion quota world-wide: max(BudgetYearMin, BudgetYearPerSettlement x living settlements).</summary>
        public static int YearQuota(World w)
        {
            var p = w.Params;
            return Math.Max(p.BudgetYearMin, (int)Math.Ceiling(p.BudgetYearPerSettlement * Alive(w)));
        }

        /// <summary>A notable has just risen (after LivingNotables was counted up): counted to this year, its settlement
        /// and its role.</summary>
        public static void Admitted(World w, Character ch)
        {
            var led = w.Budget;
            led.Roll(w.Year);
            led.Year1++;
            led.Add(ch.Settlement);
            int r = (int)ch.Role;
            led.Count(r);
            led.Total++;
        }

        /// <summary>Each spring (Simulator, before MindSystem): the ledger rolls over to the new year (last year's
        /// count is kept in LastYear, the busiest year in PeakYear).</summary>
        public static void Step(World w)
        {
            w.Budget.Roll(w.Year);
        }

        /// <summary>Roles the state needs: rulers, generals, and the high priest of a theocracy's capital (who rules it).</summary>
        public static bool State(World w, Settlement s, CharacterRole role)
        {
            if (SimParams.BudgetStateRole(role)) return true;
            if (role != CharacterRole.Priest || s == null) return false;
            var pol = PolitySystem.Of(w, s);
            return pol != null && !pol.Ended && pol.Government == Government.Theocracy && pol.Capital == s.Id;
        }

        /// <summary>The n-th place (n = count + 1) of a limit is open to a role while n &lt;= share x limit.</summary>
        private static bool Fits(int count, double share, double limit) { return count + 1 <= share * limit + 1e-9; }

        private static double Share(SimParams p, CharacterRole role)
        {
            if (SimParams.LocalRole(role)) return p.BudgetLocalShare;
            int r = (int)role;
            return p.BudgetRoleShare != null && r >= 0 && r < p.BudgetRoleShare.Length ? p.BudgetRoleShare[r] : 1.0;
        }

        private static int Alive(World w)
        {
            int n = 0;
            foreach (var s in w.Settlements) if (s.Alive) n++;
            return n;
        }
    }

    /// <summary>The budget track's state (World.Budget): promotions this year (world-wide, by settlement, by role), last
    /// year's and the busiest year's counts, and totals by role. Mixed into the state hash by Hash.</summary>
    public sealed class NotableLedger
    {
        /// <summary>The year the counts below belong to (int.MinValue before the first promotion or spring).</summary>
        public int Year = int.MinValue;
        /// <summary>Promotions this year, world-wide.</summary>
        public int Year1;
        /// <summary>Promotions this year by role (CharacterRole order).</summary>
        public int[] ByRole = new int[6];
        /// <summary>Promotions this year by settlement id (index = id; grows as settlements are founded).</summary>
        public int[] ByTown = new int[0];
        /// <summary>Promotions last year, and in the busiest year so far.</summary>
        public int LastYear, PeakYear;
        /// <summary>All promotions so far, and by role.</summary>
        public int Total;
        public int[] TotalByRole = new int[6];

        /// <summary>Promotions so far in the world's current year (0 if the ledger still holds an older year).</summary>
        public int ThisYear(World w) { return Year == w.Year ? Year1 : 0; }

        /// <summary>Promotions so far this year in one settlement.</summary>
        public int ThisYearIn(World w, int settlement) { return Year == w.Year && settlement >= 0 && settlement < ByTown.Length ? ByTown[settlement] : 0; }

        internal void Roll(int year)
        {
            if (Year == year) return;
            if (Year != int.MinValue) { LastYear = Year == year - 1 ? Year1 : 0; PeakYear = Math.Max(PeakYear, Year1); }
            Year = year; Year1 = 0;
            Array.Clear(ByRole, 0, ByRole.Length);
            Array.Clear(ByTown, 0, ByTown.Length);
        }

        /// <summary>One more of a role; the arrays grow when the first of a newer role rises (a world without them, and
        /// an old snapshot, keep the six of rules 3).</summary>
        internal void Count(int role)
        {
            if (role < 0) return;
            if (role >= ByRole.Length) { Array.Resize(ref ByRole, role + 1); Array.Resize(ref TotalByRole, role + 1); }
            ByRole[role]++; TotalByRole[role]++;
        }

        internal void Add(int settlement)
        {
            if (settlement < 0) return;
            if (settlement >= ByTown.Length) Array.Resize(ref ByTown, Math.Max(settlement + 1, 2 * ByTown.Length));
            ByTown[settlement]++;
        }

        public ulong Hash(ulong h)
        {
            h = Mix(h, (ulong)(uint)Year); h = Mix(h, (ulong)Year1); h = Mix(h, (ulong)LastYear); h = Mix(h, (ulong)PeakYear); h = Mix(h, (ulong)Total);
            for (int i = 0; i < ByRole.Length; i++) { h = Mix(h, (ulong)ByRole[i]); h = Mix(h, (ulong)TotalByRole[i]); }
            for (int i = 0; i < ByTown.Length; i++) if (ByTown[i] != 0) { h = Mix(h, (ulong)i); h = Mix(h, (ulong)ByTown[i]); }
            return h;
        }

        private static ulong Mix(ulong h, ulong v) { unchecked { h ^= v; return h * 1099511628211UL; } }
    }
}
