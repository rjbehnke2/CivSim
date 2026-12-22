using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Characters;
using CivSim.Core.Data;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Save;
using CivSim.Core.Simulation;
using CivSim.Core.Story;

// M14 (DESIGN 6.25): Data tests. A pack is process-wide, so every test that applies one resets in a finally.
public static partial class Program
{
    static void DataTests()
    {
        Run("Data: Write then Apply round-trips to the same pack text", Test_DataRoundTrip);
        Run("Data: the built-in pack gives the same worlds, bit for bit; Reset restores the built-ins", Test_DataBuiltinHashes);
        Run("Data: the built-in pack over a 100-year run of the default world", Test_DataBuiltinCentury);
        Run("Data: every validation error, and a failed pack changes nothing", Test_DataValidation);
        Run("Data: partial packs", Test_DataPartial);
        Run("Data: a mod pack changes the world, and a save made with it replays exactly", Test_DataModWorld);
        Run("Data: JSON numbers round-trip bit for bit", Test_DataNumbers);
        Run("Data: data/builtin.json is Write(), and data/example-mod.json applies", Test_DataFiles);
        Run("Data (M16): a pack adds techniques, traits and commodities that act in the world, deterministically", Test_DataAdditions);
        Run("Data (M16): a world with additions saves, loads and rewinds; Write round-trips it", Test_DataAdditionsSave);
        Run("Data (M16): every error in added entries at once; fixed sections say why", Test_DataAdditionsValidation);
        Run("Data (M16): a disabled technique is never invented nor taught", Test_DataDisable);
        Run("Data (M16): more than 64 techniques, and data/example-additions.json", Test_DataManyTechs);
    }

    static string BuiltinPackText() { return DataPack.Write(DefaultDefs.Create()).Write(true); }

    static JsonValue BuiltinPack() { return JsonValue.Parse(BuiltinPackText()); }

    static JsonValue Entry(JsonValue pack, string section, string id) { return pack.Get(section).Items.First(x => x.Get("id").Text == id); }

    static JsonValue PartialPack(string sections)
    {
        return JsonValue.Parse("{\"format\":\"civsim-data\",\"version\":1,\"base\":\"builtin\"" + (sections.Length > 0 ? "," + sections : "") + "}");
    }

    static ulong DataWorldHash(ulong seed, int settlements, int years, WorldDefs defs = null, Action<SimParams> tweak = null)
    {
        var p = new SimParams { Settlements = settlements, PopulationPerSettlement = 10_000 };
        tweak?.Invoke(p);
        var w = World.Create(defs ?? DefaultDefs.Create(), p, seed);
        for (int s = 0; s < years * 4; s++) Simulator.Step(w);
        return w.StateHash();
    }

    static void Test_DataRoundTrip()
    {
        try
        {
            var text = BuiltinPackText();
            var defs = DataPack.Apply(JsonValue.Parse(text));
            var again = DataPack.Write(defs).Write(true);
            Check(again == text, "Write(Apply(Write())) is the same text");
            Check(DataPack.Write(defs).Write(false) == JsonValue.Parse(text).Write(false), "the compact text too");
            Check(DataPack.Resolve(JsonValue.Parse(text)).Write(true) == text, "Resolve of the full pack is the pack");

            // A mod resolved to a full pack, applied, written again: the same text.
            var mod = PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.5}],\"traits\":[{\"id\":\"kind\",\"frequency\":0.2}],\"params\":{\"TechBase\":0.0003}");
            var full = DataPack.Resolve(mod);
            Check(!full.Has("base"), "a resolved pack is full");
            var d2 = DataPack.Apply(full);
            var p2 = DataPack.Params(full, new SimParams());
            Check(DataPack.Write(d2, p2).Write(true) == full.Write(true), "a resolved mod round-trips, params and frequencies included");
            Check(p2.InitialTraitFreq[DefaultDefs.Kind] == 0.2 && p2.TechBase == 0.0003, "Params gives the mod's frequency and params");
            Check(full.Write(true) != text, "and it differs from the built-ins");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataBuiltinHashes()
    {
        var origTechs = (TechDef[])Techs.All.Clone();
        var origLevers = (LeverDef[])PlayerSystem.Defs.Clone();
        var origActions = (ActionDef[])Actions.All.Clone();
        var cases = new (ulong seed, int settlements, int years)[] { (1, 12, 25), (7, 20, 20), (42, 8, 30), (1234, 16, 15) };
        var baseline = cases.Select(c => DataWorldHash(c.seed, c.settlements, c.years)).ToArray();
        try
        {
            var defs = DataPack.Apply(BuiltinPack());
            Check(!ReferenceEquals(Techs.All[0], origTechs[0]) && !ReferenceEquals(Actions.All[0], origActions[0]), "Apply installed new rows");
            for (int i = 0; i < cases.Length; i++)
            {
                var c = cases[i];
                // Each world gets its own defs from the pack, as a caller would make them.
                var h = DataWorldHash(c.seed, c.settlements, c.years, DataPack.Check(BuiltinPack()));
                Check(h == baseline[i], "seed " + c.seed + ", " + c.settlements + " settlements, " + c.years + " years: same hash with the built-in pack (" + h.ToString("x16") + " vs " + baseline[i].ToString("x16") + ")");
            }
            Check(DataWorldHash(1, 12, 25, defs) == baseline[0], "the defs Apply returned make the same world");
            var p = DataPack.Params(BuiltinPack(), new SimParams());
            Check(p.InitialTraitFreq.SequenceEqual(new SimParams().InitialTraitFreq) && ObjectJson.Write(p, new SimParams()).Fields.Count == 0, "the built-in pack's params are the defaults");

            // A mod, then Reset: the very built-in rows come back, and the worlds with them.
            DataPack.Apply(PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.6}],\"levers\":[{\"id\":\"drought\",\"cost\":3}]"));
            Check(Techs.All[Techs.Plough].Yield == 1.6 && PlayerSystem.Def(LeverKind.Drought).BaseCost == 3 && DataPack.Current != null, "a mod is installed");
            DataPack.Reset();
            Check(Enumerable.Range(0, origTechs.Length).All(i => ReferenceEquals(Techs.All[i], origTechs[i])), "Reset puts back the built-in technique rows");
            Check(Enumerable.Range(0, origLevers.Length).All(i => ReferenceEquals(PlayerSystem.Defs[i], origLevers[i])), "and the lever rows");
            Check(Enumerable.Range(0, origActions.Length).All(i => ReferenceEquals(Actions.All[i], origActions[i])), "and the action rows");
            Check(DataPack.Current == null && BuiltinPackText() == DataPack.Builtin().Write(true), "nothing installed; Write gives the built-ins");
            Check(DataWorldHash(7, 20, 20) == baseline[1], "the world after Reset is the built-in one");
            DataPack.Apply(PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.6}]"));
            DataPack.Apply(null);
            Check(ReferenceEquals(Techs.All[Techs.Plough], origTechs[Techs.Plough]), "Apply(null) resets too");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataBuiltinCentury()
    {
        // The default world (50 settlements, default parameters) for 100 years, as `civsim run --years 100` makes it.
        ulong Century(WorldDefs defs)
        {
            var w = World.Create(defs, new SimParams(), 3);
            for (int s = 0; s < 400; s++) Simulator.Step(w);
            return w.StateHash();
        }
        ulong h0 = Century(DefaultDefs.Create());
        try
        {
            ulong h1 = Century(DataPack.Apply(BuiltinPack()));
            Check(h1 == h0, "100 years of the default world: the same hash with the built-in pack (" + h1.ToString("x16") + " vs " + h0.ToString("x16") + ")");
            ulong h2 = Century(DataPack.Apply(JsonValue.Parse(BuiltinPackText()), partial: true));
            Check(h2 == h0, "and with the built-in pack read as a partial pack");
        }
        finally { DataPack.Reset(); }
    }

    /// <summary>Applies a pack expected to fail; checks that some error names `want`.</summary>
    static void Fails(JsonValue pack, string want, string what, bool partial = false)
    {
        var before = Techs.All[0];
        try
        {
            DataPack.Apply(pack, partial);
            Check(false, what + ": should fail (" + want + ")");
        }
        catch (DataPackException e)
        {
            Check(e.Errors.Any(x => x.Contains(want)), what + ": an error says '" + want + "' (got: " + string.Join(" | ", e.Errors) + ")");
            Check(e.Message.Contains(want), what + ": the message lists it");
        }
        Check(ReferenceEquals(Techs.All[0], before) && DataPack.Current == null, what + ": nothing installed");
    }

    static void Test_DataValidation()
    {
        try
        {
            JsonValue p;
            // Top level.
            Fails(JsonValue.Parse("[]"), "a data pack is a JSON object", "not an object");
            p = BuiltinPack(); p.Set("format", JsonValue.Of("civsim-save")); Fails(p, "format: must be", "wrong format");
            p = BuiltinPack(); p.Set("version", JsonValue.Of(2L)); Fails(p, "newer than this build", "a newer version");
            p = BuiltinPack(); p.Fields.RemoveAll(f => f.Key == "version"); Fails(p, "version: missing", "no version");
            p = BuiltinPack(); p.Set("base", JsonValue.Of("mymod")); Fails(p, "the only base", "unknown base");
            p = BuiltinPack(); p.Set("buildings", JsonValue.Array()); Fails(p, "unknown section 'buildings'", "unknown section");
            // Missing pieces in a full pack.
            p = BuiltinPack(); p.Fields.RemoveAll(f => f.Key == "techniques"); Fails(p, "missing section 'techniques'", "missing section");
            p = BuiltinPack(); p.Fields.RemoveAll(f => f.Key == "people"); Fails(p, "missing section 'people'", "missing people");
            p = BuiltinPack(); p.Fields.RemoveAll(f => f.Key == "correlation"); Fails(p, "missing section 'correlation'", "missing correlation");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Fields.RemoveAll(f => f.Key == "yield"); Fails(p, "techniques[plough]: missing field 'yield'", "missing field");
            p = BuiltinPack(); p.Get("people").Fields.RemoveAll(f => f.Key == "maxTraits"); Fails(p, "people: missing field 'maxTraits'", "missing knob");
            // Unknown names.
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("id", JsonValue.Of("steam")); Fails(p, "missing 'plough' (a full pack lists every built-in entry: entries cannot be removed", "a built-in technique left out (M16: steam is an addition, plough is missing)");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("yeild", JsonValue.Of(1.2)); Fails(p, "unknown field 'yeild'", "unknown field");
            p = BuiltinPack(); Entry(p, "traits", "kind").Get("affinity").Set("charm", JsonValue.Of(0.5)); Fails(p, "unknown axis 'charm'", "unknown axis in a vector");
            p = BuiltinPack(); Entry(p, "events", "famine").Get("traitFactor").Set("greedy", JsonValue.Of(2.0)); Fails(p, "unknown trait 'greedy'", "unknown trait in a vector");
            p = BuiltinPack(); Entry(p, "actions", "preach").Get("ambitionFit").Set("love", JsonValue.Of(1.0)); Fails(p, "unknown ambition 'love'", "unknown ambition");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("domain", JsonValue.Of("magic")); Fails(p, "expected one of farming", "unknown enum value");
            p = BuiltinPack(); Entry(p, "levers", "drought").Set("id", JsonValue.Of("earthquake")); Fails(p, "unknown id 'earthquake'", "unknown lever");
            p = BuiltinPack(); Entry(p, "levers", "drought").Set("id", JsonValue.Of("earthquake")); Fails(p, "levers cannot be added in this version: each carries its rules in code", "a lever cannot be added");
            p = BuiltinPack(); Entry(p, "scenarios", "flame").Set("id", JsonValue.Of("conquer")); Fails(p, "unknown id 'conquer'", "unknown scenario");
            p = BuiltinPack(); p.Set("params", JsonValue.Parse("{\"NoSuchParam\":1}")); Fails(p, "params: unknown field SimParams.NoSuchParam", "unknown param");
            // Entries left out (nothing can be removed, M16), an addition without its fields, duplicates.
            p = BuiltinPack(); p.Get("techniques").Add(JsonValue.Parse("{\"id\":\"steam\"}")); Fails(p, "techniques[steam]: 'steam' is not a built-in id, so it is a new technique, which needs name, domain, tier (missing name, domain, tier)", "a new technique without its fields");
            p = BuiltinPack(); p.Get("commodities").Items.RemoveAt(4); Fails(p, "commodities: missing 'luxury'", "a commodity left out");
            p = BuiltinPack(); p.Get("actions").Items.RemoveAt(0); Fails(p, "actions: missing 'plot_coup'", "an action left out");
            p = BuiltinPack(); p.Get("techniques").Items[1] = JsonValue.Parse(p.Get("techniques").Items[0].ToString()); Fails(p, "'irrigation' is given twice", "a duplicate id");
            p = BuiltinPack(); Entry(p, "techniques", "calendar").Set("name", JsonValue.Of("writing")); Fails(p, "the name 'writing' is used twice", "a duplicate technique name");
            // Wrong types and ranges.
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("yield", JsonValue.Of("high")); Fails(p, "techniques[plough].yield: expected a number", "a string for a number");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("tier", JsonValue.Of(4L)); Fails(p, "tier: 4 is out of range [1, 3]", "a tier out of range");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("tier", JsonValue.Of(1.5)); Fails(p, "expected a whole number", "a fractional tier");
            p = BuiltinPack(); Entry(p, "traits", "kind").Set("frequency", JsonValue.Of(1.5)); Fails(p, "traits[kind].frequency: 1.5 is out of range [0, 1]", "a frequency above 1");
            p = BuiltinPack(); Entry(p, "levers", "drought").Set("cost", JsonValue.Of(0.0)); Fails(p, "levers[drought].cost: 0 is out of range (0", "a free lever");
            p = BuiltinPack(); Entry(p, "levers", "drought").Set("subtlety", JsonValue.Of(-0.1)); Fails(p, "subtlety: -0.1 is out of range", "a negative subtlety");
            p = BuiltinPack(); Entry(p, "events", "famine").Get("traitFactor").Set("hoarder", JsonValue.Of(0.0)); Fails(p, "traitFactor.hoarder: 0 is out of range (0", "a zero trait factor");
            p = BuiltinPack(); Entry(p, "actions", "preach").Set("verb", JsonValue.Of(" ")); Fails(p, "verb: must not be empty", "an empty verb");
            p = BuiltinPack(); p.Get("people").Set("formativeMinAge", JsonValue.Of(30L)); Fails(p, "formativeMinAge: must not be above formativeMaxAge", "formative ages crossed");
            p = BuiltinPack(); p.Get("people").Set("maxTraits", JsonValue.Of(9L)); Fails(p, "maxTraits: 9 is out of range [0, 8]", "more traits than there are");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("prereqs", JsonValue.Of(1.0)); Fails(p, "expected an array of technique ids", "prereqs not an array");
            // Prerequisites out of range.
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("prereqs", JsonValue.Parse("[\"crop_rotation\"]")); Fails(p, "a prerequisite must be an earlier technique", "a later prerequisite");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("prereqs", JsonValue.Parse("[\"plough\"]")); Fails(p, "a prerequisite must be an earlier technique", "itself as prerequisite");
            p = BuiltinPack(); Entry(p, "techniques", "iron").Set("prereqs", JsonValue.Parse("[99]")); Fails(p, "99 is out of range (techniques are 0..13)", "a prerequisite index out of range");
            p = BuiltinPack(); Entry(p, "techniques", "iron").Set("prereqs", JsonValue.Parse("[\"steel\"]")); Fails(p, "unknown technique 'steel'", "an unknown prerequisite");
            p = BuiltinPack(); Entry(p, "techniques", "iron").Set("prereqs", JsonValue.Parse("[\"bronze\",\"bronze\"]")); Fails(p, "'bronze' is given twice", "a prerequisite twice");
            // The correlation matrix.
            p = BuiltinPack(); p.Get("correlation").Items.RemoveAt(5); Fails(p, "expected 6 rows, one per axis", "a row short");
            p = BuiltinPack(); p.Get("correlation").Items[2].Add(JsonValue.Of(0.0)); Fails(p, "correlation[2]: expected 6 numbers", "a row too long");
            p = BuiltinPack(); p.Get("correlation").Items[3].Items[3] = JsonValue.Of(0.9); Fails(p, "the diagonal must be 1", "a diagonal not 1");
            p = BuiltinPack(); p.Get("correlation").Items[0].Items[4] = JsonValue.Of(0.5); Fails(p, "must be symmetric (aggression/ambition", "not symmetric");
            p = BuiltinPack(); p.Get("correlation").Items[0].Items[1] = JsonValue.Of(1.5); Fails(p, "1.5 is out of range [-1, 1]", "a correlation above 1");
            p = BuiltinPack();
            {
                var r = p.Get("correlation");
                void Set(int i, int j, double v) { r.Items[i].Items[j] = JsonValue.Of(v); r.Items[j].Items[i] = JsonValue.Of(v); }
                Set(0, 1, 0.9); Set(0, 2, 0.9); Set(1, 2, -0.9); // three axes that cannot all go together
            }
            Fails(p, "not positive definite", "a correlation matrix that is not positive definite");
            // Several errors are reported at once.
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("yield", JsonValue.Of(-1.0)); Entry(p, "commodities", "salt").Set("decay", JsonValue.Of(2.0));
            try { DataPack.Apply(p); Check(false, "two errors should fail"); }
            catch (DataPackException e) { Check(e.Errors.Count == 2, "both errors reported (" + e.Errors.Count + ")"); }
            // Partial packs are validated the same way.
            Fails(PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":11}]"), "yield: 11 is out of range [0, 10]", "a partial pack out of range");
            Fails(PartialPack("\"levers\":[{\"id\":\"meteor\",\"cost\":5}]"), "unknown id 'meteor'", "a partial pack with an unknown lever");
            Check(DataPack.Current == null, "no failed pack was installed");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataPartial()
    {
        try
        {
            var b = DefaultDefs.Create();
            // One technique's yield.
            var defs = DataPack.Apply(PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.5,\"comment\":\"stronger ploughs\"}]"));
            Check(Techs.All[Techs.Plough].Yield == 1.5, "the plough's yield is the pack's");
            Check(Techs.All[Techs.Plough].Degrade == 1.3 && Techs.All[Techs.Plough].Name == "the plough" && Techs.All[Techs.Irrigation].Yield == 1.12, "everything else is built-in");
            var resolved = DataPack.Resolve(PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.5}]"));
            var builtin = BuiltinPack();
            Entry(builtin, "techniques", "plough").Set("yield", JsonValue.Of(1.5));
            Check(resolved.Write(true) == builtin.Write(true), "resolved, it is the built-in pack with that one value changed");
            Check(DataPack.Write(defs).Write(true) == builtin.Write(true), "and Write of what is installed says the same");

            // The same without "base", asked for as partial.
            var noBase = JsonValue.Parse("{\"format\":\"civsim-data\",\"version\":1,\"commodities\":[{\"id\":\"salt\",\"value\":5}]}");
            DataPack.Apply(noBase, partial: true);
            Check(Commodities.All[(int)Commodity.Salt].Value == 5 && Commodities.All[(int)Commodity.Salt].DepositChance == 0.15, "partial: true works without a base");
            Check(Techs.All[Techs.Plough].Yield == 1.15, "packs do not stack: the earlier mod's plough is gone");
            try { DataPack.Apply(noBase); Check(false, "without base or partial, it is a full pack and fails"); }
            catch (DataPackException e) { Check(e.Errors.Any(x => x.Contains("missing section 'axes'")) && e.Errors.Any(x => x.Contains("\"base\": \"builtin\"")), "a full pack missing sections says how to make it partial"); }

            // A trait's frequency: Params sets only that one.
            var freqPack = PartialPack("\"traits\":[{\"id\":\"zealot\",\"frequency\":0.2}]");
            DataPack.Apply(freqPack);
            var p = new SimParams();
            p.InitialTraitFreq[DefaultDefs.Kind] = 0.3; // the caller's own value is kept for traits the pack does not name
            DataPack.Params(freqPack, p);
            Check(p.InitialTraitFreq[DefaultDefs.Zealot] == 0.2 && p.InitialTraitFreq[DefaultDefs.Kind] == 0.3 && p.InitialTraitFreq[DefaultDefs.Brave] == 0.10, "Params: the named trait's frequency, the rest untouched");
            var p2 = DataPack.Params(BuiltinPack(), p);
            Check(p2.InitialTraitFreq[DefaultDefs.Kind] == 0.12, "a full pack sets every frequency");

            // A lever's cost and subtlety.
            DataPack.Apply(PartialPack("\"levers\":[{\"id\":\"drought\",\"cost\":4,\"subtlety\":1}]"));
            var w = SmallWorld(5, 6);
            var plan = new InterventionPlan { Kind = LeverKind.Drought, Settlement = 1, Strength = 0.5, Years = 1 };
            Near(PlayerSystem.Cost(w, plan), 4 * 1.0 * 1 * 1 * 1, 1e-12, "a drought costs the pack's base cost (subtlety 1: no blatancy surcharge)");
            Check(PlayerSystem.Def(LeverKind.Drought).Name == "drought" && PlayerSystem.Def(LeverKind.Drought).MaxYears == 5, "the lever keeps its name and rules");

            // A vector names only what it changes; a 0 clears an entry.
            var d = DataPack.Apply(PartialPack("\"traits\":[{\"id\":\"visionary\",\"affinity\":{\"curiosity\":0.9,\"orthodoxy\":0}}],\"actions\":[{\"id\":\"preach\",\"traitBonus\":{\"kind\":0.25}}]"));
            var vis = d.Traits[DefaultDefs.Visionary];
            Check(vis.AxisAffinity[DefaultDefs.Curiosity] == 0.9 && vis.AxisAffinity[DefaultDefs.Orthodoxy] == 0 && vis.AxisModifier[DefaultDefs.Curiosity] == 0.4, "trait affinity: curiosity changed, orthodoxy cleared, the modifier kept");
            var pr = Actions.Of(ActionKind.Preach);
            Check(pr.TraitBonus[DefaultDefs.Kind] == 0.25 && pr.TraitBonus[DefaultDefs.Zealot] == 1.0 && pr.AxisWeights[DefaultDefs.Orthodoxy] == 0.7, "action trait bonus: one added, the others kept");

            // Knobs, a scenario's name, an event and the correlation (whole) in one pack.
            var corr = BuiltinPack().Get("correlation");
            corr.Items[0].Items[4] = JsonValue.Of(0.5); corr.Items[4].Items[0] = JsonValue.Of(0.5);
            var big = PartialPack("\"people\":{\"maxTraits\":3},\"scenarios\":[{\"id\":\"flame\",\"name\":\"Tend the fire\"}],\"events\":[{\"id\":\"plague\",\"exposure\":0.7}],\"correlation\":" + corr);
            d = DataPack.Apply(big);
            Check(d.MaxTraits == 3 && d.TraitFloor == b.TraitFloor && d.SkillMax == b.SkillMax, "a knob changed, the others kept");
            Check(Scenarios.Def(Scenarios.Flame).Name == "Tend the fire" && Scenarios.Def(Scenarios.Flame).Description == Scenarios.All[0].Description && Scenarios.Def(Scenarios.Flame).WinRule.Length > 0, "a scenario renamed; its description and rules kept");
            Check(d.Events[DefaultDefs.Plague].Exposure == 0.7 && d.Events[DefaultDefs.Plague].Phrase == "lived through a plague" && d.Events[DefaultDefs.Plague].TraitFactor[DefaultDefs.Zealot] == 1.8, "an event's exposure changed, the rest kept");
            Check(d.Correlation[0, 4] == 0.5 && d.Correlation[4, 0] == 0.5 && d.Correlation[1, 4] == -0.3, "the correlation matrix given whole");
            Check(DataWorldHash(9, 8, 30, d) != DataWorldHash(9, 8, 30, DataPack.Check(PartialPack(""))), "and the world differs from the built-in one (30 years: people are promoted with the new knobs and correlations)");

            // An empty partial pack is the built-ins.
            Check(DataPack.Resolve(PartialPack("")).Write(true) == DataPack.Builtin().Write(true), "an empty partial pack resolves to the built-in pack (whatever is installed)");
            DataPack.Reset();
            Check(DataPack.Builtin().Write(true) == BuiltinPackText(), "which is Write of the built-ins once they are installed");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataModWorld()
    {
        var mod = PartialPack("\"techniques\":[{\"id\":\"plough\",\"yield\":1.45},{\"id\":\"irrigation\",\"yield\":1.3}],\"commodities\":[{\"id\":\"salt\",\"depositChance\":0.6}],\"traits\":[{\"id\":\"defiant\",\"frequency\":0.2}],\"levers\":[{\"id\":\"drought\",\"cost\":2}],\"params\":{\"TechBase\":0.002}");
        ulong seed = 11;
        try
        {
            // A technique's yield changes the harvest by exactly that factor.
            DataPack.Apply(mod);
            var w0 = SmallWorld(71, 12, p => { p.TechBase = 0; });
            var a = w0.Settlements[0];
            TechSystem.Ensure(a);
            double stores = a.FoodStores, goods = a.Goods;
            double h0 = Economy.Produce(w0, a);
            a.FoodStores = stores; a.Goods = goods;
            a.Techs[Techs.Plough] = true;
            TechSystem.Recompute(a);
            double h1 = Economy.Produce(w0, a);
            Near(h1 / h0, 1.45, 1e-9, "with the mod, the plough raises the harvest by the mod's 1.45");
            DataPack.Reset();

            // The modded world differs from the built-in one.
            var pBase = new SimParams { Settlements = 10, PopulationPerSettlement = 10_000 };
            var wb = World.Create(DefaultDefs.Create(), pBase, seed);
            var defs = DataPack.Apply(mod);
            var p = DataPack.Params(mod, new SimParams { Settlements = 10, PopulationPerSettlement = 10_000 });
            var w = World.Create(defs, p, seed);
            Check(p.InitialTraitFreq[DefaultDefs.Defiant] == 0.2 && p.TechBase == 0.002, "the world's parameters carry the mod's frequency and params");
            // Play a little: an intervention (the mod's cheap drought) and a storyteller mode go into the log.
            for (int s = 0; s < 40; s++) Simulator.Step(w);
            DataPack.Reset();
            for (int s = 0; s < 40; s++) Simulator.Step(wb);
            DataPack.Apply(mod);
            Check(w.StateHash() != wb.StateHash(), "the mod changes the world");
            int known = 0, knownB = 0;
            foreach (var s in w.Settlements) if (s.Techs != null) known += s.Techs.Count(x => x);
            foreach (var s in wb.Settlements) if (s.Techs != null) knownB += s.Techs.Count(x => x);
            Check(known > knownB, "ten times the invention rate: more techniques known after ten years (" + known + " vs " + knownB + ")");

            var target = w.Settlements.First(s => s.Alive).Id;
            var plan = new InterventionPlan { Kind = LeverKind.Drought, Settlement = target, Strength = 0.6, Years = 2 };
            Near(PlayerSystem.Cost(w, plan), 2 * 1.1 * Math.Pow(2, w.Params.PlayerYearsPower) * (1 + w.Params.PlayerBlatant * 0.1), 1e-9, "the drought costs the mod's price");
            var iv = PlayerSystem.Apply(w, plan);
            Check(iv != null, "the intervention applies");
            for (int s = 0; s < 12; s++) Simulator.Step(w);
            PlayerSystem.SetStoryteller(w, StorytellerMode.Drama);
            for (int s = 0; s < 20; s++) Simulator.Step(w);
            Check(w.Player.Log.Count >= 2, "the log has the player's choices (" + w.Player.Log.Count + ")");

            // Save, forget the mod, load from the text: the save brings its pack and replays to the same hash.
            var save = SaveGame.Of(w, mod, "modded");
            ulong hash = w.StateHash();
            var text = save.Write();
            DataPack.Reset();
            var g = SaveGame.Parse(text);
            Check(g.Data != null && g.Data.Get("base").Text == "builtin", "the save carries the partial pack");
            var loaded = Replay.Load(g);
            Check(loaded.StateHash() == hash, "the save replays to the same hash (" + loaded.StateHash().ToString("x16") + " vs " + hash.ToString("x16") + ")");
            Check(Techs.All[Techs.Plough].Yield == 1.45, "loading installed the save's pack");
            var mid = Replay.To(g, g.Season - 20);
            for (int s = 0; s < 20; s++) Simulator.Step(mid);
            Check(mid.StateHash() == hash, "replaying to an earlier season and stepping on gives the same world");

            // The same save resolved to a full pack replays the same.
            DataPack.Reset();
            var gFull = SaveGame.Parse(text); gFull.Data = DataPack.Resolve(mod);
            Check(Replay.Load(gFull).StateHash() == hash, "a save holding the resolved (full) pack replays the same");

            // Without its pack, the save does not replay (the check catches it).
            DataPack.Reset();
            var gNone = SaveGame.Parse(text); gNone.Data = null;
            bool threw = false;
            try { Replay.Load(gNone); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "without the pack, the hash check refuses the save");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataNumbers()
    {
        var values = new[] { 0.1, 1.0 / 3, 2.0 / 3, 0.30000000000000004, 1e-300, 5e-324, double.Epsilon * 3, -0.0, 0.0, 1.15, 9.999999999999998, 123456789.123456789, double.MaxValue, -double.MaxValue, Math.PI, Math.E, 1e21, 1e-7, 4.35, 0.07 };
        foreach (var v in values)
        {
            var back = JsonValue.Parse(JsonValue.Of(v).Write(false)).AsDouble();
            Check(BitConverter.DoubleToInt64Bits(back) == BitConverter.DoubleToInt64Bits(v), "JSON keeps " + v.ToString("R") + " bit for bit");
        }
        Check(JsonValue.Parse(JsonValue.Of(ulong.MaxValue).ToString()).AsULong() == ulong.MaxValue, "and a ulong's 64 bits");
        try
        {
            // Through a pack: odd values in a technique, a commodity, a vector and the correlation.
            var pack = BuiltinPack();
            var tech = Entry(pack, "techniques", "plough");
            var odd = new[] { 1.0 / 3, 0.30000000000000004, 5e-324, 9.999999999999998, Math.PI / 2, 1e-300, -0.0 };
            string[] fields = { "yield", "craft", "spoilage", "plague", "invention", "degrade", "defense" };
            for (int i = 0; i < fields.Length; i++) tech.Set(fields[i], JsonValue.Of(odd[i]));
            Entry(pack, "commodities", "tin").Set("need", JsonValue.Of(1.0 / 7));
            Entry(pack, "traits", "kind").Get("affinity").Set("empathy", JsonValue.Of(-2.0 / 3));
            Entry(pack, "actions", "hoard").Get("needFit").Set("wealth", JsonValue.Of(-0.0));
            var r = pack.Get("correlation");
            r.Items[0].Items[4] = JsonValue.Of(0.1 + 0.2); r.Items[4].Items[0] = JsonValue.Of(0.1 + 0.2);
            var text = pack.Write(true);
            var defs = DataPack.Apply(JsonValue.Parse(text));
            var t = Techs.All[Techs.Plough];
            double[] got = { t.Yield, t.Craft, t.Spoilage, t.Plague, t.Invention, t.Degrade, t.Defense };
            for (int i = 0; i < odd.Length; i++)
                Check(BitConverter.DoubleToInt64Bits(got[i]) == BitConverter.DoubleToInt64Bits(odd[i]), "techniques[plough]." + fields[i] + " = " + odd[i].ToString("R") + " exactly");
            Check(Commodities.All[(int)Commodity.Tin].Need == 1.0 / 7, "a commodity's need exactly");
            Check(defs.Traits[DefaultDefs.Kind].AxisAffinity[DefaultDefs.Empathy] == -2.0 / 3, "a trait affinity exactly");
            Check(BitConverter.DoubleToInt64Bits(Actions.Of(ActionKind.Hoard).NeedFit[(int)Need.Wealth]) == BitConverter.DoubleToInt64Bits(-0.0), "a negative zero stays negative");
            Check(defs.Correlation[0, 4] == 0.1 + 0.2, "a correlation exactly");
            Check(DataPack.Write(defs).Write(true) == text, "and Write gives the same text back");
        }
        finally { DataPack.Reset(); }
    }

    /// <summary>The repo root: the first directory up from here (or from the test assembly) with data/builtin.json.</summary>
    static string RepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "data", "builtin.json")) && Directory.Exists(Path.Combine(d.FullName, "Core"))) return d.FullName;
        return null;
    }

    static void Test_DataFiles()
    {
        var root = RepoRoot();
        Check(root != null, "found the repo root (data/builtin.json) from " + Directory.GetCurrentDirectory());
        if (root == null) return;
        var file = File.ReadAllText(Path.Combine(root, "data", "builtin.json")).Replace("\r\n", "\n");
        Check(file == BuiltinPackText() + "\n", "data/builtin.json is DataPack.Write of the built-ins (regenerate: civsim data export --out data/builtin.json)");
        try
        {
            var modText = File.ReadAllText(Path.Combine(root, "data", "example-mod.json"));
            var mod = JsonValue.Parse(modText);
            Check(DataPack.IsPartial(mod) && mod.Get("comment")?.AsString()?.Length > 40, "the example mod is partial and explains itself");
            var defs = DataPack.Apply(mod);
            var p = DataPack.Params(mod, new SimParams());
            Check(Techs.All[Techs.Irrigation].Yield == 1.2 && Commodities.All[(int)Commodity.Salt].Value == 4 && PlayerSystem.Def(LeverKind.Vision).BaseCost == 20, "its tweaks are installed");
            Check(defs.Events[DefaultDefs.Famine].TraitFactor[DefaultDefs.Hoarder] == 3 && defs.Events[DefaultDefs.Famine].TraitFactor[DefaultDefs.Cruel] == 1.3, "its famine tweak keeps the other factors");
            Check(p.InitialTraitFreq[DefaultDefs.Visionary] == 0.02 && p.TechBase == 0.00024, "its frequency and params");
            var w = World.Create(defs, p, 2);
            for (int s = 0; s < 8; s++) Simulator.Step(w);
            Check(w.Population > 0, "a world runs with it");
        }
        finally { DataPack.Reset(); }
    }

    // ---------- M16: adding entries ----------

    /// <summary>A partial pack adding two techniques, a trait and two commodities (data/example-additions.json's
    /// entries), plus `extra` sections.</summary>
    static JsonValue AddPack(string extra = "")
    {
        return PartialPack("\"techniques\":[{\"id\":\"glassmaking\",\"name\":\"glassmaking\",\"domain\":\"craft\",\"tier\":1,\"prereqs\":[\"pottery\"],\"resource\":\"materials\",\"craft\":1.08},"
            + "{\"id\":\"watermill\",\"name\":\"the watermill\",\"domain\":\"farming\",\"tier\":3,\"prereqs\":[\"plough\",\"mathematics\"],\"need\":\"famine\",\"yield\":1.06,\"degrade\":0.9}],"
            + "\"traits\":[{\"id\":\"shrewd\",\"name\":\"Shrewd\",\"frequency\":0.06,\"affinity\":{\"ambition\":0.3,\"curiosity\":0.3},\"modifier\":{\"ambition\":0.2}}],"
            + "\"events\":[{\"id\":\"famine\",\"traitFactor\":{\"shrewd\":1.3}}],\"actions\":[{\"id\":\"hoard\",\"traitBonus\":{\"shrewd\":0.4}}],"
            + "\"commodities\":[{\"id\":\"amber\",\"name\":\"amber\",\"kind\":\"luxury\",\"depositChance\":0.08,\"need\":0.002,\"decay\":0.02,\"value\":18},"
            + "{\"id\":\"wool\",\"name\":\"wool\",\"kind\":\"staple\",\"depositChance\":0.2,\"need\":0.008,\"decay\":0.15,\"value\":2}]" + extra);
    }

    /// <summary>A world made as a caller makes one under a pack (the pack installed already).</summary>
    static World PackWorld(JsonValue pack, ulong seed, int settlements, Action<SimParams> tweak = null)
    {
        var p = new SimParams { Settlements = settlements, PopulationPerSettlement = 10_000 };
        tweak?.Invoke(p);
        DataPack.Params(pack, p);
        return World.Create(DataPack.Check(pack), p, seed);
    }

    static void Test_DataAdditions()
    {
        ulong h0 = DataWorldHash(5, 12, 40);
        var pack = AddPack();
        try
        {
            var defs = DataPack.Apply(pack);
            Check(Techs.Count == 16 && Techs.All.Length == 16 && Commodities.Count == 7 && defs.Traits.Length == 9, "the tables hold the added entries (" + Techs.Count + " techniques, " + Commodities.Count + " commodities, " + defs.Traits.Length + " traits)");
            var glass = Techs.All[14]; var mill = Techs.All[15];
            Check(glass.Id == 14 && glass.Name == "glassmaking" && glass.Domain == TechDomain.Craft && glass.Prereqs.SequenceEqual(new[] { Techs.Pottery }) && glass.Craft == 1.08 && glass.Yield == 1 && glass.Defense == 0 && glass.Need == TechNeed.None,
                "an added technique: its fields, and neutral values for those it leaves out");
            Check(mill.Id == 15 && mill.Prereqs.SequenceEqual(new[] { Techs.Plough, Techs.Mathematics }) && mill.Tier == 3 && mill.Resource == TechResource.None, "and one after two built-in techniques");
            Check(Commodities.All[5].Id == (Commodity)5 && Commodities.All[5].Kind == CommodityKind.Luxury && Commodities.All[6].Kind == CommodityKind.Staple && Names.Commodity(6) == "wool", "added commodities: their index, kind and name");
            Check(Commodities.All[(int)Commodity.Salt].Kind == CommodityKind.Staple && Commodities.All[(int)Commodity.Tin].Kind == CommodityKind.Metal && Commodities.All[(int)Commodity.Luxury].Kind == CommodityKind.Luxury, "the built-ins keep their kinds");
            var sh = defs.Traits[8];
            Check(sh.Id == "shrewd" && sh.ExclusionGroup == -1 && sh.AxisAffinity[DefaultDefs.Ambition] == 0.3 && sh.AxisModifier[DefaultDefs.Ambition] == 0.2 && sh.AxisModifier[DefaultDefs.Patience] == 0, "an added trait");
            Check(defs.Events.All(e => e.TraitFactor.Length == 9) && defs.Events[DefaultDefs.Famine].TraitFactor[8] == 1.3 && defs.Events[DefaultDefs.Plague].TraitFactor[8] == 1 && defs.Events[DefaultDefs.Famine].TraitFactor[DefaultDefs.Hoarder] == 2.5,
                "every event's trait factors cover the new trait (1 unless given)");
            Check(Actions.All.All(a => a.TraitBonus.Length == 9) && Actions.Of(ActionKind.Hoard).TraitBonus[8] == 0.4 && Actions.Of(ActionKind.Preach).TraitBonus[8] == 0 && Actions.Of(ActionKind.Hoard).TraitBonus[DefaultDefs.Hoarder] == 1.2,
                "every action's trait bonuses cover it (0 unless given)");
            var prm = DataPack.Params(pack, new SimParams());
            Check(prm.InitialTraitFreq.Length == 9 && prm.InitialTraitFreq[8] == 0.06 && prm.InitialTraitFreq[DefaultDefs.Kind] == 0.12, "Params lengthens the starting frequencies");

            // The world: arrays sized from the tables, the new entries at work, and determinism.
            Action<SimParams> fast = q => { q.TechBase = 0.003; };
            var w = PackWorld(pack, 21, 16, fast);
            for (int st = 0; st < 60 * 4; st++) Simulator.Step(w);
            var w2 = PackWorld(pack, 21, 16, fast);
            for (int st = 0; st < 60 * 4; st++) Simulator.Step(w2);
            Check(w.StateHash() == w2.StateHash(), "a world with additions is deterministic (" + w.StateHash().ToString("x16") + ")");
            var live = w.Settlements.Where(x => x.Alive && x.Population > 0).ToList();
            Check(w.TechInventions.Length == 16 && w.Sites.All(x => x.Deposits.Length == 7) && live.All(x => x.Techs.Length == 16 && x.Stock.Length == 7 && x.ShortageEvent.Length == 7)
                && live.All(x => x.AllCohorts.All(c => c.TraitCounts.Length == 9)), "world, site, settlement and cohort arrays are sized from the tables");
            Check(w.TechInventions[14] > 0 && w.Chronicle.Any(e => e.Type == WorldEventType.TechInvented && e.Detail == "glassmaking"), "the added technique is invented (" + w.TechInventions[14] + " times) and chronicled");
            var knowsGlass = live.FirstOrDefault(x => x.Techs[14]);
            Check(knowsGlass != null, "a settlement knows glassmaking");
            if (knowsGlass != null)
            {
                double before = knowsGlass.TechCraft;
                knowsGlass.Techs[14] = false; TechSystem.Recompute(knowsGlass, w.Params); double without = knowsGlass.TechCraft;
                knowsGlass.Techs[14] = true; TechSystem.Recompute(knowsGlass, w.Params);
                Near(before / without, 1.08, 1e-9, "and its craft multiplier is the pack's");
            }
            Check(live.Where(x => !(x.Techs[Techs.Plough] && x.Techs[Techs.Mathematics])).All(x => TechSystem.InventionRate(w, x, 15) == 0), "the watermill needs its prerequisites");
            Check(live.All(x => x.Wanted[6] == 1) && live.All(x => x.Wanted[5] == x.Wanted[(int)Commodity.Luxury]), "wool is wanted everywhere like salt, amber with wealth like fine goods");
            Check(w.Sites.Any(x => x.Deposits[6]) && live.Any(x => TradeSystem.HasDeposit(w, x, 6) && x.Stock[6] > 0), "wool is found and worked");
            Check(!w.Chronicle.Any(e => e.Type == WorldEventType.Shortage && e.Commodity == 5), "no shortages of amber (a luxury)");
            long shrewd = live.Sum(x => x.AllCohorts.Sum(c => c.TraitCounts[8]));
            var shrewdChar = w.Characters.FirstOrDefault(c => c.Traits != null && c.Traits.Contains(8));
            Check(shrewd > 0 && shrewdChar != null, "people and characters have the new trait (" + shrewd + " people)");
            if (shrewdChar != null) Check(Biography.Of(w, shrewdChar.Id).Contains("hrewd"), "a biography names it");
            var wb = World.Create(DefaultDefs.Create(), new SimParams { Settlements = 16, PopulationPerSettlement = 10_000, TechBase = 0.003 }, 21);
            DataPack.Reset();
            for (int st = 0; st < 20; st++) Simulator.Step(wb);
            DataPack.Apply(pack);
            var w3 = PackWorld(pack, 21, 16, fast);
            for (int st = 0; st < 20; st++) Simulator.Step(w3);
            Check(w3.StateHash() != wb.StateHash(), "and it differs from the built-in world");
        }
        finally { DataPack.Reset(); }
        Check(Techs.Count == 14 && Commodities.Count == 5 && Techs.All.Length == Techs.BuiltinCount && Commodities.Count == Commodities.BuiltinCount, "Reset gives back the built-in tables");
        Check(DataWorldHash(5, 12, 40) == h0, "and the built-in world");
    }

    static void Test_DataAdditionsSave()
    {
        var pack = AddPack();
        try
        {
            // Write round-trips a resolved pack with additions: added entries are written whole, kinds for added
            // commodities only.
            var full = DataPack.Resolve(pack);
            Check(full.Get("techniques").Items.Count == 16 && full.Get("traits").Items.Count == 9 && full.Get("commodities").Items.Count == 7, "a resolved pack lists the additions");
            var g0 = Entry(full, "techniques", "glassmaking");
            Check(g0.Has("yield") && g0.Has("defense") && !g0.Has("disabled") && Entry(full, "commodities", "amber").Get("kind").Text == "luxury" && !Entry(full, "commodities", "salt").Has("kind"),
                "added entries written whole; kind only for added commodities, disabled only when true");
            var d2 = DataPack.Apply(full);
            var p2 = DataPack.Params(full, new SimParams());
            Check(DataPack.Write(d2, p2).Write(true) == full.Write(true), "Write of the installed full pack is the pack");
            Check(DataPack.Resolve(full).Write(true) == full.Write(true), "and it resolves to itself");

            DataPack.Apply(pack);
            var w = PackWorld(pack, 33, 12, q => q.TechBase = 0.003);
            for (int st = 0; st < 40; st++) Simulator.Step(w);
            var target = w.Settlements.First(x => x.Alive && x.Population > 0 && !w.Sites[x.SiteId - 1].Deposits[6]);
            var iv = PlayerSystem.Apply(w, new InterventionPlan { Kind = LeverKind.RevealDeposit, Settlement = target.Id, Strength = 1, Years = 1, Commodity = 6 });
            Check(iv != null && w.Sites[target.SiteId - 1].Deposits[6], "the player can reveal a vein of an added commodity");
            for (int st = 0; st < 40; st++) Simulator.Step(w);
            Check(w.Chronicle.Any(e => e.Commodity == 6 && EventText.Sentence(new StoryIndex(w), e, -1, true).Contains("wool")), "the chronicle names it");
            ulong hash = w.StateHash();
            var text = SaveGame.Of(w, pack, "additions").Write();
            DataPack.Reset();
            var g = SaveGame.Parse(text);
            var loaded = Replay.Load(g);
            Check(loaded.StateHash() == hash && Techs.Count == 16 && Commodities.Count == 7, "the save installs its pack and replays to the same hash");
            var mid = Replay.To(g, g.Season - 24);
            for (int st = 0; st < 24; st++) Simulator.Step(mid);
            Check(mid.StateHash() == hash, "a rewind stepped on reaches it too");
            DataPack.Reset();
            var gFull = SaveGame.Parse(text); gFull.Data = DataPack.Resolve(pack);
            Check(Replay.Load(gFull).StateHash() == hash, "and so does the save holding the resolved pack");
            DataPack.Reset();
            var gNone = SaveGame.Parse(text); gNone.Data = null;
            bool threw = false;
            try { Replay.Load(gNone); } catch (Exception) { threw = true; }
            Check(threw, "without its pack the save is refused");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataAdditionsValidation()
    {
        try
        {
            const string T = "\"domain\":\"craft\",\"tier\":1";
            const string C = "\"depositChance\":0.1,\"need\":0.01,\"decay\":0.1,\"value\":3";
            var bad = PartialPack(
                "\"techniques\":[{\"id\":\"Steam Engine\",\"name\":\"steam engine\"," + T + "},{\"id\":\"steam__engine\",\"name\":\"steam engines\"," + T + "},"
                + "{\"id\":\"steam\",\"name\":\"steam\"," + T + ",\"prereqs\":[\"kiln\"]},{\"id\":\"kiln\",\"name\":\"kiln\"," + T + "},{\"id\":\"kiln\",\"name\":\"kilns\"," + T + "},"
                + "{\"id\":\"bellows\",\"name\":\"bellows\"},{\"id\":\"forge\",\"name\":\"pottery\"," + T + "}],"
                + "\"traits\":[{\"id\":\"shrewd\",\"name\":\"Shrewd\"},{\"id\":\"grim\",\"name\":\"Grim\",\"frequency\":2}],"
                + "\"commodities\":[{\"id\":\"amber\",\"name\":\"amber\",\"kind\":\"metal\"," + C + "},{\"id\":\"salt\",\"kind\":\"staple\"},{\"id\":\"wool\",\"name\":\"salt\",\"kind\":\"staple\"," + C + "}],"
                + "\"actions\":[{\"id\":\"bribe\",\"verb\":\"bribed\"}],\"axes\":[{\"id\":\"charm\",\"name\":\"Charm\"}],\"skills\":[{\"id\":\"sailing\",\"name\":\"Sailing\"}],"
                + "\"events\":[{\"id\":\"flood\",\"name\":\"Flood\"}],\"levers\":[{\"id\":\"meteor\",\"cost\":5}],\"scenarios\":[{\"id\":\"conquer\",\"name\":\"Conquer\"}]");
            var want = new[]
            {
                "techniques: 'Steam Engine' is not a valid id for a new technique (snake_case",
                "techniques: 'steam__engine' is not a valid id",
                "techniques[steam].prereqs: 'kiln' is out of range: a prerequisite must be an earlier technique than 'steam'",
                "techniques: 'kiln' is given twice",
                "techniques[bellows]: 'bellows' is not a built-in id, so it is a new technique, which needs name, domain, tier (missing domain, tier)",
                "techniques: the name 'pottery' is used twice",
                "traits[shrewd]: 'shrewd' is not a built-in id, so it is a new trait, which needs name, frequency (missing frequency)",
                "traits[grim].frequency: 2 is out of range [0, 1]",
                "commodities[amber].kind: expected staple (always wanted, like salt) or luxury (wanted with wealth, like fine goods), not 'metal': metals' rules are in code",
                "commodities[salt].kind: a built-in commodity's kind is fixed",
                "commodities[wool].name: 'salt' is already the name of 'salt'",
                "actions: unknown id 'bribe' (ids: plot_coup",
                "actions cannot be added in this version: each carries its rules in code",
                "axes: unknown id 'charm'", "axes cannot be added in this version",
                "skills: unknown id 'sailing'", "skills cannot be added in this version",
                "events: unknown id 'flood'", "formative events cannot be added in this version",
                "levers: unknown id 'meteor'", "levers cannot be added in this version",
                "scenarios: unknown id 'conquer'", "scenarios cannot be added in this version: each is won by a rule in code",
            };
            try
            {
                DataPack.Apply(bad);
                Check(false, "a pack with bad additions should fail");
            }
            catch (DataPackException e)
            {
                foreach (var x in want) Check(e.Errors.Any(y => y.Contains(x)), "reported: " + x + (e.Errors.Any(y => y.Contains(x)) ? "" : " (got: " + string.Join(" | ", e.Errors) + ")"));
                Check(e.Errors.Count == 17, "17 errors, all at once (" + e.Errors.Count + ")");
            }
            Check(DataPack.Current == null && Techs.Count == 14 && Commodities.Count == 5, "nothing was installed");

            // Limits, and an added trait or technique named in a vector or a prerequisite before it exists.
            var many = new System.Text.StringBuilder();
            for (int i = 0; i < 27; i++) many.Append((i > 0 ? "," : "") + "{\"id\":\"ore" + i + "\",\"name\":\"ore " + i + "\",\"kind\":\"staple\"," + C + "}");
            Fails(PartialPack("\"commodities\":[" + many + "]"), "'ore26': at most 31 commodities in all (a polity's monopolies are bits of a 32-bit integer)", "too many commodities");
            var techs = new System.Text.StringBuilder();
            for (int i = 0; i < 243; i++) techs.Append((i > 0 ? "," : "") + "{\"id\":\"t" + i + "\",\"name\":\"t" + i + "\"," + T + "}");
            Fails(PartialPack("\"techniques\":[" + techs + "]"), "'t242': at most 256 techniques in all", "too many techniques");
            Fails(PartialPack("\"techniques\":[{\"id\":\"plough\",\"prereqs\":[\"kiln\"]},{\"id\":\"kiln\",\"name\":\"kiln\"," + T + "}]"), "'kiln' is out of range: a prerequisite must be an earlier technique than 'plough'", "a built-in technique cannot need an added one");
            Fails(PartialPack("\"actions\":[{\"id\":\"preach\",\"traitBonus\":{\"shrewd\":1}}]"), "unknown trait 'shrewd'", "a trait bonus for a trait no pack adds");
            // A full pack with additions: the new entries need only their required fields; built-in ones every field.
            var fullAdd = BuiltinPack();
            fullAdd.Get("techniques").Add(JsonValue.Parse("{\"id\":\"kiln\",\"name\":\"kiln\"," + T + "}"));
            fullAdd.Get("traits").Add(JsonValue.Parse("{\"id\":\"grim\",\"name\":\"Grim\",\"frequency\":0.05}"));
            fullAdd.Get("commodities").Add(JsonValue.Parse("{\"id\":\"wool\",\"name\":\"wool\",\"kind\":\"staple\"," + C + "}"));
            var dfa = DataPack.Apply(fullAdd);
            Check(Techs.Count == 15 && dfa.Traits.Length == 9 && Commodities.Count == 6, "a full pack can add entries too");
        }
        finally { DataPack.Reset(); }
    }

    static void Test_DataDisable()
    {
        Check(BuiltinPack().Get("techniques").Items.All(x => !x.Has("disabled")) && BuiltinPack().Get("commodities").Items.All(x => !x.Has("kind")), "the built-in pack writes no optional fields");
        try
        {
            Action<SimParams> fast = q => { q.TechBase = 0.004; };
            var none = PartialPack("");
            var off = PartialPack("\"techniques\":[{\"id\":\"writing\",\"disabled\":true}]");
            DataPack.Apply(none);
            var wb = PackWorld(none, 8, 16, fast);
            for (int st = 0; st < 80 * 4; st++) Simulator.Step(wb);
            Check(wb.TechInventions[Techs.Writing] > 0, "with the built-ins, writing is invented in this world (" + wb.TechInventions[Techs.Writing] + " times)");
            DataPack.Apply(off);
            Check(Techs.All[Techs.Writing].Disabled && !Techs.All[Techs.Plough].Disabled, "writing is disabled");
            var w = PackWorld(off, 8, 16, fast);
            for (int st = 0; st < 80 * 4; st++) Simulator.Step(w);
            Check(w.TechInventions[Techs.Writing] == 0 && w.TechInventions[Techs.Calendar] == 0 && w.TechInventions[Techs.Mathematics] == 0, "neither it nor what needs it is invented");
            Check(w.Settlements.All(x => x.Techs == null || (!x.Techs[Techs.Writing] && !x.Techs[Techs.Calendar] && !x.Techs[Techs.Mathematics])), "and no one knows them");
            Check(w.Settlements.Where(x => x.Alive).All(x => TechSystem.InventionRate(w, x, Techs.Writing) == 0), "its invention rate is 0 everywhere");
            Check(w.TechInventions.Sum() > 0, "other techniques are invented");
            // Taught: a settlement that somehow knows it does not pass it on.
            var a = w.Settlements.First(x => x.Alive && x.Population > 0);
            a.Techs[Techs.Writing] = true;
            for (int st = 0; st < 20 * 4; st++) Simulator.Step(w);
            Check(w.Settlements.Where(x => x.Id != a.Id && x.FoundedFrom != a.Id).All(x => x.Techs == null || !x.Techs[Techs.Writing]), "it does not spread from the one that knows it (only its own settlers carry it)");
            var written = DataPack.Write(DataPack.Check(off));
            Check(Entry(written, "techniques", "writing").Get("disabled").Bool && !Entry(written, "techniques", "plough").Has("disabled"), "Write gives \"disabled\": true for it alone");
            DataPack.Reset();
            Fails(PartialPack("\"techniques\":[{\"id\":\"writing\",\"disabled\":\"yes\"}]"), "techniques[writing].disabled: expected true or false", "disabled must be true or false");
        }
        finally { DataPack.Reset(); }
        // "disabled": false everywhere is the built-in world.
        var allOn = new System.Text.StringBuilder();
        for (int t = 0; t < Techs.Count; t++) allOn.Append((t > 0 ? "," : "") + "{\"id\":\"" + DataPack.Snake(typeof(Techs).GetFields().First(f => f.IsLiteral && f.Name != "BuiltinCount" && (int)f.GetRawConstantValue() == t).Name) + "\",\"disabled\":false}");
        ulong h0 = DataWorldHash(4, 10, 30);
        try { Check(DataWorldHash(4, 10, 30, DataPack.Apply(PartialPack("\"techniques\":[" + allOn + "]"))) == h0, "\"disabled\": false on every technique gives the built-in world"); }
        finally { DataPack.Reset(); }
    }

    static void Test_DataManyTechs()
    {
        try
        {
            // 60 added techniques: 74 in all, more than one 64-bit word in the state hash.
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 60; i++) sb.Append((i > 0 ? "," : "") + "{\"id\":\"lore" + i + "\",\"name\":\"lore " + i + "\",\"domain\":\"knowledge\",\"tier\":1" + (i > 0 ? ",\"prereqs\":[\"lore" + (i - 1) + "\"]" : "") + ",\"invention\":1.01}");
            var pack = PartialPack("\"techniques\":[" + sb + "]");
            DataPack.Apply(pack);
            Check(Techs.Count == 74, "74 techniques");
            Action<SimParams> fast = q => { q.TechBase = 0.02; };
            var w = PackWorld(pack, 3, 10, fast);
            for (int st = 0; st < 40 * 4; st++) Simulator.Step(w);
            var w2 = PackWorld(pack, 3, 10, fast);
            for (int st = 0; st < 40 * 4; st++) Simulator.Step(w2);
            Check(w.StateHash() == w2.StateHash(), "deterministic with 74 techniques");
            var s = w.Settlements.First(x => x.Alive && x.Techs != null);
            ulong h = w.StateHash();
            s.Techs[70] = !s.Techs[70];
            Check(w.StateHash() != h, "a technique past the 64th changes the hash");
            s.Techs[6] = !s.Techs[6];
            ulong h2 = w.StateHash();
            s.Techs[70] = !s.Techs[70];
            Check(w.StateHash() != h2 && w.StateHash() != h, "and so does one in the first word, apart from it");
            s.Techs[6] = !s.Techs[6];
            Check(w.StateHash() == h, "flipped back, the same hash");
            int deep = w.Settlements.Where(x => x.Techs != null).Max(x => Enumerable.Range(14, 60).Count(t => x.Techs[t]));
            Check(deep > 0, "added techniques are learned (" + deep + " at most in one settlement)");

            // data/example-additions.json.
            var root = RepoRoot();
            Check(root != null, "found the repo root");
            if (root == null) return;
            var ex = JsonValue.Parse(File.ReadAllText(Path.Combine(root, "data", "example-additions.json")));
            Check(DataPack.IsPartial(ex) && ex.Get("comment")?.AsString()?.Length > 40, "the additions example is partial and explains itself");
            var defs = DataPack.Apply(ex);
            Check(Techs.Count > 14 && Commodities.Count > 5 && defs.Traits.Length > 8, "it adds at least one technique, trait and commodity (" + (Techs.Count - 14) + ", " + (defs.Traits.Length - 8) + ", " + (Commodities.Count - 5) + ")");
            Check(Commodities.All.Skip(5).Any(c => c.Kind == CommodityKind.Luxury) && Commodities.All.Skip(5).Any(c => c.Kind == CommodityKind.Staple), "a luxury and a staple");
            var we = PackWorld(ex, 2, 10);
            for (int st = 0; st < 20 * 4; st++) Simulator.Step(we);
            Check(we.Population > 0, "a world runs with it");
        }
        finally { DataPack.Reset(); }
    }
}
