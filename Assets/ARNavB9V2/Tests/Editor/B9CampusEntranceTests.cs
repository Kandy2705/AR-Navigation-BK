using System.Collections.Generic;
using System.Linq;
using ARNavB9V2.Data;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Scene;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// Campuses with their own ENU origin and buildings with several gates (GET /campus/map): only the campus the
    /// outdoor map was built for is navigable, and the route guides to the nearest gate and arrives at any of them.
    /// </summary>
    public sealed class B9CampusEntranceTests
    {
        private const string DefinitionPath = "Assets/ARNavB9V2/Data/Buildings/B9OutdoorMapDefinition.asset";
        private const string ScenePath = "Assets/ARNavB9V2/Scenes/B9NavigationV2.unity";

        // SchoolGround map origin and B9 entrance (B9OutdoorMapDefinition.asset).
        private const double MapOriginLatitude = 10.7734854d;
        private const double MapOriginLongitude = 106.6590233d;
        private const double EntranceLatitude = 10.773456557544643d;
        private const double EntranceLongitude = 106.66042980794792d;

        private const double MetresPerDegreeLatitude = 110574d;

        [Test]
        public void GeoOrigin_GivesTheMapDefinitionsResults()
        {
            var map = AssetDatabase.LoadAssetAtPath<B9OutdoorMapDefinition>(DefinitionPath);
            Assert.NotNull(map, DefinitionPath);
            var origin = new B9GeoOrigin(MapOriginLatitude, MapOriginLongitude);

            Vector3 entrance = origin.GpsToEnu(EntranceLatitude, EntranceLongitude);
            Assert.AreEqual(153.83f, entrance.x, 0.05f);
            Assert.AreEqual(-3.19f, entrance.z, 0.05f);
            Assert.AreEqual(map.GpsToCampus(EntranceLatitude, EntranceLongitude), entrance);

            origin.EnuToGps(entrance.x, entrance.z, out double latitude, out double longitude);
            Assert.Less(B9GeoOrigin.DistanceMeters(latitude, longitude, EntranceLatitude, EntranceLongitude), 0.01d);
            Assert.AreEqual(
                B9OutdoorMapDefinition.DistanceMeters(MapOriginLatitude, MapOriginLongitude, EntranceLatitude, EntranceLongitude),
                B9GeoOrigin.DistanceMeters(MapOriginLatitude, MapOriginLongitude, EntranceLatitude, EntranceLongitude));
        }

        [Test]
        public void GeoOrigin_WithAltitude_KeepsHorizontalPositionsAndMeasuresUp()
        {
            var flat = new B9GeoOrigin(MapOriginLatitude, MapOriginLongitude);
            var raised = new B9GeoOrigin(MapOriginLatitude, MapOriginLongitude, 12d);

            Vector3 a = flat.GpsToEnu(EntranceLatitude, EntranceLongitude);
            Vector3 b = raised.GpsToEnu(EntranceLatitude, EntranceLongitude);
            Assert.Less(Vector3.Distance(a, b), 0.01f, "a point at the origin's own altitude");

            raised.GpsToEnu(MapOriginLatitude, MapOriginLongitude, 15d, out double east, out double north, out double up);
            Assert.AreEqual(0d, east, 1e-6d);
            Assert.AreEqual(0d, north, 1e-6d);
            Assert.AreEqual(3d, up, 1e-6d);
        }

        [Test]
        public void CampusMatcher_PicksTheCampusWhoseOriginIsTheMapOrigin()
        {
            var mapOrigin = new B9GeoOrigin(MapOriginLatitude, MapOriginLongitude);
            var campuses = new List<B9RemoteCampus>
            {
                new B9RemoteCampus("di-an", "Cơ sở Dĩ An", 10.8802, 106.8053, 0d, 800d),
                new B9RemoteCampus("ly-thuong-kiet", "Cơ sở Lý Thường Kiệt",
                    MapOriginLatitude + 3d / MetresPerDegreeLatitude, MapOriginLongitude, 8d, 600d),
                new B9RemoteCampus("", "No id", MapOriginLatitude, MapOriginLongitude),
            };

            Assert.IsTrue(B9CampusMatcher.TryMatch(campuses, mapOrigin, out B9RemoteCampus campus, out double offset));
            Assert.AreEqual("ly-thuong-kiet", campus.Id);
            Assert.AreEqual(3d, offset, 0.05d);
            Assert.Greater(offset, B9CampusMatcher.OriginMismatchWarningMeters, "reported, but still the map's campus");

            Assert.IsFalse(B9CampusMatcher.TryMatch(campuses.Take(1).ToList(), mapOrigin, out _, out _),
                "a campus 20 km away is not the map's");
            Assert.IsFalse(B9CampusMatcher.TryMatch(new List<B9RemoteCampus>(), mapOrigin, out _, out _));
            Assert.IsFalse(B9CampusMatcher.TryMatch(null, mapOrigin, out _, out _));
        }

        [Test]
        public void ResolveMapCampusId_IsNullWithoutCampusesAndTheMatchOtherwise()
        {
            var map = AssetDatabase.LoadAssetAtPath<B9OutdoorMapDefinition>(DefinitionPath);
            Assert.NotNull(map, DefinitionPath);

            Assert.IsNull(B9CampusDestinationSync.ResolveMapCampusId(null, map));
            Assert.IsNull(B9CampusDestinationSync.ResolveMapCampusId(new List<B9RemoteCampus>(), map));
            Assert.AreEqual("main", B9CampusDestinationSync.ResolveMapCampusId(
                new[] { new B9RemoteCampus("other", "Other", 10.8802, 106.8053), new B9RemoteCampus(" main ", "Main", MapOriginLatitude, MapOriginLongitude) },
                map));
            Assert.IsNull(B9CampusDestinationSync.ResolveMapCampusId(
                new[] { new B9RemoteCampus("other", "Other", 10.8802, 106.8053) }, map),
                "no campus matches: places are checked by distance only, as before campuses");
        }

        [Test]
        public void Merge_LeavesOutPlacesOfOtherCampusesAndKeepsUnassignedOnes()
        {
            var remote = new List<B9RemoteCampusPlace>
            {
                new B9RemoteCampusPlace("a4", "Tòa A4", 10.7743, 106.6609, null, "main", null),
                new B9RemoteCampusPlace("h1", "Tòa H1", 10.7740, 106.6600, null, "di-an", null),
                new B9RemoteCampusPlace("c5", "Tòa C5", 10.7743, 106.660949),
            };

            B9CampusDestinationMerger.Result result = B9CampusDestinationMerger.Merge(
                null, remote, EntranceLatitude, EntranceLongitude,
                B9CampusDestinationMerger.DefaultMaxDistanceMeters, "MAIN");

            CollectionAssert.AreEqual(new[] { "Tòa A4", "Tòa C5" }, result.Added.Select(d => d.DisplayName).ToArray());
            Assert.AreEqual(1, result.OffCampus);
            Assert.AreEqual(1, result.OtherCampus);

            B9CampusDestinationMerger.Result withoutCampus = B9CampusDestinationMerger.Merge(
                null, remote, EntranceLatitude, EntranceLongitude);
            Assert.AreEqual(3, withoutCampus.Added.Count, "without a matched campus every place on the map is kept");
            Assert.AreEqual(0, withoutCampus.OtherCampus);
        }

        [Test]
        public void Merge_TurnsEntrancesIntoTargetPointsPrimaryFirst()
        {
            var a4Gates = new List<B9RemoteCampusEntrance>
            {
                new B9RemoteCampusEntrance("g3", "Cổng 3", 10.77445, 106.66102, false, 3),
                new B9RemoteCampusEntrance("g2", "Cổng 2", 10.77420, 106.66090, false, 1),
                new B9RemoteCampusEntrance("gx", "Chưa định vị", null, null, false, 0),
                new B9RemoteCampusEntrance("g1", "Cổng chính", 10.77430, 106.66080, true, 2),
                new B9RemoteCampusEntrance("far", "Hà Nội", 21.0285, 105.8542, false, 4),
            };
            var remote = new List<B9RemoteCampusPlace>
            {
                new B9RemoteCampusPlace("a4", "Tòa A4", 10.7743, 106.6609, null, null, a4Gates),
                // No building point, but a located gate: still navigable.
                new B9RemoteCampusPlace("b2", "Tòa B2", null, null, null, null,
                    new[] { new B9RemoteCampusEntrance("b2g", "Cổng B2", 10.7729, 106.6597, true) }),
                // No gates: the building's own point.
                new B9RemoteCampusPlace("c5", "Tòa C5", 10.7743, 106.660949, null, null, new B9RemoteCampusEntrance[0]),
                // Only far-off gates: off campus.
                new B9RemoteCampusPlace("hn", "Tòa HN", null, null, null, null,
                    new[] { new B9RemoteCampusEntrance("hng", "Cổng", 21.0285, 105.8542) }),
                // Nothing located at all.
                new B9RemoteCampusPlace("lib", "Thư viện", null, null, null, null,
                    new[] { new B9RemoteCampusEntrance("libg", "Cổng", null, null) }),
            };

            B9CampusDestinationMerger.Result result = B9CampusDestinationMerger.Merge(
                null, remote, EntranceLatitude, EntranceLongitude);

            CollectionAssert.AreEqual(new[] { "Tòa A4", "Tòa B2", "Tòa C5" }, result.Added.Select(d => d.DisplayName).ToArray());
            Assert.AreEqual(1, result.OffCampus);
            Assert.AreEqual(1, result.WithoutCoordinates);

            B9CampusDestinationCatalog.Destination a4 = result.Added[0];
            Assert.IsTrue(a4.HasAlternativeTargets);
            CollectionAssert.AreEqual(new[] { "Cổng chính", "Cổng 2", "Cổng 3" }, a4.TargetPoints.Select(p => p.Name).ToArray(),
                "primary first, then by sort order; unlocated and far-off gates dropped");
            Assert.IsTrue(a4.TargetPoints[0].IsPrimary);
            Assert.AreEqual(10.77430, a4.Latitude, 1e-9, "the destination's own point is the primary gate");
            Assert.AreEqual(106.66080, a4.Longitude, 1e-9);

            B9CampusDestinationCatalog.Destination b2 = result.Added[1];
            Assert.IsFalse(b2.HasAlternativeTargets, "a single gate is a single point");
            Assert.AreEqual(10.7729, b2.Latitude, 1e-9);

            B9CampusDestinationCatalog.Destination c5 = result.Added[2];
            Assert.IsFalse(c5.HasAlternativeTargets);
            Assert.AreEqual(0, c5.TargetPoints.Count);
            Assert.AreEqual(10.7743, c5.Latitude, 1e-9);
        }

        [Test]
        public void TryLevelMapRotation_TurnsAMapStoodOnItsSideBackToLevel()
        {
            // Camera looking north, map turned 90 degrees about that view axis (the 13/12 night trial: route at the sky).
            Quaternion tilted = Quaternion.AngleAxis(90f, Vector3.forward) * Quaternion.Euler(0f, 30f, 0f);
            Assert.IsTrue(ARNavB9V2.Vps.B9VpsTransitionController.TryLevelMapRotation(tilted, Vector3.forward, out Quaternion correction));
            Quaternion leveled = correction * tilted;
            Assert.Less(Vector3.Angle(leveled * Vector3.up, Vector3.up), 0.5f);
            Assert.AreEqual(30f, leveled.eulerAngles.y, 0.5f, "the heading is kept");

            Assert.IsFalse(ARNavB9V2.Vps.B9VpsTransitionController.TryLevelMapRotation(
                Quaternion.Euler(8f, 120f, -5f), Vector3.forward, out _), "a near-level map is left alone");
        }

        [Test]
        public void ShouldRetreatFromEntry_OnlyWhenFarFromTheEntryForAWhile()
        {
            // The 13/12 trial: PDR left the outer volume 0.2 m and 0.4 s after the entry began and went back to GPS.
            Assert.IsFalse(ARNavB9V2.Reliability.B9ReliableNavigationController.ShouldRetreatFromEntry(0.2f, 0.4f, 6f, 3f));
            Assert.IsFalse(ARNavB9V2.Reliability.B9ReliableNavigationController.ShouldRetreatFromEntry(8f, 1f, 6f, 3f), "not long enough");
            Assert.IsFalse(ARNavB9V2.Reliability.B9ReliableNavigationController.ShouldRetreatFromEntry(2f, 10f, 6f, 3f), "not far enough");
            Assert.IsTrue(ARNavB9V2.Reliability.B9ReliableNavigationController.ShouldRetreatFromEntry(7f, 3.5f, 6f, 3f));
        }

        [Test]
        public void ChooseTargetIndex_PrefersAReachableGateOverACloserUnreachableOne()
        {
            // 20 m in a straight line but off the NavMesh, against a walked 85 m path: the walked one wins.
            float unreachable = B9OutdoorRouteController.UnreachablePenaltyMeters + 20f;
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { unreachable, 85f }, -1, 5f));
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { unreachable, 85f }, 0, 5f),
                "the margin does not keep an unreachable gate");
            Assert.AreEqual(0, B9OutdoorRouteController.ChooseTargetIndex(
                new[] { unreachable, B9OutdoorRouteController.UnreachablePenaltyMeters + 60f }, -1, 5f),
                "with no reachable gate the nearest in a straight line is used");
        }

        [Test]
        public void ChooseTargetIndex_PicksTheNearestAndOnlySwitchesForAClearlyNearerGate()
        {
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { 80f, 30f, 55f }, -1, 5f));
            Assert.AreEqual(0, B9OutdoorRouteController.ChooseTargetIndex(new[] { 33f, 30f }, 0, 5f), "3 m is within the margin");
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { 40f, 30f }, 0, 5f));
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { float.PositiveInfinity, 30f }, 0, 5f),
                "an unreachable current gate is left");
            Assert.AreEqual(1, B9OutdoorRouteController.ChooseTargetIndex(new[] { float.NaN, float.PositiveInfinity }, 1, 5f));
            Assert.AreEqual(0, B9OutdoorRouteController.ChooseTargetIndex(new[] { float.NaN, float.PositiveInfinity }, -1, 5f));
            Assert.AreEqual(-1, B9OutdoorRouteController.ChooseTargetIndex(new float[0], -1, 5f));
        }

        [Test]
        public void ArrivedTargetIndex_IsTheNearestGateWithinTheRadius()
        {
            var host = new GameObject("Gates");
            try
            {
                var origin = new B9GeoOrigin(MapOriginLatitude, MapOriginLongitude);
                var gates = new List<B9OutdoorDestinationAnchor.TargetPoint>();
                foreach (Vector3 position in new[] { new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 0f), new Vector3(108f, 0f, 0f) })
                {
                    origin.EnuToGps(position.x, position.z, out double latitude, out double longitude);
                    var point = new GameObject("Gate").transform;
                    point.SetParent(host.transform, false);
                    point.position = position;
                    gates.Add(new B9OutdoorDestinationAnchor.TargetPoint("Gate", latitude, longitude, point));
                }

                origin.EnuToGps(103f, 0f, out double userLatitude, out double userLongitude);
                Assert.AreEqual(1, B9OutdoorRouteController.ArrivedTargetIndex(gates, userLatitude, userLongitude, 12f));
                origin.EnuToGps(50f, 0f, out userLatitude, out userLongitude);
                Assert.AreEqual(-1, B9OutdoorRouteController.ArrivedTargetIndex(gates, userLatitude, userLongitude, 12f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void OutdoorRoute_GuidesToTheNearestGateAndArrivesAtAnyGate()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            B9OutdoorSceneContext outdoor = Object.FindFirstObjectByType<B9OutdoorSceneContext>(
                FindObjectsInactive.Include);
            Assert.NotNull(outdoor);
            B9OutdoorMapDefinition map = outdoor.OutdoorMap;
            B9OutdoorRouteController route = outdoor.RouteController;

            // Primary gate at the B9 entrance; a second gate ~20 m from the editor mock start, ~85 m further north.
            Vector3 primary = map.EntranceCampusPosition;
            Vector3 second = map.EditorMockStartCampusPosition + new Vector3(0f, 0f, 20f);
            map.CampusToGps(primary, out double primaryLatitude, out double primaryLongitude);
            map.CampusToGps(second, out double secondLatitude, out double secondLongitude);
            var places = new List<B9RemoteCampusPlace>
            {
                new B9RemoteCampusPlace("test-gates", "Tòa Thử Cổng", primaryLatitude, primaryLongitude, null, "main",
                    new[]
                    {
                        new B9RemoteCampusEntrance("g2", "Cổng 2", secondLatitude, secondLongitude, false, 2),
                        new B9RemoteCampusEntrance("g1", "Cổng chính", primaryLatitude, primaryLongitude, true, 1),
                    }),
            };
            var campuses = new[] { new B9RemoteCampus("main", "Main", map.OriginLatitude, map.OriginLongitude) };

            B9CampusDestinationMerger.Result result = B9CampusDestinationSync.Apply(route, null, places, campuses);
            Assert.AreEqual(1, result.Added.Count);
            B9OutdoorDestinationAnchor anchor = route.GetComponentsInChildren<B9OutdoorDestinationAnchor>(true)
                .Single(a => a.DestinationId == "CM-test-gates");
            Assert.AreEqual(2, anchor.TargetPoints.Count);
            Assert.AreEqual("Cổng chính", anchor.TargetPoints[0].Name);

            outdoor.LocationProvider.SetSimulatedCampusPosition(map.EditorMockStartCampusPosition);
            Assert.IsTrue(route.SetOutdoorDestination("CM-test-gates"));
            route.RefreshNow();
            Assert.AreEqual(1, route.ActiveTargetIndex, "the nearer gate, not the primary one");
            Assert.AreEqual("Cổng 2", route.SelectedTargetName);
            Assert.AreEqual("Tòa Thử Cổng · Cổng 2", route.SelectedDestinationName);
            Assert.AreEqual(anchor.TargetPoints[1].Point.position, route.ActiveDestinationPosition);
            Assert.IsFalse(route.HasArrivedAtDestination);

            outdoor.LocationProvider.SetSimulatedCampusPosition(primary);
            route.RefreshNow();
            Assert.IsTrue(route.HasArrivedAtDestination, "reaching any gate is arriving");
            Assert.AreEqual("Cổng chính", route.SelectedTargetName);

            route.CancelNavigation();
            Assert.AreEqual(-1, route.ActiveTargetIndex);
            Assert.AreEqual(string.Empty, route.SelectedTargetName);
        }
    }
}
