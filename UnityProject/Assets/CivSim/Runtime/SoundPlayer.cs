using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CivSim.Viewer
{
    /// <summary>
    /// Plays the sounds of the skin worn (SkinSounds). They are computed on workers when the app starts and when the skin
    /// changes: the cues first, in a moment, then the music, which fades in once ready. Only one skin's sounds are being
    /// made or kept at a time: on a change the old music fades out and its clips are destroyed, the old cues serve until
    /// the new ones are there, and a change during the making waits for it and is then the only one made.
    /// Two loops run together, the calm one and the troubled one, whose volume follows Trouble. Cues are spaced out
    /// (Gap apart, SameGap for the same one), so a busy year is not a clatter.
    /// </summary>
    public sealed class SoundPlayer : MonoBehaviour
    {
        public const float Gap = 0.6f, SameGap = 3f;
        const float LeaveSeconds = 0.8f;
        const int UploadSeconds = 4; // of music handed to Unity in one frame

        /// <summary>0 to 1: how much of the troubled layer is heard.</summary>
        public float Trouble;
        /// <summary>The pause menu is open: the music steps back.</summary>
        public bool Ducked;
        /// <summary>There are cues to play, the present skin's or for a moment still the last one's.</summary>
        public bool Ready { get { return clips.Count > 0; } }
        /// <summary>All the present skin's sounds are made and its music runs.</summary>
        public bool Settled { get { return next == null && making == null && composing == null && uploading == null && calm != null; } }
        public bool MusicPlaying { get { return calm != null && calm.isPlaying && calm.volume > 0.001f; } }
        public float TroubleVolume { get { return troubled != null ? troubled.volume : 0; } }
        /// <summary>How often each cue was played.</summary>
        public readonly int[] Played = new int[Enum.GetValues(typeof(Cue)).Length];

        SkinSounds sounds, next; // whose sounds these are, and whose come after
        Task<List<float[]>> making;
        Task<float[][]> composing;
        float[][] uploading;
        AudioClip[] loops;
        int uploaded;
        AudioSource calm, troubled;
        readonly List<AudioSource> voices = new List<AudioSource>();
        readonly Dictionary<Cue, AudioClip> clips = new Dictionary<Cue, AudioClip>();
        readonly Dictionary<Cue, float> lastOf = new Dictionary<Cue, float>();
        float last = -10, fade, trouble, duck = 1;
        int voice;

        /// <summary>Change to these sounds.</summary>
        public void Use(SkinSounds s) { next = s == sounds ? null : s; }

        void Awake()
        {
            for (int v = 0; v < 6; v++) voices.Add(Source());
        }

        void Start() { if (FindAnyObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>(); }

        void OnDestroy() { DropMusic(); DropCues(); }

        /// <summary>Begin on the next sounds, once nothing is being made and the old music is gone.</summary>
        void TakeNext()
        {
            if (making != null || composing != null) return;
            if (calm != null && fade > 0 && calm.isPlaying) return;
            DropMusic();
            var s = sounds = next; next = null;
            fade = 0;
            making = Task.Run(() =>
            {
                var made = new List<float[]>();
                foreach (Cue c in Enum.GetValues(typeof(Cue))) made.Add(s.Cue(c));
                return made;
            });
            composing = Task.WhenAll(Task.Run(() => s.Music()), Task.Run(() => s.Tension()));
        }

        void TakeCues()
        {
            var task = making; making = null;
            if (task.IsFaulted) { Debug.LogWarning("[CivSim viewer] no sound: " + task.Exception.InnerException.Message); return; }
            DropCues();
            int i = 0;
            foreach (Cue c in Enum.GetValues(typeof(Cue)))
            {
                var d = task.Result[i++];
                clips[c] = AudioClip.Create("Kleio " + c, d.Length, 1, SoundSynth.CueRate, false);
                clips[c].SetData(d, 0);
            }
        }

        void TakeMusic()
        {
            var task = composing; composing = null;
            if (task.IsFaulted) { Debug.LogWarning("[CivSim viewer] no music: " + task.Exception.InnerException.Message); return; }
            uploading = task.Result; uploaded = 0;
        }

        /// <summary>Hand Unity a few seconds of the loops; when they are whole, start both on the same sample.</summary>
        void Upload()
        {
            if (loops == null)
            {
                loops = new AudioClip[2];
                for (int k = 0; k < 2; k++) loops[k] = AudioClip.Create(k == 0 ? "Kleio music" : "Kleio trouble", uploading[k].Length / 2, 2, SoundSynth.MusicRate, false);
                return;
            }
            int total = uploading[0].Length / 2, n = Mathf.Min(UploadSeconds * SoundSynth.MusicRate, total - uploaded);
            var part = new float[n * 2];
            for (int k = 0; k < 2; k++) { Array.Copy(uploading[k], uploaded * 2, part, 0, n * 2); loops[k].SetData(part, uploaded); }
            uploaded += n;
            if (uploaded < total) return;
            uploading = null;
            calm = Loop(loops[0]); troubled = Loop(loops[1]);
            double at = AudioSettings.dspTime + 0.1;
            calm.PlayScheduled(at); troubled.PlayScheduled(at);
            Debug.Log("[CivSim viewer] music ready " + Time.realtimeSinceStartup.ToString("0.0") + " s after the start");
        }

        void DropMusic()
        {
            foreach (var s in new[] { calm, troubled }) if (s != null) { s.Stop(); s.clip = null; Destroy(s); }
            calm = troubled = null;
            if (loops != null) foreach (var c in loops) if (c != null) Destroy(c);
            loops = null; uploading = null;
        }

        void DropCues()
        {
            foreach (var v in voices) if (v != null) { v.Stop(); v.clip = null; }
            foreach (var c in clips.Values) Destroy(c);
            clips.Clear();
        }

        AudioSource Source()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0;
            return s;
        }

        AudioSource Loop(AudioClip clip)
        {
            var s = Source();
            s.clip = clip;
            s.loop = true; s.volume = 0;
            return s;
        }

        void Update()
        {
            if (making != null && making.IsCompleted) TakeCues();
            if (composing != null && composing.IsCompleted) TakeMusic();
            if (uploading != null && next == null) Upload();
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            bool leaving = next != null;
            if (calm != null)
            {
                fade = Mathf.MoveTowards(fade, SoundSettings.Muted || leaving ? 0 : 1, dt / (leaving ? LeaveSeconds : SoundSettings.Muted ? 0.3f : 2.5f));
                duck = Mathf.MoveTowards(duck, Ducked ? 0.45f : 1, dt / 0.6f);
                trouble = Mathf.MoveTowards(trouble, Trouble, dt / 5f);
                float v = SoundSettings.Music * fade * duck;
                calm.volume = v * sounds.MusicLevel;
                troubled.volume = v * sounds.TensionLevel * trouble;
            }
            if (leaving) TakeNext();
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
            var s = voices[voice]; voice = (voice + 1) % voices.Count;
            s.clip = clips[c];
            s.volume = SoundSettings.Sounds * sounds.CueLevel * Mathf.Lerp(0.45f, 1, weight);
            s.panStereo = Mathf.Clamp(pan, -0.7f, 0.7f);
            s.Play();
            Played[(int)c]++;
            return true;
        }
    }
}
