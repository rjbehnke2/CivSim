using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The panels of the atlas: the usual layout until it gets its own (see SkinPanels for what can change).</summary>
    public sealed class AtlasPanels : SkinPanels
    {
        /// <summary>A realm's colour in ink: its own is too pale to read on paper.</summary>
        public override Color RealmNameColor(Color realm) { Color.RGBToHSV(realm, out float h, out float s, out float _); return Color.HSVToRGB(h, Mathf.Min(1, s * 1.5f), 0.42f); }
    }
}
