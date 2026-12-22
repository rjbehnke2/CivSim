using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CivSim.Core.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// The Player tab's Data pack section (M15): the pack in force (DataPack.Current, which the viewer keeps equal to
    /// the world's pack, ViewerApp.Pack) and its comment; a picker of the packs in the data folder (ViewerApp.PackFolder)
    /// and the player's packs folder (ViewerApp.UserPackFolder, M18: "Open my packs folder" makes it, with a template),
    /// and a path for any other file; "Use this pack" starts a new world of the current seed with it
    /// (ViewerApp.UsePackFile: DataPack.Apply, then World.Create with DataPack.Params), and "Built-in definitions"
    /// resets to the built-ins with a new world (ViewerApp.ResetPack). A pack that does not validate changes nothing and
    /// its errors are shown. Saves carry the pack in force (SaveGame.Of), and loading one installs its pack.
    /// </summary>
    public sealed partial class ViewerUI
    {
        /// <summary>Errors listed from a pack that does not validate.</summary>
        public const int PackErrorsShown = 6;

        DropdownField packDropdown;
        TextField packPathField;
        Button usePackButton, resetPackButton;
        Label packText;
        readonly List<string> packFiles = new List<string>();
        /// <summary>What the last pack action did ("" before any).</summary>
        public string PackStatus = "";

        // ---------- what the check reads ----------

        public string PackText { get { return packText.text; } }
        public IReadOnlyList<string> PackChoicePaths { get { return packFiles; } }
        public string PackPath { get { return packPathField.value; } set { packPathField.SetValueWithoutNotify(value); } }
        public bool PackButtonsEnabled { get { return usePackButton.enabledSelf && resetPackButton.enabledSelf; } }

        void InitDataPacks()
        {
            Section("Data pack");
            packDropdown = new DropdownField("Packs", new List<string>(), -1);
            packDropdown.AddToClassList("player-field");
            packDropdown.RegisterValueChangedCallback(_ => { int i = packDropdown.index; if (i >= 0 && i < packFiles.Count) PickPack(i); });
            playerScroll.Add(packDropdown);
            packPathField = new TextField("File");
            packPathField.AddToClassList("player-field");
            playerScroll.Add(packPathField);
            var row = new VisualElement(); row.AddToClassList("button-row");
            usePackButton = new Button(() => UsePack(packPathField.value, true)) { text = "Use this pack (new world)" };
            resetPackButton = new Button(() => ResetPack(true)) { text = "Built-in definitions (new world)" };
            foreach (var b in new[] { usePackButton, resetPackButton }) { b.AddToClassList("small-button"); row.Add(b); }
            playerScroll.Add(row);
            // M18: no file dialog in a built player; packs go in a folder of the player's own
            var folderRow = new VisualElement(); folderRow.AddToClassList("button-row");
            var openFolder = new Button(OpenPackFolder) { text = "Open my packs folder" };
            var refresh = new Button(RefreshPackChoices) { text = "Refresh the list" };
            foreach (var b in new[] { openFolder, refresh }) { b.AddToClassList("small-button"); folderRow.Add(b); }
            playerScroll.Add(folderRow);
            packText = Text("");
            RefreshPackChoices();
        }

        /// <summary>Make the player's packs folder (with a template of the built-ins) and open it in the system's file
        /// browser; packs put there show in the picker after "Refresh the list".</summary>
        public void OpenPackFolder()
        {
            string d = ViewerApp.EnsureUserPackFolder();
            PackStatus = "Your packs folder: " + d + ". Copy builtin-template.json, edit it, then Refresh the list.";
            RefreshPackChoices();
            RefreshDataPacks();
            if (!Application.isBatchMode) Application.OpenURL(new Uri(d).AbsoluteUri);
        }

        /// <summary>The picker's files: ViewerApp.PackFiles, by file name.</summary>
        public void RefreshPackChoices()
        {
            packFiles.Clear();
            packFiles.AddRange(ViewerApp.PackFiles());
            packDropdown.choices = packFiles.Select(Path.GetFileName).ToList();
            if (string.IsNullOrEmpty(packPathField.value) && packFiles.Count > 0)
            {
                int i = packFiles.FindIndex(f => Path.GetFileName(f) != "builtin.json");
                PickPack(i >= 0 ? i : 0);
            }
        }

        /// <summary>Pick the i-th file of the picker: its path goes into the File field.</summary>
        public void PickPack(int i)
        {
            if (i < 0 || i >= packFiles.Count) return;
            packDropdown.SetValueWithoutNotify(packDropdown.choices[i]);
            packPathField.SetValueWithoutNotify(packFiles[i]);
        }

        /// <summary>Start a new world of the current seed with the pack in this file; false (and nothing changes) if it
        /// can't be read, doesn't validate, or a world is being built.</summary>
        public bool UsePack(string path, bool async = false)
        {
            bool done = app.UsePackFile(path, app.Seed, out string why, async);
            PackStatus = done ? "Now using " + Path.GetFileName(path) + (async ? "; building a new world (seed " + app.Seed + ")." : "; a new world (seed " + app.Seed + ").")
                : "Not used: " + ShortErrors(why);
            RefreshDataPacks();
            return done;
        }

        /// <summary>Back to the built-in definitions with a new world of the current seed (false while a world is being built).</summary>
        public bool ResetPack(bool async = false)
        {
            bool done = app.ResetPack(app.Seed, async);
            PackStatus = done ? "Back to the built-in definitions; a new world (seed " + app.Seed + ")." : "Not now: a world is being built.";
            RefreshDataPacks();
            return done;
        }

        static string ShortErrors(string why)
        {
            if (string.IsNullOrEmpty(why)) return "no reason given";
            var parts = why.Split(new[] { "; " }, System.StringSplitOptions.None);
            return parts.Length <= PackErrorsShown ? why : string.Join("; ", parts.Take(PackErrorsShown)) + "; and " + (parts.Length - PackErrorsShown) + " more";
        }

        /// <summary>The pack in force: "Definitions: built in (no data pack)." or "Data pack in force (partial, on the
        /// built-in definitions), from example-mod.json: its comment".</summary>
        public static string PackLine(JsonValue pack, string file)
        {
            if (pack == null) return "Definitions: built in (no data pack).";
            var c = pack.Kind == JsonKind.Object ? pack.Get("comment") : null;
            string comment = c != null && c.Kind == JsonKind.String && !string.IsNullOrEmpty(c.Text) ? c.Text : "no comment";
            return "Data pack in force" + (DataPack.IsPartial(pack) ? " (partial, on the built-in definitions)" : "")
                + (string.IsNullOrEmpty(file) ? "" : ", from " + Path.GetFileName(file)) + ": " + comment;
        }

        void RefreshDataPacks()
        {
            if (packText == null) return;
            packText.text = (PackStatus.Length > 0 ? PackStatus + "\n" : "") + PackLine(DataPack.Current, app.PackFile);
            bool free = !app.Generating && !app.Clock.Stepping;
            usePackButton.SetEnabled(free);
            resetPackButton.SetEnabled(free);
        }
    }
}
