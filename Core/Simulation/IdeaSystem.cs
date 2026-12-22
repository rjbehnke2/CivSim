using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Beliefs and customs (M6), once a year in spring, after the links step:
    ///   1. founding: notables found ideas (a believer's belief is a schism of their own); first disciples convert
    ///   2. spread, per settlement and cohort: contact with local holders and exposure from linked settlements (more with
    ///      trade); beliefs are exclusive (switching is harder against orthodox faiths); holders drop ideas over time;
    ///      a movement spreads its leader's ideas faster; an idea reaching a new settlement may arrive as a variant;
    ///      customs crowd each other out; below the holder floor (local share plus pull from outside) an idea is dropped
    ///      from the settlement (M18), so ideas die and the ideas held per cohort stay bounded
    ///   3. syncretism: two strong beliefs in one settlement may merge into a new one
    ///   4. bookkeeping: holders, extinction (no cohort and no notable holds it; the Idea stays, so ids, the chronicle
    ///      and saves still resolve it), majority beliefs (chronicled), each settlement's idea effects
    /// Migration, aging, births and deaths carry ideas with the people (cohort idea counts).
    /// </summary>
    public static class IdeaSystem
    {
        public const ulong IdeaStreamTag = 0x1DEA;
        private static readonly string[] Syllables = { "ka", "lo", "mi", "ra", "tu", "sen", "dar", "vel", "or", "an", "is", "el", "mor", "ta", "ne", "ush", "ri", "pa", "zon", "ith" };

        /// <summary>The settlement-wide effect of held ideas on an axis (0 before any idea reaches it).</summary>
        public static double Effect(Settlement s, int axis) { return s.IdeaEffect == null ? 0 : s.IdeaEffect[axis]; }

        public static void Step(World w)
        {
            foreach (var s in w.Settlements) if (s.IdeaEffect == null) s.IdeaEffect = new double[w.Defs.Axes.Length];
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, IdeaStreamTag));
            if (w.Season >= 0) FoundIdeas(w, rng);
            if (w.Ideas.Count == 0) return;
            Spread(w, rng);
            Syncretism(w, rng);
            Bookkeeping(w);
        }

        // ---------- founding ----------

        private static void FoundIdeas(World w, Pcg32 rng)
        {
            var p = w.Params;
            int n = w.Settlements.Count;
            for (int si = 0; si < n; si++)
            {
                var s = w.Settlements[si];
                if (!s.Alive) continue;
                for (int i = 0; i < s.Notables.Count; i++)
                {
                    var ch = s.Notables[i];
                    double u = rng.NextDouble();
                    if (ch.Status != CharacterStatus.Active || ch.FoundedIdea >= 0 || ch.Role == CharacterRole.Priest || ch.Role == CharacterRole.Merchant) continue; // priests keep their faith; merchants carry ideas, they don't found them (M11)
                    var c = s.Main(Math.Max(0, Math.Min(s.BandCount - 1, ch.AgeYears / AgeBands.Width)));
                    var eff = ch.EffectiveAxes(w.Defs);
                    double curZ = Math.Max(-3, Math.Min(3, c.AxisZ(DefaultDefs.Curiosity, eff[DefaultDefs.Curiosity])));
                    bool visionary = Array.IndexOf(ch.Traits, DefaultDefs.Visionary) >= 0;
                    double chance = p.IdeaFoundRate * Math.Exp(p.IdeaFoundCuriosity * curZ) * (visionary ? p.VisionaryBoost : 1) * (0.5 + ch.Standing);
                    if (u >= chance) continue;
                    Found(w, s, ch, c, rng);
                }
            }
        }

        /// <summary>A notable founds an idea: effects from their personality, appeal by luck; they and their first
        /// disciples hold it.</summary>
        public static Idea Found(World w, Settlement s, Character ch, Cohort reference, Pcg32 rng, bool forceBelief = false, WorldEvent cause = null)
        {
            var p = w.Params;
            int nA = w.Defs.Axes.Length;
            var eff = ch.EffectiveAxes(w.Defs);
            double orthZ = reference.AxisZ(DefaultDefs.Orthodoxy, eff[DefaultDefs.Orthodoxy]);
            bool zealot = Array.IndexOf(ch.Traits, DefaultDefs.Zealot) >= 0;
            int heldBelief = -1;
            foreach (var id in ch.Ideas) if (w.IdeaById(id).IsBelief) heldBelief = id;
            bool belief = forceBelief || zealot || orthZ > 0.5 || heldBelief > 0;
            var idea = new Idea
            {
                Id = w.Ideas.Count + 1, Kind = belief ? IdeaKind.Belief : IdeaKind.Custom, Effects = new double[nA],
                FounderId = ch.Id, OriginSettlement = s.Id, FoundedSeason = w.Season,
            };
            for (int a = 0; a < nA; a++)
            {
                double z = Math.Max(-3, Math.Min(3, reference.AxisZ(a, eff[a])));
                idea.Effects[a] = p.IdeaEffectScale * Math.Tanh(z / 2) + p.IdeaEffectNoise * rng.NextGaussian();
            }
            if (belief) idea.Effects[DefaultDefs.Orthodoxy] += p.BeliefOrthodoxy;
            if (heldBelief > 0)
            {
                // A schism keeps much of the parent faith.
                var parent = w.IdeaById(heldBelief);
                for (int a = 0; a < nA; a++) idea.Effects[a] = 0.5 * (idea.Effects[a] + parent.Effects[a]);
                idea.Parents.Add(heldBelief);
            }
            idea.Appeal = Math.Exp(p.AppealSpread * rng.NextGaussian());
            idea.Name = MakeName(belief, rng);
            w.Ideas.Add(idea);

            var ev = w.NewEvent(heldBelief > 0 ? WorldEventType.Schism : WorldEventType.IdeaFounded, s, 0);
            ev.CharacterId = ch.Id;
            ev.Detail = (belief ? "belief " : "custom ") + idea.Name + (heldBelief > 0 ? ", breaking from " + w.IdeaById(heldBelief).Name : "");
            if (heldBelief > 0) ev.Causes.Add(w.IdeaById(heldBelief).FoundedEvent);
            if (cause != null) ev.Causes.Add(cause.Id);
            for (int i = s.Recent.Count - 1; i >= 0; i--)
                if (s.Recent[i].Type == WorldEventType.Riot && s.Recent[i].CharacterId == ch.Id) { ev.Causes.Add(s.Recent[i].Id); break; }
            idea.FoundedEvent = ev.Id;

            // The founder holds it (a schism replaces the old belief).
            if (heldBelief > 0) ch.Ideas.Remove(heldBelief);
            AddSorted(ch.Ideas, idea.Id);
            ch.FoundedIdea = idea.Id;

            // First disciples: the founder's movement if they lead one, else a share of the settlement's adults.
            long disciples = 0;
            var faction = Groups.LeadersFaction(w, ch);
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b])
                {
                    bool inFaction = faction != null && c.Key.Group == faction.Id;
                    double share = inFaction ? p.FactionDiscipleShare : (faction != null ? 0.25 : 1) * p.DiscipleShare;
                    disciples += Convert(c, idea, Simulator.StochasticRound(share * c.Count, rng), rng);
                }
            ch.Biography.Add("Season " + w.Season + ": founded " + (belief ? "the belief " + idea.Name : idea.Name) + " (" + disciples + " first followers, event " + ev.Id + ").");
            return idea;
        }

        /// <summary>Make up to k non-holders of a cohort hold an idea (for a belief, people without one first, then
        /// believers of others in proportion). Returns how many converted.</summary>
        private static long Convert(Cohort c, Idea idea, long k, Pcg32 rng)
        {
            long n = c.Count, held = c.Ideas.Get(idea.Id);
            k = Math.Min(k, n - held);
            if (k <= 0) return 0;
            if (!idea.IsBelief) { c.Ideas.Add(idea.Id, false, k); return k; }
            long free = n - c.Ideas.BeliefTotal();
            long fromFree = Math.Min(k, free);
            long rest = k - fromFree;
            if (rest > 0)
            {
                long others = c.Ideas.BeliefTotal() - held;
                for (int i = c.Ideas.Count - 1; i >= 0 && rest > 0 && others > 0; i--)
                {
                    if (!c.Ideas.IsBeliefAt(i) || c.Ideas.IdAt(i) == idea.Id) continue;
                    long take = Math.Min(rest, (long)Math.Ceiling((double)k * c.Ideas.CountAt(i) / others));
                    take = Math.Min(take, c.Ideas.CountAt(i));
                    int id = c.Ideas.IdAt(i);
                    c.Ideas.Add(id, true, -take);
                    rest -= take; fromFree += take;
                }
            }
            c.Ideas.Add(idea.Id, true, fromFree);
            return fromFree;
        }

        // ---------- spread ----------

        private static void Spread(World w, Pcg32 rng)
        {
            var p = w.Params;
            int nS = w.Settlements.Count, nI = w.Ideas.Count;
            // Local shares, from the state at the start of the step. M16 performance: present[si] lists, ascending, the
            // ideas held there (share > 0); the loops below visit only those, since every term they skip adds zero.
            var share = new double[nS][];
            var present = new List<int>[nS];
            var pops = new long[nS]; // nobody moves during the step, so each population is read once
            for (int si = 0; si < nS; si++)
            {
                var s = w.Settlements[si];
                share[si] = new double[nI + 1];
                var here = present[si] = new List<int>();
                long pop = pops[si] = s.Population;
                if (!s.Alive || pop <= 0) continue;
                var row = share[si];
                foreach (var c in s.AllCohorts)
                    for (int i = 0; i < c.Ideas.Count; i++)
                    {
                        int id = c.Ideas.IdAt(i);
                        if (row[id] == 0) here.Add(id);
                        row[id] += c.Ideas.CountAt(i);
                    }
                here.Sort();
                foreach (int j in here) row[j] /= pop;
            }
            // Exposure from neighbours, more along busy trade links.
            var exposure = new double[nS][];
            for (int si = 0; si < nS; si++) exposure[si] = new double[nI + 1];
            foreach (var e in w.Edges)
            {
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                if (a == null || b == null || !a.Alive || !b.Alive || pops[a.Id - 1] <= 0 || pops[b.Id - 1] <= 0) continue;
                double need = Simulator.AnnualConsumption(a, p) + Simulator.AnnualConsumption(b, p);
                double trade = p.TradeEnabled ? TradeSystem.LinkTrade(w, a, b) // M11: ideas travel with merchants
                    : Math.Min(1, (a.FoodTradedYear + b.FoodTradedYear + a.GoodsTradedYear + b.GoodsTradedYear) / Math.Max(1, 0.1 * need));
                double k = p.IdeaContactRate * Map.Access(e.Distance, p) * (1 + p.IdeaTradeWeight * trade);
                // A religion spreads faster along its holy site's links (pilgrims).
                foreach (int j in present[b.Id - 1])
                {
                    var idea = w.IdeaById(j);
                    double kj = idea.Temples > 0 && (idea.HolySite == a.Id || idea.HolySite == b.Id) ? k * (1 + p.HolySiteContact) : k;
                    exposure[a.Id - 1][j] += kj * share[b.Id - 1][j];
                }
                foreach (int j in present[a.Id - 1])
                {
                    var idea = w.IdeaById(j);
                    double kj = idea.Temples > 0 && (idea.HolySite == a.Id || idea.HolySite == b.Id) ? k * (1 + p.HolySiteContact) : k;
                    exposure[b.Id - 1][j] += kj * share[a.Id - 1][j];
                }
            }

            // Caravans and distant traders (M11) bring the ideas of their home towns.
            for (int si = 0; si < nS; si++)
                foreach (var (from, str) in w.Settlements[si].Contacts)
                {
                    double k = p.IdeaContactRate * p.ContactIdeas * str;
                    foreach (int j in present[from - 1]) exposure[si][j] += k * share[from - 1][j];
                }

            // A notable preaching (M12) exposes their town to their idea.
            for (int si = 0; si < nS; si++)
            {
                var s = w.Settlements[si];
                if (s.PreachIdea > 0 && s.PreachIdea <= nI) exposure[si][s.PreachIdea] += p.PreachExposure * s.PreachStrength;
            }

            // An official faith is carried from the capital to every member (M9).
            for (int si = 0; si < nS; si++)
            {
                int of = PolitySystem.OfficialFaith(w, w.Settlements[si], out var capital);
                if (of != 0 && of <= nI) exposure[si][of] += p.OfficialFaithExposure * share[capital.Id - 1][of];
            }

            var held = new long[nI + 1]; // SpreadInCohort's snapshot, zeroed after each cohort
            ResetResistance(nI + 1);
            var touched = new List<int>();
            for (int si = 0; si < nS; si++)
            {
                var s = w.Settlements[si];
                if (!s.Alive || pops[si] <= 0) continue;
                // The ideas with a local share or some exposure here, ascending: the only ones the loops below act on.
                touched.Clear();
                var sh = share[si]; var ex = exposure[si];
                // M18: below the floor (local share plus pull from outside), an idea is dropped here and isn't taken up.
                for (int j = 1; j <= nI; j++)
                {
                    if (sh[j] <= 0 && ex[j] <= 0) continue;
                    if (BelowFloor(w, s, j, sh[j] + ex[j])) { if (sh[j] > 0) DropHere(s, j); continue; }
                    touched.Add(j);
                }
                // An idea reaching this settlement for the first time may arrive changed.
                var variant = new Dictionary<int, int>();
                foreach (int j in touched)
                {
                    if (share[si][j] > 0 || exposure[si][j] <= 0 || w.IdeaById(j).Extinct || s.SeenIdeas.Contains(j)) continue;
                    double u = rng.NextDouble();
                    // Only founded or blended ideas throw off variants, so variants can't cascade.
                    if (u < p.IdeaVariantChance && !w.IdeaById(j).IsVariant) variant[j] = -1; // created on the first adoption
                    s.SeenIdeas.Add(j); // the roll happens once per idea and settlement
                }
                // Leaders' ideas spread faster in their movements.
                var boosted = new Dictionary<int, List<int>>();
                foreach (var gid in s.GroupIds)
                {
                    var g = w.Groups[gid];
                    if (g.Kind != GroupKind.Faction || g.LeaderId < 0) continue;
                    var leader = w.CharacterById(g.LeaderId);
                    if (leader.Status == CharacterStatus.Active && leader.Ideas.Count > 0) boosted[gid] = leader.Ideas;
                }
                for (int b = 1; b < s.BandCount; b++)
                    foreach (var c in s.Bands[b])
                        SpreadInCohort(w, s, c, share[si], exposure[si], variant, boosted, touched, held, rng);
            }
        }

        /// <summary>True if an idea is below the holder floor in a settlement (M18): extinct, or its local share plus
        /// exposure is under IdeaFloorShare and it isn't a faith kept by a standing temple there or by its holy site.</summary>
        private static bool BelowFloor(World w, Settlement s, int id, double pull)
        {
            var idea = w.IdeaById(id);
            if (idea.Extinct) return true;
            double floor = w.Params.IdeaFloorShare;
            if (floor <= 0 || pull >= floor) return false;
            if (idea.IsBelief && idea.Temples > 0)
            {
                if (idea.HolySite == s.Id) return false;
                if (s.TempleId > 0) { var t = w.Temples[s.TempleId - 1]; if (!t.Closed && t.Faith == id) return false; }
            }
            return true;
        }

        /// <summary>Drop an idea from every cohort of a settlement (no draws; notables keep theirs).</summary>
        private static void DropHere(Settlement s, int id)
        {
            foreach (var c in s.AllCohorts)
            {
                long k = c.Ideas.Get(id);
                if (k > 0) c.Ideas.Add(id, false, -k);
            }
        }

        private static void SpreadInCohort(World w, Settlement s, Cohort c, double[] share, double[] exposure, Dictionary<int, int> variant,
                                           Dictionary<int, List<int>> boosted, List<int> touched, long[] held, Pcg32 rng)
        {
            var p = w.Params;
            long n = c.Count;
            if (n <= 0) return;
            int nI = share.Length - 1; // ideas that existed at the start of the step (variants made now spread next year)
            double open = c.AxisMean(DefaultDefs.Curiosity) - c.AxisMean(DefaultDefs.Orthodoxy)
                        + s.IdeaEffect[DefaultDefs.Curiosity] - s.IdeaEffect[DefaultDefs.Orthodoxy];
            double recep = Math.Exp(p.IdeaOpenness * open) * (1 + p.IdeaHardship * c.Grievance);
            // Crises of faith (M7): after a famine or plague, orthodox faiths deepen and the rest are tested.
            bool crisis = s.LastCrisis != null && w.Season - s.LastCrisisSeason <= 4 * p.CrisisYears;
            if (crisis)
            {
                bool orthodoxMajority = s.MajorityBelief > 0 && w.IdeaById(s.MajorityBelief).Effects[DefaultDefs.Orthodoxy] > p.CrisisOrthodoxy;
                recep *= orthodoxMajority ? p.CrisisDeepen : 1 + p.CrisisOpenness;
            }
            boosted.TryGetValue(c.Key.Group, out var leaderIdeas);
            // Snapshot of this cohort's holders (a shared buffer, all zero on entry and cleared on the way out). Every
            // idea held is in touched, as the cohort's holders count towards the local share.
            var heldIds = _heldIds ?? (_heldIds = new List<int>());
            heldIds.Clear();
            for (int i = 0; i < c.Ideas.Count; i++) if (c.Ideas.IdAt(i) <= nI) { held[c.Ideas.IdAt(i)] = c.Ideas.CountAt(i); heldIds.Add(c.Ideas.IdAt(i)); }
            long believers = c.Ideas.BeliefTotal();
            // M18: customs crowd each other out: each is dropped faster the more of the other customs' holders the
            // cohort has past CustomRoom customs' worth.
            long customs = 0;
            foreach (int j in heldIds) if (!w.IdeaById(j).IsBelief) customs += held[j];

            foreach (int j in touched)
            {
                var idea = w.IdeaById(j);
                double h = share[j] + exposure[j];
                if (h <= 0 && held[j] == 0) continue;
                double boost = leaderIdeas != null && leaderIdeas.Contains(j) ? 1 + p.FactionIdeaBoost : 1;
                double rate = Math.Min(0.9, p.IdeaSpreadRate * idea.Appeal * Math.Min(1, h) * recep * boost);
                // Holders drop it.
                double dropRate = idea.IsBelief ? p.IdeaDropRate
                    : p.IdeaDropRate * Math.Exp(p.CustomCrowding * Math.Max(0, (double)(customs - held[j]) / n - p.CustomRoom));
                if (crisis && idea.IsBelief) dropRate *= idea.Effects[DefaultDefs.Orthodoxy] > p.CrisisOrthodoxy ? p.CrisisDeepen : 1 + p.CrisisDoubt;
                long drop = Simulator.StochasticRound(dropRate * held[j], rng);
                if (drop > 0) c.Ideas.Add(j, idea.IsBelief, -Math.Min(drop, c.Ideas.Get(j)));
                if (rate <= 0) continue;
                long gain;
                if (!idea.IsBelief) gain = Simulator.StochasticRound(rate * (n - held[j]), rng);
                else
                {
                    // Free people first; believers of other faiths at a lower rate, less from orthodox ones.
                    double fromOthers = 0;
                    for (int i = 0; i < c.Ideas.Count; i++)
                    {
                        int k = c.Ideas.IdAt(i);
                        if (!c.Ideas.IsBeliefAt(i) || k == j) continue;
                        fromOthers += c.Ideas.CountAt(i) * OrthodoxyResistance(w, k);
                    }
                    gain = Simulator.StochasticRound(rate * (Math.Max(0, n - believers) + p.BeliefSwitch * fromOthers), rng);
                }
                if (gain <= 0) continue;
                var target = idea;
                if (variant.TryGetValue(j, out int vid))
                {
                    if (vid < 0) { target = Variant(w, s, idea, rng); variant[j] = target.Id; }
                    else target = w.IdeaById(vid);
                }
                long got = Convert(c, target, gain, rng);
                if (idea.IsBelief) believers = c.Ideas.BeliefTotal();
                if (got > 0 && target != idea && target.Holders == 0) target.Holders = got;
            }
            foreach (int j in heldIds) held[j] = 0;
            c.Ideas.Clamp(n);
        }

        [ThreadStatic] private static List<int> _heldIds;

        // M16 performance: exp(-max(0, orthodoxy)) per belief, memoized for one Spread pass (an idea's effects are fixed
        // once it is made, and the same input gives the same bits).
        [ThreadStatic] private static double[] _resistance;

        private static void ResetResistance(int n)
        {
            if (_resistance == null || _resistance.Length < n) _resistance = new double[Math.Max(64, 2 * n)];
            for (int i = 0; i < _resistance.Length; i++) _resistance[i] = double.NaN;
        }

        private static double OrthodoxyResistance(World w, int id)
        {
            var r = _resistance;
            if (id >= r.Length)
            {
                int old = r.Length;
                Array.Resize(ref _resistance, Math.Max(2 * old, id + 1));
                r = _resistance;
                for (int i = old; i < r.Length; i++) r[i] = double.NaN;
            }
            double v = r[id];
            if (double.IsNaN(v)) r[id] = v = Math.Exp(-Math.Max(0, w.IdeaById(id).Effects[DefaultDefs.Orthodoxy]));
            return v;
        }

        /// <summary>A variant arising as an idea reaches a new settlement (no founder): the parent's effects plus noise.</summary>
        private static Idea Variant(World w, Settlement s, Idea parent, Pcg32 rng)
        {
            var p = w.Params;
            var idea = new Idea
            {
                Id = w.Ideas.Count + 1, Kind = parent.Kind, Effects = new double[parent.Effects.Length], OriginSettlement = s.Id, FoundedSeason = w.Season,
                Appeal = parent.Appeal * Math.Exp(0.5 * p.AppealSpread * rng.NextGaussian()),
            };
            for (int a = 0; a < idea.Effects.Length; a++) idea.Effects[a] = parent.Effects[a] + p.IdeaMutationNoise * rng.NextGaussian();
            idea.Parents.Add(parent.Id);
            idea.Name = MakeName(parent.IsBelief, rng);
            w.Ideas.Add(idea);
            var ev = w.NewEvent(WorldEventType.Schism, s, 0);
            ev.Detail = (parent.IsBelief ? "belief " : "custom ") + idea.Name + ", a local variant of " + parent.Name;
            ev.Causes.Add(parent.FoundedEvent);
            idea.FoundedEvent = ev.Id;
            return idea;
        }

        // ---------- syncretism ----------

        private static void Syncretism(World w, Pcg32 rng)
        {
            var p = w.Params;
            int nS = w.Settlements.Count;
            for (int si = 0; si < nS; si++)
            {
                var s = w.Settlements[si];
                long pop = s.Population;
                if (!s.Alive || pop <= 0) continue;
                // The two most-held beliefs here.
                var count = new Dictionary<int, long>();
                foreach (var c in s.AllCohorts)
                    for (int i = 0; i < c.Ideas.Count; i++)
                        if (c.Ideas.IsBeliefAt(i)) { count.TryGetValue(c.Ideas.IdAt(i), out long v); count[c.Ideas.IdAt(i)] = v + c.Ideas.CountAt(i); }
                int a = 0, b = 0;
                foreach (var kv in count)
                {
                    if (a == 0 || kv.Value > count[a] || (kv.Value == count[a] && kv.Key < a)) { b = a; a = kv.Key; }
                    else if (b == 0 || kv.Value > count[b] || (kv.Value == count[b] && kv.Key < b)) b = kv.Key;
                }
                double u = rng.NextDouble();
                if (a == 0 || b == 0 || count[a] < p.SyncretismShare * pop || count[b] < p.SyncretismShare * pop || u >= p.SyncretismRate) continue;
                var A = w.IdeaById(Math.Min(a, b)); var B = w.IdeaById(Math.Max(a, b));
                var idea = new Idea
                {
                    Id = w.Ideas.Count + 1, Kind = IdeaKind.Belief, Effects = new double[A.Effects.Length], OriginSettlement = s.Id, FoundedSeason = w.Season,
                    Appeal = Math.Sqrt(A.Appeal * B.Appeal) * Math.Exp(0.5 * p.AppealSpread * rng.NextGaussian()),
                };
                for (int x = 0; x < idea.Effects.Length; x++) idea.Effects[x] = 0.5 * (A.Effects[x] + B.Effects[x]) + p.IdeaMutationNoise * rng.NextGaussian();
                idea.Parents.Add(A.Id); idea.Parents.Add(B.Id);
                idea.Name = MakeName(true, rng);
                w.Ideas.Add(idea);
                var ev = w.NewEvent(WorldEventType.Syncretism, s, 0);
                ev.Detail = "belief " + idea.Name + ", blending " + A.Name + " and " + B.Name;
                ev.Causes.Add(A.FoundedEvent); ev.Causes.Add(B.FoundedEvent);
                idea.FoundedEvent = ev.Id;
                foreach (var c in s.AllCohorts)
                {
                    long move = Simulator.StochasticRound(p.SyncretismConvert * (c.Ideas.Get(A.Id) + c.Ideas.Get(B.Id)), rng);
                    Convert(c, idea, move, rng);
                }
            }
        }

        // ---------- bookkeeping ----------

        public static void Bookkeeping(World w)
        {
            var p = w.Params;
            int nI = w.Ideas.Count, nA = w.Defs.Axes.Length;
            var holders = new long[nI + 1];
            var places = new int[nI + 1];
            // M16 performance: one local-count buffer for every settlement, and the ideas held there in ascending order,
            // so the loops visit only those (the same order and the same sums as scanning every idea).
            var local = new long[nI + 1];
            var here = new List<int>();
            foreach (var s in w.Settlements)
            {
                if (s.IdeaEffect == null) s.IdeaEffect = new double[nA];
                Array.Clear(s.IdeaEffect, 0, nA);
                long pop = s.Population;
                if (!s.Alive || pop <= 0) continue;
                foreach (int j in here) local[j] = 0;
                here.Clear();
                foreach (var c in s.AllCohorts)
                    for (int i = 0; i < c.Ideas.Count; i++)
                    {
                        int id = c.Ideas.IdAt(i);
                        if (local[id] == 0) here.Add(id);
                        local[id] += c.Ideas.CountAt(i);
                    }
                here.Sort();
                foreach (var ch in s.Notables) foreach (var id in ch.Ideas) holders[id]++;
                foreach (int j in here) s.SeenIdeas.Add(j);
                int major = 0; long best = 0; double shareSum = 0;
                foreach (int j in here)
                {
                    holders[j] += local[j];
                    var idea = w.IdeaById(j);
                    if (local[j] >= 0.1 * pop) places[j]++;
                    double f = (double)local[j] / pop;
                    shareSum += f;
                    for (int a = 0; a < nA; a++) s.IdeaEffect[a] += f * idea.Effects[a];
                    if (idea.IsBelief && local[j] > best) { best = local[j]; major = j; }
                }
                // Many customs don't stack beyond one idea's worth: past a total share of 1, the effect is the average.
                if (shareSum > 1) for (int a = 0; a < nA; a++) s.IdeaEffect[a] /= shareSum;
                // Conversion: a belief newly holding a majority here.
                if (major > 0 && best >= p.MajorityShare * pop && major != s.MajorityBelief)
                {
                    var ev = w.NewEvent(WorldEventType.Conversion, s, (double)best / pop);
                    ev.Detail = "most people now hold " + w.IdeaById(major).Name;
                    ev.Causes.Add(w.IdeaById(major).FoundedEvent);
                    s.MajorityBelief = major;
                }
                else if (s.MajorityBelief > 0 && local[s.MajorityBelief] < 0.5 * p.MajorityShare * pop) s.MajorityBelief = 0;
            }
            for (int j = 1; j <= nI; j++)
            {
                var idea = w.IdeaById(j);
                if (idea.Extinct) continue;
                idea.Holders = holders[j];
                idea.PeakHolders = Math.Max(idea.PeakHolders, holders[j]);
                idea.PeakSettlements = Math.Max(idea.PeakSettlements, places[j]);
                if (holders[j] > 0) continue;
                idea.Extinct = true;
                idea.ExtinctSeason = w.Season;
                if (idea.PeakHolders < p.ChronicleIdeaMin) continue;
                var ev = w.NewEvent(WorldEventType.IdeaExtinct, null, 0);
                ev.Detail = idea.Name + " died out (peak " + idea.PeakHolders + " holders in " + idea.PeakSettlements + " settlements)";
                ev.Causes.Add(idea.FoundedEvent);
            }
        }

        // ---------- characters ----------

        /// <summary>A promoted person takes the ideas they held in their cohort (one draw per idea; at most one belief).</summary>
        public static void TakeIdeas(World w, Cohort c, Character ch, Pcg32 rng)
        {
            long n = c.Count + 1; // the cohort before the promotion
            bool hasBelief = false;
            for (int i = 0; i < c.Ideas.Count; i++)
            {
                double u = rng.NextDouble();
                int id = c.Ideas.IdAt(i); bool belief = c.Ideas.IsBeliefAt(i);
                if (u >= (double)c.Ideas.CountAt(i) / n || (belief && hasBelief)) continue;
                hasBelief |= belief;
                AddSorted(ch.Ideas, id);
            }
            foreach (var id in ch.Ideas) c.Ideas.Add(id, w.IdeaById(id).IsBelief, -1);
            c.Ideas.Clamp(c.Count);
        }

        /// <summary>A returning character's ideas go back into the cohort's counts.</summary>
        public static void ReturnIdeas(World w, Cohort c, Character ch)
        {
            foreach (var id in ch.Ideas) c.Ideas.Add(id, w.IdeaById(id).IsBelief, 1);
            c.Ideas.Clamp(c.Count);
        }

        /// <summary>Settlement-wide share of holders of an idea.</summary>
        public static double Share(Settlement s, int id)
        {
            long pop = s.Population, n = 0;
            if (pop <= 0) return 0;
            foreach (var c in s.AllCohorts) n += c.Ideas.Get(id);
            return (double)n / pop;
        }

        private static string MakeName(bool belief, Pcg32 rng)
        {
            int k = 2 + rng.NextInt(2);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < k; i++) sb.Append(Syllables[rng.NextInt(Syllables.Length)]);
            string root = char.ToUpperInvariant(sb[0]) + sb.ToString(1, sb.Length - 1);
            return belief ? root + "ism" : "the " + root + " custom";
        }

        /// <summary>A character takes up an idea (without changing any cohort's counts).</summary>
        public static void Hold(World w, Character ch, int id) { AddSorted(ch.Ideas, id); }

        private static void AddSorted(List<int> list, int id)
        {
            int i = list.BinarySearch(id);
            if (i < 0) list.Insert(~i, id);
        }
    }
}
