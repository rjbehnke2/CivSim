using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>The settings page (skin, sound and motion), opened from the start and pause menus, the M key, and the panels' own motion:
    /// what opens fades and slides in, unless motion is off.</summary>
    public sealed partial class ViewerUI
    {
        VisualElement settingsLayer;
        Slider musicSlider, soundsSlider;
        Toggle motionToggle;

        public bool SettingsShown { get { return settingsLayer != null && !settingsLayer.ClassListContains("hidden"); } }
        public float MusicSetting { get { return musicSlider.value; } set { musicSlider.value = value; ApplySettings(); } }
        public float SoundsSetting { get { return soundsSlider.value; } set { soundsSlider.value = value; ApplySettings(); } }
        public bool MotionSetting { get { return motionToggle.value; } set { motionToggle.value = value; ApplySettings(); } }

        void InitSound()
        {
            settingsLayer = new VisualElement { name = "settingsLayer" };
            settingsLayer.AddToClassList("pause-layer"); settingsLayer.AddToClassList("hidden");
            var box = new VisualElement(); box.AddToClassList("pause-box"); settingsLayer.Add(box);
            Label Say(string text, string cls) { var l = new Label(text); l.AddToClassList(cls); box.Add(l); return l; }
            Say("Settings", "menu-heading");
            AddSkinPicker(box); // Skins/ViewerUISkin.cs
            Slider Volume(string label, float v)
            {
                var s = new Slider(label, 0, 1) { value = v }; s.AddToClassList("volume-slider"); box.Add(s);
                s.RegisterValueChangedCallback(_ => ApplySettings());
                return s;
            }
            musicSlider = Volume("Music", SoundSettings.Music);
            soundsSlider = Volume("Sounds", SoundSettings.Sounds);
            soundsSlider.RegisterCallback<PointerCaptureOutEvent>(_ => { if (app.Sound != null) app.Sound.Play(Cue.Faith, 0.6f); }); // let go: hear it
            motionToggle = new Toggle("Motion") { value = SoundSettings.Motion }; motionToggle.AddToClassList("volume-slider"); box.Add(motionToggle);
            motionToggle.RegisterValueChangedCallback(_ => ApplySettings());
            Say("Motion is the rings that mark events, the lights on the trade routes and the way panels slide. Press M at any time to turn all sound off or on.", "menu-hint");
            var back = new Button(HideSettings) { text = "Done" }; back.AddToClassList("menu-button"); back.AddToClassList("primary"); box.Add(back);
            viewerRoot.Add(settingsLayer);
            On("menuSoundButton", ShowSettings);
            On("pauseSoundButton", ShowSettings);
            foreach (var e in new[] { bookPanel, inspector, outcomeBanner, hintBar, searchResults, settingsLayer, pauseLayer }) e.AddToClassList("appear");
            root.RegisterCallback<ClickEvent>(e =>
            {
                var ve = e.target as VisualElement;
                if (app.Sound != null && ve != null && (ve is Button || ve.GetFirstAncestorOfType<Button>() != null)) app.Sound.Play(Cue.Click);
            }, TrickleDown.TrickleDown);
            ApplySettings();
        }

        public void ShowSettings()
        {
            musicSlider.SetValueWithoutNotify(SoundSettings.Music);
            soundsSlider.SetValueWithoutNotify(SoundSettings.Sounds);
            motionToggle.SetValueWithoutNotify(SoundSettings.Motion);
            settingsLayer.RemoveFromClassList("hidden");
            settingsLayer.BringToFront();
            viewerRoot.AddToClassList("settings-open"); // the pause menu steps aside
            Appear(settingsLayer);
        }

        public void HideSettings() { settingsLayer.AddToClassList("hidden"); viewerRoot.RemoveFromClassList("settings-open"); SoundSettings.Save(); }

        void ApplySettings()
        {
            if (musicSlider.value != SoundSettings.Music) { SoundSettings.Music = musicSlider.value; SoundSettings.Muted = false; }
            if (soundsSlider.value != SoundSettings.Sounds) { SoundSettings.Sounds = soundsSlider.value; SoundSettings.Muted = false; }
            if (motionToggle.value != SoundSettings.Motion) SoundSettings.Motion = motionToggle.value;
            viewerRoot.EnableInClassList("still", !SoundSettings.Motion);
            app.ApplyMotion();
        }

        /// <summary>M, when not typing: all sound off, or on again.</summary>
        public bool SoundKey(KeyCode key, bool typing)
        {
            if (key != KeyCode.M || typing) return false;
            SoundSettings.Muted = !SoundSettings.Muted;
            return true;
        }

        /// <summary>Let an element that has just been shown fade and slide in.</summary>
        void Appear(VisualElement e)
        {
            if (e == null || e.panel == null || !SoundSettings.Motion) return;
            e.AddToClassList("entering");
            e.schedule.Execute(() => e.RemoveFromClassList("entering")).StartingIn(20);
        }
    }
}
