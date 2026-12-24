using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

// Headless runner for the CivSim core (DESIGN 5.3): single runs for reading, batch runs for tuning.
//
//   civsim run    [--seed N] [--years Y] [--settlements S] [--csv file] [--chronicle K]
//   civsim batch  [--seeds N] [--first-seed N] [--years Y] [--settlements S] [--csv file]
//   civsim people [--seed N] [--years Y] [--settlements S] [--count K]
//   civsim analyze [--seeds N] [--first-seed N] [--years Y] [--settlements S]
//   civsim play   (Play.cs: the bot playtester)
//   civsim fuzz   (Fuzz.cs: random and hostile games, to find hangs and crashes)
//   civsim why <eventId> | bio [characterId] | timeline [--settlement N] [--by decade|century] [--entries K]  (StoryCommands.cs)
public static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length == 0 || args[0] == "-h" || args[0] == "--help") { Usage(); return 0; }
        if (args[0] == "data") return DataCommands.Run(args);
        if (args[0] == "bench") return Bench.Run(args);
        if (args[0] == "fuzz") return Fuzz.Run(args);
        Dictionary<string, string> opt;
        int optStart = StoryCommands.TakesId(args) || SaveCommands.TakesFile(args) ? 2 : 1;
        try { opt = ParseOptions(args, optStart); }
        catch (ArgumentException e) { Console.Error.WriteLine(e.Message); Usage(); return 2; }
        try { DataCommands.Use(opt); } catch (Exception e) when (e is FormatException || e is IOException) { Console.Error.WriteLine(e.Message); return 2; }
        try
        {
            switch (args[0])
            {
                case "run": return RunOne(opt);
                case "batch": return Batch(opt);
                case "people": return People(opt);
                case "why": case "bio": case "timeline": return StoryCommands.Run(args[0], optStart == 2 ? args[1] : null, opt);
                case "play": return Play.Run(opt);
                case "load": case "rewind": return SaveCommands.Run(args[0], optStart == 2 ? args[1] : null, opt);
                case "analyze": return Analyze.Run(Int(opt, "seeds", 30), Int(opt, "first-seed", 1), Int(opt, "years", 300), Int(opt, "settlements", 50));
                default: Console.Error.WriteLine("Unknown command: " + args[0]); Usage(); return 2;
            }
        }
        catch (FormatException e) { Console.Error.WriteLine("Bad option value: " + e.Message); return 2; }
    }

    static void Usage()
    {
        Console.WriteLine("civsim run    [--seed N] [--years Y] [--settlements S] [--csv file] [--chronicle K] [--save file]");
        Console.WriteLine("civsim batch  [--seeds N] [--first-seed N] [--years Y] [--settlements S] [--csv file]");
        Console.WriteLine("civsim people [--seed N] [--years Y] [--settlements S] [--count K]");
        Console.WriteLine("civsim analyze [--seeds N] [--first-seed N] [--years Y] [--settlements S]");
        StoryCommands.Usage();
        SaveCommands.Usage();
        DataCommands.Usage();
        Fuzz.Usage();
        Console.WriteLine("Defaults: seed 1, years 300, settlements 50, seeds 100 (analyze: 30), chronicle 0, count 5.");
    }

    static Dictionary<string, string> ParseOptions(string[] args, int start)
    {
        var d = new Dictionary<string, string>();
        for (int i = start; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new ArgumentException("Unexpected argument: " + args[i]);
            if (i + 1 >= args.Length) throw new ArgumentException("Missing value for " + args[i]);
            d[args[i].Substring(2)] = args[++i];
        }
        return d;
    }

    static int Int(Dictionary<string, string> o, string k, int def) { return o.TryGetValue(k, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : def; }
    static string Str(Dictionary<string, string> o, string k) { return o.TryGetValue(k, out var v) ? v : null; }

    static World NewWorld(ulong seed, int settlements)
    {
        var p = new SimParams { Settlements = settlements };
        return World.Create(DataCommands.Defs(p), p, seed);
    }

    // ---------- yearly metrics ----------

    sealed class YearStats
    {
        public int Year;
        public long Population;
        public double FoodSatisfaction, Grievance;
        public int Famines, Plagues, Raids, Riots, Promotions;
        public long FamineDeaths, PlagueDeaths, RaidDeaths;
    }

    /// <summary>Run a world for the given years, collecting one row per year.</summary>
    static List<YearStats> Simulate(World w, int years)
    {
        var rows = new List<YearStats>();
        int seen = w.Chronicle.Count; // skip prehistory (burn-in) events
        for (int y = 0; y < years; y++)
        {
            double sat = 0;
            for (int q = 0; q < 4; q++)
            {
                Simulator.Step(w);
                double ps = 0; long pp = 0;
                foreach (var s in w.Settlements) { ps += s.FoodSatisfaction * s.Population; pp += s.Population; }
                sat += pp > 0 ? ps / pp / 4 : 0;
            }
            var r = new YearStats { Year = w.Year, Population = w.Population, FoodSatisfaction = sat };
            double g = 0; long adults = 0;
            foreach (var s in w.Settlements)
                for (int b = w.Params.AdultBandMin; b <= w.Params.AdultBandMax; b++) foreach (var c in s.Bands[b]) { g += c.Grievance * c.Count; adults += c.Count; }
            r.Grievance = adults > 0 ? g / adults : 0;
            for (; seen < w.Chronicle.Count; seen++)
            {
                var e = w.Chronicle[seen];
                switch (e.Type)
                {
                    case WorldEventType.Famine: r.Famines++; break;
                    case WorldEventType.Plague: r.Plagues++; break;
                    case WorldEventType.Raid: r.Raids++; break;
                    case WorldEventType.Riot: r.Riots++; break;
                    case WorldEventType.Promotion: r.Promotions++; break;
                }
            }
            rows.Add(r);
        }
        // Deaths are attributed to events as they happen; sum them by the year each event started.
        foreach (var e in w.Chronicle)
        {
            if (e.Season < 0) continue;
            int idx = e.Season / 4;
            if (idx < 0 || idx >= rows.Count) continue;
            if (e.Type == WorldEventType.Famine) rows[idx].FamineDeaths += e.Deaths;
            else if (e.Type == WorldEventType.Plague) rows[idx].PlagueDeaths += e.Deaths;
            else if (e.Type == WorldEventType.Raid) rows[idx].RaidDeaths += e.Deaths;
        }
        return rows;
    }

    static void WriteCsv(string path, IEnumerable<YearStats> rows, string prefixHeader = null, Func<YearStats, string> prefix = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine((prefixHeader != null ? prefixHeader + "," : "") + "year,population,food_satisfaction,adult_grievance,famines,plagues,raids,riots,promotions,famine_deaths,plague_deaths,raid_deaths");
        foreach (var r in rows)
            sb.AppendLine((prefix != null ? prefix(r) + "," : "") + string.Join(",", r.Year, r.Population, r.FoodSatisfaction.ToString("F4"), r.Grievance.ToString("F4"),
                r.Famines, r.Plagues, r.Raids, r.Riots, r.Promotions, r.FamineDeaths, r.PlagueDeaths, r.RaidDeaths));
        File.WriteAllText(path, sb.ToString());
    }

    // ---------- commands ----------

    static int RunOne(Dictionary<string, string> o)
    {
        ulong seed = (ulong)Int(o, "seed", 1);
        int years = Int(o, "years", 300), settlements = Int(o, "settlements", 50), chronicle = Int(o, "chronicle", 0);
        var w = NewWorld(seed, settlements);
        long pop0 = w.Population;
        var rows = Simulate(w, years);

        Console.WriteLine("Seed " + seed + ", " + settlements + " settlements, " + years + " years. Population " + pop0.ToString("N0") + " -> " + w.Population.ToString("N0"));
        Console.WriteLine();
        Console.WriteLine("  years      population   food   griev  famines plagues  raids  riots  promoted");
        int step = Math.Max(1, years / 20);
        for (int i = 0; i < rows.Count; i += step)
        {
            var chunk = rows.Skip(i).Take(step).ToList();
            var last = chunk[chunk.Count - 1];
            Console.WriteLine(string.Format("  {0,4}-{1,-4} {2,12:N0}  {3,5:F2}  {4,5:F2}  {5,7} {6,7} {7,6} {8,6} {9,9}",
                chunk[0].Year - 1, last.Year - 1, last.Population, chunk.Average(r => r.FoodSatisfaction), chunk.Average(r => r.Grievance),
                chunk.Sum(r => r.Famines), chunk.Sum(r => r.Plagues), chunk.Sum(r => r.Raids), chunk.Sum(r => r.Riots), chunk.Sum(r => r.Promotions)));
        }
        Console.WriteLine();
        Totals(rows, w);
        Console.WriteLine("State hash: " + w.StateHash().ToString("x16"));

        if (chronicle > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Last " + chronicle + " chronicle entries:");
            foreach (var e in w.Chronicle.Skip(Math.Max(0, w.Chronicle.Count - chronicle))) Console.WriteLine("  " + e);
        }
        var csv = Str(o, "csv");
        if (csv != null) { WriteCsv(csv, rows); Console.WriteLine("Wrote " + csv); }
        var save = Str(o, "save");
        if (save != null) SaveCommands.Save(w, save);
        return 0;
    }

    static void Totals(List<YearStats> rows, World w)
    {
        int years = rows.Count;
        // Settlements founded during the run count from their founding (approximately: half the run on average).
        double settlementYears = 0;
        foreach (var s in w.Settlements)
        {
            int from = Math.Max(0, s.FoundedSeason) / 4, to = s.Alive ? years : s.AbandonedSeason / 4;
            settlementYears += Math.Max(0, to - from);
        }
        double per = 100.0 / Math.Max(1, settlementYears);
        Console.WriteLine("Per settlement per century: famines " + (rows.Sum(r => r.Famines) * per).ToString("F2")
            + ", plagues " + (rows.Sum(r => r.Plagues) * per).ToString("F2")
            + ", raids " + (rows.Sum(r => r.Raids) * per).ToString("F2")
            + ", riots " + (rows.Sum(r => r.Riots) * per).ToString("F2"));
        Console.WriteLine("Deaths attributed: famine " + rows.Sum(r => r.FamineDeaths).ToString("N0") + ", plague " + rows.Sum(r => r.PlagueDeaths).ToString("N0")
            + ", raids " + rows.Sum(r => r.RaidDeaths).ToString("N0"));
        int withBackstory = w.Characters.Count(c => c.Backstory.Count > 0);
        Console.WriteLine("Notable characters: " + w.Characters.Count + " (" + withBackstory + " with a formative backstory, " + w.Characters.Count(c => c.HeirOf >= 0) + " heirs)");
        var executed = new HashSet<int>(w.Chronicle.Where(e => e.Type == WorldEventType.Suppression && e.Detail == "executed").Select(e => e.CharacterId));
        Console.WriteLine("  fates: " + w.Characters.Count(c => c.Status == CharacterStatus.Dead && !executed.Contains(c.Id)) + " died, "
            + executed.Count + " executed, " + w.Characters.Count(c => c.Status == CharacterStatus.Returned) + " faded back, "
            + w.Characters.Count(c => c.Status == CharacterStatus.Active) + " active, " + w.Characters.Count(c => c.Status == CharacterStatus.Imprisoned) + " in prison;"
            + " riots led by an established leader: " + w.Characters.Where(c => c.Role == CivSim.Core.Characters.CharacterRole.Rebel).Sum(c => c.RiotsLed - 1));
        var factions = w.Groups.Values.Where(gr => gr.Kind == GroupKind.Faction).ToList();
        Console.WriteLine("Movements: " + factions.Count + " founded (" + factions.Count(f => !f.Dissolved) + " still active), "
            + w.Characters.Count(c => c.Biography.Any(l => l.Contains("took up the movement"))) + " taken over by a new leader; peak size median "
            + (factions.Count > 0 ? factions.Select(f => f.PeakSize).OrderBy(x => x).ElementAt(factions.Count / 2).ToString("N0") : "-")
            + "; branches in neighbours: " + factions.Count(f => f.ParentGroup >= 0) + "; statistical splits: " + w.Groups.Values.Count(gr => gr.Kind == GroupKind.Split));
        var alive = w.Settlements.Where(s => s.Alive && s.Population > 0).ToList();
        double farm = 0, art = 0, sol = 0, goods = 0;
        foreach (var s in alive) { farm += Economy.Labor(w, s, Economy.Farmer); art += Economy.Labor(w, s, Economy.Artisan); sol += Economy.Labor(w, s, Economy.Soldier); goods += s.Goods; }
        double work = Math.Max(1e-9, farm + art + sol);
        Console.WriteLine("Settlements: " + alive.Count + " standing (" + w.Chronicle.Count(e => e.Type == WorldEventType.Founding && e.Season >= 0) + " founded, "
            + w.Chronicle.Count(e => e.Type == WorldEventType.Abandonment && e.Season >= 0) + " abandoned); jobs: farmers " + (farm / work).ToString("P0")
            + ", artisans " + (art / work).ToString("P0") + ", soldiers " + (sol / work).ToString("P0") + "; goods per person " + (goods / Math.Max(1, w.Population)).ToString("F2"));
        Console.WriteLine("Migration: " + w.Settlements.Sum(s => s.MigrantsIn).ToString("N0") + " people moved (" + w.Chronicle.Count(e => e.Type == WorldEventType.Migration && e.Season >= 0) + " chronicled moves)");
        {
            long pop = Math.Max(1, alive.Sum(s => s.Population));
            int Ev(WorldEventType t) => w.Chronicle.Count(e => e.Type == t);
            var live = w.Ideas.Where(i => !i.Extinct).ToList();
            Console.WriteLine("Ideas: " + w.Ideas.Count + " (" + live.Count(i => i.IsBelief) + " beliefs and " + live.Count(i => !i.IsBelief) + " customs alive); "
                + Ev(WorldEventType.Schism) + " schisms, " + Ev(WorldEventType.Syncretism) + " blends, " + Ev(WorldEventType.Conversion) + " conversions, "
                + Ev(WorldEventType.IdeaExtinct) + " died out; faiths holding a majority somewhere: " + alive.Where(s => s.MajorityBelief > 0).Select(s => s.MajorityBelief).Distinct().Count());
            var temples = w.Temples.Where(t => !t.Closed).ToList();
            Console.WriteLine("Religion: " + w.Ideas.Count(i => i.Temples > 0) + " religions with " + temples.Count + " temples (" + w.Temples.Count(t => t.Closed) + " closed); "
                + w.Characters.Count(c => c.Role == CivSim.Core.Characters.CharacterRole.Priest) + " high priests, " + w.Characters.Count(c => c.Role == CivSim.Core.Characters.CharacterRole.Prophet) + " prophets; "
                + Ev(WorldEventType.Rivalry) + " rivalries; relief given " + w.Temples.Sum(t => t.ReliefGiven).ToString("N0") + " food");
            {
                var pols = w.Polities.Where(q => !q.Ended).OrderByDescending(q => q.Members.Count).ToList();
                Console.WriteLine("Polities: " + pols.Count + " standing (" + w.Polities.Count + " ever), " + alive.Count(s => s.PolityId > 0) + " of " + alive.Count + " settlements in one; "
                    + w.Chronicle.Count(e => e.Type == WorldEventType.Secession) + " secessions, " + w.Chronicle.Count(e => e.Type == WorldEventType.Coup) + " coups");
                foreach (var q in pols.Take(5))
                    Console.WriteLine("  " + CivSim.Core.Story.Names.Polity(w, q.Id) + ": " + q.Members.Count + " settlements, " + CivSim.Core.Simulation.PolitySystem.Population(w, q).ToString("N0") + " people, legitimacy " + q.Legitimacy.ToString("F2")
                        + (q.Ruler > 0 ? ", ruled by " + CivSim.Core.Story.Names.Character(w, q.Ruler) : "") + (q.Conscription ? ", conscription" : "") + (q.StateGranary ? ", state granary" : "") + (q.OfficialFaith != 0 ? ", official faith " + w.IdeaById(q.OfficialFaith).Name : ""));
            }
            Console.WriteLine("Wars: " + w.Wars.Count + " (" + w.Wars.Count(x => !x.Ended) + " going on), " + w.Wars.Sum(x => x.Battles) + " battles, " + w.Wars.Sum(x => x.Conquests) + " settlements conquered, "
                + w.Chronicle.Count(e => e.Type == WorldEventType.PolityEnded && e.Detail == "conquered") + " polities absorbed, " + w.Wars.Sum(x => x.AttackerDeaths + x.DefenderDeaths).ToString("N0") + " killed in battle");
            Console.WriteLine("Trade: merchants " + alive.Average(s => s.MerchantShare).ToString("P1") + ", " + alive.Count(s => s.Market) + " market towns, " + w.Routes.Count(r => r.Road) + " roads, "
                + w.Characters.Count(c => c.Alive && c.Role == CivSim.Core.Characters.CharacterRole.Merchant) + " merchant notables, " + w.Accords.Values.Count(a => !a.Embargo) + " pacts, " + w.Accords.Values.Count(a => a.Embargo) + " embargoes; "
                + w.Chronicle.Count(e => e.Type == WorldEventType.Caravan) + " first caravans, " + w.Chronicle.Count(e => e.Type == WorldEventType.Shortage) + " shortages, " + w.Wars.Count(x => x.Cause == "trade") + " trade wars");
            Console.WriteLine("  supply where wanted: " + string.Join(", ", Enumerable.Range(0, CivSim.Core.Simulation.Commodities.Count).Select(k => CivSim.Core.Simulation.Commodities.Name(k) + " "
                + (alive.Where(s => s.Wanted[k] > 0.5).Select(s => s.Supply[k]).DefaultIfEmpty(1).Average()).ToString("P0"))));
            Console.WriteLine("Technology: " + w.TechInventions.Sum() + " inventions, " + w.TechLosses.Sum() + " losses; known per settlement " + alive.Average(s => CivSim.Core.Simulation.TechSystem.KnownCount(s)).ToString("F1")
                + " of " + CivSim.Core.Simulation.Techs.Count + "; soil quality median " + alive.Select(s => s.SoilQuality).OrderBy(x => x).ElementAt(alive.Count / 2).ToString("F2"));
            Console.WriteLine("  " + string.Join(", ", CivSim.Core.Simulation.Techs.All.Select(d => d.Name + " " + ((double)alive.Count(s => CivSim.Core.Simulation.TechSystem.Knows(s, d.Id)) / alive.Count).ToString("P0"))));
            foreach (var i in live.OrderByDescending(i => i.Holders).Take(5))
                Console.WriteLine("  " + i.Name + (i.IsBelief ? " (belief" : " (custom") + (i.FounderId >= 0 ? ", founded by character " + i.FounderId : i.Parents.Count == 2 ? ", a blend" : ", a variant")
                    + ", year " + (i.FoundedSeason / 4) + "): " + ((double)i.Holders / pop).ToString("P0") + " of people, peak " + i.PeakSettlements + " settlements");
        }
    }

    static int Batch(Dictionary<string, string> o)
    {
        int n = Int(o, "seeds", 100), first = Int(o, "first-seed", 1), years = Int(o, "years", 300), settlements = Int(o, "settlements", 50);
        var results = new (long pop0, long pop, List<YearStats> rows, int chars, int backstory, int collapsed, ulong hash)[n];
        Parallel.For(0, n, i =>
        {
            var w = NewWorld((ulong)(first + i), settlements);
            long pop0 = w.Population;
            var rows = Simulate(w, years);
            int collapsed = w.Settlements.Count(s => s.Population < 0.1 * (pop0 / Math.Max(1, settlements)));
            results[i] = (pop0, w.Population, rows, w.Characters.Count, w.Characters.Count(c => c.Backstory.Count > 0), collapsed, w.StateHash());
        });

        double per = 100.0 / Math.Max(1, years) / Math.Max(1, settlements);
        Console.WriteLine(n + " seeds (" + first + ".." + (first + n - 1) + "), " + settlements + " settlements, " + years + " years. Distribution across seeds:");
        Console.WriteLine();
        Console.WriteLine("  metric                                  p10        p50        p90");
        Row("final population / initial", results.Select(r => (double)r.pop / r.pop0));
        Row("mean food satisfaction", results.Select(r => r.rows.Average(y => y.FoodSatisfaction)));
        Row("mean adult grievance", results.Select(r => r.rows.Average(y => y.Grievance)));
        Row("famines / settlement / century", results.Select(r => r.rows.Sum(y => y.Famines) * per));
        Row("plagues / settlement / century", results.Select(r => r.rows.Sum(y => y.Plagues) * per));
        Row("raids / settlement / century", results.Select(r => r.rows.Sum(y => y.Raids) * per));
        Row("riots / settlement / century", results.Select(r => r.rows.Sum(y => y.Riots) * per));
        Row("famine deaths / initial pop (%)", results.Select(r => 100.0 * r.rows.Sum(y => y.FamineDeaths) / r.pop0));
        Row("notable characters", results.Select(r => (double)r.chars));
        Row("  with formative backstory (%)", results.Select(r => r.chars > 0 ? 100.0 * r.backstory / r.chars : 0));
        Row("settlements collapsed (<10%)", results.Select(r => (double)r.collapsed));

        var csv = Str(o, "csv");
        if (csv != null)
        {
            var all = new List<(int seed, YearStats row)>();
            for (int i = 0; i < n; i++) foreach (var r in results[i].rows) all.Add((first + i, r));
            var lookup = all.ToDictionary(x => x.row, x => x.seed);
            WriteCsv(csv, all.Select(x => x.row), "seed", r => lookup[r].ToString());
            Console.WriteLine("Wrote " + csv);
        }
        return 0;
    }

    static void Row(string name, IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToArray();
        Console.WriteLine(string.Format("  {0,-34} {1,10:F2} {2,10:F2} {3,10:F2}", name, Q(v, 0.1), Q(v, 0.5), Q(v, 0.9)));
    }

    static double Q(double[] sorted, double q)
    {
        if (sorted.Length == 0) return double.NaN;
        double pos = q * (sorted.Length - 1);
        int lo = (int)Math.Floor(pos), hi = Math.Min(sorted.Length - 1, lo + 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }

    static int People(Dictionary<string, string> o)
    {
        ulong seed = (ulong)Int(o, "seed", 1);
        int years = Int(o, "years", 300), settlements = Int(o, "settlements", 50), count = Int(o, "count", 5);
        var w = NewWorld(seed, settlements);
        Simulate(w, years);
        var byId = w.Chronicle.ToDictionary(e => e.Id);
        var d = w.Defs;
        // Most storied first: the longest biographies (backstory, riots, prison, heirs), then earliest.
        var chosen = w.Characters.OrderByDescending(c => c.Biography.Count).ThenBy(c => c.Id).Take(count).ToList();
        Console.WriteLine(w.Characters.Count + " notable characters after " + years + " years (seed " + seed + "). The " + chosen.Count + " with the richest stories:");
        foreach (var c in chosen)
        {
            Console.WriteLine();
            var tr = c.Traits.Select(t => d.Traits[t].Name);
            int riseAge = (c.RoseSeason - c.BirthSeason) / 4;
            string fate = c.Status == CharacterStatus.Dead ? "dead" : c.Status == CharacterStatus.Returned ? "faded back" : c.Status == CharacterStatus.Imprisoned ? "in prison" : "active";
            int houseSize = c.HouseId >= 0 ? w.Characters.Count(x => x.HouseId == c.HouseId && x.Settlement == c.Settlement) : 0;
            Console.WriteLine("  Character " + c.Id + ", settlement " + c.CohortOrigin.Settlement + ", age " + riseAge + " at rising [" + string.Join(", ", tr) + "]"
                + "; " + fate + ", led " + c.RiotsLed + " riot" + (c.RiotsLed == 1 ? "" : "s") + ", peak standing " + c.PeakStanding.ToString("F2")
                + (houseSize > 1 ? ", house of character " + c.HouseId + " (" + houseSize + " members)" : ""));
            var eff = c.EffectiveAxes(d);
            Console.WriteLine("    " + string.Join("  ", d.Axes.Select((a, i) => a.Name + " " + (Math.Round(eff[i], 1) + 0.0).ToString("+0.0;-0.0;0.0"))));
            foreach (var line in c.Biography) Console.WriteLine("    " + line);
            // Causal chain: the promotion's riot, and what the riot was caused by.
            var promo = w.Chronicle.FirstOrDefault(e => e.Type == WorldEventType.Promotion && e.CharacterId == c.Id);
            if (promo != null && promo.Causes.Count > 0 && byId.TryGetValue(promo.Causes[0], out var riot))
            {
                Console.WriteLine("    why: " + riot);
                foreach (var cid in riot.Causes) if (byId.TryGetValue(cid, out var cause)) Console.WriteLine("      <- " + cause);
            }
        }
        return 0;
    }
}
