namespace CivSim.Core.Characters
{
    /// <summary>
    /// A named child of a notable (rules 4, DESIGN 6.41): a light record, one of their town's people like any other, and
    /// counted in its cohorts only. Has no traits, skills or doings until they rise, when they become a Character with
    /// this name, birth and parents (Character.ChildId). Families keeps the records.
    /// </summary>
    public sealed class Child
    {
        /// <summary>World.Children[Id - 1].</summary>
        public int Id;
        /// <summary>The parent whose house the child belongs to, and the other one (-1: the chronicle doesn't name them).</summary>
        public int Parent, OtherParent = -1;
        public int HouseId = -1;
        public int BirthSeason;
        /// <summary>Where they were born (their name says it), and where they live.</summary>
        public int Birthplace, Settlement;
        /// <summary>The Birth event, for a child of a ruling house born while the chronicle watched; else 0.</summary>
        public ulong BirthEvent;
        public bool Dead;
        /// <summary>When they died, and the famine, plague or raid that took them (0: none).</summary>
        public int EndSeason;
        public ulong EndCause;
        /// <summary>Who they became when they rose, or -1.</summary>
        public int CharacterId = -1;

        /// <summary>Whole years lived at a season.</summary>
        public int AgeAt(int season) { return (season - BirthSeason) / 4; }
    }
}
