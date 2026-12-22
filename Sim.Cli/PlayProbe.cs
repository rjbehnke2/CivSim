using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

/// <summary>`civsim play --probe N`: the distributions the storyteller's and planners' thresholds are set against,
/// read each spring from year Warmup to Warmup + 100 in N worlds with no player (for tuning; read only).</summary>
public static class PlayProbe
{
    public static int Run(int seeds, int first, PlayConfig cfg)
    {
        var legit = new List<double>[seeds]; var food = new List<double>[seeds]; var soil = new List<double>[seeds];
        var opinion = new List<double>[seeds]; var urge = new List<double>[seeds]; var members = new List<double>[seeds];
        var famineOpen = new int[seeds]; var springs = new int[seeds];
        Parallel.For(0, seeds, i =>
        {
            legit[i] = new List<double>(); food[i] = new List<double>(); soil[i] = new List<double>(); opinion[i] = new List<double>(); urge[i] = new List<double>(); members[i] = new List<double>();
            var w = World.Create(DefaultDefs.Create(), cfg.MakeParams(), (ulong)(first + i));
            int end = 4 * (cfg.Warmup + 100);
            while (w.Season < end)
            {
                if (w.Season >= 4 * cfg.Warmup && World.SeasonOfYear(w.Season) == 0)
                {
                    foreach (var pol in w.Polities) if (!pol.Ended) { legit[i].Add(pol.Legitimacy); members[i].Add(pol.Members.Count); double u = 0; foreach (var kv in pol.WarUrge) u = Math.Max(u, kv.Value); urge[i].Add(u); }
                    foreach (var s in w.Settlements) if (s.Alive && s.Population > 0) { food[i].Add(s.FoodSatisfaction); soil[i].Add(s.SoilQuality); springs[i]++; if (s.OpenFamine != null) famineOpen[i]++; }
                    foreach (var c in w.Characters) if (c.Status == CharacterStatus.Active) { double m = 0; foreach (var r in c.Relations) m = Math.Min(m, r.Opinion); opinion[i].Add(m); }
                }
                Simulator.Step(w);
            }
        });
        void Show(string name, List<double>[] xs)
        {
            var v = xs.SelectMany(x => x).OrderBy(x => x).ToArray();
            if (v.Length == 0) { Console.WriteLine($"  {name}: none"); return; }
            Console.WriteLine($"  {name,-44} n {v.Length,7}: p05 {Q(v, .05):0.###} p10 {Q(v, .1):0.###} p25 {Q(v, .25):0.###} p50 {Q(v, .5):0.###} p75 {Q(v, .75):0.###} p90 {Q(v, .9):0.###} p95 {Q(v, .95):0.###}");
        }
        Console.WriteLine($"probe: {seeds} worlds, each spring from year {cfg.Warmup} to {cfg.Warmup + 100}, no player");
        Show("polity legitimacy", legit);
        Show("polity members", members);
        Show("polity strongest war urge", urge);
        Show("settlement food satisfaction (spring)", food);
        Show("settlement soil quality", soil);
        Show("notable's worst opinion of another", opinion);
        Console.WriteLine($"  settlements with an open famine in spring: {famineOpen.Sum() / (double)Math.Max(1, springs.Sum()):0.000}");
        return 0;
    }

    private static double Q(double[] s, double q) { double i = q * (s.Length - 1); int lo = (int)i, hi = Math.Min(s.Length - 1, lo + 1); return s[lo] + (s[hi] - s[lo]) * (i - lo); }
}
