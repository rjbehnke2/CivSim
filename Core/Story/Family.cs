using System.Collections.Generic;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>Words for notables' children (rules 4, DESIGN 6.41), shared by the life stories, "Why?" and the timeline.
    /// Read-only over the world.</summary>
    internal static class Family
    {
        /// <summary>The child a Birth event tells of (its Detail: "child 12"), or null.</summary>
        public static Child ChildOf(World w, WorldEvent e)
        {
            int id = Text.IntAfter(e.Detail, "child ");
            return id >= 1 && id <= w.Children.Count ? w.Children[id - 1] : null;
        }

        public static bool IsParent(World w, Character parent, Character ch)
        {
            var c = Families.Of(w, ch);
            return c != null && (c.Parent == parent.Id || c.OtherParent == parent.Id);
        }

        /// <summary>"Asha and Kara of Velmor", or the one parent the chronicle names.</summary>
        public static string Parents(World w, Child c, int context)
        {
            string a = Names.CharacterIn(w, c.Parent, context);
            return c.OtherParent > 0 ? a + " and " + Names.CharacterIn(w, c.OtherParent, context) : a;
        }

        /// <summary>A parent's children, eldest first: "Had 3 children: Asha, born in year 120, who came to rule the kingdom
        /// of Velmor; Bel, born in year 123, who died at 4; and Cor, born in year 126.", or null if they had none.</summary>
        public static string Children(World w, Character parent)
        {
            if (parent.Children <= 0) return null;
            var mine = new List<Child>();
            foreach (var c in w.Children) if (c.Parent == parent.Id || c.OtherParent == parent.Id) mine.Add(c);
            if (mine.Count == 0) return null;
            mine.Sort((a, b) => a.BirthSeason != b.BirthSeason ? a.BirthSeason.CompareTo(b.BirthSeason) : a.Id.CompareTo(b.Id));
            var told = new List<string>();
            foreach (var c in mine) told.Add(Names.ChildGiven(w, c.Id) + ", born in " + Names.Year(c.BirthSeason) + Fate(w, c));
            string list = told.Count == 1 ? told[0] : string.Join("; ", told.GetRange(0, told.Count - 1)) + "; and " + told[told.Count - 1];
            return "Had " + (mine.Count == 1 ? "one child" : mine.Count + " children") + ": " + list + ".";
        }

        private static string Fate(World w, Child c)
        {
            if (c.CharacterId > 0)
            {
                var ch = Names.Find(w, c.CharacterId);
                foreach (var pol in w.Polities) if (pol.Ruler == ch.Id) return ", who " + (ch.Alive ? "rules " : "came to rule ") + Names.Polity(w, pol.Id);
                return ch.Role == CharacterRole.Ruler ? ", who came to rule" : ", who became a " + Arcs.RoleWord(ch.Role);
            }
            if (!c.Dead) return "";
            int age = c.AgeAt(c.EndSeason);
            WorldEvent why = c.EndCause != 0 && c.EndCause <= (ulong)w.Chronicle.Count ? w.Chronicle[(int)c.EndCause - 1] : null;
            string how = why == null ? "" : why.Type == WorldEventType.Famine ? " of hunger" : why.Type == WorldEventType.Plague ? " of plague" : why.Type == WorldEventType.Raid ? " in a raid" : "";
            return ", who died" + how + (age < 1 ? " in their first year" : " at " + age);
        }
    }
}
