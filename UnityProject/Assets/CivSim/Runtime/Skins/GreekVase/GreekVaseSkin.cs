using System.Collections.Generic;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>A painted cup: the world in its bowl, black figures on red clay, a band of keys round it that closes as the
    /// time runs out, the player's levers as sherds along the bottom, and a lyre, a reed pipe and a frame drum.</summary>
    public sealed class GreekVaseSkin : Skin
    {
        public override string Id { get { return "vase"; } }
        public override string Name { get { return "Greek Vase"; } }
        public override string About { get { return "Black figures on red clay: the world in the bowl of a cup, and time in the pattern round it. A lyre and a reed pipe."; } }
        public override string Folder { get { return "GreekVase"; } }
        public override MapSkin NewMap() { return new GreekVaseMap(); }
        public override SkinTimeline NewTimeline() { return new GreekVaseTimeline(); }
        public override SkinPanels NewPanels() { return new GreekVasePanels(); }
        protected override SkinSounds MakeSounds() { return new GreekVaseSounds(); }

        static Color C(int hex, float a = 1) { return SkinPalette.Rgb(hex, a); }

        /// <summary>The slips lands are painted in: white, dark red, ochre, grey, rose, olive, plum. All light enough for
        /// black names, and with nine patterns (PatternOf) sixty-three lands before two look the same.</summary>
        static readonly Color[] Slips = { C(0xf0d4b0), C(0xda5b48), C(0xe2b04a), C(0x9fb0ac), C(0xd68f80), C(0xa9a656), C(0xb890a8) };

        /// <summary>The pattern an area is painted with, by its realm or faith's id. The first few are the most unlike.</summary>
        public static int PatternOf(int id) { return Order[(id - 1) % Order.Length]; }
        public static int PatternCount { get { return Order.Length; } }
        /// <summary>The two hatchings; waves and zigzag.</summary>
        public static bool NearlyAlike(int a, int b) { return a + b == 8 && a * b == 7 || a + b == 9 && a * b == 18; }
        public static bool SameSlip(int a, int b) { return (a - b) % Slips.Length == 0; }
        static readonly int[] Order = { 1, 2, 0, 5, 3, 4, 6, 7, 8 };

        /// <summary>A slip for each id, each round of them a shade apart so that no two ids match.</summary>
        static Color Slip(int id, int shift)
        {
            int i = id - 1 + shift, round = i / Slips.Length;
            var c = Slips[i % Slips.Length];
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return Color.HSVToRGB(Mathf.Repeat(h + 0.006f * (round % 3), 1), s * (1 - 0.05f * (round % 4)), v * (1 - 0.0035f * (round % 16)));
        }

        protected override SkinPalette MakePalette()
        {
            var clay = C(0xdd7a44); var black = C(0x17110e); var white = C(0xf3e4cb);
            return new SkinPalette
            {
                Backdrop = clay, // names stand on the clay; the map lays the black glaze round the bowl itself
                Empty = C(0x17110e, 0.7f), Normal = black, Famine = white, Riot = C(0xe8402c), Link = C(0x17110e, 0.62f), Selection = white, MarkerOutline = black,
                Faith = id => Slip(id, 3), NoFaith = clay, HolySite = C(0xffe08a), Rivalry = C(0xd42a24),
                Polity = id => Slip(id, 0), Independent = clay, PolityRing = white,
                Attacker = C(0xe8402c), Defender = C(0xa8c4c8), Front = C(0xe8402c), FrontLine = C(0xe8402c), Conquest = C(0xb8283a), Tribute = C(0xffd25c), Mute = clay,
                TechStops = new[] { C(0xb57a80), C(0xd8a08c), C(0xeccb7c), C(0xfaf0d0) }, SoilStops = new[] { C(0xd85a44), C(0xe2b04a), C(0x9aac5c) }, KnowerRing = C(0xcfe4e0), FirstInventorRing = C(0xffc83c),
                TradeStops = new[] { C(0x5a3a2a), C(0xa86a38), C(0xe6ac4a), C(0xfbeabf) }, ResourceStops = new[] { C(0x9aac5c), C(0xf0c04c), C(0xe8402c) }, Commodities = new[] { C(0xf6efe4), C(0xe89a58), C(0x86c0b0), C(0x9aa4c0), C(0xc890cc) },
                OtherGoods = k => Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.45f, 0.9f), Staples = C(0xe6d2a0),
                TradeLink = C(0xf6e2b4), RoadRim = black, Danger = C(0xe8402c), Pact = C(0xb8cc78), Embargo = C(0xe48ac0), Market = C(0xffcc50), NoWant = C(0xa08c7a),
                Roles = new[] { C(0xe8402c), C(0xffd25c), C(0xc8a0d8), C(0xf6efe4), C(0x8fb4c8), C(0x9cc48a), C(0xe08a9c), C(0xb8a83c), C(0x6cc8c0) }, MoodStops = new[] { C(0xe8402c), C(0xc8b49a), C(0xa4c070) }, PeopleStops = new[] { C(0x2c1c15), C(0xeab080) },
                SpouseTie = C(0xffd25c), PatronTie = C(0xd8c8b0), RivalTie = C(0xe8402c), FriendTie = C(0xb8cc78), KinTie = C(0xb8d4d8),
                Categories = new[] { C(0x9cc4d0), C(0xb8c468), C(0xe6a468), C(0xe8a0b0), C(0xf0cc68), C(0xc4aee0) },
                Reach = C(0xffec9c), ReachBlocked = C(0xb8a894), Region = C(0xb4dcd0), RegionLost = C(0x9c4030), ClosedPass = C(0xc42c22),
                Mote = C(0xfff2d8), Cues = new[] { white, C(0xb890c8), C(0xe8402c), C(0xfff2d8), C(0xffd25c), C(0xb8cc78), C(0xcfe4e0), C(0xffd25c), C(0xffd25c), C(0xb890a8), C(0xb8cc78) },
                Events = new[] { white, C(0xc8a0d8), C(0xffc83c), C(0xe8402c) }, People = C(0xe08a52), TimeAxis = C(0x5a3524), Now = white,
                Spark = C(0xd9743f), FoodBar = C(0xe08a52), SoilBar = C(0xe08a52), TechBar = C(0xe08a52), NeedLow = C(0xe8402c), NeedHigh = C(0xa4c070), InfluenceBar = C(0xd9743f), PlayMark = black,
                ChartAxis = C(0xc0a68a), ChartGrid = C(0x4a2c1e), ChartCursor = C(0xf3e4cb, 0.6f),
                LinePeople = white, LineTowns = C(0xa4c070), LineTemples = C(0xffd25c), LineFood = C(0xe89a58), LineTech = C(0x9ccfca), LineSoil = C(0xd0a050), LineInvention = C(0xb8cc78), LineLoss = C(0xf07858),
                LineRealms = C(0xa8c4d8), LineLegitimacy = C(0xf0b870), LineConquest = C(0xe0708c), LineRaids = C(0xc4aee0), LineTrade = C(0xf8c860), LineRoads = C(0xd8c090), LineMarkets = C(0xf09048), LineMetal = C(0xa4acc4),
                LineMood = C(0xa4c890), LineAssassination = C(0xe8402c), LineInfluence = C(0xa8c0e0), LinePool = C(0xe8a0c0), LineHandDeaths = C(0xe85848), LineScore = C(0xffd25c),
                Decisions = new[] { C(0xa8c4d8), C(0xf8c860), C(0xc8a0d8), C(0xe8563c) }, StripWar = C(0xe89038), StripConquest = C(0xc42838), StripPeace = C(0x5a4234),
            };
        }

        static readonly Dictionary<SkinWords, string> Own = new Dictionary<SkinWords, string>
        {
            { SkinWords.LegendWelfare, "black: doing fine, pale heart: famine, red heart: recent riot, small dots: empty sites" },
            { SkinWords.LegendFaiths, "land = majority belief, bare clay = no majority" },
            { SkinWords.LegendRealms, "colour = realm, each with a pattern of its own; bare clay = independent, ringed towns are capitals" },
            { SkinWords.LegendWars, "realms at war are painted, those at peace fade; rings mark the sides" },
            { SkinWords.LegendGoods, "colour = shortfall of wants (green ok, red short); dots = deposits:" },
            { SkinWords.LegendPeople, "notables around their town: colour = role, ring = mood; lines = ties" },
            { SkinWords.GuideDots, "The world lies in the bowl of the cup. A black disc is a town, the bigger the more people live there; a small faint dot is an empty site where people could live. The thin lines are the ways between places: people, trade, ideas and armies travel along them." },
            { SkinWords.GuideWelfare, "- Welfare: a plain black town is doing fine, one with a pale heart is in famine, one with a red heart rioted lately." },
            { SkinWords.GuideFaiths, "- Faiths: the land is painted by each town's main belief, and left bare where none holds most people. Diamonds mark temples, gold stars holy sites, red lines rival temples." },
            { SkinWords.GuideRealms, "- Realms: which realm each town belongs to. Each realm's land has a colour and a pattern of its own; towns on bare clay stand alone. A ring inside a town marks a capital." },
            { SkinWords.GuideWars, "- Wars: the lands of realms at war are painted in full, those at peace fade. Red rings mark attackers, pale blue rings defenders, red crosses the fronts." },
            { SkinWords.GuideTrade, "- Trade: how much a town lives by trade, from a dark heart to a bright one. Thicker lines carry more; small dots under a town are its deposits of salt or metal." },
            { SkinWords.GuideGoods, "- Goods: whether a town has the goods it wants: a green heart is fine, a red one is short." },
            { SkinWords.GuideMarks, "Some marks show in every view. The town you selected is white, in a white ring. A small coloured square at a town's lower left means one of your levers touches it. Yellow rings show where the plan you are making would reach (grey if it can't be done now). Pale green rings mark a scenario's region. A red line with a bar across it is a closed pass." },
            { SkinWords.GuideViews, "The nine views at the right change what the colours show; what they mean is under them:" },
            { SkinWords.GuideBook, "The story so far, at the left, tells the latest great events; click one to ask Why? The buttons under it open the book in its place. Its pages are Chronicle (everything that happens, newest first; click an event to ask Why?), Timeline, People, Realms, Faiths, Learning, Wars, Trade, Your hand (your influence, levers and scenario) and Charts. Time is the band of keys round the bowl. In a scenario it closes when your time is up; in free play it holds the whole past and closes at the end of each century. The dots on its outer line are the great events: point at one to read it, click it to ask why." },
            { SkinWords.GuideSearch, "To find a person, town, realm or faith by name, type in the box at the top right. To look through people, open the People page and pick a town, a role, or type part of a name. Choose \"Town selected on the map\" and the list follows the town you click." },
            { SkinWords.GuideSeasons, "The world moves in seasons: spring, summer, autumn and winter. Four seasons make a year. The year and the season stand at the top left, and the white bead on the band round the bowl shows how far along you are." },
            { SkinWords.GuidePlay, "Play and Pause start and stop time. Step moves on by exactly one season, which is handy while paused. Slow and Fast are two handy speeds." },
            { SkinWords.GuideRings, "When something happens, a ring spreads from the town: white for hunger or a new faith, violet for plague, red for war, yellow for unrest or your own hand, green for a founding, pale blue for peace. The weightier ones also sound, from the side of the map they are on. A drum and a second pipe join the lyre in war and famine. Settings, in the menu, sets the volumes, can still the rings and changes the skin (the look, the sounds and the music); M turns all sound off or on." },
        };
        protected override IReadOnlyDictionary<SkinWords, string> Words { get { return Own; } }
    }
}
