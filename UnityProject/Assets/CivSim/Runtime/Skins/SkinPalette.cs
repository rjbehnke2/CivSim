using System;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Every colour C# draws with, by what it means. The panels' own colours are in the skin's style sheet. There are no
    /// defaults: a skin sets them all (the check names any it left out). Some of these colour words as well as marks
    /// (Categories, and Polity through SkinPanels.RealmNameColor), so they must read on the skin's cards.
    /// </summary>
    public sealed class SkinPalette
    {
        // ---------- the map ----------

        /// <summary>What the camera clears to, and what names on the map are read against.</summary>
        public Color Backdrop;
        /// <summary>An empty site, and Welfare: doing fine, in famine, rioted lately.</summary>
        public Color Empty, Normal, Famine, Riot;
        public Color Link, Selection;
        /// <summary>The dark (or pale) edge of temples, capitals, badges and crosses.</summary>
        public Color MarkerOutline;
        /// <summary>Faiths: the colour of an idea by id (1 and up; neighbours must differ), none in the majority, a holy
        /// site's star, a rivalry.</summary>
        public Func<int, Color> Faith;
        public Color NoFaith, HolySite, Rivalry;
        /// <summary>Realms: by polity id (1 and up; neighbours must differ), a town in none, the ring on a picked realm's towns.</summary>
        public Func<int, Color> Polity;
        public Color Independent, PolityRing;
        /// <summary>Wars. Mute is what peaceful towns are blended toward.</summary>
        public Color Attacker, Defender, Front, FrontLine, Conquest, Tribute, Mute;
        /// <summary>Learning and soil: scales from least to most (4 and 3 stops), and the technique rings.</summary>
        public Color[] TechStops, SoilStops;
        public Color KnowerRing, FirstInventorRing;
        /// <summary>Trade and goods. TradeStops (4) and ResourceStops (3, supplied to short) are scales; Commodities follow
        /// Commodities.All (salt, copper, tin, iron, fine goods), OtherGoods colours those a data pack adds.</summary>
        public Color[] TradeStops, ResourceStops, Commodities;
        public Func<int, Color> OtherGoods;
        public Color Staples, TradeLink, RoadRim, Danger, Pact, Embargo, Market, NoWant;
        /// <summary>People: roles in CharacterRole's order (rebel, priest, prophet, ruler, general, merchant,
        /// governor, landowner, scholar), ties, mood
        /// (bad, even, good) and a town's disc by its notables (none, many).</summary>
        public Color[] Roles, MoodStops, PeopleStops;
        public Color SpouseTie, PatronTie, RivalTie, FriendTie, KinTie;
        /// <summary>The player's hand: levers in LeverCategory's order (climate, disease, land, people, realm, fate), the
        /// reach of a plan (and one refused), a scenario's region (and a town lost there), a closed pass.</summary>
        public Color[] Categories;
        public Color Reach, ReachBlocked, Region, RegionLost, ClosedPass;
        /// <summary>The lights on the trade routes, and the rings events send out (Cue's order, 11).</summary>
        public Color Mote;
        public Color[] Cues;

        // ---------- the timeline, the town's page and bars ----------

        /// <summary>The timeline: event dots (SkinTimeline.Kind: hunger, faith, unrest, war), the population, the axis, now.</summary>
        public Color[] Events;
        public Color People, TimeAxis, Now;
        /// <summary>The town's curve and its bars; a need unmet and met; the influence bar.</summary>
        public Color Spark, FoodBar, SoilBar, TechBar, NeedLow, NeedHigh, InfluenceBar;
        /// <summary>The play and pause marks on the play button.</summary>
        public Color PlayMark;

        // ---------- charts ----------

        public Color ChartAxis, ChartGrid, ChartCursor;
        public Color LinePeople, LineTowns, LineTemples, LineFood, LineTech, LineSoil, LineInvention, LineLoss, LineRealms, LineLegitimacy,
            LineConquest, LineRaids, LineTrade, LineRoads, LineMarkets, LineMetal, LineMood, LineAssassination, LineInfluence, LinePool, LineHandDeaths, LineScore;
        /// <summary>Decisions by kind (political, economic, faith, war).</summary>
        public Color[] Decisions;
        /// <summary>A town's strip in years of war, of conquest and of peace.</summary>
        public Color StripWar, StripConquest, StripPeace;

        // ---------- helpers ----------

        public static Color Rgb(int hex, float a = 1) { return new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, a); }

        /// <summary>A colour for each id: hues a golden ratio apart, so neighbours differ however many there are.</summary>
        public static Color Hue(int id, double start, float saturation, float value) { return Color.HSVToRGB((float)((id * 0.6180339887 + start) % 1.0), saturation, value); }

        /// <summary>A colour for each id from a fixed set, shifted a little each time round so no two ids match.</summary>
        public static Color Pick(Color[] set, int id)
        {
            int i = (id - 1) % set.Length, round = (id - 1) / set.Length;
            Color.RGBToHSV(set[i], out float h, out float s, out float v);
            float k = 1 - 0.09f * (round % 4) - 0.013f * (round / 4 % 8);
            var c = Color.HSVToRGB((h + 0.018f * (round % 5)) % 1, s * (1 - 0.06f * (round % 3)), v * k);
            c.a = set[i].a;
            return c;
        }
    }
}
