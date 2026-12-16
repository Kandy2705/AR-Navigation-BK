using System.Collections.Generic;
using ARNavB9V2.Data;
using ARNavB9V2.Handover;
using ARNavB9V2.Indoor;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Scene;
using NUnit.Framework;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// Indoor guidance after VPS: a NavMesh route from the tracked user to the selected room (or to the nearest exit),
    /// its states (calculating, navigating, arrived, unavailable), the arrival radius, refresh throttling and the
    /// switch between the B9 and B10 buildings. Runs on an isolated 24 x 24 m NavMesh patch far from the scene.
    /// </summary>
    public sealed class B9IndoorRouteControllerTests
    {
        private const string DefinitionPath = "Assets/ARNavB9V2/Data/Buildings/B9BuildingDefinition.asset";
        private static readonly Vector3 Origin = new Vector3(20000f, 0f, 20000f);

        private readonly List<GameObject> spawned = new List<GameObject>();
        private readonly List<B9IndoorRouteController.IndoorRouteState> states =
            new List<B9IndoorRouteController.IndoorRouteState>();
        private NavMeshData data;
        private NavMeshDataInstance instance;
        private NavMeshSurface surface;
        private Camera camera;
        private B9RouteRibbonRenderer ribbon;
        private B9SceneContext foundation;
        private B9BuildingDefinition building;
        private B9IndoorRouteController route;
        private bool gyroEnabled;
        private bool compassEnabled;

        [SetUp]
        public void SetUp()
        {
            states.Clear();
            gyroEnabled = Input.gyro.enabled;
            compassEnabled = Input.compass.enabled;
            building = AssetDatabase.LoadAssetAtPath<B9BuildingDefinition>(DefinitionPath);
            Assert.NotNull(building);

            GameObject root = Create("Indoor fixture");
            data = BuildPatch(Origin, new Vector3(24f, 0.2f, 24f));
            instance = NavMesh.AddNavMeshData(data);
            surface = root.AddComponent<NavMeshSurface>();
            surface.navMeshData = data;

            camera = Create("AR Camera").AddComponent<Camera>();
            camera.transform.position = Origin + new Vector3(-8f, 1.5f, -8f);
            ribbon = Create("Indoor Route").AddComponent<B9RouteRibbonRenderer>();
            ribbon.Configure(null, null, camera);

            var anchors = new List<B9RoomAnchor>
            {
                Room("B9-104", "F1", new Vector3(8f, 0f, 8f)),
                Room("B9-105", "F1", new Vector3(-7.5f, 0f, -8f)),
                Room("B9-201", "F2", new Vector3(500f, 0f, 500f)),
            };
            foundation = Create("Foundation").AddComponent<B9SceneContext>();
            foundation.Configure(building, null, null, camera, null, null, null, surface, null, null, anchors);

            route = Create("Indoor Route Controller").AddComponent<B9IndoorRouteController>();
            TestAccess.Call(route, "Awake");
            route.Configure(building, foundation, camera, surface, ribbon, "B9-104");
            route.StateChanged += state => states.Add(state);
        }

        [TearDown]
        public void TearDown()
        {
            instance.Remove();
            for (int i = spawned.Count - 1; i >= 0; i--)
            {
                if (spawned[i] != null)
                    Object.DestroyImmediate(spawned[i]);
            }
            spawned.Clear();
            if (data != null)
                Object.DestroyImmediate(data);
            Input.gyro.enabled = gyroEnabled;
            Input.compass.enabled = compassEnabled;
        }

        [Test]
        public void BeginNavigation_ToARoomAcrossTheFloor_DrawsTheRouteAndMeasuresIt()
        {
            Assert.IsTrue(route.BeginNavigation("b9-104 "));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Navigating, route.State);
            CollectionAssert.AreEqual(
                new[]
                {
                    B9IndoorRouteController.IndoorRouteState.Calculating,
                    B9IndoorRouteController.IndoorRouteState.Navigating,
                },
                states);
            Assert.AreEqual("B9-104", route.DestinationRoomId);
            Assert.AreEqual("F1", route.DestinationFloorId);
            Assert.IsTrue(route.NavigationActive);
            Assert.IsTrue(route.enabled);
            Assert.IsTrue(ribbon.HasVisiblePath);
            Assert.AreEqual(1, route.RouteRevision);
            Assert.That(route.RemainingDistanceMeters, Is.InRange(16f * Mathf.Sqrt(2f), 16f * Mathf.Sqrt(2f) + 2f),
                "about the straight line across the open patch");
            Assert.AreEqual(Origin + new Vector3(8f, 0f, 8f), route.DestinationWorldPosition);
            Assert.AreEqual("B9", route.ActiveBuildingId);
        }

        [Test]
        public void BeginNavigation_WhenAlreadyWithinTheArrivalRadius_Arrives()
        {
            Assert.IsTrue(route.BeginNavigation("B9-105"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Arrived, route.State);
            Assert.IsFalse(ribbon.HasVisiblePath);
            Assert.IsFalse(route.LastArrivalWasExit);
            Assert.LessOrEqual(route.RemainingDistanceMeters, 1.8f);
        }

        [Test]
        public void BeginNavigation_ToAnUnknownRoom_IsUnavailable()
        {
            Assert.IsFalse(route.BeginNavigation("B9-999"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.RouteUnavailable, route.State);
            Assert.IsFalse(route.NavigationActive);
            Assert.IsFalse(ribbon.HasVisiblePath);
        }

        [Test]
        public void BeginNavigation_ToARoomWithoutAnAnchor_IsUnavailable()
        {
            Assert.IsTrue(building.TryGetRoom("B9-202", out _), "B9-202 is in the definition");

            Assert.IsFalse(route.BeginNavigation("B9-202"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.RouteUnavailable, route.State);
        }

        [Test]
        public void BeginNavigation_ToARoomOffTheNavMesh_IsUnavailable()
        {
            Assert.IsFalse(route.BeginNavigation("B9-201"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.RouteUnavailable, route.State);
            Assert.AreEqual(0f, route.RemainingDistanceMeters);
            Assert.AreEqual("F2", route.DestinationFloorId);
        }

        [Test]
        public void BeginNavigation_WithoutNavMeshData_IsUnavailable()
        {
            route.Configure(building, foundation, camera, null, ribbon, "B9-104");

            Assert.IsFalse(route.BeginNavigation("B9-104"));
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.RouteUnavailable, route.State);
        }

        [Test]
        public void SetDestinationRoom_WhileNavigating_ReroutesAtOnce()
        {
            route.BeginNavigation("B9-104");
            int revision = route.RouteRevision;

            Assert.IsTrue(route.SetDestinationRoom("B9-105"));

            Assert.AreEqual("B9-105", route.DestinationRoomId);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Arrived, route.State);
            Assert.AreEqual(revision + 1, route.RouteRevision);
        }

        [Test]
        public void SetDestinationRoom_WhileNavigatingToAMissingAnchor_ReportsUnavailable()
        {
            route.BeginNavigation("B9-104");

            Assert.IsFalse(route.SetDestinationRoom("B9-202"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.RouteUnavailable, route.State);
        }

        [Test]
        public void SetDestinationRoom_BeforeNavigation_OnlySelectsTheRoom()
        {
            Assert.IsTrue(route.SetDestinationRoom("B9-105"));

            Assert.AreEqual("B9-105", route.DestinationRoomId);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.WaitingForLocalization, route.State);
            Assert.IsEmpty(states);
            route.RefreshNow();
            Assert.IsEmpty(states, "RefreshNow does nothing before navigation starts");
        }

        [Test]
        public void BeginExitNavigation_GuidesToTheExitAndRemembersTheArrivalWasAnExit()
        {
            Transform exit = Create("Exit").transform;
            exit.position = Origin + new Vector3(8f, 0f, -8f);

            Assert.IsFalse(route.BeginExitNavigation(null));
            Assert.IsTrue(route.BeginExitNavigation(exit));
            Assert.IsTrue(route.NavigatingToExit);
            Assert.AreEqual("F1", route.DestinationFloorId);
            Assert.AreEqual(exit.position, route.DestinationWorldPosition);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Navigating, route.State);
            Assert.AreEqual(16f, route.RemainingDistanceMeters, 0.6f);

            camera.transform.position = exit.position + new Vector3(-0.5f, 1.5f, 0f);
            route.RefreshNow();

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Arrived, route.State);
            Assert.IsTrue(route.LastArrivalWasExit);
        }

        [Test]
        public void Update_RefreshesOnlyAfterTheUserMovesOrTheIntervalPasses()
        {
            route.BeginNavigation("B9-104");
            int revision = route.RouteRevision;

            TestAccess.Call(route, "Update");
            Assert.AreEqual(revision, route.RouteRevision, "no movement inside the refresh interval");

            camera.transform.position += new Vector3(1f, 0f, 0f);
            TestAccess.Call(route, "Update");
            Assert.AreEqual(revision + 1, route.RouteRevision, "moved 1 m: recalculated");

            TestAccess.Set(route, "nextRefreshTime", Time.unscaledTime - 1f);
            TestAccess.Call(route, "Update");
            Assert.AreEqual(revision + 2, route.RouteRevision, "interval passed: recalculated");
        }

        [Test]
        public void Update_WhenNotNavigating_DoesNothing()
        {
            TestAccess.Call(route, "Update");

            Assert.IsEmpty(states);
            Assert.AreEqual(0, route.RouteRevision);
        }

        [Test]
        public void RefreshRoute_WhenThrottled_KeepsTheCurrentRoute()
        {
            route.BeginNavigation("B9-104");
            int revision = route.RouteRevision;

            TestAccess.Call(route, "RefreshRoute", false);

            Assert.AreEqual(revision, route.RouteRevision);
        }

        [Test]
        public void StopNavigation_ClearsTheRouteAndWaits()
        {
            route.BeginExitNavigation(Create("Exit").transform);

            route.StopNavigation();

            Assert.IsFalse(route.NavigationActive);
            Assert.IsFalse(route.NavigatingToExit);
            Assert.AreEqual(0f, route.RemainingDistanceMeters);
            Assert.IsFalse(ribbon.HasVisiblePath);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.WaitingForLocalization, route.State);
            Assert.AreEqual(Origin + new Vector3(8f, 0f, 8f), route.DestinationWorldPosition, "back to the room, not the exit");
        }

        [Test]
        public void PrepareForLocalization_DisablesTheControllerUntilVpsLocalizes()
        {
            route.BeginNavigation("B9-104");

            route.PrepareForLocalization();

            Assert.IsFalse(route.enabled);
            Assert.IsFalse(route.NavigationActive);
            Assert.IsFalse(ribbon.HasVisiblePath);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.WaitingForLocalization, route.State);
        }

        [Test]
        public void CompleteFromPdrFallback_MarksTheRoomReachedWithoutARoute()
        {
            route.BeginExitNavigation(Create("Exit").transform);

            Assert.IsFalse(route.CompleteFromPdrFallback("B9-999"));
            Assert.IsTrue(route.CompleteFromPdrFallback("B9-104"));

            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Arrived, route.State);
            Assert.AreEqual("B9-104", route.DestinationRoomId);
            Assert.IsFalse(route.NavigatingToExit);
            Assert.IsFalse(route.LastArrivalWasExit);
            Assert.IsFalse(route.enabled);
            Assert.AreEqual(0f, route.RemainingDistanceMeters);
        }

        [Test]
        public void CurrentUserPose_FollowsThePoseTrackerOnlyWhileItTracks()
        {
            camera.transform.SetPositionAndRotation(Origin + new Vector3(2f, 1.5f, 3f), Quaternion.Euler(0f, 45f, 0f));
            Assert.AreEqual(camera.transform.position, route.CurrentUserWorldPosition);
            Assert.AreEqual(45f, route.CurrentHeadingDegrees, 0.01f);

            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            tracker.Configure(camera, surface, null);
            route.AttachPoseTracker(tracker);
            Assert.AreEqual(camera.transform.position, route.CurrentUserWorldPosition, "tracker not started");

            tracker.BeginTracking();
            Assert.AreEqual(tracker.CurrentPosition, route.CurrentUserWorldPosition);
            Assert.AreEqual(Origin.y, route.CurrentUserWorldPosition.y, 0.3f, "on the NavMesh floor, not at the phone");
            Assert.AreEqual(tracker.HeadingDegrees, route.CurrentHeadingDegrees);
        }

        [Test]
        public void CurrentUserPose_WithoutACamera_IsTheOrigin()
        {
            route.Configure(building, foundation, null, surface, ribbon, "B9-104");

            Assert.AreEqual(Vector3.zero, route.CurrentUserWorldPosition);
            Assert.AreEqual(0f, route.CurrentHeadingDegrees);
            Assert.IsFalse(route.BeginNavigation("B9-104"));
        }

        [Test]
        public void UseB10Building_RoutesToB10RoomsOnTheB10NavMesh()
        {
            B10BuildingAuthoring b10 = B10Authoring(out Transform rooms);
            Assert.IsFalse(route.UseB10Building(null));
            Assert.IsTrue(route.UseB10Building(b10));
            Assert.AreEqual("B10", route.ActiveBuildingId);

            Assert.IsFalse(route.BeginNavigation("B9-104"), "B9 rooms are not in B10");
            Assert.IsTrue(route.BeginNavigation("B10-101"));
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Navigating, route.State);
            Assert.AreEqual(rooms.GetChild(0).position, route.DestinationWorldPosition);

            route.UseB9Building();
            Assert.AreEqual("B9", route.ActiveBuildingId);
            Assert.IsTrue(route.BeginNavigation("B9-104"));
        }

        [Test]
        public void UseB10Building_WhenB10IsIncomplete_StaysOnB9()
        {
            B10BuildingAuthoring incomplete = Create("B10 incomplete").AddComponent<B10BuildingAuthoring>();

            Assert.IsFalse(route.UseB10Building(incomplete));
            Assert.AreEqual("B9", route.ActiveBuildingId);
        }

        [Test]
        public void Configure_WithoutAFoundation_CannotResolveRooms()
        {
            route.Configure(building, null, camera, surface, ribbon, "B9-104");

            Assert.IsFalse(route.SetDestinationRoom("B9-104"));
            Assert.AreEqual(Vector3.zero, route.DestinationWorldPosition);
            Assert.AreEqual(string.Empty, route.DestinationFloorId);
        }

        // ---- B9IndoorPoseTracker (indoor PDR + NavMesh matching) ----

        [Test]
        public void PoseTracker_ConfigureTuning_ClampsToTheSupportedRanges()
        {
            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            TestAccess.Call(tracker, "Awake");
            Assert.IsFalse(tracker.enabled);

            tracker.ConfigureTuning(5f, 0.001f, 1f, 0.01f, 100f);

            Assert.AreEqual(1.1f, TestAccess.Get<float>(tracker, "stepLengthMeters"));
            Assert.AreEqual(0.03f, TestAccess.Get<float>(tracker, "stepTriggerAccelerationG"), 1e-6f);
            Assert.AreEqual(0.027f, TestAccess.Get<float>(tracker, "stepReleaseAccelerationG"), 1e-6f);
            Assert.AreEqual(0.15f, TestAccess.Get<float>(tracker, "minimumStepIntervalSeconds"), 1e-6f);
            Assert.AreEqual(6f, TestAccess.Get<float>(tracker, "navMeshSampleRadiusMeters"));
        }

        [Test]
        public void PoseTracker_BeginTracking_WithoutACameraOrOffTheNavMesh()
        {
            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            Assert.AreEqual(Vector3.zero, tracker.CurrentPosition);
            tracker.BeginTracking();
            Assert.IsFalse(tracker.IsTracking, "no camera");

            camera.transform.position = Origin + new Vector3(100f, 1.5f, 0f);
            tracker.Configure(camera, surface, null);
            tracker.BeginTracking();

            Assert.IsTrue(tracker.IsTracking);
            Assert.IsFalse(tracker.IsNavMeshConstrained);
            Assert.AreEqual("AR/VIO", tracker.SourceLabel);
            Assert.AreEqual(0.72f, tracker.Confidence, 1e-5f);

            tracker.StopTracking();
            Assert.AreEqual("Chưa theo dõi", tracker.SourceLabel);
        }

        [Test]
        public void PoseTracker_Update_WaitsForVpsBeforeMoving()
        {
            var vpsObject = Create("VPS");
            vpsObject.SetActive(false);
            var vps = vpsObject.AddComponent<Vps.B9VpsTransitionController>();
            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            camera.transform.position = Origin + new Vector3(0f, 1.5f, 0f);
            tracker.Configure(camera, surface, vps);
            tracker.BeginTracking();
            Vector3 start = tracker.RawPosition;

            camera.transform.position += new Vector3(0.8f, 0f, 0f);
            TestAccess.Call(tracker, "Update");

            Assert.AreEqual(start, tracker.RawPosition, "VPS has not localized");
        }

        [Test]
        public void PoseTracker_Update_AddsAFeltStepAlongTheHeadingAndHoldsWithoutEvidence()
        {
            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            camera.transform.SetPositionAndRotation(Origin + new Vector3(0f, 1.5f, 0f), Quaternion.identity);
            tracker.Configure(camera, surface, null);
            tracker.BeginTracking();
            var steps = new List<int>();
            tracker.StepDetected += (count, _, __) => steps.Add(count);
            Vector3 start = tracker.UnconstrainedPosition;

            TestAccess.Set(tracker, "lastVisualMotionTime", Time.unscaledTime - 5f);
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual(0.82f, tracker.Confidence, 1e-5f);
            Assert.AreEqual("Giữ vị trí trên NavMesh", tracker.SourceLabel);

            TestAccess.Set(tracker, "gravityEstimate", Input.acceleration + Vector3.up * B9TransitionPdrTrackerTests.JoltG());
            TestAccess.Call(tracker, "Update");

            CollectionAssert.AreEqual(new[] { 1 }, steps);
            Assert.AreEqual(1, tracker.StepCount);
            Assert.AreEqual(0.68f, tracker.TravelledDistanceMeters, 1e-4f);
            Assert.AreEqual(start.z + 0.68f, tracker.UnconstrainedPosition.z, 1e-3f, "north, the camera heading");
            Assert.AreEqual(0.78f, tracker.Confidence, 1e-5f);
            Assert.AreEqual("Bước chân + NavMesh", tracker.SourceLabel);

            TestAccess.Set(tracker, "sensorInitialized", false);
            TestAccess.Call(tracker, "Update");
            Assert.IsTrue(TestAccess.Get<bool>(tracker, "sensorInitialized"));
        }

        [Test]
        public void PoseTracker_Update_OffTheNavMeshReportsUnconstrainedSources()
        {
            B9IndoorPoseTracker tracker = Create("Pose").AddComponent<B9IndoorPoseTracker>();
            camera.transform.SetPositionAndRotation(Origin + new Vector3(100f, 1.5f, 0f), Quaternion.Euler(90f, 0f, 0f));
            tracker.Configure(camera, surface, null);
            tracker.BeginTracking();

            camera.transform.position += new Vector3(0.5f, 0f, 0f);
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual("AR + bước", tracker.SourceLabel);
            Assert.AreEqual(0.82f, tracker.Confidence, 1e-5f);

            TestAccess.Set(tracker, "lastVisualMotionTime", Time.unscaledTime - 5f);
            TestAccess.Set(tracker, "gravityEstimate", Input.acceleration + Vector3.up * B9TransitionPdrTrackerTests.JoltG());
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual("Bước chân", tracker.SourceLabel);
            Assert.AreEqual(0.62f, tracker.Confidence, 1e-5f);

            TestAccess.Set(tracker, "lastStepTime", Time.unscaledTime - 5f);
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual("Giữ vị trí", tracker.SourceLabel);
            Assert.AreEqual(0.65f, tracker.Confidence, 1e-5f);
        }

        private B10BuildingAuthoring B10Authoring(out Transform rooms)
        {
            Transform placement = Create("B10 placement").transform;
            Transform model = Create("B10 model").transform;
            Transform mapSpace = Create("B10 map space").transform;
            B9HandoverVolume outer = Create("B10 outer").AddComponent<B9HandoverVolume>();
            B9HandoverVolume inner = Create("B10 inner").AddComponent<B9HandoverVolume>();
            Transform portals = Create("B10 portals").transform;
            Create("B10 Entrance 01", portals);
            rooms = Create("B10 rooms").transform;
            Transform room = Create("B10-101", rooms).transform;
            room.position = Origin + new Vector3(-8f, 0f, 8f);
            room.gameObject.AddComponent<B9RoomAnchor>().Configure("B10-101", "F1");
            B10BuildingAuthoring b10 = Create("B10").AddComponent<B10BuildingAuthoring>();
            b10.Configure(placement, model, mapSpace, model, surface, outer, inner, portals, rooms, 0f);
            Assert.IsTrue(b10.ValidateRuntimeConfiguration(out string reason), reason);
            return b10;
        }

        private B9RoomAnchor Room(string id, string floor, Vector3 offset)
        {
            GameObject gameObject = Create(id);
            gameObject.transform.position = Origin + offset;
            var anchor = gameObject.AddComponent<B9RoomAnchor>();
            anchor.Configure(id, floor);
            return anchor;
        }

        private static NavMeshData BuildPatch(Vector3 centre, Vector3 size)
        {
            var sources = new List<NavMeshBuildSource>
            {
                new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Box,
                    size = size,
                    transform = Matrix4x4.TRS(centre + Vector3.down * 0.1f, Quaternion.identity, Vector3.one),
                    area = 0,
                },
            };
            NavMeshData built = NavMeshBuilder.BuildNavMeshData(
                NavMesh.GetSettingsByIndex(0),
                sources,
                new Bounds(centre, size + Vector3.one * 10f),
                Vector3.zero,
                Quaternion.identity);
            Assert.NotNull(built);
            return built;
        }

        private GameObject Create(string name, Transform parent = null)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.SetParent(parent, false);
            spawned.Add(gameObject);
            return gameObject;
        }
    }
}
