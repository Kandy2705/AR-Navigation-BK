using System;
using System.Collections;
using System.Reflection;
using ARNavB9V2.Data;
using ARNavB9V2.Experiment;
using ARNavB9V2.Indoor;
using ARNavB9V2.Outdoor;
using ARNavB9V2.Reliability;
using ARNavB9V2.Scene;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Vps
{
    /// <summary>
    /// Owns the automatic handover from outdoor GPS navigation to B9 VPS localization.
    /// MultiSet is accessed through its public runtime component and UnityEvents, while
    /// the V2 flow remains independent from the legacy hybrid scripts.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class B9VpsTransitionController : MonoBehaviour
    {
        public enum TransitionState
        {
            WaitingForEntrance,
            StartingVps,
            Scanning,
            IndoorLocalized,
            Failed,
        }

        private const BindingFlags ReflectionFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Header("B9 + MultiSet")]
        [SerializeField] private B9BuildingDefinition building;
        [SerializeField] private B10BuildingAuthoring b10Building;
        [SerializeField] private GameObject sdkManagerRoot;
        [SerializeField] private MonoBehaviour mapLocalizationManager;

        [Header("Outdoor handover")]
        [SerializeField] private B9OutdoorSceneContext outdoorContext;

        [Header("Indoor handover")]
        [SerializeField] private B9SceneContext foundation;
        [SerializeField] private B9MapVisibility mapVisibility;
        [SerializeField] private B9IndoorSceneContext indoorContext;
        [SerializeField, Min(0f)] private float localizationPoseSettleSeconds = 0.35f;
        [SerializeField] private bool allowSdkInvocationInEditor;
        [Tooltip("How long a scan waits for MultiSet to sign in before failing (instead of letting the SDK reload the app).")]
        [SerializeField] private float signInTimeoutSeconds = 15f;
        [SerializeField] private bool externalHandoverControl;
        [Header("HARMONY experiment gates")]
        [SerializeField] private bool useQualityThreshold = true;
        [SerializeField] private bool useTemporalDwell = true;
        [SerializeField] private bool useMapIdCheck = true;
        [SerializeField] private bool useRecoveryFsm = true;
        [SerializeField, Range(0f, 1f)] private float minimumLocalizationQuality = 0.45f;
        [SerializeField, Min(0f)] private float localizationDwellSeconds = 1.2f;
        [SerializeField, Min(0.1f)] private float stablePositionDeltaMeters = 2.5f;
        [SerializeField, Range(1f, 180f)] private float stableHeadingDeltaDegrees = 60f;

        [Header("MultiSet query")]
        [Tooltip("Lowest MultiSet confidence accepted as a pose. Written to the SDK's _confidenceThreshold "
                 + "(with confidenceCheck on) when VPS starts, and checked again before the handover. "
                 + "MultiSet recommends 0.7 for repetitive corridors; the SDK prefab ships 0.3.")]
        [SerializeField, Range(0f, 1f)] private float sdkConfidenceThreshold = 0.7f;

        private UnityEvent localizationInitEvent;
        private UnityEvent localizationRequestedEvent;
        private UnityEvent localizationSuccessEvent;
        private UnityEvent localizationFailureEvent;
        private Coroutine sdkStartCoroutine;
        private bool localizationInitObserved;
        private float scanStartedAt;
        private bool eventsSubscribed;
        private bool indoorHandoverPending;
        private int localizationAttemptCount;
        private B9HarmonyExperimentProfile experimentProfile =
            B9HarmonyExperimentProfile.For(B9HarmonyVersion.V5_FullHarmony);
        private float localizationSucceededAt = -1f;
        private bool lastRejectionIsFinal;
        private float vpsStableSince = -1f;
        private bool previousVpsThresholdPassed;
        private bool previousVpsDwellPassed;
        private string activeBuildingId = "B9";
        private IB9HandoverGateParameterSource gateParameterSource;

        public TransitionState State { get; private set; } = TransitionState.WaitingForEntrance;
        public string FailureReason { get; private set; } = string.Empty;
        public string ActiveBuildingId => activeBuildingId;
        public string ActiveMapCode => IsB10Active
            ? b10Building != null ? b10Building.MapCode : string.Empty
            : building != null ? building.PrimaryMapCode : string.Empty;
        public bool IsApproximatePdrLocalization { get; private set; }
        public bool RetryAvailable => useRecoveryFsm && State == TransitionState.Failed;
        public int LocalizationAttemptCount => localizationAttemptCount;
        public float LastLocalizationQuality { get; private set; } = 0.5f;
        public bool VpsValid { get; private set; }
        public float VpsAgeSeconds => localizationSucceededAt < 0f
            ? float.PositiveInfinity
            : Mathf.Max(0f, Time.unscaledTime - localizationSucceededAt);
        public float LastVpsConfidence { get; private set; }
        public bool LastVpsConfidenceAvailable { get; private set; }
        public string LastLocalizedMapId { get; private set; } = string.Empty;
        public bool LastMapIdAvailable { get; private set; }
        public bool LastMapMatchesBuilding { get; private set; }
        public float VpsStableSeconds => vpsStableSince < 0f
            ? 0f
            : Mathf.Max(0f, Time.unscaledTime - vpsStableSince);
        public bool VpsThresholdPassed { get; private set; }
        public bool VpsDwellGatePassed { get; private set; }
        public float LastPositionDeltaMeters { get; private set; }
        public float LastHeadingDeltaDegrees { get; private set; }
        public string CandidateSource => VpsThresholdPassed && VpsDwellGatePassed
            ? "VPS"
            : "LastTrusted";
        public string LastGateReason { get; private set; } = string.Empty;
        public float SdkConfidenceThreshold => sdkConfidenceThreshold;

        /// <summary>True once the SDK accepted the confidence threshold (its fields exist and were written).</summary>
        public bool SdkConfidenceGateApplied { get; private set; }

        /// <summary>
        /// VPS query settings for the research log ("vps_manager=…;vps_conf_min=0.70;…"): which MultiSet
        /// component queries, the confidence floor, whether the SDK took it, and its request attempts.
        /// Separated by ';' so it fits one CSV cell.
        /// </summary>
        public string VpsQueryConfigLabel => B9MultiSetSdk.ConfigLabel(
            mapLocalizationManager,
            sdkConfidenceThreshold,
            SdkConfidenceGateApplied);
        public float CurrentScanElapsedSeconds => scanStartedAt > 0f
            && (State == TransitionState.StartingVps
                || State == TransitionState.Scanning
                || State == TransitionState.Failed)
                ? Mathf.Max(0f, Time.unscaledTime - scanStartedAt)
                : 0f;
        public event Action<TransitionState> StateChanged;
        public event Action<string, string> ExperimentDecision;

        public void ApplyExperimentProfile(B9HarmonyExperimentProfile profile)
        {
            useQualityThreshold = profile.QualityThreshold;
            useTemporalDwell = profile.TemporalDwell;
            useMapIdCheck = profile.MapIdCheck;
            useRecoveryFsm = profile.RecoveryFsm;
            experimentProfile = profile;
            minimumLocalizationQuality = profile.VpsEnterReliability;
            localizationDwellSeconds = profile.VpsDwellSeconds;
            ResetResearchGateState();
        }

        public void SetGateParameterSource(IB9HandoverGateParameterSource source)
        {
            gateParameterSource = source;
        }

        public B9HandoverGateParameters CurrentGateParameters => gateParameterSource != null
            ? gateParameterSource.GetGateParameters(experimentProfile)
            : B9HandoverGateParameters.FromProfile(experimentProfile);

        public void SetExternalHandoverControl(bool enabled)
        {
            externalHandoverControl = enabled;
        }

        public bool SelectBuildingForRoom(string roomId)
        {
            bool wantsB10 = !string.IsNullOrWhiteSpace(roomId)
                            && roomId.Trim().StartsWith(
                                "B10-",
                                StringComparison.OrdinalIgnoreCase);
            if (wantsB10)
            {
                if (b10Building == null)
                    b10Building = FindFirstObjectByType<B10BuildingAuthoring>(
                        FindObjectsInactive.Include);
                if (b10Building == null
                    || !b10Building.ValidateRuntimeConfiguration(out _))
                    return false;
                activeBuildingId = "B10";
            }
            else
            {
                activeBuildingId = "B9";
            }

            return true;
        }

        public void Configure(
            B9BuildingDefinition definition,
            GameObject sdkRoot,
            MonoBehaviour localizer,
            B9OutdoorSceneContext outdoor,
            B9SceneContext sceneFoundation,
            B9MapVisibility visibility,
            bool invokeSdkInEditor = false)
        {
            building = definition;
            sdkManagerRoot = sdkRoot;
            mapLocalizationManager = localizer;
            outdoorContext = outdoor;
            foundation = sceneFoundation;
            mapVisibility = visibility;
            allowSdkInvocationInEditor = invokeSdkInEditor;
        }

        public void AttachIndoorNavigation(B9IndoorSceneContext context)
        {
            indoorContext = context;
        }

        public void ConfigureLocalizationTiming(float poseSettleSeconds = 0.35f)
        {
            localizationPoseSettleSeconds = Mathf.Max(0f, poseSettleSeconds);
        }

        private void Awake()
        {
            if (b10Building == null)
                b10Building = FindFirstObjectByType<B10BuildingAuthoring>(
                    FindObjectsInactive.Include);
            if (sdkManagerRoot != null)
                sdkManagerRoot.SetActive(true);
            if (foundation != null && foundation.ModelRoot != null)
                foundation.ModelRoot.gameObject.SetActive(false);
            if (b10Building != null && b10Building.IndoorModel != null)
                b10Building.IndoorModel.gameObject.SetActive(false);
            indoorContext?.PrepareForLocalization();
            TrySubscribeSdkEvents();
            // Keep the official MultiSet component dormant outdoors. Its own
            // auto/background/relocalization flow starts inside the VPS region.
            SetMultiSetLocalizerEnabled(false);
        }

        private void OnEnable()
        {
            TrySubscribeSdkEvents();
        }

        private void OnDisable()
        {
            StopSdkStartCoroutine();
            UnsubscribeSdkEvents();
            SetMultiSetLocalizerEnabled(false);
        }

        // MultiSet places the map from the AR camera's pose. On the iPhone whose ARKit pose comes 90 degrees turned
        // about the view axis (see B9ArCameraRollFix), a pose read before the fix runs stands the map on its side
        // and the route points at the sky. ARKit's world is level, so a map tilted far from it is turned back.
        private void LateUpdate()
        {
            if (indoorHandoverPending || State == TransitionState.IndoorLocalized)
                LevelActiveMapSpace();
        }

        private void LevelActiveMapSpace()
        {
            Transform mapSpace = ActiveMapSpace;
            Camera camera = foundation != null ? foundation.ArCamera : null;
            if (mapSpace == null || camera == null
                || !TryLevelMapRotation(mapSpace.rotation, camera.transform.forward, out Quaternion correction))
                return;

            float tiltBefore = Vector3.Angle(mapSpace.up, Vector3.up);
            Vector3 pivot = camera.transform.position;
            mapSpace.SetPositionAndRotation(
                pivot + correction * (mapSpace.position - pivot),
                correction * mapSpace.rotation);
            ExperimentDecision?.Invoke(
                "map_leveled",
                $"map space tilted {tiltBefore:0}deg from level; turned about the camera view axis to {Vector3.Angle(mapSpace.up, Vector3.up):0}deg");
        }

        /// <summary>
        /// The turn about the camera's view axis (a multiple of 90 degrees) that brings a map tilted more than 45 degrees
        /// back to level; false when the map is already near level or no such turn makes it better.
        /// </summary>
        public static bool TryLevelMapRotation(Quaternion mapRotation, Vector3 cameraForward, out Quaternion correction)
        {
            correction = Quaternion.identity;
            Vector3 mapUp = mapRotation * Vector3.up;
            float tilt = Vector3.Angle(mapUp, Vector3.up);
            if (tilt < 45f || cameraForward.sqrMagnitude < 1e-6f)
                return false;

            Vector3 axis = cameraForward.normalized;
            Vector3 from = Vector3.ProjectOnPlane(mapUp, axis);
            Vector3 to = Vector3.ProjectOnPlane(Vector3.up, axis);
            if (from.sqrMagnitude < 1e-4f || to.sqrMagnitude < 1e-4f)
                return false;

            float rounded = Mathf.Round(Vector3.SignedAngle(from, to, axis) / 90f) * 90f;
            if (Mathf.Abs(rounded) < 1f)
                return false;

            correction = Quaternion.AngleAxis(rounded, axis);
            return Vector3.Angle(correction * mapUp, Vector3.up) < tilt;
        }

        private void Update()
        {
            if (!externalHandoverControl
                && State == TransitionState.WaitingForEntrance
                && outdoorContext != null
                && outdoorContext.RouteController != null
                && outdoorContext.RouteController.HasArrivedAtEntrance)
            {
                BeginAutomaticLocalization();
            }

            // MultiSet owns first-localization retry, background localization and
            // relocalization. HARMONY does not run a competing scan timeout.
        }

        public void BeginAutomaticLocalization()
        {
            if (State != TransitionState.WaitingForEntrance)
                return;
            StartLocalizationAttempt();
        }

        public void RetryLocalization()
        {
            if (!RetryAvailable)
                return;
            StartLocalizationAttempt();
        }

        public void CancelLocalization()
        {
            StopSdkStartCoroutine();
            SetMultiSetLocalizerEnabled(false);
            IsApproximatePdrLocalization = false;
            indoorHandoverPending = false;
            scanStartedAt = 0f;
            FailureReason = string.Empty;
            SetState(TransitionState.WaitingForEntrance);
        }

        public void ReturnToOutdoor()
        {
            CancelLocalization();
            indoorContext?.PrepareForLocalization();
            if (foundation != null && foundation.ModelRoot != null)
                foundation.ModelRoot.gameObject.SetActive(false);
            if (b10Building != null && b10Building.IndoorModel != null)
                b10Building.IndoorModel.gameObject.SetActive(false);
        }

        private void StartLocalizationAttempt()
        {
            StopSdkStartCoroutine();
            SetMultiSetLocalizerEnabled(false);
            IsApproximatePdrLocalization = false;
            FailureReason = string.Empty;
            LastGateReason = string.Empty;
            ResetResearchGateState();
            indoorHandoverPending = false;
            localizationInitObserved = false;
            localizationAttemptCount++;
            scanStartedAt = 0f;

            if (!ValidateRuntimeReferences(out string reason))
            {
                Fail(reason);
                return;
            }

            if (!ConfigureMultiSetForActiveBuilding(out reason))
            {
                Fail(reason);
                return;
            }

            TrySubscribeSdkEvents();
            if (!eventsSubscribed)
            {
                Fail("Không nối được callback LocalizationSuccess/Failure của MultiSet.");
                return;
            }

            scanStartedAt = Time.unscaledTime;
            SetState(TransitionState.StartingVps);
            sdkStartCoroutine = StartCoroutine(StartOfficialMultiSetLocalization());
        }

        private IEnumerator StartOfficialMultiSetLocalization()
        {
            if (RequiresMultiSetSignIn())
            {
                // The localizer stays off until MultiSet holds a token: its first request without one makes the SDK
                // reload build scene 0, which is the app shell (the app restarts on the splash screen).
                bool requested = B9MultiSetSdk.RequestAuthentication(B9MultiSetSdk.FindSdkManager(sdkManagerRoot));
                ExperimentDecision?.Invoke("multiset_sign_in_wait", requested ? "requested" : "no_sdk_manager");
                float deadline = Time.unscaledTime + Mathf.Max(1f, signInTimeoutSeconds);
                while (!B9MultiSetSdk.HasStoredAccessToken() && Time.unscaledTime < deadline)
                {
                    if (State != TransitionState.StartingVps)
                    {
                        sdkStartCoroutine = null;
                        yield break;
                    }
                    yield return new WaitForSecondsRealtime(0.25f);
                }

                if (!B9MultiSetSdk.HasStoredAccessToken())
                {
                    sdkStartCoroutine = null;
                    Fail("Chưa đăng nhập được MultiSet. Kiểm tra mạng rồi thử quét lại.");
                    yield break;
                }
                ExperimentDecision?.Invoke("multiset_sign_in_ready", string.Empty);
            }

            if (State != TransitionState.StartingVps)
            {
                sdkStartCoroutine = null;
                yield break;
            }
            SetMultiSetLocalizerEnabled(true);

            // Enabling the component subscribes it to MultiSet authentication again.
            // If authentication completed while it was disabled outdoors, that event
            // is not replayed, so trigger the SDK's public entry point once. MultiSet
            // remains responsible for frame count/interval, first-success retries,
            // background localization and relocalization.
            yield return new WaitForSecondsRealtime(2.25f);

            if (localizationInitObserved
                || mapLocalizationManager == null
                || !mapLocalizationManager.isActiveAndEnabled
                || State != TransitionState.StartingVps)
            {
                sdkStartCoroutine = null;
                yield break;
            }

#if UNITY_EDITOR
            if (!allowSdkInvocationInEditor)
            {
                sdkStartCoroutine = null;
                Fail("VPS thật chỉ quét trên thiết bị. Build iOS/Android để thử camera hoặc dùng Debug/Simulate VPS Success.");
                yield break;
            }
#endif

            MethodInfo method = mapLocalizationManager.GetType().GetMethod(
                "LocalizeFrame",
                ReflectionFlags,
                null,
                Type.EmptyTypes,
                null);
            if (method == null)
            {
                sdkStartCoroutine = null;
                Fail("MultiSet MapLocalizationManager không có LocalizeFrame().");
                yield break;
            }

            try
            {
                method.Invoke(mapLocalizationManager, null);
            }
            catch (TargetInvocationException exception)
            {
                sdkStartCoroutine = null;
                string detail = exception.InnerException != null
                    ? exception.InnerException.Message
                    : exception.Message;
                Fail("Không thể bắt đầu MultiSet VPS: " + detail);
                yield break;
            }
            catch (Exception exception)
            {
                sdkStartCoroutine = null;
                Fail("Không thể bắt đầu MultiSet VPS: " + exception.Message);
                yield break;
            }

            sdkStartCoroutine = null;
        }

        private bool ConfigureMultiSetForActiveBuilding(out string reason)
        {
            Type type = mapLocalizationManager.GetType();
            if (!TrySetFieldOrProperty(type, "mapOrMapsetCode", ActiveMapCode))
            {
                reason = $"Không gán được mã map {activeBuildingId} cho MultiSet.";
                return false;
            }

            Transform activeMapSpace = ActiveMapSpace;
            bool mapSpaceAssigned = TrySetFieldOrProperty(
                type,
                "mapSpace",
                activeMapSpace != null ? activeMapSpace.gameObject : null);
            if (!mapSpaceAssigned)
                mapSpaceAssigned = TrySetFieldOrProperty(type, "mapSpace", activeMapSpace);
            if (!mapSpaceAssigned)
            {
                reason = $"Không gán được Map Space {activeBuildingId} cho MultiSet.";
                return false;
            }

            FieldInfo localizationType = type.GetField("localizationType", ReflectionFlags);
            if (localizationType == null || !localizationType.FieldType.IsEnum)
            {
                reason = "MultiSet thiếu cấu hình localizationType.";
                return false;
            }

            try
            {
                object mapValue = Enum.Parse(localizationType.FieldType, "Map", true);
                localizationType.SetValue(mapLocalizationManager, mapValue);
            }
            catch (Exception exception)
            {
                reason = $"Không chọn được chế độ Single Map {activeBuildingId}: "
                         + exception.Message;
                return false;
            }

            ApplySdkQuerySettings();

            // The package prefab remains authoritative for autoLocalize,
            // backgroundLocalization, relocalization, frame capture, blur checking
            // and first-localization retry.
            reason = string.Empty;
            return true;
        }

        /// <summary>
        /// Raises the SDK's own confidence floor so a weak match in a repetitive corridor counts as a
        /// failed attempt and MultiSet keeps scanning, instead of reporting success. Other SDK builds
        /// without these fields keep their defaults; the gate below still rejects weak poses.
        /// </summary>
        private void ApplySdkQuerySettings()
        {
            if (mapLocalizationManager == null)
            {
                SdkConfidenceGateApplied = false;
                return;
            }

            SdkConfidenceGateApplied = B9MultiSetSdk.ApplyConfidenceFloor(
                mapLocalizationManager,
                sdkConfidenceThreshold);
            ExperimentDecision?.Invoke("vps_query_config", VpsQueryConfigLabel);
        }

        private bool ValidateRuntimeReferences(out string reason)
        {
            if (building == null)
            {
                reason = "Thiếu cấu hình tòa B9.";
                return false;
            }
            if (!IsB10Active && building.PrimaryMapCode != B9BuildingDefinition.CurrentMapCode)
            {
                reason = $"Mã VPS B9 không đúng {B9BuildingDefinition.CurrentMapCode}.";
                return false;
            }
            if (sdkManagerRoot == null || mapLocalizationManager == null)
            {
                reason = "Thiếu runtime MultiSet SDK.";
                return false;
            }
            if (IsB10Active)
            {
                if (b10Building == null)
                {
                    reason = "Thiếu cấu hình runtime tòa B10.";
                    return false;
                }
                if (!b10Building.ValidateRuntimeConfiguration(out reason))
                    return false;
            }
            if (foundation == null || foundation.ArCamera == null
                || ActiveMapSpace == null || ActiveModelRoot == null
                || ActiveNavMesh == null || ActiveNavMesh.navMeshData == null)
            {
                reason = $"Thiếu Map Space/model/NavMesh indoor {activeBuildingId}.";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        private void TrySubscribeSdkEvents()
        {
            if (eventsSubscribed || mapLocalizationManager == null)
                return;

            localizationInitEvent = GetSdkEvent("LocalizationInit");
            localizationRequestedEvent = GetSdkEvent("LocalizationRequested");
            localizationSuccessEvent = GetSdkEvent("LocalizationSuccess");
            localizationFailureEvent = GetSdkEvent("LocalizationFailure");
            if (localizationSuccessEvent == null || localizationFailureEvent == null)
                return;

            localizationInitEvent?.AddListener(HandleLocalizationInit);
            localizationRequestedEvent?.AddListener(HandleLocalizationRequested);
            localizationSuccessEvent.AddListener(HandleLocalizationSuccess);
            localizationFailureEvent.AddListener(HandleLocalizationFailure);
            eventsSubscribed = true;
        }

        private void UnsubscribeSdkEvents()
        {
            if (!eventsSubscribed)
                return;
            localizationInitEvent?.RemoveListener(HandleLocalizationInit);
            localizationRequestedEvent?.RemoveListener(HandleLocalizationRequested);
            localizationSuccessEvent?.RemoveListener(HandleLocalizationSuccess);
            localizationFailureEvent?.RemoveListener(HandleLocalizationFailure);
            eventsSubscribed = false;
        }

        private UnityEvent GetSdkEvent(string fieldName)
        {
            FieldInfo field = mapLocalizationManager.GetType().GetField(fieldName, ReflectionFlags);
            return field?.GetValue(mapLocalizationManager) as UnityEvent;
        }

        private void HandleLocalizationInit()
        {
            localizationInitObserved = true;
            if (State == TransitionState.StartingVps)
                SetState(TransitionState.Scanning);
        }

        private void HandleLocalizationRequested()
        {
            // MultiSet can issue multiple requests through first-success retry,
            // background localization and relocalization.
            if (scanStartedAt <= 0f)
                scanStartedAt = Time.unscaledTime;
            SetState(TransitionState.Scanning);
        }

        private void HandleLocalizationSuccess()
        {
            if (State != TransitionState.StartingVps && State != TransitionState.Scanning)
                return;
            if (indoorHandoverPending)
                return;
            StopSdkStartCoroutine();
            indoorHandoverPending = true;
            VpsValid = true;
            localizationSucceededAt = Time.unscaledTime;
            StartCoroutine(CompleteIndoorHandoverAfterSdkPose());
        }

        private IEnumerator CompleteIndoorHandoverAfterSdkPose()
        {
            yield return null;
            Transform mapSpace = ActiveMapSpace;
            Camera camera = foundation != null ? foundation.ArCamera : null;
            Vector3 previousPosition = mapSpace != null && camera != null
                ? mapSpace.InverseTransformPoint(camera.transform.position)
                : Vector3.zero;
            Quaternion previousRotation = mapSpace != null && camera != null
                ? Quaternion.Inverse(mapSpace.rotation) * camera.transform.rotation
                : Quaternion.identity;
            if (localizationPoseSettleSeconds > 0f)
                yield return new WaitForSecondsRealtime(localizationPoseSettleSeconds);

            while (State == TransitionState.StartingVps || State == TransitionState.Scanning)
            {
                Vector3 currentPosition = mapSpace != null && camera != null
                    ? mapSpace.InverseTransformPoint(camera.transform.position)
                    : previousPosition;
                Quaternion currentRotation = mapSpace != null && camera != null
                    ? Quaternion.Inverse(mapSpace.rotation) * camera.transform.rotation
                    : previousRotation;
                bool gatesPassed = EvaluateExperimentGates(
                    previousPosition,
                    previousRotation,
                    currentPosition,
                    currentRotation,
                    out string gateFailure);
                previousPosition = currentPosition;
                previousRotation = currentRotation;

                if (!gatesPassed)
                {
                    bool waitingForDwellQuality = useTemporalDwell
                                                  && useQualityThreshold
                                                  && !lastRejectionIsFinal
                                                  && LastMapGatePassed();
                    if (waitingForDwellQuality)
                    {
                        yield return new WaitForSecondsRealtime(0.1f);
                        continue;
                    }
                    RejectLocalization(gateFailure);
                    yield break;
                }

                if (!useTemporalDwell || VpsDwellGatePassed)
                    break;
                yield return new WaitForSecondsRealtime(0.1f);
            }

            if (State != TransitionState.StartingVps && State != TransitionState.Scanning)
            {
                indoorHandoverPending = false;
                yield break;
            }

            ActivateIndoorNavigation();
        }

        public bool CompleteApproximatePdrLocalization(
            Vector3 estimatedMapWorldPosition,
            Quaternion estimatedMapWorldRotation,
            string detail = "MultiSet did not localize within the time limit")
        {
            bool scanSessionActive = State == TransitionState.StartingVps
                                      || State == TransitionState.Scanning
                                      || State == TransitionState.Failed
                                      && scanStartedAt > 0f;
            if (!scanSessionActive)
                return false;
            if (!ValidateRuntimeReferences(out _))
                return false;

            StopSdkStartCoroutine();
            SetMultiSetLocalizerEnabled(false);
            indoorHandoverPending = false;
            VpsValid = false;
            IsApproximatePdrLocalization = true;
            LastGateReason = detail ?? "PDR approximate pose";
            ExperimentDecision?.Invoke("pdr_approximate_localization", LastGateReason);

            if (!ReanchorMapSpaceToApproximatePose(
                    estimatedMapWorldPosition,
                    estimatedMapWorldRotation))
            {
                IsApproximatePdrLocalization = false;
                return false;
            }

            return ActivateIndoorNavigation();
        }

        private bool ActivateIndoorNavigation()
        {
            Transform activeModel = ActiveModelRoot;
            NavMeshSurface activeSurface = ActiveNavMesh;
            if (foundation == null || activeModel == null || activeSurface == null)
                return false;

            if (foundation.ModelRoot != null)
                foundation.ModelRoot.gameObject.SetActive(!IsB10Active);
            if (b10Building != null && b10Building.IndoorModel != null)
                b10Building.IndoorModel.gameObject.SetActive(IsB10Active);
            activeModel.gameObject.SetActive(true);
            mapVisibility?.Configure(
                activeModel,
                foundation.ArCamera,
                foundation.MinimapCamera);
            mapVisibility?.ApplyVisibilityPolicy();
            RemoveInactiveIndoorNavMeshData();
            ReanchorIndoorNavMesh();

            if (outdoorContext != null)
            {
                outdoorContext.RibbonRenderer?.ClearPath();
                if (outdoorContext.RouteController != null)
                    outdoorContext.RouteController.enabled = false;
                if (outdoorContext.PoseController != null)
                    outdoorContext.PoseController.enabled = false;
                if (outdoorContext.LocationProvider != null)
                    outdoorContext.LocationProvider.enabled = false;
                if (outdoorContext.MinimapController != null)
                    outdoorContext.MinimapController.enabled = false;
                if (outdoorContext.SchoolGround != null)
                    outdoorContext.SchoolGround.gameObject.SetActive(false);
                if (outdoorContext.UserMarker != null)
                    outdoorContext.UserMarker.gameObject.SetActive(false);
                if (outdoorContext.EntranceMarker != null)
                    outdoorContext.EntranceMarker.gameObject.SetActive(false);
            }

            if (IsB10Active)
                indoorContext?.RouteController?.UseB10Building(b10Building);
            else
                indoorContext?.RouteController?.UseB9Building();
            indoorContext?.PoseTracker?.Configure(
                foundation.ArCamera,
                activeSurface,
                this);
            indoorContext?.MinimapController?.SetModelRoot(activeModel);
            ConfigureIndoorMinimap();
            string selectedRoom = outdoorContext != null
                                  && outdoorContext.RouteController != null
                ? outdoorContext.RouteController.SelectedRoomId
                : IsB10Active ? "B10-101" : "B9-104";
            indoorContext?.BeginNavigation(selectedRoom);
            SetState(TransitionState.IndoorLocalized);
            return true;
        }

        private bool ReanchorMapSpaceToApproximatePose(
            Vector3 estimatedMapWorldPosition,
            Quaternion estimatedMapWorldRotation)
        {
            Transform mapSpace = ActiveMapSpace;
            Camera camera = foundation != null ? foundation.ArCamera : null;
            if (mapSpace == null || camera == null)
                return false;

            // Heading only: the camera's pitch and roll must not tilt the map. Its roll can also be 90 degrees off
            // on iPhones whose ARKit pose comes turned (B9ArCameraRollFix), which stood the map and the route up.
            // The view direction does not change with roll, so the heading is right either way.
            Vector3 forward = camera.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f)
                return false;
            Quaternion cameraHeading = Quaternion.LookRotation(forward.normalized, Vector3.up);

            Vector3 mapLocalPosition = mapSpace.InverseTransformPoint(
                estimatedMapWorldPosition);
            Quaternion mapLocalRotation = Quaternion.Inverse(mapSpace.rotation)
                                          * estimatedMapWorldRotation;
            Vector3 mapForward = cameraHeading * Quaternion.Inverse(mapLocalRotation) * Vector3.forward;
            mapForward.y = 0f;
            if (mapForward.sqrMagnitude < 0.01f)
                return false;
            mapSpace.rotation = Quaternion.LookRotation(mapForward.normalized, Vector3.up);
            Vector3 mappedPosition = mapSpace.TransformPoint(mapLocalPosition);
            mapSpace.position += camera.transform.position - mappedPosition;
            return true;
        }

        private void HandleLocalizationFailure()
        {
            if (State != TransitionState.StartingVps && State != TransitionState.Scanning)
                return;

            VpsValid = false;
            ExperimentDecision?.Invoke(
                "quality_threshold_failed",
                "VPS provider invalid: MultiSet LocalizationFailure");
            // The official firstLocalizationUntilSuccess flow owns retry. A failed
            // frame batch is not treated as a failed navigation session here.
            if (scanStartedAt <= 0f)
                scanStartedAt = Time.unscaledTime;
            indoorHandoverPending = false;
            SetState(TransitionState.Scanning);
        }

        private bool EvaluateExperimentGates(
            Vector3 startPosition,
            Quaternion startRotation,
            Vector3 endPosition,
            Quaternion endRotation,
            out string failure)
        {
            LastPositionDeltaMeters = Vector3.Distance(startPosition, endPosition);
            LastHeadingDeltaDegrees = Quaternion.Angle(startRotation, endRotation);
            float positionScore = DescendingScore(LastPositionDeltaMeters, 0.35f, 3f);
            float headingScore = DescendingScore(LastHeadingDeltaDegrees, 5f, 45f);
            float motionScore = Mathf.Min(positionScore, headingScore);
            bool confidenceAvailable = B9MultiSetSdk.TryReadConfidence(
                mapLocalizationManager,
                out float sdkConfidence);
            LastVpsConfidenceAvailable = confidenceAvailable;
            // The SDK's success event carries no arguments; the confidence is read from its last
            // result (bestResult on SingleFrameLocalizationManager 1.9.2). When no build exposes it,
            // successful provider validation is the fallback signal and availability stays false in
            // the CSV for auditability.
            LastVpsConfidence = confidenceAvailable ? sdkConfidence : 1f;
            lastRejectionIsFinal = false;
            if (!B9MultiSetSdk.PassesConfidenceFloor(confidenceAvailable, sdkConfidence, sdkConfidenceThreshold))
            {
                // MultiSet: discard poses below the floor rather than accept them. Waiting does not
                // raise the confidence of this pose, so the attempt is rejected and scanning goes on.
                failure = $"Confidence VPS {sdkConfidence:0.00} dưới {sdkConfidenceThreshold:0.00}";
                LastGateReason = failure;
                lastRejectionIsFinal = true;
                ExperimentDecision?.Invoke("confidence_below_minimum", failure);
                return false;
            }

            float confidenceScore = confidenceAvailable
                ? Mathf.InverseLerp(
                    experimentProfile.MinimumVpsConfidence,
                    1f,
                    sdkConfidence)
                : 1f;

            LastMapIdAvailable = TryReadLocalizationString(
                out string mapId,
                "localizedMapId",
                "mapId",
                "MapId",
                "mapID",
                "currentMapId");
            LastLocalizedMapId = LastMapIdAvailable ? mapId : string.Empty;
            LastMapMatchesBuilding = LastMapIdAvailable
                                     && (IsB10Active
                                         ? string.Equals(
                                             mapId,
                                             ActiveMapCode,
                                             StringComparison.OrdinalIgnoreCase)
                                         : building != null
                                           && building.IsAcceptedMapId(mapId));
            if (useMapIdCheck)
            {
                // MultiSet 1.9.2 can report a valid pose while keeping
                // localizedMapId unavailable on some device builds. Missing
                // optional metadata must not reject a successful SDK pose;
                // an explicitly reported wrong ID still vetoes the handover.
                if (LastMapIdAvailable && !LastMapMatchesBuilding)
                {
                    failure = $"Map-ID không khớp {activeBuildingId}: {mapId}";
                    LastGateReason = failure;
                    return false;
                }
            }

            B9HandoverGateParameters gate = CurrentGateParameters;
            float dwellScore = experimentProfile.VpsDwellScoreSeconds <= 0f
                ? 1f
                : Mathf.Clamp01(VpsStableSeconds / experimentProfile.VpsDwellScoreSeconds);
            LastLocalizationQuality = Mathf.Clamp01((
                confidenceScore * experimentProfile.VpsWeightConfidence
                + 1f * experimentProfile.VpsWeightFreshness
                + motionScore * experimentProfile.VpsWeightMotion
                + (LastMapMatchesBuilding ? 1f : 0f) * experimentProfile.VpsWeightMapMatch
                + dwellScore * experimentProfile.VpsWeightDwell)
                / experimentProfile.VpsWeightSum);
            VpsThresholdPassed = VpsValid
                                 && LastLocalizationQuality
                                 >= gate.VpsThreshold;
            if (VpsThresholdPassed)
            {
                if (vpsStableSince < 0f)
                {
                    vpsStableSince = Time.unscaledTime;
                    if (useTemporalDwell)
                        ExperimentDecision?.Invoke("dwell_started", "VPS dwell started");
                }
            }
            else if (vpsStableSince >= 0f)
            {
                if (useTemporalDwell)
                {
                    ExperimentDecision?.Invoke(
                        "dwell_reset",
                        $"VPS dwell reset because qVPS={LastLocalizationQuality:0.00} "
                        + $"dropped below tauVPS={gate.VpsThreshold:0.00}");
                }
                vpsStableSince = -1f;
            }
            VpsDwellGatePassed = !useTemporalDwell
                                 || VpsStableSeconds >= gate.VpsDwellSeconds;
            PublishVpsGateChanges(gate);

            if (useQualityThreshold && !VpsThresholdPassed)
            {
                failure = $"Chất lượng VPS {LastLocalizationQuality:0.00} dưới ngưỡng "
                          + gate.VpsThreshold.ToString("0.00");
                LastGateReason = failure;
                return false;
            }

            if (useTemporalDwell && !VpsDwellGatePassed)
            {
                failure = $"VPS dwell {VpsStableSeconds:0.00}s/"
                          + $"{gate.VpsDwellSeconds:0.00}s";
                LastGateReason = failure;
                return false;
            }

            failure = string.Empty;
            LastGateReason = "accepted";
            return true;
        }

        private bool LastMapGatePassed()
        {
            return !useMapIdCheck || !LastMapIdAvailable || LastMapMatchesBuilding;
        }

        private void PublishVpsGateChanges(B9HandoverGateParameters gate)
        {
            if (VpsThresholdPassed != previousVpsThresholdPassed)
            {
                ExperimentDecision?.Invoke(
                    VpsThresholdPassed ? "quality_threshold_passed" : "quality_threshold_failed",
                    $"qVPS={LastLocalizationQuality:0.00} "
                    + (VpsThresholdPassed ? ">=" : "<")
                    + $" tauVPS={gate.VpsThreshold:0.00}");
                previousVpsThresholdPassed = VpsThresholdPassed;
            }
            if (VpsDwellGatePassed && !previousVpsDwellPassed && useTemporalDwell)
            {
                ExperimentDecision?.Invoke(
                    "dwell_passed",
                    $"VPS dwell passed: {VpsStableSeconds:0.00}s >= "
                    + $"{gate.VpsDwellSeconds:0.00}s");
            }
            previousVpsDwellPassed = VpsDwellGatePassed;
        }

        private void ResetResearchGateState()
        {
            VpsValid = false;
            localizationSucceededAt = -1f;
            vpsStableSince = -1f;
            VpsThresholdPassed = false;
            VpsDwellGatePassed = !useTemporalDwell;
            previousVpsThresholdPassed = false;
            previousVpsDwellPassed = VpsDwellGatePassed;
            LastPositionDeltaMeters = 0f;
            LastHeadingDeltaDegrees = 0f;
            LastVpsConfidence = 0f;
            LastVpsConfidenceAvailable = false;
            LastLocalizedMapId = string.Empty;
            LastMapIdAvailable = false;
            LastMapMatchesBuilding = false;
        }

        private static float DescendingScore(float value, float good, float bad)
        {
            if (!float.IsFinite(value))
                return 0f;
            return 1f - Mathf.InverseLerp(good, bad, value);
        }

        private void RejectLocalization(string reason)
        {
            indoorHandoverPending = false;
            FailureReason = reason;
            // Keep listening to MultiSet's background/relocalization callbacks. Do
            // not launch a second custom LocalizeFrame loop beside the SDK.
            SetState(TransitionState.Scanning);
        }

        private bool TryReadLocalizationString(out string value, params string[] memberNames)
        {
            return B9MultiSetSdk.TryReadString(mapLocalizationManager, out value, memberNames);
        }


        private void ReanchorIndoorNavMesh()
        {
            NavMeshSurface surface = ActiveNavMesh;
            if (surface == null || surface.navMeshData == null || !surface.isActiveAndEnabled)
                return;

            surface.RemoveData();
            surface.AddData();
        }

        private void RemoveInactiveIndoorNavMeshData()
        {
            NavMeshSurface b9Surface = foundation != null
                ? foundation.NavMeshSurface
                : null;
            NavMeshSurface b10Surface = b10Building != null
                ? b10Building.IndoorNavMesh
                : null;
            NavMeshSurface inactiveSurface = IsB10Active ? b9Surface : b10Surface;
            if (inactiveSurface != null && inactiveSurface != ActiveNavMesh)
                inactiveSurface.RemoveData();
        }

        private void ConfigureIndoorMinimap()
        {
            Transform activeModel = ActiveModelRoot;
            if (foundation == null || foundation.MinimapCamera == null || activeModel == null)
                return;

            Renderer[] renderers = activeModel.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return;

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            float extent = Mathf.Max(bounds.extents.x, bounds.extents.z);
            float height = Mathf.Max(15f, extent * 2f);
            Camera camera = foundation.MinimapCamera;
            camera.transform.position = bounds.center + Vector3.up * height;
            camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(8f, extent * 1.15f);
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = height + Mathf.Max(30f, extent * 3f);

            int mask = 1 << 0;
            int mapLayer = LayerMask.NameToLayer("MapPlane");
            int minimapLayer = LayerMask.NameToLayer("MinimapOnly");
            if (mapLayer >= 0) mask |= 1 << mapLayer;
            if (minimapLayer >= 0) mask |= 1 << minimapLayer;
            camera.cullingMask = mask;
            camera.enabled = true;
        }

        private void Fail(string reason)
        {
            StopSdkStartCoroutine();
            SetMultiSetLocalizerEnabled(false);
            indoorHandoverPending = false;
            FailureReason = reason;
            SetState(TransitionState.Failed);
        }

        private void SetState(TransitionState value)
        {
            if (State == value)
                return;
            State = value;
            StateChanged?.Invoke(value);
        }

        private bool RequiresMultiSetSignIn()
        {
#if UNITY_EDITOR
            // In the editor the scan is simulated unless real SDK calls are allowed.
            if (!allowSdkInvocationInEditor)
                return false;
#endif
            return !B9MultiSetSdk.HasStoredAccessToken();
        }

        private void SetMultiSetLocalizerEnabled(bool value)
        {
            if (mapLocalizationManager == null)
                return;

            GameObject localizerObject = mapLocalizationManager.gameObject;
            if (value)
            {
                if (!localizerObject.activeSelf)
                    localizerObject.SetActive(true);
                mapLocalizationManager.enabled = true;
                return;
            }

            mapLocalizationManager.StopAllCoroutines();
            mapLocalizationManager.enabled = false;
            if (localizerObject.activeSelf)
                localizerObject.SetActive(false);
        }

        private void StopSdkStartCoroutine()
        {
            if (sdkStartCoroutine == null)
                return;
            StopCoroutine(sdkStartCoroutine);
            sdkStartCoroutine = null;
        }

        private bool TrySetFieldOrProperty(Type type, string memberName, object value)
        {
            return B9MultiSetSdk.TrySet(mapLocalizationManager, memberName, value);
        }

        private bool IsB10Active => string.Equals(
            activeBuildingId,
            "B10",
            StringComparison.OrdinalIgnoreCase);

        private Transform ActiveMapSpace => IsB10Active
            ? b10Building != null ? b10Building.IndoorMapSpace : null
            : foundation != null ? foundation.MapSpace : null;

        private Transform ActiveModelRoot => IsB10Active
            ? b10Building != null ? b10Building.IndoorModel : null
            : foundation != null ? foundation.ModelRoot : null;

        private NavMeshSurface ActiveNavMesh => IsB10Active
            ? b10Building != null ? b10Building.IndoorNavMesh : null
            : foundation != null ? foundation.NavMeshSurface : null;

#if UNITY_EDITOR
        [ContextMenu("Debug/Simulate Arrival And Start VPS")]
        private void DebugStartVps()
        {
            if (State == TransitionState.WaitingForEntrance)
                BeginAutomaticLocalization();
        }

        [ContextMenu("Debug/Simulate VPS Success")]
        private void DebugLocalizationSuccess()
        {
            if (State == TransitionState.WaitingForEntrance)
                SetState(TransitionState.Scanning);
            HandleLocalizationSuccess();
        }

        [ContextMenu("Debug/Simulate VPS Failure")]
        private void DebugLocalizationFailure()
        {
            if (State == TransitionState.WaitingForEntrance)
                SetState(TransitionState.Scanning);
            HandleLocalizationFailure();
        }
#endif
    }
}
