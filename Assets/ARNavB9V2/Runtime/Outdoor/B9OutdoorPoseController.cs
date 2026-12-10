using Unity.XR.CoreUtils;
using UnityEngine;

namespace ARNavB9V2.Outdoor
{
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class B9OutdoorPoseController : MonoBehaviour
    {
        [SerializeField] private B9OutdoorLocationProvider locationProvider;
        [SerializeField] private XROrigin xrOrigin;
        [SerializeField] private Camera arCamera;
        [Tooltip("Slow enough that a GPS correction reads as drift, not as the route sliding under the user.")]
        [SerializeField] private float positionCorrectionSmoothTimeSeconds = 2f;
        [SerializeField] private float maximumCorrectionSpeedMetersPerSecond = 1.5f;
        [Tooltip("A fix closer than this to where AR tracking puts the user is ignored (meters). AR tracking is far more precise than GPS over a short walk.")]
        [SerializeField] private float minimumCorrectionMeters = 3f;
        [Tooltip("Share of the fix's reported accuracy that is also ignored, so a 10 m fix needs a 6 m disagreement before it moves the world.")]
        [Range(0f, 1.5f)] [SerializeField] private float accuracyDeadbandShare = 0.6f;
        [Tooltip("Snaps each GPS fix onto the nearest walkway (within its error) before placing the AR origin. Found in the scene when empty.")]
        [SerializeField] private B9OutdoorRouteController walkwayMatcher;

        private readonly B9CompassHeadingLock headingLock = new B9CompassHeadingLock();
        private int appliedSampleVersion = -1;
        private float lastHeadingStepAt = -1f;
        private bool hasOriginTarget;
        private Vector3 originTargetPosition;
        private Vector3 originCorrectionVelocity;

        public void Configure(
            B9OutdoorLocationProvider provider,
            XROrigin origin,
            Camera camera)
        {
            locationProvider = provider;
            xrOrigin = origin;
            arCamera = camera;
        }

        public void ConfigurePositionSmoothing(float smoothTimeSeconds, float maximumSpeedMetersPerSecond)
        {
            positionCorrectionSmoothTimeSeconds = Mathf.Max(0.05f, smoothTimeSeconds);
            maximumCorrectionSpeedMetersPerSecond = Mathf.Max(0.5f, maximumSpeedMetersPerSecond);
        }

        /// <summary>True once the world's North has been locked to the compass.</summary>
        public bool HeadingLocked => headingLock.IsLocked;

        /// <summary>
        /// Whether a GPS fix should move the AR world: only when it disagrees with where tracking puts the user by
        /// more than <paramref name="minimumMeters"/> and by more than <paramref name="accuracyShare"/> of its own error.
        /// </summary>
        public static bool ShouldCorrectPosition(
            float gapMeters,
            float accuracyMeters,
            float minimumMeters,
            float accuracyShare)
        {
            float accuracy = float.IsNaN(accuracyMeters) || accuracyMeters < 0f ? 0f : accuracyMeters;
            return gapMeters > Mathf.Max(minimumMeters, accuracy * accuracyShare);
        }

        /// <summary>Last fix as used to place the camera, after walkway matching (campus space).</summary>
        public Vector3 MatchedCampusPosition { get; private set; }

        /// <summary>How far the last fix was moved onto the walkway (0 when it was already on one or matching is off).</summary>
        public float LastWalkwayMatchMeters { get; private set; }

        public Camera ArCamera => arCamera;

        /// <summary>Last disagreement between the GPS fix and where AR tracking puts the user (meters).</summary>
        public float LastPositionGapMeters { get; private set; }

        /// <summary>Compass heading minus AR camera yaw before the last alignment step (degrees, -180..180).</summary>
        public float LastHeadingErrorDegrees { get; private set; }

        /// <summary>Time of the last frame the pose was aligned (heading and/or position); -1 before the first.</summary>
        public float LastAlignedAt { get; private set; } = -1f;

        // AR tracking may restart its world after the app was in the background (a notification, screen recording),
        // so the heading is aligned afresh, in one step, once the compass is steady again.
        private void OnApplicationPause(bool paused)
        {
            if (paused)
                return;
            headingLock.Reset();
            lastHeadingStepAt = -1f;
        }

        private void Awake()
        {
            if (walkwayMatcher == null)
                walkwayMatcher = FindFirstObjectByType<B9OutdoorRouteController>(FindObjectsInactive.Include);
        }

        private void LateUpdate()
        {
            if (locationProvider == null || xrOrigin == null || arCamera == null
                || !locationProvider.HasReliableFix)
                return;

            LastAlignedAt = Time.unscaledTime;
            // The heading comes from the compass's own clock (iOS only reports it when it changes, so a still phone keeps
            // its last value, which is still current). It is checked every frame, so the first alignment also happens
            // while the phone is held still.
            if (locationProvider.HasHeading)
                AlignHeading(locationProvider.HeadingDegrees);

            if (appliedSampleVersion != locationProvider.SampleVersion)
            {
                appliedSampleVersion = locationProvider.SampleVersion;
                Vector3 fix = locationProvider.TargetCampusPosition;
                Vector3 matched = walkwayMatcher != null
                    ? walkwayMatcher.MatchToWalkway(fix, locationProvider.HorizontalAccuracyMeters)
                    : fix;
                LastWalkwayMatchMeters = Vector2.Distance(new Vector2(fix.x, fix.z), new Vector2(matched.x, matched.z));
                MatchedCampusPosition = matched;
                Vector3 delta = matched - arCamera.transform.position;
                delta.y = 0f;
                // Where the camera will be once the correction already under way has finished.
                Vector3 pending = hasOriginTarget ? originTargetPosition - xrOrigin.transform.position : Vector3.zero;
                pending.y = 0f;
                LastPositionGapMeters = (delta - pending).magnitude;
                if (!hasOriginTarget
                    || ShouldCorrectPosition(
                        LastPositionGapMeters,
                        locationProvider.HorizontalAccuracyMeters,
                        minimumCorrectionMeters,
                        accuracyDeadbandShare))
                {
                    originTargetPosition = xrOrigin.transform.position + delta;
                    originTargetPosition.y = xrOrigin.transform.position.y;
                }
                if (!hasOriginTarget)
                {
                    xrOrigin.transform.position = originTargetPosition;
                    originCorrectionVelocity = Vector3.zero;
                    hasOriginTarget = true;
                }
            }

            if (hasOriginTarget)
            {
                Vector3 position = Vector3.SmoothDamp(
                    xrOrigin.transform.position,
                    originTargetPosition,
                    ref originCorrectionVelocity,
                    positionCorrectionSmoothTimeSeconds,
                    maximumCorrectionSpeedMetersPerSecond,
                    Time.unscaledDeltaTime);
                position.y = xrOrigin.transform.position.y;
                xrOrigin.transform.position = position;
            }
        }

        private void AlignHeading(float targetHeading)
        {
            float currentCameraYaw = arCamera.transform.eulerAngles.y;
            LastHeadingErrorDegrees = Mathf.DeltaAngle(currentCameraYaw, targetHeading);
            float now = Time.unscaledTime;
            float sinceLastReading = lastHeadingStepAt < 0f ? 0f : Mathf.Min(1f, now - lastHeadingStepAt);
            lastHeadingStepAt = now;
            float appliedCorrection = headingLock.Step(
                targetHeading,
                currentCameraYaw,
                now,
                sinceLastReading);
            if (Mathf.Approximately(appliedCorrection, 0f))
                return;

            Vector3 pivot = arCamera.transform.position;
            xrOrigin.transform.RotateAround(
                pivot,
                Vector3.up,
                appliedCorrection);

            // Keep the pending GPS correction in the same rotated coordinate space.
            // Otherwise heading smoothing can pull the origin back toward its old yaw.
            if (hasOriginTarget)
            {
                Vector3 targetOffset = originTargetPosition - pivot;
                targetOffset = Quaternion.AngleAxis(appliedCorrection, Vector3.up) * targetOffset;
                originTargetPosition = pivot + targetOffset;
                originTargetPosition.y = xrOrigin.transform.position.y;
            }
        }
    }
}
