using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using CivSim.Core.Characters;
using CivSim.Core.Definitions;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Stats;

namespace CivSim.Core.Data
{
    /// <summary>A data pack that does not validate: every problem found, one per line in Errors (and in Message).</summary>
    public sealed class DataPackException : FormatException
    {
        public readonly IReadOnlyList<string> Errors;

        public DataPackException(List<string> errors) : base(Summary(errors)) { Errors = errors; }

        private static string Summary(List<string> errors)
        {
            return "data pack: " + errors.Count + (errors.Count == 1 ? " error" : " errors") + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", errors);
        }
    }

    /// <summary>
    /// Definitions as data (M14, DESIGN 6.25): a data pack is one JSON document holding what is authored in code (the
    /// WorldDefs: axes, skills, traits with their starting frequencies and effects, the correlation matrix, formative
    /// events and the people knobs; techniques, commodities, the character actions, the levers' names, costs and
    /// subtleties, and the scenarios' names and descriptions), so worlds can be made from edited data and mods. The
    /// rules (what a technique's yield does, how a scenario is won, what a lever does) stay in code.
    ///
    /// Shape (top level, in this order): format "civsim-data", version, comment, then the sections axes, skills, traits,
    /// correlation, events, people, techniques, commodities, actions, levers, scenarios, and optionally params (SimParams
    /// overrides, read with ObjectJson). Every section but correlation and people is an array of entries keyed by "id";
    /// the built-in ids are the code's names in snake_case ("crop_rotation", "plot_coup", "harsh_winter"). A per-dimension
    /// vector (a trait's affinity, an event's trait factors, an action's weights...) is an object keyed by the
    /// dimension's ids listing only the entries that differ from the default (0; 1 for trait factors). The correlation
    /// is the full matrix, its rows and columns in the axes' order. A "comment" field is allowed in any object and
    /// ignored.
    ///
    /// Adding entries (M16, DESIGN 6.27): techniques, traits and commodities may be added. An entry whose id is not a
    /// built-in one is new; it follows the built-in entries in the pack's order, its id must be snake_case and unique,
    /// and it needs only some fields (a technique: name, domain, tier; a trait: name, frequency; a commodity: name, kind,
    /// depositChance, need, decay, value), the rest taking their neutral values (no prerequisites, need or resource,
    /// multipliers 1, defense 0; no exclusion group, zero affinity and modifier, event factors 1, action bonuses 0). New
    /// entries use the existing fields only, so they add no rules: a technique works through its multipliers, defense,
    /// need, resource and prerequisites (each an earlier entry, built-in or added); a trait through its frequency,
    /// exclusion group, affinity and modifier (and any event factor or action bonus a pack gives it); a commodity is a
    /// "staple" (always wanted, like salt, with shortages) or a "luxury" (wanted with wealth, like fine goods). Tin,
    /// copper and iron keep their rules, and so do salt's preserving food and fine goods' splendour at court. At most
    /// MaxTechniques techniques, MaxTraits traits and MaxCommodities commodities in all. Axes, skills, formative events,
    /// actions, levers and scenarios carry rules in code and are fixed: an unknown id there is an error that says so.
    ///
    /// Nothing can be removed: the code, the chronicle and saves refer to entries by index, so a full pack still lists
    /// every built-in entry. A technique can be disabled instead ("disabled": true: never invented nor taught, and so
    /// neither is anything that needs it; written only when true). A trait or a commodity has no switch: a starting
    /// frequency of 0 makes a trait rare (characters still draw it at the trait floor) and a deposit chance of 0 leaves
    /// a commodity off the map (the reveal-a-vein lever can still put one there).
    ///
    /// Full and partial packs: a full pack has every section, entry and field (an omitted vector entry is its default).
    /// A partial pack (Apply(pack, partial: true), or "base": "builtin" in the pack) names only what it changes: any
    /// section, entry or field it leaves out keeps the built-in value, and a vector lists only the entries it changes (a
    /// 0 to clear one). A correlation given in a partial pack is still the whole matrix. A partial pack always applies to
    /// the built-in definitions, not to whatever pack is installed: packs do not stack.
    ///
    /// A pack is process-wide. Apply installs the tables (Techs.All, Commodities.All, Actions.All, PlayerSystem.Defs,
    /// Scenarios.All) by replacing their rows in place, so every world in the process (made before or after) uses them
    /// until the next Apply or Reset; the WorldDefs it returns are for World.Create. The technique and commodity tables
    /// are replaced whole (they may grow), and arrays are sized from them when a world or settlement is made, so a pack
    /// that adds entries is installed before the worlds that use it are made and stays installed while they run. The starting trait frequencies and the
    /// "params" overrides are SimParams, not definitions: Params(pack, p) puts them into a world's parameters. A world
    /// made from a pack is World.Create(DataPack.Apply(pack), DataPack.Params(pack, p), seed); a save of it keeps the pack
    /// (SaveGame.Of(w, pack)) and its parameters, and replays to the same hash. With the built-in pack (Write of the
    /// built-in definitions) every world is exactly as before, bit for bit. A pack that does not validate changes nothing.
    /// </summary>
    public static class DataPack
    {
        public const string Format = "civsim-data";
        public const int Version = 1;
        /// <summary>The only base a partial pack can have in this version.</summary>
        public const string BuiltinBase = "builtin";

        public static readonly string[] Sections = { "axes", "skills", "traits", "correlation", "events", "people", "techniques", "commodities", "actions", "levers", "scenarios" };

        private const string BuiltinComment = "The CivSim definitions as data (DataPack.Write). Names, numbers and texts may change; techniques, traits and commodities may be added "
            + "(an entry with a new id), and a technique disabled; nothing can be removed. Vectors list only the entries that differ from the default (0, or 1 for trait factors). "
            + "Correlation rows and columns follow the axes' order."; // M16 data

        /// <summary>The most techniques a pack can hold, built-in ones included (M16).</summary>
        public const int MaxTechniques = 256;
        /// <summary>The most traits a pack can hold (M16): every cohort keeps a count per trait.</summary>
        public const int MaxTraits = 64;
        /// <summary>The most commodities a pack can hold (M16): a polity's monopolies are bits of a 32-bit integer.</summary>
        public const int MaxCommodities = 31;

        // The table rows as the code made them. Installing replaces rows and never changes these objects, so Reset puts
        // them back and a partial pack starts from copies of them.
        private static readonly TechDef[] BuiltTechs;
        private static readonly CommodityDef[] BuiltCommodities;
        private static readonly ActionDef[] BuiltActions;
        private static readonly LeverDef[] BuiltLevers;
        private static readonly ScenarioDef[] BuiltScenarios;

        private static readonly string[] BuiltTechIds, BuiltCommodityIds, ActionIds, LeverIds, ScenarioIds, AmbitionIds, NeedIds;
        // M16 data: the ids of the technique and commodity rows installed now (added entries have no constant to name them).
        private static string[] _techIds, _commodityIds;

        static DataPack()
        {
            BuiltTechs = (TechDef[])Techs.All.Clone();
            BuiltCommodities = (CommodityDef[])Commodities.All.Clone();
            BuiltActions = (ActionDef[])Actions.All.Clone();
            BuiltLevers = (LeverDef[])PlayerSystem.Defs.Clone();
            BuiltScenarios = (ScenarioDef[])Scenarios.All.Clone();
            BuiltTechIds = ConstIds(typeof(Techs), Techs.All.Length);
            BuiltCommodityIds = EnumIds(typeof(Commodity), Commodities.All.Length);
            _techIds = BuiltTechIds; _commodityIds = BuiltCommodityIds;
            ActionIds = EnumIds(typeof(ActionKind), Actions.All.Length);
            LeverIds = EnumIds(typeof(LeverKind), PlayerSystem.Defs.Length);
            AmbitionIds = EnumIds(typeof(AmbitionKind), 7);
            NeedIds = EnumIds(typeof(Need), 4);
            ScenarioIds = new string[BuiltScenarios.Length];
            for (int i = 0; i < ScenarioIds.Length; i++) ScenarioIds[i] = BuiltScenarios[i].Id;
        }

        /// <summary>The pack last installed by Apply, or null while the built-in definitions are in use.</summary>
        public static JsonValue Current { get; private set; }

        // ---------- the public API ----------

        /// <summary>The definitions as a pack: the WorldDefs given and the tables as installed now (the built-in ones
        /// unless a pack is applied). The trait frequencies are p's (default: a new SimParams's); with p given, its other
        /// fields that differ from a new SimParams go into "params".</summary>
        public static JsonValue Write(WorldDefs defs, SimParams p = null)
        {
            var c = new Content
            {
                Axes = defs.Axes, Skills = defs.Skills, Traits = defs.Traits, Correlation = defs.Correlation, Events = defs.Events,
                People = People.Of(defs),
                Techs = Techs.All, Commodities = Commodities.All, Actions = Actions.All, Levers = PlayerSystem.Defs, Scenarios = Scenarios.All,
                TechIds = _techIds, CommodityIds = _commodityIds,
            };
            var freq = (p ?? new SimParams()).InitialTraitFreq;
            c.Freq = new double[defs.Traits.Length];
            for (int t = 0; t < c.Freq.Length; t++) c.Freq[t] = t < freq.Length ? freq[t] : 0;
            if (p != null)
            {
                var diff = ObjectJson.Write(p, new SimParams());
                diff.Fields.RemoveAll(f => f.Key == nameof(SimParams.InitialTraitFreq));
                if (diff.Fields.Count > 0) c.Params = diff;
            }
            return ToJson(c);
        }

        /// <summary>Validates the pack (all errors at once, as a DataPackException), builds its WorldDefs and installs its
        /// tables. Partial: the pack names only what it changes (also when it says "base": "builtin"). Null: Reset, and
        /// the built-in definitions.</summary>
        public static WorldDefs Apply(JsonValue pack, bool partial = false)
        {
            if (pack == null) { Reset(); return DefaultDefs.Create(); }
            var c = Build(pack, partial);
            Install(c.Techs, c.TechIds, c.Commodities, c.CommodityIds, c.Actions, c.Levers, c.Scenarios);
            Current = pack;
            return c.Defs();
        }

        /// <summary>Validates the pack and builds its WorldDefs without installing anything (a pack that throws here
        /// would throw in Apply).</summary>
        public static WorldDefs Check(JsonValue pack, bool partial = false) { return Build(pack, partial).Defs(); }

        /// <summary>Whether the pack is partial: asked for, or it says "base": "builtin".</summary>
        public static bool IsPartial(JsonValue pack, bool partial = false)
        {
            return partial || (pack != null && pack.Kind == JsonKind.Object && pack.Get("base")?.Kind == JsonKind.String && pack.Get("base").Text == BuiltinBase);
        }

        /// <summary>The pack as a full pack (a partial one filled in from the built-ins), with its params; nothing is
        /// installed.</summary>
        public static JsonValue Resolve(JsonValue pack, bool partial = false) { return ToJson(Build(pack, partial)); }

        /// <summary>Puts the pack's parameters into p and returns it: the starting trait frequencies (every trait's in a
        /// full pack, those it names in a partial one), then the "params" overrides (ObjectJson; they win over the
        /// frequencies). Validates the pack. Setting values twice gives the same, so a world's parameters can go through
        /// it again harmlessly.</summary>
        public static SimParams Params(JsonValue pack, SimParams p, bool partial = false)
        {
            if (pack == null) return p;
            var c = Build(pack, partial);
            var freq = (double[])p.InitialTraitFreq.Clone();
            if (freq.Length < c.Freq.Length) Array.Resize(ref freq, c.Freq.Length);
            for (int t = 0; t < c.Freq.Length; t++) if (c.FreqSet[t]) freq[t] = c.Freq[t];
            p.InitialTraitFreq = freq;
            if (c.Params != null) ObjectJson.Read(c.Params, p);
            return p;
        }

        /// <summary>Restores the built-in tables (the very rows the code made).</summary>
        public static void Reset()
        {
            Install(BuiltTechs, BuiltTechIds, BuiltCommodities, BuiltCommodityIds, BuiltActions, BuiltLevers, BuiltScenarios);
            Current = null;
        }

        /// <summary>The built-in definitions as a pack, whatever is installed now (Write gives the installed tables).</summary>
        public static JsonValue Builtin() { return ToJson(BuiltinContent()); }

        private static void Install(TechDef[] techs, string[] techIds, CommodityDef[] commodities, string[] commodityIds, ActionDef[] actions, LeverDef[] levers, ScenarioDef[] scenarios)
        {
            // M16 data: techniques and commodities may be added, so their tables are replaced whole (new arrays of the
            // given rows); the fixed tables' rows are replaced in place.
            Techs.All = (TechDef[])techs.Clone(); _techIds = techIds;
            Commodities.All = (CommodityDef[])commodities.Clone(); _commodityIds = commodityIds;
            for (int i = 0; i < Actions.All.Length; i++) Actions.All[i] = actions[i];
            for (int i = 0; i < PlayerSystem.Defs.Length; i++) PlayerSystem.Defs[i] = levers[i];
            for (int i = 0; i < Scenarios.All.Length; i++) Scenarios.All[i] = scenarios[i];
        }

        // ---------- content ----------

        private sealed class People
        {
            public int MaxTraits, FormativeMinAge, FormativeMaxAge, MaxBiographyEvents;
            public double TraitFloor, SkillMax, MaxExposure;

            public static People Of(WorldDefs d)
            {
                return new People { MaxTraits = d.MaxTraits, TraitFloor = d.TraitFloor, SkillMax = d.SkillMax, FormativeMinAge = d.FormativeMinAge,
                    FormativeMaxAge = d.FormativeMaxAge, MaxBiographyEvents = d.MaxBiographyEvents, MaxExposure = d.MaxExposure };
            }
        }

        /// <summary>Everything a pack holds. From Write: the live objects; from Build: fresh copies.</summary>
        private sealed class Content
        {
            public AxisDef[] Axes;
            public SkillDef[] Skills;
            public TraitDef[] Traits;
            public double[] Freq;
            public bool[] FreqSet;
            public double[,] Correlation;
            public FormativeEventDef[] Events;
            public People People;
            public TechDef[] Techs;
            public CommodityDef[] Commodities;
            /// <summary>The techniques' and commodities' ids (M16 data: added ones have no constant to name them).</summary>
            public string[] TechIds, CommodityIds;
            public ActionDef[] Actions;
            public LeverDef[] Levers;
            public ScenarioDef[] Scenarios;
            public JsonValue Params;

            public WorldDefs Defs()
            {
                // Fresh trait and event objects: WorldDefs fills in missing vectors, and two worlds should not share them.
                var traits = new TraitDef[Traits.Length];
                for (int t = 0; t < traits.Length; t++) traits[t] = Copy(Traits[t]);
                var events = new FormativeEventDef[Events.Length];
                for (int e = 0; e < events.Length; e++) events[e] = Copy(Events[e]);
                var axes = new AxisDef[Axes.Length];
                for (int i = 0; i < axes.Length; i++) axes[i] = new AxisDef(Axes[i].Id, Axes[i].Name);
                var skills = new SkillDef[Skills.Length];
                for (int i = 0; i < skills.Length; i++) skills[i] = new SkillDef(Skills[i].Id, Skills[i].Name);
                var d = new WorldDefs(axes, traits, skills, (double[,])Correlation.Clone(), events)
                {
                    MaxTraits = People.MaxTraits, TraitFloor = People.TraitFloor, SkillMax = People.SkillMax, FormativeMinAge = People.FormativeMinAge,
                    FormativeMaxAge = People.FormativeMaxAge, MaxBiographyEvents = People.MaxBiographyEvents, MaxExposure = People.MaxExposure,
                };
                return d;
            }
        }

        private static Content BuiltinContent()
        {
            var defs = DefaultDefs.Create();
            var c = new Content
            {
                Axes = defs.Axes, Skills = defs.Skills, Traits = defs.Traits, Correlation = defs.Correlation, Events = defs.Events, People = People.Of(defs),
                Freq = (double[])new SimParams().InitialTraitFreq.Clone(), FreqSet = new bool[defs.Traits.Length],
                Techs = new TechDef[BuiltTechs.Length], Commodities = new CommodityDef[BuiltCommodities.Length], Actions = new ActionDef[BuiltActions.Length],
                Levers = new LeverDef[BuiltLevers.Length], Scenarios = new ScenarioDef[BuiltScenarios.Length],
                TechIds = BuiltTechIds, CommodityIds = BuiltCommodityIds,
            };
            if (c.Freq.Length != defs.Traits.Length) Array.Resize(ref c.Freq, defs.Traits.Length);
            for (int i = 0; i < c.Techs.Length; i++) c.Techs[i] = Copy(BuiltTechs[i]);
            for (int i = 0; i < c.Commodities.Length; i++) c.Commodities[i] = Copy(BuiltCommodities[i]);
            for (int i = 0; i < c.Actions.Length; i++) c.Actions[i] = Copy(BuiltActions[i]);
            for (int i = 0; i < c.Levers.Length; i++) c.Levers[i] = Copy(BuiltLevers[i]);
            for (int i = 0; i < c.Scenarios.Length; i++) c.Scenarios[i] = Copy(BuiltScenarios[i]);
            return c;
        }

        private static TraitDef Copy(TraitDef t)
        {
            return new TraitDef { Id = t.Id, Name = t.Name, ExclusionGroup = t.ExclusionGroup, AxisAffinity = (double[])t.AxisAffinity?.Clone(), AxisModifier = (double[])t.AxisModifier?.Clone() };
        }

        private static FormativeEventDef Copy(FormativeEventDef e)
        {
            return new FormativeEventDef { Id = e.Id, Name = e.Name, Phrase = e.Phrase, Exposure = e.Exposure, AxisNudge = (double[])e.AxisNudge?.Clone(),
                TraitFactor = (double[])e.TraitFactor?.Clone(), SkillNudge = (double[])e.SkillNudge?.Clone() };
        }

        private static TechDef Copy(TechDef d)
        {
            return new TechDef { Id = d.Id, Name = d.Name, Domain = d.Domain, Tier = d.Tier, Prereqs = (int[])d.Prereqs.Clone(), Need = d.Need, Resource = d.Resource,
                Yield = d.Yield, Craft = d.Craft, Spoilage = d.Spoilage, Plague = d.Plague, Invention = d.Invention, Degrade = d.Degrade, Defense = d.Defense, Disabled = d.Disabled };
        }

        private static CommodityDef Copy(CommodityDef d)
        {
            return new CommodityDef { Id = d.Id, Name = d.Name, DepositChance = d.DepositChance, Need = d.Need, Decay = d.Decay, Value = d.Value, Kind = d.Kind };
        }

        private static ActionDef Copy(ActionDef d)
        {
            return new ActionDef { Kind = d.Kind, Category = d.Category, Verb = d.Verb, AxisWeights = (double[])d.AxisWeights.Clone(), TraitBonus = (double[])d.TraitBonus.Clone(),
                AmbitionFit = (double[])d.AmbitionFit.Clone(), NeedFit = (double[])d.NeedFit.Clone(), Risk = d.Risk, MoodBias = d.MoodBias };
        }

        private static LeverDef Copy(LeverDef d)
        {
            return new LeverDef { Kind = d.Kind, Category = d.Category, Name = d.Name, Description = d.Description, Target = d.Target, BaseCost = d.BaseCost,
                Subtlety = d.Subtlety, MaxYears = d.MaxYears, MaxRadius = d.MaxRadius };
        }

        private static ScenarioDef Copy(ScenarioDef d)
        {
            return new ScenarioDef { Id = d.Id, Name = d.Name, Description = d.Description, TargetRule = d.TargetRule, WinRule = d.WinRule, Target = d.Target };
        }

        // ---------- field specs (one list per kind of entry: how to write each field and how to read it) ----------

        private delegate void Setter<T>(T target, JsonValue v, Reader r, string field);

        /// <summary>A kind of entry's fields. An optional field (M16) is written only when Get gives a value (not null)
        /// and is never missing.</summary>
        private sealed class Spec<T>
        {
            public readonly List<(string Name, Func<T, JsonValue> Get, Setter<T> Set, bool Optional)> Fields = new List<(string, Func<T, JsonValue>, Setter<T>, bool)>();
            public Spec<T> F(string name, Func<T, JsonValue> get, Setter<T> set, bool optional = false) { Fields.Add((name, get, set, optional)); return this; }
        }

        /// <summary>How a section takes new entries (M16 data): a noun for messages, the most entries in all and why,
        /// a new row with neutral values for an id at an index, how the longer table goes into the content, and the
        /// fields a new entry must give.</summary>
        private sealed class Adder<T>
        {
            public string Noun, MaxWhy;
            public int Max;
            public Func<string, int, T> Make;
            public Action<T[], string[]> Grow;
            public string[] Required;
        }

        private static Spec<AxisDef> AxisSpec(Content c)
        {
            return new Spec<AxisDef>().F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; });
        }

        private static Spec<SkillDef> SkillSpec(Content c)
        {
            return new Spec<SkillDef>().F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; });
        }

        private static Spec<TraitDef> TraitSpec(Content c)
        {
            var axes = Ids(c.Axes);
            return new Spec<TraitDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("frequency", x => N(c.Freq[Array.IndexOf(c.Traits, x)]), (x, v, r, f) =>
                {
                    int t = Array.IndexOf(c.Traits, x);
                    if (r.Number(v, f, 0, 1, out var d)) { c.Freq[t] = d; c.FreqSet[t] = true; }
                })
                .F("exclusionGroup", x => I(x.ExclusionGroup), (x, v, r, f) => { if (r.Integer(v, f, -1, 1000, out var i)) x.ExclusionGroup = i; })
                .F("affinity", x => Vec(x.AxisAffinity, axes, 0), (x, v, r, f) => x.AxisAffinity = r.Vector(v, f, x.AxisAffinity, axes, "axis", 0, -10, 10))
                .F("modifier", x => Vec(x.AxisModifier, axes, 0), (x, v, r, f) => x.AxisModifier = r.Vector(v, f, x.AxisModifier, axes, "axis", 0, -10, 10));
        }

        private static Spec<FormativeEventDef> EventSpec(Content c)
        {
            var axes = Ids(c.Axes); var traits = Ids(c.Traits); var skills = Ids(c.Skills);
            return new Spec<FormativeEventDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("phrase", x => S(x.Phrase), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Phrase = s; })
                .F("exposure", x => N(x.Exposure), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Exposure = d; })
                .F("axisNudge", x => Vec(x.AxisNudge, axes, 0), (x, v, r, f) => x.AxisNudge = r.Vector(v, f, x.AxisNudge, axes, "axis", 0, -10, 10))
                .F("traitFactor", x => Vec(x.TraitFactor, traits, 1), (x, v, r, f) => x.TraitFactor = r.Vector(v, f, x.TraitFactor, traits, "trait", 1, 0, 100, loOpen: true))
                .F("skillNudge", x => Vec(x.SkillNudge, skills, 0), (x, v, r, f) => x.SkillNudge = r.Vector(v, f, x.SkillNudge, skills, "skill", 0, -10, 10));
        }

        private static Spec<People> PeopleSpec(Content c)
        {
            return new Spec<People>()
                .F("maxTraits", x => I(x.MaxTraits), (x, v, r, f) => { if (r.Integer(v, f, 0, c.Traits.Length, out var i)) x.MaxTraits = i; })
                .F("traitFloor", x => N(x.TraitFloor), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.TraitFloor = d; })
                .F("skillMax", x => N(x.SkillMax), (x, v, r, f) => { if (r.Number(v, f, 0, 1000, out var d, loOpen: true)) x.SkillMax = d; })
                .F("formativeMinAge", x => I(x.FormativeMinAge), (x, v, r, f) => { if (r.Integer(v, f, 0, 200, out var i)) x.FormativeMinAge = i; })
                .F("formativeMaxAge", x => I(x.FormativeMaxAge), (x, v, r, f) => { if (r.Integer(v, f, 0, 200, out var i)) x.FormativeMaxAge = i; })
                .F("maxBiographyEvents", x => I(x.MaxBiographyEvents), (x, v, r, f) => { if (r.Integer(v, f, 0, 1000, out var i)) x.MaxBiographyEvents = i; })
                .F("maxExposure", x => N(x.MaxExposure), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d, loOpen: true)) x.MaxExposure = d; });
        }

        private static Spec<TechDef> TechSpec(Content c)
        {
            return new Spec<TechDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("domain", x => E(x.Domain), (x, v, r, f) => { if (r.Enum<TechDomain>(v, f, out var e)) x.Domain = e; })
                .F("tier", x => I(x.Tier), (x, v, r, f) => { if (r.Integer(v, f, 1, 3, out var i)) x.Tier = i; })
                .F("prereqs", x => Refs(x.Prereqs, c.TechIds), (x, v, r, f) => { var a = r.Prereqs(v, f, x.Id, c.TechIds); if (a != null) x.Prereqs = a; }) // M16 data: added ids too
                .F("need", x => E(x.Need), (x, v, r, f) => { if (r.Enum<TechNeed>(v, f, out var e)) x.Need = e; })
                .F("resource", x => E(x.Resource), (x, v, r, f) => { if (r.Enum<TechResource>(v, f, out var e)) x.Resource = e; })
                .F("yield", x => N(x.Yield), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Yield = d; })
                .F("craft", x => N(x.Craft), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Craft = d; })
                .F("spoilage", x => N(x.Spoilage), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Spoilage = d; })
                .F("plague", x => N(x.Plague), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Plague = d; })
                .F("invention", x => N(x.Invention), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Invention = d; })
                .F("degrade", x => N(x.Degrade), (x, v, r, f) => { if (r.Number(v, f, 0, 10, out var d)) x.Degrade = d; })
                .F("defense", x => N(x.Defense), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Defense = d; })
                .F("disabled", x => x.Disabled ? JsonValue.Of(true) : null, (x, v, r, f) => { if (r.Bool(v, f, out var b)) x.Disabled = b; }, optional: true); // M16 data
        }

        private static Spec<CommodityDef> CommoditySpec(Content c)
        {
            return new Spec<CommodityDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("depositChance", x => N(x.DepositChance), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.DepositChance = d; })
                .F("need", x => N(x.Need), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Need = d; })
                .F("decay", x => N(x.Decay), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Decay = d; })
                .F("value", x => N(x.Value), (x, v, r, f) => { if (r.Number(v, f, 0, 1e6, out var d, loOpen: true)) x.Value = d; })
                // M16 data: an added commodity's kind (written for added ones only; the built-ins' kinds are their rules).
                .F("kind", x => Array.IndexOf(c.Commodities, x) >= Commodities.BuiltinCount ? E(x.Kind) : null, (x, v, r, f) =>
                {
                    if (Array.IndexOf(c.Commodities, x) < Commodities.BuiltinCount) { r.Fail(f, "a built-in commodity's kind is fixed (salt is a staple; copper, tin and iron are metals; fine goods a luxury)"); return; }
                    if (v != null && v.Kind == JsonKind.String && (v.Text == "staple" || v.Text == "luxury")) x.Kind = v.Text == "staple" ? CommodityKind.Staple : CommodityKind.Luxury;
                    else r.Fail(f, "expected staple (always wanted, like salt) or luxury (wanted with wealth, like fine goods)" + (v != null && v.Kind == JsonKind.String ? ", not '" + v.Text + "'" : "") + (v != null && v.Text == "metal" ? ": metals' rules are in code" : ""));
                }, optional: true);
        }

        private static Spec<ActionDef> ActionSpec(Content c)
        {
            var axes = Ids(c.Axes); var traits = Ids(c.Traits);
            return new Spec<ActionDef>()
                .F("category", x => E(x.Category), (x, v, r, f) => { if (r.Enum<ActionCategory>(v, f, out var e)) x.Category = e; })
                .F("verb", x => S(x.Verb), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Verb = s; })
                .F("risk", x => N(x.Risk), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Risk = d; })
                .F("moodBias", x => N(x.MoodBias), (x, v, r, f) => { if (r.Number(v, f, -10, 10, out var d)) x.MoodBias = d; })
                .F("axisWeights", x => Vec(x.AxisWeights, axes, 0), (x, v, r, f) => x.AxisWeights = r.Vector(v, f, x.AxisWeights, axes, "axis", 0, -10, 10))
                .F("traitBonus", x => Vec(x.TraitBonus, traits, 0), (x, v, r, f) => x.TraitBonus = r.Vector(v, f, x.TraitBonus, traits, "trait", 0, -10, 10))
                .F("ambitionFit", x => Vec(x.AmbitionFit, AmbitionIds, 0), (x, v, r, f) => x.AmbitionFit = r.Vector(v, f, x.AmbitionFit, AmbitionIds, "ambition", 0, -10, 10))
                .F("needFit", x => Vec(x.NeedFit, NeedIds, 0), (x, v, r, f) => x.NeedFit = r.Vector(v, f, x.NeedFit, NeedIds, "need", 0, -10, 10));
        }

        private static Spec<LeverDef> LeverSpec(Content c)
        {
            return new Spec<LeverDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("description", x => S(x.Description), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Description = s; })
                .F("cost", x => N(x.BaseCost), (x, v, r, f) => { if (r.Number(v, f, 0, 1e6, out var d, loOpen: true)) x.BaseCost = d; })
                .F("subtlety", x => N(x.Subtlety), (x, v, r, f) => { if (r.Number(v, f, 0, 1, out var d)) x.Subtlety = d; });
        }

        private static Spec<ScenarioDef> ScenarioSpec(Content c)
        {
            return new Spec<ScenarioDef>()
                .F("name", x => S(x.Name), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Name = s; })
                .F("description", x => S(x.Description), (x, v, r, f) => { if (r.Text(v, f, out var s)) x.Description = s; });
        }

        // ---------- writing ----------

        private static JsonValue ToJson(Content c)
        {
            var o = JsonValue.Object();
            o.Set("format", JsonValue.Of(Format));
            o.Set("version", JsonValue.Of((long)Version));
            o.Set("comment", JsonValue.Of(BuiltinComment));
            o.Set("axes", Rows(c.Axes, Ids(c.Axes), AxisSpec(c)));
            o.Set("skills", Rows(c.Skills, Ids(c.Skills), SkillSpec(c)));
            o.Set("traits", Rows(c.Traits, Ids(c.Traits), TraitSpec(c)));
            var corr = JsonValue.Array();
            int n = c.Correlation.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                var row = JsonValue.Array();
                for (int j = 0; j < n; j++) row.Add(N(c.Correlation[i, j]));
                corr.Add(row);
            }
            o.Set("correlation", corr);
            o.Set("events", Rows(c.Events, Ids(c.Events), EventSpec(c)));
            o.Set("people", Row(c.People, null, PeopleSpec(c)));
            o.Set("techniques", Rows(c.Techs, c.TechIds, TechSpec(c)));
            o.Set("commodities", Rows(c.Commodities, c.CommodityIds, CommoditySpec(c)));
            o.Set("actions", Rows(c.Actions, ActionIds, ActionSpec(c)));
            o.Set("levers", Rows(c.Levers, LeverIds, LeverSpec(c)));
            o.Set("scenarios", Rows(c.Scenarios, ScenarioIds, ScenarioSpec(c)));
            if (c.Params != null && c.Params.Fields.Count > 0) o.Set("params", c.Params);
            return o;
        }

        private static JsonValue Rows<T>(T[] rows, string[] ids, Spec<T> spec)
        {
            var a = JsonValue.Array();
            for (int i = 0; i < rows.Length; i++) a.Add(Row(rows[i], ids[i], spec));
            return a;
        }

        private static JsonValue Row<T>(T row, string id, Spec<T> spec)
        {
            var o = JsonValue.Object();
            if (id != null) o.Set("id", JsonValue.Of(id));
            foreach (var f in spec.Fields)
            {
                var v = f.Get(row);
                if (v != null || !f.Optional) o.Set(f.Name, v); // M16 data: an optional field only when it has a value
            }
            return o;
        }

        private static JsonValue S(string s) { return JsonValue.Of(s ?? ""); }
        private static JsonValue N(double d) { return JsonValue.Of(d); }
        private static JsonValue I(int i) { return JsonValue.Of((long)i); }
        private static JsonValue E<T>(T e) where T : Enum { return JsonValue.Of(Snake(e.ToString())); }

        private static JsonValue Refs(int[] idx, string[] ids)
        {
            var a = JsonValue.Array();
            foreach (var i in idx) a.Add(i >= 0 && i < ids.Length ? JsonValue.Of(ids[i]) : JsonValue.Of((long)i));
            return a;
        }

        /// <summary>A vector as an object of the entries whose bits differ from the default.</summary>
        private static JsonValue Vec(double[] v, string[] ids, double def)
        {
            var o = JsonValue.Object();
            if (v == null) return o;
            long defBits = BitConverter.DoubleToInt64Bits(def);
            for (int i = 0; i < v.Length && i < ids.Length; i++)
                if (BitConverter.DoubleToInt64Bits(v[i]) != defBits) o.Set(ids[i], JsonValue.Of(v[i]));
            return o;
        }

        // ---------- reading ----------

        private static Content Build(JsonValue pack, bool partialArg)
        {
            var r = new Reader();
            if (pack == null || pack.Kind != JsonKind.Object) { r.Errors.Add("a data pack is a JSON object"); throw new DataPackException(r.Errors); }
            var fmt = pack.Get("format");
            if (fmt == null || fmt.Kind != JsonKind.String || fmt.Text != Format) r.Errors.Add("format: must be \"" + Format + "\"");
            var ver = pack.Get("version");
            if (ver == null || ver.Kind != JsonKind.Number) r.Errors.Add("version: missing (this build reads version " + Version + ")");
            else if (!double.TryParse(ver.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var vd) || vd != Math.Floor(vd) || vd < 1) r.Errors.Add("version: must be a whole number from 1");
            else if (vd > Version) r.Errors.Add("version: " + ver.Text + " is newer than this build reads (" + Version + ")");
            var b = pack.Get("base");
            if (b != null && !(b.Kind == JsonKind.String && b.Text == BuiltinBase)) r.Errors.Add("base: the only base in this version is \"" + BuiltinBase + "\"");
            r.Partial = IsPartial(pack, partialArg);
            foreach (var kv in pack.Fields)
                if (kv.Key != "format" && kv.Key != "version" && kv.Key != "base" && kv.Key != "comment" && kv.Key != "params" && Array.IndexOf(Sections, kv.Key) < 0)
                    r.Errors.Add("unknown section '" + kv.Key + "' (sections: " + string.Join(", ", Sections) + ", params)");

            var c = BuiltinContent();
            // Ids are fixed: dimensions keep their built-in ids even if a pack renames their display names.
            r.Section(pack, "axes", c.Axes, Ids(c.Axes), AxisSpec(c), fixedWhy: "axes cannot be added in this version: the rules read each axis by its place");
            r.Section(pack, "skills", c.Skills, Ids(c.Skills), SkillSpec(c), fixedWhy: "skills cannot be added in this version: the rules read each skill by its place");
            for (int t = 0; t < c.Traits.Length; t++)
            {
                // The built-in hoarder has no modifier (null, filled with zeros by WorldDefs): make every vector whole first.
                if (c.Traits[t].AxisAffinity == null) c.Traits[t].AxisAffinity = new double[c.Axes.Length];
                if (c.Traits[t].AxisModifier == null) c.Traits[t].AxisModifier = new double[c.Axes.Length];
            }
            foreach (var e in c.Events)
            {
                if (e.AxisNudge == null) e.AxisNudge = new double[c.Axes.Length];
                if (e.SkillNudge == null) e.SkillNudge = new double[c.Skills.Length];
                if (e.TraitFactor == null) { e.TraitFactor = new double[c.Traits.Length]; for (int t = 0; t < c.Traits.Length; t++) e.TraitFactor[t] = 1; }
            }
            int nAxes = c.Axes.Length;
            r.Section(pack, "traits", c.Traits, Ids(c.Traits), TraitSpec(c), new Adder<TraitDef> // M16 data: traits may be added
            {
                Noun = "trait", Max = MaxTraits, MaxWhy = "every cohort keeps a count per trait",
                Make = (id, i) => new TraitDef { Id = id, Name = id, ExclusionGroup = -1, AxisAffinity = new double[nAxes], AxisModifier = new double[nAxes] },
                Grow = (rows, ids) => { c.Traits = rows; Array.Resize(ref c.Freq, rows.Length); Array.Resize(ref c.FreqSet, rows.Length); },
                Required = new[] { "name", "frequency" },
            });
            // M16 data: every trait vector covers the added traits too (an event's factor 1, an action's bonus 0).
            foreach (var e in c.Events) e.TraitFactor = Pad(e.TraitFactor, c.Traits.Length, 1);
            foreach (var a in c.Actions) a.TraitBonus = Pad(a.TraitBonus, c.Traits.Length, 0);
            r.Correlation(pack, c);
            r.Section(pack, "events", c.Events, Ids(c.Events), EventSpec(c), fixedWhy: "formative events cannot be added in this version: the code raises each where its hardship happens");
            r.Single(pack, "people", c.People, PeopleSpec(c));
            if (c.People.FormativeMinAge > c.People.FormativeMaxAge) r.Errors.Add("people.formativeMinAge: must not be above formativeMaxAge");
            r.Section(pack, "techniques", c.Techs, c.TechIds, TechSpec(c), new Adder<TechDef> // M16 data: techniques may be added
            {
                Noun = "technique", Max = MaxTechniques, MaxWhy = "more is surely a mistake",
                Make = (id, i) => new TechDef { Id = i, Name = id, Tier = 1 },
                Grow = (rows, ids) => { c.Techs = rows; c.TechIds = ids; },
                Required = new[] { "name", "domain", "tier" },
            });
            var names = new HashSet<string>();
            foreach (var d in c.Techs) if (!names.Add(d.Name)) r.Errors.Add("techniques: the name '" + d.Name + "' is used twice (the chronicle finds techniques by name)");
            r.Section(pack, "commodities", c.Commodities, c.CommodityIds, CommoditySpec(c), new Adder<CommodityDef> // M16 data: commodities may be added
            {
                Noun = "commodity", Max = MaxCommodities, MaxWhy = "a polity's monopolies are bits of a 32-bit integer",
                Make = (id, i) => new CommodityDef { Id = (Commodity)i, Name = id, Kind = CommodityKind.Staple },
                Grow = (rows, ids) => { c.Commodities = rows; c.CommodityIds = ids; },
                Required = new[] { "name", "kind", "depositChance", "need", "decay", "value" },
            });
            for (int k = Commodities.BuiltinCount; k < c.Commodities.Length; k++) // M16 data: an added commodity is told apart by its name
                for (int j = 0; j < k; j++)
                    if (c.Commodities[j].Name == c.Commodities[k].Name) { r.Errors.Add("commodities[" + c.CommodityIds[k] + "].name: '" + c.Commodities[k].Name + "' is already the name of '" + c.CommodityIds[j] + "'"); break; }
            r.Section(pack, "actions", c.Actions, ActionIds, ActionSpec(c), fixedWhy: "actions cannot be added in this version: each carries its rules in code");
            r.Section(pack, "levers", c.Levers, LeverIds, LeverSpec(c), fixedWhy: "levers cannot be added in this version: each carries its rules in code");
            r.Section(pack, "scenarios", c.Scenarios, ScenarioIds, ScenarioSpec(c), fixedWhy: "scenarios cannot be added in this version: each is won by a rule in code");
            if (!r.Partial) for (int t = 0; t < c.FreqSet.Length; t++) c.FreqSet[t] = true;

            var prm = pack.Get("params");
            if (prm != null && prm.Kind != JsonKind.Null)
            {
                if (prm.Kind != JsonKind.Object) r.Errors.Add("params: expected an object of SimParams fields");
                else
                {
                    try { ObjectJson.Read(prm, new SimParams()); c.Params = prm; }
                    catch (Exception e) { r.Errors.Add("params: " + e.Message); }
                }
            }

            if (r.Errors.Count == 0)
            {
                try { c.Defs(); }
                catch (ArgumentException e) { r.Errors.Add("definitions: " + e.Message); }
            }
            if (r.Errors.Count > 0) throw new DataPackException(r.Errors);
            return c;
        }

        private sealed class Reader
        {
            public readonly List<string> Errors = new List<string>();
            public bool Partial;
            private string _path = "";

            private void Error(string field, string msg) { Errors.Add(_path + (field != null ? (_path.Length > 0 ? "." : "") + field : "") + ": " + msg); }

            /// <summary>Reads a section of entries keyed by id into rows (the built-in table's copies). With an adder (M16
            /// data), an entry with a new id is a new row after the built-in ones, in the pack's order, and the longer
            /// table goes into the content; without one, a new id is an error that says why (fixedWhy). In a full pack
            /// every built-in id must be there: nothing can be removed.</summary>
            public void Section<T>(JsonValue pack, string key, T[] rows, string[] ids, Spec<T> spec, Adder<T> add = null, string fixedWhy = null)
            {
                _path = key;
                var v = pack.Get(key);
                if (v == null)
                {
                    if (!Partial) Errors.Add("missing section '" + key + "' (a full pack has every section; a partial pack says \"base\": \"" + BuiltinBase + "\")");
                    return;
                }
                if (v.Kind != JsonKind.Array) { Error(null, "expected an array of entries, each with an \"id\""); return; }
                int nBuilt = rows.Length;
                var seen = new bool[nBuilt];
                var index = new int[v.Items.Count];
                var added = new List<string>();
                for (int k = 0; k < v.Items.Count; k++)
                {
                    index[k] = -1;
                    _path = key;
                    var item = v.Items[k];
                    if (item.Kind != JsonKind.Object) { Error(null, "entry " + k + " is not an object"); continue; }
                    var idv = item.Get("id");
                    if (idv == null || idv.Kind != JsonKind.String) { Error(null, "entry " + k + " has no \"id\""); continue; }
                    int idx = Array.IndexOf(ids, idv.Text);
                    if (idx < 0)
                    {
                        if (add == null) { Error(null, "unknown id '" + idv.Text + "' (ids: " + string.Join(", ", ids) + "); " + fixedWhy); continue; }
                        if (!IsId(idv.Text)) { Error(null, "'" + idv.Text + "' is not a valid id for a new " + add.Noun + " (snake_case: lowercase letters and digits in words joined by single underscores, starting with a letter)"); continue; }
                        if (added.Contains(idv.Text)) { Error(null, "'" + idv.Text + "' is given twice"); continue; }
                        if (nBuilt + added.Count >= add.Max) { Error(null, "'" + idv.Text + "': at most " + add.Max + " " + key + " in all (" + add.MaxWhy + ")"); continue; }
                        idx = nBuilt + added.Count;
                        added.Add(idv.Text);
                    }
                    else
                    {
                        if (seen[idx]) { Error(null, "'" + idv.Text + "' is given twice"); continue; }
                        seen[idx] = true;
                    }
                    index[k] = idx;
                }
                if (added.Count > 0)
                {
                    var grown = new T[nBuilt + added.Count];
                    var grownIds = new string[grown.Length];
                    Array.Copy(rows, grown, nBuilt); Array.Copy(ids, grownIds, nBuilt);
                    for (int i = 0; i < added.Count; i++) { grown[nBuilt + i] = add.Make(added[i], nBuilt + i); grownIds[nBuilt + i] = added[i]; }
                    add.Grow(grown, grownIds);
                    rows = grown; ids = grownIds;
                }
                for (int k = 0; k < v.Items.Count; k++)
                {
                    if (index[k] < 0) continue;
                    int idx = index[k];
                    _path = key + "[" + ids[idx] + "]";
                    if (idx >= nBuilt)
                    {
                        // A new entry gives at least the required fields, in a full pack or a partial one.
                        var missing = new List<string>();
                        foreach (var f in add.Required) if (v.Items[k].Get(f) == null) missing.Add(f);
                        if (missing.Count > 0) Error(null, "'" + ids[idx] + "' is not a built-in id, so it is a new " + add.Noun + ", which needs " + string.Join(", ", add.Required) + " (missing " + string.Join(", ", missing) + ")");
                    }
                    Fields(v.Items[k], rows[idx], spec, "id", idx < nBuilt);
                }
                _path = key;
                if (!Partial)
                    for (int i = 0; i < nBuilt; i++)
                        if (!seen[i]) Error(null, "missing '" + ids[i] + "' (a full pack lists every built-in entry: entries cannot be removed" + (key == "techniques" ? "; to take a technique out, give it \"disabled\": true" : "") + ")");
            }

            public void Single<T>(JsonValue pack, string key, T row, Spec<T> spec)
            {
                _path = key;
                var v = pack.Get(key);
                if (v == null) { if (!Partial) Errors.Add("missing section '" + key + "'"); return; }
                if (v.Kind != JsonKind.Object) { Error(null, "expected an object"); return; }
                Fields(v, row, spec, null, true);
            }

            /// <summary>Sets a row's fields from an entry. checkMissing: in a full pack, every field that is not optional
            /// must be there (a new entry's required fields are checked by Section instead).</summary>
            private void Fields<T>(JsonValue item, T row, Spec<T> spec, string idKey, bool checkMissing)
            {
                foreach (var kv in item.Fields)
                {
                    if (kv.Key == idKey || kv.Key == "comment") continue;
                    int fi = spec.Fields.FindIndex(f => f.Name == kv.Key);
                    if (fi < 0) { Error(null, "unknown field '" + kv.Key + "' (fields: " + string.Join(", ", spec.Fields.ConvertAll(f => f.Name)) + ")"); continue; }
                    spec.Fields[fi].Set(row, kv.Value, this, kv.Key);
                }
                if (!Partial && checkMissing)
                    foreach (var f in spec.Fields) if (!f.Optional && item.Get(f.Name) == null) Error(null, "missing field '" + f.Name + "'");
            }

            /// <summary>An error at the current entry's field (for setters with their own checks).</summary>
            public void Fail(string field, string msg) { Error(field, msg); }

            public bool Bool(JsonValue v, string field, out bool b)
            {
                b = false;
                if (v == null || v.Kind != JsonKind.Bool) { Error(field, "expected true or false"); return false; }
                b = v.Bool;
                return true;
            }

            public void Correlation(JsonValue pack, Content c)
            {
                _path = "correlation";
                var v = pack.Get("correlation");
                int n = c.Axes.Length;
                if (v == null) { if (!Partial) Errors.Add("missing section 'correlation'"); return; }
                if (v.Kind != JsonKind.Array || v.Items.Count != n) { Error(null, "expected " + n + " rows, one per axis (" + string.Join(", ", Ids(c.Axes)) + ")"); return; }
                var m = new double[n, n];
                bool ok = true;
                for (int i = 0; i < n; i++)
                {
                    var row = v.Items[i];
                    if (row.Kind != JsonKind.Array || row.Items.Count != n) { Errors.Add("correlation[" + i + "]: expected " + n + " numbers"); ok = false; continue; }
                    for (int j = 0; j < n; j++)
                    {
                        _path = "correlation[" + i + "]";
                        if (Number(row.Items[j], "[" + j + "]", -1, 1, out var d)) m[i, j] = d; else ok = false;
                    }
                }
                _path = "correlation";
                if (!ok) return;
                for (int i = 0; i < n; i++)
                {
                    if (m[i, i] != 1) { Error(null, "the diagonal must be 1 (row " + i + ", " + c.Axes[i].Id + ")"); ok = false; }
                    for (int j = 0; j < i; j++)
                        if (Math.Abs(m[i, j] - m[j, i]) > 1e-12) { Error(null, "must be symmetric (" + c.Axes[i].Id + "/" + c.Axes[j].Id + ": " + Txt(m[i, j]) + " vs " + Txt(m[j, i]) + ")"); ok = false; }
                }
                if (!ok) return;
                if (Linear.TryCholesky(m) == null) { Error(null, "the matrix is not positive definite (no population can have these correlations together): weaken the strongest ones"); return; }
                c.Correlation = m;
            }

            public bool Number(JsonValue v, string field, double lo, double hi, out double d, bool loOpen = false)
            {
                d = 0;
                if (v == null || v.Kind != JsonKind.Number) { Error(field, "expected a number"); return false; }
                d = v.AsDouble();
                if (double.IsNaN(d) || double.IsInfinity(d)) { Error(field, "must be finite"); return false; }
                bool low = loOpen ? !(d > lo) : !(d >= lo);
                if (low || d > hi) { Error(field, Txt(d) + " is out of range " + (loOpen ? "(" : "[") + Txt(lo) + ", " + Txt(hi) + "]"); return false; }
                return true;
            }

            public bool Integer(JsonValue v, string field, int lo, int hi, out int i)
            {
                i = 0;
                if (v == null || v.Kind != JsonKind.Number) { Error(field, "expected a whole number"); return false; }
                double d = v.AsDouble();
                if (d != Math.Floor(d) || double.IsInfinity(d)) { Error(field, "expected a whole number, not " + v.Text); return false; }
                if (d < lo || d > hi) { Error(field, v.Text + " is out of range [" + lo + ", " + hi + "]"); return false; }
                i = (int)d;
                return true;
            }

            public bool Text(JsonValue v, string field, out string s)
            {
                s = null;
                if (v == null || v.Kind != JsonKind.String) { Error(field, "expected a string"); return false; }
                if (v.Text.Trim().Length == 0) { Error(field, "must not be empty"); return false; }
                s = v.Text;
                return true;
            }

            public bool Enum<T>(JsonValue v, string field, out T e) where T : struct, Enum
            {
                e = default;
                var names = new List<string>();
                foreach (T x in System.Enum.GetValues(typeof(T))) names.Add(Snake(x.ToString()));
                if (v != null && v.Kind == JsonKind.String)
                    foreach (T x in System.Enum.GetValues(typeof(T))) if (Snake(x.ToString()) == v.Text) { e = x; return true; }
                Error(field, "expected one of " + string.Join(", ", names) + (v != null && v.Kind == JsonKind.String ? ", not '" + v.Text + "'" : ""));
                return false;
            }

            /// <summary>A vector given as an object keyed by dimension ids. In a full pack the unnamed entries are the
            /// default; in a partial pack they keep the base value. Returns the vector (a new array).</summary>
            public double[] Vector(JsonValue v, string field, double[] current, string[] ids, string dim, double def, double lo, double hi, bool loOpen = false)
            {
                var a = new double[ids.Length];
                for (int i = 0; i < a.Length; i++) a[i] = Partial && current != null && i < current.Length ? current[i] : def;
                if (v == null || v.Kind != JsonKind.Object) { Error(field, "expected an object keyed by " + dim + " id (" + string.Join(", ", ids) + ")"); return current; }
                foreach (var kv in v.Fields)
                {
                    if (kv.Key == "comment") continue;
                    int i = Array.IndexOf(ids, kv.Key);
                    if (i < 0) { Error(field, "unknown " + dim + " '" + kv.Key + "' (" + string.Join(", ", ids) + ")"); continue; }
                    if (Number(kv.Value, field + "." + kv.Key, lo, hi, out var d, loOpen)) a[i] = d;
                }
                return a;
            }

            /// <summary>Prerequisites: technique ids (or indices), each an earlier technique, none twice.</summary>
            public int[] Prereqs(JsonValue v, string field, int self, string[] ids)
            {
                if (v == null || v.Kind != JsonKind.Array) { Error(field, "expected an array of technique ids"); return null; }
                var list = new List<int>();
                bool ok = true;
                foreach (var x in v.Items)
                {
                    int i;
                    if (x.Kind == JsonKind.String)
                    {
                        i = Array.IndexOf(ids, x.Text);
                        if (i < 0) { Error(field, "unknown technique '" + x.Text + "'"); ok = false; continue; }
                    }
                    else if (x.Kind == JsonKind.Number)
                    {
                        double d = x.AsDouble();
                        if (d != Math.Floor(d) || d < 0 || d >= ids.Length) { Error(field, x.Text + " is out of range (techniques are 0.." + (ids.Length - 1) + ")"); ok = false; continue; }
                        i = (int)d;
                    }
                    else { Error(field, "expected technique ids"); ok = false; continue; }
                    if (i >= self) { Error(field, "'" + ids[i] + "' is out of range: a prerequisite must be an earlier technique than '" + ids[self] + "'"); ok = false; continue; }
                    if (list.Contains(i)) { Error(field, "'" + ids[i] + "' is given twice"); ok = false; continue; }
                    list.Add(i);
                }
                return ok ? list.ToArray() : null;
            }
        }

        // ---------- ids ----------

        /// <summary>A valid id for a new entry: snake_case ("bellows", "glass_beads", "tier2_armour").</summary>
        private static bool IsId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 64 || s[0] < 'a' || s[0] > 'z' || s[s.Length - 1] == '_') return false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                bool ok = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || (ch == '_' && s[i - 1] != '_');
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>A vector lengthened to n with the default (the same array if long enough already).</summary>
        private static double[] Pad(double[] v, int n, double def)
        {
            if (v != null && v.Length >= n) return v;
            var a = new double[n];
            int m = v == null ? 0 : v.Length;
            if (v != null) Array.Copy(v, a, m);
            for (int i = m; i < n; i++) a[i] = def;
            return a;
        }

        private static string[] Ids(AxisDef[] a) { var s = new string[a.Length]; for (int i = 0; i < a.Length; i++) s[i] = a[i].Id; return s; }
        private static string[] Ids(SkillDef[] a) { var s = new string[a.Length]; for (int i = 0; i < a.Length; i++) s[i] = a[i].Id; return s; }
        private static string[] Ids(TraitDef[] a) { var s = new string[a.Length]; for (int i = 0; i < a.Length; i++) s[i] = a[i].Id; return s; }
        private static string[] Ids(FormativeEventDef[] a) { var s = new string[a.Length]; for (int i = 0; i < a.Length; i++) s[i] = a[i].Id; return s; }

        /// <summary>Ids from the int constants of a class (Techs.Irrigation = 0 -> "irrigation").</summary>
        private static string[] ConstIds(Type t, int n)
        {
            var ids = new string[n];
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.IsLiteral && f.FieldType == typeof(int)) { int v = (int)f.GetRawConstantValue(); if (v >= 0 && v < n) ids[v] = Snake(f.Name); }
            for (int i = 0; i < n; i++) if (ids[i] == null) throw new InvalidOperationException(t.Name + ": no constant names row " + i);
            return ids;
        }

        /// <summary>Ids from an enum, by value (ActionKind.PlotCoup = 0 -> "plot_coup").</summary>
        private static string[] EnumIds(Type t, int n)
        {
            var ids = new string[n];
            foreach (var v in Enum.GetValues(t)) { int i = Convert.ToInt32(v); if (i >= 0 && i < n) ids[i] = Snake(v.ToString()); }
            for (int i = 0; i < n; i++) if (ids[i] == null) throw new InvalidOperationException(t.Name + ": no value for row " + i);
            return ids;
        }

        /// <summary>"CropRotation" -> "crop_rotation".</summary>
        public static string Snake(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (char.IsUpper(ch)) { if (i > 0) sb.Append('_'); sb.Append(char.ToLowerInvariant(ch)); }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string Txt(double d) { return d.ToString("R", CultureInfo.InvariantCulture); }
    }
}
