using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The panels of the vase: the usual layout until it gets its own (see SkinPanels for what can change).</summary>
    public sealed class GreekVasePanels : SkinPanels
    {
        /// <summary>A realm's colour, paler: the darker clays are hard to read on the black.</summary>
        public override Color RealmNameColor(Color realm) { return Color.Lerp(realm, Palette.Selection, 0.4f); }
    }
}
