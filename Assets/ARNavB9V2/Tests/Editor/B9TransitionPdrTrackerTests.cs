using System.Collections.Generic;
using ARNavB9V2.Reliability;
using NUnit.Framework;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// The short dead-reckoning bridge between the outer volume and a VPS pose: it starts at the frozen GPS point,
    /// follows AR camera motion on the ground plane, rejects tracking jumps and adds a step length along the heading
    /// when the accelerometer reports a step that the camera did not show.
    /// </summary>
    public sealed class B9TransitionPdrTrackerTests
    {
        private readonly List<GameObject> spawned = new List<GameObject>();
        private Camera camera;
        private B9TransitionPdrTracker tracker;
        private bool gyroEnabled;
        private bool compassEnabled;

        [SetUp]
        public void SetUp()
        {
            gyroEnabled = Input.gyro.enabled;
            compassEnabled = Input.compass.enabled;
            var cameraObject = new GameObject("AR Camera");
            spawned.Add(cameraObject);
            camera = cameraObject.AddComponent<Camera>();
            var trackerObject = new GameObject("Transition PDR");
            spawned.Add(trackerObject);
            tracker = trackerObject.AddComponent<B9TransitionPdrTracker>();
            TestAccess.Call(tracker, "Awake");
            tracker.Configure(camera);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in spawned)
            {
                if (gameObject != null)
                    Object.DestroyImmediate(gameObject);
            }
            spawned.Clear();
            Input.gyro.enabled = gyroEnabled;
            Input.compass.enabled = compassEnabled;
        }

        [Test]
        public void Awake_LeavesTheTrackerIdleUntilAnEntryBegins()
        {
            Assert.IsFalse(tracker.enabled);
            Assert.IsFalse(tracker.IsTracking);
        }

        [Test]
        public void BeginTracking_WithoutACamera_DoesNothing()
        {
            tracker.Configure(null);

            tracker.BeginTracking(new Vector3(5f, 0f, 5f));

            Assert.IsFalse(tracker.IsTracking);
            Assert.AreEqual(Vector3.zero, tracker.CampusPosition);
        }

        [Test]
        public void BeginTracking_SeedsTheFrozenGpsPointAndTheCameraHeading()
        {
            camera.transform.rotation = Quaternion.Euler(20f, 135f, 0f);
            var seed = new Vector3(151.2f, 0f, -0.5f);

            tracker.BeginTracking(seed);

            Assert.IsTrue(tracker.IsTracking);
            Assert.IsTrue(tracker.enabled);
            Assert.AreEqual(seed, tracker.CampusPosition);
            Assert.AreEqual(seed, tracker.RawCampusPosition);
            Assert.AreEqual(135f, tracker.HeadingDegrees, 0.01f, "pitch does not change the ground heading");
            Assert.AreEqual(0, tracker.StepCount);
            Assert.AreEqual(0f, tracker.TravelledDistanceMeters);
            Assert.AreEqual(0.82f, tracker.Confidence, 1e-5f);
        }

        [Test]
        public void Update_FollowsCameraMotionOnTheGroundPlane()
        {
            var seed = new Vector3(10f, 0f, 20f);
            tracker.BeginTracking(seed);

            camera.transform.position += new Vector3(0.6f, 1.5f, -0.4f);
            TestAccess.Call(tracker, "Update");

            Assert.AreEqual(seed + new Vector3(0.6f, 0f, -0.4f), tracker.RawCampusPosition, "height is ignored");
            Assert.LessOrEqual(
                Vector3.Distance(tracker.CampusPosition, tracker.RawCampusPosition),
                Vector3.Distance(seed, tracker.RawCampusPosition),
                "the smoothed output moves towards the raw estimate");
            Assert.AreEqual(0.9f, tracker.Confidence, 1e-5f, "visual motion is recent");
        }

        [Test]
        public void Update_IgnoresTrackingJumpsAndTinyJitter()
        {
            var seed = new Vector3(10f, 0f, 20f);
            tracker.BeginTracking(seed);

            camera.transform.position += new Vector3(3f, 0f, 0f);
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual(seed, tracker.RawCampusPosition, "a 3 m jump in one frame is a relocalization, not a walk");

            camera.transform.position += new Vector3(0.0005f, 0f, 0f);
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual(seed, tracker.RawCampusPosition);
        }

        [Test]
        public void Update_WhenAStepIsFeltButTheCameraDidNotMove_AdvancesOneStepAlongTheHeading()
        {
            camera.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            var seed = new Vector3(10f, 0f, 20f);
            tracker.BeginTracking(seed);
            var steps = new List<int>();
            tracker.StepDetected += (count, _) => steps.Add(count);

            Jolt();
            TestAccess.Call(tracker, "Update");

            Assert.AreEqual(1, tracker.StepCount);
            CollectionAssert.AreEqual(new[] { 1 }, steps);
            Assert.AreEqual(0.68f, tracker.TravelledDistanceMeters, 1e-4f);
            Assert.Greater(tracker.MotionStrengthG, 0.115f);
            Assert.AreEqual(seed.x + 0.68f, tracker.RawCampusPosition.x, 1e-3f, "east, the camera heading");
            Assert.AreEqual(seed.z, tracker.RawCampusPosition.z, 1e-3f);
        }

        [Test]
        public void Update_WhenTheCameraAlreadyShowedTheStep_DoesNotCountItTwice()
        {
            var seed = new Vector3(0f, 0f, 0f);
            tracker.BeginTracking(seed);

            camera.transform.position += new Vector3(0f, 0f, 0.5f);
            Jolt();
            TestAccess.Call(tracker, "Update");

            Assert.AreEqual(1, tracker.StepCount);
            Assert.AreEqual(0.5f, tracker.RawCampusPosition.z, 1e-4f, "only the camera displacement");
        }

        [Test]
        public void Update_ConfidenceFallsAsVisualAndStepEvidenceAge()
        {
            tracker.BeginTracking(Vector3.zero);
            TestAccess.Set(tracker, "lastVisualMotionAt", Time.unscaledTime - 5f);

            TestAccess.Call(tracker, "Update");
            Assert.AreEqual(0.58f, tracker.Confidence, 1e-5f, "neither camera motion nor steps");

            Jolt();
            TestAccess.Call(tracker, "Update");
            Assert.AreEqual(0.74f, tracker.Confidence, 1e-5f, "a recent step");
        }

        [Test]
        public void Update_WhenTheSensorWasNotInitialised_TakesTheFirstSampleAsGravity()
        {
            tracker.BeginTracking(Vector3.zero);
            TestAccess.Set(tracker, "sensorInitialized", false);

            TestAccess.Call(tracker, "Update");

            Assert.IsTrue(TestAccess.Get<bool>(tracker, "sensorInitialized"));
            Assert.AreEqual(0, tracker.StepCount);
            Assert.AreEqual(0f, tracker.MotionStrengthG, 1e-5f);
        }

        [Test]
        public void Update_WhenTheCameraLooksStraightDown_KeepsTheLastHeading()
        {
            camera.transform.rotation = Quaternion.Euler(0f, 200f, 0f);
            tracker.BeginTracking(Vector3.zero);

            camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            TestAccess.Call(tracker, "Update");

            Assert.AreEqual(200f, tracker.HeadingDegrees, 0.01f);
        }

        [Test]
        public void StopTracking_FreezesTheEstimate()
        {
            var seed = new Vector3(1f, 0f, 1f);
            tracker.BeginTracking(seed);

            tracker.StopTracking();
            camera.transform.position += Vector3.right;
            TestAccess.Call(tracker, "Update");

            Assert.IsFalse(tracker.IsTracking);
            Assert.IsFalse(tracker.enabled);
            Assert.AreEqual(seed, tracker.RawCampusPosition);
        }

        /// <summary>
        /// Offset between the gravity estimate and the reading that leaves about 1 g of dynamic acceleration after
        /// the tracker's low-pass step (which blends by 1 - exp(-5 dt) with this frame's delta time).
        /// </summary>
        internal static float JoltG()
        {
            float keep = Mathf.Exp(-5f * Mathf.Max(0f, Time.unscaledDeltaTime));
            Assume.That(keep > 1e-6f, $"editor frame delta {Time.unscaledDeltaTime}s too long to simulate a step");
            return 1f / keep;
        }

        /// <summary>A gravity estimate far from the current reading: the next frame sees a strong step peak.</summary>
        private void Jolt()
        {
            TestAccess.Set(tracker, "gravityEstimate", Input.acceleration + Vector3.up * JoltG());
            TestAccess.Set(tracker, "stepDetector", new Indoor.B9StepDetector(0.115f, 0.045f, 0.28f));
        }
    }
}
