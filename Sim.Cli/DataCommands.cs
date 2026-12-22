using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Simulation;

// Data packs from the command line (M14, DESIGN 6.25):
//
//   civsim data export [--out file]          the built-in definitions as a pack (data/builtin.json is this)
//   civsim data check <file> [--partial]     validates a pack and prints what it adds (M16) and changes from the built-ins
//   civsim run|batch|people|analyze ... --data <file>   worlds made with a pack (Use, then Defs(p) for each world)
public static class DataCommands
{
    /// <summary>The pack given with --data (null: the built-in definitions).</summary>
    public static JsonValue Pack { get; private set; }

    public static void Usage()
    {
        Console.WriteLine("civsim data export [--out file]");
        Console.WriteLine("civsim data check <file> [--partial]");
        Console.WriteLine("  (any world command also takes --data <file>: a data pack; a partial pack says \"base\": \"builtin\")");
    }

    /// <summary>args[0] is "data".</summary>
    public static int Run(string[] args)
    {
        if (args.Length < 2) { Usage(); return 2; }
        var opt = new Dictionary<string, string>();
        var free = new List<string>();
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--partial") { opt["partial"] = "true"; continue; }
            if (args[i].StartsWith("--"))
            {
                if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for " + args[i]); return 2; }
                opt[args[i].Substring(2)] = args[++i];
            }
            else free.Add(args[i]);
        }
        switch (args[1])
        {
            case "export": return Export(opt.TryGetValue("out", out var o) ? o : null);
            case "check":
                if (free.Count != 1) { Console.Error.WriteLine("civsim data check <file>"); return 2; }
                return Check(free[0], opt.ContainsKey("partial"));
            default: Console.Error.WriteLine("Unknown data command: " + args[1]); Usage(); return 2;
        }
    }

    /// <summary>The built-in pack, pretty-printed with a final newline (the text of data/builtin.json).</summary>
    public static string BuiltinText() { return DataPack.Write(DefaultDefs.Create()).Write(true) + "\n"; }

    static int Export(string path)
    {
        var text = BuiltinText();
        if (path == null) { Console.Write(text); return 0; }
        File.WriteAllText(path, text, new UTF8Encoding(false));
        Console.WriteLine("Wrote the built-in data pack to " + path + " (" + text.Length.ToString("N0") + " characters).");
        return 0;
    }

    static int Check(string path, bool partial)
    {
        JsonValue pack;
        try { pack = JsonValue.Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Console.Error.WriteLine("Cannot read " + path + ": " + e.Message); return 1; }
        catch (FormatException e) { Console.Error.WriteLine(path + ": not JSON: " + e.Message); return 1; }
        JsonValue full;
        try { DataPack.Check(pack, partial); full = DataPack.Resolve(pack, partial); }
        catch (DataPackException e)
        {
            Console.WriteLine(path + ": " + e.Errors.Count + (e.Errors.Count == 1 ? " error" : " errors"));
            foreach (var x in e.Errors) Console.WriteLine("  " + x);
            return 1;
        }
        bool isPartial = DataPack.IsPartial(pack, partial);
        Console.WriteLine(path + ": OK, a " + (isPartial ? "partial pack (on the built-in definitions)" : "full pack") + ".");
        var comment = pack.Get("comment")?.AsString();
        if (comment != null) Console.WriteLine("  " + comment);
        foreach (var s in DataPack.Sections)
        {
            var a = full.Get(s);
            if (a != null && a.Kind == JsonKind.Array) Console.Write("  " + s + " " + a.Items.Count);
        }
        Console.WriteLine();
        var changes = new List<string>();
        var builtin = DataPack.Write(DefaultDefs.Create());
        // M16: entries the pack adds (ids that are not built-in), listed first with their main fields.
        var additions = new List<string>();
        foreach (var s in DataPack.Sections)
        {
            var a = builtin.Get(s); var b = full.Get(s);
            if (a == null || b == null || a.Kind != JsonKind.Array || !Keyed(a) || !Keyed(b)) continue;
            foreach (var y in b.Items)
            {
                var id = y.Get("id").Text;
                if (a.Items.Exists(x => x.Get("id").Text == id)) continue;
                additions.Add(s + "[" + id + "]: " + Describe(s, y));
            }
        }
        Console.WriteLine(additions.Count == 0 ? "  Adds nothing." : "  Adds " + additions.Count + (additions.Count == 1 ? " entry:" : " entries:"));
        foreach (var x in additions) Console.WriteLine("    " + x);
        Diff("", builtin, full, changes);
        Console.WriteLine(changes.Count == 0 ? "  Same as the built-in definitions." : "  " + changes.Count + (changes.Count == 1 ? " change" : " changes") + " from the built-in definitions:");
        foreach (var c in changes) Console.WriteLine("    " + c);
        return 0;
    }

    /// <summary>An added entry in a line: its name and the fields that say what it is.</summary>
    static string Describe(string section, JsonValue e)
    {
        var parts = new List<string> { "\"" + e.Get("name")?.AsString() + "\"" };
        string[] keys = section == "techniques" ? new[] { "domain", "tier", "prereqs", "need", "resource", "yield", "craft", "spoilage", "plague", "invention", "degrade", "defense", "disabled" }
            : section == "traits" ? new[] { "frequency", "exclusionGroup", "affinity", "modifier" }
            : section == "commodities" ? new[] { "kind", "depositChance", "need", "decay", "value" } : new string[0];
        var neutral = new Dictionary<string, string> { { "prereqs", "[]" }, { "need", section == "techniques" ? "\"none\"" : null }, { "resource", "\"none\"" }, { "yield", "1" }, { "craft", "1" },
            { "spoilage", "1" }, { "plague", "1" }, { "invention", "1" }, { "degrade", "1" }, { "defense", "0" }, { "exclusionGroup", "-1" }, { "affinity", "{}" }, { "modifier", "{}" } };
        foreach (var k in keys)
        {
            var v = e.Get(k);
            if (v == null) continue;
            var t = v.ToString();
            if (neutral.TryGetValue(k, out var n) && n == t) continue;
            parts.Add(k + " " + (v.Kind == JsonKind.String ? v.Text : t));
        }
        return string.Join(", ", parts);
    }

    /// <summary>Paths where b differs from a; arrays of entries are matched by id (entries only in b are additions,
    /// listed apart).</summary>
    static void Diff(string path, JsonValue a, JsonValue b, List<string> outp)
    {
        if (a == null || b == null)
        {
            if (a != null || b != null) outp.Add(path + ": " + Short(a) + " -> " + Short(b));
            return;
        }
        if (a.Kind == JsonKind.Object && b.Kind == JsonKind.Object)
        {
            var keys = new List<string>();
            foreach (var kv in a.Fields) keys.Add(kv.Key);
            foreach (var kv in b.Fields) if (!keys.Contains(kv.Key)) keys.Add(kv.Key);
            foreach (var k in keys) if (k != "comment") Diff(path.Length == 0 ? k : path + "." + k, a.Get(k), b.Get(k), outp);
            return;
        }
        if (a.Kind == JsonKind.Array && b.Kind == JsonKind.Array && Keyed(a) && Keyed(b))
        {
            foreach (var x in a.Items)
            {
                var id = x.Get("id").Text;
                var y = b.Items.Find(z => z.Get("id").Text == id);
                Diff(path + "[" + id + "]", x, y, outp);
            }
            return;
        }
        if (a.ToString() != b.ToString()) outp.Add(path + ": " + Short(a) + " -> " + Short(b));
    }

    static bool Keyed(JsonValue a)
    {
        foreach (var x in a.Items) if (x.Kind != JsonKind.Object || x.Get("id")?.Kind != JsonKind.String) return false;
        return a.Items.Count > 0;
    }

    static string Short(JsonValue v)
    {
        if (v == null) return "(none)";
        var s = v.ToString();
        return s.Length > 70 ? s.Substring(0, 67) + "..." : s;
    }

    // ---------- --data for the world commands ----------

    /// <summary>Takes --data from the options, if there, and installs that pack (process-wide, for every world the
    /// command makes). Throws (DataPackException, a FormatException) with the pack's errors.</summary>
    public static void Use(Dictionary<string, string> opt)
    {
        if (!opt.TryGetValue("data", out var path)) return;
        var pack = JsonValue.Parse(File.ReadAllText(path));
        DataPack.Apply(pack);
        Pack = pack;
    }

    /// <summary>The definitions for a new world, with the pack's parameters put into p (the built-ins, p unchanged,
    /// without --data). Safe to call from parallel runs: nothing is installed here.</summary>
    public static WorldDefs Defs(SimParams p)
    {
        if (Pack == null) return DefaultDefs.Create();
        DataPack.Params(Pack, p);
        return DataPack.Check(Pack);
    }
}
