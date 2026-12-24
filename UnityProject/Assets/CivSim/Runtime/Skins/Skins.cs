using System;
using System.Collections.Generic;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The skins there are, the one worn now, and the player's choice (PlayerPrefs "kleio.skin", read and written
    /// only while SoundSettings.Persist is on, so never by checks and captures).</summary>
    public static class Skins
    {
        const string Key = "kleio.skin";
        /// <summary>The command line's choice, for one run: -kleioSkin &lt;id&gt;.</summary>
        public const string Flag = "-kleioSkin";

        /// <summary>In the picker's order; the first is what a new player gets.</summary>
        public static readonly IReadOnlyList<Skin> All = new Skin[] { new AtlasSkin(), new NightSkySkin(), new GreekVaseSkin() };
        public static Skin Default { get { return All[0]; } }

        static Skin current;
        /// <summary>The skin worn. Set only by ViewerApp (UseSkin), which redraws everything with it.</summary>
        public static Skin Current { get { return current ?? (current = Default); } internal set { current = value; } }
        public static SkinPalette Palette { get { return Current.Palette; } }

        /// <summary>The skin with this id (any case), or null.</summary>
        public static Skin Find(string id)
        {
            foreach (var s in All) if (string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        /// <summary>The command line's skin, or null.</summary>
        public static Skin Asked()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, Flag);
            if (i < 0 || i + 1 >= args.Length) return null;
            var s = Find(args[i + 1]);
            if (s == null) Debug.LogWarning("[CivSim viewer] no skin '" + args[i + 1] + "'");
            return s;
        }

        /// <summary>What to start with: the command line's skin, else the player's saved one, else the default.</summary>
        internal static Skin Chosen() { return Asked() ?? (SoundSettings.Persist ? Find(PlayerPrefs.GetString(Key, "")) : null) ?? Default; }

        internal static void Save(Skin s) { if (SoundSettings.Persist) { PlayerPrefs.SetString(Key, s.Id); PlayerPrefs.Save(); } }
    }
}
