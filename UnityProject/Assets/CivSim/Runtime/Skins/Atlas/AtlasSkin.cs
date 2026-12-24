using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The default: an old atlas's page. For now only its colours are its own: the page and its grid, the realms' areas and a ruler
    /// are a beginning, and the sounds are the night sky's.</summary>
    public sealed class AtlasSkin : Skin
    {
        public override string Id { get { return "atlas"; } }
        public override string Name { get { return "Atlas"; } }
        public override string About { get { return "A printed map: realms in colour on pale paper, black ink and a red pointer."; } }
        public override string Folder { get { return "Atlas"; } }
        public override bool Unfinished { get { return true; } }
        public override MapSkin NewMap() { return new AtlasMap(); }
        public override SkinTimeline NewTimeline() { return new AtlasTimeline(); }
        public override SkinPanels NewPanels() { return new AtlasPanels(); }
        protected override SkinSounds MakeSounds() { return new AtlasSounds(); }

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
                Empty = C(0x1c2b36, 0.35f), Normal = C(0x5f9a70), Famine = C(0xb8352a), Riot = C(0xd9a520), Link = C(0x1c2b36, 0.3f), Selection = C(0xa8321f), MarkerOutline = C(0x1c2b36),
                Faith = id => SkinPalette.Hue(id, 0.07, 0.55f, id % 2 == 0 ? 0.78f : 0.66f), NoFaith = C(0xb4b8ae), HolySite = C(0xd9a520), Rivalry = C(0xa8321f, 0.85f),
                Polity = id => SkinPalette.Pick(Tints, id), Independent = C(0xf6f6ee), PolityRing = C(0x1c2b36),
                Attacker = C(0xb8352a), Defender = C(0x2f5f97), Front = C(0xa8321f), FrontLine = C(0xa8321f, 0.9f), Conquest = C(0x7a1520), Tribute = C(0xa87a10), Mute = C(0xd3d6ca),
                TechStops = new[] { C(0xd9dccb), C(0xa9c2b0), C(0x5d95a0), C(0x24506e) }, SoilStops = new[] { C(0xa4683c), C(0xd0b070), C(0x6f9a58) }, KnowerRing = C(0x1f7f95), FirstInventorRing = C(0xc07a10),
                TradeStops = new[] { C(0xd9dccb), C(0xdcc58a), C(0xc8923c), C(0x8a5410) }, ResourceStops = new[] { C(0x6f9a58), C(0xdcb65c), C(0xb8352a) }, Commodities = new[] { C(0x8d989c), C(0xb5662f), C(0x3f8f84), C(0x4c5a80), C(0x8a4fa0) },
                OtherGoods = k => Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.55f, 0.62f), Staples = C(0xb59a45),
                TradeLink = C(0x8a5a18), RoadRim = C(0x1c2b36), Danger = C(0xb8352a), Pact = C(0x2f7d4a), Embargo = C(0x99317e), Market = C(0xd9a520), NoWant = C(0xa5aaa2),
                Roles = new[] { C(0xb5532a), C(0xb08a18), C(0x7c4fa0), C(0x50606c), C(0x3a68a8), C(0x2f8270) }, MoodStops = new[] { C(0xb8352a), C(0xa5aaa2), C(0x3f8f50) }, PeopleStops = new[] { C(0xd3d6ca), C(0x9fb0b8) },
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
