using System.Collections.Generic;

namespace CivSim.Core.Simulation
{
    public enum WorldEventType { Famine, Plague, Raid, Riot, Promotion }

    /// <summary>
    /// A chronicle entry (DESIGN 4.7). Causes link to earlier entries: "why did this happen".
    /// Famines are episodes: open from StartSeason until food recovers, then closed with their peak severity.
    /// </summary>
    public sealed class WorldEvent
    {
        public ulong Id;
        public WorldEventType Type;
        public int Season;
        /// <summary>Last season of an episode (famine); equal to Season for one-season events. -1 while open.</summary>
        public int EndSeason;
        public int Settlement;
        public double Severity;
        /// <summary>Raider band for raids; -1 otherwise.</summary>
        public int OtherParty = -1;
        /// <summary>The promoted character for Promotion events; -1 otherwise.</summary>
        public int CharacterId = -1;
        public long Deaths;
        public List<ulong> Causes = new List<ulong>();

        public bool IsOpen { get { return EndSeason < 0; } }

        public override string ToString()
        {
            string when = "Y" + (Season / 4) + "S" + (Season % 4);
            string s = when + " #" + Id + " " + Type + " in settlement " + Settlement;
            if (Type == WorldEventType.Famine) s += IsOpen ? " (ongoing)" : " (" + (EndSeason - Season + 1) + " seasons)";
            if (Type != WorldEventType.Promotion) s += ", severity " + Severity.ToString("F2");
            if (OtherParty >= 0) s += ", by raider band " + OtherParty;
            if (CharacterId >= 0) s += ", character " + CharacterId;
            if (Deaths > 0) s += ", " + Deaths + " dead";
            if (Causes.Count > 0) s += ", caused by #" + string.Join(", #", Causes);
            return s;
        }
    }
}
