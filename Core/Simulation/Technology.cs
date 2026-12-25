using System;
using System.Collections.Generic;
using CivSim.Core.Definitions;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    public enum TechDomain { Farming, Storage, Craft, War, Health, Knowledge }

    /// <summary>What drives a technology's invention beyond the general rate: a recent hardship (need), or a site's
    /// endowment (resource).</summary>
    public enum TechNeed { None, Famine, Raid, Plague }
    public enum TechResource { None, Fertility, Materials }

    /// <summary>An authored technology (M8). Timing and place of invention emerge from conditions; the effects are
    /// multipliers on the settlement's production, storage, defense, health and invention.</summary>
    public sealed class TechDef
    {
        public int Id;
        public string Name;
        public TechDomain Domain;
        /// <summary>1-3: higher tiers are harder to invent and need more people to keep.</summary>
        public int Tier;
        public int[] Prereqs = new int[0];
        public TechNeed Need;
        public TechResource Resource;
        public double Yield = 1, Craft = 1, Spoilage = 1, Plague = 1, Invention = 1, Degrade = 1, Defense = 0;
        /// <summary>A technique no settlement can invent or be taught (a data pack's way to take one out of a world;
        /// entries are never removed, since the code and the saves refer to them by index). Default false.</summary>
        public bool Disabled; // M16 data: packs may disable a technique
    }

    /// <summary>The authored technology list: the 14 built-in techniques (the constants, which the rules refer to), then
    /// any a data pack adds (M16, DataPack.Apply replaces the whole array). Arrays sized by Count are made when a world
    /// or settlement is, so a pack that adds techniques is installed before the worlds that use it are made.</summary>
    public static class Techs
    {
        /// <summary>How many techniques the code defines (the constants below); added ones follow them.</summary>
        public const int BuiltinCount = 14; // M16 data: added techniques come after the built-in ones

        public const int Irrigation = 0, Plough = 1, CropRotation = 2, Granaries = 3, Pottery = 4, Bronze = 5, Iron = 6,
            Palisades = 7, BronzeArms = 8, Medicine = 9, Sanitation = 10, Writing = 11, Calendar = 12, Mathematics = 13;

        public static TechDef[] All = // M16 data: no longer readonly, so a pack can install a longer table
        {
            new TechDef { Id = Irrigation, Name = "irrigation", Domain = TechDomain.Farming, Tier = 1, Need = TechNeed.Famine, Resource = TechResource.Fertility, Yield = 1.12, Degrade = 1.5 },
            new TechDef { Id = Plough, Name = "the plough", Domain = TechDomain.Farming, Tier = 1, Need = TechNeed.Famine, Resource = TechResource.Fertility, Yield = 1.15, Degrade = 1.3 },
            new TechDef { Id = CropRotation, Name = "crop rotation", Domain = TechDomain.Farming, Tier = 2, Prereqs = new[] { Plough }, Need = TechNeed.Famine, Resource = TechResource.Fertility, Yield = 1.05, Degrade = 0.4 },
            new TechDef { Id = Granaries, Name = "granaries", Domain = TechDomain.Storage, Tier = 1, Need = TechNeed.Famine, Spoilage = 0.8 },
            new TechDef { Id = Pottery, Name = "pottery", Domain = TechDomain.Craft, Tier = 1, Resource = TechResource.Materials, Craft = 1.1 },
            new TechDef { Id = Bronze, Name = "bronze working", Domain = TechDomain.Craft, Tier = 2, Prereqs = new[] { Pottery }, Resource = TechResource.Materials, Craft = 1.2, Defense = 0.04 },
            new TechDef { Id = Iron, Name = "iron working", Domain = TechDomain.Craft, Tier = 3, Prereqs = new[] { Bronze }, Resource = TechResource.Materials, Craft = 1.15, Yield = 1.08, Defense = 0.04 },
            new TechDef { Id = Palisades, Name = "palisades", Domain = TechDomain.War, Tier = 1, Need = TechNeed.Raid, Defense = 0.08 },
            new TechDef { Id = BronzeArms, Name = "bronze arms", Domain = TechDomain.War, Tier = 2, Prereqs = new[] { Bronze }, Need = TechNeed.Raid, Defense = 0.06 },
            new TechDef { Id = Medicine, Name = "herbal medicine", Domain = TechDomain.Health, Tier = 1, Need = TechNeed.Plague, Plague = 0.85 },
            new TechDef { Id = Sanitation, Name = "sanitation", Domain = TechDomain.Health, Tier = 2, Prereqs = new[] { Medicine }, Need = TechNeed.Plague, Plague = 0.85 },
            new TechDef { Id = Writing, Name = "writing", Domain = TechDomain.Knowledge, Tier = 2, Invention = 1.4 },
            new TechDef { Id = Calendar, Name = "the calendar", Domain = TechDomain.Knowledge, Tier = 2, Prereqs = new[] { Writing }, Yield = 1.05, Invention = 1.1 },
            new TechDef { Id = Mathematics, Name = "mathematics", Domain = TechDomain.Knowledge, Tier = 3, Prereqs = new[] { Writing }, Craft = 1.05, Invention = 1.3 },
        };

        public static int Count { get { return All.Length; } }
    }

    /// <summary>
    /// Technology (M8), once a year in spring before the links step (so trade totals are last year's):
    ///   1. needs: famines, raids and plagues of the past year add to decaying memories that push related inventions
    ///   2. invention: each settlement may invent each technology whose prerequisites it knows, at a rate set by the
    ///      tier, need, its land or materials, its people's curiosity and scholarship, its size and its trade
    ///   3. spread: a known technology passes along links (more with trade) to settlements that know its prerequisites
    ///   4. loss: a settlement too small to keep a technology for TechLossYears forgets it (dark ages)
    ///   5. soil: land worked harder than the traditional fallow allows loses quality; rested land recovers
    /// Effects (cached per settlement in Recompute): harvest x Yield, goods made x Craft, spoilage x Spoilage, plague
    /// deaths x Plague, raid defense + Defense, invention x Invention, soil loss x Degrade.
    /// </summary>
    public static partial class TechSystem
    {
        public const ulong TechStreamTag = 0x7EC4, ContactStreamTag = 0xC0C7;

        public static bool Knows(Settlement s, int tech) { return s.Techs != null && s.Techs[tech]; }

        public static void Step(World w)
        {
            var p = w.Params;
            int n = w.Settlements.Count, nT = Techs.Count;
            var rng = new Pcg32(SeedMix.Of(w.Seed, (ulong)(uint)w.Season, TechStreamTag));
            foreach (var s in w.Settlements) Ensure(s);

            // 1-2. Needs and invention (fixed draws: one per settlement and technology).
            for (int si = 0; si < n; si++)
            {
                var s = w.Settlements[si];
                var u = new double[nT];
                for (int t = 0; t < nT; t++) u[t] = rng.NextDouble();
                if (!s.Alive || s.Population <= 0) continue;
                Remember(w, s);
                if (w.Season < 0) continue;
                double general = General(w, s), scholar = LocalFigures.Invention(w, s);
                for (int t = 0; t < nT; t++)
                {
                    var d = Techs.All[t];
                    if (s.Techs[t] || d.Disabled || !PrereqsKnown(s, d)) continue; // M16 data: a disabled technique is never invented
                    double rate = Rate(w, s, d, general);
                    if (u[t] >= rate * scholar) continue;
                    Learn(w, s, t, s.Id);
                    var ev = w.NewEvent(WorldEventType.TechInvented, s, 0);
                    ev.Detail = d.Name;
                    if (u[t] >= rate) LocalFigures.Invented(w, s, ev);
                    var cause = NeedEvent(s, d);
                    if (cause != null) ev.Causes.Add(cause.Id);
                    s.TechEvent[t] = ev.Id;
                    w.TechInventions[t]++;
                    if (w.TechFirst[t] == 0) w.TechFirst[t] = ev.Id;
                    Simulator.Remember(s, ev, p);
                }
            }
            if (w.Season < 0) { foreach (var s in w.Settlements) Recompute(s, w.Params); return; }

            // 3. Spread along links, from the state at the start of this pass.
            var known = new bool[n][];
            for (int si = 0; si < n; si++) known[si] = (bool[])w.Settlements[si].Techs.Clone();
            foreach (var e in w.Edges)
            {
                var a = Links.At(w, e.A); var b = Links.At(w, e.B);
                double ua = rng.NextDouble(), ub = rng.NextDouble();
                if (a == null || b == null || !a.Alive || !b.Alive || a.Population <= 0 || b.Population <= 0) continue;
                double need = Simulator.AnnualConsumption(a, p) + Simulator.AnnualConsumption(b, p);
                double trade = p.TradeEnabled ? TradeSystem.LinkTrade(w, a, b) // M11: techniques travel with merchants
                    : Math.Min(1, (a.FoodTradedYear + b.FoodTradedYear + a.GoodsTradedYear + b.GoodsTradedYear) / Math.Max(1, 0.1 * need));
                double chance = p.TechSpread * Map.Access(e.Distance, p) * (1 + p.TechTradeWeight * trade) * LocalFigures.Teaching(w, a, b);
                // One draw per direction picks the first teachable technology in a shuffled-by-draw order.
                SpreadOne(w, known[a.Id - 1], b, a.Id, chance, ua);
                SpreadOne(w, known[b.Id - 1], a, b.Id, chance, ub);
            }

            // Caravans and distant traders (M11): one draw per contact, from its own stream.
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Population <= 0 || s.Contacts.Count == 0) continue;
                var crng = new Pcg32(SeedMix.Of(w.Seed, (ulong)s.Id, (ulong)(uint)w.Season, ContactStreamTag));
                foreach (var (from, str) in s.Contacts)
                {
                    double u = crng.NextDouble();
                    var o = w.Settlements[from - 1];
                    if (o.Techs == null) continue;
                    SpreadOne(w, known[o.Id - 1], s, o.Id, p.TechSpread * p.ContactIdeas * str, u);
                }
            }

            // 4-5. Loss and soil.
            foreach (var s in w.Settlements)
            {
                if (!s.Alive || s.Population <= 0) continue;
                long pop = s.Population;
                double lossYears = LocalFigures.LossYears(w, s);
                for (int t = 0; t < nT; t++)
                {
                    if (!s.Techs[t]) continue;
                    var d = Techs.All[t];
                    double keep = p.TechKeepPopulation[d.Tier - 1] * p.PopulationPerSettlement;
                    bool deficit = pop < keep || (d.Domain == TechDomain.Craft && Economy.Labor(w, s, Economy.Artisan) < p.TechKeepArtisans * pop);
                    s.TechDeficit[t] = deficit ? s.TechDeficit[t] + 1 : 0;
                    if (s.TechDeficit[t] < lossYears || Dependents(s, t)) continue;
                    s.Techs[t] = false; s.TechDeficit[t] = 0;
                    var ev = w.NewEvent(WorldEventType.TechLost, s, 0);
                    ev.Detail = d.Name;
                    ev.Causes.Add(s.TechEvent[t]);
                    for (int i = s.Recent.Count - 1; i >= 0; i--)
                    {
                        var r = s.Recent[i];
                        if (r.Type == WorldEventType.Famine || r.Type == WorldEventType.Plague || r.Type == WorldEventType.Raid) { ev.Causes.Add(r.Id); break; }
                    }
                    w.TechLosses[t]++;
                }
                Soil(w, s);
                Recompute(s, w.Params);
            }
        }

        /// <summary>At most one technology passes per link and direction a year: each teachable one with probability
        /// `chance` (capped at 1 in all), chosen by the same draw.</summary>
        /// <summary>This year's chance that a settlement invents a technology (0 if known or its prerequisites aren't).</summary>
        public static double InventionRate(World w, Settlement s, int tech)
        {
            Ensure(s);
            var d = Techs.All[tech];
            if (s.Techs[tech] || d.Disabled || !PrereqsKnown(s, d)) return 0; // M16 data
            return Rate(w, s, d, General(w, s)) * LocalFigures.Invention(w, s);
        }

        private static double Rate(World w, Settlement s, TechDef d, double general)
        {
            var p = w.Params;
            return p.TechBase * Math.Pow(p.TechTierFactor, d.Tier - 1) * general * NeedFactor(s, d, p) * ResourceFactor(w, s, d, p);
        }

        private static void SpreadOne(World w, bool[] from, Settlement to, int fromId, double chance, double u)
        {
            var teach = new List<int>();
            for (int t = 0; t < Techs.Count; t++) if (from[t] && !to.Techs[t] && !Techs.All[t].Disabled && PrereqsKnown(to, Techs.All[t])) teach.Add(t); // M16 data: nor taught
            if (teach.Count == 0) return;
            double any = Math.Min(1, chance * teach.Count);
            if (u >= any) return;
            Learn(w, to, teach[Math.Min(teach.Count - 1, (int)(u / any * teach.Count))], fromId);
        }

        private static void Learn(World w, Settlement s, int t, int from)
        {
            s.Techs[t] = true; s.TechDeficit[t] = 0; s.TechSince[t] = w.Season; s.TechFrom[t] = from;
            if (from != s.Id) s.TechEvent[t] = w.TechFirst[t];
        }

        private static bool PrereqsKnown(Settlement s, TechDef d)
        {
            foreach (var q in d.Prereqs) if (!s.Techs[q]) return false;
            return true;
        }

        /// <summary>A technology another known one depends on is kept while the dependent is.</summary>
        private static bool Dependents(Settlement s, int t)
        {
            foreach (var d in Techs.All) if (s.Techs[d.Id] && Array.IndexOf(d.Prereqs, t) >= 0) return true;
            return false;
        }

        /// <summary>The settlement-wide invention multiplier: curiosity and scholarship, size, trade, knowledge techs.</summary>
        public static double General(World w, Settlement s)
        {
            var p = w.Params;
            double cur = 0, sch = 0; long adults = 0;
            for (int b = p.AdultBandMin; b <= p.AdultBandMax; b++)
                foreach (var c in s.Bands[b])
                {
                    cur += c.AxisMean(DefaultDefs.Curiosity) * c.Count; sch += c.SkillMean(DefaultDefs.Scholarship) * c.Count; adults += c.Count;
                }
            if (adults > 0) { cur /= adults; sch /= adults; }
            double literacy = Math.Exp(p.TechCuriosity * cur) * (1 + p.TechScholarship * sch);
            double scale = Math.Pow(Math.Max(0.05, s.Population / (double)p.PopulationPerSettlement), p.TechScale);
            double need = Simulator.AnnualConsumption(s, p);
            double trade = Math.Min(1, (s.FoodTradedYear + s.GoodsTradedYear) / Math.Max(1, 0.1 * need));
            return literacy * scale * (1 + p.TechContact * trade) * s.TechInvention;
        }

        private static double NeedFactor(Settlement s, TechDef d, SimParams p)
        {
            double m = d.Need == TechNeed.Famine ? s.FamineMemory : d.Need == TechNeed.Raid ? s.RaidMemory : d.Need == TechNeed.Plague ? s.PlagueMemory : 0;
            return d.Need == TechNeed.None ? 1 : p.TechNeedFloor + p.TechNeedWeight * m;
        }

        private static double ResourceFactor(World w, Settlement s, TechDef d, SimParams p)
        {
            double x = d.Resource == TechResource.Fertility ? w.Sites[s.SiteId - 1].Fertility : d.Resource == TechResource.Materials ? s.Materials : 1;
            return Math.Pow(Math.Max(0.05, x), p.TechResourcePower);
        }

        /// <summary>Hardships of the past year (by severity) add to decaying memories.</summary>
        private static void Remember(World w, Settlement s)
        {
            var p = w.Params;
            s.FamineMemory *= p.TechNeedMemory; s.RaidMemory *= p.TechNeedMemory; s.PlagueMemory *= p.TechNeedMemory;
            foreach (var e in s.Recent)
            {
                if (e.Settlement != s.Id || w.Season - e.Season > 4 || e.Season < s.NeedsSeenUntil) continue;
                if (e.Type == WorldEventType.Famine) s.FamineMemory += Math.Max(0.1, e.Severity);
                else if (e.Type == WorldEventType.Raid) s.RaidMemory += e.Severity;
                else if (e.Type == WorldEventType.Plague) s.PlagueMemory += e.Severity;
            }
            s.NeedsSeenUntil = w.Season;
        }

        private static WorldEvent NeedEvent(Settlement s, TechDef d)
        {
            var type = d.Need == TechNeed.Famine ? WorldEventType.Famine : d.Need == TechNeed.Raid ? WorldEventType.Raid : d.Need == TechNeed.Plague ? WorldEventType.Plague : (WorldEventType)(-1);
            WorldEvent best = null;
            foreach (var e in s.Recent) if (e.Type == type && e.Settlement == s.Id && (best == null || e.Severity >= best.Severity)) best = e;
            return best;
        }

        /// <summary>Soil: worked beyond the traditional intensity (labor against the original land), land loses quality (faster with some techniques,
        /// slower with rotation); below it, it recovers. Land = base land x quality.</summary>
        private static void Soil(World w, Settlement s)
        {
            var p = w.Params;
            if (s.LandBase <= 0) s.LandBase = s.Land;
            double tools = Economy.ToolMultiplier(w, s);
            // Against the land's original extent: worn land doesn't make the same labor look harder (no runaway).
            double intensity = 1 - Math.Exp(-p.BaseProductivity * s.FarmLabor * tools / Math.Max(1e-9, s.LandBase));
            s.SoilIntensity = intensity;
            double over = intensity - p.SoilSustainable;
            if (over > 0) s.SoilQuality -= p.SoilDegrade * over * s.TechDegrade * s.SoilQuality;
            else s.SoilQuality += p.SoilRecovery * (-over) * (1 - s.SoilQuality);
            s.SoilQuality = Math.Max(p.SoilFloor, Math.Min(1, s.SoilQuality));
            s.Land = s.LandBase * s.SoilQuality;
        }

        public static void Ensure(Settlement s)
        {
            if (s.Techs != null) return;
            int nT = Techs.Count;
            s.Techs = new bool[nT]; s.TechDeficit = new int[nT]; s.TechSince = new int[nT]; s.TechFrom = new int[nT]; s.TechEvent = new ulong[nT];
        }

        /// <summary>Settlers take their home's knowledge with them.</summary>
        public static void Inherit(World w, Settlement child, Settlement parent)
        {
            Ensure(child); Ensure(parent);
            for (int t = 0; t < Techs.Count; t++)
                if (parent.Techs[t]) { child.Techs[t] = true; child.TechSince[t] = w.Season; child.TechFrom[t] = parent.Id; child.TechEvent[t] = parent.TechEvent[t]; }
            Recompute(child, w.Params);
        }

        /// <summary>Cached effects of the known techniques. With params and trade (M11), metalworking works in
        /// proportion to the supply of its metals (copper and tin for bronze and bronze arms, iron for iron working; at
        /// least MetalFloor), and salt cuts spoilage.</summary>
        public static void Recompute(Settlement s, SimParams p = null)
        {
            double y = 1, c = 1, sp = 1, pl = 1, inv = 1, dg = 1, def = 0;
            bool trade = p != null && p.TradeEnabled && s.Supply != null;
            if (s.Techs != null)
                for (int t = 0; t < Techs.Count; t++)
                {
                    if (!s.Techs[t]) continue;
                    var d = Techs.All[t];
                    double m = 1;
                    if (trade && (t == Techs.Bronze || t == Techs.BronzeArms)) m = p.MetalFloor + (1 - p.MetalFloor) * Math.Min(s.Supply[(int)Commodity.Copper], s.Supply[(int)Commodity.Tin]);
                    else if (trade && t == Techs.Iron) m = p.MetalFloor + (1 - p.MetalFloor) * s.Supply[(int)Commodity.Iron];
                    y *= 1 + m * (d.Yield - 1); c *= 1 + m * (d.Craft - 1); sp *= d.Spoilage; pl *= d.Plague; inv *= d.Invention; dg *= d.Degrade; def += m * d.Defense;
                }
            if (trade) sp *= 1 - p.SaltPreserve * s.Supply[(int)Commodity.Salt];
            s.TechYield = y; s.TechCraft = c; s.TechSpoilage = sp; s.TechPlague = pl; s.TechInvention = inv; s.TechDegrade = dg; s.TechDefense = def;
        }

        public static int KnownCount(Settlement s)
        {
            int k = 0;
            if (s.Techs != null) foreach (var x in s.Techs) if (x) k++;
            return k;
        }
    }
}
