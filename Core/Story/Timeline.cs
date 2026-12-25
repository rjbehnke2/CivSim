using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>What a timeline covers and how long it may be.</summary>
    public sealed class TimelineOptions
    {
        /// <summary>0 for the whole world, else one settlement's id.</summary>
        public int Settlement;
        public int FromYear = 0;
        /// <summary>Last year included; default: the last year simulated.</summary>
        public int ToYear = int.MaxValue;
        /// <summary>Years per section (10 or 100 are natural); 0 picks decades for spans up to 150 years, else centuries.</summary>
        public int BucketYears;
        /// <summary>Most entries in the whole timeline (section summaries not counted).</summary>
        public int MaxEntries = 60;
        /// <summary>The player's own view (M13): interventions are told as the player's (or the storyteller's) doing,
        /// marked in the rendered text, and counted as such in the summaries. Off, they read as natural events.</summary>
        public bool PlayerView;
    }

    public sealed class TimelineEntry
    {
        public WorldEvent Event;
        public double Score;
        public string Text;
        /// <summary>True for an intervention (M13); a player-facing view may mark it.</summary>
        public bool Intervention;
        /// <summary>True for the storyteller's intervention rather than the player's.</summary>
        public bool ByStoryteller;
    }

    public sealed class TimelineSection
    {
        public int FromYear, ToYear;
        /// <summary>Counts of everything that happened in scope in these years ("4 famines (2,100 dead), 12 raids").</summary>
        public string Summary;
        public int EventCount;
        /// <summary>The notable events, oldest first.</summary>
        public readonly List<TimelineEntry> Entries = new List<TimelineEntry>();
    }

    /// <summary>
    /// A world or settlement timeline grouped by decade or century. Each event gets a significance score (deaths
    /// relative to a settlement's size, foundings, conversions, schisms, movements, leaders); the timeline keeps the
    /// highest-scoring ones, at least one per section, with diminishing returns for more of the same kind in a section,
    /// so a 300-year world fits on a page. Read-only over the world.
    /// </summary>
    public static class Timeline
    {
        /// <summary>How notable an event is, roughly 0 (routine) to 6 (world-changing).</summary>
        public static double Significance(StoryIndex x, WorldEvent e)
        {
            var w = x.World;
            double refPop = Math.Max(1000, w.Params.PopulationPerSettlement);
            double dead = 10.0 * e.Deaths / refPop;
            var ch = e.CharacterId >= 0 ? Names.Find(w, e.CharacterId) : null;
            double fame = ch != null ? 0.5 * ch.PeakStanding + (ch.FoundedIdea >= 0 ? 0.5 : 0) : 0;
            var idea = x.IdeaOf(e);
            double success = idea != null ? 2 * Math.Min(1.0, idea.PeakSettlements / 10.0) + (idea.IsBelief ? 0.5 : 0) : 0;
            switch (e.Type)
            {
                case WorldEventType.Famine: return 0.5 + 2 * e.Severity + dead;
                case WorldEventType.Plague:
                {
                    var cause = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                    return (cause != null && cause.Type == WorldEventType.Pandemic ? 0.1 : 0.3) + dead;
                }
                case WorldEventType.Pandemic: return 4 + 2 * e.Severity;
                case WorldEventType.Raid: return RealmText.RaidScore(w, e) + dead; // 6.41
                case WorldEventType.RealmSplit: return 3.5;
                case WorldEventType.Riot: return 1.2 + fame + (ch != null && ch.RiotsLed > 1 ? 0.3 : 0);
                case WorldEventType.Promotion: return ch != null && ch.HeirOf >= 0 ? 0.8 : 0.2;
                case WorldEventType.Suppression: return (e.Detail == "executed" ? 1.5 : 0.7) + 0.5 * fame;
                case WorldEventType.Death:
                    if (e.Detail != null && e.Detail.StartsWith("executed", StringComparison.Ordinal)) return 0; // the suppression covers it
                    if (e.Detail != null && e.Detail.StartsWith("assassinated", StringComparison.Ordinal)) return 0; // the assassination covers it
                    return 0.3 + 2 * fame;
                case WorldEventType.Return: return 0.2 + fame;
                case WorldEventType.Faction:
                {
                    var g = x.GroupOf(e);
                    bool branch = g != null ? g.ParentGroup >= 0 : e.Detail != null && e.Detail.StartsWith("branch", StringComparison.Ordinal);
                    return branch ? 0.8 : 1.8 + (g != null ? 0.5 * Math.Log10(Math.Max(1, g.PeakSize)) : 0) + fame;
                }
                case WorldEventType.FactionEnd: return 0.6;
                case WorldEventType.Split: return 0.5;
                case WorldEventType.Merge: return 0.1;
                case WorldEventType.Migration: return 0.4 + 5 * e.Severity;
                case WorldEventType.Founding: return 2.5;
                case WorldEventType.Abandonment: return 3;
                case WorldEventType.IdeaFounded: return 1.5 + success;
                case WorldEventType.Schism: return (e.CharacterId >= 0 ? 2 : 0.8) + success;
                case WorldEventType.Syncretism: return 1.5 + success;
                case WorldEventType.Conversion: return 1.5 + 0.5 * success;
                case WorldEventType.IdeaExtinct: return 2;
                case WorldEventType.TempleFounded: return e.Detail != null && e.Detail.Contains("becomes a religion") ? 2.5 : 0.6;
                case WorldEventType.TempleClosed: return 1.0;
                case WorldEventType.TechInvented:
                {
                    int t = Array.FindIndex(Techs.All, d => d.Name == e.Detail);
                    return t >= 0 && x.World.TechFirst[t] == e.Id ? 2.2 + 0.3 * Techs.All[t].Tier : 0.5;
                }
                case WorldEventType.TechLost: return 0.8;
                case WorldEventType.PolityFounded: return 2.0;
                case WorldEventType.Coup: return 2.2;
                case WorldEventType.Secession: return 1.6;
                case WorldEventType.PolityEnded: return 1.5;
                case WorldEventType.PolityJoined: return 0.7;
                case WorldEventType.Succession: return e.Detail != null && e.Detail.StartsWith("disputed", StringComparison.Ordinal) ? 1.2 : 0.6;
                case WorldEventType.Law: return 0.6;
                case WorldEventType.WarDeclared: return 1.8;
                case WorldEventType.Conquest: return 2.0;
                case WorldEventType.Peace: return e.Detail == "white peace" || e.Detail == "no front" ? 0.6 : 1.2;
                case WorldEventType.Battle: return 0.3 + Math.Min(1.0, e.Deaths / 500.0);
                case WorldEventType.General: return 0.3;
                case WorldEventType.MarketTown: return 1.8;
                case WorldEventType.MarketLost: return 0.8;
                case WorldEventType.Merchant: return e.Detail == "heir to a merchant house" ? 0.8 : 0.6;
                case WorldEventType.Route: return 1.0;
                case WorldEventType.RouteLost: return 0.6;
                case WorldEventType.Caravan: return 0.7;
                case WorldEventType.Banditry: return 0.4;
                case WorldEventType.TradePact: return e.Detail == null || e.Detail == "urged by a merchant" ? 1.6 : 0.7;
                case WorldEventType.Embargo: return e.Detail == null ? 1.6 : 0.5;
                case WorldEventType.Shortage: return 0.2 + 0.3 * e.Severity;
                case WorldEventType.Rivalry: return 1.2;
                case WorldEventType.Prophet: return 1.4;
                case WorldEventType.HighPriest: return 0.2;
                case WorldEventType.Governor: case WorldEventType.GovernorOut: return 0.2;
                case WorldEventType.Landowner: return 0.3;
                case WorldEventType.Scholar: return 0.4;
                case WorldEventType.Decision: return DecisionScore(x, e);
                case WorldEventType.Intervention: return InterventionScore(x, e, dead, fame);
                case WorldEventType.Ambition:
                    switch (e.Detail)
                    {
                        case "achieved":
                        {
                            bool rules = e.Reason == "power" || (ch != null && ch.Role == CharacterRole.Ruler);
                            return (rules ? 2.0 : 1.0) + fame;
                        }
                        case "failed": return 0.5 + 0.5 * fame;
                        case "gave up": return 0.2;
                        default: return 0.3 + 0.5 * fame;
                    }
                case WorldEventType.Bond:
                    switch (e.Detail)
                    {
                        case "betrayed": return 1.0;
                        case "feud inherited": return 0.6;
                        case "married": return 0.5;
                        case "widowed": return 0.1;
                        case "reconciled": return 0.5;
                        default: return 0.25;
                    }
                case WorldEventType.Assassination:
                {
                    var victim = e.OtherCharacter >= 0 ? Names.Find(w, e.OtherCharacter) : null;
                    double vf = victim != null ? 0.5 * victim.PeakStanding + (victim.Role == CharacterRole.Ruler ? 0.6 : 0) : 0;
                    return e.Detail == "killed" ? 2.2 + vf : e.Detail == "failed and was executed" ? 1.3 + 0.5 * vf : 0.9 + 0.5 * vf;
                }
                case WorldEventType.Birth: return 0.25;
                default: return 1 + dead;
            }
        }

        /// <summary>Interventions (M13) score like the natural events they resemble: a drought or a harsh winter like a
        /// bad famine year, a flood like a raid, a plague like a plague, a new deposit or pass like a new route, a
        /// vision like an ambition taken up, a raised person like a promotion.</summary>
        private static double InterventionScore(StoryIndex x, WorldEvent e, double dead, double fame)
        {
            if (!EventText.TryLever(e, out var k)) return 0.5 + dead;
            double s = Math.Max(0, Math.Min(1, e.Severity));
            switch (k)
            {
                case LeverKind.Drought: return 0.5 + 2 * s + dead;
                case LeverKind.HarshWinter: return 0.5 + 1.5 * s + dead;
                case LeverKind.Bounty: return 0.3 + 0.5 * s;
                case LeverKind.Flood: return 0.3 + s + dead;
                case LeverKind.Plague: return 0.3 + dead;
                case LeverKind.EasePlague: return 0.3;
                case LeverKind.RevealDeposit: return 1.0;
                case LeverKind.ExhaustDeposit: return 0.8;
                case LeverKind.EnrichSoil: case LeverKind.ExhaustSoil: return 0.4 + 0.3 * s;
                case LeverKind.OpenPass: return 1.2;
                case LeverKind.ClosePass: return 0.8;
                case LeverKind.Vision: return 0.3 + 0.5 * fame;
                case LeverKind.Whisper: return 0.3;
                case LeverKind.Inspire: return 0.5 + 0.5 * fame;
                default: return 0.2 + 0.5 * fame;
            }
        }

        /// <summary>Decisions are many and mostly routine; the dramatic ones score high: a plot that became a coup, a
        /// defection, a war urged that came, settlers who founded a town, a new teaching.</summary>
        private static double DecisionScore(StoryIndex x, WorldEvent e)
        {
            if (!Arcs.TryAction(e, out var k)) return 0.2;
            switch (k)
            {
                case ActionKind.PlotCoup:
                    foreach (var o in x.Effects(e.Id)) if (o.Type == WorldEventType.Coup) return 2.0;
                    return 0.4;
                case ActionKind.Defect: return 1.5;
                case ActionKind.UrgeWar:
                    foreach (var o in x.Effects(e.Id)) if (o.Type == WorldEventType.WarDeclared) return 1.0;
                    return 0.3;
                case ActionKind.LeadSettlers: return e.OtherParty > 0 ? 0.8 : 0.3;
                case ActionKind.FoundFaith: return 0.5;
                case ActionKind.LeadRaid: return 0.3 + Math.Min(1.0, e.Deaths / 500.0);
                case ActionKind.Assassinate: return 0.2; // the assassination itself carries the story
                default: return 0.2;
            }
        }

        /// <summary>Whether an event belongs to a settlement's story: it happened there, or people came from or went
        /// there (migration, founding, abandonment).</summary>
        public static bool InScope(WorldEvent e, int settlement)
        {
            if (settlement <= 0) return true;
            if (e.Settlement == settlement) return true;
            return e.OtherParty == settlement && (e.Type == WorldEventType.Migration || e.Type == WorldEventType.Founding || e.Type == WorldEventType.Abandonment);
        }

        public static List<TimelineSection> Build(World w, TimelineOptions o) { return Build(new StoryIndex(w), o); }

        public static List<TimelineSection> Build(StoryIndex x, TimelineOptions o)
        {
            var w = x.World;
            int from = o.FromYear, to = Math.Min(o.ToYear, w.Year - 1);
            var sections = new List<TimelineSection>();
            if (to < from) return sections;
            int span = to - from + 1;
            int width = o.BucketYears > 0 ? o.BucketYears : span <= 150 ? 10 : 100;
            for (int y = from; y <= to; y += width) sections.Add(new TimelineSection { FromYear = y, ToYear = Math.Min(to, y + width - 1) });

            // Candidates by section and type; counts for the summaries. Candidates of a section and type share their
            // diminishing factor, so a pick changes the standing of its own kind only: each kind keeps its best, and is
            // looked through again only after a pick from it (6.39: an old world has tens of thousands of candidates, and
            // looking through all of them for each pick stalled a frame).
            var cand = new List<(WorldEvent e, double score, int sec)>();
            var kinds = new List<Kind>();
            var kindAt = new Kind[sections.Count * TypeCount]; // by section and type; null where nothing happened
            var levers = new Dictionary<(int, LeverKind), int>();
            var hands = new Dictionary<(int, bool), int>();
            foreach (var e in w.Chronicle)
            {
                int year = World.YearOf(e.Season);
                if (year < from || year > to || !InScope(e, o.Settlement)) continue;
                if (o.Settlement > 0 && e.Type == WorldEventType.Pandemic) continue;
                int sec = (year - from) / width;
                sections[sec].EventCount++;
                var kind = kindAt[sec * TypeCount + (int)e.Type];
                if (kind == null) kinds.Add(kind = kindAt[sec * TypeCount + (int)e.Type] = new Kind { Sec = sec });
                kind.Count++; kind.Dead += e.Deaths;
                if (e.Type == WorldEventType.Intervention)
                {
                    if (EventText.TryLever(e, out var lk)) { levers.TryGetValue((sec, lk), out int ln); levers[(sec, lk)] = ln + 1; }
                    var hk = (sec, EventText.ByStoryteller(e)); hands.TryGetValue(hk, out int hn); hands[hk] = hn + 1;
                }
                double s = Significance(x, e);
                if (s > 0) { kind.Items.Add(cand.Count); cand.Add((e, s, sec)); }
            }

            // Pick: the best event of every section first, then greedily the best remaining with diminishing returns
            // for repeats of a type within a section and a per-section cap, until the budget is spent.
            int budget = Math.Max(1, o.MaxEntries);
            int cap = Math.Max(3, (int)Math.Ceiling(2.0 * budget / sections.Count));
            var taken = new bool[cand.Count];
            var perSection = new int[sections.Count];
            var first = new Kind[sections.Count];
            foreach (var kind in kinds)
            {
                FindBest(kind);
                if (kind.Best >= 0 && (first[kind.Sec] == null || Before(kind, first[kind.Sec]))) first[kind.Sec] = kind;
            }
            int picked = 0;
            for (int sec = 0; sec < sections.Count && picked < budget; sec++) if (first[sec] != null) Take(first[sec]);
            while (picked < budget)
            {
                Kind best = null;
                foreach (var kind in kinds)
                    if (kind.Best >= 0 && perSection[kind.Sec] < cap && (best == null || Before(kind, best))) best = kind;
                if (best == null) break;
                Take(best);
            }

            for (int i = 0; i < cand.Count; i++)
            {
                if (!taken[i]) continue;
                var c = cand[i];
                sections[c.sec].Entries.Add(new TimelineEntry
                {
                    Event = c.e, Score = c.score, Text = EventText.Sentence(x, c.e, o.Settlement > 0 ? o.Settlement : -1, o.PlayerView),
                    Intervention = c.e.Type == WorldEventType.Intervention, ByStoryteller = c.e.Type == WorldEventType.Intervention && EventText.ByStoryteller(c.e),
                });
            }
            for (int sec = 0; sec < sections.Count; sec++)
            {
                sections[sec].Entries.Sort((a, b) => a.Event.Season != b.Event.Season ? a.Event.Season.CompareTo(b.Event.Season) : a.Event.Id.CompareTo(b.Event.Id));
                sections[sec].Summary = Summary(kindAt, levers, hands, sec, o.PlayerView);
            }
            return sections;

            void Take(Kind kind)
            {
                taken[kind.Best] = true; picked++;
                perSection[kind.Sec]++;
                kind.Taken++;
                FindBest(kind);
            }

            // The kind's best candidate left: the highest score after the diminishing, the earliest event among equals.
            void FindBest(Kind kind)
            {
                double factor = Math.Pow(0.6, kind.Taken);
                kind.Best = -1;
                Looked += kind.Items.Count;
                foreach (int i in kind.Items)
                {
                    if (taken[i]) continue;
                    double s = cand[i].score * factor;
                    if (kind.Best < 0 || s > kind.Score || (s == kind.Score && cand[i].e.Id < kind.Id)) { kind.Best = i; kind.Score = s; kind.Id = cand[i].e.Id; }
                }
            }
        }

        private static readonly int TypeCount = Enum.GetValues(typeof(WorldEventType)).Length; // 0, 1, 2, ...

        /// <summary>The events of one section and type: how many, their deaths, those that may be picked, and the best of
        /// those not picked yet (-1: none).</summary>
        private sealed class Kind
        {
            public int Sec, Count, Taken, Best;
            public long Dead;
            public ulong Id;
            public double Score;
            public readonly List<int> Items = new List<int>();
        }

        private static bool Before(Kind a, Kind b) { return a.Score > b.Score || (a.Score == b.Score && a.Id < b.Id); }

        /// <summary>How many candidates Build has looked at on this thread while picking (tests bound it: a time limit
        /// would fail on a busy machine).</summary>
        [ThreadStatic] public static long Looked;

        private static readonly (WorldEventType type, string one, string many, bool dead)[] SummaryKinds =
        {
            (WorldEventType.Famine, "famine", "famines", true),
            (WorldEventType.Plague, "plague", "plagues", true),
            (WorldEventType.Raid, "raid", "raids", true),
            (WorldEventType.Riot, "riot", "riots", false),
            (WorldEventType.Faction, "movement or branch", "movements and branches", false),
            (WorldEventType.Migration, "large migration", "large migrations", false),
            (WorldEventType.Founding, "new settlement", "new settlements", false),
            (WorldEventType.Abandonment, "abandonment", "abandonments", false),
            (WorldEventType.IdeaFounded, "new idea", "new ideas", false),
            (WorldEventType.Schism, "schism", "schisms", false),
            (WorldEventType.Conversion, "conversion", "conversions", false),
            (WorldEventType.TempleFounded, "new temple", "new temples", false),
            (WorldEventType.Prophet, "prophet", "prophets", false),
            (WorldEventType.Rivalry, "rivalry", "rivalries", false),
            (WorldEventType.TechInvented, "invention", "inventions", false),
            (WorldEventType.TechLost, "lost technique", "lost techniques", false),
            (WorldEventType.PolityFounded, "new polity", "new polities", false),
            (WorldEventType.RealmSplit, "realm broken apart", "realms broken apart", false),
            (WorldEventType.Secession, "secession", "secessions", false),
            (WorldEventType.Coup, "coup", "coups", false),
            (WorldEventType.WarDeclared, "war", "wars", false),
            (WorldEventType.Battle, "battle", "battles", true),
            (WorldEventType.Conquest, "conquest", "conquests", false),
            (WorldEventType.MarketTown, "new market town", "new market towns", false),
            (WorldEventType.Route, "new trade route", "new trade routes", false),
            (WorldEventType.TradePact, "trade pact event", "trade pact events", false),
            (WorldEventType.Embargo, "embargo event", "embargo events", false),
            (WorldEventType.Shortage, "shortage", "shortages", false),
            (WorldEventType.Ambition, "ambition taken up or ended", "ambitions taken up or ended", false),
            (WorldEventType.Decision, "notable's decision", "notables' decisions", false),
            (WorldEventType.Bond, "tie made or broken", "ties made or broken", false),
            (WorldEventType.Birth, "birth in a ruling house", "births in ruling houses", false),
            (WorldEventType.Assassination, "assassination or attempt", "assassinations and attempts", true),
        };

        /// <summary>Interventions (M13) in a summary, by the natural events they look like.</summary>
        private static readonly (LeverKind kind, string one, string many)[] LeverKinds =
        {
            (LeverKind.Drought, "drought", "droughts"),
            (LeverKind.Bounty, "spell of kind weather", "spells of kind weather"),
            (LeverKind.HarshWinter, "hard winter", "hard winters"),
            (LeverKind.Flood, "flood", "floods"),
            (LeverKind.Plague, "outbreak of sickness", "outbreaks of sickness"),
            (LeverKind.EasePlague, "milder sickness", "milder sicknesses"),
            (LeverKind.RevealDeposit, "new vein found", "new veins found"),
            (LeverKind.ExhaustDeposit, "mine worked out", "mines worked out"),
            (LeverKind.EnrichSoil, "renewal of fields", "renewals of fields"),
            (LeverKind.ExhaustSoil, "tiring of fields", "tirings of fields"),
            (LeverKind.OpenPass, "new way opened", "new ways opened"),
            (LeverKind.ClosePass, "landslide", "landslides"),
            (LeverKind.Vision, "dream", "dreams"),
            (LeverKind.Whisper, "new resentment", "new resentments"),
            (LeverKind.Inspire, "inspiration", "inspirations"),
            (LeverKind.Raise, "rise from obscurity", "rises from obscurity"),
        };

        private static string Summary(Kind[] kindAt, Dictionary<(int, LeverKind), int> levers,
            Dictionary<(int, bool), int> hands, int sec, bool playerView)
        {
            var parts = new List<string>();
            foreach (var k in SummaryKinds)
            {
                var c = kindAt[sec * TypeCount + (int)k.type];
                if (c == null) continue;
                parts.Add(Text.Num(c.Count) + " " + (c.Count == 1 ? k.one : k.many) + (k.dead && c.Dead > 0 ? " (" + Text.Num(c.Dead) + " dead)" : ""));
            }
            if (playerView)
            {
                if (hands.TryGetValue((sec, false), out int mine) && mine > 0) parts.Add(Text.Num(mine) + (mine == 1 ? " intervention of yours" : " interventions of yours"));
                if (hands.TryGetValue((sec, true), out int st) && st > 0) parts.Add(Text.Num(st) + (st == 1 ? " intervention by the storyteller" : " interventions by the storyteller"));
            }
            else
                foreach (var k in LeverKinds)
                    if (levers.TryGetValue((sec, k.kind), out int n) && n > 0) parts.Add(Text.Num(n) + " " + (n == 1 ? k.one : k.many));
            return parts.Count == 0 ? "a quiet time" : string.Join(", ", parts);
        }

        /// <summary>The timeline as text: a header, then each section's summary and notable events with their ids.</summary>
        public static string Render(World w, TimelineOptions o) { return Render(new StoryIndex(w), o); }

        public static string Render(StoryIndex x, TimelineOptions o)
        {
            var w = x.World;
            var sections = Build(x, o);
            var sb = new StringBuilder();
            int entries = 0, events = 0;
            foreach (var s in sections) { entries += s.Entries.Count; events += s.EventCount; }
            if (sections.Count == 0) return "Nothing to tell: no full year in that range.\n";
            int from = sections[0].FromYear, to = sections[sections.Count - 1].ToYear;
            if (o.Settlement > 0)
            {
                sb.AppendLine("A history of " + Names.Settlement(w, o.Settlement) + ", years " + from + "-" + to);
                sb.AppendLine(SettlementNote(x, o.Settlement));
            }
            else sb.AppendLine("A history of the world, years " + from + "-" + to);
            sb.AppendLine("The " + Text.Plural(entries, "notable event") + " of " + Text.Num(events) + " recorded. Ask why with: civsim why <#>.");
            foreach (var s in sections)
            {
                sb.AppendLine();
                sb.AppendLine((s.FromYear == s.ToYear ? "Year " + s.FromYear : "Years " + s.FromYear + "-" + s.ToYear) + ": " + s.Summary + ".");
                foreach (var e in s.Entries)
                    sb.AppendLine("  " + World.YearOf(e.Event.Season).ToString().PadLeft(4) + "  " + e.Text + "  #" + e.Event.Id
                        + (o.PlayerView && e.Intervention ? (e.ByStoryteller ? "  (the storyteller's hand)" : "  (your hand)") : ""));
            }
            return sb.ToString();
        }

        /// <summary>One line about a settlement now: origin, fate, size and faith.</summary>
        public static string SettlementNote(StoryIndex x, int id)
        {
            var w = x.World;
            if (id < 1 || id > w.Settlements.Count) return "No such settlement.";
            var s = w.Settlements[id - 1];
            var parts = new List<string>();
            parts.Add(s.FoundedSeason > 0 || (s.FoundedSeason > int.MinValue && s.FoundedFrom > 0)
                ? "founded in " + Names.Year(s.FoundedSeason) + (s.FoundedFrom > 0 ? " by settlers from " + Names.Settlement(w, s.FoundedFrom) : "")
                : "one of the first settlements");
            if (s.Abandoned) parts.Add("abandoned in " + Names.Year(s.AbandonedSeason));
            else
            {
                parts.Add(Text.Num(s.Population) + " people in " + Names.Year(w.Season));
                var faith = s.MajorityBelief > 0 ? x.Idea(s.MajorityBelief) : null;
                if (faith != null) parts.Add("most hold " + faith.Name);
            }
            if (EventText.HarshClimate(w, id)) parts.Add("its climate is harsh");
            return Text.Cap(Names.Settlement(w, id)) + ": " + string.Join("; ", parts) + ".";
        }
    }
}
