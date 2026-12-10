using ARNavB9V2.Vps;
using NUnit.Framework;
using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// MultiSet 1.9.2 signs in only when Resources/MultiSetConfig exists, and when a request starts without a token it
    /// calls SceneManager.LoadSceneAsync(0), which in the app reloads the shell (the app restarted on the splash screen
    /// as the B9 scan began). Its image rotation also loads a shader from Resources. These files were lost once with the
    /// sample folder, so the tests keep them, and the scan waits for a token before the localizer starts.
    /// </summary>
    public sealed class B9MultiSetSignInTests
    {
        [Test]
        public void Resources_HoldTheMultiSetConfigWithCredentials()
        {
            Object config = Resources.Load("MultiSetConfig");

            Assert.IsNotNull(config, "MultiSet never signs in without Resources/MultiSetConfig");
            Assert.IsTrue(B9MultiSetSdk.TryReadString(config, out string clientId, "clientId"));
            Assert.IsTrue(B9MultiSetSdk.TryReadString(config, out string clientSecret, "clientSecret"));
            Assert.IsFalse(string.IsNullOrWhiteSpace(clientId));
            Assert.IsFalse(string.IsNullOrWhiteSpace(clientSecret));
        }

        [TestCase("Shaders/RotateTexture")]
        [TestCase("Materials/MeshMat")]
        [TestCase("Materials/OcclusionMat")]
        [TestCase("Materials/OutlineMat")]
        public void Resources_HoldWhatTheSdkLoadsByName(string path)
        {
            Assert.IsNotNull(Resources.Load(path), path);
        }

        [TestCase(null, false)]
        [TestCase("", false)]
        [TestCase("   ", false)]
        [TestCase("{\"token\":\"abc\",\"expiresOn\":1}", true)]
        public void HasStoredAccessToken_TreatsABlankValueAsMissing(string stored, bool expected)
        {
            Assert.AreEqual(expected, B9MultiSetSdk.HasStoredAccessToken(stored));
        }

        [Test]
        public void RequestAuthentication_CallsTheSdkManagersPublicEntryPoint()
        {
            var manager = new FakeSdkManager();

            Assert.IsTrue(B9MultiSetSdk.RequestAuthentication(manager));
            Assert.AreEqual(1, manager.Calls);
        }

        [Test]
        public void RequestAuthentication_WhenThereIsNoManager_ReportsFalse()
        {
            Assert.IsFalse(B9MultiSetSdk.RequestAuthentication(null));
            Assert.IsFalse(B9MultiSetSdk.RequestAuthentication(new object()));
            Assert.IsNull(B9MultiSetSdk.FindSdkManager(null));
        }

        private sealed class FakeSdkManager
        {
            public int Calls;

            public void AuthenticateMultiSetSDK()
            {
                Calls++;
            }
        }
    }
}
