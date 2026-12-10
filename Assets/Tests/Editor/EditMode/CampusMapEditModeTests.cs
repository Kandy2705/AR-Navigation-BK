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
