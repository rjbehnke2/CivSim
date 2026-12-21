using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;

namespace CivSim.Viewer
{
    /// <summary>
    /// A small history the viewer records for itself while the world runs (Core keeps no time series). Call AfterStep
    /// after every season; when a year completes it takes one sample: world population, live settlements, standing
    /// temples and the famines, riots and raids that began that year; the holders of every idea that has ever been
    /// among the most held (TrackedIdeas at a sample); and each settlement's population, food stores (in years of
    /// need) and majority belief. Technology (M8): the mean techniques known per live settlement, the median soil
    /// quality of live settlements, the inventions and losses that year, and each settlement's techniques known and
    /// soil quality. Polities (M9): polities standing, the share of live settlements in a standing polity, the mean
    /// legitimacy of standing polities, and each settlement's polity (0: independent). Read-only over the world: no
    /// RNG, no state changes.
    ///
    /// Memory is bounded: when Capacity samples are held, neighbouring pairs merge (levels keep the later value, counts
    /// add up) and each later sample covers twice as many years (Stride). So below Capacity years there is exactly one
    /// sample per simulated year. Values are floats; float.NaN marks "not recorded" (an idea before it was tracked, a
    /// settlement before it was founded).
    /// </summary>
    public sealed class HistoryRecorder
    {
        public const int Capacity = 1000;
        /// <summary>The most held ideas at each sample start being tracked (and stay tracked).</summary>
        public const int TrackedIdeas = 10;

        /// <summary>Last year each sample covers, and how many years it covers.</summary>
        public readonly List<int> Years = new List<int>();
        public readonly List<int> Spans = new List<int>();
        public readonly List<float> Population = new List<float>();
        public readonly List<float> Settlements = new List<float>();
        public readonly List<float> Temples = new List<float>();
        /// <summary>Events that began in the years a sample covers (divide by Spans for a yearly rate).</summary>
        public readonly List<float> Famines = new List<float>();
        public readonly List<float> Riots = new List<float>();
        public readonly List<float> Raids = new List<float>();
        public readonly List<float> Inventions = new List<float>();
        public readonly List<float> Losses = new List<float>();
        /// <summary>Mean techniques known per live settlement, and the median soil quality of live settlements.</summary>
        public readonly List<float> MeanTechs = new List<float>();
        public readonly List<float> MedianSoil = new List<float>();
        /// <summary>Standing polities, the share (0..1) of live settlements in one, and their mean legitimacy (NaN: none).</summary>
        public readonly List<float> PolitiesStanding = new List<float>();
        public readonly List<float> InPolityShare = new List<float>();
        public readonly List<float> MeanLegitimacy = new List<float>();
        /// <summary>Holders per tracked idea id, aligned with Years.</summary>
        public readonly Dictionary<int, List<float>> IdeaHolders = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id, aligned with Years.</summary>
        public readonly Dictionary<int, List<float>> SettlementPopulation = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementFood = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementFaith = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementTechs = new Dictionary<int, List<float>>();
        public readonly Dictionary<int, List<float>> SettlementSoil = new Dictionary<int, List<float>>();
        /// <summary>Per settlement id: its polity id (0 independent or abandoned).</summary>
        public readonly Dictionary<int, List<float>> SettlementPolity = new Dictionary<int, List<float>>();

        public int Count { get { return Years.Count; } }
        /// <summary>Years per new sample (1 until the first merge).</summary>
        public int Stride { get; private set; } = 1;
        /// <summary>The year the world was at when recording began.</summary>
        public int StartYear { get; private set; }
        /// <summary>Completed years not yet in a sample (always 0 while Stride is 1).</summary>
        public int PendingYears { get; private set; }
        /// <summary>Bumped whenever samples change, so charts know when to redraw.</summary>
        public int Version { get; private set; }

        World world;
        int lastYear, chronicleSeen;
        float pendingFamines, pendingRiots, pendingRaids, pendingInventions, pendingLosses;
        const int EventKinds = 5;
        // Event counts by the year they began, for years not yet sampled.
        readonly Dictionary<int, float[]> eventsByYear = new Dictionary<int, float[]>();

        /// <summary>Forget everything and start recording this world from where it is now.</summary>
        public void Reset(World w)
        {
            world = w;
            Years.Clear(); Spans.Clear(); Population.Clear(); Settlements.Clear(); Temples.Clear();
            Famines.Clear(); Riots.Clear(); Raids.Clear(); Inventions.Clear(); Losses.Clear(); MeanTechs.Clear(); MedianSoil.Clear();
            PolitiesStanding.Clear(); InPolityShare.Clear(); MeanLegitimacy.Clear(); SettlementPolity.Clear();
            IdeaHolders.Clear(); SettlementPopulation.Clear(); SettlementFood.Clear(); SettlementFaith.Clear();
            SettlementTechs.Clear(); SettlementSoil.Clear();
            eventsByYear.Clear();
            Stride = 1;
            PendingYears = 0;
            pendingFamines = pendingRiots = pendingRaids = pendingInventions = pendingLosses = 0;
            StartYear = lastYear = w != null ? w.Year : 0;
            chronicleSeen = w != null ? w.Chronicle.Count : 0;
            Version++;
        }

        /// <summary>Called after each season: counts the new chronicle entries, and samples when a year has passed.</summary>
        public void AfterStep(World w)
        {
            if (w == null) return;
            if (w != world) Reset(w);
            for (int i = chronicleSeen; i < w.Chronicle.Count; i++)
            {
                var e = w.Chronicle[i];
                int k = e.Type == WorldEventType.Famine ? 0 : e.Type == WorldEventType.Riot ? 1 : e.Type == WorldEventType.Raid ? 2
                    : e.Type == WorldEventType.TechInvented ? 3 : e.Type == WorldEventType.TechLost ? 4 : -1;
                if (k < 0) continue;
                int y = World.YearOf(e.Season);
                if (!eventsByYear.TryGetValue(y, out var c)) eventsByYear[y] = c = new float[EventKinds];
                c[k]++;
            }
            chronicleSeen = w.Chronicle.Count;
            while (w.Year > lastYear)
            {
                if (eventsByYear.TryGetValue(lastYear, out var c))
                {
                    pendingFamines += c[0]; pendingRiots += c[1]; pendingRaids += c[2]; pendingInventions += c[3]; pendingLosses += c[4];
                    eventsByYear.Remove(lastYear);
                }
                lastYear++;
                PendingYears++;
                if (PendingYears >= Stride) Sample(w);
            }
        }

        void Sample(World w)
        {
            int n = Count;
            Years.Add(lastYear - 1);
            Spans.Add(PendingYears);
            Population.Add(w.Population);
            int alive = 0;
            foreach (var s in w.Settlements) if (s.Alive) alive++;
            Settlements.Add(alive);
            Temples.Add(StandingTemples(w));
            Famines.Add(pendingFamines); Riots.Add(pendingRiots); Raids.Add(pendingRaids);
            Inventions.Add(pendingInventions); Losses.Add(pendingLosses);
            pendingFamines = pendingRiots = pendingRaids = pendingInventions = pendingLosses = 0;
            MeanTechs.Add((float)MeanTechsKnown(w));
            MedianSoil.Add((float)MedianSoilQuality(w));
            PolitiesStanding.Add(StandingPolities(w));
            InPolityShare.Add((float)ShareInPolity(w));
            MeanLegitimacy.Add((float)MeanPolityLegitimacy(w));
            PendingYears = 0;

            foreach (var idea in TopIdeas(w, TrackedIdeas))
                if (!IdeaHolders.ContainsKey(idea.Id)) IdeaHolders[idea.Id] = Padded(n);
            foreach (var kv in IdeaHolders)
            {
                var idea = w.IdeaById(kv.Key);
                kv.Value.Add(idea.Extinct ? 0f : idea.Holders);
            }

            var p = w.Params;
            foreach (var s in w.Settlements)
            {
                if (!SettlementPopulation.TryGetValue(s.Id, out var pop))
                {
                    SettlementPopulation[s.Id] = pop = Padded(n);
                    SettlementFood[s.Id] = Padded(n);
                    SettlementFaith[s.Id] = Padded(n);
                    SettlementTechs[s.Id] = Padded(n);
                    SettlementSoil[s.Id] = Padded(n);
                    SettlementPolity[s.Id] = Padded(n);
                }
                double need = s.Alive ? Simulator.AnnualConsumption(s, p) : 0;
                pop.Add(s.Alive ? s.Population : 0);
                SettlementFood[s.Id].Add(need > 0 ? (float)(s.FoodStores / need) : 0f);
                SettlementFaith[s.Id].Add(s.Alive ? s.MajorityBelief : 0);
                SettlementTechs[s.Id].Add(s.Alive ? TechSystem.KnownCount(s) : 0);
                SettlementSoil[s.Id].Add(s.Alive ? (float)s.SoilQuality : float.NaN);
                SettlementPolity[s.Id].Add(PolityOfLive(w, s));
            }
            Version++;
            if (Count >= Capacity) Compact();
        }

        static List<float> Padded(int n)
        {
            var l = new List<float>(Math.Max(16, n + 1));
            for (int i = 0; i < n; i++) l.Add(float.NaN);
            return l;
        }

        /// <summary>Merge neighbouring samples: half as many, each later one covering twice the years.</summary>
        void Compact()
        {
            int half = Count / 2;
            for (int i = 0; i < half; i++)
            {
                int a = 2 * i, b = 2 * i + 1;
                Years[i] = Years[b];
                Spans[i] = Spans[a] + Spans[b];
                Famines[i] = Famines[a] + Famines[b];
                Riots[i] = Riots[a] + Riots[b];
                Raids[i] = Raids[a] + Raids[b];
                Inventions[i] = Inventions[a] + Inventions[b];
                Losses[i] = Losses[a] + Losses[b];
                MeanTechs[i] = MeanTechs[b];
                MedianSoil[i] = MedianSoil[b];
                PolitiesStanding[i] = PolitiesStanding[b];
                InPolityShare[i] = InPolityShare[b];
                MeanLegitimacy[i] = MeanLegitimacy[b];
                Population[i] = Population[b];
                Settlements[i] = Settlements[b];
                Temples[i] = Temples[b];
            }
            Trim(Years, half); Trim(Spans, half); Trim(Famines, half); Trim(Riots, half); Trim(Raids, half);
            Trim(Population, half); Trim(Settlements, half); Trim(Temples, half);
            Trim(Inventions, half); Trim(Losses, half); Trim(MeanTechs, half); Trim(MedianSoil, half);
            Trim(PolitiesStanding, half); Trim(InPolityShare, half); Trim(MeanLegitimacy, half);
            foreach (var d in new[] { IdeaHolders, SettlementPopulation, SettlementFood, SettlementFaith, SettlementTechs, SettlementSoil, SettlementPolity })
                foreach (var l in d.Values) { for (int i = 0; i < half; i++) l[i] = l[2 * i + 1]; Trim(l, half); }
            Stride *= 2;
            Version++;
        }

        static void Trim<T>(List<T> l, int n) { if (l.Count > n) l.RemoveRange(n, l.Count - n); }

        // ---------- shared definitions (the check uses these too) ----------

        public static int StandingTemples(World w)
        {
            int n = 0;
            foreach (var t in w.Temples) if (!t.Closed) n++;
            return n;
        }

        /// <summary>Polities not ended.</summary>
        public static int StandingPolities(World w)
        {
            int n = 0;
            foreach (var p in w.Polities) if (!p.Ended) n++;
            return n;
        }

        /// <summary>A live settlement's standing polity id, or 0 (independent, or abandoned).</summary>
        public static int PolityOfLive(World w, Settlement s)
        {
            return s.Alive && s.PolityId > 0 && !w.Polities[s.PolityId - 1].Ended ? s.PolityId : 0;
        }

        /// <summary>The share of live settlements in a standing polity (0 when none live).</summary>
        public static double ShareInPolity(World w)
        {
            int n = 0, inside = 0;
            foreach (var s in w.Settlements) if (s.Alive) { n++; if (PolityOfLive(w, s) > 0) inside++; }
            return n > 0 ? inside / (double)n : 0;
        }

        /// <summary>The mean legitimacy of standing polities (unweighted; NaN when none stand).</summary>
        public static double MeanPolityLegitimacy(World w)
        {
            int n = 0; double sum = 0;
            foreach (var p in w.Polities) if (!p.Ended) { n++; sum += p.Legitimacy; }
            return n > 0 ? sum / n : double.NaN;
        }

        /// <summary>Mean TechSystem.KnownCount over live settlements (0 when none).</summary>
        public static double MeanTechsKnown(World w)
        {
            int n = 0; long k = 0;
            foreach (var s in w.Settlements) if (s.Alive) { n++; k += TechSystem.KnownCount(s); }
            return n > 0 ? k / (double)n : 0;
        }

        /// <summary>Median SoilQuality over live settlements (the mean of the middle two for an even count; NaN when none).</summary>
        public static double MedianSoilQuality(World w)
        {
            var q = new List<double>();
            foreach (var s in w.Settlements) if (s.Alive) q.Add(s.SoilQuality);
            if (q.Count == 0) return double.NaN;
            q.Sort();
            int m = q.Count / 2;
            return q.Count % 2 == 1 ? q[m] : 0.5 * (q[m - 1] + q[m]);
        }

        /// <summary>Live ideas by holders, most first (ties: lower id).</summary>
        public static List<Idea> TopIdeas(World w, int max)
        {
            var live = new List<Idea>();
            foreach (var i in w.Ideas) if (!i.Extinct && i.Holders > 0) live.Add(i);
            live.Sort((a, b) => a.Holders != b.Holders ? b.Holders.CompareTo(a.Holders) : a.Id.CompareTo(b.Id));
            if (live.Count > max) live.RemoveRange(max, live.Count - max);
            return live;
        }

        /// <summary>The tracked ideas with the most holders at the last sample, most first.</summary>
        public List<int> TopTrackedIdeas(int max)
        {
            var ids = new List<int>();
            if (Count == 0) return ids;
            foreach (var kv in IdeaHolders) if (kv.Value[Count - 1] > 0) ids.Add(kv.Key);
            ids.Sort((a, b) => { float x = IdeaHolders[a][Count - 1], y = IdeaHolders[b][Count - 1]; return x != y ? y.CompareTo(x) : a.CompareTo(b); });
            if (ids.Count > max) ids.RemoveRange(max, ids.Count - max);
            return ids;
        }

        /// <summary>A count series as a yearly rate (count / years covered).</summary>
        public float PerYear(List<float> counts, int i) { return counts[i] / Math.Max(1, Spans[i]); }
    }
}
