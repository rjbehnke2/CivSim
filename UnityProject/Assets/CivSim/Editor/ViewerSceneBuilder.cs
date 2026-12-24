using System;
using System.Linq;
using CivSim.Viewer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Editor
{
    /// <summary>
    /// Builds Assets/CivSim/Scenes/Viewer.unity (and its PanelSettings and sprite material) from code, so the scene is
    /// reproducible. Menu: CivSim > Build Viewer Scene. Batch: -executeMethod CivSim.Editor.ViewerSceneBuilder.RunBatch
    /// </summary>
    public static class ViewerSceneBuilder
    {
        public const string ScenePath = "Assets/CivSim/Scenes/Viewer.unity";
        public const string UxmlPath = "Assets/CivSim/UI/Viewer.uxml";
        public const string ThemePath = "Assets/CivSim/UI/ViewerTheme.tss";
        public const string PanelSettingsPath = "Assets/CivSim/UI/ViewerPanelSettings.asset";
        public const string SpriteMaterialPath = "Assets/CivSim/UI/MapSprite.mat";
        const string SpriteShader = "Universal Render Pipeline/2D/Sprite-Unlit-Default";

        [MenuItem("CivSim/Build Viewer Scene")]
        public static void BuildMenu()
        {
            Build();
            EditorUtility.DisplayDialog("CivSim viewer", "Built " + ScenePath, "OK");
        }

        public static void RunBatch()
        {
            bool ok;
            try { Build(); ok = true; }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>
        /// Batch: build a macOS player of the viewer scene to the path after -civsimBuildPath (for the screenshot check:
        /// run it with -civsimCapture shot.png).
        /// </summary>
        public static void BuildPlayerBatch()
        {
            bool ok;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-civsimBuildPath");
                if (i < 0 || i + 1 >= args.Length) throw new ArgumentException("pass -civsimBuildPath <path/CivSimViewer.app>");
                // Build for this machine's CPU (the default is Apple silicon, which an Intel Mac cannot run).
                UnityEditor.OSXStandalone.UserBuildSettings.architecture =
                    System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64
                        ? UnityEditor.Build.OSArchitecture.x64 : UnityEditor.Build.OSArchitecture.ARM64;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = args[i + 1],
                    target = BuildTarget.StandaloneOSX,
                    options = BuildOptions.None,
                });
                Debug.Log("[CivSim] viewer player build: " + report.summary.result + ", " + report.summary.totalErrors + " errors, " + args[i + 1]);
                ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void Build()
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null) throw new InvalidOperationException("Missing " + UxmlPath);
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme == null) throw new InvalidOperationException("Missing " + ThemePath);

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelSettingsPath);
            }
            panel.themeStyleSheet = theme;
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1600, 900);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            EditorUtility.SetDirty(panel);

            var material = AssetDatabase.LoadAssetAtPath<Material>(SpriteMaterialPath);
            if (material == null)
            {
                var shader = Shader.Find(SpriteShader);
                if (shader != null)
                {
                    material = new Material(shader) { name = "MapSprite" };
                    AssetDatabase.CreateAsset(material, SpriteMaterialPath);
                }
                else Debug.LogWarning("[CivSim] shader '" + SpriteShader + "' not found; map sprites use the default sprite material");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Map Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 6;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.063f, 0.16f);
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 100f;
            camGo.transform.position = new Vector3(4, 4, -10);

            var viewer = new GameObject("Viewer");
            var doc = viewer.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = uxml;

            var mapGo = new GameObject("Map");
            mapGo.transform.SetParent(viewer.transform, false);
            var map = mapGo.AddComponent<MapView>();
            map.MapCamera = cam;
            map.SpriteMaterial = material;

            var app = viewer.AddComponent<ViewerApp>();
            app.Document = doc;
            app.Map = map;
            app.StartSeed = 1;

            EditorSceneManager.SaveScene(scene, ScenePath);

            // The viewer is the first scene in builds; keep the others.
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[CivSim] built viewer scene " + ScenePath + " (panel settings " + PanelSettingsPath + ", sprite material "
                + (material != null ? SpriteMaterialPath : "default") + ")");
        }
    }
}
