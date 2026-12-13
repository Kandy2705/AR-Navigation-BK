#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using ARNavB9V2.Data;
using ARNavB9V2.Outdoor;
using Game.Features.Home;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// Places managed on the admin page (GET campus/map) become outdoor destinations in the app: the response is
    /// read, merged with the destinations built into Unity, and given anchors the outdoor route can guide to.
    /// </summary>
    [Category("TestAR")]
    public sealed class CampusMapEditModeTests
    {
        private const string CatalogPath = "Assets/ARNavB9V2/Data/Buildings/B9CampusDestinationCatalog.asset";
        private const string OutdoorMapPath = "Assets/ARNavB9V2/Data/Buildings/B9OutdoorMapDefinition.asset";

        // Shape of the live response: most buildings have no coordinates yet.
        private const string LiveShapedResponse =
            "{\"success\":true,\"message\":\"Lấy dữ liệu khuôn viên thành công\",\"data\":{\"buildings\":["
            + "{\"id\":\"b1-id\",\"name\":\"B1\",\"content\":null,\"latitude\":10.771881,\"longitude\":106.658516,"
            + "\"floors\":[{\"id\":\"f1\",\"floorNumber\":1,\"name\":\"Tầng 1\",\"floorPlanUrl\":null,\"verified\":false,"
            + "\"rooms\":[{\"id\":\"r1\",\"roomCode\":\"B1-101\",\"localX\":null}]}]},"
            + "{\"id\":\"b9-id\",\"name\":\"B9\",\"content\":\"\",\"latitude\":10.773479,\"longitude\":106.660469,\"floors\":[]},"
            + "{\"id\":\"c5-id\",\"name\":\"Tòa C5\",\"content\":\"  Mô tả thử của tòa C5.  \",\"latitude\":10.7743,\"longitude\":106.660949,\"floors\":[]},"
            + "{\"id\":\"lib-id\",\"name\":\"Thư viện\",\"content\":null,\"latitude\":null,\"longitude\":null,\"floors\":[]}"
            + "],\"generatedAt\":\"2026-12-01T08:00:00Z\"},\"errorCode\":null}";

        // Shape with campuses (each with its own ENU origin) and buildings with gates; nulls where the admin left blanks.
        private const string CampusShapedResponse =
            "{\"success\":true,\"data\":{"
            + "\"campuses\":["
            + "{\"id\":\"cs1\",\"name\":\"Cơ sở Lý Thường Kiệt\",\"address\":\"268 Lý Thường Kiệt\",\"originLatitude\":10.7734854,"
            + "\"originLongitude\":106.6590233,\"originAltitude\":null,\"radiusMeters\":600,\"buildingCount\":2},"
            + "{\"id\":\"cs2\",\"name\":\"Cơ sở Dĩ An\",\"address\":null,\"originLatitude\":10.8802,\"originLongitude\":106.8053,"
            + "\"originAltitude\":12.5,\"radiusMeters\":null,\"buildingCount\":1},"
            + "{\"id\":\"cs3\",\"name\":\"Chưa định vị\",\"originLatitude\":null,\"originLongitude\":null}"
            + "],\"buildings\":["
            + "{\"id\":\"a4-id\",\"name\":\"Tòa A9\",\"content\":null,\"campusId\":\"cs1\",\"latitude\":10.7743,\"longitude\":106.6609,"
            + "\"entrances\":["
            + "{\"id\":\"g2\",\"buildingId\":\"a4-id\",\"name\":\"Cổng 2\",\"latitude\":10.7742,\"longitude\":106.6609,\"isPrimary\":false,\"sortOrder\":2},"
            + "{\"id\":\"g1\",\"buildingId\":\"a4-id\",\"name\":\"Cổng chính\",\"latitude\":10.7743,\"longitude\":106.6608,\"isPrimary\":true,\"sortOrder\":1},"
            + "{\"id\":\"g3\",\"buildingId\":\"a4-id\",\"name\":\"Cổng phụ\",\"latitude\":null,\"longitude\":null,\"isPrimary\":null,\"sortOrder\":null}"
            + "],\"floors\":[]},"
            + "{\"id\":\"h1-id\",\"name\":\"Tòa H1\",\"content\":\"\",\"campusId\":\"cs2\",\"latitude\":10.7740,\"longitude\":106.6600,\"entrances\":[],\"floors\":[]},"
            + "{\"id\":\"c5-id\",\"name\":\"Tòa C5\",\"content\":null,\"campusId\":null,\"latitude\":10.7743,\"longitude\":106.660949,\"floors\":[]}"
            + "]},\"errorCode\":null}";

        private static IReadOnlyList<B9CampusDestinationCatalog.Destination> Authored()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<B9CampusDestinationCatalog>(CatalogPath);
            Assert.IsNotNull(catalog, CatalogPath);
            return catalog.Destinations;
        }

        [Test]
        public void Parser_ReadsBuildingsAndKeepsMissingCoordinatesMissing()
        {
            List<B9RemoteCampusPlace> places = CampusMapResponseParser.Parse(LiveShapedResponse);

            Assert.IsNotNull(places);
            CollectionAssert.AreEqual(new[] { "B1", "B9", "Tòa C5", "Thư viện" }, places.Select(p => p.Name).ToArray());
            Assert.AreEqual("b1-id", places[0].Id);
            Assert.AreEqual(10.771881, places[0].Latitude.Value, 1e-9);
            Assert.AreEqual(106.658516, places[0].Longitude.Value, 1e-9);
            Assert.IsFalse(places[3].Latitude.HasValue);
            Assert.IsFalse(places[3].Longitude.HasValue);
            Assert.IsEmpty(places[0].Description ?? string.Empty, "JsonUtility reads a null content as empty");
            Assert.AreEqual("  Mô tả thử của tòa C5.  ", places[2].Description);
        }

        [Test]
        public void PlaceInfo_FindsTheDescriptionOfThePickedPlace()
        {
            try
            {
                CampusPlaceInfo.Update(CampusMapResponseParser.Parse(LiveShapedResponse));

                Assert.AreEqual(1, CampusPlaceInfo.Count, "places with an empty description are left out");
                Assert.AreEqual("Mô tả thử của tòa C5.", CampusPlaceInfo.ForDestination("[Ngoài] Tòa C5"));
                Assert.AreEqual("Mô tả thử của tòa C5.", CampusPlaceInfo.ForDestination("[Trong] C5 · C5-201"));
                Assert.AreEqual(string.Empty, CampusPlaceInfo.ForDestination("[Trong] B9 · B9-104"));
                Assert.AreEqual(string.Empty, CampusPlaceInfo.ForDestination(null));

                CampusPlaceInfo.Update(new[] { new B9RemoteCampusPlace("x", "B2", null, null, new string('a', CampusPlaceInfo.MaxLength + 200)) });
                string shortened = CampusPlaceInfo.ForDestination("[Ngoài] B2");
                Assert.AreEqual(CampusPlaceInfo.MaxLength + 1, shortened.Length);
                StringAssert.EndsWith("…", shortened);
            }
            finally
            {
                CampusPlaceInfo.Reset();
            }
        }

        [Test]
        public void ParseMap_OldResponse_HasNoCampusesNorEntrances()
        {
            B9RemoteCampusMap map = CampusMapResponseParser.ParseMap(LiveShapedResponse);

            Assert.IsNotNull(map);
            Assert.AreEqual(0, map.Campuses.Count);
            Assert.AreEqual(4, map.Places.Count);
            Assert.IsTrue(map.Places.All(p => string.IsNullOrEmpty(p.CampusId)));
            Assert.IsTrue(map.Places.All(p => p.Entrances.Count == 0));
            Assert.AreEqual(10.771881, map.Places[0].Latitude.Value, 1e-9);
        }

        [Test]
        public void ParseMap_ReadsCampusesBuildingCampusesAndEntrances()
        {
            B9RemoteCampusMap map = CampusMapResponseParser.ParseMap(CampusShapedResponse);

            Assert.IsNotNull(map);
            CollectionAssert.AreEqual(new[] { "cs1", "cs2" }, map.Campuses.Select(c => c.Id).ToArray(),
                "a campus without an origin cannot be matched and is left out");
            B9RemoteCampus main = map.Campuses[0];
            Assert.AreEqual("Cơ sở Lý Thường Kiệt", main.Name);
            Assert.AreEqual("268 Lý Thường Kiệt", main.Address);
            Assert.AreEqual(10.7734854, main.OriginLatitude, 1e-9);
            Assert.AreEqual(106.6590233, main.OriginLongitude, 1e-9);
            Assert.AreEqual(0d, main.OriginAltitude, "null altitude reads as 0");
            Assert.AreEqual(600d, main.RadiusMeters);
            Assert.AreEqual(2, main.BuildingCount);
            Assert.AreEqual(12.5d, map.Campuses[1].OriginAltitude, 1e-9);
            Assert.AreEqual(0d, map.Campuses[1].RadiusMeters);

            CollectionAssert.AreEqual(new[] { "Tòa A9", "Tòa H1", "Tòa C5" }, map.Places.Select(p => p.Name).ToArray());
            B9RemoteCampusPlace a4 = map.Places[0];
            Assert.AreEqual("cs1", a4.CampusId);
            Assert.AreEqual(3, a4.Entrances.Count);
            Assert.AreEqual("Cổng 2", a4.Entrances[0].Name);
            Assert.AreEqual(10.7742, a4.Entrances[0].Latitude.Value, 1e-9);
            Assert.AreEqual(2, a4.Entrances[0].SortOrder);
            Assert.IsTrue(a4.Entrances[1].IsPrimary);
            Assert.IsFalse(a4.Entrances[2].Latitude.HasValue, "a gate without coordinates stays unlocated");
            Assert.IsFalse(a4.Entrances[2].IsPrimary);
            Assert.AreEqual("cs2", map.Places[1].CampusId);
            Assert.AreEqual(0, map.Places[1].Entrances.Count);
            Assert.IsTrue(string.IsNullOrEmpty(map.Places[2].CampusId));

            Assert.AreEqual(3, CampusMapResponseParser.Parse(CampusShapedResponse).Count, "Parse still gives the buildings");
        }

        [Test]
        public void Sync_AddsOnlyTheMapCampusAndGivesGatesTheirOwnPoints()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<B9CampusDestinationCatalog>(CatalogPath);
            var map = AssetDatabase.LoadAssetAtPath<B9OutdoorMapDefinition>(OutdoorMapPath);
            Assert.IsNotNull(map, OutdoorMapPath);

            var host = new GameObject("Route");
            try
            {
                var route = host.AddComponent<B9OutdoorRouteController>();
                route.Configure(null, map, null, null, null, null, string.Empty);
                route.ConfigureCampusDestinations(catalog, new List<B9OutdoorDestinationAnchor>());
                B9RemoteCampusMap campusMap = CampusMapResponseParser.ParseMap(CampusShapedResponse);

                B9CampusDestinationMerger.Result result =
                    B9CampusDestinationSync.Apply(route, null, campusMap.Places, campusMap.Campuses);

                CollectionAssert.AreEqual(new[] { "Tòa A9", "Tòa C5" }, result.Added.Select(d => d.DisplayName).ToArray(),
                    "Tòa H1 belongs to the other campus; Tòa C5 has no campus and lies on this one");
                Assert.AreEqual(1, result.OtherCampus);
                Assert.AreEqual(1, result.OffCampus);

                B9OutdoorDestinationAnchor a4 = host.GetComponentsInChildren<B9OutdoorDestinationAnchor>()
                    .Single(a => a.DestinationId == "CM-a4-id");
                CollectionAssert.AreEqual(new[] { "Cổng chính", "Cổng 2" }, a4.TargetPoints.Select(t => t.Name).ToArray());
                Vector3 gate2 = map.GpsToCampus(10.7742, 106.6609);
                Assert.AreEqual(gate2.x, a4.TargetPoints[1].Point.position.x, 20f);
                Assert.AreEqual(gate2.z, a4.TargetPoints[1].Point.position.z, 20f);

                Assert.IsTrue(route.SetOutdoorDestination("CM-a4-id"));
                Assert.AreEqual("Cổng chính", route.SelectedTargetName, "the primary gate until there is a GPS fix");
                Assert.AreEqual("Tòa A9 · Cổng chính", route.SelectedDestinationName);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not json")]
        [TestCase("{\"success\":false,\"message\":\"Unauthorized\",\"data\":null,\"errorCode\":\"UNAUTHORIZED\"}")]
        public void Parser_RejectsAnythingButASuccessfulMap(string json)
        {
            Assert.IsNull(CampusMapResponseParser.Parse(json));
        }

        [Test]
        public void Merge_KeepsBuiltInDestinationsAndAddsNewLocatedCampusPlaces()
        {
            var authored = Authored();
            var remote = new List<B9RemoteCampusPlace>
            {
                new B9RemoteCampusPlace("c5-id", "C5", 10.7743, 106.660949),
                new B9RemoteCampusPlace("b9-id", "B9", 10.773479, 106.660469),
                new B9RemoteCampusPlace("a3-id", "Tòa A3", null, null),
                new B9RemoteCampusPlace("b1-id", "B1", 10.771881, 106.658516),
                new B9RemoteCampusPlace("b1-copy", "b1 ", 10.771881, 106.658516),
                new B9RemoteCampusPlace("lib-id", "Thư viện", null, null),
                new B9RemoteCampusPlace("zero-id", "Sân tennis", 0d, 0d),
                new B9RemoteCampusPlace("far-id", "Hà Nội", 21.0285, 105.8542),
                new B9RemoteCampusPlace("blank-id", "  ", 10.7735, 106.6605),
            };

            B9CampusDestinationMerger.Result result = B9CampusDestinationMerger.Merge(authored, remote, 10.773456, 106.6604);

            CollectionAssert.AreEqual(authored.Select(d => d.Id).ToArray(),
                result.Destinations.Take(authored.Count).Select(d => d.Id).ToArray(), "built-in destinations stay first and unchanged");
            CollectionAssert.AreEqual(new[] { "B1", "C5" }, result.Added.Select(d => d.DisplayName).ToArray());
            CollectionAssert.AreEqual(new[] { "CM-b1-id", "CM-c5-id" }, result.Added.Select(d => d.Id).ToArray());
            Assert.IsTrue(result.Added.All(d => !d.IndoorNavigationAvailable));
            Assert.AreEqual(authored.Count + 2, result.Destinations.Count);
            Assert.AreEqual(2, result.AlreadyAuthored, "B9 and \"Tòa A3\" are built in");
            Assert.AreEqual(2, result.WithoutCoordinates, "Thư viện (null) and Sân tennis (0, 0)");
            Assert.AreEqual(1, result.OffCampus);
        }

        [Test]
        public void Sync_GivesNewPlacesAnchorsTheRouteCanGuideTo_WithoutTouchingTheAsset()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<B9CampusDestinationCatalog>(CatalogPath);
            var map = AssetDatabase.LoadAssetAtPath<B9OutdoorMapDefinition>(OutdoorMapPath);
            Assert.IsNotNull(map, OutdoorMapPath);
            int assetCount = catalog.Destinations.Count;

            var host = new GameObject("Route");
            try
            {
                var route = host.AddComponent<B9OutdoorRouteController>();
                route.Configure(null, map, null, null, null, null, string.Empty);
                route.ConfigureCampusDestinations(catalog, new List<B9OutdoorDestinationAnchor>());
                List<B9RemoteCampusPlace> places = CampusMapResponseParser.Parse(LiveShapedResponse);

                Assert.IsFalse(route.SetOutdoorDestination("CM-b1-id"), "unknown before the campus map arrives");

                B9CampusDestinationMerger.Result result = B9CampusDestinationSync.Apply(route, null, places);
                B9CampusDestinationSync.Apply(route, null, places);

                Assert.AreEqual(2, result.Added.Count);
                Assert.AreEqual(assetCount, catalog.Destinations.Count, "the authored asset is never changed");
                Assert.AreSame(catalog, route.AuthoredCampusDestinations);

                B9OutdoorDestinationAnchor[] anchors = host.GetComponentsInChildren<B9OutdoorDestinationAnchor>();
                Assert.AreEqual(2, anchors.Length, "a second sync adds no duplicate anchors");
                B9OutdoorDestinationAnchor b1 = anchors.Single(a => a.DestinationId == "CM-b1-id");
                Assert.AreEqual("B1", b1.DisplayName);
                Vector3 expected = map.GpsToCampus(10.771881, 106.658516);
                Assert.AreEqual(expected.x, b1.transform.position.x, 20f);
                Assert.AreEqual(expected.z, b1.transform.position.z, 20f);

                Assert.IsTrue(route.SetOutdoorDestination("CM-b1-id"));
                Assert.AreNotEqual(B9OutdoorRouteController.RouteState.NoDestination, route.State);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
#endif
