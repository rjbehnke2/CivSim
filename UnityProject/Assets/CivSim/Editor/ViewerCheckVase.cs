using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Simulation;
using CivSim.Viewer;
using UnityEngine;

namespace CivSim.Editor
{
    /// <summary>What only the Greek Vase promises: the ring fills with the time there is, lands that look alike never stand
    /// together, names keep inside the bowl and can be read on every slip, and its sheet's own colours can be read too.
    /// All but the last part runs whatever skin is worn; that needs the vase (-kleioSkin vase).</summary>
    public static partial class ViewerCheck
    {
        static void CheckVase(ViewerApp app)
        {
            var palette = Skins.Find("vase").Palette;

            // Black names lie on clay and on every slip, whole or faded: 4.5 as any text.
            var black = palette.MarkerOutline;
            float least = Enumerable.Range(1, 126).SelectMany(i => new[] { palette.Polity(i), palette.Faith(i) }).Concat(palette.TechStops).Concat(palette.SoilStops).Min(c => Contrast(black, c));
            Check(least >= 4.5f, "vase: black names can be read on every land: contrast " + least.ToString("0.0") + " at least");

            // Any seven times nine areas alive at once differ in slip or pattern, whatever their ids, and keep their own.
            var worn = new Dictionary<int, int>(); var rng = new System.Random(5); var alive = new SortedSet<int>(); int twins = 0, changed = 0;
            for (int step = 0, next = 1; step < 400; step++)
            {
                if (alive.Count > 24) alive.Remove(alive.ElementAt(rng.Next(alive.Count)));
                alive.Add(next += rng.Next(1, 4));
                var before = new Dictionary<int, int>(worn);
                GreekVaseMap.Share(alive, worn);
                foreach (var a in alive) foreach (var b in alive) if (a < b && worn[a] == worn[b] && GreekVaseSkin.SameSlip(a, b) && alive.Count(x => GreekVaseSkin.SameSlip(a, x)) <= GreekVaseSkin.PatternCount) twins++;
                changed += before.Count(p => worn.TryGetValue(p.Key, out int now) && now != p.Value);
            }
            Check(twins == 0 && changed == 0, "vase: no two lands alive at once look the same (" + twins + " pairs do), and none changes its pattern (" + changed + " did)");

            // The ring: a century in free play, a scenario's own span, and in it a share that only grows, to the whole.
            var w = app.World; var span = VaseRing.Of(w);
            Check(span.Count > 20 && span.From <= span.Now && span.Now <= span.To && span.Share(span.From) == 0 && Mathf.Abs(span.Share(span.To) - 1) < 1e-4f,
                "vase: the ring runs from year " + span.From + " to " + span.To + " with " + span.Count + " keys, " + Mathf.RoundToInt(span.Share(span.Now) * 100) + "% of them past");

            // The sheet's own colours of text, on what they lie on.
            string sheet = File.ReadAllText("Assets/CivSim/Resources/" + Skins.Find("vase").StylePath + ".uss");
            sheet = sheet.Substring(sheet.IndexOf(".viewer-root.skin-vase", StringComparison.Ordinal));
            var warm = SkinPalette.Rgb(0xe08a52);
            var others = System.Text.RegularExpressions.Regex.Matches(sheet, @"[\s;{]color: (rgb[^;]+);").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            Check(others.Count == 1 && others[0] == "rgb(224, 138, 82)" && Contrast(warm, SkinPalette.Rgb(0x17110e)) >= 4.5f && Contrast(warm, SkinPalette.Rgb(0x2a1c15)) >= 4.5f,
                "vase: the sheet's one text colour of its own reads on the glaze: " + Contrast(warm, SkinPalette.Rgb(0x17110e)).ToString("0.0"));

            if (Skins.Current.Id != "vase") return;
            var look = (GreekVaseMap)app.Map.Look;
            float far = 0;
            foreach (var s in w.Sites) far = Mathf.Max(far, (app.Map.DiscCentre(s.Id - 1) - look.Middle).magnitude + app.Map.DiscDiameter(s.Id - 1) / 2);
            Check(far < look.Bowl * 0.98f, "vase: every place lies inside the bowl (the farthest at " + (far / look.Bowl).ToString("0.00") + " of its radius)");
            Check(app.Map.Look.HalfExtent(app.Map.Side) >= look.Bowl * (VaseRing.Rim + VaseRing.RimWidth), "vase: the whole ring is in view");
        }
    }
}
