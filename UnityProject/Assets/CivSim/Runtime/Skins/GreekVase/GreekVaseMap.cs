using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>The vase's map: the world's square pressed into the round bowl of a cup. A beginning: the patterned ring that
    /// shows time running out and painted figures are still to come.</summary>
    public sealed class GreekVaseMap : MapSkin
    {
        const float Rim = 1.12f; // the bowl's radius against the square's half side

        /// <summary>The square to a circle: the middles of its sides stay, its corners come in.</summary>
        public override Vector2 At(Vector2 site, float side)
        {
            float h = side * 0.5f, x = site.x / h - 1, y = site.y / h - 1;
            return new Vector2(h + h * Rim * x * Mathf.Sqrt(Mathf.Max(0, 1 - y * y / 2)), h + h * Rim * y * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / 2)));
        }

        public override float HalfExtent(float side) { return side * 0.5f * Rim + 0.45f; }

        protected override void Build(World w)
        {
            float side = View.Side, across = side * Rim;
            Circle("Rim", across + 0.8f, SkinPalette.Rgb(0xcf6a36), -20, side);
            Circle("Bowl", across + 0.66f, SkinPalette.Rgb(0x33211a), -19, side);
        }

        void Circle(string name, float across, Color c, int order, float side)
        {
            var sr = New(name, Root, Bowl, order);
            sr.transform.localPosition = new Vector3(side * 0.5f, side * 0.5f, 1);
            sr.transform.localScale = new Vector3(across, across, 1);
            sr.color = c;
        }

        const string Bowl = "bowl";

        protected override void DrawSprites()
        {
            base.DrawSprites();
            Plot(Bowl, 1024, (x, y) => Circle(x, y, 1024, 0));
        }
    }
}
