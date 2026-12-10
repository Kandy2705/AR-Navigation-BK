using UnityEngine;

namespace ARNavB9V2.Outdoor
{
    /// <summary>
    /// Decides how far to turn the AR world so that its +Z keeps pointing to true North.
    /// First the world is aligned once, when the compass has held steady. After that it follows the compass gently:
    /// small differences (compass jitter, the compass lagging a quick turn) are ignored, a lasting difference is taken
    /// up over a few seconds, and a large lasting difference is taken at once. The last case is AR tracking jumping
    /// after an interruption (screen recording, a notification, the app in the background, poor light): the camera's
    /// yaw then leaps while the phone itself did not turn, and the route would point sideways until corrected.
    /// Feed it fresh compass readings only; a stale heading turns the world whenever the user turns the phone.
    /// </summary>
    public sealed class B9CompassHeadingLock
    {
        /// <summary>The compass counts as steady while it stays within this spread (degrees).</summary>
        public float StableSpreadDegrees = 10f;

        /// <summary>How long it has to stay steady before the first alignment (seconds).</summary>
        public float StableSeconds = 1f;

        /// <summary>Align anyway after this long, with the latest reading (seconds).</summary>
        public float FallbackSeconds = 5f;

        /// <summary>Time constant of the smoothed compass/camera difference (seconds).</summary>
        public float ErrorSmoothingSeconds = 0.5f;

        /// <summary>Smoothed differences below this are left alone (degrees).</summary>
        public float DeadbandDegrees = 6f;

        /// <summary>Once following, the world keeps turning until the difference is below this (degrees).</summary>
        public float SettledDegrees = 1f;

        /// <summary>Time constant with which a difference above the deadband is taken up (seconds).</summary>
        public float FollowSeconds = 3f;

        /// <summary>A smoothed difference this large (degrees)...</summary>
        public float SnapErrorDegrees = 45f;

        /// <summary>...lasting this long (seconds) is AR tracking having jumped: it is corrected at once.</summary>
        public float SnapHoldSeconds = 1.5f;

        private bool locked;
        private float startedAt = -1f;
        private float stableSince = -1f;
        private float stableAnchor;
        private float snapSince = -1f;
        private float smoothedError;
        private bool following;

        public bool IsLocked => locked;

        /// <summary>Smoothed compass minus camera yaw after the first alignment (degrees, -180..180).</summary>
        public float SmoothedErrorDegrees => smoothedError;

        /// <summary>Start over: the next steady compass aligns the world in one step again.</summary>
        public void Reset()
        {
            locked = false;
            startedAt = -1f;
            stableSince = -1f;
            snapSince = -1f;
            smoothedError = 0f;
            following = false;
        }

        /// <summary>
        /// Degrees to turn the world about the camera for this compass reading (positive = clockwise seen from above),
        /// so that the camera's yaw moves toward the compass heading. <paramref name="deltaTime"/> is the time since
        /// the previous reading.
        /// </summary>
        public float Step(float compassHeadingDegrees, float cameraYawDegrees, float now, float deltaTime)
        {
            float error = Mathf.DeltaAngle(cameraYawDegrees, compassHeadingDegrees);
            if (!locked)
                return StepBeforeLock(compassHeadingDegrees, error, now);

            float dt = Mathf.Max(0f, deltaTime);
            float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, ErrorSmoothingSeconds));
            smoothedError += Mathf.DeltaAngle(smoothedError, error) * blend;

            if (Mathf.Abs(smoothedError) >= SnapErrorDegrees)
            {
                if (snapSince < 0f)
                    snapSince = now;
                if (now - snapSince >= SnapHoldSeconds)
                {
                    float snap = smoothedError;
                    smoothedError = 0f;
                    snapSince = -1f;
                    following = false;
                    return snap;
                }
            }
            else
            {
                snapSince = -1f;
            }

            // Hysteresis: start following above the deadband, then keep going until the difference is gone, so no
            // lasting offset of a few degrees is left (6 degrees is 5 m sideways at 50 m).
            float size = Mathf.Abs(smoothedError);
            if (!following && size > DeadbandDegrees)
                following = true;
            else if (following && size < SettledDegrees)
                following = false;
            if (!following)
                return 0f;

            float follow = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, FollowSeconds));
            float step = smoothedError * follow;
            smoothedError -= step;
            return step;
        }

        private float StepBeforeLock(float compassHeadingDegrees, float error, float now)
        {
            if (startedAt < 0f)
                startedAt = now;

            bool timedOut = now - startedAt >= FallbackSeconds;
            if (stableSince < 0f
                || Mathf.Abs(Mathf.DeltaAngle(stableAnchor, compassHeadingDegrees)) > StableSpreadDegrees)
            {
                stableAnchor = compassHeadingDegrees;
                stableSince = now;
                if (!timedOut)
                    return 0f;
            }

            if (!timedOut && now - stableSince < StableSeconds)
                return 0f;

            locked = true;
            smoothedError = 0f;
            snapSince = -1f;
            following = false;
            return error;
        }
    }
}
