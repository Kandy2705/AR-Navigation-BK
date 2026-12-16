using System.Collections.Generic;
using ARNavB9V2.Handover;
using NUnit.Framework;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// The handover geometry of a building: the outer volume where GPS is frozen, the inner volume where VPS starts,
    /// and the portal pairs bridging campus and MultiSet map coordinates. Built from plain GameObjects: a Map Space
    /// offset from the campus proxy, two nested trigger boxes and one primary doorway.
    /// </summary>
    public sealed class B9BuildingTransitionGeometryTests
    {
        private readonly List<GameObject> spawned = new List<GameObject>();

        private Transform mapSpace;
        private Transform campusProxy;
        private Transform campusModel;
        private B9HandoverVolume outer;
        private B9HandoverVolume inner;
        private B9PortalAnchor portal;
        private B9BuildingTransitionGeometry geometry;

        [SetUp]
        public void SetUp()
        {
            mapSpace = Create("Map Space").transform;
            mapSpace.SetPositionAndRotation(new Vector3(100f, 0f, 0f), Quaternion.Euler(0f, 30f, 0f));
            campusProxy = Create("Campus Proxy").transform;
            campusProxy.SetPositionAndRotation(new Vector3(10f, 0f, 20f), Quaternion.Euler(0f, -15f, 0f));
            campusModel = Create("Campus Model", campusProxy).transform;

            outer = Volume("Outer", B9HandoverVolume.VolumeKind.OuterHandover, new Vector3(20f, 10f, 20f));
            inner = Volume("Inner", B9HandoverVolume.VolumeKind.InnerLocalization, new Vector3(10f, 5f, 10f));

            portal = Portal("B9-MAIN", true, new Vector3(2f, 0f, 3f), 40f);
            geometry = Create("Geometry").AddComponent<B9BuildingTransitionGeometry>();
            Configure(portal);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = spawned.Count - 1; i >= 0; i--)
            {
                if (spawned[i] != null)
                    Object.DestroyImmediate(spawned[i]);
            }
            spawned.Clear();
        }

        [Test]
        public void ValidateConfiguration_WhenProxyAndMapAgreeAtThePortal_Passes()
        {
            Assert.IsTrue(geometry.ValidateConfiguration(out string reason), reason);
            Assert.AreEqual(string.Empty, reason);
            Assert.AreSame(mapSpace, geometry.MapSpace);
            Assert.AreSame(campusProxy, geometry.CampusProxyRoot);
            Assert.AreSame(campusModel, geometry.CampusModelProxy);
            Assert.AreSame(outer, geometry.OuterHandoverVolume);
            Assert.AreSame(inner, geometry.InnerLocalizationVolume);
            Assert.AreEqual(1, geometry.Portals.Count);
        }

        [Test]
        public void ValidateConfiguration_ReportsEachMissingPart()
        {
            AssertInvalid(null, campusProxy, campusModel, outer, inner, new[] { portal }, "Map Space is missing");
            AssertInvalid(mapSpace, null, campusModel, outer, inner, new[] { portal }, "campus proxy is missing");
            AssertInvalid(mapSpace, campusProxy, null, outer, inner, new[] { portal }, "scan model is missing");
            AssertInvalid(mapSpace, campusProxy, campusModel, null, inner, new[] { portal }, "Outer handover volume is missing");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, null, new[] { portal }, "Inner localization volume is missing");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new B9PortalAnchor[0], "no portal pairs");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, null, "no portal pairs");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new B9PortalAnchor[] { null }, "Portal 0 is missing");
        }

        [Test]
        public void ValidateConfiguration_RejectsVolumesOfTheWrongKindOrShape()
        {
            B9HandoverVolume empty = Create("Empty").AddComponent<B9HandoverVolume>();
            empty.Configure(B9HandoverVolume.VolumeKind.OuterHandover, null);
            AssertInvalid(mapSpace, campusProxy, campusModel, empty, inner, new[] { portal }, "has no collider segments");
            AssertInvalid(mapSpace, campusProxy, campusModel, inner, inner, new[] { portal }, "Outer volume has the wrong kind");

            empty.Configure(B9HandoverVolume.VolumeKind.InnerLocalization, null);
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, empty, new[] { portal }, "has no collider segments");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, outer, new[] { portal }, "Inner volume has the wrong kind");
        }

        [Test]
        public void ValidateConfiguration_RejectsPortalSetsWithoutExactlyOnePrimary()
        {
            B9PortalAnchor side = Portal("B9-SIDE", false, new Vector3(-3f, 0f, 1f), 0f);
            B9PortalAnchor otherPrimary = Portal("B9-BACK", true, new Vector3(-3f, 0f, -2f), 0f);
            B9PortalAnchor duplicate = Portal("b9-main", false, new Vector3(1f, 0f, 1f), 0f);
            B9PortalAnchor broken = Create("Broken").AddComponent<B9PortalAnchor>();
            broken.Configure("B9-BROKEN", "Broken", "F1", false, null, null);

            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new[] { side }, "exactly one primary portal, found 0");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new[] { portal, otherPrimary }, "found 2");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new[] { portal, duplicate }, "Duplicate portal ID: b9-main");
            AssertInvalid(mapSpace, campusProxy, campusModel, outer, inner, new[] { portal, broken }, "B9-BROKEN outdoor anchor is missing");
            Configure(portal, side);
            Assert.IsTrue(geometry.ValidateConfiguration(out string reason), reason);
        }

        [Test]
        public void ValidateConfiguration_WhenTheCampusProxyIsMisaligned_ReportsTheError()
        {
            portal.OutdoorCampusAnchor.position += new Vector3(0.5f, 0f, 0f);

            Assert.IsFalse(geometry.ValidateConfiguration(out string reason));
            StringAssert.Contains("misaligned with B9-MAIN", reason);
            StringAssert.Contains("position error=0.500m", reason);

            portal.OutdoorCampusAnchor.position -= new Vector3(0.5f, 0f, 0f);
            portal.OutdoorCampusAnchor.rotation *= Quaternion.Euler(0f, 2f, 0f);
            Assert.IsFalse(geometry.ValidateConfiguration(out reason));
            StringAssert.Contains("rotation error=2.00deg", reason);
        }

        [Test]
        public void ValidateConfiguration_WhenTheInnerVolumeSticksOut_RejectsIt()
        {
            inner.Segments[0].transform.position += new Vector3(8f, 0f, 0f);

            Assert.IsFalse(geometry.ValidateConfiguration(out string reason));
            StringAssert.Contains("does not contain the inner", reason);
        }

        [Test]
        public void ValidateConfiguration_WhenAnInnerSegmentIsDestroyed_RejectsIt()
        {
            BoxCollider extra = Create("Inner extra", campusProxy).AddComponent<BoxCollider>();
            extra.isTrigger = true;
            inner.Configure(B9HandoverVolume.VolumeKind.InnerLocalization, new[] { inner.Segments[0], extra });
            Assert.IsTrue(geometry.ValidateConfiguration(out string reason), reason);

            Object.DestroyImmediate(extra.gameObject);

            Assert.IsFalse(geometry.ValidateConfiguration(out reason));
            Assert.AreEqual("InnerLocalization segment 1 is missing", reason);
        }

        [Test]
        public void Containment_InCampusAndMapSpace_FollowsTheNestedVolumes()
        {
            Vector3 centre = campusProxy.position;
            Vector3 band = campusProxy.TransformPoint(new Vector3(7.5f, 0f, 0f));
            Vector3 outside = campusProxy.TransformPoint(new Vector3(12f, 0f, 0f));

            Assert.IsTrue(geometry.ContainsInnerCampusPoint(centre));
            Assert.IsTrue(geometry.ContainsOuterCampusPoint(centre));
            Assert.IsFalse(geometry.ContainsInnerCampusPoint(band));
            Assert.IsTrue(geometry.ContainsOuterCampusPoint(band));
            Assert.IsFalse(geometry.ContainsOuterCampusPoint(outside));

            Vector3 mapCentre = portal.CampusToMapWorldPoint(centre);
            Vector3 mapBand = portal.CampusToMapWorldPoint(band);
            Assert.IsTrue(geometry.ContainsInnerMapWorldPoint(mapCentre));
            Assert.IsFalse(geometry.ContainsInnerMapWorldPoint(mapBand));
            Assert.IsTrue(geometry.ContainsOuterMapWorldPoint(mapBand));
            Assert.IsFalse(geometry.ContainsOuterMapWorldPoint(portal.CampusToMapWorldPoint(outside)));
            Assert.IsTrue(geometry.ContainsInnerMapWorldPoint(mapCentre, portal), "explicit portal");
        }

        [Test]
        public void Containment_WithoutVolumesOrPortals_IsAlwaysFalse()
        {
            geometry.Configure(mapSpace, campusProxy, campusModel, null, null, null);

            Assert.IsNull(geometry.PrimaryPortal);
            Assert.IsFalse(geometry.ContainsOuterCampusPoint(campusProxy.position));
            Assert.IsFalse(geometry.ContainsInnerCampusPoint(campusProxy.position));
            Assert.IsFalse(geometry.ContainsOuterMapWorldPoint(mapSpace.position));
            Assert.IsFalse(geometry.ContainsInnerMapWorldPoint(mapSpace.position));
        }

        [Test]
        public void PrimaryPortal_PrefersThePrimaryAndFallsBackToTheFirst()
        {
            B9PortalAnchor side = Portal("B9-SIDE", false, new Vector3(-3f, 0f, 1f), 0f);
            B9PortalAnchor back = Portal("B9-BACK", false, new Vector3(-3f, 0f, -2f), 0f);

            Configure(null, side, portal);
            Assert.AreSame(portal, geometry.PrimaryPortal);

            Configure(side, back);
            Assert.AreSame(side, geometry.PrimaryPortal, "no primary: the first portal");
        }

        [Test]
        public void TryGetPortal_MatchesTheIdIgnoringCaseAndSpaces()
        {
            B9PortalAnchor side = Portal("B9-SIDE", false, new Vector3(-3f, 0f, 1f), 0f);
            Configure(null, portal, side);

            Assert.IsTrue(geometry.TryGetPortal("  b9-side ", out B9PortalAnchor found));
            Assert.AreSame(side, found);
            Assert.IsFalse(geometry.TryGetPortal("B9-ROOF", out found));
            Assert.IsNull(found);
            Assert.IsFalse(geometry.TryGetPortal("   ", out _));
            Assert.IsFalse(geometry.TryGetPortal(null, out _));
        }

        [Test]
        public void TryGetNearestPortal_PicksTheClosestDoorwayInEachSpace()
        {
            B9PortalAnchor side = Portal("B9-SIDE", false, new Vector3(-3f, 0f, 1f), 0f);
            B9PortalAnchor broken = Create("Broken").AddComponent<B9PortalAnchor>();
            broken.Configure("B9-BROKEN", "Broken", "F1", false, null, null);
            Configure(null, broken, portal, side);

            Assert.IsTrue(geometry.TryGetNearestCampusPortal(
                side.OutdoorCampusAnchor.position + Vector3.right * 0.3f, out B9PortalAnchor nearest));
            Assert.AreSame(side, nearest);
            Assert.IsTrue(geometry.TryGetNearestCampusPortal(portal.OutdoorCampusAnchor.position, out nearest));
            Assert.AreSame(portal, nearest);

            Assert.IsTrue(geometry.TryGetNearestMapPortal(side.IndoorMapAnchor.position + Vector3.forward * 0.3f, out nearest));
            Assert.AreSame(side, nearest);
            Assert.IsTrue(geometry.TryGetNearestMapPortal(portal.IndoorMapAnchor.position, out nearest));
            Assert.AreSame(portal, nearest);

            Configure(broken);
            Assert.IsFalse(geometry.TryGetNearestCampusPortal(Vector3.zero, out nearest));
            Assert.IsNull(nearest);
            Assert.IsFalse(geometry.TryGetNearestMapPortal(Vector3.zero, out nearest));
        }

        // ---- B9HandoverVolume ----

        [Test]
        public void HandoverVolume_ValidateConfiguration_RejectsBrokenSegments()
        {
            B9HandoverVolume volume = Create("Volume").AddComponent<B9HandoverVolume>();
            BoxCollider box = Create("Box", volume.transform).AddComponent<BoxCollider>();

            volume.Configure(B9HandoverVolume.VolumeKind.InnerLocalization, new BoxCollider[] { null });
            Assert.IsFalse(volume.ValidateConfiguration(out string reason));
            Assert.AreEqual("InnerLocalization segment 0 is missing", reason);

            volume.Configure(B9HandoverVolume.VolumeKind.InnerLocalization, new[] { box });
            Assert.IsFalse(volume.ValidateConfiguration(out reason));
            Assert.AreEqual("InnerLocalization segment 0 must be a trigger", reason);

            box.isTrigger = true;
            box.size = new Vector3(2f, 0f, 2f);
            Assert.IsFalse(volume.ValidateConfiguration(out reason));
            Assert.AreEqual("InnerLocalization segment 0 has invalid size", reason);

            box.size = Vector3.one;
            Assert.IsTrue(volume.ValidateConfiguration(out reason), reason);
            Assert.AreEqual(B9HandoverVolume.VolumeKind.InnerLocalization, volume.Kind);
        }

        [Test]
        public void HandoverVolume_ContainsPoint_TransformsFromTheSourceSpace()
        {
            Transform source = Create("Source").transform;
            source.SetPositionAndRotation(campusProxy.position + new Vector3(0f, 0f, -30f), Quaternion.identity);

            Assert.IsTrue(outer.ContainsPoint(new Vector3(0f, 0f, 30f), source), "source-local point at the centre");
            Assert.IsFalse(outer.ContainsPoint(new Vector3(0f, 0f, 30f), null), "world point far from the volume");
            Assert.IsTrue(outer.ContainsPoint(campusProxy.position, null));
        }

        [Test]
        public void HandoverVolume_IgnoresDisabledAndInactiveSegments()
        {
            Vector3 centre = campusProxy.position;
            BoxCollider box = inner.Segments[0];

            box.enabled = false;
            Assert.IsFalse(inner.ContainsWorldPoint(centre));
            Assert.IsTrue(float.IsPositiveInfinity(inner.DistanceToWorldPoint(centre)));

            box.enabled = true;
            box.gameObject.SetActive(false);
            Assert.IsFalse(inner.ContainsWorldPoint(centre));

            box.gameObject.SetActive(true);
            inner.Configure(B9HandoverVolume.VolumeKind.InnerLocalization, new[] { null, box });
            Assert.IsTrue(inner.ContainsWorldPoint(centre), "a missing segment is skipped");
        }

        [Test]
        public void HandoverVolume_DistanceToWorldPoint_IsZeroInsideAndTheGapOutside()
        {
            Vector3 outside = campusProxy.TransformPoint(new Vector3(0f, 0f, 9f));

            Assert.AreEqual(0f, inner.DistanceToWorldPoint(campusProxy.position), 1e-4f);
            Assert.AreEqual(4f, inner.DistanceToWorldPoint(outside), 0.01f);
        }

        // ---- B9PortalAnchor ----

        [Test]
        public void PortalAnchor_Configure_FillsBlankValuesWithDefaults()
        {
            B9PortalAnchor anchor = Create("Anchor").AddComponent<B9PortalAnchor>();

            anchor.Configure("  ", null, " ", false, null, null);

            Assert.AreEqual("B9-PORTAL", anchor.PortalId);
            Assert.AreEqual("B9-PORTAL", anchor.DisplayName);
            Assert.AreEqual("F1", anchor.FloorId);
            Assert.IsFalse(anchor.Primary);

            anchor.Configure(" B9-SIDE ", " Cửa hông ", " F2 ", true, campusProxy, mapSpace);
            Assert.AreEqual("B9-SIDE", anchor.PortalId);
            Assert.AreEqual("Cửa hông", anchor.DisplayName);
            Assert.AreEqual("F2", anchor.FloorId);
            Assert.IsTrue(anchor.Primary);
        }

        [Test]
        public void PortalAnchor_WithoutAPair_LeavesPointsAndRotationsUnchanged()
        {
            B9PortalAnchor anchor = Create("Anchor").AddComponent<B9PortalAnchor>();
            anchor.Configure("B9-X", "X", "F1", false, campusProxy, null);
            var point = new Vector3(3f, 1f, -2f);
            Quaternion rotation = Quaternion.Euler(0f, 70f, 0f);

            Assert.AreEqual(point, anchor.CampusToMapWorldPoint(point));
            Assert.AreEqual(point, anchor.MapWorldToCampusPoint(point));
            Assert.AreEqual(rotation, anchor.CampusToMapWorldRotation(rotation));
            Assert.AreEqual(rotation, anchor.MapWorldToCampusRotation(rotation));
        }

        [Test]
        public void PortalAnchor_MapsTheDoorwayOntoItsPartner()
        {
            Assert.That(Vector3.Distance(
                portal.CampusToMapWorldPoint(portal.OutdoorCampusAnchor.position),
                portal.IndoorMapAnchor.position), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(
                portal.CampusToMapWorldRotation(portal.OutdoorCampusAnchor.rotation),
                portal.IndoorMapAnchor.rotation), Is.LessThan(0.01f));
            Vector3 oneMetreOut = portal.OutdoorCampusAnchor.position + portal.OutdoorCampusAnchor.forward;
            Assert.AreEqual(1f, Vector3.Distance(
                portal.CampusToMapWorldPoint(oneMetreOut), portal.IndoorMapAnchor.position), 1e-4f);
        }

        [Test]
        public void PortalAnchor_ValidateConfiguration_ReportsTheMissingPart()
        {
            B9PortalAnchor anchor = Create("Anchor").AddComponent<B9PortalAnchor>();
            anchor.Configure("B9-X", "X", "F1", false, null, mapSpace);
            Assert.IsFalse(anchor.ValidateConfiguration(out string reason));
            Assert.AreEqual("B9-X outdoor anchor is missing", reason);

            anchor.Configure("B9-X", "X", "F1", false, campusProxy, null);
            Assert.IsFalse(anchor.ValidateConfiguration(out reason));
            Assert.AreEqual("B9-X indoor anchor is missing", reason);

            TestAccess.Set(anchor, "portalId", " ");
            Assert.IsFalse(anchor.ValidateConfiguration(out reason));
            Assert.AreEqual("Portal ID is empty", reason);

            Assert.IsTrue(portal.ValidateConfiguration(out reason), reason);
        }

        private void AssertInvalid(
            Transform map,
            Transform proxy,
            Transform model,
            B9HandoverVolume outerVolume,
            B9HandoverVolume innerVolume,
            IReadOnlyList<B9PortalAnchor> portals,
            string expected)
        {
            geometry.Configure(map, proxy, model, outerVolume, innerVolume, portals);
            Assert.IsFalse(geometry.ValidateConfiguration(out string reason), expected);
            StringAssert.Contains(expected, reason);
        }

        private void Configure(params B9PortalAnchor[] portals)
        {
            geometry.Configure(mapSpace, campusProxy, campusModel, outer, inner, portals);
        }

        private B9HandoverVolume Volume(string name, B9HandoverVolume.VolumeKind kind, Vector3 size)
        {
            B9HandoverVolume volume = Create(name, campusProxy).AddComponent<B9HandoverVolume>();
            BoxCollider box = Create(name + " segment", volume.transform).AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            volume.Configure(kind, new[] { box });
            return volume;
        }

        /// <summary>A doorway at <paramref name="mapLocal"/> in Map Space whose campus twin sits at the same proxy-local pose.</summary>
        private B9PortalAnchor Portal(string id, bool primary, Vector3 mapLocal, float yaw)
        {
            Transform indoor = Create(id + " indoor", mapSpace).transform;
            indoor.localPosition = mapLocal;
            indoor.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Transform outdoorAnchor = Create(id + " outdoor", campusProxy).transform;
            outdoorAnchor.localPosition = mapLocal;
            outdoorAnchor.localRotation = Quaternion.Euler(0f, yaw, 0f);
            B9PortalAnchor anchor = Create(id).AddComponent<B9PortalAnchor>();
            anchor.Configure(id, id + " door", "F1", primary, outdoorAnchor, indoor);
            return anchor;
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
