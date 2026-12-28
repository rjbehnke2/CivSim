using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// A collectible card to tilt and turn over (a trial, DESIGN 6.44): the pointer over it moves the light and leans it, a click or
    /// Enter turns it over. Drawn by Resources/Cards/Card.shader into a texture of its own, only while something moves.
    /// The pictures are samples taken from docs/mockups/cards.html by tools/card_art.py, their words included.
    /// </summary>
    public sealed class CardView : VisualElement
    {
        /// <summary>The shader's _Effect codes.</summary>
        public enum Effect { Foil = 0, Glow = 1, Depth = 2, Ice = 3, Ember = 4, Beam = 5 }

        public sealed class Sample { public string Name, Front, Back, Over; public Effect Effect; }

        public static readonly Sample[] Samples =
        {
            new Sample { Name = "The Salt Road", Front = "layer0", Back = "backC", Effect = Effect.Depth },
            new Sample { Name = "The Grey Cough", Front = "plague", Over = "glow", Back = "backP", Effect = Effect.Glow },
            new Sample { Name = "The Seer of Peleby", Front = "seer", Back = "backS", Effect = Effect.Foil },
            new Sample { Name = "Kara of Velmor", Front = "wolf", Over = "shards", Back = "backK", Effect = Effect.Ice },
            new Sample { Name = "The Bread Revolt", Front = "fist", Over = "heat", Back = "backR", Effect = Effect.Ember },
            new Sample { Name = "Lamp of Caelost", Front = "lampback", Over = "lampfore", Back = "backL", Effect = Effect.Beam },
        };

        /// <summary>The texture's size in card widths: room about the card for its tilt and shadow.</summary>
        public const float CanvasWidth = 1.24f, CanvasHeight = 1.66f;
        const int PixelsWide = 860;
        static readonly Vector2 Rest = new Vector2(0.32f, 0.3f);
        const float MaxTiltX = 10 * Mathf.Deg2Rad, MaxTiltY = 13 * Mathf.Deg2Rad;

        public Sample Card { get; private set; }
        public bool Turned { get; private set; }
        /// <summary>The shader and every picture were found.</summary>
        public bool Ready { get; private set; }

        Material material;
        RenderTexture picture;
        Vector2 light = Rest, lean, wantLight = Rest, wantLean;
        float turn;
        float last;
        IVisualElementScheduledItem ticking;

        public CardView(Sample card)
        {
            Card = card;
            focusable = true;
            tooltip = "Click to turn it over";
            AddToClassList("card-view");
            RegisterCallback<PointerMoveEvent>(e => { var r = contentRect; if (r.width > 0) Point(new Vector2((e.localPosition.x / r.width - 0.5f) * CanvasWidth + 0.5f, (e.localPosition.y / r.height - 0.5f) * CanvasHeight / 1.4f + 0.5f)); });
            RegisterCallback<PointerLeaveEvent>(e => Leave());
            RegisterCallback<ClickEvent>(e => Turn());
            RegisterCallback<NavigationSubmitEvent>(e => Turn());
            RegisterCallback<DetachFromPanelEvent>(e => Release());
            Load();
        }

        void Load()
        {
            var shader = Resources.Load<Shader>("Cards/Card");
            if (shader == null) { Debug.LogWarning("[CivSim viewer] no card shader"); return; }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            Ready = Put("_Front", Card.Front) & Put("_Back", Card.Back);
            if (Card.Over != null) Ready &= Put("_Over", Card.Over);
            if (Card.Effect == Effect.Depth) for (int i = 1; i <= 6; i++) Ready &= Put("_L" + i, "layer" + i);
            material.SetInt("_Effect", (int)Card.Effect);
            material.SetVector("_Canvas", new Vector4(CanvasWidth, CanvasHeight));
            picture = new RenderTexture(PixelsWide, Mathf.RoundToInt(PixelsWide * CanvasHeight / CanvasWidth), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Kleio card " + Card.Name, hideFlags = HideFlags.HideAndDontSave };
            style.backgroundImage = Background.FromRenderTexture(picture);
            Draw();
        }

        bool Put(string slot, string name)
        {
            var t = Resources.Load<Texture2D>("Cards/" + name);
            if (t != null) material.SetTexture(slot, t);
            return t != null;
        }

        void Release()
        {
            if (ticking != null) ticking.Pause();
            style.backgroundImage = StyleKeyword.None;
            if (picture != null) { picture.Release(); UnityEngine.Object.DestroyImmediate(picture); picture = null; }
            if (material != null) { UnityEngine.Object.DestroyImmediate(material); material = null; }
            Ready = false;
        }

        /// <summary>The pointer is here over the card, 0 to 1 from its top left: the light goes there and that corner leans away.</summary>
        public void Point(Vector2 at)
        {
            wantLight = new Vector2(Mathf.Clamp01(at.x), Mathf.Clamp01(at.y));
            wantLean = new Vector2((wantLight.y - 0.5f) * 2 * MaxTiltX, (wantLight.x - 0.5f) * 2 * MaxTiltY);
            Wake();
        }

        public void Leave() { wantLight = Rest; wantLean = Vector2.zero; Wake(); }

        public void Turn() { Turned = !Turned; Wake(); }

        void Wake()
        {
            if (ticking == null) ticking = schedule.Execute(Tick).Every(0);
            else if (!ticking.isActive) ticking.Resume();
            else return;
            last = Time.realtimeSinceStartup;
        }

        void Tick()
        {
            float now = Time.realtimeSinceStartup, dt = Mathf.Min(0.05f, now - last);
            last = now;
            if (Step(dt)) ticking.Pause();
            Draw();
        }

        /// <summary>Move toward where the card should be. True once it is there.</summary>
        bool Step(float dt)
        {
            float k = 1 - Mathf.Exp(-dt * 11), want = Turned ? Mathf.PI : 0;
            light = Vector2.Lerp(light, wantLight, k); lean = Vector2.Lerp(lean, wantLean, k); turn = Mathf.Lerp(turn, want, 1 - Mathf.Exp(-dt * 8));
            if ((light - wantLight).sqrMagnitude > 1e-6f || (lean - wantLean).sqrMagnitude > 1e-6f || Mathf.Abs(turn - want) > 2e-3f) return false;
            Settle();
            return true;
        }

        /// <summary>Be there at once (the pictures and the check).</summary>
        public void Settle() { light = wantLight; lean = wantLean; turn = Turned ? Mathf.PI : 0; }

        public void Draw()
        {
            if (material == null || picture == null) return;
            material.SetVector("_Light", light);
            material.SetVector("_Turn", new Vector4(lean.x, lean.y, turn));
            var was = RenderTexture.active;
            Graphics.Blit(null, picture, material);
            RenderTexture.active = was;
            MarkDirtyRepaint();
        }

        /// <summary>The card's texture (CardShots).</summary>
        public RenderTexture Picture { get { return picture; } }
    }
}
