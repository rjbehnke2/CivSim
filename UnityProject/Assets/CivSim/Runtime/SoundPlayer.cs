using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Plays SoundSynth's sounds. They are computed on workers when the app starts: the cues first, in
    /// a moment, then the music, which fades in once ready.
    /// Two loops run together, the calm one and the troubled one, whose volume follows Trouble. Cues are spaced out
    /// (Gap apart, SameGap for the same one), so a busy year is not a clatter.
    /// </summary>
    public sealed class SoundPlayer : MonoBehaviour
    {
        public const float Gap = 0.6f, SameGap = 3f;
        const float MusicLevel = 0.5f, TroubleLevel = 0.45f, CueLevel = 0.6f;

        /// <summary>0 to 1: how much of the troubled layer is heard.</summary>
        public float Trouble;
        /// <summary>The pause menu is open: the music steps back.</summary>
        public bool Ducked;
        public bool Ready { get; private set; }
        public bool MusicPlaying { get { return calm != null && calm.isPlaying && calm.volume > 0.001f; } }
        public float TroubleVolume { get { return troubled != null ? troubled.volume : 0; } }
        /// <summary>How often each cue was played.</summary>
        public readonly int[] Played = new int[Enum.GetValues(typeof(Cue)).Length];

        Task<List<float[]>> making;
        Task<float[][]> composing;
        AudioSource calm, troubled;
        readonly List<AudioSource> voices = new List<AudioSource>();
        readonly Dictionary<Cue, AudioClip> clips = new Dictionary<Cue, AudioClip>();
        readonly Dictionary<Cue, float> lastOf = new Dictionary<Cue, float>();
        float last = -10, fade, trouble, duck = 1;
        int next;

        void Start()
        {
            if (FindAnyObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
            making = Task.Run(() =>
            {
                var made = new List<float[]>();
                foreach (Cue c in Enum.GetValues(typeof(Cue))) made.Add(SoundSynth.Cue(c));
                return made;
            });
            composing = Task.WhenAll(Task.Run(() => SoundSynth.Music()), Task.Run(() => SoundSynth.Tension()));
        }

        void TakeSounds()
        {
            var task = making; making = null;
            if (task.IsFaulted) { Debug.LogWarning("[CivSim viewer] no sound: " + task.Exception.InnerException.Message); return; }
            int i = 0;
            foreach (Cue c in Enum.GetValues(typeof(Cue))) clips[c] = Clip("Kleio " + c, task.Result[i++], 1, SoundSynth.CueRate);
            for (int v = 0; v < 6; v++) voices.Add(Source());
            Ready = true;
        }

        void TakeMusic()
        {
            var task = composing; composing = null;
            if (task.IsFaulted) { Debug.LogWarning("[CivSim viewer] no music: " + task.Exception.InnerException.Message); return; }
            calm = Loop("Kleio music", task.Result[0]);
            troubled = Loop("Kleio trouble", task.Result[1]);
            double at = AudioSettings.dspTime + 0.1; // both on the same sample
            calm.PlayScheduled(at); troubled.PlayScheduled(at);
            Debug.Log("[CivSim viewer] music ready " + Time.realtimeSinceStartup.ToString("0.0") + " s after the start");
        }

        static AudioClip Clip(string name, float[] data, int channels, int rate)
        {
            var c = AudioClip.Create(name, data.Length / channels, channels, rate, false);
            c.SetData(data, 0);
            return c;
        }

        AudioSource Source()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0;
            return s;
        }

        AudioSource Loop(string name, float[] data)
        {
            var s = Source();
            s.clip = Clip(name, data, 2, SoundSynth.MusicRate);
            s.loop = true; s.volume = 0;
            return s;
        }

        void Update()
        {
            if (making != null && making.IsCompleted) TakeSounds();
            if (composing != null && composing.IsCompleted) TakeMusic();
            if (calm == null) return;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            fade = Mathf.MoveTowards(fade, SoundSettings.Muted ? 0 : 1, dt / (SoundSettings.Muted ? 0.3f : 2.5f));
            duck = Mathf.MoveTowards(duck, Ducked ? 0.45f : 1, dt / 0.6f);
            trouble = Mathf.MoveTowards(trouble, Trouble, dt / 5f);
            float v = SoundSettings.Music * fade * duck;
            calm.volume = v * MusicLevel;
            troubled.volume = v * TroubleLevel * trouble;
        }

        /// <summary>Play a cue at this strength (0 to 1), from the left (-1) to the right (1). World cues keep their distance
        /// from each other; the player's own (Hand, Won, Lost, Click) always sound. False if it was held back.</summary>
        public bool Play(Cue c, float weight = 1, float pan = 0)
        {
            if (!Ready || SoundSettings.Muted || SoundSettings.Sounds <= 0) return false;
            float now = Time.unscaledTime;
            if (c < Cue.Hand)
            {
                if (now - last < Gap || lastOf.TryGetValue(c, out float at) && now - at < SameGap) return false;
                last = now; lastOf[c] = now;
            }
            var s = voices[next]; next = (next + 1) % voices.Count;
            s.clip = clips[c];
            s.volume = SoundSettings.Sounds * CueLevel * Mathf.Lerp(0.45f, 1, weight);
            s.panStereo = Mathf.Clamp(pan, -0.7f, 0.7f);
            s.Play();
            Played[(int)c]++;
            return true;
        }
    }
}
