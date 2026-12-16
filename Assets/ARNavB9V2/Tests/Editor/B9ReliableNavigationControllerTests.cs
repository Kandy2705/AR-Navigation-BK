using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ARNavB9V2.Experiment;
using ARNavB9V2.Handover;
using ARNavB9V2.Indoor;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Reliability;
using ARNavB9V2.Scene;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using NavState = ARNavB9V2.Reliability.B9NavigationState;
using VpsState = ARNavB9V2.Vps.B9VpsTransitionController.TransitionState;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// HARMONY end to end on the shipped scene: GPS outdoors, GPS frozen and PDR started at the outer volume, VPS
    /// requested at the inner volume (or after the PDR hold), indoor navigation after an accepted MultiSet pose,
    /// recovery after a failed scan, the PDR arrival and 30 s approximate fallbacks, and the exit back to GPS only
    /// after the GPS quality, continuity and dwell gates pass. Destination changes are checked in every state.
    /// </summary>
    public sealed class B9ReliableNavigationControllerTests
    {
        private readonly List<GameObject> spawned = new List<GameObject>();
        private B9HandoverSceneRig rig;

        private B9ReliableNavigationController Nav => rig.Reliable;
        private B9OutdoorRouteController Route => rig.Outdoor.RouteController;

        [SetUp]
        public void SetUp()
        {
            rig = B9HandoverSceneRig.Open();
        }

        [TearDown]
        public void TearDown()
        {
            rig?.Dispose();
            rig = null;
            foreach (GameObject gameObject in spawned)
            {
                if (gameObject != null)
                    Object.DestroyImmediate(gameObject);
            }
            spawned.Clear();
        }

        // ---------------- Outdoor ----------------

        [Test]
        public void Boot_StartsOutdoorOnGps()
        {
            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual(B9PoseSource.Gps, Nav.ActiveSource);
            Assert.AreEqual("GPS", Nav.CandidateSource);
            Assert.AreEqual("boot", Nav.DecisionReason);
            Assert.AreEqual("B9", Nav.ActiveBuildingId);
            Assert.AreEqual(string.Empty, Nav.ActiveExitName);
            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.IsFalse(Nav.PdrFallbackDestinationArrived);
            Assert.AreEqual(2, Nav.RequiredStableExitGpsSamples);
            Assert.AreEqual(0, Nav.StableExitGpsSamples);
            Assert.GreaterOrEqual(Nav.StateAgeSeconds, 0f);
            Assert.AreEqual(0f, Nav.GpsStableSeconds);

            B9HandoverGateParameters gate = Nav.CurrentGateParameters;
            Assert.AreEqual(0.70f, gate.GpsThreshold, 1e-5f);
            Assert.AreEqual(0.72f, gate.VpsThreshold, 1e-5f);
            Assert.AreEqual(3f, gate.GpsDwellSeconds, 1e-5f);
            Assert.AreEqual(2f, gate.VpsDwellSeconds, 1e-5f);

            var position = new Vector3(40f, 0f, 12f);
            rig.SetGps(position);
            Assert.AreEqual(position, Nav.CurrentCampusPosition);
            Assert.Less(Vector3.Distance(rig.CampusToMap(position), Nav.CurrentMapWorldPosition), 1e-3f);
        }

        [Test]
        public void Outdoor_AwayFromTheBuilding_StaysOnGps()
        {
            rig.SetGps(new Vector3(40f, 0f, 12f));
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));

            rig.Tick();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.IsEmpty(rig.Transitions);
            Assert.IsFalse(rig.Pdr.IsTracking);
        }

        [Test]
        public void Outdoor_InTheOuterVolumeWithAnOutdoorDestination_DoesNotEnter()
        {
            string destination = rig.FindOutdoorDestinationId();
            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));
            rig.SetGps(rig.OuterOnlyCampusPoint());

            rig.Tick();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual(destination, Route.SelectedDestinationId);
        }

        [Test]
        public void Outdoor_ReachingTheOuterVolume_FreezesGpsAndStartsPdr()
        {
            Vector3 entry = rig.OuterOnlyCampusPoint();

            EnterB9(entry);

            B9ReliabilityTransition transition = rig.Transitions.Single();
            Assert.AreEqual(NavState.OutdoorGps, transition.Previous);
            Assert.AreEqual(NavState.EnteringWithPdr, transition.Current);
            Assert.AreEqual(B9PoseSource.Pdr, transition.Source);
            Assert.AreEqual("entered outer B9 volume; GPS correction frozen", transition.Reason);
            Assert.AreEqual(B9PoseSource.Pdr, Nav.ActiveSource);
            Assert.IsFalse(rig.Outdoor.PoseController.enabled, "GPS no longer moves the AR world");
            Assert.IsFalse(Route.enabled);
            Assert.IsTrue(rig.Pdr.IsTracking);
            Assert.AreEqual(entry, rig.Pdr.CampusPosition);
            Assert.AreEqual(rig.Pdr.CampusPosition, Nav.CurrentCampusPosition);
            Assert.Greater(Nav.TransitionRemainingDistanceMeters, 0f, "guidance through the door to the room");
            Assert.IsTrue(rig.Outdoor.RibbonRenderer.HasVisiblePath);
            Assert.IsTrue(Nav.CanStartVpsScanNow, "the user may start the scan by hand");
        }

        [Test]
        public void Outdoor_WithoutAHandoverGeometryReference_UsesTheFoundationGeometry()
        {
            Nav.AttachTransitionGeometry(null);

            EnterB9(rig.OuterOnlyCampusPoint());

            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
        }

        [Test]
        public void Outdoor_ArrivingAtTheEntranceJustOutsideTheVolume_StartsTheEntryByArrival()
        {
            Vector3 door = ArrivedPointOutsideOuterVolume();
            rig.SetGps(door);

            rig.Tick();

            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
            Assert.AreEqual("arrived at the B9 entrance; GPS correction frozen", rig.Transitions.Last().Reason);

            // An entry by arrival begins outside the volume, so walking 10 m back is still part of it (limit 15 m).
            TestAccess.Set(Nav, "pdrRetreatOutsideSeconds", 0f);
            rig.AgePdrEntry(1f);
            Vector3 away = AwayFromBuilding(door, 10f);
            rig.Pdr.BeginTracking(away);
            rig.Tick();
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);

            rig.Pdr.BeginTracking(AwayFromBuilding(door, 20f));
            rig.Tick();
            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
        }

        // ---------------- Entering with PDR ----------------

        [Test]
        public void Entering_BeforeTheMinimumHold_DoesNotEvaluateTheVolumes()
        {
            EnterB9(rig.OuterOnlyCampusPoint());
            rig.Pdr.BeginTracking(rig.InnerCampusPoint());

            rig.Tick();

            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
        }

        [Test]
        public void Entering_ReachingTheInnerVolume_StartsMultiSet()
        {
            StartScan();

            B9ReliabilityTransition transition = rig.Transitions.Last();
            Assert.AreEqual(NavState.EnteringWithPdr, transition.Previous);
            Assert.AreEqual(NavState.VpsScanning, transition.Current);
            Assert.AreEqual("entered true B9 volume; start MultiSet localization", transition.Reason);
            Assert.AreEqual(VpsState.StartingVps, rig.Vps.State);
            Assert.IsFalse(Nav.CanStartVpsScanNow);
            Assert.IsFalse(Nav.StartVpsScanNow());
        }

        [Test]
        public void Entering_InTheOuterBand_KeepsPdrUntilTheHoldExpires()
        {
            EnterB9(rig.OuterOnlyCampusPoint());
            rig.AgePdrEntry(1f);

            rig.Tick();
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
            Assert.AreEqual(-1f, TestAccess.Get<float>(Nav, "pdrOutsideOuterSince"));

            rig.AgePdrEntry(6.5f);
            rig.Tick();

            Assert.AreEqual(NavState.VpsScanning, Nav.State);
            StringAssert.StartsWith("PDR held 6.5s at B9", rig.Transitions.Last().Reason);
            Assert.AreEqual(VpsState.StartingVps, rig.Vps.State);
        }

        [Test]
        public void Entering_WalkingAwayFromTheBuilding_ReturnsToGpsOnlyAfterDistanceAndTime()
        {
            Vector3 entry = rig.OuterOnlyCampusPoint();
            EnterB9(entry);
            rig.AgePdrEntry(1f);
            rig.Pdr.BeginTracking(AwayFromBuilding(entry, 12f));

            rig.Tick();
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State, "just left the volume");

            TestAccess.Set(Nav, "pdrRetreatOutsideSeconds", 0f);
            rig.Tick();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("left B9 handover volume before scanning", rig.Transitions.Last().Reason);
            Assert.AreEqual(B9PoseSource.Gps, Nav.ActiveSource);
            Assert.IsTrue(rig.Outdoor.PoseController.enabled);
            Assert.IsTrue(Route.enabled);
            Assert.IsFalse(rig.Pdr.IsTracking);
        }

        [Test]
        public void Entering_ChangingTheDestination()
        {
            EnterB9(rig.OuterOnlyCampusPoint());
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-105"), "another B9 room keeps the entry");
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
            Assert.AreEqual("B9-105", Route.SelectedRoomId);

            string destination = rig.FindOutdoorDestinationId();
            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("destination changed to outdoor building", rig.Transitions.Last().Reason);
            Assert.AreEqual(destination, Route.SelectedDestinationId);
            Assert.AreEqual(VpsState.WaitingForEntrance, rig.Vps.State);
        }

        [Test]
        public void Entering_CancelNavigation_ReturnsToGpsWithoutADestination()
        {
            EnterB9(rig.OuterOnlyCampusPoint());

            Nav.CancelNavigation();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("navigation cancelled during entry", rig.Transitions.Last().Reason);
            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
        }

        // ---------------- Manual scan ----------------

        [Test]
        public void StartVpsScanNow_AtTheEntrance_StartsTheEntryAndTheScan()
        {
            rig.SetGps(rig.Outdoor.OutdoorMap.EntranceCampusPosition);
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
            Assert.IsTrue(Route.HasArrivedAtDestination);
            Assert.IsTrue(Nav.CanStartVpsScanNow);

            Assert.IsTrue(Nav.StartVpsScanNow());

            CollectionAssert.AreEqual(
                new[] { NavState.EnteringWithPdr, NavState.VpsScanning },
                rig.Transitions.Select(t => t.Current).ToArray());
            Assert.AreEqual("scan requested near B9; GPS correction frozen", rig.Transitions[0].Reason);
            Assert.AreEqual("scan requested at B9; start MultiSet localization", rig.Transitions[1].Reason);
            Assert.AreEqual(VpsState.StartingVps, rig.Vps.State);
            Assert.IsTrue(rig.Pdr.IsTracking);
        }

        [Test]
        public void StartVpsScanNow_DuringThePdrEntry_StartsTheScan()
        {
            EnterB9(rig.OuterOnlyCampusPoint());

            Assert.IsTrue(Nav.StartVpsScanNow());

            Assert.AreEqual(NavState.VpsScanning, Nav.State);
        }

        [Test]
        public void StartVpsScanNow_WithoutAnIndoorDestinationOrFarAway_IsUnavailable()
        {
            Route.CancelNavigation();
            Assert.IsFalse(Nav.CanStartVpsScanNow, "no room selected");
            Assert.IsFalse(Nav.StartVpsScanNow());

            rig.SetGps(rig.Outdoor.OutdoorMap.EditorMockStartCampusPosition);
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
            Assume.That(Route.RemainingDistanceMeters, Is.GreaterThan(40f));
            Assert.IsFalse(Nav.CanStartVpsScanNow, "more than 40 m from the entrance");
        }

        [Test]
        public void StartVpsScanNow_WithoutAReliableFix_KeepsGps()
        {
            rig.SetGps(rig.Outdoor.OutdoorMap.EntranceCampusPosition);
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
            TestAccess.Call(rig.Outdoor.LocationProvider, "OnDisable");
            Assert.IsTrue(Nav.CanStartVpsScanNow);

            Assert.IsFalse(Nav.StartVpsScanNow());

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
        }

        // ---------------- VPS ----------------

        [Test]
        public void VpsSuccess_CompletesTheIndoorHandover()
        {
            LocalizeIndoors();

            B9ReliabilityTransition transition = rig.Transitions.Last();
            Assert.AreEqual(NavState.VpsScanning, transition.Previous);
            Assert.AreEqual(NavState.IndoorVps, transition.Current);
            Assert.AreEqual(B9PoseSource.Vps, transition.Source);
            Assert.AreEqual("MultiSet localization accepted", transition.Reason);
            Assert.AreEqual(B9PoseSource.Vps, Nav.ActiveSource);
            Assert.IsFalse(rig.Pdr.IsTracking);
            Assert.IsFalse(rig.Geometry.CampusModelProxy.gameObject.activeSelf, "campus proxy hidden indoors");
            Assert.AreEqual(rig.Indoor.PoseTracker.CurrentPosition, Nav.CurrentMapWorldPosition);
            Assert.Less(Vector3.Distance(rig.MapToCampus(rig.Indoor.PoseTracker.CurrentPosition), Nav.CurrentCampusPosition), 1e-3f);

            rig.Tick();
            Assert.AreEqual(NavState.IndoorVps, Nav.State, "inside the building nothing changes");
        }

        [Test]
        public void VpsFailure_WithRecovery_WaitsInVpsFailedAndRetries()
        {
            StartScan();

            rig.RunSdkStart();

            Assert.AreEqual(NavState.VpsFailed, Nav.State);
            Assert.AreEqual(rig.Vps.FailureReason, rig.Transitions.Last().Reason);
            rig.Tick();
            Assert.AreEqual(NavState.VpsFailed, Nav.State);
            Assert.IsTrue(rig.Pdr.IsTracking, "PDR keeps guiding while the scan is retried");

            rig.Vps.RetryLocalization();
            rig.Vps.StopAllCoroutines();

            Assert.AreEqual(NavState.VpsScanning, Nav.State);
            Assert.AreEqual("MultiSet retry started", rig.Transitions.Last().Reason);

            rig.UseImmediateGates();
            rig.RaiseVpsSuccessAndSettle();
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
        }

        [Test]
        public void VpsFailure_WithoutTheRecoveryFsm_ReturnsToGps()
        {
            B9HarmonyExperimentProfile baseline = B9HarmonyExperimentProfile.For(B9HarmonyVersion.V1_FixedGeometric);
            Nav.ApplyExperimentProfile(baseline);
            rig.Vps.ApplyExperimentProfile(baseline);
            StartScan();

            rig.RunSdkStart();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("VPS failed; recovery FSM disabled", rig.Transitions.Last().Reason);
            Assert.AreEqual(VpsState.WaitingForEntrance, rig.Vps.State);
            Assert.IsTrue(Route.enabled);
        }

        [Test]
        public void Scanning_WhenPdrReachesTheRoom_EndsTheTripWithoutVps()
        {
            StartScan();
            Vector3 room = rig.MapToCampus(rig.Room("B9-104").transform.position);
            Vector3 arrival = new Vector3(room.x + 0.5f, 0f, room.z);

            rig.Pdr.BeginTracking(arrival);
            rig.Tick();

            Assert.IsTrue(Nav.PdrFallbackDestinationArrived);
            CollectionAssert.Contains(rig.Decisions, "rel:pdr_destination_arrived");
            Assert.AreEqual(0f, Nav.TransitionRemainingDistanceMeters);
            Assert.AreEqual(VpsState.WaitingForEntrance, rig.Vps.State, "scan stopped");
            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.Arrived, rig.Indoor.RouteController.State);
            Assert.AreEqual("B9-104", rig.Indoor.RouteController.DestinationRoomId);
            Assert.IsFalse(rig.Pdr.IsTracking);
            Assert.AreEqual(arrival, Nav.CurrentCampusPosition);

            rig.Tick();
            Assert.IsTrue(Nav.PdrFallbackDestinationArrived, "stays arrived");
        }

        [Test]
        public void AfterPdrArrival_ANewB9Room_ResumesTheScanFromThere()
        {
            Vector3 arrival = ArriveByPdr();

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-105"));

            Assert.IsFalse(Nav.PdrFallbackDestinationArrived);
            Assert.IsTrue(rig.Pdr.IsTracking);
            Assert.AreEqual(arrival, rig.Pdr.CampusPosition);
            Assert.AreEqual(VpsState.StartingVps, rig.Vps.State);
            Assert.AreEqual("B9-105", Route.SelectedRoomId);
        }

        [Test]
        public void AfterPdrArrival_Cancel_ReturnsToGps()
        {
            ArriveByPdr();

            Nav.CancelNavigation();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("navigation ended after PDR arrival", rig.Transitions.Last().Reason);
            Assert.IsFalse(Nav.PdrFallbackDestinationArrived);
            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
        }

        [Test]
        public void AfterPdrArrival_AnOutdoorDestination_ReturnsToGpsAndRoutesThere()
        {
            ArriveByPdr();
            string destination = rig.FindOutdoorDestinationId();

            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("new outdoor destination after PDR arrival", rig.Transitions.Last().Reason);
            Assert.AreEqual(destination, Route.SelectedDestinationId);
        }

        [Test]
        public void AfterPdrArrival_AB10Room_ReturnsToGpsForB10()
        {
            ArriveByPdr();

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-101"));

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("destination changed from B9 to B10 room", rig.Transitions.Last().Reason);
            Assert.AreEqual("B10", Nav.ActiveBuildingId);
            Assert.AreEqual("B10", rig.Vps.ActiveBuildingId);
            Assert.AreEqual("B10-101", Route.SelectedRoomId);
        }

        [Test]
        public void Scanning_BeforeTheTimeout_DoesNotForceAPose()
        {
            StartScan();

            rig.Tick();

            Assert.AreEqual(NavState.VpsScanning, Nav.State);
            Assert.IsFalse(rig.Vps.IsApproximatePdrLocalization);
        }

        [Test]
        public void Scanning_AfterTheTimeout_HandsOverOnTheApproximatePdrPose()
        {
            StartScan();
            // The 30 s limit is a serialized setting; EditMode time does not advance, so the test sets it to 0.
            TestAccess.Set(Nav, "forcedApproximateLocalizationSeconds", 0f);
            TestAccess.Set(rig.Vps, "scanStartedAt", 0.001f);

            rig.Tick();

            Assert.AreEqual(NavState.IndoorVps, Nav.State);
            Assert.AreEqual(B9PoseSource.Pdr, Nav.ActiveSource);
            Assert.AreEqual("30s VPS timeout; indoor navigation started from approximate PDR pose", rig.Transitions.Last().Reason);
            Assert.AreEqual(B9PoseSource.Pdr, rig.Transitions.Last().Source);
            Assert.AreEqual("PDR_APPROXIMATE", Nav.CandidateSource);
            StringAssert.StartsWith("30s VPS timeout; PDR pose projected to", Nav.DecisionReason);
            CollectionAssert.Contains(rig.Decisions, "rel:pdr_approximate_handover_completed");
            Assert.IsTrue(rig.Vps.IsApproximatePdrLocalization);
        }

        // ---------------- Indoor and exit ----------------

        [Test]
        public void RequestExitToOutdoor_OutsideTheBuilding_IsRefused()
        {
            Assert.IsFalse(Nav.RequestExitToOutdoor());
            Assert.IsFalse(Nav.ExitRouteRequested);
            Nav.CancelExitRequest();
            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
        }

        [Test]
        public void RequestExitToOutdoor_GuidesToTheNearestDoorwayAndWaitsUntilTheUserIsOutside()
        {
            LocalizeIndoors();

            Assert.IsTrue(Nav.RequestExitToOutdoor());

            Assert.IsTrue(Nav.ExitRouteRequested);
            Assert.AreEqual(rig.Geometry.PrimaryPortal.DisplayName, Nav.ActiveExitName);
            Assert.IsTrue(rig.Indoor.RouteController.NavigatingToExit);
            rig.Tick();
            Assert.AreEqual(NavState.IndoorVps, Nav.State, "still inside the inner volume");

            WalkOutside();

            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            B9ReliabilityTransition transition = rig.Transitions.Last();
            Assert.AreEqual("leaving B9 from observed pose; waiting for stable GPS", transition.Reason);
            Assert.AreEqual(B9PoseSource.Pdr, transition.Source);
            Assert.IsTrue(rig.Geometry.CampusModelProxy.gameObject.activeSelf);
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
            Assert.IsTrue(rig.Outdoor.LocationProvider.enabled);
            Assert.IsTrue(rig.Outdoor.SchoolGround.gameObject.activeSelf);
            Assert.IsFalse(Route.enabled, "GPS is not trusted yet");
            Assert.IsFalse(rig.Indoor.PoseTracker.IsTracking);
            Assert.IsTrue(rig.Pdr.IsTracking);
            Vector3 seed = rig.MapToCampus(rig.Foundation.ArCamera.transform.position);
            Assert.AreEqual(seed.x, rig.Pdr.CampusPosition.x, 0.05f, "PDR starts where the user was seen leaving");
            Assert.AreEqual(seed.z, rig.Pdr.CampusPosition.z, 0.05f);
        }

        [Test]
        public void Exiting_WithStableGpsNearThePdrEstimate_ReturnsToGps()
        {
            ExitB9();
            rig.UseImmediateGates();

            rig.SetGps(rig.Pdr.CampusPosition + new Vector3(2f, 0f, 0f));
            rig.Tick();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("stable GPS reacquired after leaving B9", rig.Transitions.Last().Reason);
            Assert.AreEqual(B9PoseSource.Gps, Nav.ActiveSource);
            Assert.AreEqual("GPS", Nav.CandidateSource);
            CollectionAssert.Contains(rig.Decisions, "rel:dwell_passed");
            Assert.IsTrue(rig.Outdoor.PoseController.enabled);
            Assert.IsTrue(Route.enabled);
            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State, "no pending destination");
            Assert.AreEqual(VpsState.WaitingForEntrance, rig.Vps.State);
            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.IsFalse(rig.Pdr.IsTracking);
        }

        [Test]
        public void Exiting_WithTheDefaultDwell_CountsStableSamplesButWaits()
        {
            ExitB9();
            Nav.SetGateParameterSource(null); // back to the profile's 3 s GPS dwell

            rig.SetGps(rig.Pdr.CampusPosition + new Vector3(2f, 0f, 0f));
            rig.Tick();

            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            Assert.AreEqual(1, Nav.StableExitGpsSamples);
            Assert.IsTrue(Nav.GpsThresholdPassed);
            Assert.IsFalse(Nav.GpsDwellGatePassed);
            Assert.AreEqual("GPS dwell 0.00s/3.00s", Nav.DecisionReason);
            Assert.AreEqual("Pdr", Nav.CandidateSource);

            rig.Tick();
            Assert.AreEqual(1, Nav.StableExitGpsSamples, "the same fix is not counted twice");
        }

        [Test]
        public void Exiting_GpsFarFromThePdrEstimate_IsNotTrusted()
        {
            ExitB9();
            rig.UseImmediateGates();

            rig.SetGps(rig.Pdr.CampusPosition + new Vector3(50f, 0f, 0f));
            rig.Tick();

            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            Assert.AreEqual(0, Nav.StableExitGpsSamples);
        }

        [Test]
        public void Exiting_AGpsJump_ResetsTheStableSamples()
        {
            ExitB9();
            var gate = new FixedGateSource(0.5f, 0.72f, 10f, 0f);
            Nav.SetGateParameterSource(gate);
            Vector3 pdr = rig.Pdr.CampusPosition;

            rig.SetGps(pdr + new Vector3(2f, 0f, 0f));
            rig.Tick();
            Assert.AreEqual(1, Nav.StableExitGpsSamples);

            rig.SetGps(pdr + new Vector3(-18f, 0f, 0f));
            rig.Tick();

            Assert.AreEqual(0, Nav.StableExitGpsSamples, "a 20 m jump between fixes");
            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            Assert.Greater(gate.Calls, 0);
        }

        [Test]
        public void Exiting_WithTheFixedGeometricBaseline_TrustsTheFirstFix()
        {
            ExitB9();
            Nav.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V1_FixedGeometric));

            rig.SetGps(rig.Pdr.CampusPosition + new Vector3(80f, 0f, 0f));
            rig.Tick();

            Assert.AreEqual(NavState.OutdoorGps, Nav.State, "no quality, continuity or dwell gate");
        }

        [Test]
        public void Exiting_ANewB9Room_IsRoutedOnceGpsReturns()
        {
            ExitB9();
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-105"));
            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);

            CompleteExit();

            Assert.AreEqual("B9-105", Route.SelectedRoomId);
            Assert.AreNotEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
        }

        [Test]
        public void Exiting_AnOutdoorDestination_IsRoutedOnceGpsReturns()
        {
            ExitB9();
            string destination = rig.FindOutdoorDestinationId();
            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));

            CompleteExit();

            Assert.AreEqual(destination, Route.SelectedDestinationId);
        }

        [Test]
        public void Exiting_AB10Room_IsRoutedOnceGpsReturns()
        {
            ExitB9();
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-101"));

            CompleteExit();

            Assert.AreEqual("B10-101", Route.SelectedRoomId);
        }

        [Test]
        public void Exiting_CancelNavigation_KeepsTheSafetyHandover()
        {
            ExitB9();

            Nav.CancelNavigation();

            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            Assert.IsFalse(rig.Outdoor.RibbonRenderer.HasVisiblePath);
            Assert.IsTrue(rig.Pdr.IsTracking);
        }

        [Test]
        public void Indoor_ANewB9Room_RoutesIndoorsAndCancelsTheExit()
        {
            LocalizeIndoors();
            Assert.IsTrue(Nav.RequestExitToOutdoor());

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-105"));

            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.AreEqual("B9-105", rig.Indoor.RouteController.DestinationRoomId);
            Assert.IsFalse(rig.Indoor.RouteController.NavigatingToExit);
            Assert.AreEqual("B9-105", Route.SelectedRoomId);
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
        }

        [Test]
        public void Indoor_CancelExitRequest_ReturnsToTheRoomRoute()
        {
            LocalizeIndoors();
            Assert.IsTrue(Nav.RequestExitToOutdoor());

            Nav.CancelExitRequest();

            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.AreEqual(string.Empty, Nav.ActiveExitName);
            Assert.IsFalse(rig.Indoor.RouteController.NavigatingToExit);
            Assert.AreEqual("B9-104", rig.Indoor.RouteController.DestinationRoomId);
            Assert.IsTrue(rig.Indoor.RouteController.NavigationActive);
        }

        [Test]
        public void Indoor_AnOutdoorDestination_LeadsOutAndRoutesThereAfterTheExit()
        {
            LocalizeIndoors();
            string destination = rig.FindOutdoorDestinationId();

            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));
            Assert.IsTrue(Nav.ExitRouteRequested);

            WalkOutside();
            CompleteExit();

            Assert.AreEqual(destination, Route.SelectedDestinationId);
        }

        [Test]
        public void Indoor_AB10Room_LeadsOutOfB9First()
        {
            LocalizeIndoors();

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-101"));

            Assert.IsTrue(Nav.ExitRouteRequested);
            Assert.AreEqual("B10-101", Route.SelectedRoomId);
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
        }

        [Test]
        public void Indoor_CancelNavigation_StopsIndoorGuidance()
        {
            LocalizeIndoors();
            Assert.IsTrue(Nav.RequestExitToOutdoor());

            Nav.CancelNavigation();

            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.IsFalse(rig.Indoor.RouteController.NavigationActive);
            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
        }

        [Test]
        public void Indoor_ReachingTheDoorway_StartsTheExitHandover()
        {
            LocalizeIndoors();
            Transform doorway = rig.Geometry.PrimaryPortal.IndoorMapAnchor;
            Assert.IsTrue(UnityEngine.AI.NavMesh.SamplePosition(doorway.position, out UnityEngine.AI.NavMeshHit door, 8f, UnityEngine.AI.NavMesh.AllAreas));
            Assert.IsTrue(UnityEngine.AI.NavMesh.SamplePosition(rig.Room("B9-101").transform.position, out UnityEngine.AI.NavMeshHit room, 8f, UnityEngine.AI.NavMesh.AllAreas));
            Vector3 nearDoor = door.position + (room.position - door.position).normalized * 1f;
            rig.Foundation.ArCamera.transform.position = nearDoor + Vector3.up * 1.4f;
            rig.Indoor.PoseTracker.BeginTracking();

            Assert.IsTrue(Nav.RequestExitToOutdoor(), "one metre from the doorway is already within the 1.8 m arrival radius");

            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State, "arriving at the doorway is leaving");
        }

        // ---------------- Outdoor destination changes ----------------

        [Test]
        public void Outdoor_DestinationChanges()
        {
            Assert.IsFalse(Nav.NavigateToIndoorRoom("  "));
            Assert.IsFalse(Nav.NavigateToOutdoorDestination(""));
            string destination = rig.FindOutdoorDestinationId();
            Assert.IsTrue(Nav.NavigateToOutdoorDestination(destination));
            Assert.AreEqual(destination, Route.SelectedDestinationId);

            Nav.CancelNavigation();

            Assert.AreEqual(B9OutdoorRouteController.RouteState.NoDestination, Route.State);
            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
        }

        [Test]
        public void Outdoor_SelectingB10AndBackToB9_SwitchesTheVpsBuilding()
        {
            Assert.IsTrue(Nav.NavigateToIndoorRoom("b10-101"));
            Assert.AreEqual("B10", Nav.ActiveBuildingId);
            Assert.AreEqual("B10", rig.Vps.ActiveBuildingId);
            Assert.AreEqual("B10-101", Route.SelectedRoomId);

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
            Assert.AreEqual("B9", Nav.ActiveBuildingId);
            Assert.AreEqual("B9", rig.Vps.ActiveBuildingId);

            TestAccess.Set(rig.B10, "mapCode", string.Empty);
            Assert.IsFalse(Nav.NavigateToIndoorRoom("B10-101"), "B10 cannot be localized without its map code");
        }

        [Test]
        public void WithoutAnOutdoorContext_NothingCanBeNavigated()
        {
            var controller = Create("Unwired").AddComponent<B9ReliableNavigationController>();

            Assert.IsFalse(controller.NavigateToIndoorRoom("B9-104"));
            Assert.IsFalse(controller.NavigateToOutdoorDestination("A4"));
            Assert.IsFalse(controller.RequestExitToOutdoor());
            Assert.IsFalse(controller.CanStartVpsScanNow);
            Assert.AreEqual(Vector3.zero, controller.CurrentCampusPosition);
            Assert.DoesNotThrow(() => controller.CancelNavigation());
            Assert.DoesNotThrow(() => TestAccess.Call(controller, "Update"));
        }

        // ---------------- B10 ----------------

        [Test]
        public void B10_EntryScanAndHandover()
        {
            EnterB10();

            rig.Pdr.BeginTracking(rig.B10InnerCampusPoint());
            rig.AgePdrEntry(1f);
            rig.Tick();
            Assert.AreEqual(NavState.VpsScanning, Nav.State);
            Assert.AreEqual("entered true B10 volume; start MultiSet localization", rig.Transitions.Last().Reason);
            Assert.AreEqual(rig.B10.MapCode, rig.Localizer.mapOrMapsetCode);
            Assert.Greater(Nav.TransitionRemainingDistanceMeters, 0f);

            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.9f, rig.B10.MapCode);
            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(NavState.IndoorVps, Nav.State);
            Assert.AreEqual("B10", Nav.ActiveBuildingId);
            Assert.IsFalse(rig.B10.CampusModel.gameObject.activeSelf);
            Assert.AreEqual("B10", rig.Indoor.RouteController.ActiveBuildingId);
        }

        [Test]
        public void B10_ExitUsesTheNearestB10Entrance()
        {
            LocalizeInB10();

            Assert.IsTrue(Nav.RequestExitToOutdoor());

            Assert.IsTrue(Nav.ExitRouteRequested);
            StringAssert.StartsWith("B10 Entrance", Nav.ActiveExitName);
            Assert.NotNull(rig.B10.IndoorMapSpace.Find("B10 Runtime Exit Anchor"), "exit anchor placed in the B10 map");

            // The runtime anchor is removed with Destroy(), which Unity reports as an error outside Play Mode.
            LogAssert.Expect(LogType.Error, new Regex("Destroy may not be called from edit mode"));
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-102"));
            Assert.IsFalse(Nav.ExitRouteRequested);
            Assert.AreEqual("B10-102", rig.Indoor.RouteController.DestinationRoomId);
        }

        [Test]
        public void B10_AB9Room_LeadsOutOfB10First()
        {
            LocalizeInB10();

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));

            Assert.IsTrue(Nav.ExitRouteRequested);
            Assert.AreEqual("B9-104", Route.SelectedRoomId);
            WalkOutside(rig.B10.MapWorldToCampusPoint(rig.B10.IndoorMapSpace.position) + new Vector3(0f, 0f, -60f), b10: true);
            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
            Assert.AreEqual("leaving B10 from observed pose; waiting for stable GPS", rig.Transitions.Last().Reason);
            Assert.IsTrue(rig.B10.CampusModel.gameObject.activeSelf);
            Assert.IsFalse(rig.B10.IndoorModel.gameObject.activeSelf);
        }

        [Test]
        public void B10_EnteringThenChoosingB10Room_ReturnsToGps()
        {
            EnterB9(rig.OuterOnlyCampusPoint());

            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-101"));

            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
            Assert.AreEqual("destination changed from B9 handover to B10 room", rig.Transitions.Last().Reason);
        }

        // ---------------- GPS research state ----------------

        [Test]
        public void GpsQuality_AFreshAccurateFixAwayFromTheBuilding()
        {
            Route.CancelNavigation();
            rig.SetGps(new Vector3(40f, 0f, 12f));

            rig.Tick();

            // 0.30 accuracy + 0.20 freshness + 0.20 motion + 0.15 transition, dwell term 0 of 0.15.
            Assert.AreEqual(0.85f, Nav.GpsReliability, 1e-4f);
            Assert.IsTrue(Nav.GpsThresholdPassed);
            Assert.IsFalse(Nav.GpsDwellGatePassed);
            Assert.AreEqual("GPS dwell 0.00s/3.00s", Nav.DecisionReason);
            CollectionAssert.IsSupersetOf(rig.Decisions, new[] { "rel:dwell_started", "rel:quality_threshold_passed" });
        }

        [Test]
        public void GpsQuality_NearTheBuildingTheTransitionTermDrops()
        {
            Route.CancelNavigation();
            rig.SetGps(rig.OuterOnlyCampusPoint());

            rig.Tick();

            Assert.AreEqual(0.85f - 0.15f * 0.25f, Nav.GpsReliability, 1e-4f);
            Assert.AreEqual(NavState.OutdoorGps, Nav.State, "no indoor destination: no entry");
        }

        [Test]
        public void GpsQuality_AJumpBetweenFixesFailsTheThreshold()
        {
            Route.CancelNavigation();
            rig.SetGps(new Vector3(40f, 0f, 12f));
            rig.Tick();

            rig.SetGps(new Vector3(50f, 0f, 12f));
            rig.Tick();

            Assert.AreEqual(0.65f, Nav.GpsReliability, 1e-4f, "motion term 0 after a 10 m jump in one frame");
            Assert.IsFalse(Nav.GpsThresholdPassed);
            Assert.AreEqual("qGPS=0.65 < tauGPS=0.70", Nav.DecisionReason);
            CollectionAssert.Contains(rig.Decisions, "rel:quality_threshold_failed");
        }

        [Test]
        public void GpsQuality_AStaleFixIsInvalidAndResetsTheDwell()
        {
            Route.CancelNavigation();
            rig.SetGps(new Vector3(40f, 0f, 12f));
            rig.Tick();

            TestAccess.Set(rig.Outdoor.LocationProvider, "lastSampleReceivedAt", -1f);
            rig.Tick();

            Assert.AreEqual("GPS provider invalid or stale", Nav.DecisionReason);
            Assert.IsFalse(Nav.GpsThresholdPassed);
            Assert.AreEqual(0.15f, Nav.GpsReliability, 1e-4f, "only the transition term remains");
            CollectionAssert.Contains(rig.Decisions, "rel:dwell_reset");
        }

        [Test]
        public void GpsQuality_WithImmediateGatesTheDwellPasses()
        {
            Route.CancelNavigation();
            rig.UseImmediateGates();
            rig.SetGps(new Vector3(40f, 0f, 12f));

            rig.Tick();

            Assert.IsTrue(Nav.GpsDwellGatePassed);
            Assert.AreEqual("qGPS=0.85 and GPS dwell gate passed", Nav.DecisionReason);
            CollectionAssert.Contains(rig.Decisions, "rel:dwell_passed");
        }

        [Test]
        public void GpsQuality_WithoutTheTemporalDwell()
        {
            Route.CancelNavigation();
            Nav.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V3_NoDwellTime));
            rig.SetGps(new Vector3(40f, 0f, 12f));

            rig.Tick();

            Assert.IsTrue(Nav.GpsDwellGatePassed);
            Assert.AreEqual(1f, Nav.GpsReliability, 1e-4f, "no dwell weight in V3");
            CollectionAssert.DoesNotContain(rig.Decisions, "rel:dwell_started");
        }

        // ---------------- Configuration ----------------

        [Test]
        public void ValidateConfiguration_ReportsMissingParts()
        {
            var controller = Create("Unwired").AddComponent<B9ReliableNavigationController>();
            Assert.IsFalse(controller.ValidateConfiguration(out string reason));
            Assert.AreEqual("Reliability navigation contexts are incomplete", reason);

            controller.Configure(rig.Foundation, rig.Outdoor, rig.Vps, rig.Indoor, null, rig.Pdr);
            Assert.IsFalse(controller.ValidateConfiguration(out reason));
            Assert.AreEqual("B9 handover geometry is missing", reason);

            B9BuildingTransitionGeometry geometry = AlignedGeometry();
            controller.Configure(rig.Foundation, rig.Outdoor, rig.Vps, rig.Indoor, geometry, null);
            Assert.IsFalse(controller.ValidateConfiguration(out reason));
            Assert.AreEqual("Transition PDR tracker is missing", reason);

            controller.Configure(rig.Foundation, rig.Outdoor, rig.Vps, rig.Indoor, geometry, rig.Pdr);
            Assert.IsTrue(controller.ValidateConfiguration(out reason), reason);

            geometry.Configure(null, null, null, null, null, null);
            Assert.IsFalse(controller.ValidateConfiguration(out reason));
            Assert.AreEqual("Map Space is missing", reason, "the geometry's own reason");
        }

        [Test]
        public void ValidateConfiguration_OfTheScene_FollowsItsGeometry()
        {
            bool geometryValid = rig.Geometry.ValidateConfiguration(out string geometryReason);

            Assert.AreEqual(geometryValid, Nav.ValidateConfiguration(out string reason));
            Assert.AreEqual(geometryReason, reason);
        }

        [Test]
        public void OnDisable_StopsFollowingVps()
        {
            StartScan();
            TestAccess.Call(Nav, "OnDisable");

            rig.RunSdkStart();

            Assert.AreEqual(VpsState.Failed, rig.Vps.State);
            Assert.AreEqual(NavState.VpsScanning, Nav.State, "the failure is not seen");
        }

        // ---------------- Scenario helpers ----------------

        private void EnterB9(Vector3 campusPoint)
        {
            rig.SetGps(campusPoint);
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
            rig.Tick();
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
        }

        private void StartScan()
        {
            EnterB9(rig.OuterOnlyCampusPoint());
            rig.Pdr.BeginTracking(rig.InnerCampusPoint());
            rig.AgePdrEntry(1f);
            rig.Tick();
            rig.Vps.StopAllCoroutines();
            Assert.AreEqual(NavState.VpsScanning, Nav.State);
        }

        private void LocalizeIndoors()
        {
            StartScan();
            B9RoomAnchor start = rig.Room("B9-101");
            rig.Foundation.ArCamera.transform.SetPositionAndRotation(
                start.transform.position + Vector3.up * 1.2f, Quaternion.identity);
            rig.UseImmediateGates();
            rig.RaiseVpsSuccessAndSettle();
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
            Assert.IsTrue(rig.Geometry.ContainsInnerMapWorldPoint(rig.Indoor.PoseTracker.UnconstrainedPosition),
                "the start room is inside the B9 volume");
            rig.Decisions.Clear();
        }

        private void WalkOutside(Vector3? campusPoint = null, bool b10 = false)
        {
            Vector3 outside = campusPoint ?? AwayFromBuilding(rig.OuterOnlyCampusPoint(), 12f);
            Vector3 map = b10 ? rig.B10.CampusToMapWorldPoint(outside) : rig.CampusToMap(outside);
            rig.Foundation.ArCamera.transform.position = map + Vector3.up * 1.4f;
            rig.Indoor.PoseTracker.BeginTracking();
            rig.Tick();
        }

        private void ExitB9()
        {
            LocalizeIndoors();
            Assert.IsTrue(Nav.RequestExitToOutdoor());
            WalkOutside();
            Assert.AreEqual(NavState.ExitingWithPdr, Nav.State);
        }

        private void CompleteExit()
        {
            rig.UseImmediateGates();
            rig.SetGps(rig.Pdr.CampusPosition + new Vector3(2f, 0f, 0f));
            rig.Tick();
            Assert.AreEqual(NavState.OutdoorGps, Nav.State);
        }

        private Vector3 ArriveByPdr()
        {
            StartScan();
            Vector3 room = rig.MapToCampus(rig.Room("B9-104").transform.position);
            var arrival = new Vector3(room.x + 0.5f, 0f, room.z);
            rig.Pdr.BeginTracking(arrival);
            rig.Tick();
            Assert.IsTrue(Nav.PdrFallbackDestinationArrived);
            return arrival;
        }

        private void EnterB10()
        {
            Assert.IsTrue(Nav.NavigateToIndoorRoom("B10-101"));
            Transform entrance = Route.ActiveB10Entrance;
            Vector3 door = entrance != null ? entrance.position : rig.B10.PortalsRoot.GetChild(1).position;
            rig.SetGps(door);
            Route.RefreshNow();
            rig.Tick();
            Assert.AreEqual(NavState.EnteringWithPdr, Nav.State);
            StringAssert.Contains("B10", rig.Transitions.Last().Reason);
        }

        private void LocalizeInB10()
        {
            EnterB10();
            Assert.IsTrue(Nav.StartVpsScanNow());
            rig.Vps.StopAllCoroutines();
            B9RoomAnchor start = rig.B10.RoomAnchors.First(a => a.RoomId == "B10-101");
            rig.Foundation.ArCamera.transform.SetPositionAndRotation(
                start.transform.position + Vector3.up * 1.2f, Quaternion.identity);
            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.9f, rig.B10.MapCode);
            rig.RaiseVpsSuccessAndSettle();
            Assert.AreEqual(NavState.IndoorVps, Nav.State);
            Assert.AreEqual("B10", Nav.ActiveBuildingId);
        }

        /// <summary>A point <paramref name="metres"/> further from the B9 entrance than <paramref name="from"/>, outside the outer volume.</summary>
        private Vector3 AwayFromBuilding(Vector3 from, float metres)
        {
            Vector3 centre = rig.Geometry.InnerLocalizationVolume.Segments[0].transform.position;
            Vector3 direction = from - centre;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.01f)
                direction = Vector3.back;
            Vector3 point = from + direction.normalized * metres;
            point.y = 0f;
            for (int i = 0; i < 20 && rig.Geometry.ContainsOuterCampusPoint(point); i++)
                point += direction.normalized * 2f;
            Assert.IsFalse(rig.Geometry.ContainsOuterCampusPoint(point));
            return point;
        }

        /// <summary>A ground point where the outdoor route reports arrival at the B9 entrance but which lies outside the outer volume.</summary>
        private Vector3 ArrivedPointOutsideOuterVolume()
        {
            Vector3 entrance = rig.Outdoor.OutdoorMap.EntranceCampusPosition;
            for (float radius = 1f; radius <= 20f; radius += 1f)
            {
                for (int angle = 0; angle < 360; angle += 15)
                {
                    Vector3 point = entrance + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
                    point.y = 0f;
                    if (rig.Geometry.ContainsOuterCampusPoint(point))
                        continue;
                    rig.SetGps(point);
                    Assert.IsTrue(Nav.NavigateToIndoorRoom("B9-104"));
                    if (Route.HasArrivedAtDestination)
                        return point;
                }
            }
            Assert.Inconclusive("the arrival radius lies inside the outer volume");
            return Vector3.zero;
        }

        private B9BuildingTransitionGeometry AlignedGeometry()
        {
            Transform mapSpace = Create("Map Space").transform;
            Transform proxy = Create("Proxy").transform;
            Transform model = Create("Model", proxy).transform;
            B9HandoverVolume outer = Volume("Outer", proxy, B9HandoverVolume.VolumeKind.OuterHandover, 20f);
            B9HandoverVolume inner = Volume("Inner", proxy, B9HandoverVolume.VolumeKind.InnerLocalization, 10f);
            Transform indoorDoor = Create("Indoor door", mapSpace).transform;
            Transform outdoorDoor = Create("Outdoor door", proxy).transform;
            B9PortalAnchor portal = Create("Portal").AddComponent<B9PortalAnchor>();
            portal.Configure("B9-MAIN", "Main", "F1", true, outdoorDoor, indoorDoor);
            B9BuildingTransitionGeometry geometry = Create("Geometry").AddComponent<B9BuildingTransitionGeometry>();
            geometry.Configure(mapSpace, proxy, model, outer, inner, new[] { portal });
            return geometry;
        }

        private B9HandoverVolume Volume(string name, Transform parent, B9HandoverVolume.VolumeKind kind, float size)
        {
            B9HandoverVolume volume = Create(name, parent).AddComponent<B9HandoverVolume>();
            BoxCollider box = volume.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = Vector3.one * size;
            volume.Configure(kind, new[] { box });
            return volume;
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
