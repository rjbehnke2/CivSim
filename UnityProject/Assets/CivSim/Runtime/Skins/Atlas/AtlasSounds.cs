namespace CivSim.Viewer
{
    /// <summary>The sounds of the atlas: borrowed from the night sky until it gets its own.</summary>
    public sealed class AtlasSounds : SkinSounds
    {
        static readonly SkinSounds Night = new NightSkySounds();
        public override float[] Music() { return Night.Music(); }
        public override float[] Tension() { return Night.Tension(); }
        public override float[] Cue(Cue cue) { return Night.Cue(cue); }
    }
}
