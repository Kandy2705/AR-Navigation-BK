using System.Reflection;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Scene;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// Where the outdoor route starts and how it behaves when it cannot be computed. A device log (session F41E) showed
    /// a ±14 m fix lying beside the baked walkway, so the route opened with a sideways connector, and a failing
    /// calculation repeated every frame (24 times a second) because the cleared route counted as "nothing drawn".
    /// </summary>
    public sealed class B9RouteStartTests
    {
        [Test]
        public void ChooseRouteStart_WhenTheCameraIsNearTheFix_StartsUnderTheCameraAtGroundHeight()
        {
            var gps = new Vector3(10f, 0.2f, 20f);
            var camera = new Vector3(14f, 1.6f, 17f);

            Vector3 start = B9OutdoorRouteController.ChooseRouteStart(gps, camera, 25f);

            Assert.AreEqual(14f, start.x, 1e-4f);
            Assert.AreEqual(17f, start.z, 1e-4f);
            Assert.AreEqual(0.2f, start.y, 1e-4f, "the route stays on the ground, not at phone height");
        }

        [Test]
        public void ChooseRouteStart_WhenTheCameraIsFarFromTheFix_KeepsTheGpsFix()
        {
            var gps = new Vector3(10f, 0f, 20f);
            var camera = new Vector3(60f, 1.5f, 20f); // pose not aligned yet

            Assert.AreEqual(gps, B9OutdoorRouteController.ChooseRouteStart(gps, camera, 25f));
        }

        [Test]
        public void ChooseRouteStart_IgnoresHeightWhenMeasuringTheGap()
        {
            var gps = new Vector3(0f, 0f, 0f);
            var camera = new Vector3(3f, 40f, 4f); // 5 m away on the ground

            Vector3 start = B9OutdoorRouteController.ChooseRouteStart(gps, camera, 5f);

            Assert.AreEqual(new Vector3(3f, 0f, 4f), start);
        }

        [Test]
        public void WalkwayMatchRadius_FollowsTheGpsErrorWithinBounds()
        {
            Assert.AreEqual(2f, B9OutdoorRouteController.WalkwayMatchRadius(0.5f, 2f, 12f));
            Assert.AreEqual(8.5f, B9OutdoorRouteController.WalkwayMatchRadius(8.5f, 2f, 12f));
            Assert.AreEqual(12f, B9OutdoorRouteController.WalkwayMatchRadius(14.2f, 2f, 12f));
            Assert.AreEqual(12f, B9OutdoorRouteController.WalkwayMatchRadius(float.NaN, 2f, 12f), "unknown error");
        }

        [Test]
        public void ChooseMatchedPosition_WhenTheWalkwayIsWithinTheError_MovesOntoItAtTheFixHeight()
        {
            var fix = new Vector3(205.7f, 0.1f, 19.6f);
            var walkway = new Vector3(199.2f, 0.4f, 21.9f); // about 6.9 m to the side

            Vector3 matched = B9OutdoorRouteController.ChooseMatchedPosition(fix, walkway, 12f);

            Assert.AreEqual(new Vector3(199.2f, 0.1f, 21.9f), matched);
        }

        [Test]
        public void ChooseMatchedPosition_WhenTheWalkwayIsBeyondTheError_KeepsTheFix()
        {
            var fix = new Vector3(0f, 0f, 0f);

            Assert.AreEqual(fix, B9OutdoorRouteController.ChooseMatchedPosition(fix, new Vector3(9f, 0f, 0f), 4f));
        }

        [Test]
        public void RefreshNow_WhenTheRouteKeepsFailing_RetriesOnlyAfterTheRefreshInterval()
        {
            B9OutdoorSceneContext outdoor = OpenOutdoor();
            outdoor.LocationProvider.SetSimulatedCampusPosition(new Vector3(5000f, 0f, 5000f)); // far off the baked area
            Assert.IsTrue(outdoor.RouteController.SetDestinationRoom("B9-104"));
            Assert.AreEqual(B9OutdoorRouteController.RouteState.RouteUnavailable, outdoor.RouteController.State);

            int stateChanges = 0;
            outdoor.RouteController.StateChanged += _ => stateChanges++;
            for (int i = 0; i < 5; i++)
                outdoor.RouteController.RefreshNow();

            Assert.AreEqual(0, stateChanges, "no recalculation inside the refresh interval");
        }

        [Test]
        public void RefreshNow_WhenARecalculationFails_KeepsTheLastRouteOnScreen()
        {
            B9OutdoorSceneContext outdoor = OpenOutdoor();
            outdoor.LocationProvider.SetSimulatedCampusPosition(outdoor.OutdoorMap.EditorMockStartCampusPosition);
            Assert.IsTrue(outdoor.RouteController.SetDestinationRoom("B9-104"));
            Assert.IsTrue(outdoor.RibbonRenderer.HasVisiblePath);

            outdoor.LocationProvider.SetSimulatedCampusPosition(new Vector3(5000f, 0f, 5000f));
            ForceRefreshDue(outdoor.RouteController);
            outdoor.RouteController.RefreshNow();

            Assert.AreEqual(B9OutdoorRouteController.RouteState.RouteUnavailable, outdoor.RouteController.State);
            Assert.IsTrue(outdoor.RibbonRenderer.HasVisiblePath, "the previous guidance stays until a new route exists");
        }

        [Test]
        public void MatchToWalkway_WithTheFixesFromTheDeviceLog_PutsEachOnTheWalkwayWithinItsError()
        {
            B9OutdoorSceneContext outdoor = OpenOutdoor();
            // Campus positions logged on the iPhone (session F41E) while walking the road towards B9 with ±14.2 m.
            Vector3[] fixes =
            {
                new Vector3(205.685f, 0f, 19.598f),
                new Vector3(202.684f, 0f, 19.642f),
                new Vector3(197.293f, 0f, 16.071f),
                new Vector3(193.786f, 0f, 14.239f),
            };

            foreach (Vector3 fix in fixes)
            {
                Vector3 matched = outdoor.RouteController.MatchToWalkway(fix, 14.2f);
                float moved = Vector2.Distance(new Vector2(fix.x, fix.z), new Vector2(matched.x, matched.z));
                Debug.Log($"[B9RouteStartTests] fix {fix} -> walkway {matched}: moved {moved:0.00} m");
                Assert.LessOrEqual(moved, 12f, "never further than the error bound");
                Assert.AreEqual(fix.y, matched.y, 1e-4f);
            }
        }

        [Test]
        public void InitialBearingDegrees_MeasuresTheFirstMetresAsACompassBearing()
        {
            var east = new[] { Vector3.zero, new Vector3(10f, 0f, 0f) };
            var southWest = new[] { Vector3.zero, new Vector3(-1f, 0f, -1f), new Vector3(-20f, 0f, -20f) };
            var turnAfterOneMetre = new[] { Vector3.zero, new Vector3(0f, 0f, 1f), new Vector3(10f, 0f, 1f) };

            Assert.AreEqual(90f, B9OutdoorRouteController.InitialBearingDegrees(east, 3f), 0.01f);
            Assert.AreEqual(225f, B9OutdoorRouteController.InitialBearingDegrees(southWest, 3f), 0.01f);
            Assert.Greater(B9OutdoorRouteController.InitialBearingDegrees(turnAfterOneMetre, 3f), 45f, "looks past the first short segment");
            Assert.IsNaN(B9OutdoorRouteController.InitialBearingDegrees(new[] { Vector3.zero }, 3f));
        }

        [Test]
        public void CalculateRoute_FromALoggedFix_RecordsAStartAndABearingAlongTheRoad()
        {
            B9OutdoorSceneContext outdoor = OpenOutdoor();
            // Logged on the iPhone while walking towards B9 (compass 248°); the walkway route runs the same way.
            outdoor.LocationProvider.SetSimulatedCampusPosition(new Vector3(205.685f, 0f, 19.598f));
            Assert.IsTrue(outdoor.RouteController.SetDestinationRoom("B9-104"));

            float bearing = outdoor.RouteController.LastRouteBearingDegrees;
            Assert.AreEqual(242f, bearing, 15f);
            Assert.AreEqual(205.685f, outdoor.RouteController.LastRouteStart.x, 2f);
        }

        [Test]
        public void SetDestinationRoom_FromTheLoggedNightFix_DrawsTheRouteFlatUnderTheCameraAndAhead()
        {
            // Device trial 296F (18:23, 10 Dec): the route was seen floating at eye level from the right. In the scene
            // the same start, camera height (ARKit starts at y 0) and heading must give a flat route under the camera.
            B9OutdoorSceneContext outdoor = OpenOutdoor();
            B9RouteRibbonRenderer ribbon = outdoor.RibbonRenderer;
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(B9RouteRibbonRenderer).GetField("useCameraGroundLockInEditor", Private).SetValue(ribbon, true);
            typeof(B9OutdoorRouteController).GetField("useArCameraStartInEditor", Private)
                .SetValue(outdoor.RouteController, true);
            Camera camera = ribbon.ReferenceCamera;
            var start = new Vector3(198.17f, 0f, 11.686f);
            camera.transform.SetPositionAndRotation(start, Quaternion.Euler(0f, 243f, 0f));
            outdoor.LocationProvider.SetSimulatedCampusPosition(start);

            Assert.IsTrue(outdoor.RouteController.SetDestinationRoom("B9-104"));

            Assert.AreEqual(-1.41f, ribbon.DrawnRouteHeight, 0.05f, "flat on the estimated ground");
            Vector3[] first = ribbon.LastDrawnStart;
            Assert.GreaterOrEqual(first.Length, 2);
            Vector3 ahead = camera.WorldToViewportPoint(first[1]);
            Assert.Greater(ahead.z, 0f, "in front of the camera");
            Assert.Less(ahead.y, 0.5f, "below the horizon");

            // Measured as a compass angle, not a screen position: the viewport x of the same point depends on the
            // Game view's aspect (a portrait iPhone view is narrow, so a few degrees already land near its edge).
            Vector3 toFirst = first[1] - camera.transform.position;
            float offAxis = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up),
                Vector3.ProjectOnPlane(toFirst, Vector3.up),
                Vector3.up);
            Debug.Log($"[B9RouteStartTests] first route point {offAxis:0.0} degrees off the camera heading");
            Assert.LessOrEqual(Mathf.Abs(offAxis), 20f, "roughly straight ahead");
        }

        private static B9OutdoorSceneContext OpenOutdoor()
        {
            EditorSceneManager.OpenScene("Assets/ARNavB9V2/Scenes/B9NavigationV2.unity", OpenSceneMode.Single);
            var outdoor = Object.FindFirstObjectByType<B9OutdoorSceneContext>(FindObjectsInactive.Include);
            Assert.NotNull(outdoor);
            return outdoor;
        }

        private static void ForceRefreshDue(B9OutdoorRouteController route)
        {
            typeof(B9OutdoorRouteController)
                .GetField("nextRefreshTime", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(route, 0f);
        }
    }
}
