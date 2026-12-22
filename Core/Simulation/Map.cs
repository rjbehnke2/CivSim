using System;
using System.Collections.Generic;
using CivSim.Core.Rng;

namespace CivSim.Core.Simulation
{
    /// <summary>A place on the map (M5, Q2: abstract graph). Settled or empty; empty sites can be founded later.</summary>
    public sealed class Site
    {
        public int Id;
        public double X, Y;
        /// <summary>Food per year at saturating labor (the land's carrying capacity), fertility included.</summary>
        public double Land;
        /// <summary>Land quality relative to the average site (log-normal, spatially smoothed).</summary>
        public double Fertility;
        /// <summary>Craft resources (timber, stone, ore) relative to average: multiplies artisans' output.</summary>
        public double Materials;
        public double ClimateVolatility;
        /// <summary>Commodity deposits here (M11, Commodities.All order); set by TradeSystem.Setup.</summary>
        public bool[] Deposits;
        public readonly List<SiteLink> Links = new List<SiteLink>();
        /// <summary>The settlement here, or 0 when empty.</summary>
        public int SettlementId;
    }

    public struct SiteLink
    {
        public int To;
        public double Distance;
    }

    /// <summary>An undirected link, listed once (A &lt; B), for passes over every pair of neighbours.</summary>
    public struct Edge
    {
        public int A, B;
        public double Distance;
    }

    /// <summary>
    /// Map generation: sites scattered with a minimum spacing (dart throwing) on a square whose area gives one site per
    /// unit, linked to their nearest neighbours plus a minimum spanning tree so the graph is connected. Terrain
    /// (fertility, materials) is log-normal and smoothed once over the links, so neighbours resemble each other.
    /// Its own RNG stream (MapStreamTag): the map depends only on the seed and params.
    /// </summary>
    public static class Map
    {
        public const ulong MapStreamTag = 0x3A9;

        public static List<Site> Generate(SimParams p, ulong seed, out List<Edge> edges)
        {
            var rng = new Pcg32(SeedMix.Of(seed, MapStreamTag));
            int n = Math.Max(p.Settlements, (int)Math.Ceiling(p.Settlements * (1 + p.SiteSurplus)));
            double side = Math.Sqrt(n), minD = p.SiteMinDistance;
            var sites = new List<Site>();
            int tries = 0;
            while (sites.Count < n)
            {
                double x = side * rng.NextDouble(), y = side * rng.NextDouble();
                bool ok = true;
                // Relax the spacing if the square is getting full, so generation always ends.
                double d2 = tries > 200 * n ? 0 : minD * minD;
                foreach (var s in sites) if ((s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y) < d2) { ok = false; break; }
                tries++;
                if (!ok) continue;
                sites.Add(new Site { Id = sites.Count + 1, X = x, Y = y });
            }

            // Links: k nearest neighbours (symmetric), then a minimum spanning tree (Prim) for connectivity.
            var linked = new HashSet<long>();
            edges = new List<Edge>();
            for (int i = 0; i < n; i++)
            {
                var order = new List<int>();
                for (int j = 0; j < n; j++) if (j != i) order.Add(j);
                int ii = i;
                order.Sort((a, b) => { int c = Dist(sites[ii], sites[a]).CompareTo(Dist(sites[ii], sites[b])); return c != 0 ? c : a.CompareTo(b); });
                for (int k = 0; k < Math.Min(p.LinkNeighbours, order.Count); k++) Connect(sites, edges, linked, i, order[k]);
            }
            var inTree = new bool[n];
            inTree[0] = true;
            for (int added = 1; added < n; added++)
            {
                int bi = -1, bj = -1; double best = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (!inTree[i]) continue;
                    for (int j = 0; j < n; j++)
                    {
                        if (inTree[j]) continue;
                        double d = Dist(sites[i], sites[j]);
                        if (d < best) { best = d; bi = i; bj = j; }
                    }
                }
                inTree[bj] = true;
                Connect(sites, edges, linked, bi, bj);
            }
            edges.Sort((a, b) => a.A != b.A ? a.A.CompareTo(b.A) : a.B.CompareTo(b.B));
            foreach (var s in sites) s.Links.Sort((a, b) => a.To.CompareTo(b.To));

            // Terrain: log-normal, one smoothing pass over the links.
            var lf = new double[n]; var lm = new double[n];
            for (int i = 0; i < n; i++) { lf[i] = p.FertilitySpread * rng.NextGaussian(); lm[i] = p.MaterialsSpread * rng.NextGaussian(); }
            for (int i = 0; i < n; i++)
            {
                double sf = 0, sm = 0; int c = 0;
                foreach (var l in sites[i].Links) { sf += lf[l.To - 1]; sm += lm[l.To - 1]; c++; }
                // Smoothing lowers the spread; scale back so FertilitySpread and MaterialsSpread stay the log std.
                double scale = 1.0 / Math.Sqrt(0.25 + 0.25 / Math.Max(1, c));
                sites[i].Fertility = Math.Exp(scale * (0.5 * lf[i] + 0.5 * (c > 0 ? sf / c : lf[i])) * 1.0);
                sites[i].Materials = Math.Exp(scale * (0.5 * lm[i] + 0.5 * (c > 0 ? sm / c : lm[i])));
            }
            for (int i = 0; i < n; i++)
            {
                var s = sites[i];
                s.Land = p.PopulationPerSettlement * p.LandPerPerson * s.Fertility * (1 + p.SizeSpread * (2 * rng.NextDouble() - 1));
                s.ClimateVolatility = p.ClimateVolatilityMin + (p.ClimateVolatilityMax - p.ClimateVolatilityMin) * rng.NextDouble();
            }
            return sites;
        }

        /// <summary>The sites settled at the start: the best land first, with some luck (score = log fertility + noise).</summary>
        public static List<Site> InitialSites(List<Site> sites, SimParams p, ulong seed)
        {
            var rng = new Pcg32(SeedMix.Of(seed, MapStreamTag, 1));
            var score = new double[sites.Count];
            for (int i = 0; i < sites.Count; i++) score[i] = Math.Log(sites[i].Fertility) + p.FertilitySpread * rng.NextGaussian();
            var order = new List<int>();
            for (int i = 0; i < sites.Count; i++) order.Add(i);
            order.Sort((a, b) => { int c = score[b].CompareTo(score[a]); return c != 0 ? c : a.CompareTo(b); });
            var chosen = new List<Site>();
            for (int k = 0; k < Math.Min(p.Settlements, sites.Count); k++) chosen.Add(sites[order[k]]);
            chosen.Sort((a, b) => a.Id.CompareTo(b.Id));
            return chosen;
        }

        public static double Dist(Site a, Site b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Share of a flow along a link that gets through: exp(-distance / TradeRange).</summary>
        public static double Access(double distance, SimParams p) { return Math.Exp(-distance / p.TradeRange); }

        /// <summary>True if every site can reach every other along links.</summary>
        public static bool Connected(List<Site> sites)
        {
            if (sites.Count == 0) return true;
            var seen = new bool[sites.Count];
            var stack = new Stack<int>();
            stack.Push(0); seen[0] = true; int count = 1;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                foreach (var l in sites[i].Links) if (!seen[l.To - 1]) { seen[l.To - 1] = true; count++; stack.Push(l.To - 1); }
            }
            return count == sites.Count;
        }

        private static void Connect(List<Site> sites, List<Edge> edges, HashSet<long> linked, int i, int j)
        {
            int a = Math.Min(i, j), b = Math.Max(i, j);
            long key = (long)a * 1_000_000 + b;
            if (!linked.Add(key)) return;
            double d = Dist(sites[a], sites[b]);
            sites[a].Links.Add(new SiteLink { To = b + 1, Distance = d });
            sites[b].Links.Add(new SiteLink { To = a + 1, Distance = d });
            edges.Add(new Edge { A = a + 1, B = b + 1, Distance = d });
        }
    }
}
