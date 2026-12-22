using System.Collections.Generic;
using CivSim.Core.Player;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>
    /// Read-only lookups over a world's chronicle for the story code: events by id, the events each event led to,
    /// each character's events, the idea or movement an event is about, and the intervention behind an Intervention event. Build one per question (or one for many
    /// questions about the same moment); it copies references only and never changes the world.
    /// </summary>
    public sealed class StoryIndex
    {
        private static readonly List<WorldEvent> None = new List<WorldEvent>();

        public readonly World World;
        /// <summary>How many Intervention events (M13) the chronicle holds.</summary>
        public readonly int InterventionEvents;
        private readonly Dictionary<ulong, WorldEvent> _byId = new Dictionary<ulong, WorldEvent>();
        private readonly Dictionary<ulong, List<WorldEvent>> _effects = new Dictionary<ulong, List<WorldEvent>>();
        private readonly Dictionary<int, List<WorldEvent>> _byCharacter = new Dictionary<int, List<WorldEvent>>();
        private readonly Dictionary<int, List<WorldEvent>> _byOther = new Dictionary<int, List<WorldEvent>>();
        private readonly Dictionary<ulong, Idea> _ideaByEvent = new Dictionary<ulong, Idea>();
        private readonly Dictionary<ulong, CohortGroup> _groupByEvent = new Dictionary<ulong, CohortGroup>();
        private readonly Dictionary<ulong, Intervention> _interventionByEvent = new Dictionary<ulong, Intervention>();

        public StoryIndex(World w)
        {
            World = w;
            foreach (var e in w.Chronicle)
            {
                _byId[e.Id] = e;
                if (e.Type == WorldEventType.Intervention) InterventionEvents++;
                foreach (var c in e.Causes)
                {
                    if (!_effects.TryGetValue(c, out var list)) _effects[c] = list = new List<WorldEvent>();
                    if (list.Count == 0 || list[list.Count - 1] != e) list.Add(e);
                }
                if (e.CharacterId >= 0)
                {
                    if (!_byCharacter.TryGetValue(e.CharacterId, out var list)) _byCharacter[e.CharacterId] = list = new List<WorldEvent>();
                    list.Add(e);
                }
                if (e.OtherCharacter >= 0 && e.OtherCharacter != e.CharacterId)
                {
                    if (!_byOther.TryGetValue(e.OtherCharacter, out var list)) _byOther[e.OtherCharacter] = list = new List<WorldEvent>();
                    list.Add(e);
                }
            }
            foreach (var idea in w.Ideas) if (idea.FoundedEvent != 0) _ideaByEvent[idea.FoundedEvent] = idea;
            foreach (var g in w.Groups.Values) if (g.FormedEvent != 0) _groupByEvent[g.FormedEvent] = g;
            foreach (var iv in w.Player.Interventions) if (iv.Event != 0) _interventionByEvent[iv.Event] = iv;
        }

        /// <summary>The event with this id, or null.</summary>
        public WorldEvent Event(ulong id) { return _byId.TryGetValue(id, out var e) ? e : null; }

        /// <summary>Events that cite this one as a cause, in chronicle order.</summary>
        public IReadOnlyList<WorldEvent> Effects(ulong id) { return _effects.TryGetValue(id, out var l) ? l : None; }

        /// <summary>The intervention (M13) an Intervention event records, or null (an event written without one).</summary>
        public Intervention InterventionOf(WorldEvent e)
        {
            return e != null && e.Type == WorldEventType.Intervention && _interventionByEvent.TryGetValue(e.Id, out var iv) ? iv : null;
        }

        /// <summary>Events naming this character, in chronicle order.</summary>
        public IReadOnlyList<WorldEvent> OfCharacter(int id) { return _byCharacter.TryGetValue(id, out var l) ? l : None; }

        /// <summary>Events naming this character as the second party (M12: the target of a decision, the other side of
        /// a bond, an assassin's victim), in chronicle order.</summary>
        public IReadOnlyList<WorldEvent> AsOther(int id) { return _byOther.TryGetValue(id, out var l) ? l : None; }

        /// <summary>The idea an idea event is about: the idea it founded (founding, schism, blend), or the idea a
        /// conversion or extinction refers to (through its cause, the idea's founding). Null otherwise.</summary>
        public Idea IdeaOf(WorldEvent e)
        {
            if (e == null) return null;
            if (_ideaByEvent.TryGetValue(e.Id, out var i)) return i;
            if ((e.Type == WorldEventType.Conversion || e.Type == WorldEventType.IdeaExtinct) && e.Causes.Count > 0
                && _ideaByEvent.TryGetValue(e.Causes[0], out i)) return i;
            return null;
        }

        /// <summary>The movement (or splinter group) a Faction, FactionEnd, Split or Merge event is about, or null.</summary>
        public CohortGroup GroupOf(WorldEvent e)
        {
            if (e == null) return null;
            if (_groupByEvent.TryGetValue(e.Id, out var g)) return g;
            if ((e.Type == WorldEventType.FactionEnd || e.Type == WorldEventType.Merge) && e.Causes.Count > 0
                && _groupByEvent.TryGetValue(e.Causes[0], out g)) return g;
            return null;
        }

        /// <summary>The idea with this id, or null.</summary>
        public Idea Idea(int id) { return id >= 1 && id <= World.Ideas.Count ? World.Ideas[id - 1] : null; }
    }
}
