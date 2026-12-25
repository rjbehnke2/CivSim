using System;
using System.Collections.Generic;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// A readable life story for any character, built from structured data: birth and trade, temperament, the
    /// formative events that marked them young, their rise and the riot that caused it, prison, riots led, movements,
    /// ideas founded and held, house and heirs, and fate. Falls back to Character.Biography lines for anything the
    /// chronicle does not hold (a character created outside the seasonal loop). Read-only over the world.
    /// </summary>
    public static class Biography
    {
        public static string Of(World w, int characterId) { return Of(new StoryIndex(w), characterId); }

        public static string Of(StoryIndex x, int characterId)
        {
            var w = x.World;
            var c = Names.Find(w, characterId);
            if (c == null) return "There is no character #" + characterId + " (the world has " + Text.Num(w.Characters.Count) + ").\n";
            string name = Names.Character(w, c.Id), given = Names.Given(w, c.Id);
            int home = c.CohortOrigin.Settlement;
            var sb = new StringBuilder();
            var events = x.OfCharacter(c.Id);

            // ---- header ----
            int born = World.YearOf(c.BirthSeason);
            string span = c.Alive ? "born year " + born : "year " + born + " - " + World.YearOf(c.EndSeason);
            sb.AppendLine(name + "  (#" + c.Id + ", " + span + ")");
            var intro = new List<string>();
            string trade = Trade(c.CohortOrigin.Occupation);
            var asChild = Families.Of(w, c);
            if (asChild != null) intro.Add("Born in " + Names.Year(c.BirthSeason) + " in " + Names.Settlement(w, home) + ", the child of " + Family.Parents(w, asChild, home) + ".");
            else intro.Add("Born in " + Names.Year(c.BirthSeason) + (trade != null ? ", " + trade + " of " : " in ") + Names.Settlement(w, home) + ".");
            string temper = Temperament(w, c);
            if (temper != null) intro.Add(temper);
            if (c.HeirOf >= 0 && c.HouseId >= 0)
            {
                string h = "Of " + Names.House(w, c.HouseId);
                var prev = c.HeirOf != c.Id ? Names.Find(w, c.HeirOf) : null;
                if (prev != null)
                {
                    string deeds = Explain.Deeds(x, prev);
                    h += ", heir to " + (Family.IsParent(w, prev, c) ? "their parent " : "") + Names.Character(w, prev.Id) + (deeds != null ? ", who " + deeds : "");
                }
                intro.Add(h + ".");
            }
            else if (IsHouseFounder(w, c)) intro.Add("Founder of " + Names.House(w, c.Id) + ".");
            sb.AppendLine(string.Join(" ", intro));

            // ---- early life ----
            var early = new List<string>();
            foreach (var f in c.Backstory)
            {
                if (!f.InBiography) continue;
                var ev = x.Event(f.EventId);
                string what;
                string phrase = f.EventType >= 0 && f.EventType < w.Defs.Events.Length ? w.Defs.Events[f.EventType].Phrase : "lived through hard times";
                if (ev != null)
                {
                    string verb = ev.Type == WorldEventType.Raid ? "survived " : ev.Type == WorldEventType.Famine || ev.Type == WorldEventType.Plague ? "lived through " : null;
                    what = verb != null ? verb + EventText.Noun(x, ev, home) : phrase + " (" + EventText.Noun(x, ev, home) + ")";
                }
                else what = phrase;
                early.Add("At " + f.AgeYears + ", " + what + ".");
            }
            if (early.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Early life");
                foreach (var l in early) sb.AppendLine("  " + l);
            }

            // ---- life, from the chronicle ----
            var life = new List<(int season, ulong id, string text)>();
            var acts = new List<(int season, ulong id, string text, double score)>();
            WorldEvent promo = null, death = null, ret = null;
            foreach (var e in events) if (e.Type == WorldEventType.Promotion || e.Type == WorldEventType.HighPriest || e.Type == WorldEventType.Prophet || e.Type == WorldEventType.Succession || e.Type == WorldEventType.General || e.Type == WorldEventType.Merchant || e.Type == WorldEventType.Governor || e.Type == WorldEventType.Landowner || e.Type == WorldEventType.Scholar) { promo = e; break; }
            int riots = 0;
            foreach (var e in events)
            {
                int age = (e.Season - c.BirthSeason) / 4;
                string at = "In " + Names.Year(e.Season) + ", aged " + age + ", ";
                switch (e.Type)
                {
                    case WorldEventType.Promotion:
                    {
                        if (e != promo) break;
                        var riot = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        if (riot != null && riot.Type == WorldEventType.Intervention)
                        {
                            // Raised to notice (M13): told as a rise from obscurity, never as the player's doing.
                            life.Add((e.Season, e.Id, at + given + " rose from obscurity to lead the discontented of " + Names.Settlement(w, e.Settlement) + "."));
                            break;
                        }
                        string why = riot != null ? Drivers(x, riot, home) : null;
                        string text = at + given + " rose to lead a riot in " + Names.Settlement(w, e.Settlement) + (why != null ? ", driven by " + why : "") + ".";
                        int took = Text.IntAfter(e.Detail, "movement of character ");
                        if (took > 0) text += " " + given + " took up the leaderless movement of " + Names.Character(w, took) + ".";
                        life.Add((e.Season, riot != null ? riot.Id : e.Id, text));
                        break;
                    }
                    case WorldEventType.HighPriest:
                    {
                        // Detail: "high priest of <faith>"; the cause is the temple's founding.
                        string faith = e.Detail != null && e.Detail.StartsWith("high priest of ") ? e.Detail.Substring("high priest of ".Length) : "the faith";
                        var temple = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        bool founding = temple != null && temple.Season == e.Season;
                        var hunger = e.Causes.Count > 1 ? x.Event(e.Causes[1]) : null; // an ordinary priest made known by it
                        life.Add((e.Season, e.Id, at + given + " became high priest of " + faith + " in " + Names.Settlement(w, e.Settlement)
                            + (founding ? ", at the founding of its temple" : temple != null ? ", at its temple founded in " + Names.Year(temple.Season) : "")
                            + (hunger != null ? ", known for feeding the hungry in the famine of " + Names.Year(hunger.Season) : "") + "."));
                        break;
                    }
                    case WorldEventType.Succession:
                    case WorldEventType.Coup:
                    case WorldEventType.Secession:
                    case WorldEventType.Law:
                    case WorldEventType.PolityFounded:
                    case WorldEventType.RealmSplit:
                    case WorldEventType.General:
                    case WorldEventType.Battle:
                    case WorldEventType.Conquest:
                    case WorldEventType.WarDeclared:
                    case WorldEventType.Merchant:
                    case WorldEventType.TradePact:
                    case WorldEventType.Embargo:
                    case WorldEventType.Governor:
                    case WorldEventType.GovernorOut:
                    case WorldEventType.Landowner:
                    case WorldEventType.Scholar:
                    case WorldEventType.TechInvented:
                        // Rulers (M9): taking power, seizing it, leading a secession, laws.
                        if (e.Type == WorldEventType.Law && e.Detail == null) break;
                        life.Add((e.Season, e.Id, at + EventText.Sentence(x, e, home).TrimEnd('.') + "."));
                        break;
                    case WorldEventType.Prophet:
                    {
                        var crisis = e.Causes.Count > 0 ? x.Event(e.Causes[0]) : null;
                        string wake = crisis == null ? "" : crisis.Type == WorldEventType.Famine || crisis.Type == WorldEventType.Plague
                            ? ", in the wake of the " + (crisis.Type == WorldEventType.Famine ? "famine" : "plague") + " of " + Names.Year(crisis.Season)
                            : crisis.Type == WorldEventType.Intervention ? (EventText.TryLever(crisis, out var lk) && lk == Player.LeverKind.Raise ? ", seemingly from nowhere" : ", in the wake of " + EventText.Short(x, crisis, home))
                            : "";
                        life.Add((e.Season, e.Id, at + given + " rose as a prophet in " + Names.Settlement(w, e.Settlement) + wake + "."));
                        break;
                    }
                    case WorldEventType.Riot:
                        riots++;
                        if (promo == null || !promo.Causes.Contains(e.Id))
                        {
                            string why = Drivers(x, e, home);
                            life.Add((e.Season, e.Id, at + "led another riot in " + Names.Settlement(w, e.Settlement) + (why != null ? ", over " + why : "") + "."));
                        }
                        break;
                    case WorldEventType.Suppression:
                        if (e.Detail == "executed") break; // told as the fate
                        {
                            int years = Text.FirstInt(e.Detail);
                            int release = e.Season + 4 * Math.Max(0, years);
                            bool released = years > 0 && (c.Alive ? w.Season > release : c.EndSeason >= release);
                            string after = years <= 0 ? "" : released ? "; released in " + Names.Year(release) : c.Alive ? "; still held in " + Names.Year(w.Season) : "; never released";
                            life.Add((e.Season, e.Id, at + "imprisoned" + (years > 0 ? " for " + years + " years" : "") + after + "."));
                        }
                        break;
                    case WorldEventType.Faction:
                    {
                        var g = x.GroupOf(e);
                        int n = Text.FirstInt(e.Detail);
                        bool branch = g != null && g.ParentGroup >= 0;
                        if (branch) life.Add((e.Season, e.Id, at + "saw the movement spread to " + Names.Settlement(w, e.Settlement) + (n > 0 ? " (" + Text.Num(n) + " followers)" : "") + "."));
                        else
                        {
                            string fate = g == null ? "" : g.Dissolved
                                ? "; it lasted " + Text.Plural((g.DissolvedSeason - g.FormedSeason) / 4, "year") + " and grew to " + Text.Num(g.PeakSize)
                                : "; it still stands, at its peak " + Text.Num(g.PeakSize) + " strong";
                            life.Add((e.Season, e.Id, at + "founded a movement of " + (n > 0 ? Text.Num(n) + " " : "") + "followers in " + Names.Settlement(w, e.Settlement) + fate + "."));
                        }
                        break;
                    }
                    case WorldEventType.FactionEnd:
                        if (c.Alive || e.Season < c.EndSeason) life.Add((e.Season, e.Id, at + "saw " + (x.GroupOf(e) is CohortGroup eg && eg.ParentGroup >= 0 ? "the branch in " + Names.Settlement(w, e.Settlement) : "the movement") + " dissolve."));
                        break;
                    case WorldEventType.IdeaFounded:
                    case WorldEventType.Schism:
                    {
                        var idea = x.IdeaOf(e);
                        if (idea == null) break;
                        string text = at + given + " " + (e.Type == WorldEventType.Schism && idea.Parents.Count > 0 && x.Idea(idea.Parents[0]) is Idea par ? "broke from " + par.Name + " and founded " : "founded ") + idea.Name
                            + (idea.IsBelief ? ", a new belief" : "") + ". " + IdeaFate(w, idea);
                        life.Add((e.Season, e.Id, text));
                        break;
                    }
                    case WorldEventType.Intervention:
                    {
                        // Nudges (M13): a vision, a whisper, an inspiration, a rise, told as what happened to them. A
                        // vision that started an ambition is told with the goal; a rise with the rise itself.
                        if (!EventText.TryLever(e, out var lk)) break;
                        bool covered = false;
                        foreach (var o in x.Effects(e.Id))
                            if (o.CharacterId == c.Id && ((lk == Player.LeverKind.Vision && o.Type == WorldEventType.Ambition) || (lk == Player.LeverKind.Raise && EventText.IsRising(o.Type)))) covered = true;
                        if (covered) break;
                        life.Add((e.Season, e.Id, at + EventText.Sentence(x, e, home).TrimEnd('.') + "."));
                        break;
                    }
                    case WorldEventType.Death: death = e; break;
                    case WorldEventType.Return: ret = e; break;
                    case WorldEventType.Decision:
                    case WorldEventType.Bond:
                    case WorldEventType.Assassination:
                        // Character AI (M12): choices, ties and killings; the most significant are told.
                        acts.Add((e.Season, e.Id, at + EventText.Sentence(x, e, home).TrimEnd('.') + ".", Timeline.Significance(x, e)));
                        break;
                }
            }
            foreach (var e in x.AsOther(c.Id))
            {
                if (e.Type != WorldEventType.Bond && e.Type != WorldEventType.Assassination) continue;
                if (e.Type == WorldEventType.Assassination && e.Detail == "killed") continue; // told as the fate
                int age = (e.Season - c.BirthSeason) / 4;
                acts.Add((e.Season, e.Id, "In " + Names.Year(e.Season) + ", aged " + age + ", " + EventText.Sentence(x, e, home).TrimEnd('.') + ".", Timeline.Significance(x, e)));
            }
            // A marriage or patronage told by its decision need not be told again by its bond.
            var told = new HashSet<ulong>();
            foreach (var d in acts) told.Add(d.id);
            acts.RemoveAll(d => x.Event(d.id) is WorldEvent be && be.Type == WorldEventType.Bond && be.Causes.Exists(k => told.Contains(k) && x.Event(k)?.Season == be.Season));
            var arcs = Arcs.Of(x, c);
            // Moves: a notable whose settlement changed went with an abandonment.
            if (c.Settlement != home && c.Settlement > 0)
                foreach (var e in w.Chronicle)
                    if (e.Type == WorldEventType.Abandonment && e.OtherParty == c.Settlement && e.Season >= c.RoseSeason && (c.Alive || e.Season <= c.EndSeason))
                    {
                        life.Add((e.Season, e.Id, "In " + Names.Year(e.Season) + ", moved to " + Names.Settlement(w, c.Settlement) + " when " + Names.Settlement(w, e.Settlement) + " was abandoned."));
                        break;
                    }
            life.Sort((a, b) => a.season != b.season ? a.season.CompareTo(b.season) : a.id.CompareTo(b.id));

            if (promo == null && life.Count == 0 && acts.Count == 0 && arcs.Count == 0)
            {
                // Not from the seasonal loop: tell the raw record.
                sb.AppendLine();
                sb.AppendLine("Record");
                foreach (var l in c.Biography) sb.AppendLine("  " + l);
                if (Ties(w, c) is string t0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Ties");
                    sb.AppendLine("  " + t0);
                }
                return sb.ToString();
            }
            string heldLine = null;
            if (c.Ideas.Count > 0)
            {
                var held = new List<string>();
                foreach (var id in c.Ideas) if (x.Idea(id) is Idea i) held.Add(i.Name);
                if (held.Count > 0) heldLine = (c.Alive ? "Holds " : "Held ") + Text.Join(held) + ".";
            }
            string ties = Ties(w, c);
            if (arcs.Count == 0)
            {
                // No ambition: the life as before, with the most significant choices and ties woven in.
                foreach (var d in Top(acts, MaxDeeds, x)) life.Add((d.season, d.id, d.text));
                life.Sort((a, b) => a.season != b.season ? a.season.CompareTo(b.season) : a.id.CompareTo(b.id));
                sb.AppendLine();
                sb.AppendLine("Life");
                foreach (var l in life) sb.AppendLine("  " + l.text + "  #" + l.id);
                if (heldLine != null) sb.AppendLine("  " + heldLine);
                if (ties != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("Ties");
                    sb.AppendLine("  " + ties);
                }
            }
            else
            {
                // An ambition: origin and rise, the goal, the struggle, the outcome (the verdict comes last).
                int start = arcs[0].Season;
                var rise = life.FindAll(l => l.season < start || (promo != null && l.id == (promo.Causes.Count > 0 ? promo.Causes[0] : promo.Id) && l.season <= start));
                if (rise.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Rise");
                    foreach (var l in rise) sb.AppendLine("  " + l.text + "  #" + l.id);
                }
                sb.AppendLine();
                sb.AppendLine("The goal");
                for (int i = 0; i < arcs.Count; i++)
                {
                    var a = arcs[i];
                    var cause = a.Cause != 0 ? x.Event(a.Cause) : null;
                    string goal = Arcs.Goal(x, c, a);
                    bool dreamt = cause != null && cause.Type == WorldEventType.Intervention && cause.CharacterId == c.Id && EventText.TryLever(cause, out var vk) && vk == Player.LeverKind.Vision;
                    string line = (i == 0 ? "In " : "Later, in ") + Names.Year(a.Season) + ", aged " + Math.Max(0, (a.Season - c.BirthSeason) / 4) + ", " + given + " set out " + goal
                        + (dreamt ? ", after dreaming of it" : cause == null || a.Kind == AmbitionKind.Revenge ? "" : cause.CharacterId == c.Id && IsRise(cause.Type) ? ", soon after rising in " + Names.Year(cause.Season) : ", after " + EventText.Noun(x, cause, home)) + ".";
                    ulong id = a.Start != null ? a.Start.Id : cause != null ? cause.Id : 0;
                    sb.AppendLine("  " + line + (id != 0 ? "  #" + id : ""));
                }
                sb.AppendLine();
                sb.AppendLine("The struggle");
                var struggle = new List<(int season, ulong id, string text, double score)>();
                foreach (var l in life)
                    if (!rise.Contains(l)) struggle.Add((l.season, l.id, l.text, x.Event(l.id) is WorldEvent le ? Timeline.Significance(x, le) : 0));
                struggle.AddRange(acts);
                var shown = Top(struggle, MaxStruggle, x);
                var goals = new List<string>();
                foreach (var a in arcs) goals.Add(" out of ambition " + Arcs.Goal(x, c, a));
                foreach (var l in shown)
                {
                    // The goal is told once above; the deeds done for it need not repeat it.
                    string t = l.text;
                    foreach (var g in goals) t = t.Replace(g, "");
                    sb.AppendLine("  " + t + "  #" + l.id);
                }
                if (struggle.Count > shown.Count) sb.AppendLine("  ... and " + Text.Plural(struggle.Count - shown.Count, "lesser deed") + ".");
                if (shown.Count == 0) sb.AppendLine("  The chronicle records no deeds in pursuit of it.");
                if (ties != null) sb.AppendLine("  " + ties);
                if (heldLine != null) sb.AppendLine("  " + heldLine);
                sb.AppendLine();
                sb.AppendLine("The outcome");
                foreach (var a in arcs) sb.AppendLine("  " + Outcome(x, c, a, arcs.Count > 1));
            }

            string family = Family.Children(w, c);
            if (family != null)
            {
                sb.AppendLine();
                sb.AppendLine("Family");
                sb.AppendLine("  " + family);
            }

            // ---- fate ----
            sb.AppendLine();
            sb.AppendLine("Fate");
            if (death != null)
            {
                int age = (death.Season - c.BirthSeason) / 4;
                string how = death.Detail ?? "died";
                int aged = how.IndexOf(" aged ", StringComparison.Ordinal);
                if (aged >= 0) how = how.Substring(0, aged);
                var cause = death.Causes.Count > 0 ? x.Event(death.Causes[0]) : null;
                string because = null;
                if (cause != null && cause.Type == WorldEventType.Suppression)
                {
                    var riot = cause.Causes.Count > 0 ? x.Event(cause.Causes[0]) : null;
                    because = riot != null ? " after the riot of " + Names.Year(riot.Season) : null;
                }
                else if (cause != null && cause.Type == WorldEventType.Assassination && cause.CharacterId == c.Id) because = ", after " + EventText.Short(x, cause, home);
                else if (cause != null) because = ", during " + EventText.Short(x, cause, home);
                bool passive = Text.Passive(how);
                sb.AppendLine("  In " + Names.Year(death.Season) + ", aged " + age + ", " + given + (passive ? " was " : " ") + how + (because ?? "") + ".  #" + death.Id);
            }
            else if (ret != null)
                sb.AppendLine("  In " + Names.Year(ret.Season) + ", aged " + (ret.Season - c.BirthSeason) / 4 + ", " + given + "'s following had faded, and " + given + " went back to ordinary life.  #" + ret.Id);
            else if (c.Status == CharacterStatus.Imprisoned)
                sb.AppendLine("  In prison in " + Names.Year(w.Season) + ", aged " + c.AgeAt(w.Season) + ".");
            else if (c.Status == CharacterStatus.Active)
                sb.AppendLine("  Still " + (c.Role == CharacterRole.Governor && w.Settlements[c.Settlement - 1].Governor == c.Id ? "governing " + Names.Settlement(w, c.Settlement)
                    : c.Role == CharacterRole.Landowner ? "holding the land" : c.Role == CharacterRole.Scholar ? "teaching" : "leading") + " in " + Names.Year(w.Season) + ", aged " + c.AgeAt(w.Season) + ", with " + Standing(c.Standing) + " following.");
            else sb.AppendLine("  " + Text.Cap(Explain.Fate(x, c) ?? "unknown") + ".");

            // ---- legacy ----
            var legacy = new List<string>();
            int led = Math.Max(riots, c.RiotsLed);
            legacy.Add((led == 0 && SimParams.LocalRole(c.Role) ? "At the peak" : "Led " + Text.Plural(led, "riot") + " and at the peak") + " commanded " + Standing(c.PeakStanding) + " following.");
            var heirs = new List<string>();
            foreach (var o in w.Characters)
                if (o.HeirOf == c.Id && o.Id != c.Id) heirs.Add(Names.Character(w, o.Id) + " (rose in " + Names.Year(o.RoseSeason) + ")");
            if (heirs.Count > 0) legacy.Add("Followed as heir by " + Text.Join(heirs) + ".");
            if (death != null) foreach (var o in x.Effects(death.Id)) if (o.Type == WorldEventType.RealmSplit) legacy.Add(EventText.Sentence(x, o, home)); // 6.41
            if (c.HeirOf >= 0 || IsHouseFounder(w, c))
            {
                int house = c.HouseId >= 0 ? c.HouseId : c.Id, members = 0;
                foreach (var o in w.Characters) if (o.Id == house || (o.HouseId == house && o.HeirOf >= 0)) members++;
                if (members > 1) legacy.Add(Text.Cap(Names.House(w, house)) + " has had " + members + " notable members.");
            }
            sb.AppendLine();
            sb.AppendLine("Legacy");
            foreach (var l in legacy) sb.AppendLine("  " + l);
            if (arcs.Count > 0)
            {
                // The verdict judges the ambition that defined the life: the last one achieved, else the last.
                var main = arcs[arcs.Count - 1];
                for (int i = arcs.Count - 1; i >= 0; i--) if (arcs[i].Outcome == 1) { main = arcs[i]; break; }
                sb.AppendLine();
                sb.AppendLine("Verdict");
                sb.AppendLine("  " + Arcs.Verdict(x, c, main));
            }
            return sb.ToString();
        }

        /// <summary>Most deeds told in a life without an ambition, and in an ambition's struggle.</summary>
        public const int MaxDeeds = 6, MaxStruggle = 7;

        private static bool IsRise(WorldEventType t)
        {
            return t == WorldEventType.Promotion || t == WorldEventType.Merchant || t == WorldEventType.General || t == WorldEventType.HighPriest
                || t == WorldEventType.Prophet || t == WorldEventType.Succession || t == WorldEventType.Governor || t == WorldEventType.Landowner || t == WorldEventType.Scholar;
        }

        /// <summary>The n most significant lines (ties to the earlier; each repeat of the same kind of deed counts
        /// 0.6 times the last, so one life is not told as ten alms), told oldest first.</summary>
        private static List<(int season, ulong id, string text, double score)> Top(List<(int season, ulong id, string text, double score)> lines, int n, StoryIndex x = null)
        {
            var pool = new List<(int season, ulong id, string text, double score)>(lines);
            var sorted = new List<(int season, ulong id, string text, double score)>();
            var repeats = new Dictionary<string, int>();
            while (sorted.Count < n && pool.Count > 0)
            {
                int best = -1; double bestScore = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    repeats.TryGetValue(Kind(x, pool[i].id), out int k);
                    double sc = pool[i].score * Math.Pow(0.6, k);
                    if (best < 0 || sc > bestScore || (sc == bestScore && (pool[i].season < pool[best].season || (pool[i].season == pool[best].season && pool[i].id < pool[best].id)))) { best = i; bestScore = sc; }
                }
                var key = Kind(x, pool[best].id);
                repeats.TryGetValue(key, out int r); repeats[key] = r + 1;
                sorted.Add(pool[best]); pool.RemoveAt(best);
            }
            sorted.Sort((a, b) => a.season != b.season ? a.season.CompareTo(b.season) : a.id.CompareTo(b.id));
            return sorted;
        }

        private static string Kind(StoryIndex x, ulong id)
        {
            var e = x != null ? x.Event(id) : null;
            return e == null ? "" : e.Type + "/" + e.Action;
        }

        /// <summary>How an ambition ended: "In year 130, aged 52, Asha achieved the ambition to rule ...".</summary>
        private static string Outcome(StoryIndex x, Character c, Arc a, bool several)
        {
            var w = x.World;
            string given = Names.Given(w, c.Id);
            if (a.End != null)
                return "In " + Names.Year(a.End.Season) + ", aged " + (a.End.Season - c.BirthSeason) / 4 + ", " + EventText.Sentence(x, a.End, c.CohortOrigin.Settlement) + "  #" + a.End.Id;
            string goal = Arcs.Goal(x, c, a);
            string what = several ? " the ambition " + goal : " it";
            switch (a.Outcome)
            {
                case 1: return Text.Cap(given) + " achieved" + what + ".";
                case -1: return Text.Cap(given) + " failed in" + (several ? " the ambition " + goal : " it") + ".";
                case -2: return Text.Cap(given) + " gave up" + what + ".";
            }
            if (!c.Alive)
                return given + " was still pursuing" + what + " at the end, in " + Names.Year(c.EndSeason) + ", aged " + Math.Max(0, (c.EndSeason - c.BirthSeason) / 4) + ".";
            string progress = c.Ambition == a.Kind ? (c.AmbitionProgress >= 0.75 ? ", close to it" : c.AmbitionProgress >= 0.4 ? ", well on the way" : c.AmbitionProgress > 0.1 ? ", with some way to go" : ", still far from it") : "";
            return "In " + Names.Year(w.Season) + ", " + given + " is still pursuing" + what + progress + ".";
        }

        /// <summary>Spouse, patron, clients, friends and rivals by name ("Married to Kara of Velmor. Client of ...."),
        /// or null when the character has no ties.</summary>
        internal static string Ties(World w, Character c)
        {
            var parts = new List<string>();
            int spouse = c.SpouseId;
            if (spouse < 0) foreach (var r in c.Relations) if ((r.Bonds & Bond.Spouse) != 0) { spouse = r.Other; break; }
            if (spouse >= 0) parts.Add("Married to " + Names.Character(w, spouse) + ".");
            int patron = c.PatronId;
            if (patron < 0) foreach (var r in c.Relations) if ((r.Bonds & Bond.Patron) != 0) { patron = r.Other; break; }
            if (patron >= 0) parts.Add("Client of " + Names.Character(w, patron) + ".");
            var clients = new List<int>(c.Clients);
            foreach (var r in c.Relations) if ((r.Bonds & Bond.Client) != 0 && !clients.Contains(r.Other)) clients.Add(r.Other);
            if (clients.Count > 0) parts.Add("Patron of " + Named(w, clients, 3) + ".");
            var friends = new List<Relation>(); var rivals = new List<Relation>();
            foreach (var r in c.Relations)
            {
                if ((r.Bonds & Bond.Friend) != 0) friends.Add(r);
                if ((r.Bonds & Bond.Rival) != 0) rivals.Add(r);
            }
            friends.Sort((a, b) => a.Opinion != b.Opinion ? b.Opinion.CompareTo(a.Opinion) : a.Other.CompareTo(b.Other));
            rivals.Sort((a, b) => a.Opinion != b.Opinion ? a.Opinion.CompareTo(b.Opinion) : a.Other.CompareTo(b.Other));
            if (friends.Count > 0) parts.Add("Friends with " + Named(w, friends.ConvertAll(r => r.Other), 3) + ".");
            if (rivals.Count > 0) parts.Add("Rivals of " + Named(w, rivals.ConvertAll(r => r.Other), 3) + ".");
            return parts.Count > 0 ? string.Join(" ", parts) : null;
        }

        private static string Named(World w, List<int> ids, int max)
        {
            var names = new List<string>();
            for (int i = 0; i < ids.Count && i < max; i++) names.Add(Names.Character(w, ids[i]));
            if (ids.Count > max) names.Add(Text.Plural(ids.Count - max, "other"));
            return Text.Join(names);
        }

        /// <summary>True if a later character is heir to this one's house (houses are named for their founder).</summary>
        private static bool IsHouseFounder(World w, Character c)
        {
            foreach (var o in w.Characters) if (o.HouseId == c.Id && o.Id != c.Id) return true;
            return false;
        }

        /// <summary>What drove a riot, as a short list of its causes ("the famine in Velmor (year 110) and ...").</summary>
        private static string Drivers(StoryIndex x, WorldEvent riot, int home)
        {
            var parts = new List<string>();
            foreach (var cid in riot.Causes)
            {
                var c = x.Event(cid);
                if (c == null) continue;
                if (c.Type == WorldEventType.Riot && c.CharacterId == riot.CharacterId) continue; // their own earlier riot
                if (parts.Count == 3) { parts.Add("more"); break; }
                parts.Add(EventText.Short(x, c, home) + " (" + EventText.When(c) + ")");
            }
            return parts.Count > 0 ? Text.Join(parts) : null;
        }

        private static string IdeaFate(World w, Idea idea)
        {
            string reach = idea.PeakSettlements <= 1 ? "never spread beyond " + Names.Settlement(w, idea.OriginSettlement) : "spread to " + Text.Plural(idea.PeakSettlements, "settlement");
            if (idea.Extinct) return "It " + reach + " and died out in " + Names.Year(idea.ExtinctSeason) + ".";
            long pop = Math.Max(1, w.Population);
            return "It " + reach + "; in " + Names.Year(w.Season) + ", " + Text.Num(idea.Holders) + " people (" + Text.Pct((double)idea.Holders / pop) + " of the world) hold it.";
        }

        private static string Trade(int occupation)
        {
            switch (occupation)
            {
                case Economy.Farmer: return "a farmer";
                case Economy.Artisan: return "an artisan";
                case Economy.Soldier: return "a soldier";
                case Economy.Merchant: return "a merchant";
                default: return null;
            }
        }

        private static string Standing(double s)
        {
            return s >= 0.75 ? "a vast" : s >= 0.5 ? "a large" : s >= 0.3 ? "a solid" : s >= 0.15 ? "a modest" : "a small";
        }

        private static readonly string[] High = { "ambitious", "compassionate", "devout", "curious", "fierce", "patient" };
        private static readonly string[] Low = { "unambitious", "hard-hearted", "irreverent", "incurious", "gentle", "hot-headed" };

        private static string TraitWord(string id, string name)
        {
            switch (id)
            {
                case "zealot": return "zealous";
                case "hoarder": return "grasping";
                default: return name.ToLowerInvariant();
            }
        }

        /// <summary>Traits and the two strongest leanings of temperament, e.g. "Brave and defiant; very ambitious and hot-headed."</summary>
        private static string Temperament(World w, Character c)
        {
            var d = w.Defs;
            var traits = new List<string>();
            if (c.Traits != null) foreach (var t in c.Traits) if (t >= 0 && t < d.Traits.Length) traits.Add(TraitWord(d.Traits[t].Id, d.Traits[t].Name));
            var leanings = new List<(double z, int axis)>();
            if (c.BaseAxes != null && c.Traits != null && d.Axes.Length == High.Length)
            {
                var eff = c.EffectiveAxes(d);
                for (int i = 0; i < eff.Length; i++) if (Math.Abs(eff[i]) >= 0.8) leanings.Add((eff[i], i));
                leanings.Sort((a, b) => Math.Abs(b.z).CompareTo(Math.Abs(a.z)));
            }
            var lean = new List<string>();
            for (int k = 0; k < leanings.Count && k < 2; k++)
            {
                var (z, i) = leanings[k];
                lean.Add((Math.Abs(z) >= 1.6 ? "very " : "") + (z > 0 ? High[i] : Low[i]));
            }
            if (traits.Count == 0 && lean.Count == 0) return null;
            string s = traits.Count > 0 ? Text.Cap(Text.Join(traits)) + (lean.Count > 0 ? "; " + Text.Join(lean) : "") : Text.Cap(Text.Join(lean));
            return s + ".";
        }
    }
}
