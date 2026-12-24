using System;
using System.Collections.Generic;
using CivSim.Core.Simulation;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// What moves on the map between refreshes, all of it scenery over the state Refresh draws: the skin's own motion
    /// (MapSkin.Animate), events send out rings ("Pulses"), small lights travel the busier trade routes while time
    /// runs ("Motes"), the selection ring settles on a town, and the camera glides when the free space changes. With
    /// Motion off everything stands still and only the world's own changes show.
    /// </summary>
    public sealed partial class MapView
    {
        public const int MaxPulses = 48, MaxMotes = 22;
        const float MoteSize = 0.055f, MoteSpeed = 0.55f;

        /// <summary>Set by the app from the player's setting; off by default (the editor check reads the map at once).</summary>
        public bool Motion;

        sealed class Pulsing { public SpriteRenderer Ring; public float Age, Life, Size; public Color Color; }
        sealed class Mote { public SpriteRenderer Light; public int Edge = -1; public bool Back; public float At; }

        readonly List<Pulsing> pulses = new List<Pulsing>();
        readonly List<Mote> motes = new List<Mote>();
        readonly List<int> busy = new List<int>();
        readonly System.Random moteRandom = new System.Random(3); // scenery: never the world's own randomness
        Transform pulseRoot, moteRoot;
        Sprite pulseSprite;
        float clock, busyAge = 99, settle = 1, selectionSize;
        float camSize, camWantSize;
        Vector2 camOff, camWantOff;
        bool camSet;

        public int LivePulses { get { int n = 0; foreach (var p in pulses) if (p.Life > 0) n++; return n; } }
        public int LiveMotes { get { int n = 0; foreach (var m in motes) if (m.Edge >= 0) n++; return n; } }
        public bool CameraGliding { get; private set; }

        void BuildMotionLayers(World w)
        {
            DestroyChild(pulseRoot); DestroyChild(moteRoot);
            pulses.Clear(); motes.Clear(); busy.Clear(); busyAge = 99;
            camSet = false; // a new map is fitted at once
            pulseRoot = NewChild("Pulses", transform).transform;
            moteRoot = NewChild("Motes", transform).transform;
        }

        /// <summary>Send a ring out from a site (0: from the middle, over the whole map), after a delay in seconds.</summary>
        public void Pulse(int siteId, Color color, float weight, float delay = 0)
        {
            if (!Motion || pulseRoot == null || siteId < 0 || siteId > discs.Length) return;
            Pulsing p = null;
            foreach (var q in pulses) if (q.Life <= 0) { p = q; break; }
            if (p == null)
            {
                if (pulses.Count >= MaxPulses) return;
                p = new Pulsing { Ring = NewSprite("Pulse", pulseRoot, pulseSprite, 1) };
                pulses.Add(p);
            }
            p.Ring.transform.localPosition = siteId > 0 ? discs[siteId - 1].transform.localPosition : new Vector3(side * 0.5f, side * 0.5f, 0);
            p.Size = siteId > 0 ? Mathf.Lerp(0.9f, 2.4f, weight) : side * 1.5f;
            p.Life = siteId > 0 ? Mathf.Lerp(1.1f, 2.2f, weight) : 3.5f;
            p.Color = new Color(color.r, color.g, color.b, siteId > 0 ? Mathf.Lerp(0.3f, 0.7f, weight) : 0.16f);
            p.Age = -delay;
            p.Ring.gameObject.SetActive(false);
        }

        /// <summary>Every town answers in turn, outward from a site: a goal won.</summary>
        public void Ripple(World w, int fromSite, Color color)
        {
            if (fromSite <= 0 || fromSite > discs.Length) fromSite = 1;
            var from = discs[fromSite - 1].transform.localPosition;
            foreach (var s in w.Settlements) if (s.Alive) Pulse(s.SiteId, color, 0.5f, 0.28f * Vector2.Distance(from, discs[s.SiteId - 1].transform.localPosition));
        }

        void WantSelection(Vector3 at, float size, bool shown)
        {
            if (shown && (!selection.gameObject.activeSelf || (selection.localPosition - at).sqrMagnitude > 1e-6f)) settle = 0;
            selection.gameObject.SetActive(shown);
            if (!shown) return;
            selection.localPosition = at;
            selectionSize = size;
            if (!Motion) settle = 1;
            float k = size * (1 + 0.9f * (1 - settle) * (1 - settle));
            selection.localScale = new Vector3(k, k, 1);
        }

        void WantCamera(float size, Vector2 off)
        {
            camWantSize = size; camWantOff = off;
            if (Motion && camSet) { CameraGliding = true; return; }
            camSet = true; CameraGliding = false;
            PlaceCamera(size, off);
        }

        /// <summary>Turning motion off: everything where it belongs, at once.</summary>
        public void StopMotion()
        {
            Motion = false;
            foreach (var p in pulses) { p.Life = 0; p.Ring.gameObject.SetActive(false); }
            foreach (var m in motes) { m.Edge = -1; m.Light.gameObject.SetActive(false); }
            if (look != null) look.Still();
            settle = 1;
            if (selection != null) selection.localScale = new Vector3(selectionSize, selectionSize, 1);
            if (camSet) { camSet = false; WantCamera(camWantSize, camWantOff); }
        }

        /// <summary>One frame. Lights travel only while the world's time runs.</summary>
        public void Animate(World w, float dt, bool playing)
        {
            if (!Motion || w == null || discs.Length != w.Sites.Count || pulseRoot == null) return;
            dt = Mathf.Min(dt, 0.1f);
            clock += dt;
            look.Animate(w, dt, clock, playing);
            foreach (var p in pulses)
            {
                if (p.Life <= 0) continue;
                p.Age += dt;
                float t = p.Age / p.Life;
                p.Ring.gameObject.SetActive(t >= 0 && t < 1);
                if (t >= 1) { p.Life = 0; continue; }
                if (t < 0) continue;
                float s = Mathf.Lerp(0.15f, p.Size, 1 - (1 - t) * (1 - t) * (1 - t));
                p.Ring.transform.localScale = new Vector3(s, s, 1);
                p.Ring.color = new Color(p.Color.r, p.Color.g, p.Color.b, p.Color.a * (1 - t) * (1 - t));
            }
            MoveMotes(w, dt, playing);
            if (settle < 1)
            {
                settle = Mathf.Min(1, settle + dt / 0.35f);
                float k = selectionSize * (1 + 0.9f * (1 - settle) * (1 - settle));
                selection.localScale = new Vector3(k, k, 1);
            }
            if (selection.gameObject.activeSelf) selection.localRotation = Quaternion.Euler(0, 0, clock * look.SelectionTurn);
            if (CameraGliding)
            {
                float g = 1 - Mathf.Exp(-11 * dt);
                camSize = Mathf.Lerp(camSize, camWantSize, g); camOff = Vector2.Lerp(camOff, camWantOff, g);
                if (Mathf.Abs(camSize - camWantSize) < 0.003f && (camOff - camWantOff).sqrMagnitude < 1e-5f) { camSize = camWantSize; camOff = camWantOff; CameraGliding = false; }
                PlaceCamera(camSize, camOff);
            }
        }

        void MoveMotes(World w, float dt, bool playing)
        {
            busyAge += dt;
            if (busyAge > 2) // the busier half of the routes, looked up now and then
            {
                busyAge = 0; busy.Clear();
                double max = 0;
                foreach (var r in w.Routes) max = Math.Max(max, r.Level);
                for (int i = 0; i < w.Routes.Count && i < w.Edges.Count; i++) if (max > 0 && w.Routes[i].Level > 0.08 * max) busy.Add(i);
            }
            int want = playing ? Math.Min(MaxMotes, busy.Count) : 0, live = LiveMotes;
            while (motes.Count < want) motes.Add(new Mote { Light = NewSprite("Mote", moteRoot, glowSprite, 1) });
            foreach (var m in motes)
            {
                if (m.Edge < 0)
                {
                    if (live >= want || moteRandom.NextDouble() > dt * 1.5) { m.Light.gameObject.SetActive(false); continue; }
                    m.Edge = busy[moteRandom.Next(busy.Count)]; m.Back = moteRandom.Next(2) == 0; m.At = 0; live++;
                }
                if (m.Edge >= w.Edges.Count) { m.Edge = -1; continue; }
                var e = w.Edges[m.Edge];
                Vector2 a = discs[(m.Back ? e.B : e.A) - 1].transform.localPosition, b = discs[(m.Back ? e.A : e.B) - 1].transform.localPosition;
                if (playing) m.At += dt * MoteSpeed / Mathf.Max(0.2f, Vector2.Distance(a, b));
                if (m.At >= 1) { m.Edge = -1; m.Light.gameObject.SetActive(false); continue; }
                m.Light.gameObject.SetActive(true);
                m.Light.transform.localPosition = Vector2.Lerp(a, b, m.At);
                m.Light.transform.localScale = new Vector3(MoteSize * 3, MoteSize * 3, 1);
                var light = Skins.Palette.Mote; light.a *= Mathf.Sin(Mathf.PI * m.At);
                m.Light.color = light;
            }
        }
    }
}
