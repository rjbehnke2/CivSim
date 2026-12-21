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
        public float SeasonsPerSecond = 4f;
        /// <summary>At most this many seasons per frame at normal speed; a slow frame drops the backlog past this.</summary>
        public int MaxStepsPerFrame = 8;
        /// <summary>At most this many seasons per frame in fast-forward.</summary>
        public int FastForwardMaxSteps = 64;
        /// <summary>Stop stepping once a frame has spent this long in the simulation.</summary>
        public double FrameBudgetMs = 25;

        /// <summary>Called after every season stepped (the viewer's history recorder listens here).</summary>
        public System.Action<World> AfterStep;

        public int TotalSteps { get; private set; }
        /// <summary>Wall time of the last step, for the status line.</summary>
        public double LastStepMs { get; private set; }

        double owed;
        readonly Stopwatch watch = new Stopwatch();

        /// <summary>Step the world for one frame of dt seconds. Returns the number of seasons stepped.</summary>
        public int Advance(World w, float dt)
        {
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
            int n = 0;
            while (n < want && n < cap && (n == 0 || watch.Elapsed.TotalMilliseconds < FrameBudgetMs))
            {
                Step(w);
                n++;
            }
            if (!FastForward)
            {
                owed -= n;
                if (owed > MaxStepsPerFrame) owed = MaxStepsPerFrame;
            }
            return n;
        }

        /// <summary>One season, timed.</summary>
        public void Step(World w)
        {
            var sw = Stopwatch.StartNew();
            Simulator.Step(w);
            LastStepMs = sw.Elapsed.TotalMilliseconds;
            TotalSteps++;
            if (AfterStep != null) AfterStep(w);
        }
    }
}
