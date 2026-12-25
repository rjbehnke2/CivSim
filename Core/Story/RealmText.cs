using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// Words for the realms and raids of rules 4 (DESIGN 6.41): a realm breaking apart at a disputed succession, told as
    /// who disputed what and why, and a raid's dead as a share of the town.
    /// </summary>
    public static class RealmText
    {
        /// <summary>What the parts of a realm quarrelled over: its throne, who should lead the faithful, who should lead
        /// the league.</summary>
        private static string Prize(World w, WorldEvent split)
        {
            switch (split.Polity > 0 && split.Polity <= w.Polities.Count ? w.Polities[split.Polity - 1].Government : Government.Chiefdom)
            {
                case Government.Theocracy: return "who should lead the faithful";
                case Government.Council: return "who should lead it";
                default: return "the throne";
            }
        }

        /// <summary>The realms that broke away in a split, as their founding events.</summary>
        private static List<WorldEvent> Founded(StoryIndex x, WorldEvent split)
        {
            var list = new List<WorldEvent>();
            foreach (var o in x.Effects(split.Id)) if (o.Type == WorldEventType.PolityFounded && o.Polity > 0) list.Add(o);
            return list;
        }

        /// <summary>The ruler whose end opened the quarrel, or null (a league's elder has no name).</summary>
        private static string Gone(StoryIndex x, WorldEvent split, int place)
        {
            foreach (var id in split.Causes)
                if (x.Event(id) is WorldEvent c && c.CharacterId >= 0) return Names.CharacterIn(x.World, c.CharacterId, place);
            return null;
        }

        /// <summary>" (child of Missa)" for a claimant who was the old ruler's child, " (kin of Missa)" for another of the
        /// house, else "".</summary>
        private static string Kin(StoryIndex x, WorldEvent split, int claimant)
        {
            var w = x.World;
            foreach (var id in split.Causes)
                if (x.Event(id) is WorldEvent d && d.CharacterId >= 0)
                {
                    var c = Names.Find(w, claimant); var ruler = Names.Find(w, d.CharacterId);
                    if (c == null || ruler == null) return "";
                    var born = Families.Of(w, c);
                    if (born != null && (born.Parent == ruler.Id || born.OtherParent == ruler.Id)) return " (child of " + Names.Given(w, ruler.Id) + ")";
                    return c.HouseId >= 0 && c.HouseId == ruler.HouseId ? " (kin of " + Names.Given(w, ruler.Id) + ")" : "";
                }
            return "";
        }

        internal static void Split(StoryIndex x, WorldEvent e, string who, int place, out string noun, out string sentence, List<string> facts)
        {
            var w = x.World;
            string realm = Names.Polity(w, e.Polity), gone = Gone(x, e, place);
            var founded = Founded(x, e);
            noun = "the breaking of " + realm + " in " + Number(founded.Count + 1);
            sentence = realm + " broke in " + Number(founded.Count + 1) + " over " + Prize(w, e) + (gone != null ? " when " + gone + " was gone" : " when its leading elder was gone");
            var held = new List<string> { (who ?? "its elders") + " kept " + Names.Settlement(w, e.Settlement) };
            foreach (var f in founded)
            {
                bool named = f.CharacterId >= 0;
                held.Add((named ? Names.CharacterIn(w, f.CharacterId, place) + Kin(x, e, f.CharacterId) + " took " + Names.Settlement(w, f.Settlement) : "the elders of " + Names.Settlement(w, f.Settlement) + " took it")
                    + (f.Severity > 1 ? " and " + Text.Plural((long)f.Severity - 1, "other town") : ""));
            }
            facts.Add(Text.Join(held));
        }

        /// <summary>A realm born of a split: "Dena claimed the throne of the kingdom of Istoley and founded the kingdom of
        /// Velmor at Velmor with 9 towns". Null for other foundings.</summary>
        internal static string Founding(StoryIndex x, WorldEvent e, string who, string realm, string place)
        {
            var split = SplitBehind(x, e);
            if (split == null) return null;
            string old = Names.Polity(x.World, split.Polity), towns = " with " + Text.Plural((long)Math.Max(1, e.Severity), "town");
            string prize = Prize(x.World, split);
            if (who == null) return realm + " broke from " + old + " at " + place + towns;
            return who + Kin(x, split, e.CharacterId) + " claimed " + (prize == "the throne" ? "the throne of " + old : "to lead " + old) + " and founded " + realm + " at " + place + towns;
        }

        private static WorldEvent SplitBehind(StoryIndex x, WorldEvent e)
        {
            foreach (var id in e.Causes) if (x.Event(id) is WorldEvent c && c.Type == WorldEventType.RealmSplit) return c;
            return null;
        }

        /// <summary>"Why?" for a split: what was disputed, by whom, and what made it break.</summary>
        internal static string Why(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            string gone = Gone(x, e, e.Settlement);
            var claims = new List<string>();
            claims.Add(e.CharacterId >= 0 ? Names.CharacterIn(w, e.CharacterId, e.Settlement) : "the elders of " + Names.Settlement(w, e.Settlement));
            foreach (var f in Founded(x, e)) claims.Add(f.CharacterId >= 0 ? Names.CharacterIn(w, f.CharacterId, e.Settlement) + Kin(x, e, f.CharacterId) : "the elders of " + Names.Settlement(w, f.Settlement));
            return "What was disputed: " + Prize(w, e) + (gone != null ? ", after " + gone : ", after its leading elder was gone") + ". " + Text.Cap(Text.Join(claims)) + " would not accept one another"
                + Because(e) + ".";
        }

        /// <summary>", because ...": the three heaviest of what weighed in a split.</summary>
        private static string Because(WorldEvent e)
        {
            var said = new List<string>();
            if (e.Weighed != null)
                foreach (var r in e.Weighed)
                {
                    if (said.Count == 3) break;
                    switch (r.Kind)
                    {
                        case WeighedKind.Mistrust: said.Add("the old rule had lost the people's trust (its legitimacy stood at " + Text.Pct(r.Size) + ")"); break;
                        case WeighedKind.Heirs: said.Add("more than one heir claimed the rule"); break;
                        case WeighedKind.Rivals: said.Add("strong rivals claimed the rule"); break;
                        case WeighedKind.OtherFaiths: said.Add(Text.Pct(r.Size) + " of its people held another faith than its court"); break;
                        case WeighedKind.OtherWays: said.Add("its towns had grown apart in their ways"); break;
                        case WeighedKind.Conquests: said.Add(Text.Plural(r.A, "town") + " lately conquered had no love for it"); break;
                        case WeighedKind.Overgrown: said.Add("it had grown too large for one successor to hold"); break;
                    }
                }
            return said.Count > 0 ? ", because " + Text.Join(said) : "";
        }

        // ---------- raids ----------

        /// <summary>The share of a town's people a raid killed. The chronicle keeps the dead but not the town's size then, so
        /// it is worked out from the raid's strength by the rule that killed them (Simulator, 3. Demography), with the
        /// town's ages as they are now.</summary>
        public static double RaidToll(World w, WorldEvent raid)
        {
            var p = w.Params;
            double open = 0.75; // the share of people old enough to be out and not too old, where nobody lives now
            if (raid.Settlement > 0 && raid.Settlement <= w.Settlements.Count)
            {
                var s = w.Settlements[raid.Settlement - 1];
                long all = s.Population, of = 0;
                for (int b = 1; b <= p.AdultBandMax && b < s.BandCount; b++) of += s.CountInBand(b);
                if (all > 0) open = of / (double)all;
            }
            return p.RaidDeathRate * raid.Severity * open;
        }

        /// <summary>A raid's place in the chronicle: most are everyday, the few that kill one in 100 or more are not.</summary>
        public static double RaidScore(World w, WorldEvent raid)
        {
            if (raid.Deaths <= 0) return 0.1;
            double x = Math.Min(1.5, RaidToll(w, raid) / 0.01);
            return 0.1 + 1.3 * x * x;
        }

        private static readonly int[] Rounded = { 2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 25, 30, 40, 50, 60, 70, 80, 90, 100, 120, 150, 200, 250, 300, 400, 500, 700, 1000 };

        /// <summary>A share as people say it: "one in 50".</summary>
        internal static string OneIn(double share)
        {
            if (share <= 0) return "none";
            double n = 1 / share;
            int best = Rounded[0];
            foreach (int r in Rounded) if (Math.Abs(Math.Log(r / n)) < Math.Abs(Math.Log(best / n))) best = r;
            return n > 1400 ? "one in thousands" : "one in " + Text.Num(best);
        }

        private static string Number(int n) { return n == 2 ? "two" : n == 3 ? "three" : n == 4 ? "four" : n == 5 ? "five" : n.ToString(); }
    }
}
