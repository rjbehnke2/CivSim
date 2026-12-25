using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>One event in an explanation's cause graph.</summary>
    public sealed class CauseNode
    {
        public WorldEvent Event;
        /// <summary>Steps back from the event being explained (0 = the event itself).</summary>
        public int Depth;
        /// <summary>Events in the graph this one is a cause of.</summary>
        public readonly List<ulong> LedTo = new List<ulong>();
        /// <summary>This event's causes that are in the graph, in the order the chronicle lists them.</summary>
        public readonly List<ulong> CausesShown = new List<ulong>();
    }

    /// <summary>
    /// "Why did this happen?" Walks the chronicle's Causes links backwards from an event, bounded in depth, in nodes and
    /// in causes followed per event (every direct cause of the event itself is always kept; deeper, the most
    /// significant ones), de-duplicated so cycles and shared causes are visited once, and tells the result oldest
    /// first. Read-only over the world.
    /// </summary>
    public static class Explain
    {
        public const int DefaultDepth = 5, DefaultNodes = 24, DefaultBreadth = 4;

        /// <summary>The cause graph of an event, oldest first (the event itself included, at depth 0). Empty if the
        /// event is unknown.</summary>
        public static List<CauseNode> CauseGraph(StoryIndex x, ulong eventId, int maxDepth = DefaultDepth, int maxNodes = DefaultNodes, int maxBreadth = DefaultBreadth)
        {
            var result = new List<CauseNode>();
            var root = x.Event(eventId);
            if (root == null) return result;
            var nodes = new Dictionary<ulong, CauseNode>();
            var queue = new Queue<CauseNode>();
            var first = new CauseNode { Event = root, Depth = 0 };
            nodes[root.Id] = first;
            queue.Enqueue(first);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                if (n.Depth >= maxDepth) continue;
                var causes = new List<WorldEvent>();
                foreach (var cid in n.Event.Causes)
                {
                    var c = x.Event(cid);
                    if (c != null && c != n.Event && !causes.Contains(c)) causes.Add(c);
                }
                if (n.Depth > 0 && causes.Count > maxBreadth)
                {
                    // Deeper in the graph, follow only the most significant causes.
                    var scored = new List<(WorldEvent e, double s)>();
                    foreach (var c in causes) scored.Add((c, Timeline.Significance(x, c)));
                    scored.Sort((a, b) => a.s != b.s ? b.s.CompareTo(a.s) : a.e.Id.CompareTo(b.e.Id));
                    var keep = new HashSet<WorldEvent>();
                    for (int i = 0; i < maxBreadth; i++) keep.Add(scored[i].e);
                    causes.RemoveAll(c => !keep.Contains(c));
                }
                foreach (var c in causes)
                {
                    if (!nodes.TryGetValue(c.Id, out var cn))
                    {
                        if (n.Depth > 0 && nodes.Count >= maxNodes) continue;
                        cn = new CauseNode { Event = c, Depth = n.Depth + 1 };
                        nodes[c.Id] = cn;
                        queue.Enqueue(cn);
                    }
                    if (!cn.LedTo.Contains(n.Event.Id)) cn.LedTo.Add(n.Event.Id);
                    if (!n.CausesShown.Contains(c.Id)) n.CausesShown.Add(c.Id);
                }
            }
            result.AddRange(nodes.Values);
            result.Sort((a, b) => a.Event.Season != b.Event.Season ? a.Event.Season.CompareTo(b.Event.Season) : a.Event.Id.CompareTo(b.Event.Id));
            return result;
        }

        public static string Why(World w, ulong eventId) { return Why(new StoryIndex(w), eventId); }

        /// <summary>A readable explanation: what happened, why (direct causes and what led to them), who was involved,
        /// the whole chain oldest first, and what followed. An intervention (M13) in the chain is told as the natural
        /// event it looks like; if it lies beyond the chain shown, a "Further back" line names it. playerView: the
        /// player's own view, where interventions are told as the player's (or the storyteller's) doing and a "Your
        /// hand" line names every intervention the chain reaches.</summary>
        public static string Why(StoryIndex x, ulong eventId, int maxDepth = DefaultDepth, int maxNodes = DefaultNodes, int maxBreadth = DefaultBreadth, bool playerView = false)
        {
            bool pv = playerView;
            var w = x.World;
            var e = x.Event(eventId);
            if (e == null) return "There is no event #" + eventId + " in the chronicle (it has " + Text.Num(w.Chronicle.Count) + " entries).\n";
            var graph = CauseGraph(x, eventId, maxDepth, maxNodes, maxBreadth);
            var byId = new Dictionary<ulong, CauseNode>();
            foreach (var n in graph) byId[n.Event.Id] = n;
            var root = byId[e.Id];
            var sb = new StringBuilder();

            sb.AppendLine(Text.Cap(EventText.Short(x, e, -1, pv)) + ", " + (e.Type == WorldEventType.Famine ? EventText.When(e) : EventText.Old(e) ? EventText.BeforeMemory : Names.Season(e.Season)) + "  #" + e.Id);
            sb.AppendLine(EventText.Sentence(x, e, -1, pv));
            sb.AppendLine();

            // Why: each direct cause, with what led to it.
            var direct = new List<CauseNode>();
            foreach (var id in root.CausesShown) if (!Reasons.OwnBeginning(e, byId[id].Event)) direct.Add(byId[id]);
            if (EventText.Old(e)) direct.Clear(); // what was so since before memory has no story
            direct.Sort((a, b) => a.Event.Season != b.Event.Season ? a.Event.Season.CompareTo(b.Event.Season) : a.Event.Id.CompareTo(b.Event.Id));
            int missing = 0;
            foreach (var cid in e.Causes) if (x.Event(cid) == null) missing++;
            if (direct.Count > 0)
            {
                var items = new List<string>();
                foreach (var d in direct)
                {
                    string item = EventText.Noun(x, d.Event, e.Settlement, pv);
                    // With few direct causes, say briefly what led to each (its two most significant causes).
                    var before = new List<WorldEvent>();
                    foreach (var cc in d.CausesShown) if (cc != e.Id) before.Add(byId[cc].Event);
                    if (direct.Count <= 3 && before.Count > 0)
                    {
                        before.Sort((a, b) => Timeline.Significance(x, b).CompareTo(Timeline.Significance(x, a)));
                        var names = new List<string>();
                        for (int i = 0; i < before.Count && i < 2; i++) names.Add(EventText.Short(x, before[i], e.Settlement, pv) + " (" + EventText.When(before[i]) + ")");
                        if (before.Count > 2) names.Add("more");
                        item += ", which followed " + Text.Join(names);
                    }
                    items.Add(item);
                }
                string list = items.Count == 1 ? items[0] : string.Join("; ", items.GetRange(0, items.Count - 1)) + "; and " + items[items.Count - 1];
                sb.AppendLine("Why: it happened because of " + list + ".");
            }
            // What the rules weighed (6.41): the answer itself when no event stands behind it, else beside the events.
            string reasons = Reasons.Of(x, e, out _);
            if (direct.Count == 0) sb.AppendLine("Why: " + (reasons != null ? reasons + "." : Motive(x, e) is string m0 ? "the chronicle names no earlier event. " + m0 : Background(w, e, pv)));
            else if (reasons != null && (e.Weighed != null || e.Type == WorldEventType.WarDeclared)) sb.AppendLine((e.Type == WorldEventType.Famine ? "Behind it: " : "What weighed in it: ") + reasons + ".");
            if ((direct.Count > 0 || reasons != null) && Motive(x, e) is string m) sb.AppendLine(m);
            if (missing > 0) sb.AppendLine("(" + Text.Plural(missing, "earlier cause") + " are no longer in the record.)");

            string who = Who(x, e);
            if (who != null) sb.AppendLine(who);

            // Interventions (M13) the chain reaches: the player's hand in the player view; in the ordinary view, only
            // those beyond the chain shown, told as the natural events they look like.
            var roots = Consequences.Roots(x, e.Id);
            roots.RemoveAll(r => r.Id == e.Id);
            // Already named: in the ordinary view, anything in the chain shown; in the player view, direct causes
            // (the Why line has just called them the player's).
            if (!pv) roots.RemoveAll(r => byId.ContainsKey(r.Id));
            else roots.RemoveAll(r => root.CausesShown.Contains(r.Id));
            if (roots.Count > 0)
            {
                var mine = new List<string>(); var teller = new List<string>();
                foreach (var r in roots)
                {
                    var list = pv && EventText.ByStoryteller(r) ? teller : mine;
                    if (list.Count == 3) { if (!list.Contains("more")) list.Add("more"); continue; }
                    list.Add(EventText.Short(x, r, e.Settlement, pv) + " (" + EventText.When(r) + ")");
                }
                if (!pv) sb.AppendLine("Further back: it traces to " + Text.Join(mine) + ".");
                else
                {
                    if (mine.Count > 0) sb.AppendLine("Your hand: this traces back to " + Text.Join(mine) + ".");
                    if (teller.Count > 0) sb.AppendLine("The storyteller's hand: this traces back to " + Text.Join(teller) + ".");
                }
            }

            if (graph.Count >= 2)
            {
                sb.AppendLine();
                sb.AppendLine("How it came about, oldest first:");
                foreach (var n in graph)
                {
                    string line = "  " + YearCell(n.Event) + "  " + EventText.Sentence(x, n.Event, e.Settlement, pv) + "  #" + n.Event.Id;
                    if (n.Event.Id == e.Id) line += "  (this event)";
                    else if (n.LedTo.Count > 0 && !(n.LedTo.Count == 1 && n.LedTo[0] == e.Id)) line += "  -> #" + string.Join(", #", n.LedTo);
                    if (pv && n.Event.Id != e.Id && n.Event.Type == WorldEventType.Intervention) line += EventText.ByStoryteller(n.Event) ? "  (the storyteller's hand)" : "  (your hand)";
                    sb.AppendLine(line);
                }
            }

            var after = x.Effects(e.Id);
            if (after.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("What followed:");
                int shown = 0;
                foreach (var a in after)
                {
                    if (shown++ == 8) { sb.AppendLine("  ... and " + Text.Plural(after.Count - 8, "more event")); break; }
                    sb.AppendLine("  " + YearCell(a) + "  " + EventText.Sentence(x, a, e.Settlement, pv) + "  #" + a.Id);
                }
            }
            return sb.ToString();
        }

        private static string YearCell(WorldEvent e) { return EventText.Old(e) ? " old" : World.YearOf(e.Season).ToString().PadLeft(4); }

        /// <summary>For people's choices (M12): the motive in words, reaching back through an ambition to what started
        /// it, or a patron's own decision. Null for other events.</summary>
        internal static string Motive(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            if (e.Type == WorldEventType.RealmSplit) return RealmText.Why(x, e); // 6.41
            if (e.CharacterId < 0) return null;
            var ch = Names.Find(w, e.CharacterId);
            string given = ch != null ? Names.Given(w, ch.Id) : Names.Character(w, e.CharacterId);
            int home = ch != null ? ch.CohortOrigin.Settlement : e.Settlement;
            switch (e.Type)
            {
                case WorldEventType.Decision:
                {
                    string why = Arcs.Reason(x, e);
                    var sb = new StringBuilder("Motive: " + given + " acted " + (why.Length > 0 ? why : "for reasons the chronicle does not record") + ".");
                    foreach (var cid in e.Causes)
                    {
                        var c = x.Event(cid);
                        if (c == null) continue;
                        if (c.Type == WorldEventType.Ambition && c.CharacterId == e.CharacterId)
                        {
                            var root = c.Causes.Count > 0 ? x.Event(c.Causes[0]) : null;
                            sb.Append(" " + given + " had taken up that ambition in " + Names.Year(c.Season) + (root != null ? ", after " + EventText.Noun(x, root, home) : "") + ".");
                        }
                        else if (c.Type == WorldEventType.Decision && c.CharacterId >= 0 && c.CharacterId != e.CharacterId)
                            sb.Append(" " + Text.Cap(EventText.Short(x, c, home)) + " came first (" + Names.Year(c.Season) + ").");
                        else if (e.Reason == "revenge")
                            sb.Append(" The wrong: " + EventText.Noun(x, c, home) + ".");
                    }
                    if (e.OtherCharacter >= 0 && ch != null && RelationSystem.Get(ch, e.OtherCharacter) is Relation r)
                    {
                        string tie = (r.Bonds & Bond.Spouse) != 0 ? "spouse" : (r.Bonds & Bond.Patron) != 0 ? "patron" : (r.Bonds & Bond.Client) != 0 ? "client"
                            : (r.Bonds & Bond.Rival) != 0 ? "rival" : (r.Bonds & Bond.Friend) != 0 ? "friend" : (r.Bonds & Bond.Kin) != 0 ? "kin" : null;
                        if (tie != null) sb.Append(" " + Names.Character(w, e.OtherCharacter) + " was " + given + "'s " + tie + ".");
                    }
                    return sb.ToString();
                }
                case WorldEventType.Ambition:
                {
                    var a = Arcs.ArcFor(x, e);
                    return "Motive: " + given + " wanted " + Arcs.Goal(x, ch, a) + ".";
                }
                case WorldEventType.Assassination:
                {
                    foreach (var cid in e.Causes)
                        if (x.Event(cid) is WorldEvent d && d.Type == WorldEventType.Decision && d.CharacterId == e.CharacterId)
                            return Motive(x, d);
                    return null;
                }
                default: return null;
            }
        }

        /// <summary>Why an event with no recorded cause can happen at all.</summary>
        private static string Background(World w, WorldEvent e, bool playerView = false)
        {
            string place = Names.Settlement(w, e.Settlement);
            if (EventText.Old(e)) return "it was so before anyone kept a record.";
            switch (e.Type)
            {
                case WorldEventType.Intervention:
                {
                    if (playerView) return EventText.ByStoryteller(e) ? "the storyteller chose it." : "you chose it.";
                    if (!EventText.TryLever(e, out var k)) return "the chronicle records no cause for it.";
                    switch (Player.PlayerSystem.Def(k).Category)
                    {
                        case Player.LeverCategory.Climate: return "the weather turns as it will; no one in " + place + " could have foreseen it.";
                        case Player.LeverCategory.Disease: return "sickness comes and goes without warning.";
                        case Player.LeverCategory.Land: return "the land changes in its own time: veins are found and worked out, fields tire and recover, roads open and close.";
                        default: return "the chronicle names no earlier event; it seemed to come from within.";
                    }
                }
                case WorldEventType.Famine:
                    return "the chronicle names no single cause. The harvest in " + place + " fell short"
                        + (EventText.HarshClimate(w, e.Settlement) ? ", as it often does in its harsh climate," : "") + " and the granaries could not cover it.";
                case WorldEventType.Raid: return "raiders strike where granaries are full; " + place + " had food worth taking.";
                case WorldEventType.Plague: return "plague comes without warning; this outbreak began in " + place + " itself.";
                case WorldEventType.Pandemic: return "pandemics arise rarely and without warning.";
                case WorldEventType.Riot: return "anger in " + place + " had been building for longer than anyone remembered a reason for.";
                case WorldEventType.Migration: return "people move toward towns with more food, land and safety.";
                case WorldEventType.Founding: return "crowded towns send settlers to found new ones on empty land.";
                case WorldEventType.Bond when e.Detail == "widowed": return Names.Character(w, e.OtherCharacter) + " had long gone back to ordinary life, and died there as people do.";
                case WorldEventType.Birth: return "a child of the marriage; the chronicle notes the births of ruling houses, for they may rule one day.";
                case WorldEventType.Split: return "the people of " + place + " had grown too different to stay one community.";
                default: return Reasons.Usual(w, e) ?? "the chronicle records no cause for it.";
            }
        }

        /// <summary>The person behind an event: who they were, the house they came from, what they had done before.</summary>
        private static string Who(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            if (e.CharacterId < 0) return null;
            var ch = Names.Find(w, e.CharacterId);
            if (ch == null) return null;
            string name = Names.Character(w, ch.Id), given = Names.Given(w, ch.Id);
            string role;
            switch (e.Type)
            {
                case WorldEventType.Riot: role = "It was led by "; break;
                case WorldEventType.Faction: role = "The movement's leader was "; break;
                case WorldEventType.IdeaFounded: case WorldEventType.Schism: role = "Its founder was "; break;
                default: role = "Who: "; break;
            }
            int age = (e.Season - ch.BirthSeason) / 4;
            var sb = new StringBuilder(role + name + ", aged " + age);
            if (ch.HeirOf >= 0 && ch.HouseId >= 0)
            {
                sb.Append(", heir to " + Names.House(w, ch.HouseId));
                var prev = ch.HeirOf >= 0 && ch.HeirOf != ch.Id ? Names.Find(w, ch.HeirOf) : null;
                if (prev != null)
                {
                    string deeds = Deeds(x, prev);
                    sb.Append((Family.IsParent(w, prev, ch) ? " and child of " : " after ") + Names.Character(w, prev.Id) + (deeds != null ? ", who " + deeds : ""));
                }
            }
            sb.Append(".");
            var earlier = new List<int>();
            foreach (var o in x.OfCharacter(ch.Id))
                if (o.Type == WorldEventType.Riot && o.Id < e.Id) earlier.Add(World.YearOf(o.Season));
            if (earlier.Count > 0) sb.Append(" " + given + " had already led " + (earlier.Count == 1 ? "a riot in " : "riots in ") + Years(earlier) + ".");
            var idea = ch.FoundedIdea >= 0 && e.Type != WorldEventType.IdeaFounded && e.Type != WorldEventType.Schism ? x.Idea(ch.FoundedIdea) : null;
            if (idea != null && x.Event(idea.FoundedEvent) is WorldEvent fe && fe.Id < e.Id) sb.Append(" " + given + " had founded " + idea.Name + " in " + Names.Year(fe.Season) + ".");
            if (e.Type != WorldEventType.Ambition && Arcs.At(x, ch, e.Season) is Arc arc && arc.Season < e.Season)
                sb.Append(" " + given + " had set out " + Arcs.Goal(x, ch, arc) + " in " + Names.Year(arc.Season) + ".");
            return sb.ToString();
        }

        /// <summary>A short record of a person's deeds and fate ("led riots in years 80 and 84 and was executed in
        /// year 84"), or null if there is nothing to say.</summary>
        internal static string Deeds(StoryIndex x, Character c)
        {
            var parts = new List<string>();
            var riots = new List<int>();
            bool movement = false;
            foreach (var o in x.OfCharacter(c.Id))
            {
                if (o.Type == WorldEventType.Riot) riots.Add(World.YearOf(o.Season));
                if (o.Type == WorldEventType.Faction && x.GroupOf(o) is CohortGroup g && g.ParentGroup < 0 && g.FounderId == c.Id) movement = true;
            }
            if (riots.Count > 0) parts.Add("led " + (riots.Count == 1 ? "a riot in " : "riots in ") + Years(riots));
            if (movement) parts.Add("founded a movement");
            if (c.FoundedIdea >= 0 && x.Idea(c.FoundedIdea) is Idea i) parts.Add("founded " + i.Name);
            string fate = Fate(x, c);
            if (fate != null) parts.Add(fate);
            return parts.Count > 0 ? Text.Join(parts) : null;
        }

        /// <summary>How a character's story ended, or null while they are still active ("was executed in year 84").</summary>
        public static string FateOf(StoryIndex x, Character c) { return Fate(x, c); }

        /// <summary>"was executed in year 84", "died of plague in year 90", "faded back into the population in year 95".</summary>
        internal static string Fate(StoryIndex x, Character c)
        {
            switch (c.Status)
            {
                case CharacterStatus.Dead:
                    foreach (var o in x.OfCharacter(c.Id))
                        if (o.Type == WorldEventType.Death && o.Detail != null)
                        {
                            string how = o.Detail;
                            int aged = how.IndexOf(" aged ", StringComparison.Ordinal);
                            if (aged >= 0) how = how.Substring(0, aged);
                            if (Text.Passive(how)) how = "was " + how;
                            return how + " in " + Names.Year(o.Season);
                        }
                    return "died in " + Names.Year(c.EndSeason);
                case CharacterStatus.Returned: return "faded back into the population in " + Names.Year(c.EndSeason);
                case CharacterStatus.Imprisoned: return "is in prison";
                default: return null;
            }
        }

        /// <summary>"year 80", "years 80 and 84", "years 80, 84, 90 and 2 more".</summary>
        internal static string Years(List<int> years)
        {
            var distinct = new List<string>();
            foreach (var y in years) { string s = y.ToString(); if (!distinct.Contains(s)) distinct.Add(s); }
            if (distinct.Count == 1) return "year " + distinct[0];
            if (distinct.Count > 5)
            {
                int more = distinct.Count - 4;
                distinct.RemoveRange(4, distinct.Count - 4);
                distinct.Add(more + " more");
            }
            return "years " + Text.Join(distinct);
        }
    }
}
