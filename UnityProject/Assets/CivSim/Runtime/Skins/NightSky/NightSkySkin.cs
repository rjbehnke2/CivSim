using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The first look Kleio had: towns as stars in a deep blue sky, realms as constellations, floating round-cornered
    /// cards, soft chords and small bells.</summary>
    public sealed class NightSkySkin : Skin
    {
        public override string Id { get { return "night"; } }
        public override string Name { get { return "Night Sky"; } }
        public override string About { get { return "Towns shine like stars, and realms are constellations. Slow chords and small bells."; } }
        public override string Folder { get { return "NightSky"; } }
        public override MapSkin NewMap() { return new NightSkyMap(); }
        public override SkinTimeline NewTimeline() { return new NightSkyTimeline(); }
        protected override SkinSounds MakeSounds() { return new NightSkySounds(); }

        protected override SkinPalette MakePalette()
        {
            var gold = new Color(1f, 0.82f, 0.48f);
            return new SkinPalette
            {
                Backdrop = new Color(0.04f, 0.063f, 0.16f),
                Empty = new Color(0.56f, 0.63f, 0.9f, 0.4f), Normal = new Color(0.5f, 0.88f, 0.69f), Famine = new Color(1f, 0.42f, 0.36f), Riot = new Color(1f, 0.82f, 0.35f),
                Link = new Color(0.56f, 0.63f, 0.9f, 0.24f), Selection = Color.white, MarkerOutline = new Color(0.05f, 0.07f, 0.18f, 0.95f),
                Faith = id => SkinPalette.Hue(id, 0.07, id % 3 == 1 ? 0.42f : 0.58f, id % 2 == 0 ? 1f : 0.9f),
                NoFaith = new Color(0.72f, 0.75f, 0.86f), HolySite = new Color(1f, 0.84f, 0.3f), Rivalry = new Color(0.95f, 0.22f, 0.2f, 0.85f),
                Polity = id => SkinPalette.Hue(id, 0.53, id % 3 == 0 ? 0.42f : id % 3 == 1 ? 0.52f : 0.62f, id % 2 == 0 ? 1f : 0.92f),
                Independent = new Color(0.87f, 0.9f, 1f), PolityRing = new Color(1f, 1f, 1f, 0.9f),
                Attacker = new Color(0.97f, 0.36f, 0.25f), Defender = new Color(0.38f, 0.62f, 1f), Front = new Color(0.95f, 0.12f, 0.12f), FrontLine = new Color(0.95f, 0.15f, 0.15f, 0.9f),
                Conquest = new Color(0.62f, 0.05f, 0.1f), Tribute = new Color(1f, 0.82f, 0.32f, 0.95f), Mute = new Color(0.16f, 0.2f, 0.42f),
                TechStops = new[] { new Color(0.22f, 0.25f, 0.42f), new Color(0.2f, 0.55f, 0.66f), new Color(0.55f, 0.82f, 0.5f), new Color(0.98f, 0.92f, 0.45f) },
                SoilStops = new[] { new Color(0.62f, 0.33f, 0.18f), new Color(0.8f, 0.66f, 0.3f), new Color(0.36f, 0.72f, 0.34f) },
                KnowerRing = new Color(0.45f, 0.9f, 1f), FirstInventorRing = new Color(1f, 0.75f, 0.2f),
                TradeStops = new[] { new Color(0.22f, 0.24f, 0.3f), new Color(0.55f, 0.45f, 0.3f), new Color(0.95f, 0.75f, 0.3f), new Color(1f, 0.95f, 0.7f) },
                ResourceStops = new[] { new Color(0.36f, 0.72f, 0.4f), new Color(0.92f, 0.82f, 0.3f), new Color(0.93f, 0.35f, 0.22f) },
                Commodities = new[] { new Color(0.95f, 0.95f, 0.97f), new Color(0.88f, 0.52f, 0.25f), new Color(0.42f, 0.78f, 0.72f), new Color(0.5f, 0.56f, 0.75f), new Color(0.78f, 0.45f, 0.92f) },
                OtherGoods = k => Color.HSVToRGB((0.13f + 0.618034f * k) % 1f, 0.5f, 0.92f),
                Staples = new Color(0.86f, 0.76f, 0.45f), TradeLink = new Color(1f, 0.86f, 0.5f), RoadRim = new Color(0.08f, 0.08f, 0.1f, 0.95f), Danger = new Color(0.95f, 0.15f, 0.12f, 0.95f),
                Pact = new Color(0.3f, 0.88f, 0.45f), Embargo = new Color(0.95f, 0.25f, 0.75f), Market = new Color(1f, 0.8f, 0.25f), NoWant = new Color(0.55f, 0.56f, 0.6f),
                Roles = new[] { new Color(0.95f, 0.45f, 0.25f), new Color(1f, 0.84f, 0.3f), new Color(0.75f, 0.5f, 0.95f), new Color(0.95f, 0.95f, 0.98f), new Color(0.45f, 0.65f, 0.95f), new Color(0.4f, 0.85f, 0.7f), new Color(0.95f, 0.55f, 0.7f), new Color(0.75f, 0.8f, 0.35f), new Color(0.35f, 0.85f, 0.95f) },
                MoodStops = new[] { new Color(0.93f, 0.25f, 0.2f), new Color(0.62f, 0.63f, 0.66f), new Color(0.35f, 0.88f, 0.4f) },
                PeopleStops = new[] { new Color(0.24f, 0.26f, 0.3f), new Color(0.36f, 0.42f, 0.55f) },
                SpouseTie = new Color(1f, 0.8f, 0.25f, 0.95f), PatronTie = new Color(0.72f, 0.74f, 0.78f, 0.95f), RivalTie = new Color(0.95f, 0.2f, 0.18f, 0.95f),
                FriendTie = new Color(0.35f, 0.88f, 0.4f, 0.95f), KinTie = new Color(0.6f, 0.8f, 1f, 0.8f),
                Categories = new[] { new Color(0.4f, 0.75f, 1f), new Color(0.72f, 0.9f, 0.25f), new Color(0.85f, 0.6f, 0.3f), new Color(0.95f, 0.5f, 0.85f), new Color(0.95f, 0.82f, 0.3f), new Color(0.62f, 0.5f, 1f) },
                Reach = new Color(1f, 1f, 0.55f, 0.95f), ReachBlocked = new Color(0.75f, 0.75f, 0.78f, 0.7f), Region = new Color(0.35f, 0.9f, 0.8f, 0.55f), RegionLost = new Color(0.9f, 0.45f, 0.2f, 0.75f),
                ClosedPass = new Color(0.75f, 0.12f, 0.1f, 0.95f),
                Mote = new Color(1f, 0.93f, 0.75f),
                Cues = new[]
                {
                    new Color(1f, 0.61f, 0.36f), new Color(1f, 0.45f, 0.62f), new Color(1f, 0.25f, 0.28f), new Color(0.84f, 0.63f, 1f), new Color(1f, 0.85f, 0.3f), new Color(0.5f, 1f, 0.75f),
                    new Color(0.7f, 0.85f, 1f), gold, gold, new Color(0.5f, 1f, 0.75f), new Color(0.5f, 1f, 0.75f),
                },
                Events = new[] { new Color(1f, 0.61f, 0.54f), new Color(0.84f, 0.63f, 1f), gold, new Color(0.98f, 0.36f, 0.42f) },
                People = new Color(0.56f, 0.72f, 1f), TimeAxis = new Color(1, 1, 1, 0.08f), Now = Color.white,
                Spark = gold, FoodBar = new Color(1f, 0.7f, 0.42f), SoilBar = new Color(0.5f, 0.88f, 0.69f), TechBar = new Color(0.56f, 0.72f, 1f),
                NeedLow = new Color(0.9f, 0.35f, 0.25f), NeedHigh = new Color(0.4f, 0.8f, 0.45f), InfluenceBar = new Color(0.55f, 0.7f, 1f), PlayMark = new Color(0.08f, 0.11f, 0.27f),
                ChartAxis = new Color(0.64f, 0.68f, 0.86f), ChartGrid = new Color(0.22f, 0.27f, 0.5f), ChartCursor = new Color(1f, 1f, 1f, 0.6f),
                LinePeople = new Color(0.55f, 0.8f, 0.95f), LineTowns = new Color(0.42f, 0.78f, 0.45f), LineTemples = new Color(1f, 0.84f, 0.3f), LineFood = new Color(0.85f, 0.7f, 0.4f),
                LineTech = new Color(0.45f, 0.9f, 1f), LineSoil = new Color(0.8f, 0.66f, 0.3f), LineInvention = new Color(0.55f, 0.82f, 0.5f), LineLoss = new Color(0.93f, 0.45f, 0.35f),
                LineRealms = new Color(0.62f, 0.72f, 1f), LineLegitimacy = new Color(1f, 0.78f, 0.45f), LineConquest = new Color(0.85f, 0.3f, 0.6f), LineRaids = new Color(0.7f, 0.55f, 0.95f),
                LineTrade = new Color(1f, 0.82f, 0.4f), LineRoads = new Color(0.86f, 0.76f, 0.45f), LineMarkets = new Color(1f, 0.6f, 0.25f), LineMetal = new Color(0.5f, 0.56f, 0.75f),
                LineMood = new Color(0.55f, 0.85f, 0.6f), LineAssassination = new Color(0.9f, 0.15f, 0.2f),
                LineInfluence = new Color(0.55f, 0.7f, 1f), LinePool = new Color(0.95f, 0.6f, 0.85f), LineHandDeaths = new Color(0.9f, 0.3f, 0.3f), LineScore = new Color(1f, 0.84f, 0.3f),
                Decisions = new[] { new Color(0.62f, 0.72f, 1f), new Color(1f, 0.82f, 0.4f), new Color(0.78f, 0.5f, 0.95f), new Color(0.97f, 0.36f, 0.25f) },
                StripWar = new Color(0.95f, 0.55f, 0.2f), StripConquest = new Color(0.9f, 0.1f, 0.15f), StripPeace = new Color(0.3f, 0.33f, 0.38f),
            };
        }
    }
}
