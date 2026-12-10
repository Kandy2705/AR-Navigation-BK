using System;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// Mirrors the members of MultiSet's SingleFrameLocalizationManager 1.9.2 that the VPS code reaches through
    /// reflection: the confidence check and floor, request attempts, the last best result and the map id.
    /// A plain class: the reflection helpers work on any object.
    /// </summary>
    public sealed class FakeMultiSetLocalizationManager
    {
        [Serializable]
        public sealed class Result
        {
            public float confidence;
        }

        public bool confidenceCheck;
        public float _confidenceThreshold = 0.3f;
        public int _requestAttempts = 1;
        public Result bestResult;
        public string localizedMapId = string.Empty;
    }
}
