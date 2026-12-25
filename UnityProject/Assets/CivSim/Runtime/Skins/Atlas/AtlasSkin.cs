using System.Collections.Generic;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The default: a page of an old printed atlas, tinted by hand. Realms are washes of colour on pale land, towns
    /// ringed in ink, the map ruled in lettered squares, with a ruler of years along its foot; Caslon for names and titles,
    /// Alegreya Sans for the rest; and the sounds of a study: harpsichord, recorder, pen, page and stamp.</summary>
    public sealed class AtlasSkin : Skin
    {
        public override string Id { get { return "atlas"; } }
        public override string Name { get { return "Atlas"; } }
        public override string About { get { return "A hand-tinted map in an old atlas, with a harpsichord playing in the next room."; } }
        public override string Folder { get { return "Atlas"; } }
        public override MapSkin NewMap() { return new AtlasMap(); }
        public override SkinTimeline NewTimeline() { return new AtlasTimeline(); }
        public override SkinPanels NewPanels() { return new AtlasPanels(); }
        protected override SkinSounds MakeSounds() { return new AtlasSounds(); }

        static readonly Dictionary<SkinWords, string> Said = new Dictionary<SkinWords, string>
        {
            { SkinWords.LegendWelfare, "How each town fares" },
            { SkinWords.LegendRealms, "colour = realm, bare land = independent; black squares are capitals" },
            { SkinWords.LegendFaiths, "colour = majority belief, bare land = no majority" },
            { SkinWords.LegendWars, "colour = realm, strong when at war and faint at peace; rings mark the sides" },
            { SkinWords.GuideDots, "Each circle edged in ink is a town; the bigger it is, the more people live there. A small dot is an empty place where people could live. The dotted lines are the ways between places: people, trade, ideas and armies travel along them. The map is ruled in squares, lettered along the top and numbered down the side; a town's page gives its square, such as G4." },
            { SkinWords.GuideFaiths, "- Faiths: the land is tinted by each town's main belief, and left bare where none holds most people. Diamonds mark temples, gold stars holy sites, red lines rival temples." },
            { SkinWords.GuideRealms, "- Realms: which realm each town belongs to, as tinted land; towns on bare land stand alone. Black squares mark capitals." },
            { SkinWords.GuideWars, "- Wars: the land of realms at war is tinted strongly, the rest faintly. Red rings mark attackers, blue rings defenders, red crosses the fronts." },
            { SkinWords.GuideMarks, "Some marks show in every view. A red ring is the town you selected. A small coloured square at a town's lower left means one of your levers touches it. Wider red rings show where the plan you are making would reach (grey if it can't be done now). Teal rings mark a scenario's region. A dark red line with a bar across it is a closed pass." },
            { SkinWords.GuideBook, "The page on the right has a row of tabs. Town is the town you selected; the others are the book: People, Realms, Chronicle (everything that happens, newest first; click an event to ask Why?), Charts, Timeline, Faiths, Learning, Wars, Trade and Your hand (your influence, levers and scenario). The ruler at the bottom marks the great events: point at a dot to read it, click it to ask why." },
            { SkinWords.GuideSearch, "To find a person, town, realm or faith by name, type in the box at the top of the page. To look through people, open the People tab and pick a town, a role, or type part of a name. Choose \"Town selected on the map\" and the list follows the town you click." },
            { SkinWords.GuideSeasons, "The world moves in seasons: spring, summer, autumn and winter. Four seasons make a year. The year and the season stand at the top left, and the red pointer on the ruler along the foot shows how far along you are." },
            { SkinWords.GuidePlay, "Play and Pause, under the year, start and stop time. Step moves on by exactly one season, which is handy while paused." },
            { SkinWords.GuideSpeed, "1\u00d7 and 4\u00d7 run one or four seasons a second, and the slider under them sets anything from 1 to 40. Max runs as fast as your computer allows." },
            { SkinWords.GuideRings, "When something happens, a ring spreads from the town: orange for hunger, rose for plague, red for war, violet for a new faith, ochre for unrest, green for a founding, blue for peace, gold for your own hand. The weightier ones also sound, from the side of the map they are on. The music darkens with war and famine. Settings, in the menu, sets the volumes, can still the rings and changes the skin (the look, the sounds and the music); M turns all sound off or on." },
        };
        protected override IReadOnlyDictionary<SkinWords, string> Words { get { return Said; } }

        /// <summary>A realm's tint. Later rounds of the set are thinner washes of hues a little to the side, never darker: names
        /// are written on them in ink.</summary>
        static Color Tint(int id)
        {
            int i = (id - 1) % Tints.Length, round = (id - 1) / Tints.Length;
            Color.RGBToHSV(Tints[i], out float h, out float s, out float v);
            return Color.Lerp(Color.HSVToRGB((h + 0.017f * (round % 5)) % 1, s * (1 - 0.06f * (round % 4)), v), C(0xf6f6ee), 0.07f * (round % 5));
        }

        static Color C(int hex, float a = 1) { return SkinPalette.Rgb(hex, a); }

        static readonly Color[] Tints =
        {
            C(0xd98d86), C(0x7fae8c), C(0xdcb65c), C(0x7ea3c8), C(0xb08cb8), C(0xd99a5e), C(0x6fb0ae), C(0xb5b35a), C(0xc9839f), C(0x8c93c9), C(0x93a86b), C(0xc7a07c), C(0x7f9fae), C(0xbf8f6a),
        };

        protected override SkinPalette MakePalette()
        {
            return new SkinPalette
            {
                Backdrop = C(0xdfe6df),
                Empty = C(0x1c2b36, 0.35f), Normal = C(0x5f9a70), Famine = C(0xb8352a), Riot = C(0xd9a520), Link = C(0x1c2b36, 0.85f), Selection = C(0xa8321f), MarkerOutline = C(0x1c2b36),
                Faith = id => SkinPalette.Hue(id, 0.07, 0.55f, id % 2 == 0 ? 0.78f : 0.66f), NoFaith = C(0xb4b8ae), HolySite = C(0xd9a520), Rivalry = C(0xa8321f, 0.85f),
                Polity = Tint, Independent = C(0xf6f6ee), PolityRing = C(0x1c2b36),
                Attacker = C(0xb8352a), Defender = C(0x2f5f97), Front = C(0xa8321f), FrontLine = C(0xa8321f, 0.9f), Conquest = C(0x7a1520), Tribute = C(0xa87a10), Mute = C(0xd3d6ca),
                TechStops = new[] { C(0xdcdcc4), C(0x8fb8ae), C(0x4a8496), C(0x24506e) }, SoilStops = new[] { C(0xa4683c), C(0xd0b070), C(0x6f9a58) }, KnowerRing = C(0x1f7f95), FirstInventorRing = C(0xc07a10),
                TradeStops = new[] { C(0xd9dccb), C(0xdcc58a), C(0xc8923c), C(0x8a5410) }, ResourceStops = new[] { C(0x6f9a58), C(0xdcb65c), C(0xb8352a) }, Commodities = new[] { C(0x8d989c), C(0xb5662f), C(0x3f8f84), C(0x4c5a80), C(0x8a4fa0) },
                OtherGoods = k => Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.55f, 0.62f), Staples = C(0xb59a45),
                TradeLink = C(0x8a5a18), RoadRim = C(0x1c2b36), Danger = C(0xb8352a, 0.6f), Pact = C(0x2f7d4a), Embargo = C(0x99317e), Market = C(0xd9a520), NoWant = C(0xa5aaa2),
                Roles = new[] { C(0xb5532a), C(0xb08a18), C(0x7c4fa0), C(0x50606c), C(0x3a68a8), C(0x2f8270), C(0x8c3f5c), C(0x6f7a2a), C(0x2a8aa0) }, MoodStops = new[] { C(0xb8352a), C(0xa5aaa2), C(0x3f8f50) }, PeopleStops = new[] { C(0xd3d6ca), C(0x9fb0b8) },
                SpouseTie = C(0xb08a18), PatronTie = C(0x6c7880), RivalTie = C(0xb8352a), FriendTie = C(0x2f7d4a), KinTie = C(0x3f77ad, 0.9f),
                Categories = new[] { C(0x2c6490), C(0x55701a), C(0x865520), C(0x97408a), C(0x84650f), C(0x5a4aa8) },
                Reach = C(0xa8321f), ReachBlocked = C(0x7c868c, 0.8f), Region = C(0x1f7f78, 0.7f), RegionLost = C(0xb5532a, 0.8f), ClosedPass = C(0x8a1a14),
                Mote = C(0xa8321f), Cues = new[] { C(0xc0622a), C(0xb04068), C(0xa8321f), C(0x7c4fa0), C(0xb08a18), C(0x2f7d4a), C(0x4a74a0), C(0xa87a10), C(0xa87a10), C(0x2f7d4a), C(0x2f7d4a) },
                Events = new[] { C(0xc0622a), C(0x7c4fa0), C(0xb08a18), C(0xa8321f) }, People = C(0x3f77ad), TimeAxis = C(0x1c2b36), Now = C(0xa8321f),
                Spark = C(0xa8321f), FoodBar = C(0xc08a2a), SoilBar = C(0x5f9a70), TechBar = C(0x3f77ad), NeedLow = C(0xb8352a), NeedHigh = C(0x3f8f50), InfluenceBar = C(0xa8321f), PlayMark = C(0xfaf8f0),
                ChartAxis = C(0x586870), ChartGrid = C(0xccd2c6), ChartCursor = C(0x1c2b36, 0.6f),
                LinePeople = C(0x2f6c98), LineTowns = C(0x3f8f50), LineTemples = C(0xa8820f), LineFood = C(0xa06a28), LineTech = C(0x1f7f95), LineSoil = C(0x8a6a20), LineInvention = C(0x4f8038), LineLoss = C(0xb8453a),
                LineRealms = C(0x4a5fae), LineLegitimacy = C(0xb06a20), LineConquest = C(0x963068), LineRaids = C(0x7050a8), LineTrade = C(0xa87a10), LineRoads = C(0x8a7430), LineMarkets = C(0xb85a18), LineMetal = C(0x4c5a80),
                LineMood = C(0x3a8a58), LineAssassination = C(0x9a1424), LineInfluence = C(0x3a5cae), LinePool = C(0xa84688), LineHandDeaths = C(0xa82a2a), LineScore = C(0xa07a10),
                Decisions = new[] { C(0x4a5fae), C(0xa87a10), C(0x7c4fa0), C(0xb8352a) }, StripWar = C(0xc98038), StripConquest = C(0xa01828), StripPeace = C(0xc4c9bf),
            };
        }
    }
}
