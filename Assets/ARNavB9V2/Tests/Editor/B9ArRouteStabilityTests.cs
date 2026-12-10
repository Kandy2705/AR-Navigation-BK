using ARNavB9V2.Outdoor;
using NUnit.Framework;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// The AR route used to swim and float: the world was turned toward the compass every frame, pulled toward every
    /// GPS fix (10 m error) and laid at a ground height taken once, at the first route. These pin down the steadier
    /// rules: North is locked once, GPS only corrects a real disagreement, and the ground follows the camera.
    /// </summary>
    public sealed class B9ArRouteStabilityTests
    {
        private const float Frame = 1f / 30f;

        [Test]
        public void HeadingLock_BeforeTheCompassHoldsSteady_DoesNotTurnTheWorld()
        {
            var headingLock = new B9CompassHeadingLock();

            float turned = 0f;
            for (float t = 0f; t < 0.9f; t += Frame)
                turned += headingLock.Step(100f, 0f, t, Frame);

            Assert.IsFalse(headingLock.IsLocked);
            Assert.AreEqual(0f, turned);
        }

        [Test]
        public void HeadingLock_WhenTheCompassHoldsSteady_TurnsOnceByTheWholeError()
        {
            var headingLock = new B9CompassHeadingLock();
            float cameraYaw = 10f;
            int turns = 0;

            for (float t = 0f; t < 3f; t += Frame)
            {
                float compass = 100f + Mathf.Sin(t * 7f) * 4f; // within the 10 degree spread
                float step = headingLock.Step(compass, cameraYaw, t, Frame);
                if (!Mathf.Approximately(step, 0f))
                {
                    turns++;
                    cameraYaw += step;
                }
            }

            Assert.IsTrue(headingLock.IsLocked);
            Assert.AreEqual(1, turns, "one alignment, not a turn every frame");
            Assert.AreEqual(100f, cameraYaw, 5f);
        }

        [Test]
        public void HeadingLock_AfterTheLock_IgnoresCompassJitter()
        {
            var headingLock = LockedAt(100f, out float t);
            float turned = 0f;
            float largest = 0f;

            for (float end = t + 60f; t < end; t += Frame)
            {
                turned += headingLock.Step(100f + Mathf.Sin(t * 3f) * 8f, 100f + turned, t, Frame);
                largest = Mathf.Max(largest, Mathf.Abs(turned));
            }

            Assert.Less(largest, 2f, "a compass swinging a few degrees must not move the route");
        }

        [Test]
        public void HeadingLock_WhenTrackingJumps_CorrectsItWithinTwoSeconds()
        {
            // After an interruption AR tracking can restart its world: the camera's yaw leaps by 90 degrees while the
            // phone (and the compass) did not turn.
            var headingLock = LockedAt(100f, out float t);
            float cameraYaw = 190f;
            float start = t;

            for (float end = t + 2.2f; t < end; t += Frame)
                cameraYaw += headingLock.Step(100f, cameraYaw, t, Frame);

            Assert.AreEqual(100f, Mathf.Repeat(cameraYaw, 360f), 6f, "the route points along the road again");
            Assert.Less(t - start, 2.5f);
        }

        [Test]
        public void HeadingLock_WhenASmallDifferenceLasts_TakesItUpGradually()
        {
            var headingLock = LockedAt(100f, out float t);
            float cameraYaw = 100f;
            float largestStep = 0f;

            for (float end = t + 20f; t < end; t += Frame)
            {
                float step = headingLock.Step(120f, cameraYaw, t, Frame);
                largestStep = Mathf.Max(largestStep, Mathf.Abs(step));
                cameraYaw += step;
            }

            Assert.Less(largestStep, 1f, "no visible jump");
            Assert.AreEqual(120f, cameraYaw, 1.5f, "no lasting offset is left");
        }

        [Test]
        public void HeadingLock_WhenThePhoneIsHeldStillWithTheSameReading_StillAlignsTheWorld()
        {
            // iOS only reports the compass when it changes: a still phone repeats one value. Logged on the iPhone:
            // compass 287.5 for 12 s while the camera yaw was 355, so the route pointed 67 degrees to the side.
            var headingLock = new B9CompassHeadingLock();
            float cameraYaw = 355f;

            for (float t = 0f; t < 2f; t += Frame)
                cameraYaw += headingLock.Step(287.5f, cameraYaw, t, Frame);

            Assert.IsTrue(headingLock.IsLocked);
            Assert.AreEqual(0f, Mathf.DeltaAngle(cameraYaw, 287.5f), 0.5f);
        }

        [Test]
        public void HeadingLock_AfterReset_AlignsAgainInOneStep()
        {
            var headingLock = LockedAt(100f, out float t);
            headingLock.Reset();
            float turns = 0f;
            float cameraYaw = 30f;

            for (float end = t + 3f; t < end; t += Frame)
            {
                float step = headingLock.Step(100f, cameraYaw, t, Frame);
                if (!Mathf.Approximately(step, 0f))
                    turns++;
                cameraYaw += step;
            }

            Assert.AreEqual(1f, turns);
            Assert.AreEqual(100f, cameraYaw, 0.5f);
        }

        [Test]
        public void HeadingLock_WhenTheCompassNeverSettles_LocksAfterTheFallback()
        {
            var headingLock = new B9CompassHeadingLock();
            float t = 0f;
            float turned = 0f;

            for (; t < headingLock.FallbackSeconds + 0.5f; t += Frame)
                turned += headingLock.Step(t * 40f % 360f, 0f, t, Frame);

            Assert.IsTrue(headingLock.IsLocked);
            Assert.AreNotEqual(0f, turned);
        }

        [TestCase(2f, 10f, false)]   // well inside a 10 m fix's error
        [TestCase(5.5f, 10f, false)]  // still under 60 % of it
        [TestCase(7f, 10f, true)]
        [TestCase(2.5f, 2f, false)]  // a very good fix still has to beat the 3 m floor
        [TestCase(3.5f, 2f, true)]
        public void ShouldCorrectPosition_ComparesTheGapWithTheFixError(float gap, float accuracy, bool expected)
        {
            Assert.AreEqual(expected, B9OutdoorPoseController.ShouldCorrectPosition(gap, accuracy, 3f, 0.6f));
        }

        [Test]
        public void NextGroundHeight_WhenTheCameraStaysPut_SettlesBelowItByThePhoneHeight()
        {
            float ground = 0f;
            for (int i = 0; i < 600; i++)
                ground = B9RouteRibbonRenderer.NextGroundHeight(ground, 1.2f, 1.45f, Frame, 2.5f, 0.8f);

            Assert.AreEqual(-0.25f, ground, 0.01f);
        }

        [Test]
        public void NextGroundHeight_WhenTheCameraBobsWithEachStep_BarelyMoves()
        {
            float ground = -0.25f;
            float lowest = ground, highest = ground;
            for (int i = 0; i < 300; i++)
            {
                float camera = 1.2f + Mathf.Sin(i * Frame * Mathf.PI * 4f) * 0.05f; // two steps a second
                ground = B9RouteRibbonRenderer.NextGroundHeight(ground, camera, 1.45f, Frame, 2.5f, 0.8f);
                lowest = Mathf.Min(lowest, ground);
                highest = Mathf.Max(highest, ground);
            }

            Assert.Less(highest - lowest, 0.02f);
        }

        [Test]
        public void NextGroundHeight_WhenTrackingJumps_FollowsAtOnce()
        {
            // Tracking started after the first route was drawn: the camera jumps from the scene origin to its real height.
            float ground = B9RouteRibbonRenderer.NextGroundHeight(-1.45f, 1.5f, 1.45f, Frame, 2.5f, 0.8f);

            Assert.AreEqual(0.05f, ground, 1e-4f);
        }

        private static B9CompassHeadingLock LockedAt(float heading, out float now)
        {
            var headingLock = new B9CompassHeadingLock();
            for (now = 0f; !headingLock.IsLocked; now += Frame)
                headingLock.Step(heading, heading, now, Frame);
            return headingLock;
        }
    }
}
