using System;
using System.Collections.Generic;
using System.Globalization;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// The reasons the rules weighed, in words (DESIGN 6.41): why a war, a breakaway, a joining or a famine came where no
    /// earlier event explains it, or beside those that do. From WorldEvent.Weighed where it was recorded; for older
    /// events, what the event itself still shows, saying so where the rest was not recorded. Nothing is guessed.
    /// </summary>
    public static class Reasons
    {
        /// <summary>The reasons as a sentence without its full stop, or null if there is nothing to tell of this event.
        /// Known: whether something did speak for it, rather than that nothing did or that it was not recorded.</summary>
        public static string Of(StoryIndex x, WorldEvent e, out bool known)
        {
            known = false;
            bool kept = e.Weighed != null && e.Weighed.Length > 0;
            switch (e.Type)
            {
                case WorldEventType.WarDeclared: return kept ? War(x, e, out known) : OldWar(e, out known);
                case WorldEventType.Secession: return kept ? Secession(x, e, out known) : e.Severity > 0
                    ? "the people of " + Names.Settlement(x.World, e.Settlement) + " were angry (unrest at " + Text.Pct(e.Severity) + "); what fed it was not recorded" : null;
                case WorldEventType.PolityJoined: return kept ? Joining(x, e, out known) : OldJoining(x, e, out known);
                case WorldEventType.Famine: return kept ? Famine(x, e, out known) : null;
                case WorldEventType.Ambition: return Ambition(x, e, out known);
                default: return null;
            }
        }

        private static string War(StoryIndex x, WorldEvent e, out bool known)
        {
            var w = x.World;
            var war = e.War > 0 && e.War <= w.Wars.Count ? w.Wars[e.War - 1] : null;
            string a = Names.Polity(w, e.Polity), b = war != null ? Names.Polity(w, war.Defender) : "its neighbour";
            var said = new List<string>();
            string strength = null;
            foreach (var r in e.Weighed)
            {
                switch (r.Kind)
                {
                    case WeighedKind.Strength:
                        if (r.Size >= 1.1) said.Add(a + " was " + Times(r.Size) + " " + b);
                        else strength = r.Size > 0.9 ? "the two were about equally strong" : b + " was the stronger";
                        break;
                    case WeighedKind.Temper: said.Add((r.A > 0 ? "its ruler, " + Names.Character(w, r.A) + "," : "its ruler") + " was " + (r.Size >= 0.6 ? "very " : "") + "ambitious and warlike"); break;
                    case WeighedKind.Want: said.Add(r.Size >= 0.7 ? "its people were in great want" : "its harvests had been thin"); break;
                    case WeighedKind.RivalFaith: said.Add("their faiths were rivals, " + Faith(x, r.A) + " against " + Faith(x, r.B)); break;
                    case WeighedKind.BorderFaith: said.Add("temples of rival faiths faced each other along its borders"); break;
                    case WeighedKind.Enmity: said.Add("it had not forgiven " + b + " for the past"); break;
                    case WeighedKind.Embargo: said.Add(b + " had closed its trade to it"); break;
                    case WeighedKind.Market: said.Add(b + " held the market town of " + Names.Settlement(w, r.A)); break;
                    case WeighedKind.Lack: said.Add("it was short of " + Names.Commodity(r.A) + ", which " + Names.Settlement(w, r.B) + " had"); break;
                    case WeighedKind.Urging: said.Add("people of standing were urging it"); break;
                }
            }
            known = said.Count > 0;
            if (!known) return "no want, quarrel or old wrong weighed in it, and " + (strength ?? "nothing else is told") + "; it was a gamble on conquest";
            return Text.Cap(Join(said)) + (strength != null ? ", though " + strength : "");
        }

        private static string OldWar(WorldEvent e, out bool known)
        {
            known = true;
            switch (e.Detail)
            {
                case "hunger": return "want at home weighed most in it";
                case "faith": return "rivalry between their faiths weighed most in it";
                case "revenge": return "enmity left by the past weighed most in it";
                case "trade": return "what it could gain in trade weighed most in it";
                case "ambition": known = false; return "no want, rival faith, old wrong or trade weighed much in it; how strong the two were was not recorded";
                default: known = false; return null;
            }
        }

        private static string Secession(StoryIndex x, WorldEvent e, out bool known)
        {
            var w = x.World;
            var fed = new List<string>();
            double trust = -1;
            foreach (var r in e.Weighed)
            {
                string s = null;
                switch (r.Kind)
                {
                    case WeighedKind.Mistrust: trust = r.Size; break;
                    case WeighedKind.Conquered: { var c = x.Event((ulong)r.A); s = c != null ? "its conquest in " + Names.Year(c.Season) : "its conquest"; break; }
                    case WeighedKind.Hunger: s = "hunger"; break;
                    case WeighedKind.Fear: s = "fear for their safety"; break;
                    case WeighedKind.Persecution: s = "the persecution of their faith"; break;
                    case WeighedKind.Taxes: s = "what the realm took from them"; break;
                    case WeighedKind.WarWeary: s = "a long war"; break;
                    case WeighedKind.Envy: s = "envy of the rich"; break;
                    case WeighedKind.Agitators: s = "agitators among them"; break;
                }
                if (s != null && fed.Count < 3) fed.Add(s);
            }
            known = fed.Count > 0;
            return "the people of " + Names.Settlement(w, e.Settlement) + " were angry (unrest at " + Text.Pct(e.Severity) + ")" + (known ? " over " + Text.Join(fed) : "")
                + (trust < 0 ? "" : ", and " + Names.Polity(w, e.Polity) + " was " + (trust < 0.3 ? "hardly" : trust < 0.6 ? "only partly" : "otherwise") + " trusted (its legitimacy stood at " + Text.Pct(trust) + ")");
        }

        private static string Joining(StoryIndex x, WorldEvent e, out bool known)
        {
            var w = x.World;
            string pol = Names.Polity(w, e.Polity), via = e.OtherParty > 0 ? Names.Settlement(w, e.OtherParty) : "its neighbour";
            var said = new List<string>();
            foreach (var r in e.Weighed)
                switch (r.Kind)
                {
                    case WeighedKind.Reach: said.Add("the rule of " + Names.Character(w, r.A) + " reached to its borders"); break;
                    case WeighedKind.SharedFaith: said.Add("it shared the faith of the realm, " + Faith(x, r.A)); break;
                    case WeighedKind.Trade: said.Add("it traded much with " + via); break;
                    case WeighedKind.Raids: said.Add("it wanted shelter from raids"); break;
                    case WeighedKind.Trust: said.Add(pol + " was well trusted (its legitimacy stood at " + Text.Pct(r.Size) + ")"); break;
                }
            known = said.Count > 0;
            return known ? Text.Cap(Join(said)) : null;
        }

        private static string OldJoining(StoryIndex x, WorldEvent e, out bool known)
        {
            known = e.Detail == "brought under rule";
            if (known) return "the reach of " + (e.CharacterId > 0 ? Names.Character(x.World, e.CharacterId) : "the realm's ruler") + " weighed most in it";
            return e.Detail == "by union" ? "it chose to join a realm at its border; what weighed in the choice was not recorded" : null;
        }

        private static string Famine(StoryIndex x, WorldEvent e, out bool known)
        {
            string place = Names.Settlement(x.World, e.Settlement), looted = null;
            double harvest = -1, weather = 1, soil = 1;
            foreach (var r in e.Weighed)
                switch (r.Kind)
                {
                    case WeighedKind.Harvest: harvest = r.Size; break;
                    case WeighedKind.Weather: weather = r.Size; break;
                    case WeighedKind.Soil: soil = r.Size; break;
                    case WeighedKind.Looted: { var by = x.Event((ulong)r.A); if (by != null) looted = EventText.Short(x, by, e.Settlement) + " (" + EventText.When(by) + ") had taken from its stores"; break; }
                }
            known = harvest >= 0 && harvest < 1 || looted != null;
            if (harvest < 0) return looted;
            string s;
            if (harvest >= 1) s = "the last harvest in " + place + " had been enough for the year, but the stores did not last";
            else
            {
                s = "the last harvest in " + place + " gave only " + Text.Pct(harvest) + " of what it eats in a year";
                double usual = harvest / weather;
                if (weather < 1) s += ", for the weather had cut it by " + Text.Pct(1 - weather) + (usual < 0.95 ? ", and even a usual year would have fallen short" : "");
                else s += ", though the weather was no worse than usual: there were more mouths than its fields could feed";
                if (soil < 1) s += "; its soil was worn";
            }
            return s + (looted != null ? "; and " + looted : "");
        }

        /// <summary>How an ambition ended, where no event decided it.</summary>
        private static string Ambition(StoryIndex x, WorldEvent e, out bool known)
        {
            known = false;
            if (e.Detail != "gave up" && e.Detail != "failed" && e.Detail != "achieved") return null;
            var arc = Arcs.ArcFor(x, e);
            string given = Names.Given(x.World, e.CharacterId);
            int years = arc.Start != null ? (e.Season - arc.Start.Season) / 4 : 0;
            known = true;
            if (e.Detail == "gave up") return years > 0 ? given + " had tried for " + Text.Plural(years, "year") + " without getting there" : given + " had tried without getting there";
            if (e.Detail == "achieved")
                switch (e.Reason)
                {
                    case "wealth": return given + "'s fortune had grown to what they set out for";
                    case "faith": return "their faith had won over the towns they set out for";
                    case "glory": return given + "'s name stood as high as they had wished";
                    case "protect": return given + " had stood by the town for " + Text.Plural(years, "year") + ", and it was still standing";
                }
            else
                switch (e.Reason)
                {
                    case "power": return "the realm " + given + " meant to rule had come to an end";
                    case "faith": return "no one held their faith any more";
                    case "protect": return given + " no longer lived there";
                }
            known = false;
            return null;
        }

        /// <summary>For everyday events with no event behind them: what the rule that makes them looks at, which is all
        /// that can be said. With its full stop; null where there is nothing honest to say.</summary>
        internal static string Usual(World w, WorldEvent e)
        {
            string place = Names.Settlement(w, e.Settlement), d = e.Detail ?? "";
            bool Is(string start) { return d.StartsWith(start, StringComparison.Ordinal); }
            switch (e.Type)
            {
                case WorldEventType.Death: return Is("died aged") ? "it was an ordinary death, of age or illness; no famine, plague or violence is recorded in it." : null;
                case WorldEventType.Return: return "their name had stood low for years, and people forgot them.";
                case WorldEventType.TechInvented: return "a town may hit on a thing at any time, sooner where it is large, its people are curious and its trade is busy; no hardship is recorded as the spur.";
                case WorldEventType.IdeaFounded: return "it came from its founder's own mind; no hardship or unrest is recorded as the spur.";
                case WorldEventType.Shortage: return e.OtherParty > 0 ? "less of it came from " + Names.Settlement(w, e.OtherParty) + ", and no war, embargo, bandits or trouble there are recorded as the reason."
                    : place + " bought none from others, and what it had of its own no longer covered its need.";
                case WorldEventType.MarketTown: return "more trade passed through " + place + " than through most towns, from several neighbours.";
                case WorldEventType.Route: return "trade between the two had been busy for years.";
                case WorldEventType.Caravan: return "merchants go where their goods fetch a better price.";
                case WorldEventType.Banditry: return "robbers gather on roads with rich trade, angry people and few soldiers near.";
                case WorldEventType.TradePact: return e.Detail == null || Is("urged") ? "neighbouring realms that trade much, and have no great quarrel, come to terms sooner or later." : null;
                case WorldEventType.Embargo: return Is("embargo lifted") ? "it had run its term." : e.Detail == null ? "enmity or rival faiths stood between the two realms; no single quarrel is recorded." : null;
                case WorldEventType.Law:
                    if (Is("repealed conscription")) return "raids had become rare.";
                    if (Is("repealed tolls")) return "too little trade crossed its borders to be worth taxing.";
                    if (Is("adopted tolls")) return "rich trade was crossing its borders.";
                    if (Is("repealed the official faith")) return "that faith no longer had the temple in the capital.";
                    if (Is("adopted a monopoly")) return "it held most of the known deposits.";
                    if (Is("repealed the monopoly")) return "it no longer held most of the known deposits.";
                    return null;
                case WorldEventType.Bond:
                    if (d == "friends") return "they had come to think well of each other over time; no one event is recorded as the reason.";
                    if (d == "rivals") return "they had come to think ill of each other over time; no one event is recorded as the reason.";
                    return null;
                case WorldEventType.PolityEnded: return Is("the last member") ? "a league needs two towns, and only one was left." : null;
                case WorldEventType.Succession: return Is("the new high priest") ? "in a holy realm the capital's high priest rules." : null;
                default: return null;
            }
        }

        /// <summary>Whether an ambition's end cites only its own beginning, which explains nothing.</summary>
        internal static bool OwnBeginning(WorldEvent e, WorldEvent cause)
        {
            return e.Type == WorldEventType.Ambition && e.Detail != "took up" && e.Detail != null && cause.Type == WorldEventType.Ambition && cause.CharacterId == e.CharacterId;
        }

        private static readonly string[] Words = { "", "", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

        private static string Times(double r)
        {
            if (r < 1.35) return "somewhat stronger than";
            if (r < 1.75) return "half as strong again as";
            if (r < 2.5) return "twice as strong as";
            if (r >= 98) return "many times as strong as";
            int n = (int)Math.Round(r);
            return (n < 10 ? Words[n] : n.ToString(CultureInfo.InvariantCulture)) + " times as strong as";
        }

        private static string Faith(StoryIndex x, int id) { return x.Idea(id) is Idea i ? i.Name : "an old faith"; }

        private static string Join(List<string> said)
        {
            return said.Count == 1 ? said[0] : string.Join("; ", said.GetRange(0, said.Count - 1)) + "; and " + said[said.Count - 1];
        }
    }
}
