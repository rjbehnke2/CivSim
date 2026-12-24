using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Viewer;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Editor
{
    /// <summary>What only the atlas has: its squares, the inks of its own style rules, and the book as a row of tabs.</summary>
    public static partial class ViewerCheck
    {
        static void CheckAtlas(ViewerUI ui)
        {
            // The squares: every place on the land has a letter and a number that the frame shows, and they run the right way.
            bool named = true;
            foreach (float side in new[] { 5f, 8f, 12f, 20f })
            {
                float s = AtlasMap.SquareSide(side); var c = AtlasMap.Corner(side);
                for (int i = 0; i <= 20; i++)
                    for (int j = 0; j <= 20; j++)
                        named &= Regex.IsMatch(AtlasMap.SquareOf(new Vector2(side * i / 20, side * j / 20), side), "^[A-H][1-6]$");
                named &= AtlasMap.SquareOf(c + new Vector2(6.5f * s, -3.5f * s), side) == "G4";
            }
            Check(named && AtlasMap.Column(25) == "Z" && AtlasMap.Column(26) == "AA", "atlas: every place on the map has its square, A to H and 1 to 6");

            // The rules of its own sheet, which CheckSheet does not read: a rule's words on its ground, or on paper.
            string sheet = File.ReadAllText("Assets/CivSim/Resources/Skins/Atlas/Atlas.uss");
            sheet = Regex.Replace(sheet.Substring(sheet.IndexOf('}') + 1), @"/\*.*?\*/", "", RegexOptions.Singleline);
            var faint = new List<string>(); int read = 0;
            Color paper = Shade("246, 246, 238");
            foreach (Match m in Regex.Matches(sheet, @"([^{}]+)\{([^{}]*)\}"))
            {
                var ink = Regex.Match(m.Groups[2].Value, @"(?<![\w-])color:\s*rgb\(([^)]*)\)"); var ground = Regex.Match(m.Groups[2].Value, @"background-color:\s*rgb\(([^)]*)\)");
                if (!ink.Success) continue;
                read++;
                float k = Contrast(Shade(ink.Groups[1].Value), ground.Success ? Shade(ground.Groups[1].Value) : paper);
                if (k < 4.5f) faint.Add(m.Groups[1].Value.Trim() + " " + k.ToString("0.0"));
            }
            var atlas = Skins.Find("atlas").Palette;
            Color dark = Shade("28, 43, 54");
            for (int i = 1; i <= 60; i++) if (Contrast(dark, atlas.Polity(i)) < 4.5f) faint.Add("a town's name on realm " + i);
            for (int i = 1; i <= 60; i++) if (Contrast(dark, Over(new Color(atlas.Faith(i).r, atlas.Faith(i).g, atlas.Faith(i).b, 0.5f), Shade("238, 240, 228"))) < 4.5f) faint.Add("a town's name on faith " + i);
            Check(read >= 20 && faint.Count == 0, "atlas: the words of its " + read + " own coloured rules, and names on tinted land, can be read" + (faint.Count > 0 ? " but not " + string.Join("; ", faint) : ""));

            if (Skins.Current.Id != "atlas") return;
            VisualElement top = ui.MapArea;
            while (top.parent != null) top = top.parent;
            var tabs = top.Query<Button>(null, "tab-button").ToList();
            Check(tabs.Count == 11 && tabs.All(t => t.parent.ClassListContains("atlas-tabs")), "atlas: the town and the ten pages of the book are " + tabs.Count + " tabs on one page");
        }

        static Color Shade(string rgb)
        {
            var v = rgb.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture) / 255).ToArray();
            return new Color(v[0], v[1], v[2]);
        }
    }
}
