#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using ARNavB9V2.UI;
using Game.Features.Home;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Foundation.UI.EditorTools
{
    /// <summary>
    /// Renders the app's own AR page + navigation HUD (the prefabs the phone shows) for each step of an indoor route
    /// simulation, so the simulated walk-through can carry the real UI. Each state is rendered over black and over
    /// white; the pair gives exact colours and transparency. The minimap is drawn magenta so the video can put the
    /// simulated minimap in its place.
    /// Reads Recordings/IndoorSim_&lt;room&gt;/meta.csv (from Tools/ARNav/Render Indoor Route Simulation) and writes
    /// hud/hud_&lt;remaining&gt;_b.png and _w.png (plus hud_arrived_*) next to it.
    /// </summary>
    public static class UiCanvasSimulationHudRenderer
    {
        private const float FrameHeight = 815.3f; // 375-wide frame with the iPhone screen's aspect (1206 x 2622)
        private const int Scale = 3;
        private const float MetresPerStep = 0.7f;

        [MenuItem("Tools/UI Canvas/Render Simulation HUD Overlays (latest IndoorSim)")]
        public static void RenderLatest()
        {
            string recordings = Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, "Recordings");
            DirectoryInfo latest = Directory.Exists(recordings)
                ? new DirectoryInfo(recordings).GetDirectories("IndoorSim_*").OrderByDescending(d => d.LastWriteTimeUtc).FirstOrDefault()
                : null;
            if (latest == null || !File.Exists(Path.Combine(latest.FullName, "meta.csv")))
            {
                EditorUtility.DisplayDialog("Simulation HUD", "Run Tools/ARNav/Render Indoor Route Simulation first.", "OK");
                return;
            }

            RenderFor(latest.FullName);
        }

        public static void RenderFor(string simulationFolder)
        {
            string room = Path.GetFileName(simulationFolder).Substring("IndoorSim_".Length);
            var remaining = new SortedSet<string>(StringComparer.Ordinal);
            float total = 0f;
            foreach (string line in File.ReadLines(Path.Combine(simulationFolder, "meta.csv")).Skip(1))
            {
                string[] cells = line.Split(',');
                if (cells.Length < 4)
                    continue;
                remaining.Add(Key(float.Parse(cells[2], CultureInfo.InvariantCulture)));
                total = float.Parse(cells[3], CultureInfo.InvariantCulture);
            }

            string output = Path.Combine(simulationFolder, "hud");
            Directory.CreateDirectory(output);
            var magenta = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            magenta.SetPixels(Enumerable.Repeat(new Color(1f, 0f, 1f, 1f), 16).ToArray());
            magenta.Apply();
            try
            {
                int index = 0;
                foreach (string key in remaining)
                {
                    float metres = float.Parse(key, CultureInfo.InvariantCulture);
                    if (EditorUtility.DisplayCancelableProgressBar("Simulation HUD", $"{room}: còn {key} m", index++ / (float)remaining.Count))
                        break;
                    if (metres <= 0.6f)
                        continue;
                    int steps = Mathf.RoundToInt((total - metres) / MetresPerStep);
                    RenderPair(Navigating(room, metres, steps, magenta), Path.Combine(output, "hud_" + key));
                }

                RenderPair(Arrived(room, magenta), Path.Combine(output, "hud_arrived"));
                Debug.Log($"[Simulation HUD] {remaining.Count + 1} HUD states for {room} in {output}");
                if (!Application.isBatchMode)
                    EditorUtility.RevealInFinder(output);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                ArNavigationBridge.Reset();
                UnityEngine.Object.DestroyImmediate(magenta);
            }
        }

        public static string Key(float remainingMetres) =>
            (Mathf.Round(remainingMetres * 10f) / 10f).ToString("0.0", CultureInfo.InvariantCulture);

        private static SimulatedModel Navigating(string room, float metres, int steps, Texture minimap)
        {
            var model = new SimulatedModel(room, minimap);
            B9NavigationHudState s = model.State;
            string distance = metres.ToString("0.0", CultureInfo.GetCultureInfo("vi-VN"));
            s.Status = $"Đi theo mũi tên tới {room}";
            s.Detail = $"Trong B9 · F1 · còn {distance} m · VPS đã căn chỉnh · {steps} bước · AR";
            s.Summary = $"Đang dẫn đường bên trong tới {room}";
            return model;
        }

        private static SimulatedModel Arrived(string room, Texture minimap)
        {
            var model = new SimulatedModel(room, minimap);
            B9NavigationHudState s = model.State;
            s.Arrived = true;
            s.Status = $"Đã đến {room}";
            s.Detail = "Trong B9 · F1 · đã tới điểm đích · VPS đã căn chỉnh";
            s.Summary = $"Hoàn thành tuyến tới {room}";
            return model;
        }

        private static void RenderPair(SimulatedModel model, string pathWithoutSuffix)
        {
            RenderHud(model, Color.black, pathWithoutSuffix + "_b.png");
            RenderHud(model, Color.white, pathWithoutSuffix + "_w.png");
        }

        /// <summary>The AR page and the HUD as the app stacks them (see UiCanvasPreviewRenderer's shell previews).</summary>
        private static void RenderHud(SimulatedModel model, Color background, string file)
        {
            var hudPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiCanvasPaths.ScreenPrefab(UiCanvasNavigationHudBuilder.HudName));
            var arPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiCanvasPaths.ScreenPrefab(UiCanvasHomeBuilder.ArHudName));
            if (hudPrefab == null || arPrefab == null)
                throw new InvalidOperationException("Run the UI Canvas builders first (HUD or AR page prefab missing).");

            Vector2 frame = new Vector2(UiTheme.ReferenceResolution.x, FrameHeight);
            Scene preview = EditorSceneManager.NewPreviewScene();
            RenderTexture target = RenderTexture.GetTemporary(Mathf.RoundToInt(frame.x * Scale), Mathf.RoundToInt(frame.y * Scale), 24);
            try
            {
                var cameraGo = new GameObject("HudCamera", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraGo, preview);
                var camera = cameraGo.GetComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = frame.y * 0.5f;
                camera.transform.position = new Vector3(0f, 0f, -10f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = background;
                camera.targetTexture = target;
                camera.scene = preview;

                var canvasGo = new GameObject("HudCanvas", typeof(RectTransform), typeof(Canvas));
                SceneManager.MoveGameObjectToScene(canvasGo, preview);
                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                var canvasRect = (RectTransform)canvasGo.transform;
                canvasRect.sizeDelta = frame;
                canvasRect.position = Vector3.zero;

                ArNavigationBridge.Reset();
                var hud = (GameObject)PrefabUtility.InstantiatePrefab(hudPrefab, canvasGo.transform);
                var arPage = (GameObject)PrefabUtility.InstantiatePrefab(arPrefab, canvasGo.transform);
                WakeAll(arPage);
                arPage.GetComponent<ArHudUI>().Show();
                UiCanvasPreviewRenderer.FitNestedCanvas(hud);
                WakeAll(hud);
                hud.GetComponent<NavigationHudUI>().Bind(model);

                foreach (TMP_Text text in canvasGo.GetComponentsInChildren<TMP_Text>(true))
                    text.ForceMeshUpdate();
                for (int pass = 0; pass < 2; pass++)
                {
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                }

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                RenderTexture.active = previous;
                File.WriteAllBytes(file, image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(target);
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static void WakeAll(GameObject root)
        {
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && behaviour.GetType().Namespace != null && behaviour.GetType().Namespace.StartsWith("Game."))
                {
                    MethodInfo awake = behaviour.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    awake?.Invoke(behaviour, null);
                }
            }
        }

        /// <summary>The HUD's model with the texts the app shows while guiding inside B9.</summary>
        private sealed class SimulatedModel : IB9NavigationHudModel
        {
            private readonly string[] choices;

            public SimulatedModel(string room, Texture minimap)
            {
                choices = new[] { $"[Trong] B9 · {room}" };
                SelectedDestination = choices[0];
                MinimapTexture = minimap;
                State.HarmonyProfile = "HARMONY V5 · Full HARMONY";
                State.ActiveVersionCode = "V5";
                State.StartVisible = false;
                State.CancelVisible = true;
                State.ExitVisible = true;
                State.ActiveDestination = room;
            }

            public B9NavigationHudState State { get; } = new B9NavigationHudState();
            public IReadOnlyList<string> DestinationChoices => choices;
            public string SelectedDestination { get; }
            public IReadOnlyList<string> HarmonyVersionCodes => new[] { "V5" };
            public Texture MinimapTexture { get; }

            public event Action Changed { add { } remove { } }

            public void SelectDestination(string choice) { }
            public void StartNavigation() { }
            public void CancelNavigation() { }
            public void ExitBuilding() { }
            public void RetryVps() { }
            public void ToggleMinimap() { }
            public void SelectHarmonyVersion(string versionCode) { }
            public void AddResearchMarker() { }
            public void ToggleTrial() { }
            public void ExportLogs() { }
        }
    }
}
#endif
