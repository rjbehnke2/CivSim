using System;
using CivSim.Core.Characters;
using CivSim.Core.Rng;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// Deterministic names for people, places, houses and raider bands (storytelling layer, DESIGN 7 Phase 3).
    /// Every name is a pure function of the world seed and the entity id: no simulation RNG stream is touched and
    /// nothing is written into the world (Character.Name stays unset), so naming can never change a run.
    /// Places, houses and raider bands use a keyed permutation of the name space, so ids below the space's size get
    /// distinct names; people's given names are hashed (the "of Velmor" part tells most namesakes apart).
    /// </summary>
    public static class Names
    {
        private const ulong PersonTag = 0x9E55, ChildTag = 0x9E56, PlaceTag = 0x91ACE, HouseTag = 0x40E5, BandTag = 0xBA4D;

        // ---- syllable tables (entries unique within each table) ----

        private static readonly string[] PersonFirst =
        {
            "A", "Bra", "Ca", "Da", "E", "Fe", "Ga", "Ha", "I", "Jo", "Ka", "Le", "Ma", "Ne", "O", "Pe", "Ri", "Sa", "Te", "U",
            "Va", "Ye", "Za", "Lo", "Mi", "No", "Ro", "Se", "Tha", "Ve", "Wy", "Ae", "Cy", "Dra", "Ilo", "Ke", "Ty", "Bel", "Cor", "Is",
        };
        private static readonly string[] PersonMid = { "la", "ri", "no", "ve", "sa", "de", "mi", "ra", "le", "to" };
        private static readonly string[] PersonEnd =
        {
            "sha", "ren", "ra", "dan", "ric", "mon", "la", "thas", "na", "ris", "dor", "lle", "vin", "ro", "ssa", "tor",
            "wen", "nis", "ya", "rek", "mar", "len", "dra", "sin", "bek", "ran", "the", "lia",
        };

        private static readonly string[] PlaceFirst =
        {
            "Vel", "Kar", "Ash", "Bel", "Dun", "Fen", "Gal", "Hol", "Ist", "Kel", "Lor", "Mar", "Nor", "Oss", "Pel", "Quar",
            "Rav", "Sel", "Tir", "Ul", "Var", "Wes", "Yr", "Zen", "Bran", "Cael", "Dor", "Esk", "Gorm", "Harn", "Ith", "Lun",
            "Mor", "Nev", "Orm", "Rhos", "Stav", "Thal", "Tor", "Brey",
        };
        private static readonly string[] PlaceMid = { "a", "e", "i", "o", "an", "en", "ar", "il" };
        private static readonly string[] PlaceEnd =
        {
            "mor", "dun", "holt", "wick", "ford", "mere", "ton", "vale", "garde", "by", "ros", "thal", "stead", "wyn",
            "ack", "esh", "oth", "ain", "ir", "um", "ost", "bek", "ley", "brook",
        };

        private static readonly string[] HouseFirst =
        {
            "Tar", "Vos", "Hal", "Mer", "Cor", "Dun", "Ever", "Gal", "Ash", "Bry", "Kes", "Lan", "Mor", "Ost", "Pell", "Rav",
            "Sted", "Thorn", "Ulm", "Wyr", "Bran", "Cald", "Drey", "Fenn",
        };
        private static readonly string[] HouseMid = { "al", "er", "in", "ov" };
        private static readonly string[] HouseEnd = { "en", "ar", "is", "ow", "an", "ick", "ell", "ing", "or", "ane", "ett", "ard" };

        private static readonly string[] BandAdjective =
        {
            "Red", "Grey", "Black", "White", "Iron", "Bronze", "Ash", "Salt", "Thorn", "Storm", "Bone", "Ember", "Dust", "Frost", "Night", "Wild",
        };
        private static readonly string[] BandNoun =
        {
            "Jackals", "Wolves", "Hawks", "Riders", "Spears", "Vipers", "Crows", "Boars", "Hounds", "Lions", "Ravens", "Blades", "Horns", "Foxes", "Bears", "Kites",
        };

        private static readonly string[] SeasonNames = { "spring", "summer", "autumn", "winter" };

        // ---- pure name functions (seed, id) ----

        /// <summary>A given name, e.g. "Asha" or "Kalaris".</summary>
        public static string Person(ulong seed, int id) { return Person(seed, PersonTag, id); }

        private static string Person(ulong seed, ulong tag, int id)
        {
            ulong h = SeedMix.Of(seed, tag, (ulong)(uint)id);
            string first = PersonFirst[(int)(h % (ulong)PersonFirst.Length)];
            h /= (ulong)PersonFirst.Length;
            string end = PersonEnd[(int)(h % (ulong)PersonEnd.Length)];
            h /= (ulong)PersonEnd.Length;
            bool three = h % 4 == 0; // one in four names has a middle syllable
            h /= 4;
            return three ? first + PersonMid[(int)(h % (ulong)PersonMid.Length)] + end : first + end;
        }

        /// <summary>A place name, e.g. "Velmor" or "Karendun". Distinct for every id below 960 in a given world.</summary>
        public static string Place(ulong seed, int id) { return Compose(seed, PlaceTag, id, PlaceFirst, PlaceMid, PlaceEnd, 3); }

        /// <summary>A family name, e.g. "Taren". Distinct for every id below 288 in a given world.</summary>
        public static string Family(ulong seed, int id) { return Compose(seed, HouseTag, id, HouseFirst, HouseMid, HouseEnd, 4); }

        /// <summary>A raider band's name without the article, e.g. "Red Jackals". Distinct for band indices below 256.</summary>
        public static string Band(ulong seed, int index)
        {
            int n = BandAdjective.Length * BandNoun.Length;
            long k = index >= 0 && index < n ? Permute(seed, BandTag, index, n) : (long)(SeedMix.Of(seed, BandTag, (ulong)(uint)index) % (ulong)n);
            return BandAdjective[k / BandNoun.Length] + " " + BandNoun[k % BandNoun.Length];
        }

        // ---- world helpers (use these in all story text) ----

        /// <summary>A settlement's name; settlement 0 is the whole world.</summary>
        public static string Settlement(World w, int id) { return id <= 0 ? "the world" : Place(w.Seed, id); }

        /// <summary>A character's given name: the one they were born with, for a child who grew up on the record.</summary>
        public static string Given(World w, int characterId) { return Given(w, Find(w, characterId), characterId); }

        private static string Given(World w, Character c, int id) { return c != null && c.ChildId > 0 ? ChildGiven(w, c.ChildId) : Person(w.Seed, id); }

        /// <summary>The given name of a notable's child (World.Children id), risen or not.</summary>
        public static string ChildGiven(World w, int childId) { return Person(w.Seed, ChildTag, childId); }

        /// <summary>A child's name in full, as Character gives it once they rise: "Asha of Velmor".</summary>
        public static string Child(World w, int childId) { return ChildGiven(w, childId) + " of " + Settlement(w, w.Children[childId - 1].Birthplace); }

        /// <summary>A character's full name: given name and home settlement, e.g. "Asha of Velmor".</summary>
        public static string Character(World w, int characterId)
        {
            var c = Find(w, characterId);
            if (c == null) return characterId < 0 ? "no one" : Person(w.Seed, characterId);
            return Given(w, c, characterId) + " of " + Settlement(w, c.CohortOrigin.Settlement);
        }

        /// <summary>The given name alone when the character is from the place being talked about, else the full name.</summary>
        public static string CharacterIn(World w, int characterId, int settlement)
        {
            var c = Find(w, characterId);
            return c != null && c.CohortOrigin.Settlement == settlement ? Given(w, c, characterId) : Character(w, characterId);
        }

        /// <summary>A house (named for its founding character's id), e.g. "the house of Taren".</summary>
        public static string House(World w, int houseId) { return "the house of " + Family(w.Seed, houseId); }

        /// <summary>A polity by id, named for its first capital and its government now: "the chiefdom of Velmor" (a
        /// kingdom from 4 members), "the Velmor league", "the holy realm of Velmor".</summary>
        public static string Polity(World w, int polityId)
        {
            if (polityId < 1 || polityId > w.Polities.Count) return "a polity";
            var pol = w.Polities[polityId - 1];
            string at = Settlement(w, pol.Origin);
            switch (pol.Government)
            {
                case Government.Council: return "the " + at + " league";
                case Government.Theocracy: return "the holy realm of " + at;
                default: return (pol.PeakMembers >= 4 ? "the kingdom of " : "the chiefdom of ") + at;
            }
        }

        /// <summary>A war by id: "the war of the chiefdom of Ulby against the Marton league".</summary>
        public static string War(World w, int warId)
        {
            if (warId < 1 || warId > w.Wars.Count) return "a war";
            var war = w.Wars[warId - 1];
            return "the war of " + Polity(w, war.Attacker) + " against " + Polity(w, war.Defender);
        }

        /// <summary>A trade route between two settlements (M11): "the salt road from Velmor to Ulby", or "the road from
        /// Velmor to Ulby" for staples (commodity -1).</summary>
        public static string Road(World w, int a, int b, int commodity = -1)
        {
            return "the " + (commodity >= 0 && commodity < Commodities.Count ? Commodities.Name(commodity) + " " : "") + "road from " + Settlement(w, a) + " to " + Settlement(w, b);
        }

        /// <summary>A character's current ambition as a goal phrase ("to rule the kingdom of Velmor", "to avenge their
        /// forebear Kara of Velmor", "to spread Orithism"), or null if they have none (M12).</summary>
        public static string Ambition(StoryIndex x, Character ch)
        {
            if (ch == null) return null;
            var arcs = Arcs.Of(x, ch);
            if (arcs.Count == 0) return null;
            var a = arcs[arcs.Count - 1];
            if (ch.Ambition == AmbitionKind.None && a.Outcome == 0 && a.End == null) return null;
            return Arcs.Goal(x, ch, a);
        }

        /// <summary>As above; builds a StoryIndex (pass one when asking about many characters).</summary>
        public static string Ambition(World w, Character ch) { return ch == null || (ch.Ambition == AmbitionKind.None && !HasAmbitionEvents(w, ch)) ? null : Ambition(new StoryIndex(w), ch); }

        private static bool HasAmbitionEvents(World w, Character ch)
        {
            foreach (var e in w.Chronicle) if (e.Type == WorldEventType.Ambition && e.CharacterId == ch.Id) return true;
            return false;
        }

        /// <summary>An action as a short label ("plot a coup", "give alms"), for lists and panels (M12).</summary>
        public static string Action(ActionKind k)
        {
            switch (k)
            {
                case ActionKind.PlotCoup: return "plot a coup";
                case ActionKind.SeekPower: return "seek power";
                case ActionKind.PushLaw: return "press for a law";
                case ActionKind.RallyUnrest: return "stir up unrest";
                case ActionKind.BackRuler: return "back the ruler";
                case ActionKind.Marry: return "marry";
                case ActionKind.Recruit: return "gather followers";
                case ActionKind.Invest: return "invest in trade";
                case ActionKind.LeadSettlers: return "lead settlers";
                case ActionKind.FundTemple: return "endow the temple";
                case ActionKind.Hoard: return "hoard wealth";
                case ActionKind.GiveAlms: return "give alms";
                case ActionKind.Preach: return "preach";
                case ActionKind.FoundFaith: return "teach a new way";
                case ActionKind.Persecute: return "persecute unbelievers";
                case ActionKind.Convert: return "convert";
                case ActionKind.UrgeWar: return "urge war";
                case ActionKind.LeadRaid: return "lead a raid";
                case ActionKind.Assassinate: return "assassinate a rival";
                case ActionKind.Defect: return "defect";
                default: return Text.Words(k.ToString());
            }
        }

        /// <summary>A commodity by index, or "goods".</summary>
        public static string Commodity(int k) { return k >= 0 && k < Commodities.Count ? Commodities.Name(k) : "goods"; }

        /// <summary>A raider band by its chronicle party id, e.g. "the Red Jackals".</summary>
        public static string Raiders(World w, int party) { return "the " + Band(w.Seed, party - w.Params.RaiderPartyBase); }

        /// <summary>"spring of year 112".</summary>
        public static string Season(int season) { return SeasonNames[World.SeasonOfYear(season)] + " of year " + World.YearOf(season); }

        /// <summary>"year 112".</summary>
        public static string Year(int season) { return "year " + World.YearOf(season); }

        internal static Character Find(World w, int id)
        {
            if (id >= 1 && id <= w.Characters.Count && w.Characters[id - 1].Id == id) return w.Characters[id - 1];
            foreach (var c in w.Characters) if (c.Id == id) return c;
            return null;
        }

        // ---- machinery ----

        /// <summary>A two- or three-part name. Two-part names (first + end) and three-part names (first + mid + end)
        /// are separate spaces, each with its own permutation, so ids within the smaller space never collide.
        /// One id in threeIn picks the three-part space.</summary>
        private static string Compose(ulong seed, ulong tag, int id, string[] first, string[] mid, string[] end, int threeIn)
        {
            ulong h = SeedMix.Of(seed, tag, 0xF00D, (ulong)(uint)id);
            bool three = h % (ulong)threeIn == 0;
            long n = three ? (long)first.Length * mid.Length * end.Length : (long)first.Length * end.Length;
            long k = id >= 0 && id < n ? Permute(seed, tag + (three ? 1UL : 0UL), id, n) : (long)(SeedMix.Of(seed, tag, (ulong)(uint)id) % (ulong)n);
            string e = end[k % end.Length];
            k /= end.Length;
            if (!three) return first[k] + e;
            string m = mid[k % mid.Length];
            return first[k / mid.Length] + m + e;
        }

        /// <summary>A keyed bijection on [0, n): a four-round Feistel network on the smallest even number of bits that
        /// covers n, with cycle walking for values that land outside the range.</summary>
        private static long Permute(ulong seed, ulong tag, long x, long n)
        {
            int bits = 2;
            while ((1L << bits) < n) bits += 2;
            int half = bits / 2;
            ulong mask = (1UL << half) - 1;
            ulong v = (ulong)x;
            do
            {
                ulong l = v >> half, r = v & mask;
                for (int round = 0; round < 4; round++)
                {
                    ulong f = SeedMix.Of(seed, tag, (ulong)round, r) & mask;
                    ulong t = l ^ f;
                    l = r; r = t;
                }
                v = (l << half) | r;
            } while (v >= (ulong)n);
            return (long)v;
        }
    }
}
