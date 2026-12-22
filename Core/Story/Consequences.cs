using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// What an intervention did (M13, DESIGN 6.24): the events it caused or helped cause (every event whose cause chain
    /// reaches the Intervention event, found by walking StoryIndex.Effects forward, bounded in depth and size), with
    /// totals and a plain summary ("Your drought on Velmor led to 2 famines that killed 1,240 people, a riot and the
    /// rise of Pera; refugees founded Osby."). Also: every intervention's report, the player's hand over the whole world,
    /// the interventions an event traces back to (for Why?), and a forecast in words. These are the player's views and
    /// say "you"; the ordinary chronicle never does. Read-only over the world.
    /// </summary>
    public static class Consequences
    {
        /// <summary>Steps down the chain followed, and most events gathered, for one report.</summary>
        public const int DefaultDepth = 8, DefaultMaxEvents = 400;
        /// <summary>Steps back, and most events visited, when looking for the interventions behind an event.</summary>
        public const int RootDepth = 12, RootNodes = 2000;

        public static ConsequenceReport Of(World w, Intervention iv) { return Of(new StoryIndex(w), iv); }

        /// <summary>An intervention's consequences: Direct (events citing its event), then Indirect (further down, up to
        /// maxDepth steps), each in chronicle order, at most maxEvents in all (Truncated if more were left out).</summary>
        public static ConsequenceReport Of(StoryIndex x, Intervention iv, int maxDepth = DefaultDepth, int maxEvents = DefaultMaxEvents)
        {
            var r = new ConsequenceReport { Intervention = iv };
            if (iv == null) { r.Summary = "No such intervention."; return r; }
            r.Event = x.Event(iv.Event);
            if (r.Event == null) { r.Summary = "This intervention left no record in the chronicle."; return r; }
            Walk(x, r.Event, maxDepth, maxEvents, r);
            Tally(x, r);
            r.Summary = Summarise(x, r);
            return r;
        }

        /// <summary>Every intervention's report, in the order they were made (the storyteller's included).</summary>
        public static List<ConsequenceReport> All(StoryIndex x)
        {
            var list = new List<ConsequenceReport>();
            foreach (var iv in x.World.Player.Interventions) list.Add(Of(x, iv));
            return list;
        }

        private static void Walk(StoryIndex x, WorldEvent root, int maxDepth, int maxEvents, ConsequenceReport r)
        {
            var seen = new HashSet<ulong> { root.Id };
            var frontier = new List<WorldEvent> { root };
            for (int depth = 1; depth <= maxDepth && frontier.Count > 0; depth++)
            {
                var next = new List<WorldEvent>();
                foreach (var e in frontier)
                    foreach (var o in x.Effects(e.Id))
                    {
                        if (seen.Contains(o.Id)) continue;
                        if (r.Direct.Count + r.Indirect.Count >= maxEvents) { r.Truncated = true; goto done; }
                        seen.Add(o.Id);
                        (depth == 1 ? r.Direct : r.Indirect).Add(o);
                        next.Add(o);
                    }
                if (depth == maxDepth)
                    foreach (var e in next)
                        foreach (var o in x.Effects(e.Id))
                            if (!seen.Contains(o.Id)) { r.Truncated = true; goto done; }
                frontier = next;
            }
            done:
            r.Direct.Sort(ByChronicle); r.Indirect.Sort(ByChronicle);
        }

        private static int ByChronicle(WorldEvent a, WorldEvent b) { return a.Id.CompareTo(b.Id); }

        private static void Tally(StoryIndex x, ConsequenceReport r)
        {
            r.DirectDeaths = r.Event.Deaths;
            r.Deaths = r.Event.Deaths;
            foreach (var e in r.Events)
            {
                if (e.Type != WorldEventType.Pandemic) r.Deaths += e.Deaths;
                switch (e.Type)
                {
                    case WorldEventType.Famine: r.Famines++; r.FamineDeaths += e.Deaths; break;
                    case WorldEventType.Plague: r.Plagues++; r.PlagueDeaths += e.Deaths; break;
                    case WorldEventType.Riot: r.Riots++; break;
                    case WorldEventType.WarDeclared: r.Wars++; break;
                    case WorldEventType.Migration: r.Migrations++; break;
                    case WorldEventType.Founding: r.Foundings++; break;
                    case WorldEventType.Abandonment: r.Abandonments++; break;
                    case WorldEventType.Coup: r.Coups++; break;
                    case WorldEventType.Conquest: r.Conquests++; break;
                    case WorldEventType.IdeaFounded: case WorldEventType.Schism: case WorldEventType.Syncretism: r.Ideas++; break;
                }
                if (EventText.IsRising(e.Type))
                {
                    r.Risings++;
                    if (e.CharacterId >= 0 && !r.Risen.Contains(e.CharacterId)) r.Risen.Add(e.CharacterId);
                }
            }
        }

        /// <summary>"a riot", "3 riots".</summary>
        private static string Count(int n, string one, string many) { return n == 1 ? (StartsWithVowel(one) ? "an " : "a ") + one : Text.Num(n) + " " + many; }

        private static bool StartsWithVowel(string s) { return s.Length > 0 && "aeiou".IndexOf(s[0]) >= 0; }

        private static string Killed(long dead) { return dead > 0 ? " that killed " + People(dead) : ""; }

        private static string People(long n) { return Text.Num(n) + (n == 1 ? " person" : " people"); }

        /// <summary>What followed, as list items ("2 famines that killed 1,240 people", "a riot", "the rise of Pera").</summary>
        private static List<string> Items(StoryIndex x, ConsequenceReport r, int here, int maxRisen, out string founded)
        {
            var w = x.World;
            var items = new List<string>();
            if (r.Famines > 0) items.Add(Count(r.Famines, "famine", "famines") + Killed(r.FamineDeaths));
            if (r.Plagues > 0) items.Add(Count(r.Plagues, "plague", "plagues") + Killed(r.PlagueDeaths));
            if (r.Riots > 0) items.Add(Count(r.Riots, "riot", "riots"));
            if (r.Wars > 0) items.Add(Count(r.Wars, "war", "wars"));
            if (r.Coups > 0) items.Add(Count(r.Coups, "coup", "coups"));
            if (r.Conquests > 0) items.Add(Count(r.Conquests, "conquest", "conquests"));
            if (r.Migrations > 0) items.Add(Count(r.Migrations, "migration", "migrations"));
            if (r.Abandonments > 0) items.Add(Count(r.Abandonments, "abandoned town", "abandoned towns"));
            if (r.Ideas > 0)
            {
                string name = null;
                foreach (var e in r.Events) if (x.IdeaOf(e) is Idea i && (e.Type == WorldEventType.IdeaFounded || e.Type == WorldEventType.Schism || e.Type == WorldEventType.Syncretism)) { name = i.Name; break; }
                items.Add(r.Ideas == 1 && name != null ? "the birth of " + name : Count(r.Ideas, "new idea", "new ideas"));
            }
            if (r.Risen.Count > 0)
            {
                if (r.Risen.Count <= maxRisen)
                {
                    var names = new List<string>();
                    foreach (int id in r.Risen) names.Add(Names.CharacterIn(w, id, here));
                    items.Add("the rise of " + Text.Join(names));
                }
                else items.Add("the rise of " + Text.Num(r.Risen.Count) + " notables");
            }
            founded = null;
            if (r.Foundings > 0)
            {
                var towns = new List<string>();
                foreach (var e in r.Events) if (e.Type == WorldEventType.Founding && towns.Count < 3) towns.Add(Names.Settlement(w, e.Settlement));
                if (r.Foundings > towns.Count) towns.Add(Text.Plural(r.Foundings - towns.Count, "more town"));
                founded = (r.Famines > 0 || r.Migrations > 0 || r.Abandonments > 0 ? "refugees" : "settlers") + " founded " + Text.Join(towns);
            }
            return items;
        }

        private static string Summarise(StoryIndex x, ConsequenceReport r)
        {
            var w = x.World;
            var e = r.Event;
            int here = e.Settlement;
            string subject = Text.Cap(EventText.Short(x, e, here, playerView: true));
            var items = Items(x, r, here, 2, out string founded);
            int total = r.Direct.Count + r.Indirect.Count;
            bool lasting = EventText.TryLever(e, out var k) && PlayerSystem.Def(k).MaxYears > 0 && w.Season <= e.EndSeason;
            var sb = new StringBuilder(subject);
            string killed = r.DirectDeaths > 0 ? " killed " + People(r.DirectDeaths) : null;
            if (items.Count == 0 && founded == null)
            {
                if (total == 0)
                {
                    if (killed != null) sb.Append(killed + "; nothing else has followed from it" + (lasting ? " yet" : "") + ".");
                    else sb.Append(" has led to nothing the chronicle records" + (lasting || w.Season - e.Season < 8 ? " yet" : "") + ".");
                    return sb.ToString();
                }
                sb.Append((killed != null ? killed + " and" : "") + " led to " + Text.Plural(total, "later event") + ".");
            }
            else
            {
                if (killed != null) sb.Append(killed + (items.Count > 0 ? " and" : ""));
                if (items.Count > 0) sb.Append(" led to " + Text.Join(items));
                if (founded != null) sb.Append(items.Count > 0 || killed != null ? "; " + founded : ", after which " + founded);
                sb.Append(".");
            }
            long told = r.DirectDeaths + r.FamineDeaths + r.PlagueDeaths;
            var more = new List<string>();
            if (r.Deaths > told) more.Add("In all, " + Text.Num(r.Deaths) + " people died");
            if (lasting) more.Add((more.Count > 0 ? "it" : "It") + " is still in force");
            if (more.Count > 0) sb.Append(" " + string.Join(", and ", more) + ".");
            if (r.Truncated) sb.Append(" The trail runs on beyond what is counted here.");
            return sb.ToString();
        }

        /// <summary>A report as text: the intervention in the player's voice, the summary, then what followed (direct
        /// consequences, then further down the chain), each line ending in its event id for links.</summary>
        public static string Describe(StoryIndex x, ConsequenceReport r, int maxLines = 20)
        {
            var sb = new StringBuilder();
            if (r.Event == null) { sb.AppendLine(r.Summary); return sb.ToString(); }
            var e = r.Event;
            sb.AppendLine(Text.Cap(EventText.Short(x, e, -1, playerView: true)) + ", " + EventText.When(e) + "  #" + e.Id);
            sb.AppendLine(EventText.Sentence(x, e, -1, playerView: true));
            if (r.Intervention != null) sb.AppendLine("It cost " + Text.Num((long)Math.Round(r.Intervention.Cost)) + " influence.");
            sb.AppendLine();
            sb.AppendLine(r.Summary);
            Section(x, sb, "What it led to directly:", r.Direct, e.Settlement, maxLines);
            Section(x, sb, "Further down the chain:", r.Indirect, e.Settlement, maxLines);
            return sb.ToString();
        }

        private static void Section(StoryIndex x, StringBuilder sb, string title, List<WorldEvent> events, int here, int maxLines)
        {
            if (events.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine(title);
            var shown = events;
            if (events.Count > maxLines)
            {
                // The most significant, told in order.
                var scored = new List<(WorldEvent e, double s)>();
                foreach (var o in events) scored.Add((o, Timeline.Significance(x, o)));
                scored.Sort((a, b) => a.s != b.s ? b.s.CompareTo(a.s) : a.e.Id.CompareTo(b.e.Id));
                shown = new List<WorldEvent>();
                for (int i = 0; i < maxLines; i++) shown.Add(scored[i].e);
                shown.Sort(ByChronicle);
            }
            foreach (var o in shown) sb.AppendLine("  " + World.YearOf(o.Season).ToString().PadLeft(4) + "  " + EventText.Sentence(x, o, here) + "  #" + o.Id);
            if (events.Count > shown.Count) sb.AppendLine("  ... and " + Text.Plural(events.Count - shown.Count, "lesser event"));
        }

        // ---------- the player's hand ----------

        /// <summary>The player's hand over the whole world (and, apart, the storyteller's): interventions made,
        /// influence spent, the events they led to (each counted once however many interventions reach it), deaths,
        /// the most notable consequences, and a summary.</summary>
        public static HandReport Hand(StoryIndex x)
        {
            var w = x.World;
            var h = new HandReport();
            var union = new ConsequenceReport();
            var seen = new HashSet<ulong>();
            foreach (var iv in w.Player.Interventions)
            {
                if (iv.ByStoryteller) { h.StorytellerInterventions++; h.StorytellerSpent += iv.Cost; continue; }
                h.Interventions++; h.InfluenceSpent += iv.Cost;
                var r = Of(x, iv);
                h.Reports.Add(r);
                if (r.Event == null) continue;
                if (seen.Add(r.Event.Id)) h.Deaths += r.Event.Deaths;
                foreach (var e in r.Events) if (seen.Add(e.Id)) union.Indirect.Add(e);
                h.Truncated |= r.Truncated;
            }
            union.Event = new WorldEvent();
            Tally(x, union);
            h.Deaths += union.Deaths;
            h.Events = union.Indirect.Count;
            h.Famines = union.Famines; h.Plagues = union.Plagues; h.Riots = union.Riots; h.Wars = union.Wars;
            h.Migrations = union.Migrations; h.Risings = union.Risings; h.Foundings = union.Foundings;
            var scored = new List<(WorldEvent e, double s)>();
            foreach (var e in union.Indirect) scored.Add((e, Timeline.Significance(x, e)));
            scored.Sort((a, b) => a.s != b.s ? b.s.CompareTo(a.s) : a.e.Id.CompareTo(b.e.Id));
            for (int i = 0; i < scored.Count && i < 5; i++) h.Notable.Add(scored[i].e);
            h.Notable.Sort(ByChronicle);

            var sb = new StringBuilder();
            if (h.Interventions == 0) sb.Append("You have not intervened in this world.");
            else
            {
                sb.Append("You have intervened " + Times(h.Interventions) + ", spending " + Text.Num((long)Math.Round(h.InfluenceSpent)) + " influence.");
                union.Event = new WorldEvent { Settlement = -1 };
                var items = Items(x, union, -1, 3, out string founded);
                if (h.Events == 0 && h.Deaths == 0) sb.Append(" Nothing the chronicle records has followed from it yet.");
                else
                {
                    sb.Append(" Your hand reaches " + Text.Plural(h.Events, "later event"));
                    if (items.Count > 0) sb.Append(": " + Text.Join(items));
                    if (founded != null) sb.Append("; " + founded);
                    sb.Append(".");
                    if (h.Deaths > 0) sb.Append(" " + Text.Num(h.Deaths) + " people died of it.");
                }
                if (h.Notable.Count > 0)
                {
                    var names = new List<string>();
                    foreach (var e in h.Notable) names.Add(EventText.Short(x, e) + " (" + EventText.When(e) + ")");
                    sb.Append(" The most notable: " + Text.Join(names) + ".");
                }
            }
            if (h.StorytellerInterventions > 0)
                sb.Append(" The storyteller has intervened " + Times(h.StorytellerInterventions) + ", spending " + Text.Num((long)Math.Round(h.StorytellerSpent)) + " of its own.");
            h.Summary = sb.ToString();
            return h;
        }

        private static string Times(int n) { return n == 1 ? "once" : n == 2 ? "twice" : Text.Num(n) + " times"; }

        // ---------- Why? ----------

        /// <summary>The Intervention events an event's cause chain reaches (nearest first, then oldest), walking back at
        /// most maxDepth steps and visiting at most maxNodes events. The event itself counts if it is one.</summary>
        public static List<WorldEvent> Roots(StoryIndex x, ulong eventId, int maxDepth = RootDepth, int maxNodes = RootNodes)
        {
            var found = new List<WorldEvent>();
            var root = x.InterventionEvents > 0 ? x.Event(eventId) : null;
            if (root == null) return found;
            var seen = new HashSet<ulong> { root.Id };
            var frontier = new List<WorldEvent> { root };
            if (root.Type == WorldEventType.Intervention) found.Add(root);
            for (int depth = 1; depth <= maxDepth && frontier.Count > 0; depth++)
            {
                var next = new List<WorldEvent>();
                var level = new List<WorldEvent>();
                foreach (var e in frontier)
                    foreach (var cid in e.Causes)
                    {
                        if (seen.Count >= maxNodes) break;
                        var c = x.Event(cid);
                        if (c == null || !seen.Add(c.Id)) continue;
                        next.Add(c);
                        if (c.Type == WorldEventType.Intervention) level.Add(c);
                    }
                level.Sort((a, b) => a.Season != b.Season ? a.Season.CompareTo(b.Season) : a.Id.CompareTo(b.Id));
                found.AddRange(level);
                frontier = next;
            }
            return found;
        }

        /// <summary>True if the event's cause chain reaches this intervention's event.</summary>
        public static bool TracesTo(StoryIndex x, ulong eventId, Intervention iv)
        {
            if (iv == null) return false;
            foreach (var e in Roots(x, eventId)) if (e.Id == iv.Event) return true;
            return false;
        }

        // ---------- forecasts ----------

        /// <summary>A forecast in a line ("Likely: about 300 deaths; famine risk up 35 points; unrest likely."). With
        /// a known baseline famine risk, the change reads "famine risk up from 5% to 40%".</summary>
        public static string DescribeForecast(Forecast f, LeverDef d, double baseFamineRisk = -1)
        {
            if (f == null) return "No forecast.";
            var parts = new List<string>();
            if (f.Deaths >= 0.5) parts.Add("about " + Rough(f.Deaths) + (Rough(f.Deaths) == "1" ? " death" : " deaths"));
            else if (f.Deaths <= -0.5) parts.Add("about " + Rough(-f.Deaths) + (Rough(-f.Deaths) == "1" ? " life" : " lives") + " spared");
            if (Math.Abs(f.FamineRisk) >= 0.005)
            {
                string dir = f.FamineRisk > 0 ? "up" : "down";
                if (baseFamineRisk >= 0)
                {
                    double after = Math.Max(0, Math.Min(1, baseFamineRisk + f.FamineRisk));
                    parts.Add("famine risk " + dir + " from " + Text.Pct(baseFamineRisk) + " to " + Text.Pct(after));
                }
                else parts.Add("famine risk " + dir + " " + Math.Round(100 * Math.Abs(f.FamineRisk)).ToString("0", CultureInfo.InvariantCulture) + " points");
            }
            if (f.Grievance >= 0.02) parts.Add(f.Grievance >= 0.1 ? "much more anger" : "more anger");
            else if (f.Grievance <= -0.02) parts.Add(f.Grievance <= -0.1 ? "much less anger" : "less anger");
            if (f.UnrestRisk >= 0.5) parts.Add("unrest likely");
            else if (f.UnrestRisk >= 0.2) parts.Add("unrest possible");
            else if (f.UnrestRisk >= 0.05) parts.Add("a small chance of unrest");
            foreach (var n in f.Notes) if (!string.IsNullOrEmpty(n)) parts.Add(n.TrimEnd('.'));
            string head = parts.Count == 0 ? "Likely: little that anyone would notice" : "Likely: " + string.Join("; ", parts);
            if (d != null && d.MaxYears > 0 && parts.Count > 0) head += " (over its span)";
            return head + ".";
        }

        /// <summary>The forecast for a plan (PlayerSystem.Preview: no state change, no RNG), in words.</summary>
        public static string DescribeForecast(World w, InterventionPlan plan)
        {
            return DescribeForecast(PlayerSystem.Preview(w, plan), PlayerSystem.Def(plan.Kind));
        }

        /// <summary>A count rounded for a forecast: 7, 40, 300, 1,200.</summary>
        private static string Rough(double v)
        {
            double r = v < 10 ? Math.Round(v) : v < 100 ? Math.Round(v / 5) * 5 : v < 1000 ? Math.Round(v / 50) * 50 : Math.Round(v / 100) * 100;
            return Text.Num((long)Math.Max(1, r));
        }
    }

    /// <summary>An intervention's consequences so far: the events (direct first, then further down; each in chronicle
    /// order), deaths (the intervention's own and every consequence's, each event counted once), and counts by kind;
    /// Summary is a plain sentence or two in the player's voice.</summary>
    public sealed class ConsequenceReport
    {
        public Intervention Intervention;
        /// <summary>The Intervention event (null if missing from the chronicle).</summary>
        public WorldEvent Event;
        public readonly List<WorldEvent> Direct = new List<WorldEvent>(), Indirect = new List<WorldEvent>();
        /// <summary>All deaths; those the intervention itself caused (a harsh winter, a flood); those in famines and plagues.</summary>
        public long Deaths, DirectDeaths, FamineDeaths, PlagueDeaths;
        /// <summary>Risings: promotions, prophets, generals, merchants and high priests; Risen: who rose, in order.</summary>
        public int Famines, Plagues, Riots, Wars, Migrations, Risings, Foundings, Abandonments, Coups, Conquests, Ideas;
        public readonly List<int> Risen = new List<int>();
        /// <summary>True if the walk stopped at its depth or size bound with more left to follow.</summary>
        public bool Truncated;
        public string Summary = "";

        /// <summary>Direct then Indirect.</summary>
        public IEnumerable<WorldEvent> Events
        {
            get { foreach (var e in Direct) yield return e; foreach (var e in Indirect) yield return e; }
        }
    }

    /// <summary>The player's hand over the world (Consequences.Hand): the player's interventions and their reports,
    /// influence spent, the events reached (counted once), deaths, counts by kind, the most notable consequences, and the
    /// storyteller's interventions apart.</summary>
    public sealed class HandReport
    {
        public int Interventions, StorytellerInterventions;
        public double InfluenceSpent, StorytellerSpent;
        public int Events, Famines, Plagues, Riots, Wars, Migrations, Risings, Foundings;
        public long Deaths;
        public bool Truncated;
        public readonly List<ConsequenceReport> Reports = new List<ConsequenceReport>();
        public readonly List<WorldEvent> Notable = new List<WorldEvent>();
        public string Summary = "";
    }
}
