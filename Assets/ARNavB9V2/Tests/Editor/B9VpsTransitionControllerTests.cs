using System.Collections;
using System.Text.RegularExpressions;
using ARNavB9V2.Data;
using ARNavB9V2.Experiment;
using ARNavB9V2.Indoor;
using ARNavB9V2.Reliability;
using ARNavB9V2.Vps;
using NUnit.Framework;
using UnityEngine;
using State = ARNavB9V2.Vps.B9VpsTransitionController.TransitionState;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// The VPS half of the handover: configuring MultiSet for the active building, the SDK callbacks, the HARMONY
    /// acceptance gates on a returned pose (confidence floor, map id, quality threshold, dwell), the switch to indoor
    /// navigation, the approximate PDR pose after a timeout, map levelling and the recovery flow. Runs on the shipped
    /// scene with MultiSet replaced by <see cref="FakeMultiSetLocalizer"/>.
    /// </summary>
    public sealed class B9VpsTransitionControllerTests
    {
        private B9HandoverSceneRig rig;

        [TearDown]
        public void TearDown()
        {
            rig?.Dispose();
            rig = null;
        }

        private B9VpsTransitionController Vps => rig.Vps;

        [Test]
        public void BeginAutomaticLocalization_ConfiguresMultiSetForB9AndStartsTheSdk()
        {
            rig = B9HandoverSceneRig.Open();

            Vps.BeginAutomaticLocalization();

            Assert.AreEqual(State.StartingVps, Vps.State);
            CollectionAssert.AreEqual(new[] { State.StartingVps }, rig.VpsStates);
            Assert.AreEqual(B9HandoverSceneRig.B9MapCode, rig.Localizer.mapOrMapsetCode);
            Assert.AreEqual(B9HandoverSceneRig.B9MapCode, Vps.ActiveMapCode);
            Assert.AreSame(rig.Foundation.MapSpace.gameObject, rig.Localizer.mapSpace);
            Assert.AreEqual(FakeMultiSetLocalizer.LocalizationMode.Map, rig.Localizer.localizationType);
            Assert.IsTrue(rig.Localizer.confidenceCheck, "SDK confidence check turned on");
            Assert.AreEqual(0.7f, rig.Localizer._confidenceThreshold, 1e-5f);
            Assert.AreEqual(0.7f, Vps.SdkConfidenceThreshold, 1e-5f);
            Assert.IsTrue(Vps.SdkConfidenceGateApplied);
            StringAssert.Contains("vps_manager=FakeMultiSetLocalizer", Vps.VpsQueryConfigLabel);
            StringAssert.Contains("vps_request_attempts=2", Vps.VpsQueryConfigLabel);
            CollectionAssert.Contains(rig.Decisions, "vps:vps_query_config");
            Assert.AreEqual(1, Vps.LocalizationAttemptCount);
            Assert.IsTrue(rig.Localizer.gameObject.activeSelf && rig.Localizer.enabled, "the SDK runs inside the building");
            Assert.IsFalse(Vps.IsApproximatePdrLocalization);
            Assert.AreEqual(string.Empty, Vps.FailureReason);
        }

        [Test]
        public void Awake_KeepsMultiSetAndTheIndoorModelsOffOutdoors()
        {
            rig = B9HandoverSceneRig.Open();

            Assert.AreEqual(State.WaitingForEntrance, Vps.State);
            Assert.IsFalse(rig.Localizer.gameObject.activeSelf);
            Assert.IsFalse(rig.Localizer.enabled);
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
            Assert.IsFalse(rig.B10.IndoorModel.gameObject.activeSelf);
            Assert.IsTrue(rig.SdkRoot.activeSelf);
            Assert.AreEqual(B9IndoorRouteController.IndoorRouteState.WaitingForLocalization, rig.Indoor.RouteController.State);
            Assert.IsTrue(float.IsPositiveInfinity(Vps.VpsAgeSeconds));
            Assert.AreEqual(0f, Vps.CurrentScanElapsedSeconds);
            Assert.AreEqual("LastTrusted", Vps.CandidateSource);
            Assert.AreEqual(0f, Vps.VpsStableSeconds);
        }

        [Test]
        public void BeginAutomaticLocalization_WhenAlreadyScanning_DoesNotRestart()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.BeginAutomaticLocalization();

            Vps.BeginAutomaticLocalization();

            Assert.AreEqual(1, Vps.LocalizationAttemptCount);
        }

        [Test]
        public void SdkStart_InTheEditorWithoutSdkCalls_FailsWithADeviceHintAndOffersRetry()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.BeginAutomaticLocalization();

            rig.RunSdkStart();

            Assert.AreEqual(State.Failed, Vps.State);
            StringAssert.Contains("VPS thật chỉ quét trên thiết bị", Vps.FailureReason);
            Assert.IsTrue(Vps.RetryAvailable);
            Assert.IsFalse(rig.Localizer.gameObject.activeSelf, "the SDK is switched off after a failure");
            Assert.AreEqual(0, rig.Localizer.LocalizeFrameCalls);

            Vps.RetryLocalization();

            Assert.AreEqual(State.StartingVps, Vps.State);
            Assert.AreEqual(2, Vps.LocalizationAttemptCount);
            Assert.AreEqual(string.Empty, Vps.FailureReason);
        }

        [Test]
        public void RetryLocalization_WithoutAFailureOrWithRecoveryOff_DoesNothing()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.RetryLocalization();
            Assert.AreEqual(0, Vps.LocalizationAttemptCount);

            Vps.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V1_FixedGeometric));
            Vps.BeginAutomaticLocalization();
            rig.RunSdkStart();
            Assert.AreEqual(State.Failed, Vps.State);
            Assert.IsFalse(Vps.RetryAvailable, "V1 has no recovery FSM");

            Vps.RetryLocalization();
            Assert.AreEqual(1, Vps.LocalizationAttemptCount);
        }

        [Test]
        public void SdkStart_WhenAllowedInTheEditor_CallsLocalizeFrameOnce()
        {
            Assume.That(B9MultiSetSdk.HasStoredAccessToken(), "needs a stored MultiSet sign-in (never created by tests)");
            rig = B9HandoverSceneRig.Open(allowSdkInEditor: true);
            Vps.BeginAutomaticLocalization();

            rig.RunSdkStart();

            Assert.AreEqual(1, rig.Localizer.LocalizeFrameCalls);
            Assert.AreEqual(State.StartingVps, Vps.State, "MultiSet now owns the scan");
        }

        [Test]
        public void SdkStart_WhenLocalizeFrameThrows_FailsWithTheSdkMessage()
        {
            Assume.That(B9MultiSetSdk.HasStoredAccessToken(), "needs a stored MultiSet sign-in (never created by tests)");
            rig = B9HandoverSceneRig.Open(allowSdkInEditor: true);
            rig.Localizer.ThrowOnLocalize = "camera busy";
            Vps.BeginAutomaticLocalization();

            rig.RunSdkStart();

            Assert.AreEqual(State.Failed, Vps.State);
            Assert.AreEqual("Không thể bắt đầu MultiSet VPS: camera busy", Vps.FailureReason);
        }

        [Test]
        public void SdkStart_WhenTheSdkHasNoLocalizeFrame_Fails()
        {
            Assume.That(B9MultiSetSdk.HasStoredAccessToken(), "needs a stored MultiSet sign-in (never created by tests)");
            rig = B9HandoverSceneRig.Open(allowSdkInEditor: true);
            var localizer = new GameObject("No LocalizeFrame").AddComponent<FakeLocalizerWithoutLocalizeFrame>();
            try
            {
                Reconfigure(localizer, allowSdk: true);
                Vps.BeginAutomaticLocalization();
                Assert.AreEqual(State.StartingVps, Vps.State);

                rig.RunSdkStart();

                Assert.AreEqual(State.Failed, Vps.State);
                StringAssert.Contains("không có LocalizeFrame()", Vps.FailureReason);
            }
            finally
            {
                Object.DestroyImmediate(localizer.gameObject);
            }
        }

        [Test]
        public void SdkStart_WhenMultiSetInitialisedByItself_LeavesTheScanToTheSdk()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.BeginAutomaticLocalization();
            Vps.StopAllCoroutines();
            var routine = (IEnumerator)TestAccess.Call(Vps, "StartOfficialMultiSetLocalization");
            Assert.IsTrue(routine.MoveNext(), "waits for the SDK after enabling it");

            rig.Localizer.LocalizationInit.Invoke();

            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.IsFalse(routine.MoveNext(), "no LocalizeFrame call of its own");
            Assert.AreEqual(0, rig.Localizer.LocalizeFrameCalls);
            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.IsFalse(((IEnumerator)TestAccess.Call(Vps, "StartOfficialMultiSetLocalization")).MoveNext(),
                "a start routine that finds the scan already running stops at once");
        }

        [Test]
        public void SdkCallbacks_RequestedAndFailureKeepScanning()
        {
            rig = B9HandoverSceneRig.Open();
            rig.Localizer.LocalizationFailure.Invoke();
            Assert.AreEqual(State.WaitingForEntrance, Vps.State, "callbacks outside a scan are ignored");

            Vps.BeginAutomaticLocalization();
            Vps.StopAllCoroutines();
            rig.Localizer.LocalizationRequested.Invoke();
            Assert.AreEqual(State.Scanning, Vps.State);

            rig.Localizer.LocalizationFailure.Invoke();

            Assert.AreEqual(State.Scanning, Vps.State, "MultiSet retries a failed frame batch by itself");
            Assert.IsFalse(Vps.VpsValid);
            CollectionAssert.Contains(rig.Decisions, "vps:quality_threshold_failed");
            Assert.AreEqual(Time.unscaledTime, TestAccess.Get<float>(Vps, "scanStartedAt"), 1e-4f, "scan clock running");
        }

        [Test]
        public void Success_WithAConfidentPoseOnTheB9Map_HandsOverToIndoorNavigation()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.9f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.IsTrue(Vps.VpsValid);
            Assert.AreEqual(0f, Vps.VpsAgeSeconds);
            Assert.AreEqual(0.9f, Vps.LastVpsConfidence, 1e-5f);
            Assert.IsTrue(Vps.LastVpsConfidenceAvailable);
            Assert.IsTrue(Vps.LastMapIdAvailable);
            Assert.AreEqual(B9HandoverSceneRig.B9MapCode, Vps.LastLocalizedMapId);
            Assert.IsTrue(Vps.LastMapMatchesBuilding);
            // 0.3 * InverseLerp(0.5, 1, 0.9) + 0.2 freshness + 0.2 motion + 0.15 map match, dwell term 0 (no time passed).
            Assert.AreEqual(0.79f, Vps.LastLocalizationQuality, 1e-3f);
            Assert.IsTrue(Vps.VpsThresholdPassed);
            Assert.IsTrue(Vps.VpsDwellGatePassed);
            Assert.AreEqual("VPS", Vps.CandidateSource);
            Assert.AreEqual("accepted", Vps.LastGateReason);
            Assert.AreEqual(0f, Vps.LastPositionDeltaMeters, 1e-4f);
            Assert.AreEqual(0f, Vps.LastHeadingDeltaDegrees, 1e-3f);
            CollectionAssert.IsSupersetOf(rig.Decisions,
                new[] { "vps:dwell_started", "vps:quality_threshold_passed", "vps:dwell_passed" });

            Assert.IsTrue(rig.Foundation.ModelRoot.gameObject.activeSelf, "B9 model shown");
            Assert.IsFalse(rig.B10.IndoorModel.gameObject.activeSelf);
            Assert.IsFalse(rig.Outdoor.RouteController.enabled);
            Assert.IsFalse(rig.Outdoor.PoseController.enabled);
            Assert.IsFalse(rig.Outdoor.LocationProvider.enabled);
            Assert.IsFalse(rig.Outdoor.SchoolGround.gameObject.activeSelf);
            Assert.IsFalse(rig.Outdoor.UserMarker.gameObject.activeSelf);
            Assert.AreEqual("B9", rig.Indoor.RouteController.ActiveBuildingId);
            Assert.AreEqual(rig.Outdoor.RouteController.SelectedRoomId, rig.Indoor.RouteController.DestinationRoomId);
            Assert.IsTrue(rig.Indoor.RouteController.enabled);
            Assert.IsTrue(rig.Indoor.PoseTracker.IsTracking);
            Assert.IsTrue(rig.Foundation.MinimapCamera.orthographic, "minimap framed over the indoor model");
            Assert.Less(Quaternion.Angle(Quaternion.Euler(90f, 0f, 0f), rig.Foundation.MinimapCamera.transform.rotation), 0.01f,
                "looking straight down");
        }

        [Test]
        public void Success_WithConfidenceBelowTheFloor_IsRejectedAndScanningContinues()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.5f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.AreEqual("Confidence VPS 0.50 dưới 0.70", Vps.FailureReason);
            Assert.AreEqual(Vps.FailureReason, Vps.LastGateReason);
            CollectionAssert.Contains(rig.Decisions, "vps:confidence_below_minimum");
            Assert.IsFalse(TestAccess.Get<bool>(Vps, "indoorHandoverPending"));
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
        }

        [Test]
        public void Success_OnAnotherMap_IsRejectedByTheMapIdCheck()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.95f, "MAP_SOMEWHERE_ELSE");
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.AreEqual("Map-ID không khớp B9: MAP_SOMEWHERE_ELSE", Vps.FailureReason);
            Assert.IsFalse(Vps.LastMapMatchesBuilding);
        }

        [Test]
        public void Success_OnAnotherMap_IsAcceptedWhenTheMapIdCheckIsOff()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V4_NoMapIdCheck));
            rig.UseImmediateGates();
            rig.Localizer.SetResult(0.95f, "MAP_SOMEWHERE_ELSE");
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.IsFalse(Vps.LastMapMatchesBuilding);
        }

        [Test]
        public void Success_WithoutConfidenceOrMapId_UsesTheProviderFallback()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates(vpsThreshold: 0.65f);
            rig.Localizer.bestResult = null;
            rig.Localizer.localizedMapId = string.Empty;
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State, "missing optional metadata does not veto the pose");
            Assert.IsFalse(Vps.LastVpsConfidenceAvailable);
            Assert.AreEqual(1f, Vps.LastVpsConfidence);
            Assert.IsFalse(Vps.LastMapIdAvailable);
            Assert.AreEqual(0.70f, Vps.LastLocalizationQuality, 1e-3f, "0.3 + 0.2 + 0.2 + 0.15 * 0 map + 0.15 * 0 dwell");
        }

        [Test]
        public void Success_BelowTheQualityThreshold_KeepsWaitingWhileTheDwellCanStillRaiseIt()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.SetGateParameterSource(new FixedGateSource(0.7f, 0.95f, 0f, 0f));
            rig.Localizer.SetResult(0.9f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();

            int steps = rig.RaiseVpsSuccessAndSettle(maxSteps: 8);

            Assert.AreEqual(8, steps, "still waiting");
            Assert.AreEqual(State.StartingVps, Vps.State);
            StringAssert.StartsWith("Chất lượng VPS 0.79 dưới ngưỡng 0.95", Vps.LastGateReason);
            Assert.IsFalse(Vps.VpsThresholdPassed);
            Assert.AreEqual("LastTrusted", Vps.CandidateSource);
        }

        [Test]
        public void Success_WhenTheScanIsCancelledDuringTheDwell_DropsThePendingHandover()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.SetGateParameterSource(new FixedGateSource(0.7f, 0.72f, 0f, 5f));
            rig.Localizer.SetResult(0.9f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();
            rig.Localizer.LocalizationSuccess.Invoke();
            Vps.StopAllCoroutines();
            var routine = (IEnumerator)TestAccess.Call(Vps, "CompleteIndoorHandoverAfterSdkPose");
            for (int i = 0; i < 4; i++)
                Assert.IsTrue(routine.MoveNext());
            StringAssert.StartsWith("VPS dwell 0.00s/5.00s", Vps.LastGateReason);
            CollectionAssert.Contains(rig.Decisions, "vps:dwell_started");

            rig.Localizer.SetResult(0.71f, B9HandoverSceneRig.B9MapCode);
            Assert.IsTrue(routine.MoveNext());
            CollectionAssert.Contains(rig.Decisions, "vps:dwell_reset", "quality fell below tau");
            CollectionAssert.Contains(rig.Decisions, "vps:quality_threshold_failed");

            Vps.CancelLocalization();
            Assert.IsFalse(routine.MoveNext());

            Assert.AreEqual(State.WaitingForEntrance, Vps.State);
            Assert.IsFalse(TestAccess.Get<bool>(Vps, "indoorHandoverPending"));
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
        }

        [Test]
        public void Success_WithoutDwell_RejectsALowQualityPoseAtOnce()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V3_NoDwellTime));
            Vps.SetGateParameterSource(new FixedGateSource(0.7f, 0.95f, 0f, 0f));
            rig.Localizer.SetResult(0.9f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.Scanning, Vps.State);
            StringAssert.StartsWith("Chất lượng VPS", Vps.FailureReason);
        }

        [Test]
        public void Success_WithTheFixedGeometricBaseline_AcceptsTheFirstPose()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.V1_FixedGeometric));
            rig.Localizer.SetResult(0.75f, "MAP_SOMEWHERE_ELSE");
            Vps.ConfigureLocalizationTiming(0f);
            Vps.BeginAutomaticLocalization();

            int steps = rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.AreEqual(1, steps, "no settle wait and no dwell");
            Assert.IsTrue(Vps.VpsDwellGatePassed, "no dwell gate");
        }

        [Test]
        public void Success_OutsideAScanOrWhilePending_IsIgnored()
        {
            rig = B9HandoverSceneRig.Open();
            rig.Localizer.LocalizationSuccess.Invoke();
            Assert.AreEqual(State.WaitingForEntrance, Vps.State);
            Assert.IsFalse(Vps.VpsValid);

            Vps.BeginAutomaticLocalization();
            rig.Localizer.LocalizationSuccess.Invoke();
            Vps.StopAllCoroutines();
            Assert.IsTrue(TestAccess.Get<bool>(Vps, "indoorHandoverPending"));
            float acceptedAt = TestAccess.Get<float>(Vps, "localizationSucceededAt");

            rig.Localizer.LocalizationSuccess.Invoke();
            Vps.StopAllCoroutines();

            Assert.AreEqual(acceptedAt, TestAccess.Get<float>(Vps, "localizationSucceededAt"));
        }

        [Test]
        public void CompleteApproximatePdrLocalization_PutsTheEstimateUnderTheCameraAndKeepsTheMapLevel()
        {
            rig = B9HandoverSceneRig.Open();
            Camera camera = rig.Foundation.ArCamera;
            camera.transform.SetPositionAndRotation(new Vector3(3f, 1.4f, -2f), Quaternion.Euler(25f, 70f, 10f));
            Transform mapSpace = rig.Foundation.MapSpace;
            Vector3 estimate = rig.Room("B9-104").transform.position;
            Vector3 estimateLocal = mapSpace.InverseTransformPoint(estimate);
            Assert.IsFalse(Vps.CompleteApproximatePdrLocalization(estimate, Quaternion.identity), "no scan running");

            Vps.BeginAutomaticLocalization();
            bool completed = Vps.CompleteApproximatePdrLocalization(estimate, Quaternion.Euler(0f, 40f, 0f), null);

            Assert.IsTrue(completed);
            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.IsTrue(Vps.IsApproximatePdrLocalization);
            Assert.IsFalse(Vps.VpsValid);
            Assert.AreEqual("PDR approximate pose", Vps.LastGateReason);
            CollectionAssert.Contains(rig.Decisions, "vps:pdr_approximate_localization");
            Assert.Less(Vector3.Distance(mapSpace.TransformPoint(estimateLocal), camera.transform.position), 1e-3f,
                "the estimated map point now lies at the camera");
            Assert.Less(Vector3.Angle(mapSpace.up, Vector3.up), 0.01f, "camera pitch and roll do not tilt the map");
            Assert.AreEqual(70f - 40f, mapSpace.eulerAngles.y, 0.05f, "the camera heading is the estimated heading");
        }

        [Test]
        public void CompleteApproximatePdrLocalization_WhenTheCameraLooksStraightDown_DoesNotGuessAHeading()
        {
            rig = B9HandoverSceneRig.Open();
            rig.Foundation.ArCamera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            Vps.BeginAutomaticLocalization();

            Assert.IsFalse(Vps.CompleteApproximatePdrLocalization(Vector3.zero, Quaternion.identity, "timeout"));

            Assert.IsFalse(Vps.IsApproximatePdrLocalization);
            Assert.AreEqual(State.StartingVps, Vps.State);
        }

        [Test]
        public void CompleteApproximatePdrLocalization_AfterAFailedScan_NeedsAStartedScan()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.BeginAutomaticLocalization();
            rig.RunSdkStart();
            Assert.AreEqual(State.Failed, Vps.State);

            TestAccess.Set(Vps, "scanStartedAt", 0f);
            Assert.IsFalse(Vps.CompleteApproximatePdrLocalization(Vector3.zero, Quaternion.identity));

            TestAccess.Set(Vps, "scanStartedAt", 0.001f);
            Assert.IsTrue(Vps.CompleteApproximatePdrLocalization(Vector3.zero, Quaternion.identity));
            Assert.AreEqual(State.IndoorLocalized, Vps.State);
        }

        [Test]
        public void ReturnToOutdoor_StopsVpsAndHidesTheIndoorModel()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            Vps.BeginAutomaticLocalization();
            rig.RaiseVpsSuccessAndSettle();
            Assert.AreEqual(State.IndoorLocalized, Vps.State);

            Vps.ReturnToOutdoor();

            Assert.AreEqual(State.WaitingForEntrance, Vps.State);
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
            Assert.IsFalse(rig.Indoor.RouteController.enabled);
            Assert.IsFalse(rig.Indoor.PoseTracker.IsTracking);
            Assert.IsFalse(rig.Localizer.gameObject.activeSelf);
            Assert.AreEqual(0f, Vps.CurrentScanElapsedSeconds);
        }

        [Test]
        public void SelectBuildingForRoom_SwitchesBetweenB9AndB10()
        {
            rig = B9HandoverSceneRig.Open();

            Assert.IsTrue(Vps.SelectBuildingForRoom(" b10-101 "));
            Assert.AreEqual("B10", Vps.ActiveBuildingId);
            Assert.AreEqual(rig.B10.MapCode, Vps.ActiveMapCode);

            Assert.IsTrue(Vps.SelectBuildingForRoom("B9-104"));
            Assert.AreEqual("B9", Vps.ActiveBuildingId);
            Assert.IsTrue(Vps.SelectBuildingForRoom(null));
            Assert.AreEqual("B9", Vps.ActiveBuildingId);

            TestAccess.Set(Vps, "b10Building", null);
            Assert.IsTrue(Vps.SelectBuildingForRoom("B10-102"), "finds B10 in the scene");
            TestAccess.Set(rig.B10, "mapCode", " ");
            Assert.IsFalse(Vps.SelectBuildingForRoom("B10-102"), "B10 without a map code");
        }

        [Test]
        public void B10Localization_ConfiguresTheB10MapAndRoutesToTheB10Room()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            Assert.IsTrue(rig.Outdoor.RouteController.SetDestinationRoom("B10-101"));
            Assert.IsTrue(Vps.SelectBuildingForRoom("B10-101"));
            rig.Localizer.SetResult(0.9f, rig.B10.MapCode.ToLowerInvariant());

            Vps.BeginAutomaticLocalization();
            Assert.AreEqual(rig.B10.MapCode, rig.Localizer.mapOrMapsetCode);
            Assert.AreSame(rig.B10.IndoorMapSpace.gameObject, rig.Localizer.mapSpace);
            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.IsTrue(Vps.LastMapMatchesBuilding, "map codes compare without case");
            Assert.IsTrue(rig.B10.IndoorModel.gameObject.activeSelf);
            Assert.IsFalse(rig.Foundation.ModelRoot.gameObject.activeSelf);
            Assert.AreEqual("B10", rig.Indoor.RouteController.ActiveBuildingId);
            Assert.AreEqual("B10-101", rig.Indoor.RouteController.DestinationRoomId);

            Vps.ReturnToOutdoor();
            Assert.IsFalse(rig.B10.IndoorModel.gameObject.activeSelf);
        }

        [Test]
        public void B10Localization_OnTheB9Map_IsRejected()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            Vps.SelectBuildingForRoom("B10-101");
            rig.Localizer.SetResult(0.9f, B9HandoverSceneRig.B9MapCode);
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.AreEqual("Map-ID không khớp B10: " + B9HandoverSceneRig.B9MapCode, Vps.FailureReason);
        }

        [Test]
        public void StartLocalization_WithAnIncompleteSetup_FailsWithTheReason()
        {
            rig = B9HandoverSceneRig.Open();

            AssertStartFails(null, rig.SdkRoot, rig.Localizer, rig.Foundation, "Thiếu cấu hình tòa B9.");

            B9BuildingDefinition oldMap = Object.Instantiate(rig.Building);
            try
            {
                TestAccess.Set(oldMap, "primaryMapCode", "MAP_OLD");
                AssertStartFails(oldMap, rig.SdkRoot, rig.Localizer, rig.Foundation, "Mã VPS B9 không đúng " + B9HandoverSceneRig.B9MapCode + ".");
            }
            finally
            {
                Object.DestroyImmediate(oldMap);
            }

            AssertStartFails(rig.Building, null, rig.Localizer, rig.Foundation, "Thiếu runtime MultiSet SDK.");
            AssertStartFails(rig.Building, rig.SdkRoot, null, rig.Foundation, "Thiếu runtime MultiSet SDK.");
            AssertStartFails(rig.Building, rig.SdkRoot, rig.Localizer, null, "Thiếu Map Space/model/NavMesh indoor B9.");
        }

        [Test]
        public void StartLocalization_ForB10WithAnIncompleteB10_FailsWithTheReason()
        {
            rig = B9HandoverSceneRig.Open();
            Assert.IsTrue(Vps.SelectBuildingForRoom("B10-101"));

            TestAccess.Set(rig.B10, "indoorNavMesh", null);
            Vps.BeginAutomaticLocalization();
            Assert.AreEqual(State.Failed, Vps.State);
            Assert.AreEqual("B10 indoor NavMesh is missing", Vps.FailureReason);

            TestAccess.Set(Vps, "b10Building", null);
            Vps.RetryLocalization();
            Assert.AreEqual("Thiếu cấu hình runtime tòa B10.", Vps.FailureReason);
            Assert.AreEqual(string.Empty, Vps.ActiveMapCode);
        }

        [Test]
        public void StartLocalization_WithAnotherSdkBuild_ReportsWhatCannotBeConfigured()
        {
            rig = B9HandoverSceneRig.Open();

            AssertLocalizerFails<FakeLocalizerWithoutMapCode>("Không gán được mã map B9 cho MultiSet.");
            AssertLocalizerFails<FakeLocalizerWithOnlyMapCode>("Không gán được Map Space B9 cho MultiSet.");
            AssertLocalizerFails<FakeLocalizerWithTransformMapSpace>("MultiSet thiếu cấu hình localizationType.");
            AssertLocalizerFails<FakeLocalizerWithoutMapMode>("Không chọn được chế độ Single Map B9: ");
            AssertLocalizerFails<FakeLocalizerWithoutEvents>("Không nối được callback LocalizationSuccess/Failure của MultiSet.");
        }

        [Test]
        public void Update_WithoutExternalControl_StartsVpsOnArrivalAtTheB9Entrance()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.Update_();
            Assert.AreEqual(State.WaitingForEntrance, Vps.State, "external control (HARMONY) is on in the scene");

            Vps.SetExternalHandoverControl(false);
            Vps.Update_();
            Assert.AreEqual(State.WaitingForEntrance, Vps.State, "not at the entrance yet");

            rig.SetGps(rig.Outdoor.OutdoorMap.EntranceCampusPosition);
            Assert.IsTrue(rig.Outdoor.RouteController.SetDestinationRoom("B9-104"));
            rig.Outdoor.RouteController.RefreshNow();
            Assert.IsTrue(rig.Outdoor.RouteController.HasArrivedAtEntrance);
            Vps.Update_();

            Assert.AreEqual(State.StartingVps, Vps.State);
        }

        [Test]
        public void LateUpdate_WhenMultiSetPlacedTheMapOnItsSide_TurnsItBackToLevel()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            Camera camera = rig.Foundation.ArCamera;
            camera.transform.SetPositionAndRotation(new Vector3(1f, 1.5f, 2f), Quaternion.identity);
            Vps.BeginAutomaticLocalization();
            rig.RaiseVpsSuccessAndSettle();
            Transform mapSpace = rig.Foundation.MapSpace;
            mapSpace.rotation = Quaternion.AngleAxis(90f, camera.transform.forward) * mapSpace.rotation;
            Vector3 cameraInMap = mapSpace.InverseTransformPoint(camera.transform.position);

            TestAccess.Call(Vps, "LateUpdate");

            Assert.Less(Vector3.Angle(mapSpace.up, Vector3.up), 0.5f);
            Assert.Less(Vector3.Distance(mapSpace.InverseTransformPoint(camera.transform.position), cameraInMap), 1e-3f,
                "turned about the camera, which keeps its place in the map");
            CollectionAssert.Contains(rig.Decisions, "vps:map_leveled");

            rig.Decisions.Clear();
            TestAccess.Call(Vps, "LateUpdate");
            Assert.IsEmpty(rig.Decisions, "a level map is left alone");
        }

        [Test]
        public void LateUpdate_BeforeLocalization_LeavesTheMapAlone()
        {
            rig = B9HandoverSceneRig.Open();
            Transform mapSpace = rig.Foundation.MapSpace;
            mapSpace.rotation = Quaternion.Euler(0f, 0f, 90f);

            TestAccess.Call(Vps, "LateUpdate");

            Assert.AreEqual(90f, Vector3.Angle(mapSpace.up, Vector3.up), 0.01f);
        }

        [Test]
        public void TryLevelMapRotation_TurnsOnlyMapsTiltedPastFortyFiveDegrees()
        {
            Vector3 forward = Vector3.forward;

            Assert.IsFalse(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 30f, 0f), forward, out Quaternion correction));
            Assert.AreEqual(Quaternion.identity, correction);
            Assert.IsFalse(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 0f, 30f), forward, out _), "30 deg is kept");
            Assert.IsFalse(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 0f, 90f), Vector3.zero, out _), "no view axis");
            Assert.IsFalse(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 0f, 90f), Vector3.right, out _),
                "map up along the view axis: no turn about it helps");
            Assert.IsFalse(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(60f, 0f, 0f), forward, out _),
                "pitched about the camera's right axis: a roll would not fix it");

            Assert.IsTrue(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 0f, 90f), forward, out correction));
            Assert.Less(Vector3.Angle(correction * Quaternion.Euler(0f, 0f, 90f) * Vector3.up, Vector3.up), 0.01f);
            Assert.IsTrue(B9VpsTransitionController.TryLevelMapRotation(Quaternion.Euler(0f, 0f, 180f), forward, out correction),
                "upside down");
            Assert.AreEqual(180f, Quaternion.Angle(Quaternion.identity, correction), 0.01f);
        }

        [Test]
        public void OnDisable_StopsTheSdkAndStopsListening()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.BeginAutomaticLocalization();

            TestAccess.Call(Vps, "OnDisable");

            Assert.IsFalse(rig.Localizer.gameObject.activeSelf);
            rig.Localizer.LocalizationInit.Invoke();
            Assert.AreEqual(State.StartingVps, Vps.State, "callbacks no longer reach the controller");

            TestAccess.Call(Vps, "OnEnable");
            rig.Localizer.LocalizationInit.Invoke();
            Assert.AreEqual(State.Scanning, Vps.State);
        }

        [Test]
        public void DebugMenu_SimulatesArrivalSuccessAndFailure()
        {
            rig = B9HandoverSceneRig.Open();
            TestAccess.Call(Vps, "DebugLocalizationFailure");
            Assert.AreEqual(State.Scanning, Vps.State);
            Assert.IsFalse(Vps.VpsValid);

            Vps.CancelLocalization();
            TestAccess.Call(Vps, "DebugLocalizationSuccess");
            Vps.StopAllCoroutines();
            Assert.IsTrue(Vps.VpsValid);
            Assert.IsTrue(TestAccess.Get<bool>(Vps, "indoorHandoverPending"));

            Vps.CancelLocalization();
            TestAccess.Call(Vps, "DebugStartVps");
            Vps.StopAllCoroutines();
            Assert.AreEqual(State.StartingVps, Vps.State);
            TestAccess.Call(Vps, "DebugStartVps");
            Assert.AreEqual(1, Vps.LocalizationAttemptCount);
        }

        [Test]
        public void GateParameters_ComeFromTheProfileUnlessASourceIsSet()
        {
            rig = B9HandoverSceneRig.Open();
            Vps.ApplyExperimentProfile(B9HarmonyExperimentProfile.For(B9HarmonyVersion.TF_TunedFixed));

            B9HandoverGateParameters tuned = Vps.CurrentGateParameters;
            Assert.AreEqual(0.82f, tuned.VpsThreshold, 1e-5f);
            Assert.AreEqual(3.5f, tuned.VpsDwellSeconds, 1e-5f);
            Assert.AreEqual(0.82f, TestAccess.Get<float>(Vps, "minimumLocalizationQuality"), 1e-5f);

            var source = new FixedGateSource(0.6f, 0.65f, 1f, 1.5f);
            Vps.SetGateParameterSource(source);
            Assert.AreEqual(0.65f, Vps.CurrentGateParameters.VpsThreshold, 1e-5f);
            Assert.AreEqual(1, source.Calls);
        }

        [Test]
        public void AttachIndoorNavigation_WithoutIndoorContext_StillShowsTheModel()
        {
            rig = B9HandoverSceneRig.Open();
            rig.UseImmediateGates();
            Vps.AttachIndoorNavigation(null);
            Vps.Configure(rig.Building, rig.SdkRoot, rig.Localizer, null, rig.Foundation, null);
            Vps.BeginAutomaticLocalization();

            rig.RaiseVpsSuccessAndSettle();

            Assert.AreEqual(State.IndoorLocalized, Vps.State);
            Assert.IsTrue(rig.Foundation.ModelRoot.gameObject.activeSelf);
            Assert.IsTrue(rig.Outdoor.RouteController.enabled, "no outdoor context: nothing outdoors is touched");
        }

        private void AssertStartFails(
            B9BuildingDefinition building,
            GameObject sdkRoot,
            MonoBehaviour localizer,
            Scene.B9SceneContext foundation,
            string reason)
        {
            Vps.CancelLocalization();
            Vps.Configure(building, sdkRoot, localizer, rig.Outdoor, foundation, rig.MapVisibility);
            Vps.BeginAutomaticLocalization();
            Assert.AreEqual(State.Failed, Vps.State, reason);
            Assert.AreEqual(reason, Vps.FailureReason);
        }

        private void AssertLocalizerFails<T>(string reason) where T : MonoBehaviour
        {
            var localizer = new GameObject(typeof(T).Name).AddComponent<T>();
            try
            {
                Vps.CancelLocalization();
                Reconfigure(localizer, allowSdk: false);
                Vps.BeginAutomaticLocalization();
                Assert.AreEqual(State.Failed, Vps.State, typeof(T).Name);
                StringAssert.StartsWith(reason, Vps.FailureReason, typeof(T).Name);
            }
            finally
            {
                Object.DestroyImmediate(localizer.gameObject);
            }
        }

        private void Reconfigure(MonoBehaviour localizer, bool allowSdk)
        {
            TestAccess.Call(Vps, "UnsubscribeSdkEvents");
            Vps.Configure(rig.Building, rig.SdkRoot, localizer, rig.Outdoor, rig.Foundation, rig.MapVisibility, allowSdk);
        }
    }

    internal static class VpsTestExtensions
    {
        public static void Update_(this B9VpsTransitionController vps) => TestAccess.Call(vps, "Update");
    }
}
