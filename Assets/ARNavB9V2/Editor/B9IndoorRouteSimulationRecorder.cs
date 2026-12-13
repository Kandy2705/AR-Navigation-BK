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
        private const float WalkSpeed = 1.1f;
        private const float EyeHeight = 1.45f;
        private const float LookAheadMeters = 3f;
        private const float PitchDownDegrees = 12f;
        private const float StartHoldSeconds = 1.5f;
        private const float EndHoldSeconds = 2f;

        [MenuItem("Tools/ARNav/Render Indoor Route Simulation (B9 entrance -> room)")]
        public static void RenderSelectedRoom()
        {
            var outdoorRoute = Object.FindFirstObjectByType<B9OutdoorRouteController>(FindObjectsInactive.Include);
            string room = outdoorRoute != null ? ReadString(outdoorRoute, "selectedRoomId") : string.Empty;
            Render(string.IsNullOrWhiteSpace(room) ? "B9-104" : room.Trim());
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
                if (!NavMesh.SamplePosition(entrance.position, out NavMeshHit startHit, 4f, filter)
                    || !NavMesh.SamplePosition(room.transform.position, out NavMeshHit endHit, 4f, filter))
                    throw new System.InvalidOperationException("The entrance or the room is off the B9 NavMesh.");

                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(startHit.position, endHit.position, filter, path)
                    || path.status != NavMeshPathStatus.PathComplete)
                    throw new System.InvalidOperationException($"No complete NavMesh path to {roomId}.");

                var corners = new List<Vector3>(path.corners);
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

                    RenderOnce(camera, target);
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
                EditorUtility.RevealInFinder(directory);
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[Indoor simulation] " + exception.Message);
                EditorUtility.DisplayDialog("Indoor simulation", exception.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (cameraObject != null)
                    Object.DestroyImmediate(cameraObject);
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
