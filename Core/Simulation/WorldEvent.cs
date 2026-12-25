using System.Collections.Generic;

namespace CivSim.Core.Simulation
{
    public enum WorldEventType { Famine, Plague, Raid, Riot, Promotion, Pandemic, Suppression, Death, Return, Faction, FactionEnd, Split, Merge, Migration, Founding, Abandonment, IdeaFounded, Schism, Syncretism, Conversion, IdeaExtinct, TempleFounded, TempleClosed, Rivalry, HighPriest, Prophet, TechInvented, TechLost, PolityFounded, PolityJoined, Secession, Succession, Coup, Law, PolityEnded, WarDeclared, Battle, Conquest, Peace, General, MarketTown, MarketLost, Merchant, Route, RouteLost, Caravan, Banditry, TradePact, Embargo, Shortage, Ambition, Decision, Bond, Assassination, Intervention, Birth, Governor, GovernorOut, Landowner, Scholar, RealmSplit }

    /// <summary>
    /// A chronicle entry (DESIGN 4.7). Settlement 0 means the whole world (pandemics). Causes link to earlier entries: "why did this happen".
    /// Famines are episodes: open from StartSeason until food recovers, then closed with their peak severity.
    /// </summary>
    public sealed class WorldEvent
    {
        public ulong Id;
        public WorldEventType Type;
        public int Season;
        /// <summary>Last season of an episode (famine); equal to Season for one-season events. Updated while open.</summary>
        public int EndSeason;
        /// <summary>True while an episode (famine) is still going. Seasons can be negative (prehistory), so this is a flag.</summary>
        public bool IsOpen;
        public int Settlement;
        public double Severity;
        /// <summary>Raider band for raids; -1 otherwise.</summary>
        public int OtherParty = -1;
        /// <summary>The character involved (promoted, leading a riot, suppressed, dead, returned); -1 otherwise.</summary>
        public int CharacterId = -1;
        /// <summary>The polity involved (World.Polities id, M9), or 0.</summary>
        public int Polity;
        /// <summary>The war involved (World.Wars id, M10), or 0.</summary>
        public int War;
        /// <summary>The commodity involved (Commodities.All index, M11), or -1.</summary>
        public int Commodity = -1;
        /// <summary>For decisions (M12): the action taken (ActionKind) and why ("ambition", "revenge", "need of safety",
        /// ...); for ambitions, the ambition. Null otherwise.</summary>
        public string Action, Reason;
        /// <summary>A second character involved (M12: the target of a decision, the other side of a bond, the victim of
        /// an assassination), or -1.</summary>
        public int OtherCharacter = -1;
        public long Deaths;
        public List<ulong> Causes = new List<ulong>();
        /// <summary>Short text for character events (e.g. "executed", "imprisoned 7 years", "aged 61").</summary>
        public string Detail;
        /// <summary>For wars, breakaways, joinings and famines: what the rules weighed when they decided it, the heaviest
        /// first (DESIGN 6.41). Told by "Why?"; nothing else reads it. Null if nothing was, or in older games.</summary>
        public WeighedReason[] Weighed;

        public override string ToString()
        {
            string when = "Y" + World.YearOf(Season) + "S" + World.SeasonOfYear(Season);
            string s = when + " #" + Id + " " + Type + (Settlement > 0 ? " in settlement " + Settlement : " (world)");
            if (Type == WorldEventType.Famine) s += IsOpen ? " (ongoing)" : " (" + (EndSeason - Season + 1) + " seasons)";
            bool hasSeverity = Type != WorldEventType.Promotion && Type != WorldEventType.Death && Type != WorldEventType.Return
                && Type != WorldEventType.FactionEnd && Type != WorldEventType.Merge && Type != WorldEventType.Founding && Type != WorldEventType.Abandonment
                && Type != WorldEventType.IdeaFounded && Type != WorldEventType.Schism && Type != WorldEventType.Syncretism && Type != WorldEventType.IdeaExtinct
                && Type != WorldEventType.TempleClosed && Type != WorldEventType.HighPriest && Type != WorldEventType.Prophet
                && Type != WorldEventType.TechInvented && Type != WorldEventType.TechLost
                && Type != WorldEventType.PolityFounded && Type != WorldEventType.PolityJoined && Type != WorldEventType.Succession
                && Type != WorldEventType.Law && Type != WorldEventType.PolityEnded
                && Type != WorldEventType.WarDeclared && Type != WorldEventType.Conquest && Type != WorldEventType.Peace && Type != WorldEventType.General
                && Type != WorldEventType.MarketTown && Type != WorldEventType.MarketLost && Type != WorldEventType.Merchant && Type != WorldEventType.Route
                && Type != WorldEventType.RouteLost && Type != WorldEventType.Caravan && Type != WorldEventType.TradePact && Type != WorldEventType.Embargo
                && Type != WorldEventType.Ambition && Type != WorldEventType.Decision && Type != WorldEventType.Bond && Type != WorldEventType.Assassination
                && Type != WorldEventType.Intervention && Type != WorldEventType.Birth && Type != WorldEventType.Governor && Type != WorldEventType.GovernorOut
                && Type != WorldEventType.Landowner && Type != WorldEventType.Scholar && Type != WorldEventType.RealmSplit;
            if (hasSeverity) s += (Type == WorldEventType.Battle ? ", attackers' odds " : Type == WorldEventType.Faction ? ", leader standing " : Type == WorldEventType.Split ? ", spread " : Type == WorldEventType.Migration || Type == WorldEventType.Conversion || Type == WorldEventType.TempleFounded ? ", share " : Type == WorldEventType.Rivalry ? ", strength " : ", severity ") + Severity.ToString("F2");
            if (Action != null) s += ", " + Action + (Reason != null ? " (" + Reason + ")" : "");
            if (Detail != null) s += ", " + Detail;
            if (OtherParty >= 0) s += Type == WorldEventType.Raid ? ", by raider band " + OtherParty : Type == WorldEventType.Founding ? ", from settlement " + OtherParty : ", to settlement " + OtherParty;
            if (CharacterId >= 0) s += ", character " + CharacterId;
            if (OtherCharacter >= 0) s += ", with character " + OtherCharacter;
            if (Polity > 0) s += ", polity " + Polity;
            if (War > 0) s += ", war " + War;
            if (Deaths > 0) s += ", " + Deaths + " dead";
            if (Causes.Count > 0) s += ", caused by #" + string.Join(", #", Causes);
            return s;
        }
    }
}
