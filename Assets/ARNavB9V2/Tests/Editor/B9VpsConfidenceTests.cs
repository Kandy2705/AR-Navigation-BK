using ARNavB9V2.Vps;
using NUnit.Framework;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// MultiSet's advice for repetitive corridors: read the confidence of each pose and discard anything below
    /// 0.7. SDK 1.9.2 keeps the confidence in its last result ("bestResult"), not on the component, which the
    /// VPS controller used to miss (it then assumed 1.0 for every pose).
    /// </summary>
    public sealed class B9VpsConfidenceTests
    {
        private const float Floor = 0.7f;

        [Test]
        public void TryReadConfidence_WhenTheSdkKeepsItInBestResult_ReadsIt()
        {
            var sdk = new FakeMultiSetLocalizationManager
            {
                bestResult = new FakeMultiSetLocalizationManager.Result { confidence = 0.85f },
            };

            Assert.IsTrue(B9MultiSetSdk.TryReadConfidence(sdk, out float confidence));
            Assert.AreEqual(0.85f, confidence, 1e-5f);
        }

        [Test]
        public void TryReadConfidence_WhenTheValueIsAPercentage_ScalesItToOne()
        {
            var sdk = new FakeMultiSetLocalizationManager
            {
                bestResult = new FakeMultiSetLocalizationManager.Result { confidence = 85f },
            };

            Assert.IsTrue(B9MultiSetSdk.TryReadConfidence(sdk, out float confidence));
            Assert.AreEqual(0.85f, confidence, 1e-5f);
        }

        [Test]
        public void TryReadConfidence_WhenNoQueryHasReturnedYet_ReportsItUnavailable()
        {
            Assert.IsFalse(B9MultiSetSdk.TryReadConfidence(new FakeMultiSetLocalizationManager(), out _));
            Assert.IsFalse(B9MultiSetSdk.TryReadConfidence(null, out _));
        }

        [Test]
        public void TryReadString_WhenTheMapIdIsOnTheComponent_ReadsIt()
        {
            var sdk = new FakeMultiSetLocalizationManager { localizedMapId = "MAP_FYN7L0XV6XBY" };

            Assert.IsTrue(B9MultiSetSdk.TryReadString(sdk, out string mapId, "localizedMapId", "mapId"));
            Assert.AreEqual("MAP_FYN7L0XV6XBY", mapId);
        }

        [Test]
        public void PassesConfidenceFloor_WhenBelowTheFloor_Rejects()
        {
            Assert.IsFalse(B9MultiSetSdk.PassesConfidenceFloor(true, 0.62f, Floor));
            Assert.IsTrue(B9MultiSetSdk.PassesConfidenceFloor(true, 0.7f, Floor));
            Assert.IsTrue(B9MultiSetSdk.PassesConfidenceFloor(true, 0.91f, Floor));
        }

        [Test]
        public void PassesConfidenceFloor_WhenTheSdkReportsNoConfidence_KeepsTheProviderFallback()
        {
            Assert.IsTrue(B9MultiSetSdk.PassesConfidenceFloor(false, 0f, Floor));
        }

        [Test]
        public void ApplyConfidenceFloor_WhenTheSdkHasTheFields_TurnsTheCheckOnAndRaisesTheFloor()
        {
            var sdk = new FakeMultiSetLocalizationManager();

            Assert.IsTrue(B9MultiSetSdk.ApplyConfidenceFloor(sdk, Floor));
            Assert.IsTrue(sdk.confidenceCheck);
            Assert.AreEqual(Floor, sdk._confidenceThreshold, 1e-5f);
        }

        [Test]
        public void ApplyConfidenceFloor_WhenTheSdkLacksTheFields_ReportsNotApplied()
        {
            Assert.IsFalse(B9MultiSetSdk.ApplyConfidenceFloor(new object(), Floor));
            Assert.IsFalse(B9MultiSetSdk.ApplyConfidenceFloor(null, Floor));
        }

        [Test]
        public void ConfigLabel_WhenApplied_NamesTheManagerFloorAndAttemptsInOneCsvCell()
        {
            string label = B9MultiSetSdk.ConfigLabel(new FakeMultiSetLocalizationManager(), Floor, true);

            StringAssert.Contains("vps_manager=FakeMultiSetLocalizationManager", label);
            StringAssert.Contains("vps_conf_min=0.70", label);
            StringAssert.Contains("vps_conf_gate_sdk=1", label);
            StringAssert.Contains("vps_request_attempts=1", label);
            StringAssert.DoesNotContain(",", label);
        }

        [Test]
        public void SingleFrameManagerPrefab_WhenShipped_HasTheFieldsTheFloorIsWrittenTo()
        {
            // Guards an SDK upgrade: if MultiSet renames these fields, the floor silently stops applying.
            // Unity resolves Packages/<name>/ paths to the package cache.
            string path = System.IO.Path.GetFullPath(
                "Packages/com.multiset.sdk/Runtime/Prefabs/SingleFrameLocalizationManager.prefab");
            string yaml = System.IO.File.ReadAllText(path);
            StringAssert.Contains("confidenceCheck:", yaml);
            StringAssert.Contains("_confidenceThreshold:", yaml);
        }
    }
}
