using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>
    /// Religion (M7): beliefs with institutions. Once a year in spring, after the ideas step:
    ///   1. temples: close where their faith has faded; grow authority; collect the tithe; found new ones where a belief
    ///      holds a majority; keep a high priest in each leading one (promoted from the faithful: orthodox and kind);
    ///      others have an unnamed priest, who becomes known by a deed (relief in a famine, founding a theocracy)
    ///   2. prophets: a settlement hit by a severe famine or plague in the past year may raise a prophet, who founds a
    ///      new belief
    ///   3. holy sites: a religion's birthplace draws pilgrims' offerings from linked settlements (and, in the ideas
    ///      step, spreads its faith faster along its links)
    ///   4. rivalry: linked settlements whose temples serve different faiths become rivals (more raids, riots spread
    ///      more between them)
    /// Seasonal effects live in the loop: relief from temple stores in hunger (Relief), order (a higher riot threshold
    /// and more suppression), persecution of minority believers (Persecution), and crises testing or deepening faith
    /// (IdeaSystem).
    /// </summary>
    public static class ReligionSystem
    {
        public const ulong ReligionStreamTag = 0x4E11;

        public static Temple TempleOf(World w, Settlement s) { return s.TempleId > 0 ? w.Temples[s.TempleId - 1] : null; }

        public static void Step(World w)
        {
            if (w.Season < 0) return;
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, ReligionStreamTag));
            int n = w.Settlements.Count;
            var leading = LeadingTemples(w);
            for (int si = 0; si < n; si++)
            {
                var s = w.Settlements[si];
                double uFound = rng.NextDouble(), uProphet = rng.NextDouble();
                if (!s.Alive || s.Population <= 0) { if (s.TempleId > 0) Close(w, s, TempleOf(w, s), "the settlement was abandoned"); continue; }
                Temples(w, s, uFound, leading, rng);
                Prophets(w, s, uProphet, rng);
            }
            Pilgrimage(w);
            Rivalry(w);
        }

        // ---------- temples ----------

        private static void Temples(World w, Settlement s, double uFound, HashSet<int> leading, Pcg32 rng)
        {
            var p = w.Params;
            var t = TempleOf(w, s);
            if (t != null)
            {
                double share = IdeaSystem.Share(s, t.Faith);
                if (share < p.TempleCloseShare) { Close(w, s, t, "too few of the faithful remained"); t = null; }
                else
                {
                    t.Authority += p.AuthorityGrowth * (share - t.Authority);
                    double need = Simulator.AnnualConsumption(s, p);
                    double tithe = Math.Min(p.Tithe * share * need, Math.Max(0, s.FoodStores - p.GoodsPayKeepYears * need));
                    tithe = Math.Min(tithe, Math.Max(0, p.TempleStoreYears * share * need - t.Food));
                    t.Food = (t.Food + tithe) * (1 - p.TempleSpoilage);
                    s.FoodStores -= tithe;
                    s.TitheYear = tithe;
                    WorldEvent fame = null;
                    if (w.Realism)
                    {
                        // Relief that carried the town through a hungry year may make its priest's name.
                        if (uFound < p.PriestFameRate && t.ReliefGiven - t.ReliefSeen >= p.PriestFameRelief * need) fame = LastFamine(s);
                        t.ReliefSeen = t.ReliefGiven;
                    }
                    EnsureHighPriest(w, s, t, leading == null || leading.Contains(t.Id) || fame != null, fame, rng);
                    return;
                }
            }
            int faith = s.MajorityBelief;
            if (faith <= 0 || uFound >= p.TempleRate || IdeaSystem.Share(s, faith) < p.MajorityShare) return;
            var idea = w.IdeaById(faith);
            t = new Temple { Id = w.Temples.Count + 1, Faith = faith, Settlement = s.Id, FoundedSeason = w.Season };
            w.Temples.Add(t);
            s.TempleId = t.Id;
            bool first = idea.Temples == 0;
            idea.Temples++;
            if (first && idea.HolySite == 0)
            {
                // The faith's birthplace is its holy site; if that settlement is gone, the first temple's.
                var origin = idea.OriginSettlement > 0 ? w.Settlements[idea.OriginSettlement - 1] : null;
                idea.HolySite = origin != null && origin.Alive ? origin.Id : s.Id;
            }
            var ev = w.NewEvent(WorldEventType.TempleFounded, s, IdeaSystem.Share(s, faith));
            ev.Detail = "a temple of " + idea.Name + (first ? ", its first: " + idea.Name + " becomes a religion" : "");
            ev.Causes.Add(idea.FoundedEvent);
            for (int i = w.Chronicle.Count - 1; i >= 0 && i >= w.Chronicle.Count - 5000; i--)
            {
                var e = w.Chronicle[i];
                if (e.Type == WorldEventType.Conversion && e.Settlement == s.Id) { ev.Causes.Add(e.Id); break; }
            }
            t.FoundedEvent = ev.Id;
            Simulator.Remember(s, ev, w.Params);
            EnsureHighPriest(w, s, t, !w.Realism || first || IsCapital(w, s), null, rng);
        }

        private static void Close(World w, Settlement s, Temple t, string why)
        {
            t.Closed = true;
            t.ClosedSeason = w.Season;
            s.TempleId = 0;
            w.IdeaById(t.Faith).Temples--;
            if (s.Alive) s.FoodStores += t.Food; // the stores go back to the people
            t.Food = 0;
            var ev = w.NewEvent(WorldEventType.TempleClosed, s, 0);
            ev.Detail = "the temple of " + w.IdeaById(t.Faith).Name + " closed: " + why;
            ev.Causes.Add(t.FoundedEvent);
            if (s.MajorityBelief > 0 && s.MajorityBelief != t.Faith) ev.Detail += " (most now hold " + w.IdeaById(s.MajorityBelief).Name + ")";
            if (t.HighPriest >= 0)
            {
                var hp = w.CharacterById(t.HighPriest);
                if (hp.Alive) hp.Biography.Add("Season " + w.Season + ": their temple closed (event " + ev.Id + ").");
                t.HighPriest = -1; // a priest without a temple fades like anyone else
            }
        }

        /// <summary>The temples whose high priest is a notable, or null if all are (before the realism rules): in each realm's
        /// capital; each faith's seat (its holy site, else its oldest temple); and the PriestGreatShare with the largest
        /// flocks. A priest once named stays so for life, whatever becomes of the temple's rank.</summary>
        public static HashSet<int> LeadingTemples(World w)
        {
            if (!w.Realism) return null;
            var leading = new HashSet<int>();
            var seats = new Dictionary<int, Temple>();
            var flocks = new List<(double flock, int id)>();
            foreach (var t in w.Temples) // in id order, so the oldest first
            {
                if (t.Closed) continue;
                var s = w.Settlements[t.Settlement - 1];
                if (IsCapital(w, s)) leading.Add(t.Id);
                if (!seats.ContainsKey(t.Faith) || w.IdeaById(t.Faith).HolySite == s.Id) seats[t.Faith] = t;
                flocks.Add((IdeaSystem.Share(s, t.Faith) * s.Population, t.Id));
            }
            foreach (var t in seats.Values) leading.Add(t.Id);
            flocks.Sort((a, b) => a.flock != b.flock ? b.flock.CompareTo(a.flock) : a.id.CompareTo(b.id));
            for (int i = 0; i < w.Params.PriestGreatShare * flocks.Count; i++) leading.Add(flocks[i].id);
            return leading;
        }

        private static bool IsCapital(World w, Settlement s) { var pol = PolitySystem.Of(w, s); return pol != null && !pol.Ended && pol.Capital == s.Id; }

        private static WorldEvent LastFamine(Settlement s)
        {
            for (int i = s.Recent.Count - 1; i >= 0; i--) if (s.Recent[i].Type == WorldEventType.Famine) return s.Recent[i];
            return null;
        }

        /// <summary>Whether an independent town's unnamed priest founds a theocracy this year (PolitySystem.Unite): on the
        /// same terms as a named one, against the strongest rebel there.</summary>
        internal static bool UnnamedLeads(World w, Settlement s, Character rebel, double u)
        {
            var t = TempleOf(w, s);
            var p = w.Params;
            return t != null && t.HighPriest < 0 && t.Authority >= p.PriestUniteAuthority && (rebel == null || t.Authority > rebel.Standing) && u < p.PriestUniteRate * t.Authority;
        }

        /// <summary>An ordinary temple's priest becomes known: a notable high priest, or null if none can rise.</summary>
        internal static Character Name(World w, Settlement s, Temple t, Pcg32 rng)
        {
            EnsureHighPriest(w, s, t, true, null, rng);
            return t.HighPriest > 0 ? w.CharacterById(t.HighPriest) : null;
        }

        /// <summary>Promote a high priest when the temple has none (founding, or the last one died or left) and it is one
        /// whose priest is known: a leading temple, or for a deed (the famine they fed the town in).</summary>
        private static void EnsureHighPriest(World w, Settlement s, Temple t, bool known, WorldEvent famine, Pcg32 rng)
        {
            var p = w.Params;
            if (t.HighPriest >= 0)
            {
                var hp = w.CharacterById(t.HighPriest);
                if (hp.Status == CharacterStatus.Active && hp.Settlement == s.Id) return;
                t.HighPriest = -1;
            }
            if (!known || !NotableBudget.Allow(w, s, CharacterRole.Priest)) return;
            var from = Faithful(s, t.Faith, p);
            if (from == null) return;
            from = Offices.Pick(w, s, CharacterRole.Priest, from, c => c.Ideas.Get(t.Faith), out int minAge, out int maxAge);
            var ch = Promote(w, s, from, Profiles.Priest(w.Defs), t.FoundedEvent, CharacterRole.Priest, p.PriestTemperature, rng, minAge, maxAge);
            // The high priest holds the faith (and only it, among beliefs).
            ch.Ideas.RemoveAll(id => w.IdeaById(id).IsBelief);
            IdeaSystem.Hold(w, ch, t.Faith);
            ch.Standing = ch.PeakStanding = Math.Max(0.2, t.Authority);
            t.HighPriest = ch.Id;
            var ev = w.NewEvent(WorldEventType.HighPriest, s, 0);
            ev.CharacterId = ch.Id;
            ev.Causes.Add(t.FoundedEvent);
            if (famine != null) ev.Causes.Add(famine.Id);
            ev.Detail = "high priest of " + w.IdeaById(t.Faith).Name;
            ch.Biography.Add("Season " + w.Season + ": became high priest of " + w.IdeaById(t.Faith).Name + " in settlement " + s.Id + " (event " + ev.Id + ").");
        }

        /// <summary>The adult main cohort with the most holders of a faith.</summary>
        private static Cohort Faithful(Settlement s, int faith, SimParams p)
        {
            Cohort best = null; long most = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b])
                {
                    long k = c.Ideas.Get(faith);
                    if (c.Count > 1 && k > most) { most = k; best = c; }
                }
            return best;
        }

        private static Character Promote(World w, Settlement s, Cohort from, PromotionProfile profile, ulong cause, CharacterRole role, double temperature, Pcg32 rng, int minAge, int maxAge)
        {
            var p = w.Params;
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = cause, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = temperature, Candidates = p.RebelCandidates, Profile = profile, MinAge = minAge, MaxAge = maxAge,
            };
            var ch = w.Promoter.Promote(from, req);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = role;
            ch.Settlement = s.Id;
            ch.RoseSeason = w.Season;
            w.Characters.Add(ch);
            s.Notables.Add(ch);
            w.LivingNotables++;
            NotableBudget.Admitted(w, ch);
            return ch;
        }

        // ---------- prophets ----------

        private static void Prophets(World w, Settlement s, double u, Pcg32 rng)
        {
            var p = w.Params;
            var crisis = s.LastCrisis;
            if (crisis == null || w.Season - s.LastCrisisSeason > 4 || crisis.Severity < p.ProphetSeverity) return;
            if (u >= p.ProphetRate * crisis.Severity || !NotableBudget.Allow(w, s, CharacterRole.Prophet)) return;
            Cohort from = null; double best = -1;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b]) if (c.Count > 1 && c.Count * (0.5 + c.Grievance) > best) { best = c.Count * (0.5 + c.Grievance); from = c; }
            if (from == null) return;
            from = Offices.Pick(w, s, CharacterRole.Prophet, from, c => c.Count * (0.5 + c.Grievance), out int minAge, out int maxAge);
            var ch = Promote(w, s, from, Profiles.Prophet(w.Defs), crisis.Id, CharacterRole.Prophet, p.PriestTemperature, rng, minAge, maxAge);
            ch.Standing = ch.PeakStanding = p.ProphetInitialStanding;
            var ev = w.NewEvent(WorldEventType.Prophet, s, 0);
            ev.CharacterId = ch.Id;
            ev.Causes.Add(crisis.Id);
            ev.Detail = "a prophet, after the " + (crisis.Type == WorldEventType.Famine ? "famine" : "plague");
            ch.Biography.Add("Season " + w.Season + ": rose as a prophet in settlement " + s.Id + " after the " + (crisis.Type == WorldEventType.Famine ? "famine" : "plague") + " (event " + crisis.Id + ").");
            IdeaSystem.Found(w, s, ch, s.Main(Math.Max(0, Math.Min(s.BandCount - 1, ch.AgeYears / AgeBands.Width))), rng, true, crisis);
        }

        // ---------- holy sites and rivalry ----------

        private static void Pilgrimage(World w)
        {
            var p = w.Params;
            foreach (var idea in w.Ideas)
            {
                if (idea.HolySite <= 0 || idea.Temples <= 0) continue;
                var holy = w.Settlements[idea.HolySite - 1];
                if (!holy.Alive || holy.Population <= 0) continue;
                foreach (var (o, d) in Links.Neighbours(w, holy))
                {
                    double share = IdeaSystem.Share(o, idea.Id);
                    double g = p.PilgrimGoods * Map.Access(d, p) * share * o.Goods;
                    if (g <= 0) continue;
                    o.Goods -= g; holy.Goods += g;
                    holy.PilgrimGoodsYear += g;
                }
            }
        }

        private static void Rivalry(World w)
        {
            var p = w.Params;
            foreach (var s in w.Settlements) { s.Rivalry = 0; }
            foreach (var e in w.Edges)
            {
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                if (a == null || b == null || !a.Alive || !b.Alive) continue;
                var ta = TempleOf(w, a); var tb = TempleOf(w, b);
                if (ta == null || tb == null || ta.Faith == tb.Faith) continue;
                double k = Map.Access(e.Distance, p) * Math.Min(ta.Authority, tb.Authority);
                a.Rivalry += k; b.Rivalry += k;
                long key = Math.Min(a.Id, b.Id) * 100000L + Math.Max(a.Id, b.Id);
                long faiths = Math.Min(ta.Faith, tb.Faith) * 100000L + Math.Max(ta.Faith, tb.Faith);
                if (w.Rivalries.TryGetValue(key, out long known) && known == faiths) continue;
                w.Rivalries[key] = faiths;
                var ev = w.NewEvent(WorldEventType.Rivalry, a, k);
                ev.OtherParty = b.Id;
                ev.Detail = w.IdeaById(ta.Faith).Name + " against " + w.IdeaById(tb.Faith).Name + " in settlement " + b.Id;
                ev.Causes.Add(ta.FoundedEvent); ev.Causes.Add(tb.FoundedEvent);
                a.RivalryEvent = ev.Id; b.RivalryEvent = ev.Id;
                Simulator.Remember(a, ev, p); Simulator.Remember(b, ev, p);
            }
        }

        // ---------- seasonal hooks ----------

        /// <summary>Hunger relief: the temple gives from its stores when the people's stores won't cover the season's
        /// need (more for an empathetic faith). Returns the food given.</summary>
        public static double Relief(World w, Settlement s, double need)
        {
            var t = TempleOf(w, s);
            if (t == null || t.Food <= 0 || s.FoodStores >= need) return 0;
            var p = w.Params;
            double kindness = Math.Max(0, 1 + p.IdeaCharity * w.IdeaById(t.Faith).Effects[DefaultDefs.Empathy]);
            double give = Math.Min(t.Food, (need - s.FoodStores) * Math.Min(1, p.ReliefShare * kindness));
            t.Food -= give; s.FoodStores += give; t.ReliefGiven += give;
            return give;
        }

        /// <summary>How much the temple raises the riot threshold (order and legitimacy).</summary>
        public static double Order(World w, Settlement s)
        {
            var t = TempleOf(w, s);
            return t == null ? 0 : w.Params.TempleOrder * t.Authority;
        }

        /// <summary>Extra grievance for a cohort's members of other faiths under a temple (persecution), per season.</summary>
        public static double Persecution(World w, Settlement s, Cohort c)
        {
            var t = TempleOf(w, s);
            if (t == null || c.Count <= 0) return 0;
            long other = c.Ideas.BeliefTotal() - c.Ideas.Get(t.Faith);
            if (other <= 0) return 0;
            double zeal = Math.Max(0, w.IdeaById(t.Faith).Effects[DefaultDefs.Orthodoxy]);
            return w.Params.Persecution * t.Authority * (0.5 + zeal) * other / c.Count * PolitySystem.PersecutionFactor(w, s, t.Faith) * (1 + s.Zeal); // M12: a zealot's persecution
        }
    }
}
