using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Rng;
using CivSim.Core.Stats;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Great realms can fall (DESIGN 6.41, rules 4): a disputed succession may break a large realm into several, each a
    /// connected land around a strong town, with a ruler, its share of the treasury and granary, and either a claim to the
    /// whole (enmity) or an agreed parting (a truce). And a realm in good order keeps raiders out (Guard).
    /// </summary>
    public static partial class PolitySystem
    {
        public const ulong SplitStreamTag = 0x5B17;

        /// <summary>What weighs for and against a realm breaking apart, each 0..1, and the chance (SimParams.Realms).</summary>
        public struct SplitRisk { public int Heirs; public double Size, Age, Rivals, Weak, Faiths, Ways, Conquests, Heir, Chance; }

        /// <summary>A realm's ruler and house before the year's succession.</summary>
        private struct Throne
        {
            public int Ruler, Dynasty, Since;
            public double[] Axes;
            public Throne(Polity pol) { Ruler = pol.Ruler; Dynasty = pol.Dynasty; Since = pol.DynastySince; Axes = pol.DynastyAxes; }
            public void Restore(Polity pol) { pol.Ruler = Ruler; pol.Dynasty = Dynasty; pol.DynastySince = Since; pol.DynastyAxes = Axes; }
        }

        /// <summary>After a year's rule and succession: did the ruler just go (in a league without one, its leading elder),
        /// and if so does the realm break apart?</summary>
        private static void Inheritance(World w, Polity pol, Throne old, Pcg32 rng)
        {
            var p = w.Params;
            if (pol.Members.Count < p.SplitMinTowns) return;
            var own = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, SplitStreamTag, (ulong)pol.Id));
            double uElder = own.NextDouble(), uSplit = own.NextDouble();
            bool elder = pol.Government == Government.Council && old.Ruler <= 0 && pol.Ruler <= 0 && uElder * p.SplitElderYears < 1;
            if (!elder && (old.Ruler <= 0 || pol.Ruler == old.Ruler)) return;
            // The old ruler's kin who were passed over: they have a claim, whoever now holds the capital.
            var kin = new List<Claimant>();
            if (pol.Government == Government.Chiefdom)
            {
                var now = new Throne(pol);
                old.Restore(pol);
                kin = Families.Claimants(w, pol); // the new ruler is no longer among them
                now.Restore(pol);
            }
            var heir = pol.Ruler > 0 ? Families.Of(w, w.CharacterById(pol.Ruler)) : null;
            var risk = Risk(w, pol, pol.Legitimacy, kin.Count, heir != null && (heir.Parent == old.Ruler || heir.OtherParent == old.Ruler));
            if (uSplit < risk.Chance) Split(w, pol, old, kin, risk, own, rng);
        }

        /// <summary>The strong people of a realm who could dispute its rule, besides the ruler's kin (Families.Claimants): riot
        /// leaders, generals and merchants.</summary>
        public static List<Character> Rivals(World w, Polity pol)
        {
            var list = new List<Character>();
            foreach (int id in pol.Members)
                foreach (var n in w.Settlements[id - 1].Notables)
                {
                    if (n.Status != CharacterStatus.Active || n.Id == pol.Ruler || n.Role == CharacterRole.Priest || n.Role == CharacterRole.Prophet) continue;
                    if (n.Standing >= w.Params.SplitRivalStanding) list.Add(n);
                }
            return list;
        }

        /// <summary>The chance that this realm breaks apart when its ruler goes. Changes nothing.</summary>
        public static SplitRisk Risk(World w, Polity pol) { return Risk(w, pol, pol.Legitimacy); }

        /// <summary>As above, were its legitimacy this.</summary>
        public static SplitRisk Risk(World w, Polity pol, double legitimacy)
        {
            var kin = pol.Government == Government.Chiefdom ? Families.Claimants(w, pol) : new List<Claimant>();
            return Risk(w, pol, legitimacy, Math.Max(0, kin.Count - 1), kin.Count > 0 && kin[0].OfRuler);
        }

        /// <summary>heirs: the kin passed over; clear: the old ruler's own child follows.</summary>
        private static SplitRisk Risk(World w, Polity pol, double legitimacy, int heirs, bool clear)
        {
            var p = w.Params;
            var r = new SplitRisk();
            int n = pol.Members.Count;
            if (n < p.SplitMinTowns) return r;
            r.Size = Math.Min(1, (n - p.SplitMinTowns + 1.0) / Math.Max(1, p.SplitBigTowns - p.SplitMinTowns + 1));
            r.Age = Math.Min(1, (w.Season - pol.FoundedSeason) / (4.0 * Math.Max(1, p.SplitAgeYears)));
            r.Heirs = heirs;
            r.Rivals = Math.Min(1, (heirs + Rivals(w, pol).Count) / (double)Math.Max(1, p.SplitRivalCount));
            r.Weak = 1 - legitimacy;
            int faith = FaithOf(w, pol);
            var home = Ways(w, w.Settlements[pol.Capital - 1]);
            double pop = 0, other = 0, ways = 0;
            foreach (int id in pol.Members)
            {
                var s = w.Settlements[id - 1];
                double sp = s.Population, d = 0;
                pop += sp;
                if (faith != 0 && s.MajorityBelief != 0 && s.MajorityBelief != faith) other += sp;
                var here = Ways(w, s);
                for (int i = 0; i < here.Length; i++) d += (here[i] - home[i]) * (here[i] - home[i]);
                ways += sp * Math.Sqrt(d / here.Length);
            }
            if (pop > 0) { r.Faiths = other / pop; r.Ways = Math.Min(1, ways / pop / p.SplitWaysReference); }
            r.Conquests = Conquered(w, pol, p.SplitConquestYears) / (double)n;
            // A house long on the throne has an heir all accept, most of all the ruler's own child; a new house, a temple and a
            // league have to choose.
            if (pol.Government == Government.Chiefdom && pol.Dynasty > 0) r.Heir = Math.Min(1, (w.Season - pol.DynastySince) / (4.0 * p.LegitDynastyYears)) * (clear ? 1 : 0.5);
            r.Chance = r.Size * r.Age * Clamp(p.SplitBase + p.SplitRivals * r.Rivals + p.SplitWeak * r.Weak + p.SplitFaiths * r.Faiths
                + p.SplitWays * r.Ways + p.SplitConquests * r.Conquests - p.SplitHeir * r.Heir, 0, p.SplitMax);
            return r;
        }

        /// <summary>A town's ways: the mean temperament of its young adults.</summary>
        private static double[] Ways(World w, Settlement s)
        {
            var axes = s.Main(w.Params.AdultBandMin).Axes;
            var m = new double[axes.Length];
            for (int i = 0; i < m.Length; i++) m[i] = axes[i].Mean;
            return m;
        }

        /// <summary>How many of a realm's towns it took in war within the last years.</summary>
        private static int Conquered(World w, Polity pol, int years)
        {
            var towns = new HashSet<int>();
            for (int i = w.Chronicle.Count - 1; i >= 0 && w.Chronicle[i].Season >= w.Season - 4 * years; i--)
            {
                var e = w.Chronicle[i];
                if (e.Type == WorldEventType.Conquest && e.Polity == pol.Id && w.Settlements[e.Settlement - 1].PolityId == pol.Id) towns.Add(e.Settlement);
            }
            return towns.Count;
        }

        private static void Split(World w, Polity pol, Throne old, List<Claimant> kin, SplitRisk risk, Pcg32 own, Pcg32 rng)
        {
            var p = w.Params;
            var parts = Parts(w, pol);
            if (parts.Count < 2) return;
            // Every part needs a ruler: no split while the world has no room for them (the notable budget's hard cap).
            if (w.LivingNotables + parts.Count > p.NotableBudget) return;
            var cap = w.Settlements[pol.Capital - 1];
            int towns = pol.Members.Count;
            var ev = w.NewEvent(WorldEventType.RealmSplit, cap, 1 - parts[0].Count / (double)towns);
            ev.Polity = pol.Id; ev.CharacterId = pol.Ruler > 0 ? pol.Ruler : -1; ev.Detail = Reasons(p, risk);
            ulong gone = old.Ruler > 0 ? DeathOf(w, old.Ruler) : 0;
            if (gone != 0) ev.Causes.Add(gone);

            var rivals = Rivals(w, pol);
            double pop = Population(w, pol), treasury = pol.Treasury, granary = pol.Granary;
            for (int k = 1; k < parts.Count; k++)
            {
                var seat = w.Settlements[parts[k][0] - 1];
                // The next of the old ruler's kin to have a claim goes there to lead it; else someone strong of that town.
                kin.RemoveAll(c => c.Risen != null ? c.Risen.Role == CharacterRole.Ruler : c.Child.CharacterId > 0); // they lead another part
                bool heir = kin.Count > 0;
                if (heir) { MoveTo(w, kin[0], seat); kin.RemoveAt(0); }
                Character rival = null;
                if (!heir) foreach (var c in rivals) if (c.Settlement == seat.Id && (rival == null || c.Standing > rival.Standing)) rival = c;
                var temple = ReligionSystem.TempleOf(w, seat);
                bool holy = pol.Government == Government.Theocracy && temple != null && temple.HighPriest > 0;
                foreach (int id in parts[k]) RemoveMember(w, pol, w.Settlements[id - 1]);
                var np = Create(w, seat, holy ? Government.Theocracy : rival != null || pol.Government != Government.Council ? Government.Chiefdom : Government.Council,
                    WorldEventType.RealmSplit, ev.Id, p.SplitLegitimacy);
                var founding = w.Chronicle[w.Chronicle.Count - 1];
                founding.Severity = parts[k].Count; // the towns it began with
                for (int i = 1; i < parts[k].Count; i++) AddMember(w, np, w.Settlements[parts[k][i] - 1]);
                if (holy) { np.Ruler = temple.HighPriest; }
                else if (rival != null) Crown(w, np, rival, np.FoundedEvent, "claimed the succession to a broken realm");
                else
                {
                    // That heir (Families.Heir), or a kinsman drawn from the town; in a league its leading merchant if any.
                    if (np.Government == Government.Chiefdom) old.Restore(np);
                    if (pol.Government != Government.Chiefdom) np.Dynasty = -1;
                    Rule(w, np, 1, rng);
                    np.Legitimacy = p.SplitLegitimacy;
                }
                founding.CharacterId = np.Ruler > 0 ? np.Ruler : -1;
                if (np.Ruler > 0 && ev.OtherCharacter < 0) ev.OtherCharacter = np.Ruler;
                np.OfficialFaith = pol.OfficialFaith != 0 && temple != null && temple.Faith == pol.OfficialFaith ? pol.OfficialFaith : 0;
                np.Conscription = pol.Conscription; np.StateGranary = pol.StateGranary; np.Tolls = pol.Tolls; np.LawSeason = pol.LawSeason;
                np.PeakMembers = np.Members.Count;
                double share = pop > 0 ? Population(w, np) / pop : 0;
                np.Treasury = treasury * share; np.Granary = granary * share;
                pol.Treasury -= np.Treasury; pol.Granary -= np.Granary;
                if (own.NextDouble() < p.SplitClaim * WarSystem.Temper(w, np)) WarSystem.Quarrel(w, pol, np, p.SplitEnmity);
                else WarSystem.Agree(w, pol, np, p.SplitPeaceYears);
            }
            pol.Legitimacy = Math.Min(pol.Legitimacy, p.SplitLegitimacy);
            // A general whose town has gone no longer leads the old realm's army.
            var war = WarSystem.Of(w, pol);
            if (war == null) return;
            int general = war.Attacker == pol.Id ? war.AttackerGeneral : war.DefenderGeneral;
            if (general <= 0 || w.Settlements[w.CharacterById(general).Settlement - 1].PolityId == pol.Id) return;
            if (war.Attacker == pol.Id) war.AttackerGeneral = -1; else war.DefenderGeneral = -1;
        }

        /// <summary>The split that made two realms rivals for one (its event), or 0: one is a part of the other, or both of
        /// the same.</summary>
        internal static ulong Claim(World w, Polity a, Polity b)
        {
            ulong sa = BornOf(w, a), sb = BornOf(w, b);
            if (sb != 0 && (sa == sb || MindSystem.EventById(w, sb).Polity == a.Id)) return sb;
            return sa != 0 && MindSystem.EventById(w, sa).Polity == b.Id ? sa : 0;
        }

        private static ulong BornOf(World w, Polity pol)
        {
            var e = MindSystem.EventById(w, pol.FoundedEvent);
            if (e != null) foreach (var id in e.Causes) if (MindSystem.EventById(w, id) is WorldEvent c && c.Type == WorldEventType.RealmSplit) return id;
            return 0;
        }

        /// <summary>A claimant goes to live in the town whose people back them.</summary>
        private static void MoveTo(World w, Claimant c, Settlement to)
        {
            if (c.Risen != null)
            {
                if (c.Risen.Settlement != to.Id) ActionSystem.MoveTo(w, c.Risen, w.Settlements[c.Risen.Settlement - 1], to);
            }
            else if (c.Child.Settlement != to.Id)
            {
                w.Settlements[c.Child.Settlement - 1].Children.Remove(c.Child); to.Children.Add(c.Child); c.Child.Settlement = to.Id;
            }
        }

        /// <summary>Why it broke apart, the strongest reasons first ("a weak hold on the people, rival claimants").</summary>
        private static string Reasons(SimParams p, SplitRisk r)
        {
            var all = new List<(double x, string why)>
            {
                (p.SplitWeak * Math.Max(0, r.Weak - 0.4), "the old rule had lost the people's trust"),
                (p.SplitRivals * r.Rivals * 0.8, r.Heirs > 0 ? "more than one heir claimed the rule" : "strong rivals claimed the rule"),
                (p.SplitFaiths * r.Faiths, "its towns held different faiths"),
                (p.SplitWays * Math.Max(0, r.Ways - 0.3), "its towns had grown apart in their ways"),
                (p.SplitConquests * r.Conquests, "towns lately conquered had no love for it"),
                (p.SplitBase * r.Size, "it had grown too large for one successor to hold"),
            };
            all.RemoveAll(a => a.x < 0.03);
            if (all.Count == 0) return "no successor was accepted by all";
            all.Sort((a, b) => a.x != b.x ? b.x.CompareTo(a.x) : string.CompareOrdinal(a.why, b.why));
            string s = all[0].why;
            for (int i = 1; i < all.Count && i < 3; i++) s += (i == Math.Min(3, all.Count) - 1 ? " and " : ", ") + all[i].why;
            return s;
        }

        // ---------- the parts ----------

        /// <summary>The parts a realm would break into, each a list of towns with its seat first; the first keeps the
        /// capital. One part if it holds together. Changes nothing.</summary>
        public static List<List<int>> Parts(World w, Polity pol)
        {
            var p = w.Params;
            int want = Math.Min(p.SplitMaxParts, 2 + pol.Members.Count / Math.Max(1, p.SplitPartTowns));
            var claim = new HashSet<int>();
            foreach (var c in Rivals(w, pol)) claim.Add(c.Settlement);
            var seats = new List<int> { pol.Capital };
            var barred = new HashSet<int>();
            while (true)
            {
                while (seats.Count < want)
                {
                    int next = NextSeat(w, pol, seats, claim, barred);
                    if (next == 0) break;
                    seats.Add(next);
                }
                var parts = Grow(w, pol, seats);
                // A part too small to stand is not one: its seat is struck out and the towns are shared out again. When it is
                // the capital's that is too small, the nearest other seat goes.
                int small = -1;
                for (int k = 1; k < parts.Count; k++) if (parts[k].Count < p.SplitMinPart && (small < 0 || parts[k].Count < parts[small].Count)) small = k;
                if (small < 0 && parts[0].Count < p.SplitMinPart && seats.Count > 1)
                {
                    double near = double.MaxValue;
                    for (int k = 1; k < seats.Count; k++) { double d = Away(w, pol.Capital, seats[k]); if (d < near) { near = d; small = k; } }
                }
                if (small < 0) return parts;
                barred.Add(seats[small]); seats.RemoveAt(small);
                if (barred.Count >= pol.Members.Count - 1) return new List<List<int>> { new List<int>(pol.Members) };
                want = Math.Max(2, Math.Min(want, seats.Count + 1));
            }
        }

        private static double Away(World w, int a, int b) { return Map.Dist(w.Sites[w.Settlements[a - 1].SiteId - 1], w.Sites[w.Settlements[b - 1].SiteId - 1]); }

        /// <summary>The strongest town far from the seats chosen so far, or 0.</summary>
        private static int NextSeat(World w, Polity pol, List<int> seats, HashSet<int> claim, HashSet<int> barred)
        {
            var p = w.Params;
            int best = 0; double top = 0;
            foreach (int id in pol.Members)
            {
                if (seats.Contains(id) || barred.Contains(id)) continue;
                int near = seats[0]; double d = double.MaxValue;
                foreach (int seat in seats) { double x = Away(w, id, seat); if (x < d) { d = x; near = seat; } }
                var s = w.Settlements[id - 1]; int faith = s.MajorityBelief, theirs = w.Settlements[near - 1].MajorityBelief;
                double v = Math.Sqrt(s.Population) * d * (claim.Contains(id) ? 1 + p.SplitSeedBonus : 1) * (faith != 0 && theirs != 0 && faith != theirs ? 1 + p.SplitSeedBonus : 1);
                if (v > top) { top = v; best = id; }
            }
            return best;
        }

        /// <summary>Shares the towns out among the seats: each goes to the seat nearest along the realm's own links, so a
        /// part hangs together. Towns cut off from every seat go, group by group, with the nearest town.</summary>
        private static List<List<int>> Grow(World w, Polity pol, List<int> seats)
        {
            var parts = new List<List<int>>();
            var part = new Dictionary<int, int>(); var dist = new Dictionary<int, double>(); var done = new HashSet<int>();
            for (int k = 0; k < seats.Count; k++) { parts.Add(new List<int>()); part[seats[k]] = k; dist[seats[k]] = 0; }
            while (true)
            {
                int at = 0; double least = double.MaxValue;
                foreach (int id in pol.Members) if (!done.Contains(id) && dist.TryGetValue(id, out double d) && d < least) { least = d; at = id; }
                if (at == 0)
                {
                    foreach (int id in pol.Members)
                        if (!done.Contains(id)) foreach (int o in pol.Members) if (done.Contains(o) && Away(w, id, o) < least) { least = Away(w, id, o); at = id; part[id] = part[o]; }
                    if (at == 0) break;
                    dist[at] = 0;
                }
                done.Add(at);
                int k = part[at];
                parts[k].Add(at);
                int faith = w.Settlements[seats[k] - 1].MajorityBelief;
                foreach (var l in w.Sites[w.Settlements[at - 1].SiteId - 1].Links)
                {
                    int to = w.Sites[l.To - 1].SettlementId;
                    if (to == 0 || done.Contains(to) || w.Settlements[to - 1].PolityId != pol.Id) continue;
                    int theirs = w.Settlements[to - 1].MajorityBelief;
                    double d = dist[at] + l.Distance * (faith != 0 && theirs != 0 && theirs != faith ? 1 + w.Params.SplitFaithDistance : 1);
                    if (!dist.TryGetValue(to, out double was) || d < was) { dist[to] = d; part[to] = k; }
                }
            }
            return parts;
        }

        // ---------- raids ----------

        /// <summary>The share of raids a town's realm keeps away: by its order, size and garrisons, best deep inside it.</summary>
        public static double Guard(World w, Settlement s)
        {
            var pol = Of(w, s);
            if (pol == null) return 0;
            var p = w.Params;
            double order = Clamp((pol.Legitimacy - p.RaidGuardFloor) / (p.RaidGuardFull - p.RaidGuardFloor), 0, 1);
            if (order <= 0) return 0;
            double size = Math.Min(1, pol.Members.Count / (double)p.RaidGuardTowns);
            double paid = Math.Min(1, pol.Treasury / Math.Max(1, p.AidTreasury * pol.Members.Count));
            int near = 0, ours = 0;
            foreach (var l in w.Sites[s.SiteId - 1].Links)
            {
                int id = w.Sites[l.To - 1].SettlementId;
                if (id == 0) continue;
                near++;
                if (w.Settlements[id - 1].PolityId == pol.Id) ours++;
            }
            double place = near == 0 ? 1 : p.RaidGuardEdge + (1 - p.RaidGuardEdge) * ours / near;
            return p.RaidGuard * order * size * (0.5 + 0.5 * paid) * place * (pol.AtWar > 0 ? 0.5 : 1);
        }
    }
}
