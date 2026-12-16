using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>Map code and a Transform-typed Map Space, but no localization type.</summary>
    public sealed class FakeLocalizerWithTransformMapSpace : MonoBehaviour
    {
        public string mapOrMapsetCode = string.Empty;
        public Transform mapSpace;
    }
}
