using System;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>What a sound or a pulse on the map stands for.</summary>
    public enum Cue { Hunger, Plague, War, Faith, Unrest, Growth, Peace, Hand, Won, Lost, Click }

    /// <summary>Which chronicle events show and sound, how strongly (0 to 1) and where. Read-only over the world.
    /// Interventions never do: a storyteller's act must not give itself away.</summary>
    public static class WorldCues
    {
        /// <summary>Events weaker than this pulse on the map but make no sound.</summary>
        public const float SoundWeight = 0.5f;
        /// <summary>The same when time runs faster than FastSeasons a second.</summary>
        public const float FastSoundWeight = 0.8f, FastSeasons = 12f;

        public static bool TryGet(World w, WorldEvent e, out Cue cue, out float weight)
        {
            cue = Cue.Growth; weight = 0;
            float dead = (float)(e.Deaths / Math.Max(1000.0, w.Params.PopulationPerSettlement));
            switch (e.Type)
            {
                case WorldEventType.Pandemic: cue = Cue.Plague; weight = 1; break;
                case WorldEventType.Plague: cue = Cue.Plague; weight = 0.25f + 2 * dead; break;
                case WorldEventType.Famine: cue = Cue.Hunger; weight = 0.5f; break;
                case WorldEventType.Abandonment: cue = Cue.Hunger; weight = 0.7f; break;
                case WorldEventType.WarDeclared: cue = Cue.War; weight = 1; break;
                case WorldEventType.Conquest: cue = Cue.War; weight = 0.8f; break;
                case WorldEventType.Battle: cue = Cue.War; weight = 0.3f + 2 * dead; break;
                case WorldEventType.Raid: cue = Cue.War; weight = 0.15f; break;
                case WorldEventType.Riot: cue = Cue.Unrest; weight = 0.5f; break;
                case WorldEventType.Faction: cue = Cue.Unrest; weight = 0.4f; break;
                case WorldEventType.Secession: case WorldEventType.Coup: cue = Cue.Unrest; weight = 0.8f; break;
                case WorldEventType.IdeaFounded: case WorldEventType.Schism: case WorldEventType.Syncretism: cue = Cue.Faith; weight = 0.7f; break;
                case WorldEventType.Prophet: cue = Cue.Faith; weight = 0.5f; break;
                case WorldEventType.Conversion: cue = Cue.Faith; weight = 0.35f; break;
                case WorldEventType.Founding: cue = Cue.Growth; weight = 0.6f; break;
                case WorldEventType.PolityFounded: cue = Cue.Growth; weight = 0.8f; break;
                case WorldEventType.MarketTown: case WorldEventType.TechInvented: cue = Cue.Growth; weight = 0.35f; break;
                case WorldEventType.Peace: cue = Cue.Peace; weight = 0.8f; break;
                default: return false;
            }
            weight = Mathf.Clamp01(weight);
            return true;
        }

        /// <summary>The site (World.Sites id) an event happened at: its settlement's, else its realm's capital's; 0 for one of the whole world.</summary>
        public static int SiteOf(World w, WorldEvent e)
        {
            int s = e.Settlement;
            if (s <= 0 && e.Polity > 0 && e.Polity <= w.Polities.Count) s = w.Polities[e.Polity - 1].Capital;
            return s > 0 && s <= w.Settlements.Count ? w.Settlements[s - 1].SiteId : 0;
        }

        /// <summary>How troubled the world is, 0 to 1: wars going on and towns in famine.</summary>
        public static float Trouble(World w)
        {
            int wars = 0, live = 0, hungry = 0;
            foreach (var x in w.Wars) if (!x.Ended) wars++;
            foreach (var s in w.Settlements) if (s.Alive) { live++; if (MapView.StateOf(w, s) == MapView.SettlementState.Famine) hungry++; }
            return Mathf.Clamp01(0.3f * wars + 1.5f * hungry / Math.Max(1, live));
        }

        public static Color ColorOf(Cue c)
        {
            switch (c)
            {
                case Cue.Hunger: return new Color(1f, 0.61f, 0.36f);
                case Cue.Plague: return new Color(1f, 0.45f, 0.62f);
                case Cue.War: return new Color(1f, 0.25f, 0.28f);
                case Cue.Faith: return new Color(0.84f, 0.63f, 1f);
                case Cue.Unrest: return new Color(1f, 0.85f, 0.3f);
                case Cue.Peace: return new Color(0.7f, 0.85f, 1f);
                case Cue.Hand: case Cue.Won: return new Color(1f, 0.82f, 0.48f);
                default: return new Color(0.5f, 1f, 0.75f);
            }
        }
    }

    /// <summary>The player's sound and motion settings, kept in PlayerPrefs. Persist is off in checks and captures, which
    /// then neither read nor write the player's own.</summary>
    public static class SoundSettings
    {
        public const float DefaultMusic = 0.6f, DefaultSounds = 0.7f;
        public static bool Persist = true;
        static float music = -1, sounds = -1;
        static int motion = -1;

        public static float Music { get { if (music < 0) music = Read("kleio.music", DefaultMusic); return music; } set { music = Mathf.Clamp01(value); Write("kleio.music", music); } }
        public static float Sounds { get { if (sounds < 0) sounds = Read("kleio.sounds", DefaultSounds); return sounds; } set { sounds = Mathf.Clamp01(value); Write("kleio.sounds", sounds); } }
        public static bool Motion { get { if (motion < 0) motion = Read("kleio.motion", 1) > 0.5f ? 1 : 0; return motion == 1; } set { motion = value ? 1 : 0; Write("kleio.motion", motion); } }
        /// <summary>M: silence, until pressed again (or the app is opened again).</summary>
        public static bool Muted;

        static float Read(string key, float otherwise) { return Persist ? PlayerPrefs.GetFloat(key, otherwise) : otherwise; }
        static void Write(string key, float v) { if (Persist) PlayerPrefs.SetFloat(key, v); }
        public static void Save() { if (Persist) PlayerPrefs.Save(); }
        /// <summary>Forget what was read (the check).</summary>
        public static void Reset() { music = sounds = -1; motion = -1; Muted = false; }
    }
}
