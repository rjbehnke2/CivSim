using System;
using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Cohorts;
using CivSim.Core.Promotion;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>Someone with a claim to a house's throne: a grown child on the record, not yet risen (Child), or one who
    /// has already risen as something else (Risen, still with their Child record).</summary>
    public struct Claimant
    {
        public Child Child;
        public Character Risen;
        /// <summary>A child of the last ruler; else another of the house (a grandchild, a sibling, a nephew).</summary>
        public bool OfRuler;
    }

    /// <summary>
    /// Notable people's marriages, children and heirs under the realism rules (rules 4, DESIGN 6.41).
    ///   births:  each season, a married couple may have a child (SimParams.BirthChance, by the younger one's age); the
    ///            child belongs to the house of whichever parent rules, or else whose house rules, or else is of more
    ///            standing. Someone who comes to notice in middle age already has the family their years suggest (Household):
    ///            children born before the chronicle took notice of them
    ///   lives:   a child is one of their town's people, already counted in its cohorts, so a birth or death here moves
    ///            nobody: the record only says who one of them is. They run the risks of their age there, and live where
    ///            their parent lives until they are grown. An emptied town's children go with its people, or die with it
    ///   heirs:   Claimants lists a house's grown heirs; Prepare and Risen turn one into a notable, taken out of the
    ///            cohort of their town and age like anyone promoted, with their own birth, name, house and parents
    ///   spouses: one who went back to ordinary life is still married; Step tells when they die there, and only then is
    ///            the other widowed
    /// Under older rules there are no records and nothing here does anything. RNG: a stream of the town and season, drawn
    /// on only where there are children or couples, and one per notable (Household).
    /// </summary>
    public static class Families
    {
        public const ulong FamilyStreamTag = 0xFA317, HouseholdStreamTag = 0xFA318;

        // ---------- each season ----------

        /// <summary>One town's children and couples, after its notables have been stepped. risk: a person's chance of
        /// dying this season by age band, by its causes.</summary>
        internal static void Step(World w, Settlement s, Simulator.Hazard[] risk, WorldEvent plague, WorldEvent raid)
        {
            if (!w.Realism || w.Season < 0) return;
            bool couples = false;
            foreach (var ch in s.Notables) if (ch.SpouseId > 0) { couples = true; break; }
            if (!couples && s.Children.Count == 0) return;
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, FamilyStreamTag));
            for (int i = 0; i < s.Children.Count; i++)
            {
                var c = s.Children[i];
                double u = rng.NextDouble(), uCause = rng.NextDouble();
                var hz = risk[Band(c.AgeAt(w.Season), s.BandCount)];
                if (u < hz.Total)
                {
                    double x = uCause * (hz.Base + hz.Hunger + hz.Plague + hz.Raid) - hz.Base;
                    var cause = x < 0 ? null : x < hz.Hunger ? s.OpenFamine : x < hz.Hunger + hz.Plague ? plague : raid;
                    Die(w, c, cause);
                    s.Children.RemoveAt(i--);
                }
                else if (c.AgeAt(w.Season) < p.GrownAge && World.SeasonOfYear(w.Season) == 0)
                {
                    var home = Home(w, c);
                    if (home == null || home == s) continue;
                    s.Children.RemoveAt(i--); home.Children.Add(c); c.Settlement = home.Id;
                }
            }
            foreach (var ch in s.Notables)
            {
                if (ch.SpouseId <= 0) continue;
                var o = w.CharacterById(ch.SpouseId);
                double u = rng.NextDouble(), uSpouse = rng.NextDouble();
                if (o.Alive && o.Id < ch.Id) continue; // a couple is asked about once, where the first of them lives
                if (o.Status == CharacterStatus.Returned && uSpouse < risk[Band(o.AgeAt(w.Season), s.BandCount)].Total)
                {
                    ch.SpouseId = -1;
                    var ev = w.NewEvent(WorldEventType.Bond, s, 0);
                    ev.CharacterId = ch.Id; ev.OtherCharacter = o.Id; ev.Detail = "widowed";
                    continue;
                }
                if (ch.Status != CharacterStatus.Active || (o.Status != CharacterStatus.Active && o.Status != CharacterStatus.Returned)) continue;
                if (u < Fertility(w, ch, o)) Birth(w, ch, o);
            }
        }

        private static int Band(int age, int bands) { return Math.Max(0, Math.Min(bands - 1, age / AgeBands.Width)); }

        /// <summary>Where a child not yet grown belongs: with the parent whose house they are of, else the other one; null
        /// when neither is a living notable (they stay where they are).</summary>
        private static Settlement Home(World w, Child c)
        {
            foreach (int id in new[] { c.Parent, c.OtherParent })
                if (id > 0 && w.CharacterById(id).Alive) return w.Settlements[w.CharacterById(id).Settlement - 1];
            return null;
        }

        private static void Die(World w, Child c, WorldEvent cause)
        {
            c.Dead = true; c.EndSeason = w.Season; c.EndCause = cause != null ? cause.Id : 0;
        }

        /// <summary>A couple's chance of a child this season.</summary>
        private static double Fertility(World w, Character a, Character b)
        {
            var p = w.Params;
            if (Math.Max(a.Children, b.Children) >= p.ChildrenMax || w.Season - Math.Max(a.LastBirth, b.LastBirth) < p.BirthGapSeasons) return 0;
            int x = a.AgeAt(w.Season), y = b.AgeAt(w.Season), young = Math.Min(x, y);
            if (Math.Max(x, y) > p.BirthElderMax || young < p.BirthAgeMin) return 0;
            return p.BirthChance * Math.Max(0, Math.Min(1, (p.BirthAgeEnd - young) / (double)(p.BirthAgeEnd - p.BirthAgeFull)));
        }

        private static void Birth(World w, Character a, Character b)
        {
            if (b.Alive && (Rank(w, b) > Rank(w, a) || (Rank(w, b) == Rank(w, a) && b.Standing > a.Standing))) { var t = a; a = b; b = t; }
            var s = w.Settlements[a.Settlement - 1];
            var c = Record(w, a, w.Season);
            c.OtherParent = b.Id;
            b.Children++; b.LastBirth = w.Season;
            if (Rank(w, a) == 0) return; // told in its parents' lives; only a ruling house's children are news
            var ev = w.NewEvent(WorldEventType.Birth, s, 0);
            ev.CharacterId = a.Id; ev.OtherCharacter = b.Id; ev.Detail = "child " + c.Id;
            var pol = PolitySystem.Of(w, s); if (pol != null) ev.Polity = pol.Id;
            c.BirthEvent = ev.Id;
        }

        private static Child Record(World w, Character parent, int born)
        {
            var c = new Child
            {
                Id = w.Children.Count + 1, Parent = parent.Id, HouseId = parent.HouseId >= 0 ? parent.HouseId : parent.Id,
                BirthSeason = born, Birthplace = parent.Settlement, Settlement = parent.Settlement,
            };
            w.Children.Add(c);
            w.Settlements[parent.Settlement - 1].Children.Add(c);
            parent.Children++; parent.LastBirth = born;
            return c;
        }

        /// <summary>2 for a chiefdom's ruler, 1 for one of the house that rules their town, else 0.</summary>
        private static int Rank(World w, Character ch)
        {
            var pol = PolitySystem.Of(w, w.Settlements[ch.Settlement - 1]);
            if (pol == null || pol.Government != Government.Chiefdom) return 0;
            return pol.Ruler == ch.Id ? 2 : pol.Dynasty >= 0 && pol.Dynasty == ch.HouseId ? 1 : 0;
        }

        /// <summary>The children someone already has when they come to notice as a ruler, merchant, general, riot leader, governor or landowner,
        /// or first marry: most rise in middle age, long after people start a family. One never married on the record and
        /// with no child there has had the family their years suggest, of whom the chronicle names those still living. It
        /// doesn't name the other parent, who is taken to be gone (they may marry). Children of the years after they rose
        /// come only from marriages on the record.</summary>
        public static void Household(World w, Character ch)
        {
            if (!w.Realism || ch.Children > 0 || ch.SpouseId > 0) return;
            foreach (var r in ch.Relations) if ((r.Bonds & Bond.Spouse) != 0) return;
            var p = w.Params;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)ch.Id, HouseholdStreamTag));
            int wed = 20 + rng.NextInt(10), last = int.MinValue / 2, rose = ch.AgeAt(ch.RoseSeason);
            for (int age = wed; age < rose && age < p.BirthAgeEnd && ch.Children < p.ChildrenMax; age++)
            {
                double u = rng.NextDouble(), uLives = rng.NextDouble();
                int born = ch.BirthSeason + 4 * age + rng.NextInt(4);
                double chance = 1 - Math.Pow(1 - p.BirthChance, 4);
                if (u >= chance * Math.Min(1, (p.BirthAgeEnd - age) / (double)(p.BirthAgeEnd - p.BirthAgeFull)) || born >= ch.RoseSeason || born - last < p.BirthGapSeasons) continue;
                last = born;
                double lives = 1;
                for (int y = 0; y < (w.Season - born) / 4; y++) lives *= 1 - p.MortalityAnnual[Band(y, p.MortalityAnnual.Length)];
                if (uLives < lives) Record(w, ch, born);
            }
        }

        /// <summary>An emptied town: its children go with its people, or are its last dead.</summary>
        public static void Abandon(World w, Settlement s, Settlement dest, WorldEvent ev)
        {
            foreach (var c in s.Children)
                if (dest != null) { c.Settlement = dest.Id; dest.Children.Add(c); } else Die(w, c, ev);
            s.Children.Clear();
        }

        // ---------- marriage ----------

        /// <summary>Whether someone is free to marry. A spouse who went back to ordinary life is still a spouse (older
        /// rules forgot them).</summary>
        public static bool Unmarried(World w, Character c)
        {
            if (c.SpouseId <= 0) return true;
            var o = w.CharacterById(c.SpouseId);
            return w.Realism ? o.Status == CharacterStatus.Dead : !o.Alive;
        }

        /// <summary>Parent and child, or children of one parent.</summary>
        public static bool CloseKin(World w, Character a, Character b)
        {
            var x = Of(w, a); var y = Of(w, b);
            if (x != null && (x.Parent == b.Id || x.OtherParent == b.Id)) return true;
            if (y != null && (y.Parent == a.Id || y.OtherParent == a.Id)) return true;
            return x != null && y != null && (x.Parent == y.Parent || x.Parent == y.OtherParent || (x.OtherParent > 0 && (x.OtherParent == y.Parent || x.OtherParent == y.OtherParent)));
        }

        /// <summary>The record of the child a notable was, or null.</summary>
        public static Child Of(World w, Character ch) { return ch != null && ch.ChildId > 0 ? w.Children[ch.ChildId - 1] : null; }

        // ---------- heirs ----------

        /// <summary>
        /// Who could follow a realm's last ruler (pol.Ruler, or whoever was the last): grown living children of theirs,
        /// the eldest first, then the rest of the ruling house's grown children, the eldest first. Only those living in
        /// the realm's towns count: a child whose town was taken lives on there without a claim, unless it comes back.
        /// Risen ones count unless they are priests, prophets or rulers already. Ask .Count for how many there are (two or more
        /// are rivals); Heir is the one who follows. Empty under older rules. Changes nothing, draws nothing.
        /// </summary>
        public static List<Claimant> Claimants(World w, Polity pol)
        {
            var list = new List<Claimant>();
            if (!w.Realism || pol.Ruler <= 0) return list;
            void Consider(Child c, Character risen)
            {
                bool ofRuler = c.Parent == pol.Ruler || c.OtherParent == pol.Ruler;
                if ((ofRuler || (pol.Dynasty >= 0 && c.HouseId == pol.Dynasty)) && c.AgeAt(w.Season) >= w.Params.GrownAge) list.Add(new Claimant { Child = c, Risen = risen, OfRuler = ofRuler });
            }
            foreach (int id in pol.Members)
            {
                var s = w.Settlements[id - 1];
                foreach (var c in s.Children) Consider(c, null);
                foreach (var ch in s.Notables)
                    if (ch.ChildId > 0 && ch.Id != pol.Ruler && ch.Status == CharacterStatus.Active && (ch.Role == CharacterRole.Rebel || ch.Role == CharacterRole.General || ch.Role == CharacterRole.Merchant))
                        Consider(Of(w, ch), ch);
            }
            list.Sort((a, b) => a.OfRuler != b.OfRuler ? (a.OfRuler ? -1 : 1) : a.Child.BirthSeason != b.Child.BirthSeason ? a.Child.BirthSeason.CompareTo(b.Child.BirthSeason) : a.Child.Id.CompareTo(b.Child.Id));
            return list;
        }

        /// <summary>The house's heir (the first of Claimants), or null: then the heir is some other kinsman, drawn from the
        /// capital's people as ever.</summary>
        public static Claimant? Heir(World w, Polity pol)
        {
            var list = Claimants(w, pol);
            return list.Count > 0 ? list[0] : (Claimant?)null;
        }

        /// <summary>The eldest grown child of a house living in a town (for the heirs of riot leaders and merchants), or
        /// null. A living ruler's children wait for the throne instead.</summary>
        public static Child HeirIn(World w, Settlement s, int house)
        {
            Child best = null;
            var pol = PolitySystem.Of(w, s);
            foreach (var c in s.Children)
            {
                if (c.HouseId != house || c.AgeAt(w.Season) < w.Params.GrownAge || (best != null && c.BirthSeason >= best.BirthSeason)) continue;
                if (pol != null && pol.Ruler > 0 && (c.Parent == pol.Ruler || c.OtherParent == pol.Ruler)) continue;
                best = c;
            }
            return best;
        }

        /// <summary>Sets a request up for a child to rise and returns the cohort they are counted in: the largest of their
        /// town and age (or of the nearest age anyone there is of); null if the town has nobody left to be them.</summary>
        public static Cohort Prepare(World w, Child c, PromotionRequest req)
        {
            var s = w.Settlements[c.Settlement - 1];
            int band = Band(c.AgeAt(w.Season), s.BandCount);
            Cohort from = null;
            for (int d = 0; d < s.BandCount && from == null; d++)
                for (int k = 0; k < (d == 0 ? 1 : 2); k++)
                {
                    int b = k == 0 ? band - d : band + d;
                    if (b < 0 || b >= s.BandCount) continue;
                    foreach (var x in s.Bands[b]) if (x.Count > 1 && (from == null || x.Count > from.Count)) from = x;
                }
            if (from == null) return null;
            req.CohortKey = from.Key; req.Born = c.BirthSeason; req.MinAge = req.MaxAge = 0;
            req.InheritAxes = w.CharacterById(c.Parent).BaseAxes; req.Heritability = w.Params.Heritability;
            return from;
        }

        /// <summary>The child has become this notable (just promoted with Prepare's request; role, town and house are the
        /// caller's to set).</summary>
        public static void Risen(World w, Child c, Character ch)
        {
            ch.ChildId = c.Id; c.CharacterId = ch.Id;
            var o = ch.CohortOrigin;
            ch.CohortOrigin = new CohortKey(c.Birthplace, o.AgeBand, o.Occupation, o.Culture, o.Faith, o.Group); // they keep the name they were born with
            w.Settlements[c.Settlement - 1].Children.Remove(c);
            c.Settlement = 0;
            foreach (int id in new[] { c.Parent, c.OtherParent })
                if (id > 0 && w.CharacterById(id).Alive) RelationSystem.KinTie(w, ch, w.CharacterById(id), w.Params.KinOpinion, 0);
        }

        internal static ulong Hash(World w, ulong h)
        {
            foreach (var c in w.Children)
            {
                h = World.Mix(h, (ulong)c.Id); h = World.Mix(h, (ulong)(uint)c.BirthSeason); h = World.Mix(h, (ulong)c.Parent); h = World.Mix(h, (ulong)(uint)c.OtherParent);
                h = World.Mix(h, (ulong)(uint)c.HouseId); h = World.Mix(h, (ulong)c.Settlement); h = World.Mix(h, (ulong)(uint)c.CharacterId); h = World.Mix(h, c.Dead ? 1UL + (ulong)(uint)c.EndSeason : 0UL);
            }
            return h;
        }
    }
}
