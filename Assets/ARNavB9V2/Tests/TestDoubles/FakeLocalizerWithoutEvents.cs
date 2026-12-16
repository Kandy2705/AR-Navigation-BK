using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>Configurable like the SDK but without the LocalizationSuccess/Failure UnityEvents.</summary>
    public sealed class FakeLocalizerWithoutEvents : MonoBehaviour
    {
        public enum Mode
        {
            MapSet,
            Map,
        }

        public string mapOrMapsetCode = string.Empty;
        public GameObject mapSpace;
        public Mode localizationType = Mode.MapSet;
    }
}
