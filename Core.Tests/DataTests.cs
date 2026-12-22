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
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("id", JsonValue.Of("steam")); Fails(p, "unknown id 'steam'", "unknown technique");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("yeild", JsonValue.Of(1.2)); Fails(p, "unknown field 'yeild'", "unknown field");
            p = BuiltinPack(); Entry(p, "traits", "kind").Get("affinity").Set("charm", JsonValue.Of(0.5)); Fails(p, "unknown axis 'charm'", "unknown axis in a vector");
            p = BuiltinPack(); Entry(p, "events", "famine").Get("traitFactor").Set("greedy", JsonValue.Of(2.0)); Fails(p, "unknown trait 'greedy'", "unknown trait in a vector");
            p = BuiltinPack(); Entry(p, "actions", "preach").Get("ambitionFit").Set("love", JsonValue.Of(1.0)); Fails(p, "unknown ambition 'love'", "unknown ambition");
            p = BuiltinPack(); Entry(p, "techniques", "plough").Set("domain", JsonValue.Of("magic")); Fails(p, "expected one of farming", "unknown enum value");
            p = BuiltinPack(); Entry(p, "levers", "drought").Set("id", JsonValue.Of("earthquake")); Fails(p, "unknown id 'earthquake'", "unknown lever");
            p = BuiltinPack(); Entry(p, "scenarios", "flame").Set("id", JsonValue.Of("conquer")); Fails(p, "unknown id 'conquer'", "unknown scenario");
            p = BuiltinPack(); p.Set("params", JsonValue.Parse("{\"NoSuchParam\":1}")); Fails(p, "params: unknown field SimParams.NoSuchParam", "unknown param");
            // Wrong counts (fixed in this version), duplicates.
            p = BuiltinPack(); p.Get("techniques").Add(JsonValue.Parse("{\"id\":\"steam\"}")); Fails(p, "15 entries, but this version has exactly 14", "a technique too many");
            p = BuiltinPack(); p.Get("commodities").Items.RemoveAt(4); Fails(p, "4 entries, but this version has exactly 5", "a commodity too few");
            p = BuiltinPack(); p.Get("actions").Items.RemoveAt(0); Fails(p, "19 entries, but this version has exactly 20", "an action too few");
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
}
