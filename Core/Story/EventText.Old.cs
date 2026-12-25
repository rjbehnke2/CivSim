using System.Collections.Generic;
using CivSim.Core.Simulation;

namespace CivSim.Core.Story
{
    /// <summary>How the chronicle tells what a world began with (Beginnings, DESIGN 6.41): as old, not as news.</summary>
    public static partial class EventText
    {
        public const string BeforeMemory = "before memory";

        /// <summary>Whether an event is part of what the world began with. Before year 0 the burn-in makes only
        /// hardships, riots and moves; techniques, faiths and realms are the beginnings'.</summary>
        public static bool Old(WorldEvent e)
        {
            if (e.Season >= 0) return false;
            switch (e.Type)
            {
                case WorldEventType.TechInvented: case WorldEventType.IdeaFounded: case WorldEventType.Conversion:
                case WorldEventType.PolityFounded: case WorldEventType.PolityJoined: case WorldEventType.Succession: return true;
                default: return false;
            }
        }

        private static void OldParts(StoryIndex x, WorldEvent e, string place, string agent, out string noun, out string sentence, List<string> facts)
        {
            var w = x.World;
            string pol = Names.Polity(w, e.Polity), name = x.IdeaOf(e) is Idea i ? i.Name : "an old faith";
            const string since = " since before memory";
            switch (e.Type)
            {
                case WorldEventType.TechInvented:
                    noun = "the old knowledge of " + e.Detail + " in " + place;
                    sentence = place + " had known " + e.Detail + since;
                    break;
                case WorldEventType.IdeaFounded:
                    noun = "the old faith of " + name;
                    sentence = name + " had been taught in " + place + since;
                    break;
                case WorldEventType.Conversion:
                    noun = "the old faith of " + place + ", " + name;
                    sentence = "most people in " + place + " had held " + name + since;
                    if (e.Severity > 0) facts.Add(Text.Pct(e.Severity) + " of the people");
                    break;
                case WorldEventType.PolityFounded:
                    noun = "the old realm of " + place;
                    sentence = pol + " had stood at " + place + since;
                    break;
                case WorldEventType.PolityJoined:
                    noun = place + "'s old place in " + pol;
                    sentence = place + " had belonged to " + pol + since;
                    break;
                default:
                    noun = agent + "'s rule in " + pol;
                    sentence = agent + " ruled " + pol + " when memory begins";
                    if (e.Detail != null) facts.Add(e.Detail);
                    break;
            }
        }
    }
}
