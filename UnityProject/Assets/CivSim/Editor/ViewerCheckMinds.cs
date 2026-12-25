using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using CivSim.Viewer;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// The viewer check's eighth pass: character AI (M12). Everything is compared with Core's state as it is, so the
    /// checks hold whether Core's mind parts are still stubs (neutral needs, no ambitions, ties or decisions) or filled
    /// in: Core's mind bookkeeping (ranges, sorted relations, event fields), every character's Mind section and
    /// Relationships (and their clicks), the People map mode (markers, mood rings, ties world-wide and for a selected
    /// character, legend), the People tab (each sort order, ambitions summary, recent events, clicks), the character
    /// history series (each sample is also checked as it is taken, in MindSampleMismatch); none of it changes the
    /// state hash. Then, on the same world (after everything else has been checked), a synthetic set of ties, an
    /// ambition, a grudge and a decision is written through Core's public API, so the rendering of filled-in data is
    /// exercised even while Core makes none.
    /// </summary>
    public static partial class ViewerCheck
    {
        static string S2(double v) { double r = Math.Round(v, 2); return (r >= 0 ? "+" : "-") + Math.Abs(r).ToString("0.00", Inv); }

        /// <summary>The character part of a history sample against the world when it was taken.</summary>
        static string MindSampleMismatch(World w, HistoryRecorder h)
        {
            int i = h.Count - 1;
            if (h.Decisions.Any(l => l.Count != h.Count) || h.Assassinations.Count != h.Count || h.AmbitionsAchieved.Count != h.Count
                || h.AmbitionsFailed.Count != h.Count || h.MeanMood.Count != h.Count) return "character series lengths";
            var active = w.Characters.Where(c => c.Status == CharacterStatus.Active).ToList();
            float mood = active.Count > 0 ? (float)(active.Sum(c => c.Mood) / active.Count) : float.NaN;
            if (!SameF(h.MeanMood[i], mood)) return "mean mood " + h.MeanMood[i] + " vs " + mood;
            return null;
        }

        /// <summary>The category of a decision, parsed here (null for an unknown action name).</summary>
        static ActionCategory? CategoryOf(WorldEvent e)
        {
            if (e.Action == null) return null;
            foreach (ActionKind k in Enum.GetValues(typeof(ActionKind))) if (k.ToString() == e.Action) return Actions.All[(int)k].Category;
            return null;
        }

        /// <summary>Everyone a character is tied to (Relations, spouse, patron, clients), ascending, in range.</summary>
        static List<int> ExpectedCandidates(World w, Character ch)
        {
            var ids = ch.Relations.Select(r => r.Other).ToList();
            if (ch.SpouseId > 0) ids.Add(ch.SpouseId);
            if (ch.PatronId > 0) ids.Add(ch.PatronId);
            ids.AddRange(ch.Clients);
            return ids.Where(o => o > 0 && o != ch.Id && o <= w.Characters.Count).Distinct().OrderBy(o => o).ToList();
        }

        /// <summary>Bonds a sees with b, merged from both sides and the spouse/patron/client fields.</summary>
        static Bond ExpectedBonds(Character a, Character b)
        {
            Bond f = Bond.None;
            var ra = a.Relations.FirstOrDefault(r => r.Other == b.Id);
            var rb = b.Relations.FirstOrDefault(r => r.Other == a.Id);
            if (ra != null) f |= ra.Bonds;
            if (rb != null)
            {
                f |= rb.Bonds & (Bond.Kin | Bond.Spouse | Bond.Friend | Bond.Rival);
                if ((rb.Bonds & Bond.Patron) != 0) f |= Bond.Client;
                if ((rb.Bonds & Bond.Client) != 0) f |= Bond.Patron;
            }
            if (a.SpouseId == b.Id || b.SpouseId == a.Id) f |= Bond.Spouse;
            if (a.PatronId == b.Id || b.Clients.Contains(a.Id)) f |= Bond.Patron;
            if (b.PatronId == a.Id || a.Clients.Contains(b.Id)) f |= Bond.Client;
            return f;
        }

        static double OpinionOf(Character a, int other) { var r = a.Relations.FirstOrDefault(x => x.Other == other); return r != null ? r.Opinion : 0; }

        /// <summary>The drawn tie kind between a and b (spouse, patron, rival, friend, kin), with the patron first.</summary>
        static (MapView.TieKind kind, int A, int B) ExpectedTie(Character a, Character b)
        {
            var f = ExpectedBonds(a, b);
            int lo = Math.Min(a.Id, b.Id), hi = Math.Max(a.Id, b.Id);
            if ((f & Bond.Spouse) != 0) return (MapView.TieKind.Spouse, lo, hi);
            if ((f & Bond.Client) != 0) return (MapView.TieKind.Patron, a.Id, b.Id);
            if ((f & Bond.Patron) != 0) return (MapView.TieKind.Patron, b.Id, a.Id);
            if ((f & Bond.Rival) != 0) return (MapView.TieKind.Rival, lo, hi);
            if ((f & Bond.Friend) != 0) return (MapView.TieKind.Friend, lo, hi);
            if ((f & Bond.Kin) != 0) return (MapView.TieKind.Kin, lo, hi);
            return (MapView.TieKind.None, lo, hi);
        }

        static Color ExpectedTieColor(MapView.TieKind k)
        {
            return k == MapView.TieKind.Spouse ? MapView.SpouseTieColor : k == MapView.TieKind.Patron ? MapView.PatronTieColor : k == MapView.TieKind.Rival ? MapView.RivalTieColor
                : k == MapView.TieKind.Friend ? MapView.FriendTieColor : MapView.KinTieColor;
        }

        /// <summary>Notables marked on the People map, recomputed: living, home live, top MarkersPerSettlement by standing.</summary>
        static HashSet<int> ExpectedPeopleShown(World w)
        {
            var set = new HashSet<int>();
            foreach (var g in w.Characters.Where(c => c.Alive && c.Settlement > 0 && c.Settlement <= w.Settlements.Count && w.Settlements[c.Settlement - 1].Alive).GroupBy(c => c.Settlement))
                foreach (var c in g.OrderByDescending(c => c.Standing).ThenBy(c => c.Id).Take(MapView.MarkersPerSettlement)) set.Add(c.Id);
            return set;
        }

        /// <summary>Every related pair among the shown notables (or only the selected one's), strongest first, capped.</summary>
        static List<(MapView.TieKind kind, int A, int B, double strength)> ExpectedTies(World w, HashSet<int> shown, int selected)
        {
            var pairs = new Dictionary<long, (MapView.TieKind, int, int, double)>();
            foreach (int id in shown.OrderBy(x => x))
            {
                if (selected > 0 && id != selected) continue;
                var a = w.CharacterById(id);
                foreach (int o in ExpectedCandidates(w, a))
                {
                    if (!shown.Contains(o)) continue;
                    long key = (long)Math.Min(id, o) * 10_000_000 + Math.Max(id, o);
                    if (pairs.ContainsKey(key)) continue;
                    var b = w.CharacterById(o);
                    var t = ExpectedTie(a, b);
                    double s = (int)t.kind + 0.5 * (Math.Abs(OpinionOf(a, o)) + Math.Abs(OpinionOf(b, id)));
                    pairs[key] = (t.kind, t.A, t.B, s);
                }
            }
            return pairs.Values.Where(t => t.Item1 != MapView.TieKind.None).OrderByDescending(t => t.Item4).ThenBy(t => t.Item2).ThenBy(t => t.Item3)
                .Take(MapView.MaxTiesShown).ToList();
        }

        static string ExpectedTargetName(World w, Character ch)
        {
            int t = ch.AmbitionTarget;
            switch (ch.Ambition)
            {
                case AmbitionKind.Power:
                    if (ch.AmbitionTargetKind == GrudgeTarget.Polity && t > 0 && t <= w.Polities.Count) return Names.Polity(w, t);
                    return t == 0 && ch.Settlement > 0 ? Names.Settlement(w, ch.Settlement) : null;
                case AmbitionKind.Revenge:
                    return ch.AmbitionTargetKind == GrudgeTarget.Polity ? (t > 0 && t <= w.Polities.Count ? Names.Polity(w, t) : null)
                        : ch.AmbitionTargetKind == GrudgeTarget.Character ? (t > 0 && t <= w.Characters.Count ? Names.Character(w, t) : null)
                        : t >= w.Params.RaiderPartyBase ? Names.Raiders(w, t) : "a raider band";
                case AmbitionKind.Faith: return t > 0 && t <= w.Ideas.Count ? w.IdeaById(t).Name : null;
                case AmbitionKind.Protect: return t > 0 && t <= w.Settlements.Count ? Names.Settlement(w, t) : null;
                default: return null;
            }
        }

        static string GrudgeName(World w, Grudge g)
        {
            int t = g.Target;
            return g.Kind == GrudgeTarget.Polity ? (t > 0 && t <= w.Polities.Count ? Names.Polity(w, t) : "someone")
                : g.Kind == GrudgeTarget.Character ? (t > 0 && t <= w.Characters.Count ? Names.Character(w, t) : "someone")
                : t >= w.Params.RaiderPartyBase ? Names.Raiders(w, t) : "a raider band";
        }

        static void CheckMinds(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ulong hashBefore = w.StateHash();
            CheckMindBookkeeping(w);
            CheckCharacterPanels(app, ui, "");
            CheckPeopleMap(app, ui, "");
            CheckPeopleTab(app, ui);
            CheckMindHistory(app, ui);
            ui.ShowCharacter(-1);
            ui.SetMapMode(MapView.MapMode.State);
            Check(w.StateHash() == hashBefore, "the Mind and Relationships sections, People map, People tab and character history leave the state hash unchanged");
        }

        static void CheckMindBookkeeping(World w)
        {
            int bad = 0;
            string first = null;
            Action<string> fail = why => { bad++; first = first ?? why; };
            int ambitions = 0, grudges = 0, relations = 0, bonded = 0, decisions = 0;
            foreach (var ch in w.Characters)
            {
                string n = Names.Character(w, ch.Id);
                if (ch.Needs == null || ch.Needs.Length != 4 || ch.Needs.Any(v => !(v >= 0 && v <= 1))) fail(n + " needs");
                if (!(ch.Mood >= -1 && ch.Mood <= 1)) fail(n + " mood " + ch.Mood);
                if (!(ch.AmbitionProgress >= 0 && ch.AmbitionProgress <= 1)) fail(n + " ambition progress " + ch.AmbitionProgress);
                if (ch.AmbitionOutcome < -1 || ch.AmbitionOutcome > 1) fail(n + " ambition outcome " + ch.AmbitionOutcome);
                if (!Enum.IsDefined(typeof(AmbitionKind), ch.Ambition)) fail(n + " ambition kind");
                if (ch.Ambition != AmbitionKind.None) ambitions++;
                foreach (var g in ch.Grudges) { grudges++; if (!(g.Strength >= 0 && g.Strength <= 1)) fail(n + " grudge strength " + g.Strength); }
                for (int i = 0; i < ch.Relations.Count; i++)
                {
                    var r = ch.Relations[i];
                    relations++;
                    if (r.Bonds != Bond.None) bonded++;
                    if (r.Other <= 0 || r.Other > w.Characters.Count || r.Other == ch.Id) fail(n + " relation to " + r.Other);
                    if (i > 0 && ch.Relations[i - 1].Other >= r.Other) fail(n + " relations not sorted");
                    if (!(r.Opinion >= -1 && r.Opinion <= 1)) fail(n + " opinion " + r.Opinion);
                    if (RelationSystem.Get(ch, r.Other) != r) fail(n + " RelationSystem.Get");
                }
                if (ch.SpouseId > w.Characters.Count || ch.PatronId > w.Characters.Count || ch.Clients.Any(c => c <= 0 || c > w.Characters.Count)) fail(n + " spouse, patron or client id");
                if (ch.Decisions < 0) fail(n + " decisions");
                decisions += ch.Decisions;
            }
            int dEvents = 0, unknown = 0, aEvents = 0, bEvents = 0, kills = 0;
            var ambDetails = new HashSet<string> { "took up", "achieved", "gave up", "failed" };
            foreach (var e in w.Chronicle)
            {
                if (e.Type == WorldEventType.Decision)
                {
                    dEvents++;
                    if (CategoryOf(e) == null) unknown++;
                    if (e.CharacterId <= 0 || e.CharacterId > w.Characters.Count) fail("decision " + e.Id + " actor");
                }
                else if (e.Type == WorldEventType.Ambition) { aEvents++; if (e.CharacterId <= 0 || !ambDetails.Contains(e.Detail ?? "")) fail("ambition event " + e.Id + " '" + e.Detail + "'"); }
                else if (e.Type == WorldEventType.Bond) { bEvents++; if (e.CharacterId <= 0 || e.OtherCharacter <= 0) fail("bond event " + e.Id + " sides"); }
                else if (e.Type == WorldEventType.Assassination) { if (e.Deaths > 0) kills++; if (e.CharacterId <= 0 || e.OtherCharacter <= 0) fail("assassination " + e.Id + " sides"); }
            }
            if (unknown > 0) fail(unknown + " decisions name no ActionKind");
            Check(bad == 0, "mind bookkeeping: " + w.Characters.Count + " characters, " + ambitions + " with an ambition, " + grudges + " grudges, " + relations + " relations ("
                + bonded + " bonded, sorted, in range), " + decisions + " decisions counted; chronicle " + dEvents + " decisions, " + aEvents + " ambition events, " + bEvents + " bonds, "
                + kills + " assassinations" + (first != null ? "; " + bad + " wrong, first " + first : ""));
        }

        /// <summary>Every character's Mind and Relationships (at most 400 characters), against Core.</summary>
        static void CheckCharacterPanels(ViewerApp app, ViewerUI ui, string tag)
        {
            var w = app.World;
            var x = ui.Story;
            int wrong = 0, checkedN = 0, withTies = 0, withDecisions = 0, withAmbition = 0, withGrudges = 0;
            string first = null;
            Action<string> miss = why => { wrong++; first = first ?? why; };
            Character tieChar = null, decChar = null, ambChar = null, grChar = null;
            var byCharacter = w.Chronicle.Where(e => e.Type == WorldEventType.Decision).GroupBy(e => e.CharacterId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).ToList());
            foreach (var ch in w.Characters.OrderByDescending(c => c.Alive).ThenBy(c => c.Id).Take(400))
            {
                checkedN++;
                ui.ShowCharacter(ch.Id);
                string n = Names.Character(w, ch.Id);
                byCharacter.TryGetValue(ch.Id, out var decs);
                decs = decs ?? new List<WorldEvent>();
                string mind = ui.CharacterMindText;
                // Someone gone has a line of its own first: when, and at what age.
                var gone = ch.Alive ? null : w.Chronicle.LastOrDefault(e => e.CharacterId == ch.Id && e.Type == (ch.Status == CharacterStatus.Dead ? WorldEventType.Death : WorldEventType.Return));
                string goneLine = ch.Alive ? "" : (ch.Status == CharacterStatus.Dead ? "Died" : "Went back to an ordinary life") + (gone != null ? " in year " + World.YearOf(gone.Season) : "") + ", aged " + ch.AgeAt(ch.EndSeason) + ". As they last were:\n";
                if (!mind.StartsWith(goneLine + "Mood " + S2(ch.Mood) + " (") || !mind.Contains("Personal wealth " + T1(ch.Wealth) + " goods") || !mind.Contains("Decisions taken " + ch.Decisions)
                    || !mind.Contains("(" + decs.Count + " in the chronicle)")) miss(n + " mind text '" + mind + "'");
                for (int k = 0; k < 4; k++)
                {
                    string want = ((Need)k).ToString() + " " + TP(ch.Needs[k]);
                    if (ui.CharacterNeedTexts.Count != 4 || ui.CharacterNeedTexts[k] != want || Math.Abs(ui.CharacterNeedFills[k] - Mathf.Clamp01((float)ch.Needs[k])) > 1e-6f) { miss(n + " need " + k); break; }
                }
                string amb = ui.CharacterAmbitionText;
                if (ch.Ambition == AmbitionKind.None)
                {
                    // Core resets an ended ambition; the row then names the last outcome and links to it.
                    var ended = w.Chronicle.LastOrDefault(e => e.Type == WorldEventType.Ambition && e.CharacterId == ch.Id
                        && (e.Detail == "achieved" || e.Detail == "failed" || e.Detail == "gave up"));
                    string want = "Ambition: none" + (ended != null ? " (last: " + ended.Reason + ", " + ended.Detail + " in year " + World.YearOf(ended.Season) + ")" : "");
                    if (amb != want || ui.CharacterAmbitionEvent != (ended != null ? ended.Id : 0UL)) miss(n + " ambition '" + amb + "' vs '" + want + "'");
                }
                else
                {
                    withAmbition++; ambChar = ambChar ?? ch;
                    string target = ExpectedTargetName(w, ch);
                    if (!amb.StartsWith("Ambition: " + ch.Ambition.ToString().ToLowerInvariant()) || (target != null && !amb.Contains("(target: " + target + ")"))
                        || !amb.Contains("progress " + TP(ch.AmbitionProgress)) || !amb.EndsWith(ch.AmbitionOutcome > 0 ? "achieved" : ch.AmbitionOutcome < 0 ? "failed or given up" : ch.Alive ? "pursuing" : "unfinished"))
                        miss(n + " ambition '" + amb + "'");
                    ulong ev = ch.AmbitionEvent != 0 && x.Event(ch.AmbitionEvent) != null ? ch.AmbitionEvent : 0;
                    if (ui.CharacterAmbitionEvent != ev) miss(n + " ambition event " + ui.CharacterAmbitionEvent + " vs " + ev);
                }
                var gt = ui.CharacterGrudgeTexts.ToList();
                if (gt.Count != ch.Grudges.Count) miss(n + " grudges " + gt.Count + " vs " + ch.Grudges.Count);
                else
                    for (int i = 0; i < gt.Count; i++)
                    {
                        var g = ch.Grudges[i];
                        ulong cause = g.Cause != 0 && x.Event(g.Cause) != null ? g.Cause : 0;
                        if (!gt[i].StartsWith("Grudge against " + GrudgeName(w, g) + ": " + TP(g.Strength)) || ui.CharacterGrudgeCauses[i] != cause) miss(n + " grudge '" + gt[i] + "'");
                    }
                if (ch.Grudges.Count > 0) { withGrudges++; grChar = grChar ?? ch; }
                var wantDec = decs.Take(ViewerUI.CharacterDecisionsShown).Select(e => e.Id).ToList();
                var dt = ui.CharacterDecisionTexts.ToList();
                if (!ui.CharacterDecisionIds.SequenceEqual(wantDec)) miss(n + " decisions listed");
                else for (int i = 0; i < dt.Count; i++) if (!dt[i].StartsWith("Y" + World.YearOf(decs[i].Season) + "  " + EventText.Sentence(x, decs[i]))) miss(n + " decision text '" + dt[i] + "'");
                if (decs.Count > 0) { withDecisions++; decChar = decChar ?? ch; }

                var cands = ExpectedCandidates(w, ch);
                var ids = ui.CharacterTieIds;
                if (ids.Count != Math.Min(cands.Count, ViewerUI.CharacterTiesShown) || ids.Any(id => !cands.Contains(id)) || ids.Distinct().Count() != ids.Count) miss(n + " ties " + ids.Count + " of " + cands.Count);
                else
                {
                    int prevRank = -1;
                    for (int i = 0; i < ids.Count; i++)
                    {
                        var o = w.CharacterById(ids[i]);
                        var f = ExpectedBonds(ch, o);
                        int rank = (f & Bond.Spouse) != 0 ? 0 : (f & Bond.Patron) != 0 ? 1 : (f & Bond.Client) != 0 ? 2 : (f & Bond.Friend) != 0 ? 3 : (f & Bond.Rival) != 0 ? 4 : (f & Bond.Kin) != 0 ? 5 : 6;
                        if (rank < prevRank) miss(n + " tie order at " + i);
                        prevRank = rank;
                        double op = OpinionOf(ch, o.Id);
                        string t = ui.CharacterTieTexts[i];
                        if (ui.CharacterTieOpinions[i] != op || !t.StartsWith(Names.Character(w, o.Id)) || !t.Contains("opinion " + S2(op))
                            || ((f & Bond.Spouse) != 0) != t.Contains("spouse") || ((f & Bond.Rival) != 0) != t.Contains("rival") || ((f & Bond.Friend) != 0) != t.Contains("friend")
                            || (f == Bond.None) != t.Contains("acquaintance")) miss(n + " tie '" + t + "'");
                    }
                    string note = cands.Count == 0 ? "No ties yet." : cands.Count > ViewerUI.CharacterTiesShown ? "and " + (cands.Count - ViewerUI.CharacterTiesShown) + " more" : "";
                    if (ui.CharacterTiesNote != note) miss(n + " ties note '" + ui.CharacterTiesNote + "'");
                }
                if (cands.Count > 0) { withTies++; if (tieChar == null || cands.Count > ExpectedCandidates(w, tieChar).Count) tieChar = ch; }
            }
            Check(wrong == 0 && checkedN > 0, tag + "character panels: " + checkedN + " characters' Mind (needs, mood, wealth, decisions, ambition, grudges) and Relationships match Core ("
                + withAmbition + " with an ambition, " + withGrudges + " with grudges, " + withDecisions + " with decisions, " + withTies + " with ties)"
                + (first != null ? "; " + wrong + " wrong, first " + first : ""));

            // Clicks.
            if (tieChar != null)
            {
                ui.ShowCharacter(tieChar.Id);
                int to = ui.CharacterTieIds[0];
                ui.ClickCharacterTie(0);
                Check(ui.CharacterTitleText == Names.Character(w, to), tag + "clicking " + Names.Character(w, tieChar.Id) + "'s first tie opens " + ui.CharacterTitleText);
            }
            else Check(ui.CharacterTieIds.Count == 0, tag + "no character has ties yet (nothing to click)");
            if (decChar != null)
            {
                ui.ShowCharacter(decChar.Id);
                ulong id = ui.CharacterDecisionIds[0];
                ui.ClickCharacterDecision(0);
                Check(ui.WhyVisible && ui.WhyEventId == id, tag + "clicking " + Names.Character(w, decChar.Id) + "'s latest decision opens Why? on it");
                ui.CloseWhy();
            }
            else Check(true, tag + "no decisions in the chronicle yet (nothing to click)");
            if (ambChar != null && ambChar.AmbitionEvent != 0 && x.Event(ambChar.AmbitionEvent) != null)
            {
                ui.ShowCharacter(ambChar.Id);
                ui.ClickCharacterAmbition();
                Check(ui.WhyVisible && ui.WhyEventId == ambChar.AmbitionEvent, tag + "clicking " + Names.Character(w, ambChar.Id) + "'s ambition opens Why? on it");
                ui.CloseWhy();
            }
            var gc = grChar != null ? grChar.Grudges.FindIndex(g => g.Cause != 0 && x.Event(g.Cause) != null) : -1;
            if (gc >= 0)
            {
                ui.ShowCharacter(grChar.Id);
                ui.ClickCharacterGrudge(gc);
                Check(ui.WhyVisible && ui.WhyEventId == grChar.Grudges[gc].Cause, tag + "clicking a grudge of " + Names.Character(w, grChar.Id) + " opens Why? on its cause");
                ui.CloseWhy();
            }
            ui.ShowCharacter(-1);
        }

        static void CheckPeopleMap(ViewerApp app, ViewerUI ui, string tag)
        {
            var w = app.World;
            var map = app.Map;
            ui.ShowCharacter(-1);
            ui.SetMapMode(MapView.MapMode.People);
            CheckMap(app, tag + "in People mode");
            var shown = ExpectedPeopleShown(w);
            int wrong = 0;
            string first = null;
            Action<string> miss = why => { wrong++; first = first ?? why; };
            foreach (int id in shown)
            {
                var ch = w.CharacterById(id);
                if (!map.PersonMarkerShown(id)) { miss(Names.Character(w, id) + " has no marker"); continue; }
                if (map.PersonMarkerColor(id) != MapView.RoleColors[(int)ch.Role] || map.PersonRingColor(id) != MapView.MoodColor(ch.Mood)) miss(Names.Character(w, id) + " marker colours");
                var s = w.Settlements[ch.Settlement - 1];
                float d = Mathf.Max(map.DiscDiameter(s.SiteId - 1), 0.12f);
                float dist = Vector2.Distance(map.PersonMarkerPosition(id), map.DiscCentre(s.SiteId - 1));
                if (Mathf.Abs(dist - (d * 0.5f + MapView.PersonGap)) > 1e-3f) miss(Names.Character(w, id) + " marker not on its town's ring (" + dist + ")");
            }
            if (map.PersonMarkerCount != shown.Count) miss("markers " + map.PersonMarkerCount + " vs " + shown.Count);
            if (Enumerable.Range(0, w.Edges.Count).Any(i => map.RivalryLineShown(i))) miss("rivalry lines shown");
            var want = ExpectedTies(w, shown, 0);
            CompareTies(map, want, miss);
            int livingNotables = w.Characters.Count(c => c.Alive);
            Check(wrong == 0, tag + "People map: " + map.PersonMarkerCount + " notables marked (of " + livingNotables + " living) in their role's colour, ringed by mood, around their town; "
                + want.Count + " ties world-wide (" + string.Join(", ", Enum.GetValues(typeof(MapView.TieKind)).Cast<MapView.TieKind>().Skip(1).Select(k => k.ToString().ToLowerInvariant() + " " + want.Count(t => t.kind == k)))
                + "); rivalries hidden" + (first != null ? "; " + wrong + " wrong, first " + first : ""));
            var legend = ui.LegendItemTexts.ToList();
            bool legendOk = ui.LegendText == "notables around their town: colour = role, ring = mood; lines = ties"
                && Enum.GetValues(typeof(CharacterRole)).Cast<CharacterRole>().All(r => legend.Contains(r.ToString().ToLowerInvariant() + " (" + w.Characters.Count(c => c.Role == r && shown.Contains(c.Id)) + ")"))
                && legend.Contains("spouses (" + want.Count(t => t.kind == MapView.TieKind.Spouse) + ")") && legend.Contains("rivals (" + want.Count(t => t.kind == MapView.TieKind.Rival) + ")")
                && legend.Contains("patron to client (" + want.Count(t => t.kind == MapView.TieKind.Patron) + ")") && legend.Contains("friends (" + want.Count(t => t.kind == MapView.TieKind.Friend) + ")");
            Check(legendOk, tag + "People legend: " + string.Join(", ", legend));

            // A selected character: only their ties, their marker larger and rimmed white.
            var pick = shown.Select(id => w.CharacterById(id)).OrderByDescending(c => ExpectedCandidates(w, c).Count(o => shown.Contains(o))).ThenBy(c => c.Id).FirstOrDefault();
            if (pick != null)
            {
                ui.ShowCharacter(pick.Id);
                wrong = 0; first = null;
                var mine = ExpectedTies(w, shown, pick.Id);
                CompareTies(map, mine, miss);
                if (map.HighlightCharacter != pick.Id || map.PersonRingColor(pick.Id) != MapView.SelectionColor
                    || Mathf.Abs(map.PersonMarkerSize(pick.Id) - MapView.PersonRing * MapView.PersonSelectedScale) > 1e-5f) miss("selected marker");
                if (map.TiesShown.Any(t => t.A != pick.Id && t.B != pick.Id)) miss("a tie not of the selected character");
                Check(wrong == 0 && ui.LegendItemTexts.Any(t => t.StartsWith("spouses (")), tag + "People map with " + Names.Character(w, pick.Id) + " selected: " + mine.Count + " ties, all theirs; marker enlarged"
                    + (first != null ? "; " + wrong + " wrong, first " + first : ""));
                ui.ShowCharacter(-1);
                Check(map.HighlightCharacter == 0 && map.TiesShown.Count == want.Count, tag + "closing the character goes back to the strongest ties world-wide (" + map.TiesShown.Count + ")");
            }
            ui.SetMapMode(MapView.MapMode.State);
            Check(map.PersonMarkerCount == 0 && map.TieLineObjectsActive == 0 && !shown.Any(id => map.PersonMarkerShown(id)), tag + "State mode hides every person marker and tie");
        }

        static void CompareTies(MapView map, List<(MapView.TieKind kind, int A, int B, double strength)> want, Action<string> miss)
        {
            var got = map.TiesShown;
            if (got.Count != want.Count || map.TieLineObjectsActive != want.Count) { miss("ties " + got.Count + " (" + map.TieLineObjectsActive + " lines) vs " + want.Count); return; }
            for (int i = 0; i < want.Count; i++)
            {
                var t = got[i];
                if (t.Kind != want[i].kind || t.A != want[i].A || t.B != want[i].B) { miss("tie " + i + " " + t.Kind + " " + t.A + "-" + t.B + " vs " + want[i].kind + " " + want[i].A + "-" + want[i].B); return; }
                if (map.TieLineColor(i) != ExpectedTieColor(t.Kind) || map.TieArrowShown(i) != (t.Kind == MapView.TieKind.Patron)) { miss("tie " + i + " colour or arrow"); return; }
                float len = Vector2.Distance(map.PersonMarkerPosition(t.A), map.PersonMarkerPosition(t.B));
                if (Mathf.Abs(map.TieLineLength(i) - Mathf.Max(1e-4f, len)) > 1e-4f) { miss("tie " + i + " length"); return; }
            }
        }

        static void CheckPeopleTab(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ui.SelectTab(ViewerUI.Tab.People);
            var living = w.Characters.Where(c => c.Alive).ToList();
            bool sortsOk = true;
            string sorts = "";
            foreach (ViewerUI.PeopleSort sort in Enum.GetValues(typeof(ViewerUI.PeopleSort)))
            {
                ui.PeopleSortOrder = sort;
                IOrderedEnumerable<Character> o =
                    sort == ViewerUI.PeopleSort.Mood ? living.OrderBy(c => c.Mood).ThenByDescending(c => c.Standing)
                    : sort == ViewerUI.PeopleSort.Wealth ? living.OrderByDescending(c => c.Wealth).ThenByDescending(c => c.Standing)
                    : sort == ViewerUI.PeopleSort.Decisions ? living.OrderByDescending(c => c.Decisions).ThenByDescending(c => c.Standing)
                    : living.OrderByDescending(c => c.Standing);
                var ids = o.ThenBy(c => c.Id).Take(ViewerUI.PeopleShown).Select(c => c.Id).ToList();
                var texts = ui.PeopleTexts.ToList();
                bool ok1 = ui.PeopleIds.SequenceEqual(ids) && texts.Select((t, i) =>
                {
                    var c = w.CharacterById(ids[i]);
                    return t.StartsWith(Names.Character(w, c.Id) + ", " + c.Role.ToString().ToLowerInvariant()) && t.Contains("; mood " + S2(c.Mood) + "; wealth " + T1(c.Wealth) + "; ")
                        && t.Contains("; " + c.Decisions + (c.Decisions == 1 ? " decision" : " decisions"));
                }).All(b => b);
                sortsOk &= ok1;
                sorts += sort + (ok1 ? " ok " : " WRONG ");
            }
            Check(sortsOk, "People tab lists " + Math.Min(living.Count, ViewerUI.PeopleShown) + " of " + living.Count + " living notables in each sort order (" + sorts.Trim() + ")");
            ui.PeopleSortOrder = ViewerUI.PeopleSort.Standing;

            var kinds = Enum.GetValues(typeof(AmbitionKind)).Cast<AmbitionKind>().Where(k => k != AmbitionKind.None).ToList();
            var now = kinds.Where(k => living.Any(c => c.Ambition == k && c.AmbitionOutcome == 0)).Select(k => k.ToString().ToLowerInvariant() + " " + living.Count(c => c.Ambition == k && c.AmbitionOutcome == 0)).ToList();
            var wantSummary = new List<string> { "Living notables pursuing: " + (now.Count > 0 ? string.Join(", ", now) : "none") + "; without an ambition: " + living.Count(c => c.Ambition == AmbitionKind.None) };
            var ambEvents = w.Chronicle.Where(e => e.Type == WorldEventType.Ambition).ToList();
            foreach (var k in kinds)
            {
                string name = k.ToString().ToLowerInvariant();
                int taken = ambEvents.Count(e => e.Reason == name && e.Detail == "took up");
                int pursuing = living.Count(c => c.Ambition == k && c.AmbitionOutcome == 0);
                int achieved = ambEvents.Count(e => e.Reason == name && e.Detail == "achieved");
                int failed = ambEvents.Count(e => e.Reason == name && (e.Detail == "failed" || e.Detail == "gave up"));
                if (taken + pursuing + achieved + failed == 0) continue;
                wantSummary.Add(k.ToString() + ": " + taken + " taken up, " + pursuing + " pursued now, " + achieved + " achieved, " + failed + " failed or given up");
            }
            if (wantSummary.Count == 1) wantSummary.Add("No notable has taken up an ambition yet.");
            Check(ui.AmbitionSummaryTexts.SequenceEqual(wantSummary), "People tab ambitions: " + string.Join(" | ", ui.AmbitionSummaryTexts));

            var recent = w.Chronicle.Where(e => e.Type == WorldEventType.Decision || e.Type == WorldEventType.Ambition || e.Type == WorldEventType.Bond || e.Type == WorldEventType.Assassination)
                .OrderByDescending(e => e.Id).ToList();
            var x = ui.Story;
            var wantIds = recent.Take(ViewerUI.RecentMindEventsShown).Select(e => e.Id).ToList();
            bool textOk = ui.MindEventTexts.Select((t, i) => t.EndsWith(EventText.Sentence(x, recent[i])) && t.StartsWith("Y" + World.YearOf(recent[i].Season) + " ")).All(b => b);
            Check(ui.MindEventIds.SequenceEqual(wantIds) && textOk, "People tab recent decisions, ambitions, bonds and assassinations: " + wantIds.Count + " of " + recent.Count + " (newest first, through EventText)"
                + (wantIds.Count > 0 ? ", e.g. '" + ui.MindEventTexts.First() + "'" : ""));
            var active = w.Characters.Where(c => c.Status == CharacterStatus.Active).ToList();
            string mood = active.Count > 0 ? S2(active.Sum(c => c.Mood) / active.Count) : "-";
            Check(ui.PeopleHeaderText.StartsWith(living.Count + " living notables (" + active.Count + " active), mean mood " + mood + "; "
                + w.Chronicle.Count(e => e.Type == WorldEventType.Decision) + " decisions, " + w.Chronicle.Count(e => e.Type == WorldEventType.Bond) + " bonds, "), "People tab header: " + ui.PeopleHeaderText);

            if (ui.PeopleIds.Count > 0)
            {
                int id = ui.PeopleIds[0];
                ui.ClickPeopleRow(0);
                Check(ui.CharacterTitleText == Names.Character(w, id), "clicking the first notable in the People tab opens " + ui.CharacterTitleText);
                ui.ShowCharacter(-1);
            }
            if (ui.MindEventIds.Count > 0)
            {
                ui.ClickMindEvent(0);
                Check(ui.WhyVisible && ui.WhyEventId == ui.MindEventIds[0], "clicking a recent decision in the People tab opens Why? on it");
                ui.CloseWhy();
            }
            else Check(true, "no decisions, ambitions, bonds or assassinations yet (nothing to click)");
            CheckPeopleFilters(app, ui, living);
            CheckSky(app, ui);
            CheckSound(app, ui);
            CheckSkins(app, ui);
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        static void CheckPeopleFilters(ViewerApp app, ViewerUI ui, List<Character> living)
        {
            var w = app.World;
            int selected = app.SelectedSettlement;
            Func<Func<Character, bool>, bool> lists = match => ui.PeopleIds.SequenceEqual(living.Where(match)
                .OrderByDescending(c => c.Standing).ThenBy(c => c.Id).Take(ViewerUI.PeopleShownFiltered).Select(c => c.Id));

            var towns = w.Settlements.Where(s => s.Alive).ToList();
            var names = towns.Select(s => Names.Settlement(w, s.Id) + " (" + living.Count(c => c.Settlement == s.Id) + ")").OrderBy(n => n, StringComparer.Ordinal).ToList();
            Check(names.Distinct().Count() == names.Count && ui.PeopleTownChoices.SequenceEqual(new[] { ViewerUI.AnyTownText, ViewerUI.SelectedTownText }.Concat(names)),
                "People tab: the town filter lists all " + names.Count + " towns by name, with how many notables live there");
            var wrong = new List<string>();
            foreach (var s in towns)
            {
                ui.ChoosePeopleTown(Names.Settlement(w, s.Id) + (s.Id % 2 == 0 ? " (" + living.Count(c => c.Settlement == s.Id) + ")" : " (999)")); // also a count since changed
                bool none = !living.Any(c => c.Settlement == s.Id);
                if (ui.PeopleTownFilter != s.Id || !lists(c => c.Settlement == s.Id) || !ui.PeopleGroupText.Contains(" in " + Names.Settlement(w, s.Id) + " (")
                    || none != (ui.PeopleEmptyText.Length > 0) || ui.MindEventIds.Count > 0) wrong.Add(Names.Settlement(w, s.Id));
            }
            Check(wrong.Count == 0, "People tab: each town's filter lists exactly the notables living there" + (wrong.Count > 0 ? ", WRONG " + string.Join(", ", wrong) : ""));

            app.Select(0);
            ui.ChoosePeopleTown(ViewerUI.SelectedTownText);
            bool asks = ui.PeopleIds.Count == 0 && ui.PeopleEmptyText.StartsWith("Click a town");
            bool follows = true;
            foreach (int id in living.Select(c => c.Settlement).Distinct().Take(3).ToList()) { app.Select(id); follows &= lists(c => c.Settlement == id); }
            Check(asks && follows, "People tab: the filter follows the town selected on the map, and asks for one when none is");

            ui.ClickClearPeopleFilters();
            bool roles = true;
            foreach (CharacterRole r in Enum.GetValues(typeof(CharacterRole))) { ui.PeopleRoleFilter = r; roles &= lists(c => c.Role == r); }
            Check(roles, "People tab: the role filter lists exactly that role");
            ui.ClickClearPeopleFilters();
            if (living.Count > 0)
            {
                var who = living[living.Count - 1];
                string full = Names.Character(w, who.Id);
                ui.PeopleNameFilter = " " + full.ToUpperInvariant() + " ";
                Check(ui.PeopleIds.Contains(who.Id) && lists(c => Names.Character(w, c.Id) == full), "People tab: typing '" + full + "' in capitals finds them");
                ui.PeopleTownFilter = who.Settlement;
                ui.PeopleRoleFilter = who.Role;
                Check(ui.PeopleIds.Contains(who.Id) && lists(c => Names.Character(w, c.Id) == full && c.Settlement == who.Settlement && c.Role == who.Role), "People tab: town, role and name filter together");
            }
            ui.PeopleNameFilter = "zzzz";
            Check(ui.PeopleIds.Count == 0 && ui.PeopleEmptyText == "No one matches these filters.", "People tab: no match says so");
            ui.ClickClearPeopleFilters();
            Check(!ui.PeopleFiltered && ui.PeopleTownText == ViewerUI.AnyTownText && ui.PeopleIds.Count == Math.Min(living.Count, ViewerUI.PeopleShown) && ui.AmbitionSummaryTexts.Count > 0,
                "People tab: Clear shows everyone again");
            app.Select(selected);
        }

        static void CheckMindHistory(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int n = h.Count;
            bool lengths = h.Decisions.All(l => l.Count == n) && new[] { h.Assassinations, h.AmbitionsAchieved, h.AmbitionsFailed, h.MeanMood }.All(l => l.Count == n);
            int wrong = 0;
            long dec = 0, kills = 0, ach = 0, fail = 0;
            var byYear = w.Chronicle.GroupBy(e => World.YearOf(e.Season)).ToDictionary(g => g.Key, g => g.ToList());
            for (int i = 0; i < n && lengths; i++)
            {
                int y = h.Years[i], span = h.Spans[i];
                var evs = Enumerable.Range(y - span + 1, span).SelectMany(yy => byYear.TryGetValue(yy, out var l) ? l : new List<WorldEvent>()).ToList();
                for (int c = 0; c < 4; c++)
                {
                    int want = evs.Count(e => e.Type == WorldEventType.Decision && CategoryOf(e) == (ActionCategory)c);
                    if (h.Decisions[c][i] != want) wrong++;
                    dec += want;
                }
                int k = evs.Count(e => e.Type == WorldEventType.Assassination);
                int a = evs.Count(e => e.Type == WorldEventType.Ambition && e.Detail == "achieved");
                int f = evs.Count(e => e.Type == WorldEventType.Ambition && (e.Detail == "failed" || e.Detail == "gave up"));
                if (h.Assassinations[i] != k || h.AmbitionsAchieved[i] != a || h.AmbitionsFailed[i] != f) wrong++;
                kills += k; ach += a; fail += f;
            }
            Check(lengths && wrong == 0, "character history: " + n + " samples of decisions by kind (" + dec + "), assassinations (" + kills + "), ambitions achieved (" + ach + ") and failed (" + fail
                + "), matching the chronicle by year; mean mood last " + (n > 0 ? h.MeanMood[n - 1].ToString("0.00", Inv) : "-") + "; " + wrong + " wrong");

            ui.SelectTab(ViewerUI.Tab.History);
            int last = n - 1;
            ui.DecisionsChart.SetHover(last); ui.MoodChart.SetHover(last); ui.MindEventsChart.SetHover(last);
            string y0 = "Y" + h.Years[last] + ": ";
            bool ok = ui.DecisionsChart.ReadoutText.StartsWith(y0 + "political ") && ui.DecisionsChart.ReadoutText.Contains("war ")
                && ui.MoodChart.ReadoutText.StartsWith(y0 + "mood ") && ui.MindEventsChart.ReadoutText.StartsWith(y0 + "assassinations ") && ui.MindEventsChart.ReadoutText.Contains("failed ")
                && new[] { ui.DecisionsChart, ui.MoodChart, ui.MindEventsChart }.All(c => c.SampleCount == n)
                && (float.IsNaN(h.MeanMood[last]) ? float.IsNaN(ui.MoodChart.Lines[0].Value(last)) : Mathf.Abs(ui.MoodChart.Lines[0].Value(last) - 50f * (h.MeanMood[last] + 1f)) < 1e-3f);
            Check(ok, "character charts: '" + ui.DecisionsChart.ReadoutText + "', '" + ui.MoodChart.ReadoutText + "', '" + ui.MindEventsChart.ReadoutText + "'");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        /// <summary>
        /// Writes a small set of minds into the world through Core's public API (a marriage, a patron and client, a
        /// rivalry and a friendship, an ambition of revenge with its event, a grudge, low needs and mood, a decision
        /// event), then reruns the character panel and People map checks and looks for each item. The world is thrown
        /// away afterwards (the check builds a new one next).
        /// </summary>
        static void CheckMindsSynthetic(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var shown = ExpectedPeopleShown(w).Select(id => w.CharacterById(id)).Where(c => c.Status == CharacterStatus.Active).OrderBy(c => c.Id).ToList();
            if (shown.Count < 4) { Check(true, "synthetic minds: fewer than four active notables on the map, skipped"); return; }
            Character a = shown[0], b = shown[1], c = shown[2], d = shown[3];
            var s = w.Settlements[a.Settlement - 1];
            var took = w.NewEvent(WorldEventType.Ambition, s, 0);
            took.CharacterId = a.Id; took.OtherCharacter = c.Id; took.Reason = "revenge"; took.Detail = "took up";
            RelationSystem.Marry(w, a, b, took.Id);
            RelationSystem.SetPatron(w, c, a, took.Id);
            RelationSystem.Change(w, a, c, 0.6, took.Id);
            RelationSystem.Ensure(w, b, c).Bonds |= Bond.Rival;
            RelationSystem.Change(w, b, c, -0.5, took.Id);
            RelationSystem.Ensure(w, c, d).Bonds |= Bond.Friend;
            RelationSystem.Change(w, c, d, 0.3, 0);
            a.Ambition = AmbitionKind.Revenge; a.AmbitionTargetKind = GrudgeTarget.Character; a.AmbitionTarget = d.Id; a.AmbitionSince = w.Season; a.AmbitionEvent = took.Id;
            a.AmbitionProgress = 0.4; a.AmbitionOutcome = 0;
            a.Grudges.Add(new Grudge { Kind = GrudgeTarget.Character, Target = d.Id, Strength = 0.7, Cause = took.Id, Since = w.Season });
            a.Needs[(int)Need.Safety] = 0.2; a.Mood = -0.4; a.Wealth = 12.5;
            var dec = w.NewEvent(WorldEventType.Decision, s, 0);
            dec.CharacterId = a.Id; dec.Action = ActionKind.Assassinate.ToString(); dec.Reason = "revenge"; dec.OtherCharacter = d.Id; dec.Detail = "failed"; dec.Causes.Add(took.Id);
            a.Decisions++; a.LastDecisionSeason = w.Season;
            string an = Names.Character(w, a.Id);

            CheckMindBookkeeping(w);
            CheckCharacterPanels(app, ui, "synthetic: ");
            ui.ShowCharacter(a.Id);
            var ties = ui.CharacterTieIds.ToList();
            int bi = ties.IndexOf(b.Id), ci = ties.IndexOf(c.Id);
            Check(bi >= 0 && ci > bi && ui.CharacterTieTexts[bi].Contains(": spouse, kin;") && ui.CharacterTieTexts[ci].Contains(": client;")
                && ui.CharacterTieTexts[ci].Contains("opinion " + S2(RelationSystem.Opinion(a, c.Id))) && RelationSystem.Opinion(a, c.Id) > 0,
                "synthetic: " + an + "'s Relationships list the spouse, then the client: " + string.Join(" | ", ui.CharacterTieTexts.Take(3)));
            Check(ui.CharacterAmbitionText == "Ambition: revenge (target: " + Names.Character(w, d.Id) + "), since year " + w.Year + ", progress 40%, pursuing" && ui.CharacterAmbitionEvent == took.Id,
                "synthetic: ambition row '" + ui.CharacterAmbitionText + "' opens its event");
            Check(ui.CharacterGrudgeTexts.SequenceEqual(new[] { "Grudge against " + Names.Character(w, d.Id) + ": 70%, since year " + w.Year }) && ui.CharacterGrudgeCauses[0] == took.Id,
                "synthetic: grudge row '" + ui.CharacterGrudgeTexts.FirstOrDefault() + "'");
            Check(ui.CharacterNeedTexts[0] == "Safety 20%" && Math.Abs(ui.CharacterNeedFills[0] - 0.2f) < 1e-6f && ui.CharacterMindText.StartsWith("Mood -0.40 (uneasy)")
                && ui.CharacterMindText.Contains("Personal wealth 12.5 goods") && ui.CharacterMindText.Contains("Decisions taken " + a.Decisions + ", last in year " + w.Year),
                "synthetic: Mind text '" + ui.CharacterMindText.Replace("\n", " | ") + "', needs " + string.Join(", ", ui.CharacterNeedTexts));
            Check(ui.CharacterDecisionIds.Count > 0 && ui.CharacterDecisionIds[0] == dec.Id && ui.CharacterDecisionTexts.First().EndsWith("  [war, revenge]"),
                "synthetic: latest decision '" + ui.CharacterDecisionTexts.FirstOrDefault() + "'");
            if (ci >= 0) ui.ClickCharacterTie(ci);
            Check(ui.CharacterTitleText == Names.Character(w, c.Id), "synthetic: clicking the client opens " + ui.CharacterTitleText);
            ui.ShowCharacter(-1);

            CheckPeopleMap(app, ui, "synthetic: ");
            ui.SetMapMode(MapView.MapMode.People);
            var map = app.Map;
            var all = map.TiesShown.ToList();
            bool spouse = all.Any(t => t.Kind == MapView.TieKind.Spouse && t.A == Math.Min(a.Id, b.Id) && t.B == Math.Max(a.Id, b.Id));
            bool patron = all.Any(t => t.Kind == MapView.TieKind.Patron && t.A == a.Id && t.B == c.Id);
            bool rival = all.Any(t => t.Kind == MapView.TieKind.Rival && t.A == Math.Min(b.Id, c.Id));
            bool friend = all.Any(t => t.Kind == MapView.TieKind.Friend && t.A == Math.Min(c.Id, d.Id));
            int pi = all.FindIndex(t => t.Kind == MapView.TieKind.Patron && t.A == a.Id && t.B == c.Id);
            Check(spouse && patron && rival && friend && pi >= 0 && map.TieArrowShown(pi) && map.PersonRingColor(a.Id) == MapView.MoodColor(-0.4),
                "synthetic: People map draws the marriage (gold), patron to client with an arrow (grey), the rivalry (red) and the friendship (green); "
                + an + "'s ring shows the low mood; legend " + string.Join(", ", ui.LegendItemTexts.Where(t => t.Contains("(") && (t.StartsWith("spouses") || t.StartsWith("rivals") || t.StartsWith("friends") || t.StartsWith("patron")))));
            ui.SetMapMode(MapView.MapMode.State);
            CheckPeopleTab(app, ui);
        }
    }
}
