using System;
using System.Diagnostics;
using CivSim.Core.Simulation;

namespace CivSim.Viewer
{
    /// <summary>
    /// Advances the world on the main thread at a set rate (seasons per second), with a bounded number of steps and a
    /// time budget per frame so the UI stays responsive. Fast-forward steps as many seasons as fit in the budget.
    /// </summary>
    public sealed class SimClock
    {
        public bool Playing;
        public bool FastForward;
        /// <summary>Time stands still whatever Playing says (PlayerRemote, between its commands).</summary>
        public bool Held;
        public float SeasonsPerSecond = 4f;
        /// <summary>At most this many seasons per frame at normal speed; a slow frame drops the backlog past this.</summary>
        public int MaxStepsPerFrame = 8;
        /// <summary>At most this many seasons per frame in fast-forward.</summary>
        public int FastForwardMaxSteps = 64;
        /// <summary>Stop stepping once a frame has spent this long in the simulation.</summary>
        public double FrameBudgetMs = 25;

        /// <summary>Called after every season stepped (the viewer's history recorder listens here).</summary>
        public System.Action<World> AfterStep;

        /// <summary>Whether time stops by itself at the season the scenario is won or lost in (the viewer: in a game, not behind the start screen).</summary>
        public Func<bool> StopAtEnding;
        static bool Ended(World w) { return w.Player.Scenario != null && w.Player.Scenario.Outcome != 0; }

        public int TotalSteps { get; private set; }
        /// <summary>True while a season is being stepped (Simulator.Step and AfterStep); the player's interventions wait
        /// for the step boundary (Defer).</summary>
        public bool Stepping { get; private set; }

        readonly System.Collections.Generic.List<System.Action> deferred = new System.Collections.Generic.List<System.Action>();

        /// <summary>Run an action at the next step boundary: now if no step is in progress, else right after it.</summary>
        public void Defer(System.Action a)
        {
            if (!Stepping) { a(); return; }
            deferred.Add(a);
        }
        /// <summary>Wall time of the last step, for the status line.</summary>
        public double LastStepMs { get; private set; }

        /// <summary>The longest single thing done in the last Advance, and how long it took (the soak's report).</summary>
        public string LongestWhat { get; private set; } = "";
        public double LongestMs { get; private set; }
        void Longest(double ms, string what) { if (ms > LongestMs) { LongestMs = ms; LongestWhat = what; } }

        double owed;
        readonly Stopwatch watch = new Stopwatch();

        /// <summary>Step the world for one frame of dt seconds. Returns the number of seasons stepped.</summary>
        public int Advance(World w, float dt)
        {
            if (Held) return 0;
            if (!Playing || w == null) { owed = 0; return 0; }
            int want, cap;
            if (FastForward) { want = cap = FastForwardMaxSteps; owed = 0; }
            else
            {
                owed += dt * SeasonsPerSecond;
                want = (int)owed;
                cap = MaxStepsPerFrame;
            }
            if (want <= 0) return 0;

            watch.Restart();
            LongestMs = 0;
            int n = 0;
            while (n < want && n < cap && (n == 0 || watch.Elapsed.TotalMilliseconds < FrameBudgetMs))
            {
                bool ended = Ended(w);
                Step(w);
                n++;
                if (!ended && Ended(w) && StopAtEnding != null && StopAtEnding()) { Playing = false; owed = 0; return n; } // the player sees the world it ended in
            }
            if (!FastForward)
            {
                owed -= n;
                if (owed > MaxStepsPerFrame) owed = MaxStepsPerFrame;
            }
            return n;
        }

        /// <summary>Called before each season is stepped (M16: the viewer's snapshot keeper).</summary>
        public Action<World> BeforeStep;

        /// <summary>One season, timed.</summary>
        public void Step(World w)
        {
            var sw = Stopwatch.StartNew();
            Stepping = true;
            try
            {
                if (BeforeStep != null) BeforeStep(w);
                double before = sw.Elapsed.TotalMilliseconds;
                Simulator.Step(w);
                LastStepMs = sw.Elapsed.TotalMilliseconds;
                TotalSteps++;
                if (AfterStep != null) AfterStep(w);
                Longest(before, "the snapshot"); Longest(LastStepMs - before, "a season"); Longest(sw.Elapsed.TotalMilliseconds - LastStepMs, "recording the history");
            }
            finally { Stepping = false; }
            if (deferred.Count > 0)
            {
                var run = deferred.ToArray();
                deferred.Clear();
                foreach (var a in run) a();
            }
        }
    }
}
