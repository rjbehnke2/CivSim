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
    /// <summary>The viewer check's sixth pass: wars (M10). See ViewerCheck.</summary>
    public static partial class ViewerCheck
    {
        static string Pct0(double share) { return Math.Round(100 * share, MidpointRounding.AwayFromZero).ToString("0", Inv) + "%"; }

        static Vector2 SitePos(World w, int settlementId) { var site = w.Sites[w.Settlements[settlementId - 1].SiteId - 1]; return new Vector2((float)site.X, (float)site.Y); }

        static bool TributeOwed(World w, Polity pol)
        {
            return !pol.Ended && pol.TributeTo > 0 && w.Season < pol.TributeUntil && !w.Polities[pol.TributeTo - 1].Ended;
        }

        /// <summary>Run on season by season (sampling history and checking each sample) until two wars are going on and
        /// a tribute is owed, or 150 years pass; then, if no war is going on, up to 100 more years until one is.</summary>
        static void StepToWars(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int from = w.Season, limit = w.Season + 4 * 150, limit2 = limit + 4 * 100;
            int samples = h.Count, compared = 0, mismatched = 0;
            string firstMismatch = null;
            Func<int> active = () => w.Wars.Count(x => !x.Ended);
            Func<bool> rich = () => active() >= 2 && w.Polities.Any(p => TributeOwed(w, p));
            while ((w.Season < limit && !rich()) || (w.Season < limit2 && active() == 0))
            {
                app.Clock.Step(w);
                if (h.Count == samples) continue;
                samples = h.Count;
                compared++;
                string bad = SampleMismatch(w, h);
                if (bad != null) { mismatched++; if (firstMismatch == null) firstMismatch = "year " + h.Years[h.Count - 1] + ": " + bad; }
            }
            app.StepSeasons(0);
            Check(mismatched == 0 && active() > 0, "ran on " + (w.Season - from) + " seasons to year " + w.Year + " (" + new[] { "Spring", "Summer", "Autumn", "Winter" }[World.SeasonOfYear(w.Season)]
                + "): " + active() + " wars going on, " + w.Polities.Count(p => TributeOwed(w, p)) + " tributes owed; " + compared + " more history samples checked (wars going on and each settlement's war included), "
                + mismatched + " differ" + (firstMismatch != null ? ", first " + firstMismatch : ""));
        }

        static void CheckWars(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            if (!w.Wars.Any(x => !x.Ended)) { Check(false, "a war is going on for the war checks"); return; }
            ulong hashBefore = w.StateHash();
            var p = w.Params;
            var byWar = w.Chronicle.Where(e => e.War > 0).GroupBy(e => e.War).ToDictionary(g => g.Key, g => g.ToList());

            // Core's war bookkeeping: sides at war with each other, one war per polity, counters against the chronicle.
            int bad = 0;
            string firstBad = null;
            Action<string> fail = why => { bad++; firstBad = firstBad ?? why; };
            foreach (var pol in w.Polities)
            {
                if (pol.Ended || pol.AtWar <= 0) continue;
                var war = w.Wars[pol.AtWar - 1];
                if (war.Ended || (war.Attacker != pol.Id && war.Defender != pol.Id)) fail(Names.Polity(w, pol.Id) + " AtWar " + pol.AtWar);
            }
            long battles = 0, conquests = 0, dead = 0;
            foreach (var war in w.Wars)
            {
                var evs = byWar.TryGetValue(war.Id, out var l) ? l : new List<WorldEvent>();
                int b = evs.Count(e => e.Type == WorldEventType.Battle), c = evs.Count(e => e.Type == WorldEventType.Conquest), peace = evs.Count(e => e.Type == WorldEventType.Peace);
                long d = evs.Where(e => e.Type == WorldEventType.Battle).Sum(e => e.Deaths);
                battles += b; conquests += c; dead += d;
                if (war.Battles != b || war.Conquests != c || war.AttackerDeaths + war.DefenderDeaths != d) fail("war " + war.Id + " counters " + war.Battles + "/" + b + ", " + war.Conquests + "/" + c + ", " + (war.AttackerDeaths + war.DefenderDeaths) + "/" + d);
                if (peace != (war.Ended ? 1 : 0)) fail("war " + war.Id + " has " + peace + " peace events");
                if (evs.Count == 0 || evs[0].Id != war.StartEvent || evs[0].Type != WorldEventType.WarDeclared) fail("war " + war.Id + " declaration");
                if (!war.Ended)
                {
                    var a = w.Polities[war.Attacker - 1]; var df = w.Polities[war.Defender - 1];
                    if (a.Ended || df.Ended || a.AtWar != war.Id || df.AtWar != war.Id) fail("war " + war.Id + " sides");
                }
                else if (string.IsNullOrEmpty(war.Outcome) || war.EndSeason < war.StartSeason) fail("war " + war.Id + " outcome");
            }
            var active = w.Wars.Where(x => !x.Ended).ToList();
            Check(bad == 0, "wars at year " + w.Year + ": " + w.Wars.Count + " declared, " + active.Count + " going on; " + battles + " battles, " + conquests + " conquests and " + dead
                + " battle deaths agree with the chronicle; sides, one war per polity, one peace per ended war (" + string.Join(", ", w.Wars.Where(x => x.Ended).GroupBy(x => x.Outcome).Select(g => g.Key + " " + g.Count()))
                + "); " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : ""));

            // Levies and weariness from the season just stepped.
            int last = w.Season - 1, levied = 0, weary = 0, levyBad = 0;
            bool endedNow = w.Wars.Any(x => x.Ended && x.EndSeason == last);
            foreach (var s in w.Settlements.Where(s => s.Alive))
            {
                var pol = StandingOf(w, s);
                var war = pol != null && pol.AtWar > 0 ? w.Wars[pol.AtWar - 1] : null;
                if (s.Levy != 0 && s.Levy != p.LevyShare) levyBad++;
                if (s.Levy > 0) { levied++; if (war == null && !endedNow) levyBad++; }
                if (war != null)
                {
                    weary++;
                    double years = (last - war.StartSeason) / 4.0;
                    if (s.WarBurden != p.WarGrievance * (1 + years / p.WarWearyYears)) levyBad++;
                }
                else if (s.WarBurden != 0 && !endedNow) levyBad++;
            }
            Check(levyBad == 0 && weary > 0, "levies and weariness: " + levied + " settlements levy " + Pct0(p.LevyShare) + " of farmers, all in polities at war; " + weary
                + " settlements at war carry the weariness of their war's age (" + levyBad + " wrong)");

            CheckWarMap(app, ui, active);
            CheckWarSection(app, ui);
            CheckWarTab(app, ui, active);
            CheckPolityRelations(app, ui);
            CheckWarHistory(app, ui);

            var x = ui.Story;
            int poorly = 0;
            var types = new[] { WorldEventType.WarDeclared, WorldEventType.Battle, WorldEventType.Conquest, WorldEventType.Peace, WorldEventType.General };
            var warEvents = w.Chronicle.Where(e => e.War > 0 || types.Contains(e.Type)).ToList();
            foreach (var e in warEvents) { string t = EventText.Sentence(x, e, -1); if (string.IsNullOrEmpty(t) || RawId.IsMatch(t)) poorly++; }
            Check(poorly == 0 && warEvents.Count > 0, "all " + warEvents.Count + " war events read as sentences with names (" + poorly + " not)");
            Check(w.StateHash() == hashBefore, "the war views change no state (hash " + hashBefore.ToString("x16") + " before and after)");
        }

        /// <summary>The front line's start as the viewer should pick it, computed here independently.</summary>
        static int ExpectedFrontSource(World w, War war)
        {
            var front = w.Settlements[war.Front - 1];
            var linked = new HashSet<int>(Links.Neighbours(w, front).Select(t => t.Item1.Id));
            var cands = w.Settlements.Where(s => s.Alive && s.Id != front.Id && s.PolityId == war.Attacker).ToList();
            if (cands.Count == 0) return 0;
            var fp = SitePos(w, front.Id);
            Func<Settlement, double> dist = s => { var q = w.Sites[s.SiteId - 1]; double dx = q.X - w.Sites[front.SiteId - 1].X, dy = q.Y - w.Sites[front.SiteId - 1].Y; return dx * dx + dy * dy; };
            return cands.OrderBy(s => linked.Contains(s.Id) ? 0 : 1).ThenBy(dist).ThenBy(s => s.Id).First().Id;
        }

        static void CheckWarMap(ViewerApp app, ViewerUI ui, List<War> active)
        {
            var w = app.World;
            var map = app.Map;
            ui.SetMapMode(MapView.MapMode.Wars);
            int discBad = 0, rings = 0, ringBad = 0, atWarDiscs = 0;
            var fronts = new Dictionary<int, War>();
            foreach (var war in active) if (war.Front > 0 && w.Settlements[war.Front - 1].Alive) fronts[w.Settlements[war.Front - 1].SiteId - 1] = war;
            int since = w.Season - 4 * MapView.RecentConquestYears;
            var recent = new HashSet<int>(w.Chronicle.Where(e => e.Type == WorldEventType.Conquest && e.Season >= since && e.Settlement > 0 && w.Settlements[e.Settlement - 1].Alive).Select(e => e.Settlement));
            int frontBad = 0, lineBad = 0, linkedLines = 0, conqBad = 0, tributes = 0, tribBad = 0;
            string firstLine = null;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                var pol = StandingOf(w, s);
                bool atWar = pol != null && pol.AtWar > 0;
                if (s != null)
                {
                    var full = MapView.PolityColor(pol != null ? pol.Id : 0);
                    var want = atWar ? full : Color.Lerp(full, MapView.MuteColor, MapView.MuteAmount);
                    if (map.SitesRoot.GetChild(i).GetComponent<SpriteRenderer>().color != want) discBad++;
                    if (atWar) atWarDiscs++;
                }
                if (map.WarRingShown(i)) rings++;
                if (map.WarRingShown(i) != atWar) ringBad++;
                else if (atWar)
                {
                    var war = w.Wars[pol.AtWar - 1];
                    if (map.WarRingWar(i) != war.Id || map.WarRingColor(i) != (pol.Id == war.Attacker ? MapView.AttackerColor : MapView.DefenderColor)) ringBad++;
                }
                bool isFront = fronts.ContainsKey(i);
                if (map.FrontMarkerShown(i) != isFront) frontBad++;
                if (isFront)
                {
                    var war = fronts[i];
                    int src = ExpectedFrontSource(w, war);
                    if (map.FrontLineShown(i) != (src > 0) || map.FrontLineFrom(i) != src) { lineBad++; firstLine = firstLine ?? "front " + war.Front + ": from " + map.FrontLineFrom(i) + " vs " + src; }
                    else if (src > 0)
                    {
                        Vector2 a = SitePos(w, src), b = SitePos(w, war.Front);
                        if (Math.Abs(map.FrontLineLength(i) - (b - a).magnitude) > 1e-4f || (map.FrontLineCentre(i) - (a + b) * 0.5f).magnitude > 1e-4f) lineBad++;
                        if (Links.Neighbours(w, w.Settlements[war.Front - 1]).Any(t => t.Item1.Id == src)) linkedLines++;
                    }
                }
                else if (map.FrontLineShown(i)) lineBad++;
                if (map.ConquestMarkerShown(i) != (s != null && recent.Contains(s.Id))) conqBad++;
                bool pays = pol != null && pol.Capital == s.Id && TributeOwed(w, pol);
                if (pays) tributes++;
                if (map.TributeLineShown(i) != pays) tribBad++;
                else if (pays)
                {
                    var to = w.Polities[pol.TributeTo - 1];
                    float len = (SitePos(w, to.Capital) - SitePos(w, s.Id)).magnitude;
                    if (map.TributeLineTo(i) != to.Id || Math.Abs(map.TributeLineLength(i) - len) > 1e-4f || map.TributeDashCount(i) != MapView.TributeDashes) tribBad++;
                }
            }
            bool layers = new[] { map.WarRingsRoot, map.FrontsRoot, map.FrontLinesRoot, map.ConquestsRoot, map.TributesRoot }.All(t => t != null && t.childCount == w.Sites.Count);
            Check(discBad == 0 && ringBad == 0 && layers && atWarDiscs > 0,
                "Wars map: " + atWarDiscs + " settlements of polities at war in their polity's full colour, the rest muted (" + discBad + " wrong); " + rings
                + " side rings, attackers red and defenders blue (" + ringBad + " wrong); one object per site in each war layer: " + layers);
            Check(frontBad == 0 && lineBad == 0 && fronts.Count > 0, "fronts: crosses on the " + fronts.Count + " fronts of wars going on (" + frontBad + " wrong), each with a line from the nearest attacking member ("
                + linkedLines + " of them linked to the front; " + lineBad + " wrong" + (firstLine != null ? ", first " + firstLine : "") + ")");
            Check(conqBad == 0 && tribBad == 0, "conquest triangles on the " + recent.Count + " live settlements conquered in the last " + MapView.RecentConquestYears + " years (" + conqBad + " wrong); dashed tribute lines from the "
                + tributes + " capitals paying tribute to their receivers' capitals (" + tribBad + " wrong)");
            int rival = Enumerable.Range(0, w.Edges.Count).Count(i => map.RivalryLineShown(i));
            int caps = Enumerable.Range(0, w.Sites.Count).Count(i => map.CapitalMarkerShown(i));
            Check(rival == 0 && caps == w.Polities.Count(q => !q.Ended), "Wars mode hides rivalry lines (" + rival + " shown) and shows the " + caps + " capitals");

            // Legend: markers, then the wars going on (newest first).
            var order = active.OrderByDescending(q => q.StartSeason).ThenByDescending(q => q.Id).ToList();
            var legend = ui.LegendItemTexts.ToList();
            bool legendOk = ui.LegendWars.SequenceEqual(order.Take(ViewerUI.LegendWarCount).Select(q => q.Id))
                && order.Take(ViewerUI.LegendWarCount).All(q => legend.Contains(CapS(Names.War(w, q.Id)) + " (since year " + World.YearOf(q.StartSeason) + ", " + q.Battles
                    + (q.Battles == 1 ? " battle" : " battles") + ", score " + Sg(q.Score) + ")"))
                && legend.Contains("conquered in the last " + MapView.RecentConquestYears + " years (" + recent.Count + ")")
                && legend.Contains("tribute, payer to receiver (" + w.Polities.Count(q => TributeOwed(w, q)) + ")") && ui.LegendText.Contains("at war");
            Check(legendOk, "Wars legend: '" + ui.LegendText + "' " + string.Join(", ", legend));
            CheckMap(app, "in wars mode");
            ui.SetMapMode(MapView.MapMode.State);
            bool hidden = Enumerable.Range(0, w.Sites.Count).All(i => !map.WarRingShown(i) && !map.FrontMarkerShown(i) && !map.FrontLineShown(i) && !map.ConquestMarkerShown(i) && !map.TributeLineShown(i));
            Check(hidden, "war layers are hidden outside Wars mode when no war is selected");
        }

        static void CheckWarSection(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var x = ui.Story;
            int bad = 0, atWar = 0, peace = 0, withBattles = 0;
            string firstBad = null;
            Settlement show = null;
            foreach (var s in w.Settlements.Where(s => s.Alive))
            {
                app.Select(s.Id);
                var pol = StandingOf(w, s);
                var war = pol != null && pol.AtWar > 0 ? w.Wars[pol.AtWar - 1] : null;
                var why = new List<string>();
                string text = ui.SettlementWarText;
                var want = new List<string>();
                if (war == null)
                {
                    peace++;
                    if (ui.WarShown != 0 || ui.WarGeneralShown != -1 || !text.StartsWith("At peace")) why.Add("peace '" + text + "'");
                }
                else
                {
                    atWar++;
                    bool att = war.Attacker == pol.Id;
                    want.Add("Side: " + (att ? "attacker" : "defender") + ", against " + Names.Polity(w, att ? war.Defender : war.Attacker));
                    want.Add("Cause: " + war.Cause + "; began year " + World.YearOf(war.StartSeason));
                    want.Add("Score " + Sg(war.Score));
                    want.Add("Battles " + war.Battles + ", conquests " + war.Conquests + "; dead: attackers " + war.AttackerDeaths.ToString("N0", Inv) + ", defenders " + war.DefenderDeaths.ToString("N0", Inv));
                    want.Add(war.Front == s.Id ? "Front: here" : war.Front > 0 ? "Front: " + Names.Settlement(w, war.Front) : "Front: none yet");
                    want.Add("Levy this season: " + (s.Levy > 0 ? Pct0(s.Levy) + " of farmers" : "none"));
                    want.Add("War weariness here: +" + s.WarBurden.ToString("0.0000", Inv));
                    if (ui.WarShown != war.Id || ui.WarButtonText != CapS(Names.War(w, war.Id))) why.Add("button '" + ui.WarButtonText + "'");
                    int g = att ? war.AttackerGeneral : war.DefenderGeneral;
                    if (g > 0 ? ui.WarGeneralShown != g || !ui.WarGeneralText.Contains(Names.Character(w, g)) : ui.WarGeneralShown != -1) why.Add("general " + ui.WarGeneralShown + " vs " + g);
                    if (show == null || FrontScore(w, s) > FrontScore(w, show)) show = s;
                }
                if (pol != null && TributeOwed(w, pol)) want.Add("Pays tribute to " + Names.Polity(w, pol.TributeTo) + " until year " + World.YearOf(pol.TributeUntil));
                if (pol != null) foreach (var q in w.Polities.Where(q => q.TributeTo == (pol?.Id ?? -1) && TributeOwed(w, q))) want.Add("Receives tribute from " + Names.Polity(w, q.Id) + " until year " + World.YearOf(q.TributeUntil));
                var missing = want.Where(t => !text.Contains(t)).ToList();
                if (missing.Count > 0) why.Add("missing [" + string.Join("; ", missing) + "]");

                var here = w.Chronicle.Where(e => e.Settlement == s.Id && (e.Type == WorldEventType.Battle || e.Type == WorldEventType.Conquest)).OrderByDescending(e => e.Id).ToList();
                var expect = here.Take(ViewerUI.SettlementBattlesShown).ToList();
                var rows = ui.SettlementBattleTexts.ToList();
                if (here.Count > 0) withBattles++;
                if (!ui.SettlementBattleIds.SequenceEqual(expect.Select(e => e.Id)) || rows.Count != expect.Count
                    || expect.Select((e, i) => rows[i] == "Y" + World.YearOf(e.Season) + "  " + EventText.Sentence(x, e, s.Id) && !RawId.IsMatch(rows[i])).Any(b => !b)) why.Add("battle rows");
                if (why.Count > 0) { bad++; firstBad = firstBad ?? Names.Settlement(w, s.Id) + ": " + string.Join("; ", why); }
            }
            Check(bad == 0 && atWar > 0, "War section of " + (atWar + peace) + " settlements matches Core (" + atWar + " at war, " + peace + " at peace, " + withBattles
                + " with battles or conquests listed): war, side, enemy, cause, score, battles, deaths, front, levy, weariness, general and tribute; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : ""));
            if (show == null) return;

            // The showcase: a front if one is selected above, else the first settlement at war.
            app.Select(show.Id);
            var sp = StandingOf(w, show);
            var sw = w.Wars[sp.AtWar - 1];
            Debug.Log("[CivSim] viewer check: war section of " + Names.Settlement(w, show.Id) + ": " + ui.WarButtonText + " | " + ui.SettlementWarText.Replace("\n", " | ") + " | " + ui.WarGeneralText
                + " | " + string.Join(" | ", ui.SettlementBattleTexts));
            if (ui.WarGeneralShown > 0)
            {
                int g = ui.WarGeneralShown;
                ui.ClickWarGeneral();
                Check(ui.CharacterTitleText == Names.Character(w, g) && w.CharacterById(g).Role == CharacterRole.General, "clicking the side's general opens " + ui.CharacterTitleText + "'s biography (role General)");
                ui.ShowCharacter(-1);
            }
            if (ui.SettlementBattleIds.Count > 0)
            {
                ulong ev = ui.SettlementBattleIds[0];
                ui.ClickSettlementBattle(0);
                Check(ui.WhyVisible && ui.WhyEventId == ev && ui.WhyText == Explain.Why(x, ev), "clicking the latest battle here opens its Why?: '" + ui.WhyTitleText + "'");
                ui.CloseWhy();
            }
            ui.ClickWarButton();
            Check(ui.CurrentTab == ViewerUI.Tab.Wars && ui.SelectedWar == sw.Id && ui.WarDetailVisible && ui.WarDetailTitle == CapS(Names.War(w, sw.Id)) && app.Map.HighlightWar == sw.Id,
                "clicking the war's name opens " + ui.WarDetailTitle + " in the Wars tab and rings its sides on the map");
            ui.CloseWar();
            Check(!ui.WarDetailVisible && app.Map.HighlightWar == 0 && Enumerable.Range(0, w.Sites.Count).All(i => !app.Map.WarRingShown(i)), "Close hides the war detail and clears the rings");
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        /// <summary>2 for the front of an active war, 1 for another settlement at war, 0 otherwise.</summary>
        static int FrontScore(World w, Settlement s)
        {
            var pol = StandingOf(w, s);
            if (pol == null || pol.AtWar <= 0) return 0;
            return w.Wars[pol.AtWar - 1].Front == s.Id ? 2 : 1;
        }

        static void CheckWarHighlight(ViewerApp app, War war, string what)
        {
            var w = app.World;
            var map = app.Map;
            int rings = 0, wrong = 0;
            for (int i = 0; i < w.Sites.Count; i++)
            {
                var s = MapView.SettlementAt(w, w.Sites[i]);
                var pol = StandingOf(w, s);
                bool side = pol != null && (pol.Id == war.Attacker || pol.Id == war.Defender);
                if (map.WarRingShown(i)) rings++;
                if (map.WarRingShown(i) != side || (side && (map.WarRingWar(i) != war.Id || map.WarRingColor(i) != (pol.Id == war.Attacker ? MapView.AttackerColor : MapView.DefenderColor)))) wrong++;
                bool front = !war.Ended && s != null && war.Front == s.Id;
                if (map.FrontMarkerShown(i) != front) wrong++;
                if (map.ConquestMarkerShown(i) || map.TributeLineShown(i)) wrong++;
            }
            Check(wrong == 0 && rings > 0, what + ": " + rings + " rings on both sides' live members (attackers red, defenders blue)" + (war.Ended ? "" : " and its front marked") + " in State mode; " + wrong + " wrong");
        }

        static void CheckWarTab(ViewerApp app, ViewerUI ui, List<War> active)
        {
            var w = app.World;
            var x = ui.Story;
            ui.SelectTab(ViewerUI.Tab.Wars);
            var order = active.OrderByDescending(q => q.StartSeason).ThenByDescending(q => q.Id)
                .Concat(w.Wars.Where(q => q.Ended).OrderByDescending(q => q.EndSeason).ThenByDescending(q => q.Id).Take(ViewerUI.EndedWarsShown)).ToList();
            var texts = ui.WarTabTexts.ToList();
            int bad = 0;
            string firstBad = null;
            for (int i = 0; i < order.Count && i < texts.Count; i++)
            {
                var war = order[i];
                var want = new List<string>
                {
                    CapS(Names.War(w, war.Id)),
                    "Cause: " + war.Cause + ", " + (war.Ended ? "years " + World.YearOf(war.StartSeason) + "-" + World.YearOf(war.EndSeason) : "since year " + World.YearOf(war.StartSeason)),
                    "Battles " + war.Battles + ", conquests " + war.Conquests + "; dead: attackers " + war.AttackerDeaths.ToString("N0", Inv) + ", defenders " + war.DefenderDeaths.ToString("N0", Inv),
                    war.Ended ? "Outcome: " + war.Outcome + (war.Winner > 0 ? ", won by " + Names.Polity(w, war.Winner) : ", no winner") : "Going on: score " + Sg(war.Score),
                };
                var missing = want.Where(t => !texts[i].Contains(t)).ToList();
                if (missing.Count > 0 || RawId.IsMatch(texts[i])) { bad++; firstBad = firstBad ?? war.Id + ": missing [" + string.Join("; ", missing) + "]"; }
            }
            Check(ui.WarTabIds.SequenceEqual(order.Select(q => q.Id)) && texts.Count == order.Count && bad == 0,
                "Wars tab lists " + active.Count + " wars going on (newest first), then " + Math.Min(ViewerUI.EndedWarsShown, w.Wars.Count(q => q.Ended)) + " of " + w.Wars.Count(q => q.Ended)
                + " ended, with cause, years, battles, conquests, deaths each side, outcome and winner; " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : "")
                + "; top: '" + (texts.Count > 0 ? texts[0].Replace("\n", " | ") : "-") + "'");
            long dead = w.Wars.Sum(q => q.AttackerDeaths + q.DefenderDeaths);
            Check(ui.WarHeaderText.StartsWith(active.Count + (active.Count == 1 ? " war" : " wars") + " going on, " + w.Wars.Count(q => q.Ended) + " ended; " + w.Wars.Sum(q => q.Battles).ToString("N0", Inv) + " battles, "
                + w.Wars.Sum(q => q.Conquests).ToString("N0", Inv) + " settlements conquered, " + dead.ToString("N0", Inv) + " killed in battle"), "Wars tab header: '" + ui.WarHeaderText + "'");

            // The active war with the most battles: its detail view and map highlight.
            int row = Enumerable.Range(0, active.Count).OrderByDescending(i => order[i].Battles).ThenBy(i => i).First();
            var pick = order[row];
            ui.ClickWarRow(row);
            CheckWarHighlight(app, pick, "clicking " + Names.War(w, pick.Id));
            var evs = w.Chronicle.Where(e => e.War == pick.Id).OrderByDescending(e => e.Id).ToList();
            var expect = evs.Take(ViewerUI.WarEventsShown).ToList();
            var evTexts = ui.WarEventTexts.ToList();
            var seasons = new[] { "Spring", "Summer", "Autumn", "Winter" };
            bool evOk = ui.WarEventIds.SequenceEqual(expect.Select(e => e.Id)) && evTexts.Count == expect.Count
                && expect.Select((e, i) => evTexts[i] == "Y" + World.YearOf(e.Season) + " " + seasons[World.SeasonOfYear(e.Season)] + "  " + EventText.Sentence(x, e, -1) && !RawId.IsMatch(evTexts[i])).All(b => b);
            var sides = ui.WarSideTexts.ToList();
            Func<int, bool, bool> sideOk = (id, att) =>
            {
                var pol = w.Polities[id - 1];
                string t = sides[att ? 0 : 1];
                return t.StartsWith((att ? "Attacker: " : "Defender: ") + CapS(Names.Polity(w, id)))
                    && (pol.Ended ? t.Contains("fell year " + World.YearOf(pol.EndSeason)) : t.Contains(pol.Members.Count(m => w.Settlements[m - 1].Alive) + (pol.Members.Count(m => w.Settlements[m - 1].Alive) == 1 ? " member" : " members") + ", strength " + N0(WarSystem.Strength(w, pol)) + " now"));
            };
            var gens = new[] { pick.AttackerGeneral, pick.DefenderGeneral }.Where(g => g > 0).ToList();
            var genTexts = ui.WarGeneralTexts.ToList();
            bool genOk = ui.WarGeneralIds.SequenceEqual(gens) && gens.Select((g, i) => genTexts[i].Contains(Names.Character(w, g))).All(b => b);
            Check(ui.WarDetailVisible && ui.SelectedWar == pick.Id && ui.WarDetailTitle == CapS(Names.War(w, pick.Id)) && ui.WarSideIds.SequenceEqual(new[] { pick.Attacker, pick.Defender })
                  && sides.Count == 2 && sideOk(pick.Attacker, true) && sideOk(pick.Defender, false) && genOk && evOk,
                "detail view of " + ui.WarDetailTitle + ": sides with strength now ('" + string.Join("' / '", sides) + "'), " + gens.Count + " generals, the newest " + expect.Count + " of " + evs.Count
                + " events of the war (" + string.Join(", ", evs.GroupBy(e => e.Type).Select(g => g.Key + " " + g.Count())) + ")");
            var legend = ui.LegendItemTexts.ToList();
            Check(legend.Contains("attackers: " + Names.Polity(w, pick.Attacker) + " (" + ViewerUI.LiveMembers(w, pick.Attacker) + ")")
                  && legend.Contains("defenders: " + Names.Polity(w, pick.Defender) + " (" + ViewerUI.LiveMembers(w, pick.Defender) + ")"), "legend while a war is selected: " + string.Join(", ", legend));
            if (gens.Count > 0)
            {
                ui.ClickWarGeneralRow(0);
                Check(ui.CharacterTitleText == Names.Character(w, gens[0]) && ui.CharacterText.EndsWith(Biography.Of(x, gens[0]).TrimEnd()), "clicking a general opens " + ui.CharacterTitleText + "'s biography");
                ui.ShowCharacter(-1);
            }
            if (ui.WarEventIds.Count > 0)
            {
                int k = ui.WarEventIds.Count - 1;
                ulong ev = ui.WarEventIds[k];
                ui.ClickWarEvent(k);
                Check(ui.WhyVisible && ui.WhyEventId == ev && ui.WhyText == Explain.Why(x, ev), "clicking a row of the war's chronicle opens its Why?: '" + ui.WhyTitleText + "'");
                ui.CloseWhy();
            }
            // The defender's polity, and back to the war from its detail view.
            ui.ClickWarSide(1);
            bool polOk = ui.CurrentTab == ViewerUI.Tab.Polities && ui.SelectedPolity == pick.Defender && ui.PolityWarShown == pick.Id
                && ui.PolityDetailText.Contains("At war: " + Names.War(w, pick.Id) + ", as the defender since year " + World.YearOf(pick.StartSeason) + "; score " + Sg(pick.Score));
            ui.ClickPolityWar();
            Check(polOk && ui.CurrentTab == ViewerUI.Tab.Wars && ui.SelectedWar == pick.Id && ui.SelectedPolity == pick.Defender,
                "clicking the defender opens " + Names.Polity(w, pick.Defender) + " (its detail names the war), and its war row opens the war again");
            ui.ClosePolity();
            int again = ui.WarTabIds.ToList().IndexOf(pick.Id);
            ui.ClickWarRow(again);
            Check(ui.SelectedWar == 0 && !ui.WarDetailVisible && Enumerable.Range(0, w.Sites.Count).All(i => !app.Map.WarRingShown(i) && !app.Map.FrontMarkerShown(i)),
                "clicking the war again closes the detail and clears the rings and front");

            // An ended war: outcome in the detail, both sides' remaining members ringed.
            int endedRow = order.FindIndex(q => q.Ended && (LiveIn(w, q.Attacker) || LiveIn(w, q.Defender)));
            if (endedRow >= 0)
            {
                var war = order[endedRow];
                ui.ClickWarRow(endedRow);
                Check(ui.WarDetailText.Contains("Outcome: " + war.Outcome) && ui.WarEventIds.Count > 0 && x.Event(ui.WarEventIds[0]).Type == WorldEventType.Peace
                      && (war.Winner <= 0 || ui.WarSideTexts.Any(t => t.EndsWith("; the winner"))), "an ended war (" + Names.War(w, war.Id) + "): outcome '" + war.Outcome + "', newest event its peace");
                CheckWarHighlight(app, war, "the ended war selected");
                ui.CloseWar();
            }
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }

        static bool LiveIn(World w, int polityId)
        {
            var pol = w.Polities[polityId - 1];
            return !pol.Ended && pol.Members.Any(m => w.Settlements[m - 1].Alive);
        }

        static void CheckPolityRelations(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            ui.SelectTab(ViewerUI.Tab.Polities);
            int bad = 0, atWar = 0, tribute = 0, enmity = 0, truces = 0;
            string firstBad = null;
            foreach (var pol in w.Polities.Where(q => !q.Ended))
            {
                ui.SelectPolity(pol.Id);
                string t = ui.PolityDetailText;
                var want = new List<string>();
                var war = pol.AtWar > 0 ? w.Wars[pol.AtWar - 1] : null;
                if (war != null) { atWar++; want.Add("At war: " + Names.War(w, war.Id) + ", as the " + (war.Attacker == pol.Id ? "attacker" : "defender")); }
                else want.Add("At peace");
                if (TributeOwed(w, pol)) { tribute++; want.Add("Pays tribute to " + Names.Polity(w, pol.TributeTo) + " until year " + World.YearOf(pol.TributeUntil)); }
                foreach (var q in w.Polities.Where(q => q.TributeTo == pol.Id && TributeOwed(w, q))) want.Add("Receives tribute from " + Names.Polity(w, q.Id) + " until year " + World.YearOf(q.TributeUntil));
                foreach (var kv in w.Truces)
                {
                    int lo = (int)(kv.Key / 1_000_000), hi = (int)(kv.Key % 1_000_000);
                    if ((lo == pol.Id || hi == pol.Id) && w.Season < kv.Value) { truces++; want.Add(Names.Polity(w, lo == pol.Id ? hi : lo) + " until year " + World.YearOf(kv.Value)); }
                }
                var holds = w.Enmity.Where(kv => kv.Key / 1_000_000 == pol.Id).ToList();
                var held = w.Enmity.Where(kv => kv.Key % 1_000_000 == pol.Id).ToList();
                enmity += holds.Count;
                string holdsLine = t.Split('\n').FirstOrDefault(l => l.StartsWith("Enmity it holds: ")) ?? "";
                string heldLine = t.Split('\n').FirstOrDefault(l => l.StartsWith("Enmity held against it: ")) ?? "";
                bool enmOk = holds.All(kv => holdsLine.Contains(Names.Polity(w, (int)(kv.Key % 1_000_000)) + " " + kv.Value.ToString("0.00", Inv)))
                    && held.All(kv => heldLine.Contains(Names.Polity(w, (int)(kv.Key / 1_000_000)) + " " + kv.Value.ToString("0.00", Inv)))
                    && (holds.Count > 0) == (holdsLine.Length > 0) && (held.Count > 0) == (heldLine.Length > 0) && (holds.Count + held.Count == 0) == t.Contains("No enmities.");
                var missing = want.Where(s => !t.Contains(s)).ToList();
                if (missing.Count > 0 || !enmOk || ui.PolityWarShown != (war != null ? war.Id : 0)) { bad++; firstBad = firstBad ?? Names.Polity(w, pol.Id) + ": missing [" + string.Join("; ", missing) + "] enmity " + enmOk; }
            }
            ui.ClosePolity();
            ui.SelectTab(ViewerUI.Tab.Chronicle);
            Check(bad == 0, "polity detail of " + w.Polities.Count(q => !q.Ended) + " standing polities shows war or peace (" + atWar + " at war), tribute (" + tribute + " paying), truces ("
                + truces + " in force) and enmities (" + enmity + " held, values as World.Enmity); " + bad + " wrong" + (firstBad != null ? ", first " + firstBad : ""));
        }

        static void CheckWarHistory(ViewerApp app, ViewerUI ui)
        {
            var w = app.World;
            var h = app.History;
            int n = h.Count;
            bool lengths = h.Stride == 1 && new[] { h.WarsActive, h.Battles, h.Conquests, h.BattleDeaths }.All(l => l.Count == n)
                && h.SettlementWar.Count == w.Settlements.Count && h.SettlementWar.Values.All(l => l.Count == n) && h.SettlementConquests.Values.All(l => l.Count == n);
            var battleYear = w.Chronicle.Where(e => e.Type == WorldEventType.Battle).GroupBy(e => World.YearOf(e.Season)).ToDictionary(g => g.Key, g => (n: g.Count(), dead: g.Sum(e => e.Deaths)));
            var conqYear = w.Chronicle.Where(e => e.Type == WorldEventType.Conquest).GroupBy(e => World.YearOf(e.Season)).ToDictionary(g => g.Key, g => g.Count());
            var conqAt = w.Chronicle.Where(e => e.Type == WorldEventType.Conquest).GroupBy(e => (e.Settlement, World.YearOf(e.Season))).ToDictionary(g => g.Key, g => g.Count());
            int wrong = 0, sWrong = 0;
            long b = 0, c = 0, d = 0;
            for (int i = 0; i < n; i++)
            {
                int y = h.Years[i];
                var bw = battleYear.TryGetValue(y, out var v) ? v : (n: 0, dead: 0L);
                int cw = conqYear.TryGetValue(y, out int k) ? k : 0;
                if (h.Battles[i] != bw.n || h.Conquests[i] != cw || h.BattleDeaths[i] != bw.dead) wrong++;
                b += bw.n; c += cw; d += bw.dead;
                foreach (var s in w.Settlements)
                {
                    float got = h.SettlementConquests[s.Id][i];
                    int want = conqAt.TryGetValue((s.Id, y), out int m) ? m : 0;
                    if (float.IsNaN(got) ? want != 0 : got != want) sWrong++;
                }
            }
            Check(lengths && wrong == 0 && sWrong == 0 && b > 0, "war history: " + n + " samples; battles, conquests and battle deaths per year match the chronicle (" + b + " battles, " + c + " conquests, "
                + d + " dead; " + wrong + " years wrong), and so do each settlement's conquests per year (" + sWrong + " wrong)");

            // Charts: the settlement conquered most often, its strip at the latest year it was taken.
            var taken = conqAt.Where(kv => kv.Key.Item2 >= h.StartYear && kv.Key.Item2 <= h.Years[n - 1] && w.Settlements[kv.Key.Item1 - 1].Alive).GroupBy(kv => kv.Key.Item1)
                .OrderByDescending(g => g.Sum(kv => kv.Value)).ThenBy(g => g.Key).FirstOrDefault();
            int last = n - 1;
            int busy = Enumerable.Range(0, n).OrderByDescending(i => h.Battles[i]).ThenBy(i => i).First();
            if (taken != null) app.Select(taken.Key);
            ui.SelectTab(ViewerUI.Tab.History);
            ui.WarsChart.SetHover(last); ui.BattlesChart.SetHover(busy); ui.BattleDeathsChart.SetHover(busy);
            string wr = ui.WarsChart.ReadoutText, br = ui.BattlesChart.ReadoutText, dr = ui.BattleDeathsChart.ReadoutText;
            bool chartsOk = wr == "Y" + h.Years[last] + ": wars " + h.WarsActive[last].ToString("N0", Inv)
                && br == "Y" + h.Years[busy] + ": battles " + h.Battles[busy].ToString("N0", Inv) + ", conquests " + h.Conquests[busy].ToString("N0", Inv)
                && dr == "Y" + h.Years[busy] + ": dead " + h.BattleDeaths[busy].ToString("N0", Inv);
            string strip = "-";
            bool stripOk = true;
            if (taken != null)
            {
                int y = taken.Max(kv => kv.Key.Item2);
                int i = h.Years.IndexOf(y);
                ui.SettlementWarChart.SetHover(i);
                strip = ui.SettlementWarChart.ReadoutText;
                stripOk = ui.SettlementWarChart.IsStrip && ui.SettlementWarChart.SampleCount == n && i >= 0 && strip.StartsWith("Y" + y + ": conquered")
                    && ViewerUI.WarStripColor(h.SettlementWar[taken.Key][i], h.SettlementConquests[taken.Key][i], h.SettlementPopulation[taken.Key][i]) == ViewerUI.StripConquestColor;
            }
            Check(chartsOk && stripOk, "war charts: '" + wr + "', '" + br + "', '" + dr + "'" + (taken != null ? ", " + Names.Settlement(w, taken.Key) + "'s war strip '" + strip + "'" : ""));
            ui.SelectTab(ViewerUI.Tab.Chronicle);
        }
    }
}
