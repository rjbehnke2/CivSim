using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Relationships between notables (M12, DESIGN 6.23): lazy ties (made when two characters first meet or are
    /// linked), opinion, friends and rivals, kin and houses, marriage, feuds passed to heirs, patrons and clients.
    /// Ties live on Character.Relations (sorted by the other's id; each side keeps its own view). The dead keep theirs,
    /// frozen: a house's feuds are read from its dead members' ties, so no other state is needed.
    ///   meetings (each spring): active notables of one town (the strongest TownMeetCap), a ruler and the notables of
    ///            standing of the polity's towns (the court), the two generals of a war (and each with their ruler),
    ///            the merchants at the two ends of a road. A first meeting sets the opinion to the pair's baseline plus
    ///            chemistry (one Gaussian per pair, from the pair's own stream)
    ///   baseline: personality fit (axis similarity, shared or clashing beliefs, clashing and shared traits), minus
    ///            competing ambitions, plus warmth for kin, spouses, patron and client; opinions drift toward it each
    ///            year (wrongs fade more slowly than favours)
    ///   events (last year's chronicle): opposing generals, battles lost, victories shared, leaders suppressed by a
    ///            ruler (and their kin and friends); killings (OnEnd): the victim's kin of the killer
    ///   bonds:   Friend / Rival switch on at a mean pair opinion of +/- FriendOpinion and off BondHysteresis inside it;
    ///            chronicled (Bond) only for notable pairs and kin rivalries
    ///   houses:  a rising member is tied to the living members of their house (kin) and inherits the house's feuds;
    ///            a marriage makes the two houses kin
    ///   patrons: each spring a patron pays favours from their wealth or loses their clients' regard; a client who
    ///            turns on the patron leaves (Bond "betrayed")
    /// RNG: one draw per living notable per spring (stream (seed, id, season, RelationStreamTag): an unpaid client's
    /// chance to leave), and one per new pair (stream (seed, low id, high id, RelationStreamTag): chemistry).
    /// </summary>
    public static class RelationSystem
    {
        public const ulong RelationStreamTag = 0x4E1A;
        private const Bond Kept = Bond.Kin | Bond.Spouse | Bond.Patron | Bond.Client;

        // ---------- reading and changing ties ----------

        /// <summary>My tie to another character, or null.</summary>
        public static Relation Get(Character a, int other)
        {
            var list = a.Relations;
            int lo = 0, hi = list.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int o = list[mid].Other;
                if (o == other) return list[mid];
                if (o < other) lo = mid + 1; else hi = mid - 1;
            }
            return null;
        }

        /// <summary>My tie to another, made if missing (both sides), with a first opinion (baseline plus chemistry).</summary>
        public static Relation Ensure(World w, Character a, Character b)
        {
            var r = Get(a, b.Id);
            if (r == null) r = Insert(w, a, b);
            if (Get(b, a.Id) == null) Insert(w, b, a);
            return r;
        }

        private static Relation Insert(World w, Character a, Character b)
        {
            var r = new Relation { Other = b.Id, Since = w.Season, LastSeason = w.Season, Opinion = First(w, a, b) };
            var list = a.Relations;
            int lo = 0, hi = list.Count;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (list[mid].Other < b.Id) lo = mid + 1; else hi = mid; }
            list.Insert(lo, r);
            return r;
        }

        /// <summary>The first opinion of a pair: baseline (no bonds yet) plus chemistry, the same for both sides.</summary>
        private static double First(World w, Character a, Character b)
        {
            var p = w.Params;
            int lo = Math.Min(a.Id, b.Id), hi = Math.Max(a.Id, b.Id);
            double chem = p.Chemistry * new Pcg32(SeedMix.Of(w.Seed, (ulong)lo, (ulong)hi, RelationStreamTag)).NextGaussian();
            return Clamp(Fit(w, a, b, a.EffectiveAxes(w.Defs), b.EffectiveAxes(w.Defs)) + chem);
        }

        /// <summary>My opinion of another (-1..1; 0 for strangers).</summary>
        public static double Opinion(Character a, int other) { var r = Get(a, other); return r != null ? r.Opinion : 0; }

        /// <summary>Moves my opinion of another (and theirs of me when mutual), within -1..1.</summary>
        public static void Change(World w, Character a, Character b, double delta, ulong cause, bool mutual = true)
        {
            var r = Ensure(w, a, b);
            r.Opinion = Clamp(r.Opinion + delta); r.LastSeason = w.Season; if (cause != 0) r.Cause = cause;
            if (mutual) { var q = Get(b, a.Id); q.Opinion = Clamp(q.Opinion + delta); q.LastSeason = w.Season; if (cause != 0) q.Cause = cause; }
        }

        /// <summary>The living character I like least (most negative opinion), or null.</summary>
        public static Character Rival(World w, Character a)
        {
            Character best = null; double low = 0;
            foreach (var r in a.Relations)
            {
                var o = w.CharacterById(r.Other);
                if (o.Alive && r.Opinion < low) { low = r.Opinion; best = o; }
            }
            return best;
        }

        /// <summary>The living character I like most, or null.</summary>
        public static Character Friend(World w, Character a)
        {
            Character best = null; double high = 0;
            foreach (var r in a.Relations)
            {
                var o = w.CharacterById(r.Other);
                if (o.Alive && r.Opinion > high) { high = r.Opinion; best = o; }
            }
            return best;
        }

        public static bool HasBond(Character a, int other, Bond b) { var r = Get(a, other); return r != null && (r.Bonds & b) != 0; }

        /// <summary>Living kin (Kin bond: house members, spouse, in-laws), by id.</summary>
        public static List<Character> Kin(World w, Character ch)
        {
            var list = new List<Character>();
            foreach (var r in ch.Relations) if ((r.Bonds & Bond.Kin) != 0) { var o = w.CharacterById(r.Other); if (o.Alive) list.Add(o); }
            return list;
        }

        /// <summary>Living clients, by id.</summary>
        public static List<Character> Clients(World w, Character ch)
        {
            var list = new List<Character>();
            foreach (int id in ch.Clients) { var c = w.CharacterById(id); if (c.Alive && c.PatronId == ch.Id) list.Add(c); }
            return list;
        }

        /// <summary>The living patron, or null.</summary>
        public static Character Patron(World w, Character ch)
        {
            if (ch.PatronId <= 0) return null;
            var pa = w.CharacterById(ch.PatronId);
            return pa.Alive ? pa : null;
        }

        /// <summary>Living characters the house of a character holds a feud against (see InheritFeuds), worst first.</summary>
        public static List<Character> Feuds(World w, Character ch)
        {
            var list = new List<Character>();
            foreach (var (t, _, _) in FeudTargets(w, ch)) list.Add(w.CharacterById(t));
            return list;
        }

        /// <summary>Whether two characters are within reach of each other: one town, one polity, or linked towns.</summary>
        public static bool InReach(World w, Character a, Character b)
        {
            if (a.Settlement == b.Settlement) return true;
            var sa = w.Settlements[a.Settlement - 1]; var sb = w.Settlements[b.Settlement - 1];
            if (sa.PolityId > 0 && sa.PolityId == sb.PolityId) return true;
            foreach (var (o, _) in Links.Neighbours(w, sa)) if (o.Id == sb.Id) return true;
            return false;
        }

        /// <summary>Standing of the living clients and friends in reach who would back a character's scheme.</summary>
        public static double Backers(World w, Character ch)
        {
            double sum = 0;
            foreach (int id in ch.Clients)
            {
                var c = w.CharacterById(id);
                if (c.Status == CharacterStatus.Active && c.PatronId == ch.Id && InReach(w, ch, c)) sum += c.Standing;
            }
            foreach (var r in ch.Relations)
            {
                if ((r.Bonds & Bond.Friend) == 0 || (r.Bonds & Bond.Client) != 0) continue;
                var o = w.CharacterById(r.Other);
                if (o.Status == CharacterStatus.Active && InReach(w, ch, o)) sum += o.Standing;
            }
            return sum;
        }

        /// <summary>Whether a character owes another loyalty: their patron, kin, spouse or friend, still liked.</summary>
        public static bool Loyal(World w, Character ch, Character other)
        {
            var r = Get(ch, other.Id);
            if (r == null || r.Opinion <= 0 || !other.Alive) return false;
            return other.Id == ch.PatronId || (r.Bonds & (Bond.Kin | Bond.Spouse | Bond.Friend)) != 0;
        }

        // ---------- baseline ----------

        /// <summary>Personality fit and competing ambitions (symmetric), without bonds.</summary>
        public static double Fit(World w, Character a, Character b, double[] ea, double[] eb)
        {
            var p = w.Params;
            double diff = 0;
            int n = Math.Min(ea.Length, eb.Length);
            for (int i = 0; i < n; i++) diff += Math.Abs(ea[i] - eb[i]);
            double f = p.FitAxis * (p.FitAxisMean - diff / Math.Max(1, n));
            // Beliefs (Ideas sorted): sharing one, or holding only different ones.
            bool hasA = false, hasB = false, shared = false;
            int ia = 0, ib = 0;
            while (ia < a.Ideas.Count || ib < b.Ideas.Count)
            {
                int x = ia < a.Ideas.Count ? a.Ideas[ia] : int.MaxValue, y = ib < b.Ideas.Count ? b.Ideas[ib] : int.MaxValue;
                if (x == y) { if (w.IdeaById(x).Kind == IdeaKind.Belief) { shared = true; hasA = hasB = true; } ia++; ib++; }
                else if (x < y) { if (w.IdeaById(x).Kind == IdeaKind.Belief) hasA = true; ia++; }
                else { if (w.IdeaById(y).Kind == IdeaKind.Belief) hasB = true; ib++; }
            }
            if (shared) f += p.FitFaith; else if (hasA && hasB) f -= p.FaithClash;
            // Traits (sorted).
            bool A(int t) => Array.BinarySearch(a.Traits, t) >= 0;
            bool B(int t) => Array.BinarySearch(b.Traits, t) >= 0;
            if ((A(DefaultDefs.Kind) && B(DefaultDefs.Cruel)) || (A(DefaultDefs.Cruel) && B(DefaultDefs.Kind))) f -= p.TraitClash;
            if ((A(DefaultDefs.Brave) && B(DefaultDefs.Craven)) || (A(DefaultDefs.Craven) && B(DefaultDefs.Brave))) f -= p.TraitClash;
            if ((A(DefaultDefs.Zealot) && B(DefaultDefs.Visionary)) || (A(DefaultDefs.Visionary) && B(DefaultDefs.Zealot))) f -= p.TraitClash;
            foreach (int t in a.Traits) if (B(t)) f += p.TraitShare;
            return f - Competing(w, a, b);
        }

        /// <summary>How much two characters' ambitions compete: the same goal and target, one's revenge on the other, or
        /// two seekers of power in one polity.</summary>
        public static double Competing(World w, Character a, Character b)
        {
            var p = w.Params;
            bool pa = a.Ambition != AmbitionKind.None && a.AmbitionOutcome == 0, pb = b.Ambition != AmbitionKind.None && b.AmbitionOutcome == 0;
            if (pa && a.Ambition == AmbitionKind.Revenge && a.AmbitionTargetKind == GrudgeTarget.Character && a.AmbitionTarget == b.Id) return p.AmbitionClash;
            if (pb && b.Ambition == AmbitionKind.Revenge && b.AmbitionTargetKind == GrudgeTarget.Character && b.AmbitionTarget == a.Id) return p.AmbitionClash;
            if (!pa || !pb || a.Ambition != b.Ambition) return 0;
            if (a.AmbitionTarget != 0 && a.AmbitionTarget == b.AmbitionTarget && a.AmbitionTargetKind == b.AmbitionTargetKind && a.Ambition != AmbitionKind.Protect && a.Ambition != AmbitionKind.Faith) return p.AmbitionClash;
            if (a.Ambition == AmbitionKind.Power)
            {
                int qa = w.Settlements[a.Settlement - 1].PolityId, qb = w.Settlements[b.Settlement - 1].PolityId;
                if (qa > 0 && qa == qb) return p.PowerClash;
            }
            return 0;
        }

        private static double Baseline(World w, Character a, Character b, Bond bonds, double[] ea, double[] eb)
        {
            var p = w.Params;
            double f = Fit(w, a, b, ea, eb);
            if ((bonds & Bond.Kin) != 0) f += p.KinWarmth;
            if ((bonds & Bond.Spouse) != 0) f += p.SpouseWarmth;
            if ((bonds & (Bond.Patron | Bond.Client)) != 0) f += p.PatronWarmth;
            return f;
        }

        // ---------- patrons and marriage ----------

        /// <summary>Makes one character the other's patron (client gains Patron, patron gains Client). Refused for
        /// oneself and for a patron who is (through their own patrons) the client's client.</summary>
        public static void SetPatron(World w, Character client, Character patron, ulong cause)
        {
            if (client.Id == patron.Id || client.PatronId == patron.Id) return;
            for (int id = patron.PatronId, k = 0; id > 0 && k < 16; id = w.CharacterById(id).PatronId, k++) if (id == client.Id) return;
            if (client.PatronId > 0) Leave(w, client, w.CharacterById(client.PatronId));
            client.PatronId = patron.Id;
            int i = patron.Clients.BinarySearch(client.Id);
            if (i < 0) patron.Clients.Insert(~i, client.Id);
            var rc = Ensure(w, client, patron); rc.Bonds |= Bond.Patron; rc.LastSeason = w.Season; if (cause != 0) rc.Cause = cause;
            var rp = Get(patron, client.Id); rp.Bonds |= Bond.Client; rp.LastSeason = w.Season; if (cause != 0) rp.Cause = cause;
            if (NotablePair(w, patron, client)) Chronicle(w, client, patron, "patron", cause); // the client, then the patron
        }

        /// <summary>A client leaves their patron (quietly; Betray chronicles it).</summary>
        private static void Leave(World w, Character client, Character patron)
        {
            if (client.PatronId == patron.Id) client.PatronId = -1;
            patron.Clients.Remove(client.Id);
            var rc = Get(client, patron.Id); if (rc != null) rc.Bonds &= ~Bond.Patron;
            var rp = Get(patron, client.Id); if (rp != null) rp.Bonds &= ~Bond.Client;
        }

        /// <summary>A weaker active notable in reach, without a patron, who likes the patron: the best (opinion plus
        /// standing) to recruit as a client, or null. Rulers serve no patron.</summary>
        public static Character Prospect(World w, Character patron)
        {
            Character best = null; double score = double.NegativeInfinity;
            foreach (var r in patron.Relations)
            {
                var o = w.CharacterById(r.Other);
                if (o.Status != CharacterStatus.Active || o.PatronId > 0 || o.Role == CharacterRole.Ruler || o.Standing >= patron.Standing) continue;
                if (o.Id == patron.PatronId || patron.Clients.BinarySearch(o.Id) >= 0) continue;
                double op = Opinion(o, patron.Id);
                if (op <= 0 || !InReach(w, patron, o)) continue;
                double s = op + o.Standing;
                if (s > score) { score = s; best = o; }
            }
            return best;
        }

        /// <summary>The best match for a marriage: an unmarried active notable of another house in reach, neither
        /// hostile, preferring standing and mutual opinion; null if the character is married or nobody fits.</summary>
        public static Character BestMatch(World w, Character ch)
        {
            if (!Families.Unmarried(w, ch)) return null;
            int house = HouseKey(ch);
            Character best = null; double score = double.NegativeInfinity;
            foreach (var s in w.Settlements)
                foreach (var o in s.Notables)
                {
                    if (o.Id == ch.Id || o.Status != CharacterStatus.Active || HouseKey(o) == house) continue;
                    if (!Families.Unmarried(w, o) || Families.CloseKin(w, ch, o)) continue;
                    if (HasBond(ch, o.Id, Bond.Kin)) continue;
                    double a = Opinion(ch, o.Id), b = Opinion(o, ch.Id);
                    if (a < -0.2 || b < -0.2 || !InReach(w, ch, o)) continue;
                    double sc = o.Standing + 0.5 * (a + b);
                    if (sc > score || (sc == score && o.Id < best.Id)) { score = sc; best = o; }
                }
            return best;
        }

        private static int HouseKey(Character ch) { return ch.HouseId >= 0 ? ch.HouseId : -ch.Id; }

        /// <summary>Marries two characters (spouses; kin to each other). Each without a house founds one; the two houses'
        /// living members become kin (+MarriageOpinion). Chronicled (Bond "married").</summary>
        public static void Marry(World w, Character a, Character b, ulong cause)
        {
            var p = w.Params;
            if (a.Id == b.Id) return;
            foreach (var x in new[] { a, b })
                if (x.SpouseId > 0 && x.SpouseId != (x == a ? b.Id : a.Id))
                {
                    var old = w.CharacterById(x.SpouseId);
                    if (old.SpouseId == x.Id) old.SpouseId = -1;
                    var r1 = Get(x, old.Id); if (r1 != null) r1.Bonds &= ~Bond.Spouse;
                    var r2 = Get(old, x.Id); if (r2 != null) r2.Bonds &= ~Bond.Spouse;
                }
            if (a.HouseId < 0) a.HouseId = a.Id;
            if (b.HouseId < 0) b.HouseId = b.Id;
            Families.Household(w, a); Families.Household(w, b);
            a.SpouseId = b.Id; b.SpouseId = a.Id;
            Ensure(w, a, b).Bonds |= Bond.Spouse | Bond.Kin;
            Get(b, a.Id).Bonds |= Bond.Spouse | Bond.Kin;
            Change(w, a, b, p.MarriageOpinion, cause);
            var ha = HouseMembers(w, a.HouseId); var hb = HouseMembers(w, b.HouseId);
            if (!ha.Contains(a)) ha.Add(a);
            if (!hb.Contains(b)) hb.Add(b);
            foreach (var x in ha)
                foreach (var y in hb)
                {
                    if (x == a && y == b) continue;
                    KinTie(w, x, y, p.MarriageOpinion, cause);
                }
            Chronicle(w, a, b, "married", cause);
        }

        /// <summary>Living members of a house (by settlement order), at most 8.</summary>
        private static List<Character> HouseMembers(World w, int house)
        {
            var list = new List<Character>();
            if (house < 0) return list;
            foreach (var s in w.Settlements)
                foreach (var o in s.Notables)
                    if (o.Alive && o.HouseId == house && list.Count < 8) list.Add(o);
            return list;
        }

        internal static void KinTie(World w, Character a, Character b, double warmth, ulong cause)
        {
            Ensure(w, a, b).Bonds |= Bond.Kin;
            Get(b, a.Id).Bonds |= Bond.Kin;
            Change(w, a, b, warmth, cause);
        }

        // ---------- rise and end ----------

        /// <summary>A new notable (MindSystem calls it once): ties to their house's living members (and their spouses),
        /// and the house's feuds.</summary>
        public static void OnRise(World w, Character ch)
        {
            var p = w.Params;
            if (!p.RelationsEnabled || ch.HouseId < 0) return;
            foreach (var m in HouseMembers(w, ch.HouseId))
            {
                if (m.Id == ch.Id) continue;
                KinTie(w, ch, m, p.KinOpinion, 0);
                if (m.SpouseId > 0) { var sp = w.CharacterById(m.SpouseId); if (sp.Alive && sp.Id != ch.Id) KinTie(w, ch, sp, p.KinOpinion, 0); }
            }
            InheritFeuds(w, ch);
        }

        /// <summary>The wrongs a house remembers: ties of its members who died or faded in the last FeudYears with an
        /// opinion at or below FeudOpinion, as (living target, opinion, cause), worst first, at most FeudTargets. A dead
        /// wrongdoer's feud passes to their house's living members.</summary>
        private static List<(int target, double opinion, ulong cause)> FeudTargets(World w, Character ch)
        {
            var p = w.Params;
            var found = new List<(int target, double opinion, ulong cause)>();
            if (ch.HouseId < 0) return found;
            var wrongs = new List<(int other, double opinion, ulong cause)>();
            foreach (var m in w.Characters)
            {
                if (m.HouseId != ch.HouseId || m.Alive || m.Id == ch.Id || w.Season - m.EndSeason > 4 * p.FeudYears) continue;
                foreach (var r in m.Relations) if (r.Opinion <= p.FeudOpinion) wrongs.Add((r.Other, r.Opinion, r.Cause));
            }
            wrongs.Sort((x, y) => { int c = x.opinion.CompareTo(y.opinion); return c != 0 ? c : x.other.CompareTo(y.other); });
            foreach (var (other, op, cause) in wrongs)
            {
                var x = w.CharacterById(other);
                if (x.HouseId == ch.HouseId) continue; // feuds inside a house are not passed on
                var heirs = x.Alive ? new List<Character> { x } : HouseMembers(w, x.HouseId);
                foreach (var y in heirs)
                {
                    if (found.Count >= p.FeudTargets) return found;
                    if (y.Id == ch.Id || y.HouseId == ch.HouseId && ch.HouseId >= 0 || found.Exists(f => f.target == y.Id)) continue;
                    found.Add((y.Id, op, cause));
                }
            }
            return found;
        }

        private static void InheritFeuds(World w, Character ch)
        {
            var p = w.Params;
            foreach (var (t, op, cause) in FeudTargets(w, ch))
            {
                var y = w.CharacterById(t);
                if (HasBond(ch, t, Bond.Kin)) continue;
                double want = p.FeudInherit * op;
                double now = Ensure(w, ch, y).Opinion;
                if (now > want) Change(w, ch, y, want - now, cause, false);
                Change(w, y, ch, 0.5 * want, cause, false);
                Chronicle(w, ch, y, "feud inherited", cause);
            }
        }

        /// <summary>A notable's end (Simulator.End): clients lose their patron; the spouse is widowed. A killed
        /// character hates the killer (frozen in their ties, so their house remembers it as a feud), and their living
        /// kin lose KillOpinion of the killer (the killer a half of that of them); kin who become rivals of the killer
        /// are chronicled (Bond "rivals", citing the killing). The killer: an assassination's plotter, a coup's leader,
        /// the general who won the battle or conquest, or the ruler who had a suppressed leader executed.</summary>
        public static void OnEnd(World w, Character ch)
        {
            var p = w.Params;
            foreach (int id in ch.Clients)
            {
                var c = w.CharacterById(id);
                if (c.PatronId == ch.Id) c.PatronId = -1;
                var rc = Get(c, ch.Id); if (rc != null) rc.Bonds &= ~Bond.Patron;
            }
            if (ch.PatronId > 0)
            {
                var pa = w.CharacterById(ch.PatronId);
                pa.Clients.Remove(ch.Id);
                var rp = Get(pa, ch.Id); if (rp != null) rp.Bonds &= ~Bond.Client;
            }
            // One who goes back to ordinary life is still married (Families.Step tells of their death); older rules took them for gone.
            if (ch.SpouseId > 0 && !(w.Realism && ch.Status == CharacterStatus.Returned)) { var sp = w.CharacterById(ch.SpouseId); if (sp.SpouseId == ch.Id) sp.SpouseId = -1; }
            if (!p.RelationsEnabled) return;
            var killing = Killing(w, ch, out var killer);
            if (killer == null) return;
            var rv = Ensure(w, ch, killer);
            rv.Opinion = -1; rv.Bonds |= Bond.Rival; rv.Cause = killing.Id; rv.LastSeason = w.Season;
            if (!killer.Alive) return; // the killer's house inherits it as a feud
            var kin = new List<Character>();
            foreach (var r in ch.Relations)
                if ((r.Bonds & (Bond.Kin | Bond.Spouse)) != 0) { var o = w.CharacterById(r.Other); if (o.Alive && o.Id != killer.Id) kin.Add(o); }
            foreach (var m in HouseMembers(w, ch.HouseId)) if (m.Id != killer.Id && !kin.Contains(m)) kin.Add(m);
            foreach (var k in kin)
            {
                if (HasBond(k, killer.Id, Bond.Kin) && k.HouseId == killer.HouseId) continue; // a house killing its own does not split it here
                Change(w, k, killer, -p.KillOpinion, killing.Id, false);
                Change(w, killer, k, -0.5 * p.KillOpinion, killing.Id, false);
                var a = Get(k, killer.Id); var b = Get(killer, k.Id);
                if ((a.Bonds & Bond.Rival) == 0 && 0.5 * (a.Opinion + b.Opinion) <= -p.FriendOpinion)
                {
                    a.Bonds = (a.Bonds | Bond.Rival) & ~Bond.Friend; b.Bonds = (b.Bonds | Bond.Rival) & ~Bond.Friend;
                    Chronicle(w, k, killer, "rivals", killing.Id);
                }
            }
        }

        /// <summary>The event that killed a character who just died, and who did it, or null.</summary>
        private static WorldEvent Killing(World w, Character ch, out Character killer)
        {
            killer = null;
            if (ch.Status != CharacterStatus.Dead || w.Chronicle.Count == 0) return null;
            var death = w.Chronicle[w.Chronicle.Count - 1];
            if (death.Type != WorldEventType.Death || death.CharacterId != ch.Id || death.Causes.Count == 0) return null;
            ulong cid = death.Causes[0];
            if (cid == 0 || cid > (ulong)w.Chronicle.Count) return null;
            var c = w.Chronicle[(int)cid - 1];
            if (c.Id != cid) return null;
            int who = -1;
            switch (c.Type)
            {
                case WorldEventType.Assassination: who = c.CharacterId; break;
                case WorldEventType.Coup: case WorldEventType.Battle: case WorldEventType.Conquest: who = c.CharacterId; break;
                case WorldEventType.Suppression:
                    if (c.Settlement > 0) { var pol = PolitySystem.Of(w, w.Settlements[c.Settlement - 1]); if (pol != null) who = pol.Ruler; }
                    break;
            }
            if (who <= 0 || who == ch.Id || who > w.Characters.Count) return null;
            killer = w.CharacterById(who);
            return c;
        }

        // ---------- each spring ----------

        /// <summary>Each spring, after MindSystem updates needs: opinion drift, meetings, last year's shared events,
        /// patrons' favours, friendships and rivalries, and trimming of the ties.</summary>
        public static void Step(World w)
        {
            var p = w.Params;
            if (!p.RelationsEnabled || w.Season < 0) return;
            var living = new List<Character>();
            foreach (var s in w.Settlements) foreach (var ch in s.Notables) if (ch.Alive) living.Add(ch);
            living.Sort((a, b) => a.Id.CompareTo(b.Id));
            var u = new Dictionary<int, double>(living.Count);
            foreach (var ch in living) u[ch.Id] = new Pcg32(SeedMix.Of(w.Seed, (ulong)ch.Id, (ulong)(uint)w.Season, RelationStreamTag)).NextDouble();
            var axes = new Dictionary<int, double[]>();
            double[] Ax(Character c) { if (!axes.TryGetValue(c.Id, out var e)) axes[c.Id] = e = c.EffectiveAxes(w.Defs); return e; }

            // Drift toward the baseline (ties to the living).
            foreach (var a in living)
                foreach (var r in a.Relations)
                {
                    var o = w.CharacterById(r.Other);
                    if (!o.Alive) continue;
                    double b = Baseline(w, a, o, r.Bonds, Ax(a), Ax(o));
                    r.Opinion = Clamp(r.Opinion + (b > r.Opinion ? p.DriftUp : p.DriftDown) * (b - r.Opinion));
                }

            Meetings(w);
            SharedEvents(w);
            Favours(w, living, u);
            Bonds(w, living);
            foreach (var a in living) Trim(w, a);
        }

        private static void Meet(World w, Character a, Character b)
        {
            if (a.Id == b.Id) return;
            Ensure(w, a, b).LastSeason = w.Season;
            Get(b, a.Id).LastSeason = w.Season;
        }

        private static void Meetings(World w)
        {
            var p = w.Params;
            var town = new List<Character>();
            foreach (var s in w.Settlements)
            {
                if (s.Notables.Count < 2) continue;
                town.Clear();
                foreach (var ch in s.Notables) if (ch.Status == CharacterStatus.Active) town.Add(ch);
                town.Sort((a, b) => { int c = b.Standing.CompareTo(a.Standing); return c != 0 ? c : a.Id.CompareTo(b.Id); });
                int n = Math.Min(town.Count, p.TownMeetCap);
                for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++) Meet(w, town[i], town[j]);
            }
            foreach (var pol in w.Polities)
            {
                if (pol.Ended || pol.Ruler <= 0) continue;
                var ruler = w.CharacterById(pol.Ruler);
                if (ruler.Status != CharacterStatus.Active) continue;
                foreach (int id in pol.Members)
                {
                    var s = w.Settlements[id - 1];
                    if (s.Id == ruler.Settlement) continue; // met in town
                    foreach (var ch in s.Notables) if (ch.Status == CharacterStatus.Active && ch.Standing >= p.CourtStanding) Meet(w, ruler, ch);
                }
            }
            foreach (var war in w.Wars)
            {
                if (war.Ended) continue;
                var ga = war.AttackerGeneral > 0 ? w.CharacterById(war.AttackerGeneral) : null;
                var gd = war.DefenderGeneral > 0 ? w.CharacterById(war.DefenderGeneral) : null;
                if (ga != null && ga.Status != CharacterStatus.Active) ga = null;
                if (gd != null && gd.Status != CharacterStatus.Active) gd = null;
                if (ga != null && gd != null) { Meet(w, ga, gd); Change(w, ga, gd, p.WarFoeOpinion, war.LastEvent); }
                MeetRuler(w, ga, w.Polities[war.Attacker - 1]);
                MeetRuler(w, gd, w.Polities[war.Defender - 1]);
            }
            for (int i = 0; i < w.Edges.Count && i < w.Routes.Count; i++)
            {
                if (!w.Routes[i].Road) continue;
                var sa = Links.At(w, w.Edges[i].A); var sb = Links.At(w, w.Edges[i].B);
                if (sa == null || sb == null || !sa.Alive || !sb.Alive) continue;
                var ma = TradeSystem.MerchantOf(w, sa); var mb = TradeSystem.MerchantOf(w, sb);
                if (ma != null && mb != null) Meet(w, ma, mb);
            }
        }

        private static void MeetRuler(World w, Character general, Polity pol)
        {
            if (general == null || pol.Ruler <= 0 || pol.Ruler == general.Id) return;
            var r = w.CharacterById(pol.Ruler);
            if (r.Status == CharacterStatus.Active) Meet(w, general, r);
        }

        /// <summary>Last year's battles, victories and suppressions move the opinions of those involved.</summary>
        private static void SharedEvents(World w)
        {
            var p = w.Params;
            int i = w.Chronicle.Count;
            while (i > 0 && w.Chronicle[i - 1].Season >= w.Season - 4) i--;
            for (; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                if (e.Season >= w.Season) break;
                switch (e.Type)
                {
                    case WorldEventType.Battle:
                    {
                        if (e.War <= 0 || e.CharacterId <= 0) break;
                        var war = w.Wars[e.War - 1];
                        int lose = e.CharacterId == war.AttackerGeneral ? war.DefenderGeneral : e.CharacterId == war.DefenderGeneral ? war.AttackerGeneral : -1;
                        if (lose <= 0) break;
                        var win = w.CharacterById(e.CharacterId); var lo = w.CharacterById(lose);
                        if (win.Alive && lo.Alive) Change(w, lo, win, p.BattleOpinion, e.Id, false);
                        break;
                    }
                    case WorldEventType.Peace:
                    {
                        if (e.War <= 0) break;
                        var war = w.Wars[e.War - 1];
                        if (war.Winner <= 0) break;
                        var pol = w.Polities[war.Winner - 1];
                        int gen = war.Winner == war.Attacker ? war.AttackerGeneral : war.DefenderGeneral;
                        if (gen <= 0 || pol.Ruler <= 0 || gen == pol.Ruler) break;
                        var g = w.CharacterById(gen); var r = w.CharacterById(pol.Ruler);
                        if (g.Alive && r.Alive) Change(w, g, r, p.VictoryOpinion, e.Id);
                        break;
                    }
                    case WorldEventType.Suppression:
                    {
                        if (e.CharacterId <= 0 || e.Settlement <= 0) break;
                        var pol = PolitySystem.Of(w, w.Settlements[e.Settlement - 1]);
                        if (pol == null || pol.Ruler <= 0 || pol.Ruler == e.CharacterId) break;
                        var ruler = w.CharacterById(pol.Ruler); var victim = w.CharacterById(e.CharacterId);
                        if (!ruler.Alive) break;
                        if (victim.Alive) Change(w, victim, ruler, p.SuppressedOpinion, e.Id, false);
                        foreach (var r in victim.Relations.ToArray())
                        {
                            if ((r.Bonds & (Bond.Kin | Bond.Spouse | Bond.Friend)) == 0 || r.Other == ruler.Id) continue;
                            var k = w.CharacterById(r.Other);
                            if (k.Alive) Change(w, k, ruler, p.KinShare * p.SuppressedOpinion, e.Id, false);
                        }
                        break;
                    }
                }
            }
        }

        /// <summary>Patrons pay favours from their wealth, or lose their clients' regard; clients who turn leave.</summary>
        private static void Favours(World w, List<Character> living, Dictionary<int, double> u)
        {
            var p = w.Params;
            var clients = new List<Character>();
            foreach (var pa in living)
            {
                if (pa.Clients.Count == 0) continue;
                clients.Clear();
                foreach (int id in pa.Clients.ToArray())
                {
                    var c = w.CharacterById(id);
                    if (c.Alive && c.PatronId == pa.Id) clients.Add(c); else pa.Clients.Remove(id);
                }
                if (clients.Count == 0) continue;
                bool pay = pa.Status == CharacterStatus.Active && pa.Wealth >= p.FavourMin;
                double each = 0;
                if (pay) { double gift = p.FavourShare * pa.Wealth; pa.Wealth -= gift; each = gift / clients.Count; }
                foreach (var c in clients)
                {
                    if (pay) { c.Wealth += each; Change(w, c, pa, p.FavourOpinion, 0, false); }
                    else Change(w, c, pa, -p.UnpaidOpinion, 0, false);
                    if (pa.Standing < c.Standing) Change(w, c, pa, -p.WeakPatronOpinion, 0, false);
                    double op = Opinion(c, pa.Id);
                    if (op < p.BetrayOpinion) Betray(w, c, pa);
                    else if (!pay && op < 0 && u.TryGetValue(c.Id, out var uc) && uc < p.ClientLeave) Leave(w, c, pa);
                }
            }
        }

        /// <summary>A client turns on their patron: leaves them (Bond "betrayed"), and the patron resents it.</summary>
        public static void Betray(World w, Character client, Character patron)
        {
            var r = Get(client, patron.Id);
            ulong cause = r != null ? r.Cause : 0;
            Leave(w, client, patron);
            Change(w, patron, client, w.Params.BetrayedOpinion, 0, false);
            var ev = Chronicle(w, client, patron, "betrayed", cause);
            if (r != null) r.Cause = ev.Id;
        }

        /// <summary>Friend and Rival bonds from the pair's mean opinion, with hysteresis; notable pairs are chronicled.</summary>
        private static void Bonds(World w, List<Character> living)
        {
            var p = w.Params;
            double on = p.FriendOpinion, off = p.FriendOpinion - p.BondHysteresis;
            foreach (var a in living)
                foreach (var r in a.Relations)
                {
                    if (r.Other <= a.Id) continue;
                    var o = w.CharacterById(r.Other);
                    if (!o.Alive) continue;
                    var q = Get(o, a.Id);
                    double m = q != null ? 0.5 * (r.Opinion + q.Opinion) : r.Opinion;
                    Bond before = r.Bonds, set = Bond.None, clear = Bond.None;
                    bool fr = (before & Bond.Friend) != 0, rv = (before & Bond.Rival) != 0;
                    if (!fr && m >= on) set |= Bond.Friend; else if (fr && m < off) clear |= Bond.Friend;
                    if (!rv && m <= -on) set |= Bond.Rival; else if (rv && m > -off) clear |= Bond.Rival;
                    if (set == Bond.None && clear == Bond.None) continue;
                    r.Bonds = (r.Bonds | set) & ~clear;
                    if (q != null) q.Bonds = (q.Bonds | set) & ~clear;
                    bool kin = (r.Bonds & Bond.Kin) != 0;
                    bool notable = NotablePair(w, a, o);
                    ulong cause = r.Cause != 0 ? r.Cause : q != null ? q.Cause : 0;
                    if ((set & Bond.Friend) != 0 && notable && !kin) Chronicle(w, a, o, "friends", cause);
                    if ((set & Bond.Rival) != 0 && (notable || kin)) Chronicle(w, a, o, "rivals", cause);
                    if ((clear & Bond.Rival) != 0 && (notable || kin)) Chronicle(w, a, o, "reconciled", cause);
                }
        }

        /// <summary>A pair worth the chronicle: both of high peak standing, or a ruler with someone of standing.</summary>
        public static bool NotablePair(World w, Character a, Character b)
        {
            var p = w.Params;
            if (a.PeakStanding >= p.BondStanding && b.PeakStanding >= p.BondStanding) return true;
            if (a.Role == CharacterRole.Ruler && b.PeakStanding >= p.RulerBondStanding) return true;
            if (b.Role == CharacterRole.Ruler && a.PeakStanding >= p.RulerBondStanding) return true;
            return false;
        }

        /// <summary>Keeps at most MaxTies: drops the weakest tie to the dead or long unseen, else the weakest plain tie
        /// (no friend or rival); kin, spouse, patron and client ties are never dropped.</summary>
        private static void Trim(World w, Character a)
        {
            var p = w.Params;
            while (a.Relations.Count > p.MaxTies)
            {
                int pick = -1; double weakest = double.MaxValue; bool pickFaded = false;
                for (int i = 0; i < a.Relations.Count; i++)
                {
                    var r = a.Relations[i];
                    if ((r.Bonds & Kept) != 0) continue;
                    var o = w.CharacterById(r.Other);
                    bool faded = !o.Alive || w.Season - r.LastSeason > 4 * p.ForgetYears;
                    if (!faded && (r.Bonds & (Bond.Friend | Bond.Rival)) != 0) continue;
                    double s = Math.Abs(r.Opinion);
                    if ((faded && !pickFaded) || (faded == pickFaded && s < weakest)) { pick = i; weakest = s; pickFaded = faded; }
                }
                if (pick < 0) return;
                a.Relations.RemoveAt(pick);
            }
        }

        private static WorldEvent Chronicle(World w, Character a, Character b, string detail, ulong cause)
        {
            var ev = w.NewEvent(WorldEventType.Bond, a.Settlement > 0 ? w.Settlements[a.Settlement - 1] : null, 0);
            ev.CharacterId = a.Id; ev.OtherCharacter = b.Id; ev.Detail = detail;
            if (cause != 0 && cause < ev.Id) ev.Causes.Add(cause);
            return ev;
        }

        private static double Clamp(double x) { return x < -1 ? -1 : x > 1 ? 1 : x; }
    }
}
