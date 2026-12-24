using System.Collections.Generic;

namespace CivSim.Viewer
{
    /// <summary>
    /// A look for the whole game, with its own sounds: a palette (every colour C# draws with), a style sheet (every
    /// colour, font and shape of the panels), a map (MapSkin), a timeline (SkinTimeline), the panels' layout
    /// (SkinPanels) and the sounds (SkinSounds). Each skin keeps to its own files: Runtime/Skins/&lt;Name&gt;/ and
    /// Resources/Skins/&lt;Name&gt;/ (docs/DESIGN.md section 6.36). A skin only shows the world: nothing in one may touch
    /// it, the saves or the world's random numbers.
    /// This object is a description, made once and light; what it makes (NewMap and so on) lives while the skin is worn.
    /// </summary>
    public abstract class Skin
    {
        /// <summary>The name in settings and on the command line: lower case, one word, never changed once released.</summary>
        public abstract string Id { get; }
        /// <summary>The name the player sees, and a line about it under the picker.</summary>
        public abstract string Name { get; }
        public abstract string About { get; }
        /// <summary>Its folder under Resources/Skins, which holds a style sheet of the same name.</summary>
        public abstract string Folder { get; }
        /// <summary>True while the skin still borrows from another: the checks then report what it has in common with others
        /// (sounds, above all) without failing. Take it out when the skin is done.</summary>
        public virtual bool Unfinished { get { return false; } }

        SkinPalette palette;
        public SkinPalette Palette { get { return palette ?? (palette = MakePalette()); } }
        protected abstract SkinPalette MakePalette();

        SkinSounds sounds;
        public SkinSounds Sounds { get { return sounds ?? (sounds = MakeSounds()); } }
        protected abstract SkinSounds MakeSounds();

        public abstract MapSkin NewMap();
        public abstract SkinTimeline NewTimeline();
        public virtual SkinPanels NewPanels() { return new SkinPanels(); }

        /// <summary>Sentences that name colours or shapes, where the skin's own differ from the usual ones.</summary>
        protected virtual IReadOnlyDictionary<SkinWords, string> Words { get { return null; } }
        public string Say(SkinWords what, string usual) { return Words != null && Words.TryGetValue(what, out string own) ? own : usual; }

        /// <summary>The style sheet's path for Resources.Load.</summary>
        public string StylePath { get { return "Skins/" + Folder + "/" + Folder; } }
        /// <summary>The class the style sheet's rules hang on (".skin-atlas .card { ... }").</summary>
        public string StyleClass { get { return "skin-" + Id; } }
    }

    /// <summary>The sentences a skin may need to say its own way: the legend under the map in each view, and the guide's
    /// lines on what the colours mean and where things are.</summary>
    public enum SkinWords
    {
        LegendWelfare, LegendFaiths, LegendRealms, LegendWars, LegendGoods, LegendPeople,
        GuideDots, GuideWelfare, GuideFaiths, GuideRealms, GuideWars, GuideTrade, GuideGoods, GuideMarks, GuidePlay, GuideRings,
        GuideViews, GuideBook, GuideSearch, GuideSeasons, GuideSpeed, // where things are on the screen, and how the speed is set
    }
}
