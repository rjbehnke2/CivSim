using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Editor
{
    /// <summary>
    /// Every skin there is (Skins.All): it is whole (its palette, its style sheet with every colour the shared sheets ask
    /// for), its words can be read, its sounds are its own, and it can be put on and taken off again and again with
    /// nothing changed but the look and nothing left behind. What a skin still has in common with another is only noted
    /// while it says it is Unfinished. The rest of the check runs in the skin given by -kleioSkin (the default without).
    /// </summary>
    public static partial class ViewerCheck
    {
        /// <summary>A print of each sound, by "(skin) (sound)" (CheckSynth).</summary>
        static readonly Dictionary<string, string> soundPrints = new Dictionary<string, string>();
        static readonly Regex TokenUse = new Regex(@"var\(--k-([\w-]+)\)"), TokenSet = new Regex(@"--k-([\w-]+):\s*([^;]+);"), Rgb = new Regex(@"rgba?\(([^)]*)\)");

        static string Print(float[] d)
        {
            ulong h = 14695981039346656037UL;
            foreach (float v in d) h = (h ^ (ulong)(uint)Mathf.RoundToInt(v * 8192)) * 1099511628211UL;
            return d.Length + ":" + h.ToString("x16");
        }

        /// <summary>A color over another, and the contrast of two (WCAG: 4.5 for text, 3 for large text and marks).</summary>
        static Color Over(Color c, Color under) { return new Color(Mathf.Lerp(under.r, c.r, c.a), Mathf.Lerp(under.g, c.g, c.a), Mathf.Lerp(under.b, c.b, c.a)); }
        static float Contrast(Color a, Color b)
        {
            Func<Color, float> lum = c => { var l = c.linear; return 0.2126f * l.r + 0.7152f * l.g + 0.0722f * l.b; };
            float x = lum(a), y = lum(b);
            return (Mathf.Max(x, y) + 0.05f) / (Mathf.Min(x, y) + 0.05f);
        }

        static void CheckSkins(ViewerApp app, ViewerUI ui)
        {
            Check(Skins.All.Count >= 3 && Skins.Default.Id == "atlas" && Skins.All.Select(s => s.Id).Distinct().Count() == Skins.All.Count && Skins.All.All(s => Skins.Find(s.Id.ToUpperInvariant()) == s) && Skins.Find("none") == null,
                "skins: " + string.Join(", ", Skins.All.Select(s => s.Name + (s.Unfinished ? " (unfinished)" : ""))) + "; the default is " + Skins.Default.Name);
            var asked = new HashSet<string>();
            foreach (var f in new[] { "Viewer.uss", "ViewerTheme.tss" })
            {
                string shared = File.ReadAllText("Assets/CivSim/UI/" + f);
                foreach (Match m in TokenUse.Matches(shared)) asked.Add(m.Groups[1].Value);
                var own = Rgb.Matches(shared).Cast<Match>().Select(m => m.Value).Where(v => v != "rgba(0, 0, 0, 0)").Distinct().ToList();
                Check(own.Count == 0, "skins: " + f + " has no colours of its own" + (own.Count > 0 ? ": " + string.Join(" ", own) : ""));
            }
            foreach (var s in Skins.All) { CheckPalette(s); CheckSheet(s, asked); }
            CheckOwnSounds();
            CheckAtlas(ui);
            CheckVase(app);
            CheckSwitching(app, ui);
        }

        static void CheckPalette(Skin s)
        {
            var sizes = new Dictionary<string, int> { { "TechStops", 4 }, { "SoilStops", 3 }, { "TradeStops", 4 }, { "ResourceStops", 3 }, { "Commodities", 5 }, { "Roles", 9 }, { "MoodStops", 3 }, { "PeopleStops", 2 }, { "Categories", 6 }, { "Cues", 11 }, { "Events", 4 }, { "Decisions", 4 } };
            var p = s.Palette; var missing = new List<string>();
            foreach (var f in typeof(SkinPalette).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var v = f.GetValue(p);
                bool there = v is Color c ? c.a > 0 : v is Color[] many ? many.Length == sizes[f.Name] && many.All(x => x.a > 0) : v is Func<int, Color> pick && Enumerable.Range(1, 40).All(i => pick(i).a > 0);
                if (!there) missing.Add(f.Name);
            }
            // Ids are given out in order, so realms and faiths alive together are mostly near in number.
            int alike = Enumerable.Range(1, 60).Count(i => p.Polity(i) == p.Polity(i + 1) || p.Faith(i) == p.Faith(i + 1));
            bool twins = Enumerable.Range(1, 200).Select(p.Polity).Distinct().Count() < 200 || Enumerable.Range(1, 200).Select(p.Faith).Distinct().Count() < 200;
            Check(missing.Count == 0 && alike == 0 && !twins && s.Name.Length > 0 && s.About.Length > 0, s.Name + ": every colour is set" + (missing.Count > 0 ? " but " + string.Join(", ", missing) : "") + (alike > 0 || twins ? ", and realms or faiths share one" : ""));
        }

        static void CheckSheet(Skin s, HashSet<string> asked)
        {
            string path = "Assets/CivSim/Resources/" + s.StylePath + ".uss";
            bool loads = Resources.Load<UnityEngine.UIElements.StyleSheet>(s.StylePath) != null && File.Exists(path);
            Check(loads, s.Name + ": its style sheet loads");
            if (!loads) return;
            var tokens = new Dictionary<string, string>();
            foreach (Match m in TokenSet.Matches(File.ReadAllText(path))) tokens[m.Groups[1].Value] = m.Groups[2].Value;
            var lost = asked.Where(t => !tokens.ContainsKey(t)).ToList();
            Check(lost.Count == 0, s.Name + ": its style sheet sets all " + asked.Count + " colours and fonts the shared one asks for" + (lost.Count > 0 ? " but " + string.Join(", ", lost) : ""));
            if (lost.Count > 0) return;

            Func<string, Color> token = t =>
            {
                var n = Rgb.Match(tokens[t]).Groups[1].Value.Split(',').Select(v => float.Parse(v, Inv)).ToArray();
                return new Color(n[0] / 255, n[1] / 255, n[2] / 255, n.Length > 3 ? n[3] : 1);
            };
            var bad = new List<string>(); float least = 99;
            Action<string, Color, string, Color, float> read = (a, ca, b, cb, need) =>
            {
                float c = Contrast(ca, cb);
                if (need >= 4.5f) least = Mathf.Min(least, c);
                if (c < need) bad.Add(a + " on " + b + " " + c.ToString("0.0", Inv));
            };
            var ground = s.Palette.Backdrop;
            var card = Over(token("card"), ground);
            Func<string, Color> face = t => Over(token(t), card);
            foreach (var on in new[] { "card", "panel", "menu", "legend", "popup", "inset", "card-hover", "list", "game-card", "chart" })
                foreach (var word in on == "list" || on == "popup" || on == "card-hover" ? new[] { "text" } : new[] { "text", "bright", "soft", "dim" })
                    read(word, token(word), on, on == "card" || on == "legend" || on == "menu" ? Over(token(on), ground) : face(on), 4.5f);
            foreach (var word in new[] { "link", "muted", "hand-link", "forecast", "report", "bad", "danger-text", "defend-text", "good-text", "embargo-text" }) read(word, token(word), "card", card, 4.5f);
            foreach (var word in new[] { "gentle", "fair", "hard", "free" }) read(word, token(word), "game-card", face("game-card"), 4.5f);
            foreach (var on in new[] { "control", "control-hover", "field", "raised", "open", "picked", "picked-card", "picked-lever", "won", "lost" }) read("text", token("text"), on, face(on), 4.5f);
            read("on-accent", token("on-accent"), "accent", token("accent"), 4.5f); read("on-accent", token("on-accent"), "accent-hover", token("accent-hover"), 4.5f);
            read("on-tag", token("on-tag"), "tag", token("tag"), 4.5f); read("outcome-title", token("outcome-title"), "won", token("won"), 4.5f); read("outcome-title", token("outcome-title"), "lost", token("lost"), 4.5f);
            read("map-text", token("map-text"), "the map", ground, 4.5f); read("map-text-picked", token("map-text-picked"), "the map", ground, 4.5f);
            var p = s.Palette;
            for (int c = 0; c < p.Categories.Length; c++) read("lever group " + c, p.Categories[c], "card", card, 4.5f);
            read("the play mark", p.PlayMark, "accent", token("accent"), 3); read("people", p.People, "card", card, 3); read("now", p.Now, "card", card, 3);
            Check(bad.Count == 0, s.Name + ": its words can be read (the least contrast of text is " + least.ToString("0.0", Inv) + ")" + (bad.Count > 0 ? ", not: " + string.Join(", ", bad) : ""));
        }

        /// <summary>No sound of one skin is another's too; for a skin still Unfinished this is only reported.</summary>
        static void CheckOwnSounds()
        {
            foreach (var s in Skins.All)
            {
                var mine = soundPrints.Where(k => k.Key.StartsWith(s.Id + " ", StringComparison.Ordinal)).ToList();
                int need = 2 + Enum.GetValues(typeof(Cue)).Length;
                Check(mine.Count == need, s.Name + ": its music, trouble and " + (need - 2) + " cues are all there");
                var shared = mine.Where(m => soundPrints.Any(o => !o.Key.StartsWith(s.Id + " ", StringComparison.Ordinal) && o.Value == m.Value && !Skins.Find(o.Key.Split(' ')[0]).Unfinished)).Select(m => m.Key.Substring(s.Id.Length + 1)).ToList();
                if (s.Unfinished) { if (shared.Count > 0) Debug.Log("[CivSim] viewer check pending: " + s.Name + " still borrows " + shared.Count + " of its " + need + " sounds"); }
                else Check(shared.Count == 0, s.Name + ": every sound is its own" + (shared.Count > 0 ? " but " + string.Join(", ", shared) : ""));
            }
        }

        static int[] CountObjects()
        {
            return new[] { Resources.FindObjectsOfTypeAll<Texture2D>().Length, Resources.FindObjectsOfTypeAll<Sprite>().Length, Resources.FindObjectsOfTypeAll<Mesh>().Length, Resources.FindObjectsOfTypeAll<AudioClip>().Length, Resources.FindObjectsOfTypeAll<GameObject>().Length };
        }

        static void CheckSwitching(ViewerApp app, ViewerUI ui)
        {
            var w = app.World; var map = app.Map; var was = Skins.Current; var mode = map.Mode; var tab = ui.CurrentTab;
            bool persist = SoundSettings.Persist; SoundSettings.Persist = false; // never the player's own choice
            ulong hash = w.StateHash(); int chosen = app.SelectedSettlement;
            var alive = w.Settlements.Where(s => s.Alive).OrderByDescending(s => s.Population).First();
            app.Select(alive.Id);
            ui.SearchText = "a";
            string stats = ui.SettlementStatsText; int marks = ui.DockTimeline.Marks.Count; int chronicle = ui.ChronicleItems.Count;
            int[] first = null; bool grew = false, kept = true; double slowest = 0; int sheets = 0;
            var modes = (MapView.MapMode[])Enum.GetValues(typeof(MapView.MapMode));
            for (int round = 0; round < 6; round++)
            {
                foreach (var s in Skins.All)
                {
                    ui.PickSkin(s);
                    if (round > 0) slowest = Math.Max(slowest, app.LastSkinMs);
                    if (round == 0)
                    {
                        CheckMap(app, "in " + s.Name);
                        // The timeline may lie over the map (the vase's does): what holds it must let clicks through.
                        bool through = true; for (var e = ui.DockTimeline.parent; e != null; e = e.parent) if (e.name == "timelineHost") through = e.pickingMode == PickingMode.Ignore;
                        Check(through, s.Name + ": clicks go through what holds the timeline, to the map");
                        int hit = 0; foreach (var t in w.Settlements) if (t.Alive && map.PickSettlement(w, map.DiscCentre(t.SiteId - 1)) == t.Id) hit++;
                        Check(hit == w.Settlements.Count(t => t.Alive), s.Name + ": every town's disc picks that town (" + hit + ")");
                        var dim = Enumerable.Range(1, 40).Where(id => Contrast(ui.Panels.RealmNameColor(s.Palette.Polity(id)), s.Palette.Backdrop) < 3).ToList();
                        Check(dim.Count == 0, s.Name + ": realms' names can be read on the map" + (dim.Count > 0 ? ", not numbers " + string.Join(", ", dim) : ""));
                        foreach (var m in modes) { ui.SetMapMode(m); map.Look.Finish(); }
                        ui.SetMapMode(mode);
                        map.Motion = true; for (int i = 0; i < 30; i++) map.Animate(w, 1 / 30f, true); map.StopMotion();
                    }
                    map.Look.Finish();
                    kept &= Skins.Current == s && ui.SkinWorn == s && app.SelectedSettlement == alive.Id && ui.SettlementStatsText == stats && ui.SearchText == "a" && map.Mode == mode && ui.CurrentTab == tab
                        && ui.DockTimeline.Marks.Count == marks && ui.ChronicleItems.Count == chronicle && map.SiteObjectCount == w.Sites.Count && app.World == w;
                }
                var now = CountObjects();
                if (first == null) { first = now; sheets = ui.SheetCount; } else grew |= now.Where((n, i) => n > first[i]).Any() || ui.SheetCount != sheets;
                if (round == 5) Check(!grew, "skins: nothing is left behind by " + 6 * Skins.All.Count + " changes (" + string.Join(", ", new[] { "textures", "sprites", "meshes", "clips", "objects" }.Select((k, i) => now[i] + " " + k + (now[i] != first[i] ? " from " + first[i] : ""))) + ", " + ui.SheetCount + " style sheets)");
            }
            Check(kept, "skins: the game, the view, the selection and what is typed stay through every change");
            Check(w.StateHash() == hash, "skins: changing them does not touch the world (slowest change " + slowest.ToString("0") + " ms with the pictures drawn, here in the editor)");
            ui.PickSkin(was);
            ui.SearchText = "";
            if (chosen > 0) app.Select(chosen);
            SoundSettings.Persist = persist;
        }
    }
}
