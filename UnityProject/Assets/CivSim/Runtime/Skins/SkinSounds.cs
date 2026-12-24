namespace CivSim.Viewer
{
    /// <summary>
    /// A skin's sounds: two loops that run together, and a sound for every cue. SoundPlayer asks for them on worker threads
    /// (never more than two loops and the cues at once) when the skin is put on, and lets go of them when it comes off; so
    /// these must be pure functions, free of Unity objects and of shared state, that give the same samples every time.
    /// The instruments are in SoundSynth. The check requires that nothing clips (peaks under 0.9), is silent, is off centre
    /// or breaks at its seam, and that every sound differs from the other skins'.
    /// </summary>
    public abstract class SkinSounds
    {
        /// <summary>The calm loop, interleaved stereo at SoundSynth.MusicRate, a minute or more long.</summary>
        public abstract float[] Music();
        /// <summary>The troubled layer, heard over the calm loop as wars and famines grow: exactly as long, and in its key.</summary>
        public abstract float[] Tension();
        /// <summary>The sound of one cue, mono at SoundSynth.CueRate: from a tenth of a second (Click) to five seconds.</summary>
        public abstract float[] Cue(Cue cue);

        /// <summary>How loud each kind is at full volume (0 to 1), to set skins level with each other.</summary>
        public virtual float MusicLevel { get { return 0.5f; } }
        public virtual float TensionLevel { get { return 0.45f; } }
        public virtual float CueLevel { get { return 0.6f; } }
    }
}
