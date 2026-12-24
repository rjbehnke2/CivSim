using System.Collections;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>Changing the skin while the game goes on. The new map's pictures are drawn on a worker; then, in one frame, the
    /// map, the panels and the sounds change over. The world is only read.</summary>
    public sealed partial class ViewerApp
    {
        Skin skinWanted;
        bool dressing;

        /// <summary>The skin picked last, worn or about to be.</summary>
        public Skin SkinWanted { get { return skinWanted ?? Skins.Current; } }
        /// <summary>The skin picked is not yet on.</summary>
        public bool SkinPending { get { return dressing || SkinWanted != Skins.Current; } }
        /// <summary>How long the last change held up the frame it was made in.</summary>
        public double LastSkinMs { get; private set; }

        /// <summary>Change to a skin. Nothing else changes: the world, the clock, the view, the selection and what is open stay.
        /// In a running app it is on a moment later (SkinPending); in the editor's checks, on return.</summary>
        public void UseSkin(Skin s)
        {
            skinWanted = s;
            if (dressing) return; // the change under way sees it
            if (Application.isPlaying) StartCoroutine(Dress());
            else if (s != Skins.Current) { var map = s.NewMap(); map.Prepare(s); Wear(s, map); }
        }

        IEnumerator Dress()
        {
            dressing = true;
            while (skinWanted != Skins.Current)
            {
                var s = skinWanted;
                var map = s.NewMap();
                var drawing = Task.Run(() => map.Prepare(s));
                while (!drawing.IsCompleted) yield return null;
                if (drawing.IsFaulted) { Debug.LogException(drawing.Exception); skinWanted = Skins.Current; break; }
                if (s != skinWanted) continue; // changed again meanwhile
                try { Wear(s, map); } catch (System.Exception e) { Debug.LogException(e); skinWanted = Skins.Current; break; }
                yield return null;
            }
            dressing = false;
        }

        void Wear(Skin s, MapSkin map)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Skins.Current = s;
            if (Map != null)
            {
                Map.Take(map);
                if (World != null) { Map.Remake(World); Map.Refresh(World, SelectedSettlement); }
            }
            double mapMs = watch.Elapsed.TotalMilliseconds;
            if (UI != null) UI.WearSkin(s);
            if (Sound != null) Sound.Use(s.Sounds);
            OnMapAreaResized();
            LastSkinMs = watch.Elapsed.TotalMilliseconds;
            Debug.Log("[CivSim viewer] skin " + s.Id + " put on in " + LastSkinMs.ToString("0") + " ms (map " + mapMs.ToString("0") + ")");
        }
    }
}
