using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Definitions;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>How a polity is ruled (M9): a chiefdom by a ruler and their house, a council of elders (no ruler), or a
    /// theocracy led by the capital's high priest.</summary>
    public enum Government { Chiefdom, Council, Theocracy }

    /// <summary>A state (M9): settlements under one capital, with a treasury, a granary, laws and legitimacy.</summary>
    public sealed class Polity
    {
        public int Id;
        public Government Government;
        public int Capital;
        /// <summary>The first capital (the polity is named for it).</summary>
        public int Origin;
        /// <summary>Member settlement ids (the capital included), in joining order.</summary>
        public readonly List<int> Members = new List<int>();
        /// <summary>The ruler (character id) for chiefdoms and theocracies, or -1.</summary>
        public int Ruler = -1;
        /// <summary>The ruling house (its founder's character id) and its founder's personality, and since when it rules.</summary>
        public int Dynasty = -1;
        public double[] DynastyAxes;
        public int DynastySince;
        /// <summary>Goods from taxes, and food in the state granary.</summary>
        public double Treasury, Granary;
        /// <summary>0..1: the people's acceptance of the polity's rule.</summary>
        public double Legitimacy;
        public int FoundedSeason;
        public ulong FoundedEvent;
        /// <summary>Laws: the official faith (idea id, 0 = none), conscription and the state granary.</summary>
        public int OfficialFaith;
        public bool Conscription, StateGranary;
        /// <summary>When a law last changed (laws hold for at least LawYears).</summary>
        public int LawSeason = int.MinValue / 2;
        /// <summary>This year's taxes, relief given and the legitimacy terms (for display and analysis).</summary>
        public double TaxYear, ReliefYear, Performance, FaithTerm, LineageTerm, FairnessTerm;
        public int PeakMembers;
        /// <summary>War (M10): the war this polity is fighting (World.Wars id, 0 = at peace), and tribute owed to another
        /// polity until a season (and paid this year).</summary>
        public int AtWar, TributeTo, TributeUntil;
        /// <summary>Trade (M11): tolls on trade across its borders, monopolies (bit per commodity) with export duties,
        /// and this year's toll income.</summary>
        public bool Tolls;
        public int Monopoly;
        public double TollYear;
        /// <summary>Characters' pressure (M12, set by their decisions, fading each spring): a plot against the ruler
        /// (0..1, and who leads it), urging war on other polities (polity id -> 0..1), a law pressed for (name, adopt or
        /// repeal, strength) and support for the ruler (added to the legitimacy target).</summary>
        public double CoupPlot;
        public int Plotter = -1;
        public readonly Dictionary<int, double> WarUrge = new Dictionary<int, double>();
        public string LawUrge;
        public bool LawUrgeAdopt;
        public double LawUrgeStrength, Support;
        public ulong PlotEvent, LawUrgeEvent;
        public double TributePaidYear;
        public bool Ended;
        public int EndSeason;
    }

    /// <summary>
    /// Polities (M9), once a year in spring after technology:
    ///   1. upkeep: capital and ruler (succession, theocracies follow the high priest), dissolution of rulerless councils
    ///      of one settlement
    ///   2. formation: strong notables (a rebel or a high priest at standing UniteStanding) found a polity in an
    ///      independent settlement; ruled polities extend rule over linked independent settlements; independent
    ///      settlements join a neighbouring polity (shared faith, trade, raids); colonies join their parent's (Links.Found)
    ///   3. secession of angry members (with a strong rebel there, as a new chiefdom), and coups by strong rebels in the
    ///      capital when legitimacy is low
    ///   4. taxes (goods to the treasury, part to the capital's court; food to the granary), laws, legitimacy
    /// Seasonal hooks: famine relief from the granary, order and suppression, defense aid and conscription, the tax and
    /// conscription burden on grievance, the official faith's spread and persecution.
    /// </summary>
    public static partial class PolitySystem
    {
        public const ulong PolityStreamTag = 0x9071;

        public static Polity Of(World w, Settlement s) { return s != null && s.PolityId > 0 ? w.Polities[s.PolityId - 1] : null; }

        public static void Step(World w)
        {
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, PolityStreamTag));
            int nP = w.Polities.Count, nS = w.Settlements.Count;
            if (w.Season < 0 || !p.PolitiesEnabled) return;

            // 1. Upkeep (draws: two per polity).
            for (int i = 0; i < nP; i++)
            {
                var pol = w.Polities[i];
                double uDispute = rng.NextDouble(), uLaw = rng.NextDouble();
                if (pol.Ended) continue;
                Prune(w, pol);
                if (pol.Ended) continue;
                var throne = new Throne(pol);
                Rule(w, pol, uDispute, rng);
                if (w.Realism) Inheritance(w, pol, throne, rng); // 6.41: a large realm may break apart over who rules next
            }

            // 2-3. Per settlement (fixed draws: five each).
            for (int si = 0; si < nS; si++)
            {
                var s = w.Settlements[si];
                double uUnite = rng.NextDouble(), uJoin = rng.NextDouble(), uPick = rng.NextDouble(), uSecede = rng.NextDouble(), uCoup = rng.NextDouble();
                if (!s.Alive || s.Population <= 0) continue;
                var pol = Of(w, s);
                if (pol == null) { if (!Unite(w, s, uUnite, rng)) Join(w, s, uJoin, uPick); }
                else if (pol.Capital == s.Id) Coup(w, pol, s, uCoup);
                else Secede(w, pol, s, uSecede, rng);
            }

            // 4. Taxes, laws, legitimacy.
            foreach (var pol in w.Polities)
            {
                if (pol.Ended) continue;
                Prune(w, pol);
                if (pol.Ended) continue;
                Taxes(w, pol);
                Laws(w, pol);
                UpdateLegitimacy(w, pol);
                pol.PeakMembers = Math.Max(pol.PeakMembers, pol.Members.Count);
            }
            foreach (var s in w.Settlements) s.PolityBurden = Burden(w, s);
        }

        // ---------- formation ----------

        private static Polity Create(World w, Settlement capital, Government g, WorldEventType why, ulong cause, double legitimacy)
        {
            var pol = new Polity { Id = w.Polities.Count + 1, Government = g, Capital = capital.Id, Origin = capital.Id, FoundedSeason = w.Season, Legitimacy = legitimacy, DynastySince = w.Season };
            w.Polities.Add(pol);
            var ev = w.NewEvent(WorldEventType.PolityFounded, capital, 0);
            ev.Polity = pol.Id;
            ev.Detail = g == Government.Chiefdom ? "a chiefdom" : g == Government.Council ? "a council" : "a theocracy";
            if (cause != 0) ev.Causes.Add(cause);
            pol.FoundedEvent = ev.Id;
            AddMember(w, pol, capital);
            return pol;
        }

        private static void AddMember(World w, Polity pol, Settlement s)
        {
            pol.Members.Add(s.Id);
            s.PolityId = pol.Id;
            s.JoinedSeason = w.Season;
        }

        private static void RemoveMember(World w, Polity pol, Settlement s)
        {
            pol.Members.Remove(s.Id);
            s.PolityId = 0;
        }

        /// <summary>A colony joins its parent's polity; an independent parent and its colony form a council.</summary>
        public static void Colony(World w, Settlement child, Settlement parent, WorldEvent founding)
        {
            if (w.Season < 0 || !w.Params.PolitiesEnabled) return;
            var pol = Of(w, parent);
            if (pol == null) pol = Create(w, parent, Government.Council, WorldEventType.Founding, founding.Id, w.Params.PolityInitialLegitimacy);
            AddMember(w, pol, child);
            var ev = w.NewEvent(WorldEventType.PolityJoined, child, 0);
            ev.Polity = pol.Id; ev.Detail = "as a colony"; ev.Causes.Add(founding.Id);
        }

        /// <summary>A strong notable founds a polity in an independent settlement: a rebel as its chief, a high priest as
        /// head of a theocracy.</summary>
        private static bool Unite(World w, Settlement s, double u, Pcg32 rng)
        {
            var p = w.Params;
            Character best = null;
            var temple = ReligionSystem.TempleOf(w, s);
            foreach (var n in s.Notables)
                if (n.Status == CharacterStatus.Active && (n.Role == CharacterRole.Rebel || (n.Role == CharacterRole.Priest && temple != null && temple.HighPriest == n.Id))
                    && (best == null || n.Standing > best.Standing)) best = n;
            if (w.Realism && ReligionSystem.UnnamedLeads(w, s, best, u)) best = ReligionSystem.Name(w, s, temple, rng) ?? best; // the priest who does this is known from now on
            if (best == null) return false;
            bool priest = best.Role == CharacterRole.Priest;
            if (best.Standing < (priest ? p.PriestUniteAuthority : p.UniteStanding) || u >= (priest ? p.PriestUniteRate : p.UniteRate) * best.Standing) return false;
            ulong cause = LastEventOf(w, s, best.Id);
            if (best.Role == CharacterRole.Priest)
            {
                var pol = Create(w, s, Government.Theocracy, WorldEventType.HighPriest, cause, p.PolityInitialLegitimacy);
                pol.Ruler = best.Id; pol.Dynasty = -1;
                w.Chronicle[w.Chronicle.Count - 1].CharacterId = best.Id; // the founding event, just made
                best.Biography.Add("Season " + w.Season + ": as high priest, became head of a theocracy at settlement " + s.Id + " (event " + pol.FoundedEvent + ").");
            }
            else
            {
                var pol = Create(w, s, Government.Chiefdom, WorldEventType.Riot, cause, p.PolityInitialLegitimacy);
                w.Chronicle[w.Chronicle.Count - 1].CharacterId = best.Id;
                Crown(w, pol, best, pol.FoundedEvent, "founded a chiefdom");
            }
            return true;
        }

        /// <summary>An independent settlement joins a neighbouring polity: by ruler's reach or by its own choice.</summary>
        private static void Join(World w, Settlement s, double u, double uPick)
        {
            var p = w.Params;
            var cands = new List<(Polity pol, Settlement via, double rate)>();
            double total = 0;
            foreach (var (o, d) in Links.Neighbours(w, s))
            {
                var pol = Of(w, o);
                if (pol == null || !o.Alive) continue;
                double access = Map.Access(d, p);
                double trade = Math.Min(1, (o.FoodTradedYear + o.GoodsTradedYear + s.FoodTradedYear + s.GoodsTradedYear) / Math.Max(1, 0.1 * (Simulator.AnnualConsumption(s, p) + Simulator.AnnualConsumption(o, p))));
                double faith = s.MajorityBelief != 0 && s.MajorityBelief == FaithOf(w, pol) ? 1 : 0;
                double union = p.JoinRate * (1 + p.JoinFaith * faith + p.JoinTrade * trade + p.JoinThreat * Math.Min(1, s.RaidMemory));
                double rule = pol.Ruler > 0 ? p.AnnexRate * RulerStanding(w, pol) : 0;
                double rate = access * pol.Legitimacy * (union + rule);
                cands.Add((pol, o, rate)); total += rate;
            }
            if (cands.Count == 0 || u >= Math.Min(1, total)) return;
            double pick = uPick * total, acc = 0;
            var c = cands[cands.Count - 1];
            foreach (var x in cands) { acc += x.rate; if (pick < acc) { c = x; break; } }
            AddMember(w, c.pol, s);
            var ev = w.NewEvent(WorldEventType.PolityJoined, s, 0);
            ev.Polity = c.pol.Id;
            ev.OtherParty = c.via.Id;
            ev.Weighed = WeighJoining(w, s, c.pol, c.via);
            bool byRule = c.pol.Ruler > 0 && p.AnnexRate * RulerStanding(w, c.pol) > p.JoinRate * 2;
            ev.Detail = byRule ? "brought under rule" : "by union";
            if (c.pol.Ruler > 0) ev.CharacterId = c.pol.Ruler;
            foreach (var e in s.Recent) if (e.Type == WorldEventType.Raid && w.Season - e.Season <= 8 && !ev.Causes.Contains(e.Id)) { ev.Causes.Add(e.Id); break; }
        }

        // ---------- secession and coups ----------

        private static void Secede(World w, Polity pol, Settlement s, double u, Pcg32 rng)
        {
            var p = w.Params;
            double g = Simulator.AdultGrievance(w, s);
            if (g <= p.SecessionGrievance) return;
            double rate = p.SecessionRate * (g - p.SecessionGrievance) / (1 - p.SecessionGrievance) * (1 - pol.Legitimacy) * LocalFigures.Hold(w, pol, s);
            if (u >= rate) return;
            RemoveMember(w, pol, s);
            var ev = w.NewEvent(WorldEventType.Secession, s, g);
            ev.Polity = pol.Id;
            ev.Weighed = WeighSecession(w, pol, s, g);
            for (int i = s.Recent.Count - 1; i >= 0; i--)
            {
                var e = s.Recent[i];
                if ((e.Type == WorldEventType.Riot || e.Type == WorldEventType.Famine) && w.Season - e.EndSeason <= 4 * p.SecessionMemoryYears && !ev.Causes.Contains(e.Id)) ev.Causes.Add(e.Id);
                if (ev.Causes.Count >= 2) break;
            }
            pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.SecessionLegitimacy);
            var rebel = StrongRebel(s);
            if (rebel != null && rebel.Standing >= p.UniteStanding)
            {
                var np = Create(w, s, Government.Chiefdom, WorldEventType.Secession, ev.Id, p.PolityInitialLegitimacy);
                w.Chronicle[w.Chronicle.Count - 1].CharacterId = rebel.Id;
                Crown(w, np, rebel, np.FoundedEvent, "led the secession and became chief");
                ev.CharacterId = rebel.Id;
            }
        }

        private static void Coup(World w, Polity pol, Settlement s, double u)
        {
            var p = w.Params;
            // M12: a plot lowers the bar and raises the chance; the plotter can lead the coup.
            double bar = p.CoupLegitimacy + p.PlotLegitimacy * pol.CoupPlot;
            if (pol.Legitimacy >= bar) return;
            var rebel = StrongRebel(s);
            if (pol.Plotter > 0 && pol.CoupPlot > 0)
            {
                var pl = w.CharacterById(pol.Plotter);
                if (pl.Status == CharacterStatus.Active && pl.Settlement == s.Id && pl.Id != pol.Ruler && (rebel == null || pl.Standing > rebel.Standing)) rebel = pl;
            }
            if (rebel == null || rebel.Standing < p.UniteStanding * (1 - 0.5 * pol.CoupPlot)) return;
            if (u >= p.CoupRate * rebel.Standing * (1 - pol.Legitimacy / bar) * (1 + p.PlotCoupRate * pol.CoupPlot)) return;
            var ev = w.NewEvent(WorldEventType.Coup, s, rebel.Standing);
            ev.Polity = pol.Id; ev.CharacterId = rebel.Id;
            ulong cause = rebel.Id == pol.Plotter && pol.PlotEvent != 0 ? pol.PlotEvent : LastEventOf(w, s, rebel.Id);
            if (cause != 0) ev.Causes.Add(cause);
            pol.CoupPlot = 0; pol.Plotter = -1;
            if (pol.Ruler > 0)
            {
                var old = w.CharacterById(pol.Ruler);
                if (old.Alive && old.Role == CharacterRole.Ruler) Simulator.Kill(w, s, old, ev, "deposed and killed aged " + old.AgeYears);
            }
            pol.Government = Government.Chiefdom;
            pol.Legitimacy = p.CoupLegitimacyAfter;
            Crown(w, pol, rebel, ev.Id, "seized power");
        }

        // ---------- rulers ----------

        /// <summary>Makes a character the ruler; their house (a rebel house they were heir to, or a new one founded by
        /// them) becomes the dynasty. A rebel stops leading riots.</summary>
        private static void Crown(World w, Polity pol, Character ch, ulong cause, string how)
        {
            ch.Role = CharacterRole.Ruler;
            pol.Ruler = ch.Id;
            if (ch.HouseId < 0) ch.HouseId = ch.Id;
            pol.Dynasty = ch.HouseId; pol.DynastyAxes = (double[])ch.BaseAxes.Clone(); pol.DynastySince = w.Season;
            ch.Standing = ch.PeakStanding = Math.Max(ch.Standing, pol.Legitimacy);
            var faction = Groups.LeadersFaction(w, ch);
            if (faction != null) faction.LeaderId = -1;
            var ev = w.NewEvent(WorldEventType.Succession, w.Settlements[pol.Capital - 1], 0);
            ev.Polity = pol.Id; ev.CharacterId = ch.Id; ev.Detail = how; ev.Causes.Add(cause);
            ch.Biography.Add("Season " + w.Season + ": " + how + " at settlement " + pol.Capital + " (event " + ev.Id + ").");
            Families.Household(w, ch);
        }

        /// <summary>The heir of the house is already a notable (a general, say): they take the throne as they are.</summary>
        private static void Inherit(World w, Polity pol, Character ch)
        {
            int prev = pol.Ruler, dynasty = pol.Dynasty, since = pol.DynastySince;
            ulong death = prev > 0 ? DeathOf(w, prev) : 0;
            var c = Families.Of(w, ch);
            Crown(w, pol, ch, death != 0 ? death : pol.FoundedEvent, "heir of the house");
            if (dynasty >= 0) { ch.HouseId = pol.Dynasty = dynasty; pol.DynastySince = since; }
            ch.HeirOf = prev;
            if (c.BirthEvent != 0) w.Chronicle[w.Chronicle.Count - 1].Causes.Add(c.BirthEvent);
        }

        private static void Rule(World w, Polity pol, double uDispute, Pcg32 rng)
        {
            var p = w.Params;
            var cap = w.Settlements[pol.Capital - 1];
            if (pol.Government == Government.Theocracy)
            {
                var t = ReligionSystem.TempleOf(w, cap);
                if (t == null)
                {
                    // Without a temple the theocracy falls to a council of elders.
                    pol.Government = Government.Council; pol.Ruler = -1;
                    var ev = w.NewEvent(WorldEventType.Succession, cap, 0);
                    ev.Polity = pol.Id; ev.Detail = "the temple fell; a council rules";
                    pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.DisputeLegitimacy);
                    return;
                }
                if (t.HighPriest > 0 && t.HighPriest != pol.Ruler)
                {
                    pol.Ruler = t.HighPriest;
                    var ev = w.NewEvent(WorldEventType.Succession, cap, 0);
                    ev.Polity = pol.Id; ev.CharacterId = t.HighPriest; ev.Detail = "the new high priest leads";
                }
                if (t.HighPriest <= 0) pol.Ruler = -1;
                return;
            }
            if (pol.Government == Government.Council)
            {
                // M11: a rich merchant in the capital leads the council (a merchant prince); the council rules alone
                // again when they fall or fade.
                var m = TradeSystem.MerchantOf(w, cap);
                int lead = m != null && m.Standing >= p.MerchantCouncil ? m.Id : -1;
                if (pol.Ruler > 0 && pol.Ruler != lead)
                {
                    var r = w.CharacterById(pol.Ruler);
                    if (!r.Alive || r.Settlement != cap.Id || r.Standing < 0.7 * p.MerchantCouncil) pol.Ruler = -1; else lead = pol.Ruler;
                }
                if (lead > 0 && pol.Ruler != lead)
                {
                    pol.Ruler = lead;
                    var ev = w.NewEvent(WorldEventType.Succession, cap, 0);
                    ev.Polity = pol.Id; ev.CharacterId = lead; ev.Detail = "a merchant leads the council";
                    ev.Causes.Add(m.Id == lead && cap.MarketEvent != 0 ? cap.MarketEvent : pol.FoundedEvent);
                }
                return;
            }
            if (pol.Government != Government.Chiefdom) return;
            if (pol.Ruler > 0)
            {
                var r = w.CharacterById(pol.Ruler);
                if (r.Alive && r.Settlement == cap.Id && r.Role == CharacterRole.Ruler) return;
                if (r.Alive && r.Role == CharacterRole.Ruler && pol.Members.Contains(r.Settlement)) { pol.Capital = r.Settlement; return; } // the court moves
            }
            // Succession: the house's heir, unless disputed (then a new house, and legitimacy suffers).
            var from = Largest(cap, p);
            var heir = Families.Heir(w, pol);
            if (from == null || !NotableBudget.Allow(w, cap, CharacterRole.Ruler)) return; // the throne waits for room under the notable budget
            bool disputed = pol.Dynasty < 0 || uDispute < p.SuccessionDispute * (1 - pol.Legitimacy);
            if (!disputed && heir.HasValue && heir.Value.Risen != null) { Inherit(w, pol, heir.Value.Risen); return; }
            var child = !disputed && heir.HasValue ? heir.Value.Child : null;
            int minAge, maxAge;
            from = disputed ? Offices.Pick(w, cap, CharacterRole.Ruler, from, Offices.Everyone, out minAge, out maxAge)
                : Offices.Pick(w, cap, p.KinAgeMin, p.KinAgeMax, (ulong)CharacterRole.Ruler, from, Offices.Everyone, out minAge, out maxAge);
            var req = new PromotionRequest
            {
                CohortKey = from.Key, CauseEventId = pol.FoundedEvent, Season = w.Season, CharacterId = w.NextCharacterId++,
                Temperature = p.RebelTemperature, Candidates = p.RebelCandidates, Profile = Profiles.Ruler(w.Defs),
                InheritAxes = disputed ? null : pol.DynastyAxes, Heritability = p.Heritability, MinAge = minAge, MaxAge = maxAge,
            };
            if (child != null) from = Families.Prepare(w, child, req) ?? from;
            var ch = w.Promoter.Promote(from, req);
            if (req.Born.HasValue) Families.Risen(w, child, ch);
            IdeaSystem.TakeIdeas(w, from, ch, rng);
            ch.Role = CharacterRole.Ruler; ch.Settlement = cap.Id; ch.RoseSeason = w.Season;
            w.Characters.Add(ch); cap.Notables.Add(ch); w.LivingNotables++; NotableBudget.Admitted(w, ch);
            int prev = pol.Ruler;
            pol.Ruler = ch.Id;
            var ev2 = w.NewEvent(WorldEventType.Succession, cap, 0);
            ev2.Polity = pol.Id; ev2.CharacterId = ch.Id;
            if (prev > 0) { var pd = DeathOf(w, prev); if (pd != 0) ev2.Causes.Add(pd); }
            if (ch.ChildId > 0 && child.BirthEvent != 0) ev2.Causes.Add(child.BirthEvent);
            if (disputed)
            {
                pol.Dynasty = ch.Id; pol.DynastyAxes = (double[])ch.BaseAxes.Clone(); pol.DynastySince = w.Season;
                ch.HouseId = ch.Id;
                pol.Legitimacy = Math.Max(0, pol.Legitimacy - p.DisputeLegitimacy);
                ev2.Detail = "disputed succession; a new house";
            }
            else
            {
                ch.HouseId = pol.Dynasty; ch.HeirOf = prev;
                ev2.Detail = "heir of the house";
            }
            ch.Standing = ch.PeakStanding = pol.Legitimacy;
            Families.Household(w, ch);
            ch.Biography.Add("Season " + w.Season + ": became ruler at settlement " + cap.Id + (disputed ? " after a disputed succession" : " as heir of the house") + " (event " + ev2.Id + ").");
        }

        /// <summary>Drops dead members, moves the capital if it was lost, and ends polities with no members (or rulerless
        /// councils down to one settlement).</summary>
        private static void Prune(World w, Polity pol)
        {
            for (int i = pol.Members.Count - 1; i >= 0; i--)
            {
                var s = w.Settlements[pol.Members[i] - 1];
                if (!s.Alive || s.Population <= 0 || s.PolityId != pol.Id) { if (s.PolityId == pol.Id) s.PolityId = 0; pol.Members.RemoveAt(i); }
            }
            if (pol.Members.Count > 0 && !pol.Members.Contains(pol.Capital))
            {
                int best = pol.Members[0];
                foreach (var id in pol.Members) if (w.Settlements[id - 1].Population > w.Settlements[best - 1].Population) best = id;
                pol.Capital = best;
            }
            if (pol.Members.Count == 0 || (pol.Members.Count == 1 && pol.Government == Government.Council))
            {
                var last = pol.Members.Count > 0 ? w.Settlements[pol.Members[0] - 1] : null;
                if (last != null) last.PolityId = 0;
                pol.Members.Clear();
                pol.Ended = true; pol.EndSeason = w.Season;
                var ev = w.NewEvent(WorldEventType.PolityEnded, last, 0);
                ev.Polity = pol.Id;
                ev.Detail = last != null ? "the last member stood alone" : "no members left";
                if (pol.Ruler > 0)
                {
                    var r = w.CharacterById(pol.Ruler);
                    if (r.Alive && r.Role == CharacterRole.Ruler) { r.Role = CharacterRole.Rebel; r.Biography.Add("Season " + w.Season + ": the polity ended (event " + ev.Id + ")."); }
                }
            }
        }

        // ---------- taxes, laws, legitimacy ----------

        private static void Taxes(World w, Polity pol)
        {
            var p = w.Params;
            pol.Treasury *= 1 - p.TreasuryDecay;
            pol.Granary *= 1 - p.GranarySpoilage;
            double goods = 0, food = 0;
            foreach (var id in pol.Members)
            {
                var s = w.Settlements[id - 1];
                double rate = id == pol.Capital ? p.CapitalTaxShare : 1;
                double g = s.Goods * p.TaxGoods * rate;
                double surplus = Math.Max(0, s.FoodStores - Simulator.AnnualConsumption(s, p));
                double f = surplus * p.TaxFood * rate * (pol.StateGranary ? 2 : 1);
                s.Goods -= g; s.FoodStores -= f;
                goods += g; food += f;
            }
            // The court: part of the goods goes to the capital.
            var cap = w.Settlements[pol.Capital - 1];
            cap.Goods += goods * p.CourtShare;
            pol.Treasury += goods * (1 - p.CourtShare);
            double cap0 = p.GranaryYears * PolityNeed(w, pol);
            pol.Granary = Math.Min(cap0, pol.Granary + food);
            pol.TaxYear = goods + food;
            pol.ReliefYear = 0;
        }

        private static void Laws(World w, Polity pol)
        {
            var p = w.Params;
            double famine = 0, raids = 0; int n = 0;
            foreach (var id in pol.Members) { var s = w.Settlements[id - 1]; famine += s.FamineMemory; raids += s.RaidMemory; n++; }
            famine /= Math.Max(1, n); raids /= Math.Max(1, n);
            var cap = w.Settlements[pol.Capital - 1];
            if (w.Season - pol.LawSeason < 4 * p.LawYears) return;
            // M12: a law pressed for by a notable, when the pressure is strong enough.
            if (pol.LawUrge != null && pol.LawUrgeStrength >= p.LawUrgeBar)
            {
                string name = pol.LawUrge; bool adopt = pol.LawUrgeAdopt; ulong why = pol.LawUrgeEvent;
                pol.LawUrge = null; pol.LawUrgeStrength = 0;
                bool has = name == "the state granary" ? pol.StateGranary : name == "conscription" ? pol.Conscription : name == "tolls" ? pol.Tolls : !adopt;
                if (has != adopt) { Law(w, pol, cap, name, adopt, why); return; }
            }
            // One change a year at most.
            if (!pol.StateGranary && famine > p.GranaryLawFamine) { Law(w, pol, cap, "the state granary", true, LatestOf(w, pol, WorldEventType.Famine)); return; }
            if (!pol.Conscription && raids > p.ConscriptionRaids) { Law(w, pol, cap, "conscription", true, LatestOf(w, pol, WorldEventType.Raid)); return; }
            if (pol.Conscription && raids < p.ConscriptionRepeal) { Law(w, pol, cap, "conscription", false, 0); return; }
            // Tolls (M11): a polity whose borders carry rich trade taxes it; it drops tolls when trade dries up.
            if (p.TradeEnabled)
            {
                double through = 0, need = 0;
                foreach (var id in pol.Members) { var s = w.Settlements[id - 1]; through += TradeSystem.LinkValue(w, s, out _); need += Simulator.AnnualConsumption(s, p); }
                double tv = need > 0 ? through / need : 0;
                if (!pol.Tolls && tv > p.TollAdopt) { Law(w, pol, cap, "tolls", true, MarketOf(w, pol)); return; }
                if (pol.Tolls && tv < 0.5 * p.TollAdopt) { Law(w, pol, cap, "tolls", false, 0); return; }
            }
            // Official faith: the ruler's (or for a council, the capital's majority) religion, once it has a temple there.
            int faith = 0;
            var t = ReligionSystem.TempleOf(w, cap);
            if (t != null)
            {
                if (pol.Government == Government.Council) faith = cap.MajorityBelief == t.Faith ? t.Faith : 0;
                else if (pol.Ruler > 0 && w.CharacterById(pol.Ruler).Ideas.Contains(t.Faith)) faith = t.Faith;
            }
            if (pol.OfficialFaith != 0 && (t == null || t.Faith != pol.OfficialFaith)) { pol.OfficialFaith = 0; Law(w, pol, cap, "the official faith", false, 0); }
            else if (faith != 0 && pol.OfficialFaith == 0) { pol.OfficialFaith = faith; Law(w, pol, cap, "an official faith, " + w.IdeaById(faith).Name, true, t.FoundedEvent); }
        }

        private static void Law(World w, Polity pol, Settlement cap, string name, bool adopt, ulong cause)
        {
            if (name == "the state granary") pol.StateGranary = adopt;
            if (name == "conscription") pol.Conscription = adopt;
            if (name == "tolls") pol.Tolls = adopt;
            pol.LawSeason = w.Season;
            var ev = w.NewEvent(WorldEventType.Law, cap, 0);
            ev.Polity = pol.Id; ev.Detail = (adopt ? "adopted " : "repealed ") + name;
            if (pol.Ruler > 0) ev.CharacterId = pol.Ruler;
            if (cause != 0) ev.Causes.Add(cause);
        }

        private static ulong MarketOf(World w, Polity pol)
        {
            ulong best = 0;
            foreach (var id in pol.Members) { var s = w.Settlements[id - 1]; if (s.Market && s.MarketEvent > best) best = s.MarketEvent; }
            return best;
        }

        /// <summary>A trade law (M11: monopolies) chronicled like any other; doesn't count against the yearly law limit.</summary>
        internal static void TradeLaw(World w, Polity pol, string name, bool adopt, ulong cause, int commodity)
        {
            var cap = w.Settlements[pol.Capital - 1];
            var ev = w.NewEvent(WorldEventType.Law, cap, 0);
            ev.Polity = pol.Id; ev.Detail = (adopt ? "adopted " : "repealed ") + name; ev.Commodity = commodity;
            if (pol.Ruler > 0) ev.CharacterId = pol.Ruler;
            if (cause != 0) ev.Causes.Add(cause);
        }

        private static void UpdateLegitimacy(World w, Polity pol)
        {
            var p = w.Params;
            double pros = 0, famine = 0, raid = 0, gOut = 0; long pop = 0, popOut = 0, faithful = 0; int n = 0;
            int faith = FaithOf(w, pol);
            foreach (var id in pol.Members)
            {
                var s = w.Settlements[id - 1];
                long sp = s.Population;
                pros += s.Prosperity * sp; pop += sp; n++;
                if (s.OpenFamine != null) famine += sp;
                raid += Math.Min(1, s.RaidMemory) * sp;
                if (id != pol.Capital) { gOut += Simulator.AdultGrievance(w, s) * sp; popOut += sp; }
                if (faith != 0) faithful += (long)Math.Round(IdeaSystem.Share(s, faith) * sp);
            }
            if (pop <= 0) return;
            pros /= pop; famine /= pop; raid /= pop;
            if (popOut == 0) { gOut = Simulator.AdultGrievance(w, w.Settlements[pol.Capital - 1]); } else gOut /= popOut;
            pol.Performance = p.LegitPerformance * Clamp((pros - p.LegitProsperity) / 0.3, -1, 1) - p.LegitFamine * famine - p.LegitRaid * raid;
            var capS = w.Settlements[pol.Capital - 1];
            if (p.TradeEnabled && capS.Supply != null) pol.Performance += p.LuxuryLegitimacy * (capS.Supply[(int)Commodity.Luxury] - 0.5); // M11: a court's splendour
            pol.FaithTerm = faith != 0 ? p.LegitFaith * (2.0 * faithful / pop - 1) : 0;
            var t = ReligionSystem.TempleOf(w, w.Settlements[pol.Capital - 1]);
            if (t != null && t.Faith == faith) pol.FaithTerm += p.LegitTemple * t.Authority;
            double age = (w.Season - pol.FoundedSeason) / 4.0, dyn = (w.Season - pol.DynastySince) / 4.0;
            pol.LineageTerm = p.LegitAge * Math.Min(1, age / p.LegitAgeYears) + (pol.Government == Government.Chiefdom ? p.LegitDynasty * Math.Min(1, dyn / p.LegitDynastyYears) : 0);
            pol.FairnessTerm = -p.LegitTax - p.LegitGrievance * gOut - (pol.Conscription ? p.LegitConscription : 0);
            pol.Performance += pol.Support; // M12: notables backing the ruler
            double target = Clamp(p.LegitBase + pol.Performance + pol.FaithTerm + pol.LineageTerm + pol.FairnessTerm, 0, 1);
            pol.Legitimacy = Clamp(pol.Legitimacy + p.LegitAdjust * (target - pol.Legitimacy), 0, 1);
        }

        // ---------- seasonal hooks ----------

        /// <summary>Food from the state granary for a hungry member (after the temple's relief).</summary>
        public static double Relief(World w, Settlement s, double need)
        {
            var pol = Of(w, s);
            if (pol == null || pol.Granary <= 0 || s.FoodStores >= need) return 0;
            double share = pol.StateGranary ? w.Params.GranaryLawRelief : w.Params.PolityRelief;
            double give = Math.Min(pol.Granary, (need - s.FoodStores) * share);
            pol.Granary -= give; s.FoodStores += give; pol.ReliefYear += give;
            return give;
        }

        /// <summary>How much the polity raises the riot threshold.</summary>
        public static double Order(World w, Settlement s)
        {
            var pol = Of(w, s);
            return pol == null ? 0 : w.Params.PolityOrder * pol.Legitimacy;
        }

        /// <summary>Suppression is (1 + PolitySuppression x legitimacy) times as likely in a polity.</summary>
        public static double Suppression(World w, Settlement s)
        {
            var pol = Of(w, s);
            return pol == null ? 1 : 1 + w.Params.PolitySuppression * pol.Legitimacy;
        }

        /// <summary>After a suppression in a polity: executions cost a little legitimacy.</summary>
        public static void Suppressed(World w, Settlement s, bool executed)
        {
            var pol = Of(w, s);
            if (pol != null && executed) pol.Legitimacy = Math.Max(0, pol.Legitimacy - w.Params.ExecutionLegitimacy);
        }

        /// <summary>Soldiers sent by the other members (effective labor), paid from the treasury, and conscription's
        /// added defense.</summary>
        public static double Aid(World w, Settlement s, out double conscription)
        {
            conscription = 0;
            var pol = Of(w, s);
            if (pol == null) return 0;
            var p = w.Params;
            if (pol.Conscription) conscription = p.ConscriptionDefense;
            double others = 0;
            foreach (var id in pol.Members) if (id != s.Id) others += w.Settlements[id - 1].SoldierLabor;
            double funded = Math.Min(1, pol.Treasury / Math.Max(1, p.AidTreasury * pol.Members.Count));
            return p.PolityAid * others * funded;
        }

        /// <summary>Seasonal grievance gain from taxes and conscription (cached yearly).</summary>
        public static double Burden(World w, Settlement s)
        {
            var pol = Of(w, s);
            if (pol == null) return 0;
            var p = w.Params;
            return p.TaxGrievance * (s.Id == pol.Capital ? p.CapitalTaxShare : 1) + (pol.Conscription ? p.ConscriptionGrievance : 0);
        }

        /// <summary>Exposure to the official faith, from the capital, for each member (idea spread).</summary>
        public static int OfficialFaith(World w, Settlement s, out Settlement capital)
        {
            capital = null;
            var pol = Of(w, s);
            if (pol == null || pol.OfficialFaith == 0 || pol.Capital == s.Id) return 0;
            capital = w.Settlements[pol.Capital - 1];
            return pol.OfficialFaith;
        }

        /// <summary>Persecution multiplier: a temple of the official faith persecutes harder.</summary>
        public static double PersecutionFactor(World w, Settlement s, int templeFaith)
        {
            var pol = Of(w, s);
            return pol != null && pol.OfficialFaith == templeFaith ? 1 + w.Params.OfficialPersecution : 1;
        }

        // ---------- helpers ----------

        public static int FaithOf(World w, Polity pol)
        {
            if (pol.OfficialFaith != 0) return pol.OfficialFaith;
            return w.Settlements[pol.Capital - 1].MajorityBelief;
        }

        public static long Population(World w, Polity pol)
        {
            long n = 0;
            foreach (var id in pol.Members) n += w.Settlements[id - 1].Population;
            return n;
        }

        private static double PolityNeed(World w, Polity pol)
        {
            double n = 0;
            foreach (var id in pol.Members) n += Simulator.AnnualConsumption(w.Settlements[id - 1], w.Params);
            return n;
        }

        private static double RulerStanding(World w, Polity pol)
        {
            if (pol.Ruler <= 0) return 0;
            var r = w.CharacterById(pol.Ruler);
            return r.Alive ? Math.Max(r.Standing, pol.Legitimacy) : 0;
        }

        private static Character StrongRebel(Settlement s)
        {
            Character best = null;
            foreach (var n in s.Notables)
                if (n.Status == CharacterStatus.Active && (n.Role == CharacterRole.Rebel || n.Role == CharacterRole.General) && (best == null || n.Standing > best.Standing)) best = n;
            return best;
        }

        /// <summary>A conquered settlement passes from one polity to another (M10).</summary>
        public static void Transfer(World w, Polity from, Polity to, Settlement s)
        {
            if (s.PolityId == from.Id) RemoveMember(w, from, s);
            if (from.Members.Count > 0 && from.Capital == s.Id) from.Capital = from.Members[0];
            AddMember(w, to, s);
        }

        /// <summary>A member goes its own way (its polity fell).</summary>
        public static void Release(World w, Polity from, Settlement s)
        {
            if (s.PolityId == from.Id) RemoveMember(w, from, s);
        }

        private static Cohort Largest(Settlement s, SimParams p)
        {
            Cohort best = null;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b]) if (c.Count > 1 && (best == null || c.Count > best.Count)) best = c;
            return best;
        }

        /// <summary>The character's latest riot (rebels) or their becoming high priest, in this settlement.</summary>
        private static ulong LastEventOf(World w, Settlement s, int character)
        {
            for (int i = s.Recent.Count - 1; i >= 0; i--)
                if (s.Recent[i].CharacterId == character) return s.Recent[i].Id;
            for (int i = w.Chronicle.Count - 1; i >= 0 && i >= w.Chronicle.Count - 4000; i--)
            {
                var e = w.Chronicle[i];
                if (e.CharacterId == character && (e.Type == WorldEventType.Riot || e.Type == WorldEventType.HighPriest || e.Type == WorldEventType.Promotion)) return e.Id;
            }
            return 0;
        }

        private static ulong DeathOf(World w, int character)
        {
            for (int i = w.Chronicle.Count - 1; i >= 0 && i >= w.Chronicle.Count - 4000; i--)
            {
                var e = w.Chronicle[i];
                if (e.CharacterId == character && (e.Type == WorldEventType.Death || e.Type == WorldEventType.Return)) return e.Id;
            }
            return 0;
        }

        private static ulong LatestOf(World w, Polity pol, WorldEventType type)
        {
            WorldEvent best = null;
            foreach (var id in pol.Members)
                foreach (var e in w.Settlements[id - 1].Recent)
                    if (e.Type == type && e.Settlement == id && (best == null || e.Id > best.Id)) best = e;
            return best != null ? best.Id : 0;
        }

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }
}
