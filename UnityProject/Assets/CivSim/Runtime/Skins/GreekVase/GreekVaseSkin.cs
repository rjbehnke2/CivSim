using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>A painted cup: figures in cream and clay on black. For now only its colours are its own: the round bowl is a beginning, and
    /// the timeline and the sounds are plain or the night sky's.</summary>
    public sealed class GreekVaseSkin : Skin
    {
        public override string Id { get { return "vase"; } }
        public override string Name { get { return "Greek Vase"; } }
        public override string About { get { return "Black figures on red clay: the world in the bowl of a cup."; } }
        public override string Folder { get { return "GreekVase"; } }
        public override bool Unfinished { get { return true; } }
        public override MapSkin NewMap() { return new GreekVaseMap(); }
        public override SkinTimeline NewTimeline() { return new GreekVaseTimeline(); }
        public override SkinPanels NewPanels() { return new GreekVasePanels(); }
        protected override SkinSounds MakeSounds() { return new GreekVaseSounds(); }

        static Color C(int hex, float a = 1) { return SkinPalette.Rgb(hex, a); }

        static readonly Color[] Clays =
        {
            C(0xe08a52), C(0xf3e4cb), C(0xa8483a), C(0xd9b26a), C(0x8f9a6a), C(0xc26a7a), C(0x7f97a0), C(0xe9b48a), C(0xb07a3a), C(0xb9a58f), C(0xcf6a36), C(0x9a7fa0),
        };

        protected override SkinPalette MakePalette()
        {
            return new SkinPalette
            {
                Backdrop = C(0x17110e),
                Empty = C(0xf3e4cb, 0.35f), Normal = C(0xe0965c), Famine = C(0xff5a40), Riot = C(0xffd25c), Link = C(0xf3e4cb, 0.28f), Selection = C(0xf3e4cb), MarkerOutline = C(0x17110e),
                Faith = id => SkinPalette.Hue(id, 0.07, 0.45f, id % 2 == 0 ? 0.95f : 0.82f), NoFaith = C(0xb8a48e), HolySite = C(0xffd25c), Rivalry = C(0xe0402f, 0.85f),
                Polity = id => SkinPalette.Pick(Clays, id), Independent = C(0x8a7664), PolityRing = C(0xf3e4cb),
                Attacker = C(0xff6a48), Defender = C(0x8fb4d0), Front = C(0xf04030), FrontLine = C(0xf04030, 0.9f), Conquest = C(0x7c1f2c), Tribute = C(0xffd25c), Mute = C(0x4a2c1e),
                TechStops = new[] { C(0x4a2c1e), C(0x9a5a34), C(0xdc9a5a), C(0xf8e6b0) }, SoilStops = new[] { C(0x7a3a28), C(0xc08a4a), C(0x93a860) }, KnowerRing = C(0xa8d8d8), FirstInventorRing = C(0xffc050),
                TradeStops = new[] { C(0x4a2c1e), C(0x8f5a30), C(0xdca048), C(0xfbe6b0) }, ResourceStops = new[] { C(0x93a860), C(0xe0b850), C(0xe85038) }, Commodities = new[] { C(0xf3ece0), C(0xe08a50), C(0x78b8a8), C(0x8f98b8), C(0xc088d0) },
                OtherGoods = k => Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.45f, 0.9f), Staples = C(0xd8bc78),
                TradeLink = C(0xffd890), RoadRim = C(0x17110e), Danger = C(0xf04838), Pact = C(0x8fd080), Embargo = C(0xe070b8), Market = C(0xffcc50), NoWant = C(0x8a7a6c),
                Roles = new[] { C(0xf08050), C(0xffd25c), C(0xc8a0e0), C(0xf3ece0), C(0x90b0e0), C(0x80c8a8) }, MoodStops = new[] { C(0xf04838), C(0xa09080), C(0x90c878) }, PeopleStops = new[] { C(0x4a2c1e), C(0x8a5a40) },
                SpouseTie = C(0xffd25c), PatronTie = C(0xb8ac9c), RivalTie = C(0xf04838), FriendTie = C(0x90c878), KinTie = C(0xa8c8e8, 0.85f),
                Categories = new[] { C(0x90c0e0), C(0xb8c860), C(0xe0a060), C(0xe898c0), C(0xf0cc68), C(0xb8a8f0) },
                Reach = C(0xffe890), ReachBlocked = C(0xb8ac9c, 0.7f), Region = C(0x80d0c0, 0.6f), RegionLost = C(0xe07840, 0.8f), ClosedPass = C(0xc02820),
                Mote = C(0xffe8b8), Cues = new[] { C(0xff9a5c), C(0xf07898), C(0xf04838), C(0xc8a0e0), C(0xffd25c), C(0x90c878), C(0xb8d0e8), C(0xffd25c), C(0xffd25c), C(0x90c878), C(0x90c878) },
                Events = new[] { C(0xff9a5c), C(0xc8a0e0), C(0xffd25c), C(0xf04838) }, People = C(0xe08a52), TimeAxis = C(0xf3e4cb, 0.2f), Now = C(0xf3e4cb),
                Spark = C(0xe08a52), FoodBar = C(0xe08a52), SoilBar = C(0x93a860), TechBar = C(0xf3e4cb), NeedLow = C(0xe85038), NeedHigh = C(0x90c878), InfluenceBar = C(0xe08a52), PlayMark = C(0x17110e),
                ChartAxis = C(0xb8a48e), ChartGrid = C(0x4a3226), ChartCursor = C(0xf3e4cb, 0.6f),
                LinePeople = C(0xf3e4cb), LineTowns = C(0x93c070), LineTemples = C(0xffd25c), LineFood = C(0xd8a060), LineTech = C(0x90d0d0), LineSoil = C(0xc89850), LineInvention = C(0xa8c878), LineLoss = C(0xf07858),
                LineRealms = C(0xa8b8f0), LineLegitimacy = C(0xf0b870), LineConquest = C(0xd86090), LineRaids = C(0xb898e0), LineTrade = C(0xf8c860), LineRoads = C(0xd0b878), LineMarkets = C(0xf09048), LineMetal = C(0x9098b8),
                LineMood = C(0x90c890), LineAssassination = C(0xe83840), LineInfluence = C(0x90a8f0), LinePool = C(0xe8a0c8), LineHandDeaths = C(0xe85848), LineScore = C(0xffd25c),
                Decisions = new[] { C(0xa8b8f0), C(0xf8c860), C(0xc8a0e0), C(0xf07050) }, StripWar = C(0xe08a40), StripConquest = C(0xb01c28), StripPeace = C(0x5a4234),
            };
        }
    }
}
