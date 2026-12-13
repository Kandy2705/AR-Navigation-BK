using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ARNavB9V2.Indoor;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Scene;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace ARNavB9V2.Editor
{
    /// <summary>
    /// Renders a walk-through of the indoor route as image frames: a virtual phone camera walks the B9 NavMesh from
    /// the indoor entrance to a room, with the app's own chevron route, over the B9 3D model. The frames go to
    /// Recordings/IndoorSim_&lt;room&gt;/ with a meta.csv (frame, remaining metres) for the video overlay.
    /// It is a simulation of the route data, not a recording of the phone: nothing here localizes.
    /// The scene is put back afterwards (model visibility, temporary objects); nothing is saved.
    /// </summary>
    public static class B9IndoorRouteSimulationRecorder
    {
        private const int Width = 720;
        private const int Height = 1560;
        private const int FramesPerSecond = 30;
        private const float WalkSpeed = 0.8f;
        private const float EyeHeight = 1.45f;
        private const float LookAheadMeters = 3f;
        private const float PitchDownDegrees = 12f;
        private const float StartHoldSeconds = 1.5f;
        private const float EndHoldSeconds = 2f;
        private const int MinimapSize = 512;

        [MenuItem("Tools/ARNav/Render Indoor Route Simulation (B9 entrance -> room)")]
        public static void RenderSelectedRoom()
        {
            var outdoorRoute = Object.FindFirstObjectByType<B9OutdoorRouteController>(FindObjectsInactive.Include);
            string room = outdoorRoute != null ? ReadString(outdoorRoute, "selectedRoomId") : string.Empty;
            Render(string.IsNullOrWhiteSpace(room) ? "B9-104" : room.Trim());
        }

        /// <summary>Batch entry: -executeMethod ...RenderFromCommandLine -room B9-104 (opens B9NavigationV2 first).</summary>
        public static void RenderFromCommandLine()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            string room = "B9-104";
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-room")
                    room = args[i + 1];
            }

            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/ARNavB9V2/Scenes/B9NavigationV2.unity");
            foreach (string each in room.Split(','))
                Render(each.Trim());
        }

        public static void Render(string roomId)
        {
            var foundation = Object.FindFirstObjectByType<B9SceneContext>(FindObjectsInactive.Include);
            if (foundation == null || foundation.ModelRoot == null || foundation.NavMeshSurface == null)
            {
                EditorUtility.DisplayDialog("Indoor simulation", "Open B9NavigationV2: no B9 scene context, model or NavMesh.", "OK");
                return;
            }

            B9RoomAnchor room = FindRoom(foundation, roomId);
            Transform entrance = foundation.IndoorEntranceAnchor;
            var indoorRoute = Object.FindFirstObjectByType<B9IndoorRouteController>(FindObjectsInactive.Include);
            var sceneRibbon = indoorRoute != null ? ReadObject(indoorRoute, "ribbonRenderer") as B9RouteRibbonRenderer : null;
            if (room == null || entrance == null || sceneRibbon == null)
            {
                EditorUtility.DisplayDialog("Indoor simulation",
                    $"Missing {(room == null ? "room " + roomId : entrance == null ? "indoor entrance" : "indoor route ribbon")}.", "OK");
                return;
            }

            bool modelWasActive = foundation.ModelRoot.gameObject.activeSelf;
            bool surfaceWasActive = foundation.NavMeshSurface.gameObject.activeSelf;
            GameObject cameraObject = null;
            GameObject minimapObject = null;
            RenderTexture minimapTarget = null;
            Texture2D minimapReadback = null;
            var markers = new List<(Transform marker, Vector3 position, Quaternion rotation, bool active)>();
            GameObject ribbonObject = null;
            RenderTexture target = null;
            Texture2D readback = null;
            try
            {
                foundation.ModelRoot.gameObject.SetActive(true);
                foundation.NavMeshSurface.gameObject.SetActive(true);
                NavMeshSurface surface = foundation.NavMeshSurface;
                if (surface.navMeshData == null)
                    throw new System.InvalidOperationException("The B9 NavMesh is not baked.");

                var filter = new NavMeshQueryFilter { agentTypeID = surface.agentTypeID, areaMask = NavMesh.AllAreas };
                bool startOnMesh = NavMesh.SamplePosition(entrance.position, out NavMeshHit startHit, 2f, filter);
                // Rooms without their own floor in the scan: walk to the closest NavMesh point on the room's level,
                // not to the ground below it.
                if (!TrySampleAtLevel(room.transform.position, 6f, filter, out NavMeshHit endHit))
                    throw new System.InvalidOperationException($"Room {roomId} is off the B9 NavMesh.");

                // The entrance may snap onto the outdoor campus mesh (or off any mesh), so pick the point closest
                // to the entrance from which the room is reachable.
                var path = new NavMeshPath();
                List<Vector3> corners = null;
                float best = float.MaxValue;
                for (float dx = -10f; dx <= 10f; dx += 0.75f)
                for (float dz = -10f; dz <= 10f; dz += 0.75f)
                {
                    Vector3 probe = new Vector3(entrance.position.x + dx, endHit.position.y, entrance.position.z + dz);
                    float distance = Flat(probe - entrance.position).magnitude;
                    if (distance >= best || !NavMesh.SamplePosition(probe, out NavMeshHit hit, 1.5f, filter))
                        continue;
                    if (NavMesh.CalculatePath(hit.position, endHit.position, filter, path)
                        && path.status == NavMeshPathStatus.PathComplete && path.corners.Length >= 2)
                    {
                        best = distance;
                        corners = new List<Vector3>(path.corners);
                    }
                }

                if (corners == null)
                    throw new System.InvalidOperationException(
                        $"No NavMesh path near the indoor entrance to {roomId} (entrance on mesh: {startOnMesh}).");

                Debug.Log($"[Indoor simulation] route {corners.Count} corners from {corners[0]} to {corners[corners.Count - 1]}");
                ribbonObject = Object.Instantiate(sceneRibbon.gameObject, sceneRibbon.transform.parent, false);
                ribbonObject.transform.SetLocalPositionAndRotation(sceneRibbon.transform.localPosition, sceneRibbon.transform.localRotation);
                ribbonObject.transform.localScale = sceneRibbon.transform.localScale;
                ribbonObject.hideFlags = HideFlags.DontSave;
                ribbonObject.SetActive(true);
                var ribbon = ribbonObject.GetComponent<B9RouteRibbonRenderer>();
                ribbon.SetPath(corners);

                Camera arCamera = foundation.ArCamera;
                cameraObject = new GameObject("Indoor Simulation Camera") { hideFlags = HideFlags.DontSave };
                var camera = cameraObject.AddComponent<Camera>();
                camera.fieldOfView = arCamera != null ? arCamera.fieldOfView : 63f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 200f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.16f, 0.17f, 0.2f);
                int minimapOnly = LayerMask.NameToLayer("MinimapOnly");
                camera.cullingMask = minimapOnly >= 0 ? ~(1 << minimapOnly) : ~0;
                camera.enabled = false;

                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                camera.targetTexture = target;
                readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

                // The minimap as the app draws it: north-up, 11 m half-size, map layer + minimap ribbon + markers.
                Bounds modelBounds = ModelBounds(foundation.ModelRoot);
                float markerHeight = modelBounds.max.y + 2f;
                int mapLayer = LayerMask.NameToLayer("MapPlane");
                minimapObject = new GameObject("Indoor Simulation Minimap Camera") { hideFlags = HideFlags.DontSave };
                var minimap = minimapObject.AddComponent<Camera>();
                minimap.orthographic = true;
                minimap.orthographicSize = 11f;
                minimap.clearFlags = CameraClearFlags.SolidColor;
                minimap.backgroundColor = new Color(0.035f, 0.055f, 0.08f, 1f);
                minimap.nearClipPlane = 0.01f;
                minimap.farClipPlane = 45f + modelBounds.size.y + 30f;
                minimap.cullingMask = (mapLayer >= 0 ? 1 << mapLayer : 0) | (minimapOnly >= 0 ? 1 << minimapOnly : 0);
                minimap.enabled = false;
                minimapTarget = new RenderTexture(MinimapSize, MinimapSize, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                minimap.targetTexture = minimapTarget;
                minimapReadback = new Texture2D(MinimapSize, MinimapSize, TextureFormat.RGB24, false);
                var minimapController = Object.FindFirstObjectByType<B9IndoorMinimapController>(FindObjectsInactive.Include);
                Transform userMarker = minimapController != null ? ReadObject(minimapController, "userMarker") as Transform : null;
                Transform destinationMarker = minimapController != null ? ReadObject(minimapController, "destinationMarker") as Transform : null;
                foreach (Transform marker in new[] { userMarker, destinationMarker })
                {
                    if (marker != null)
                    {
                        markers.Add((marker, marker.position, marker.rotation, marker.gameObject.activeSelf));
                        marker.gameObject.SetActive(true);
                    }
                }

                if (destinationMarker != null)
                    destinationMarker.position = new Vector3(corners[corners.Count - 1].x, markerHeight, corners[corners.Count - 1].z);

                string directory = Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, "Recordings", "IndoorSim_" + roomId);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
                Directory.CreateDirectory(directory);

                float length = PathLength(corners);
                float walkSeconds = length / WalkSpeed;
                int total = Mathf.CeilToInt((StartHoldSeconds + walkSeconds + EndHoldSeconds) * FramesPerSecond);
                var meta = new StringBuilder("frame,travelled_m,remaining_m,total_m\n");
                Vector3 smoothedLook = Flat(PointAt(corners, LookAheadMeters) - corners[0]).normalized;
                for (int frame = 0; frame < total; frame++)
                {
                    float t = frame / (float)FramesPerSecond;
                    float travelled = Mathf.Clamp((t - StartHoldSeconds) * WalkSpeed, 0f, length);
                    Vector3 ground = PointAt(corners, travelled);
                    Vector3 ahead = PointAt(corners, Mathf.Min(length, travelled + LookAheadMeters));
                    Vector3 wanted = Flat(ahead - ground);
                    if (wanted.sqrMagnitude < 0.01f)
                        wanted = smoothedLook;
                    smoothedLook = Vector3.Slerp(smoothedLook, wanted.normalized, 0.12f).normalized;
                    // A little step bob, as a phone held while walking.
                    float bob = travelled > 0f && travelled < length ? Mathf.Sin(t * 2f * Mathf.PI * 1.8f) * 0.015f : 0f;
                    cameraObject.transform.SetPositionAndRotation(
                        ground + Vector3.up * (EyeHeight + bob),
                        Quaternion.LookRotation(smoothedLook, Vector3.up) * Quaternion.Euler(PitchDownDegrees, 0f, 0f));

                    // As in the app, the ribbon is redrawn from the walker's current point to the room.
                    if (length - travelled > 0.6f)
                        ribbon.SetPath(Remaining(corners, travelled));
                    else
                        ribbon.ClearPath();
                    RenderOnce(camera, target);
                    if (userMarker != null)
                    {
                        userMarker.position = new Vector3(ground.x, markerHeight, ground.z);
                        userMarker.rotation = Quaternion.Euler(0f, Quaternion.LookRotation(smoothedLook).eulerAngles.y, 0f);
                    }

                    minimapObject.transform.SetPositionAndRotation(
                        new Vector3(ground.x, markerHeight + 45f, ground.z), Quaternion.Euler(90f, 0f, 0f));
                    RenderOnce(minimap, minimapTarget);
                    RenderTexture.active = minimapTarget;
                    minimapReadback.ReadPixels(new Rect(0, 0, MinimapSize, MinimapSize), 0, 0);
                    minimapReadback.Apply(false);
                    RenderTexture.active = null;
                    File.WriteAllBytes(Path.Combine(directory, $"minimap_{frame:00000}.jpg"), minimapReadback.EncodeToJPG(92));
                    RenderTexture previous = RenderTexture.active;
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    readback.Apply(false);
                    RenderTexture.active = previous;
                    File.WriteAllBytes(Path.Combine(directory, $"frame_{frame:00000}.jpg"), readback.EncodeToJPG(90));
                    meta.Append(frame).Append(',')
                        .Append(travelled.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                        .Append((length - travelled).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                        .Append(length.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');

                    if (frame % 15 == 0 && EditorUtility.DisplayCancelableProgressBar(
                            "Indoor simulation", $"{roomId}: frame {frame}/{total}", frame / (float)total))
                        break;
                }

                File.WriteAllText(Path.Combine(directory, "meta.csv"), meta.ToString());
                File.WriteAllText(Path.Combine(directory, "info.txt"),
                    $"room={roomId}\nlength_m={length:0.00}\nfps={FramesPerSecond}\nsize={Width}x{Height}\n");
                Debug.Log($"[Indoor simulation] {total} frames for {roomId} ({length:0.0} m) in {directory}");
                if (!Application.isBatchMode)
                    EditorUtility.RevealInFinder(directory);
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[Indoor simulation] " + exception.Message);
                if (!Application.isBatchMode)
                    EditorUtility.DisplayDialog("Indoor simulation", exception.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (cameraObject != null)
                    Object.DestroyImmediate(cameraObject);
                if (minimapObject != null)
                    Object.DestroyImmediate(minimapObject);
                if (minimapTarget != null)
                    Object.DestroyImmediate(minimapTarget);
                if (minimapReadback != null)
                    Object.DestroyImmediate(minimapReadback);
                foreach ((Transform marker, Vector3 position, Quaternion rotation, bool active) in markers)
                {
                    marker.SetPositionAndRotation(position, rotation);
                    marker.gameObject.SetActive(active);
                }
                if (ribbonObject != null)
                    Object.DestroyImmediate(ribbonObject);
                if (target != null)
                    Object.DestroyImmediate(target);
                if (readback != null)
                    Object.DestroyImmediate(readback);
                foundation.NavMeshSurface.gameObject.SetActive(surfaceWasActive);
                foundation.ModelRoot.gameObject.SetActive(modelWasActive);
            }
        }

        private static void RenderOnce(Camera camera, RenderTexture target)
        {
            var request = new RenderPipeline.StandardRequest { destination = target };
            if (RenderPipeline.SupportsRenderRequest(camera, request))
                RenderPipeline.SubmitRenderRequest(camera, request);
            else
                camera.Render();
        }

        private static B9RoomAnchor FindRoom(B9SceneContext foundation, string roomId)
        {
            foreach (B9RoomAnchor anchor in foundation.RoomAnchors)
            {
                if (anchor != null && string.Equals(anchor.RoomId, roomId, System.StringComparison.OrdinalIgnoreCase))
                    return anchor;
            }

            return null;
        }

        private static string ReadString(Object target, string property)
        {
            SerializedProperty value = new SerializedObject(target).FindProperty(property);
            return value != null ? value.stringValue : string.Empty;
        }

        private static Object ReadObject(Object target, string property)
        {
            SerializedProperty value = new SerializedObject(target).FindProperty(property);
            return value != null ? value.objectReferenceValue : null;
        }

        private static Vector3 Flat(Vector3 vector)
        {
            vector.y = 0f;
            return vector;
        }

        private static float PathLength(IReadOnlyList<Vector3> points)
        {
            float length = 0f;
            for (int i = 1; i < points.Count; i++)
                length += Vector3.Distance(points[i - 1], points[i]);
            return length;
        }

        private static Bounds ModelBounds(Transform modelRoot)
        {
            Renderer[] renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return new Bounds(modelRoot.position, Vector3.one * 20f);
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        private static bool TrySampleAtLevel(Vector3 target, float radius, NavMeshQueryFilter filter, out NavMeshHit best)
        {
            best = default;
            float bestDistance = float.MaxValue;
            for (float dx = -radius; dx <= radius; dx += 0.5f)
            for (float dz = -radius; dz <= radius; dz += 0.5f)
            {
                Vector3 probe = target + new Vector3(dx, 0f, dz);
                if (!NavMesh.SamplePosition(probe, out NavMeshHit hit, 0.9f, filter))
                    continue;
                float distance = Flat(hit.position - target).magnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = hit;
                }
            }

            return bestDistance < float.MaxValue;
        }

        private static List<Vector3> Remaining(IReadOnlyList<Vector3> points, float distance)
        {
            var result = new List<Vector3> { PointAt(points, distance) };
            float walked = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                walked += Vector3.Distance(points[i - 1], points[i]);
                if (walked > distance + 0.05f)
                    result.Add(points[i]);
            }

            return result;
        }

        private static Vector3 PointAt(IReadOnlyList<Vector3> points, float distance)
        {
            for (int i = 1; i < points.Count; i++)
            {
                float segment = Vector3.Distance(points[i - 1], points[i]);
                if (distance <= segment)
                    return Vector3.Lerp(points[i - 1], points[i], segment > 0f ? distance / segment : 0f);
                distance -= segment;
            }

            return points[points.Count - 1];
        }
    }
}
