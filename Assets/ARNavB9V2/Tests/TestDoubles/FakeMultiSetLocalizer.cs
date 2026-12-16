using System;
using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// Stand-in for MultiSet's SingleFrameLocalizationManager 1.9.2 as a component: the members the VPS controller
    /// reaches through reflection (map code, Map Space, localization type, the four UnityEvents, the confidence floor,
    /// the last result and the map id) and LocalizeFrame(). Lets the tests raise the SDK callbacks themselves.
    /// </summary>
    public sealed class FakeMultiSetLocalizer : MonoBehaviour
    {
        /// <summary>Shape of the SDK's last query result (the controller reads its confidence).</summary>
        [Serializable]
        public sealed class Result
        {
            public float confidence;
        }

        public enum LocalizationMode
        {
            MapSet,
            Map,
        }

        public string mapOrMapsetCode = string.Empty;
        public GameObject mapSpace;
        public LocalizationMode localizationType = LocalizationMode.MapSet;
        public UnityEvent LocalizationInit = new UnityEvent();
        public UnityEvent LocalizationRequested = new UnityEvent();
        public UnityEvent LocalizationSuccess = new UnityEvent();
        public UnityEvent LocalizationFailure = new UnityEvent();
        public bool confidenceCheck;
        public float _confidenceThreshold = 0.3f;
        public int _requestAttempts = 2;
        public Result bestResult;
        public string localizedMapId = string.Empty;

        [NonSerialized] public int LocalizeFrameCalls;
        [NonSerialized] public string ThrowOnLocalize;

        public void LocalizeFrame()
        {
            LocalizeFrameCalls++;
            if (!string.IsNullOrEmpty(ThrowOnLocalize))
                throw new InvalidOperationException(ThrowOnLocalize);
        }

        public void SetResult(float confidence, string mapId)
        {
            bestResult = new Result { confidence = confidence };
            localizedMapId = mapId ?? string.Empty;
        }
    }
}
