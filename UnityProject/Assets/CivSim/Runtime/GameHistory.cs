using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CivSim.Core.Data;
using CivSim.Core.Player;
using CivSim.Core.Simulation;
using CivSim.Core.Story;
using Debug = UnityEngine.Debug;

namespace CivSim.Viewer
{
    /// <summary>One finished game: a goal won or lost. The words (goal, difficulty, about) are kept as they were that day.</summary>
    public sealed class GameRecord
    {
        public string Game, Scenario, Goal, Difficulty, About;
        public ulong Seed;
        public int Since, Year;
        public bool Won;
        public double Score;
        public DateTime Ended;

        /// <summary>The same goal of the same game, whatever came of it.</summary>
        public bool SameGame(GameRecord o) { return Game == o.Game && Seed == o.Seed && Scenario == o.Scenario && Since == o.Since; }

        public static GameRecord Of(World w, ScenarioState st, string game)
        {
            return new GameRecord
            {
                Game = game, Scenario = st.Id, Goal = Scenarios.Def(st.Id).Name, Difficulty = ViewerUI.Difficulty(st.Id), About = Subject(w, st),
                Seed = w.Seed, Since = st.Since, Year = World.YearOf(st.OutcomeSeason), Won = st.Outcome > 0, Score = st.Score, Ended = DateTime.Now,
            };
        }

        /// <summary>Whom or what the goal was about: a realm, faith, house or town by name; "" for the whole world.</summary>
        static string Subject(World w, ScenarioState st)
        {
            if (st.Target <= 0) return "";
            switch (Scenarios.Def(st.Id).Target)
            {
                case ScenarioTarget.Polity: return Names.Polity(w, st.Target);
                case ScenarioTarget.Faith: return w.IdeaById(st.Target).Name;
                case ScenarioTarget.House: return Names.House(w, st.Target);
                case ScenarioTarget.Settlement: return Names.Settlement(w, st.Target);
                case ScenarioTarget.Region: return "the land around " + Names.Settlement(w, st.Target);
                default: return "";
            }
        }
    }

    /// <summary>
    /// The games the player has finished, oldest first, in a file of their own beside the saves (kleio-history.json), so
    /// deleting saves leaves it alone. Winning or losing the same goal of the same game again, after a rewind or from an
    /// earlier save, replaces its entry: a game counts once, as it last ended.
    /// </summary>
    public static class GameHistory
    {
        const int Version = 1;
        public static string FilePath { get { return Path.Combine(ViewerApp.SaveFolder, "kleio-history.json"); } }

        /// <summary>The finished games, oldest first; none (with a warning in the log) if the file can't be read.</summary>
        public static List<GameRecord> Load()
        {
            try { return Read(); }
            catch (Exception e) { Debug.LogWarning("[CivSim viewer] can't read " + FilePath + ": " + e.Message); return new List<GameRecord>(); }
        }

        /// <summary>Add a finished game. A damaged file is set aside, not written over. False if it can't be written.</summary>
        public static bool Add(GameRecord r)
        {
            try
            {
                List<GameRecord> all;
                try { all = Read(); }
                catch (Exception e) when (!(e is IOException || e is UnauthorizedAccessException))
                {
                    string aside = Path.ChangeExtension(FilePath, null) + "-damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json";
                    File.Move(FilePath, aside);
                    Debug.LogWarning("[CivSim viewer] the history of games was damaged (" + e.Message + "); kept as " + aside);
                    all = new List<GameRecord>();
                }
                all.RemoveAll(r.SameGame);
                all.Add(r);
                var games = JsonValue.Array();
                foreach (var g in all) games.Add(Write(g));
                string error = ViewerApp.WriteWhole(JsonValue.Object().Set("version", JsonValue.Of((long)Version)).Set("games", games).Write(true), FilePath);
                if (error != null) throw new IOException(error);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[CivSim viewer] can't add to the history of games: " + e.Message);
                return false;
            }
        }

        static List<GameRecord> Read()
        {
            if (!File.Exists(FilePath)) return new List<GameRecord>();
            return Field(JsonValue.Parse(File.ReadAllText(FilePath)), "games").Items.Select(Read).ToList();
        }

        static JsonValue Write(GameRecord r)
        {
            return JsonValue.Object().Set("game", JsonValue.Of(r.Game)).Set("scenario", JsonValue.Of(r.Scenario)).Set("goal", JsonValue.Of(r.Goal))
                .Set("difficulty", JsonValue.Of(r.Difficulty)).Set("about", JsonValue.Of(r.About)).Set("seed", JsonValue.Of(r.Seed))
                .Set("since", JsonValue.Of((long)r.Since)).Set("year", JsonValue.Of((long)r.Year)).Set("won", JsonValue.Of(r.Won))
                .Set("score", JsonValue.Of(r.Score)).Set("ended", JsonValue.Of(r.Ended.ToString("s", CultureInfo.InvariantCulture)));
        }

        static GameRecord Read(JsonValue o)
        {
            return new GameRecord
            {
                Game = Field(o, "game").AsString(), Scenario = Field(o, "scenario").AsString(), Goal = Field(o, "goal").AsString(),
                Difficulty = Field(o, "difficulty").AsString(), About = Field(o, "about").AsString(), Seed = Field(o, "seed").AsULong(),
                Since = Field(o, "since").AsInt(), Year = Field(o, "year").AsInt(), Won = Field(o, "won").AsBool(), Score = Field(o, "score").AsDouble(),
                Ended = DateTime.ParseExact(Field(o, "ended").AsString(), "s", CultureInfo.InvariantCulture),
            };
        }

        static JsonValue Field(JsonValue o, string key) { return o.Get(key) ?? throw new FormatException("no \"" + key + "\""); }
    }
}
