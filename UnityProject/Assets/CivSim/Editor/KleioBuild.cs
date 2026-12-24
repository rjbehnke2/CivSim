using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CivSim.Editor
{
    /// <summary>
    /// M19: the Mac build of Kleio.
    ///
    /// Batch: <c>unity run UnityProject -- -nographics -executeMethod CivSim.Editor.KleioBuild.BuildMac [-kleioOut &lt;dir or .app&gt;] [-kleioName &lt;name&gt;]</c>
    /// applies the player settings (ApplySettings), builds a StandaloneOSX player of the Viewer scene to -kleioOut
    /// (default &lt;repo&gt;/Builds/Kleio.app, which git ignores), logs its size and the build time and exits 0, or 1 on
    /// failure. IL2CPP is used when the editor has the Mac IL2CPP player variations installed, else Mono.
    /// <c>-executeMethod CivSim.Editor.KleioBuild.ApplySettingsBatch</c> only applies and saves the settings.
    /// </summary>
    public static class KleioBuild
    {
        public const string ProductName = "Kleio", CompanyName = "Kleio", BundleId = "com.kleio.kleio", Version = "0.1.0", BuildNumber = "1";
        public const int Width = 1600, Height = 900;
        public static readonly string[] Scenes = { ViewerSceneBuilder.ScenePath };

        /// <summary>The repository root (above UnityProject).</summary>
        public static string RepoRoot { get { return Directory.GetParent(Directory.GetParent(Application.dataPath).FullName).FullName; } }
        public static string DefaultOut { get { return Path.Combine(RepoRoot, "Builds", ProductName + ".app"); } }

        /// <summary>True when the Mac player can be built with IL2CPP (its variations are installed with the module).</summary>
        public static bool Il2CppAvailable
        {
            get
            {
                string contents = EditorApplication.applicationContentsPath; // .../Unity.app/Contents
                foreach (var engines in new[]
                {
                    Path.Combine(contents, "PlaybackEngines", "MacStandaloneSupport"),
                    Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(contents)), "PlaybackEngines", "MacStandaloneSupport"),
                })
                {
                    string v = Path.Combine(engines, "Variations");
                    if (Directory.Exists(v) && Directory.GetDirectories(v).Any(d => Path.GetFileName(d).Contains("il2cpp"))) return true;
                }
                return false;
            }
        }

        /// <summary>Names, bundle id, version, a resizable 1600x900 window, the scripting backend and the build scene list.
        /// Saved to ProjectSettings.</summary>
        public static ScriptingImplementation ApplySettings()
        {
            var standalone = NamedBuildTarget.Standalone;
            PlayerSettings.productName = ProductName;
            PlayerSettings.companyName = CompanyName;
            PlayerSettings.SetApplicationIdentifier(standalone, BundleId);
            PlayerSettings.bundleVersion = Version;
            PlayerSettings.macOS.buildNumber = BuildNumber;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = Width;
            PlayerSettings.defaultScreenHeight = Height;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;
            QualitySettings.vSyncCount = 1; // never present unsynchronised (ViewerApp.PaceFrames, DESIGN 6.37)
            PlayerSettings.runInBackground = false;
            PlayerSettings.usePlayerLog = true;
            PlayerSettings.macRetinaSupport = true;
            var backend = Il2CppAvailable ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x;
            PlayerSettings.SetScriptingBackend(standalone, backend);
            EditorBuildSettings.scenes = Scenes.Select(s => new EditorBuildSettingsScene(s, true)).ToArray();
            // Save only the player settings: AssetDatabase.SaveAssets would also rewrite the URP assets Unity upgrades in memory.
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")) AssetDatabase.SaveAssetIfDirty(o);
            return backend;
        }

        public static void ApplySettingsBatch()
        {
            try { var b = ApplySettings(); Debug.Log("[Kleio build] settings applied (" + b + "): " + Describe()); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        [MenuItem("CivSim/Build Kleio for macOS")]
        public static void BuildMenu()
        {
            bool ok = Build(DefaultOut, out string summary);
            EditorUtility.DisplayDialog("Kleio build", summary, "OK");
            if (ok) EditorUtility.RevealInFinder(DefaultOut);
        }

        /// <summary>Batch entry: exits 0 when the player was built, 1 otherwise.</summary>
        public static void BuildMac()
        {
            bool ok;
            try { ok = Build(OutArg() ?? DefaultOut, out _); }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static bool Build(string output, out string summary)
        {
            if (!output.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) output = Path.Combine(output, ProductName + ".app");
            output = Path.GetFullPath(output);
            var backend = ApplySettings();
            Debug.Log("[Kleio build] " + Describe() + ", backend " + backend + ", to " + output);
            var watch = Stopwatch.StartNew();
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor.Build.OSArchitecture.x64ARM64;
            var options = new BuildPlayerOptions
            {
                scenes = Scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            // A test build under another name keeps its settings, saves and logs apart from the player's own. The project's
            // settings file is put back after.
            string name = Arg("-kleioName"), settings = Path.Combine(RepoRoot, "UnityProject", "ProjectSettings", "ProjectSettings.asset"), kept = File.ReadAllText(settings);
            if (name != null)
            {
                PlayerSettings.productName = PlayerSettings.companyName = name;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.kleio." + name.ToLowerInvariant());
            }
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (name != null) { ApplySettings(); File.WriteAllText(settings, kept); }
            var s = report.summary;
            double seconds = watch.Elapsed.TotalSeconds;
            if (s.result != BuildResult.Succeeded || !Directory.Exists(output))
            {
                summary = "Kleio build " + s.result + " after " + seconds.ToString("F0") + " s with " + s.totalErrors + " errors";
                Debug.LogError("[Kleio build] " + summary);
                return false;
            }
            long bytes = new DirectoryInfo(output).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            summary = "Kleio built: " + output + ", " + (bytes / (1024.0 * 1024.0)).ToString("F1") + " MB on disk, " + backend + ", in " + seconds.ToString("F0")
                + " s (Unity's report: " + s.totalTime.TotalSeconds.ToString("F0") + " s, " + s.totalWarnings + " warnings)";
            Debug.Log("[Kleio build] " + summary);
            return true;
        }

        static string Describe()
        {
            return PlayerSettings.productName + " " + PlayerSettings.bundleVersion + " (" + PlayerSettings.companyName + ", " + PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone)
                + "), " + PlayerSettings.fullScreenMode + " " + PlayerSettings.defaultScreenWidth + "x" + PlayerSettings.defaultScreenHeight + (PlayerSettings.resizableWindow ? " resizable" : "")
                + ", scenes [" + string.Join(", ", EditorBuildSettings.scenes.Select(x => x.path)) + "]";
        }

        static string OutArg() { return Arg("-kleioOut"); }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
