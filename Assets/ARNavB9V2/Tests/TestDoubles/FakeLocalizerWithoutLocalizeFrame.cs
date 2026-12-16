using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>Configurable like the SDK and raises its events, but has no LocalizeFrame() entry point.</summary>
    public sealed class FakeLocalizerWithoutLocalizeFrame : MonoBehaviour
    {
        public enum Mode
        {
            MapSet,
            Map,
        }

        public string mapOrMapsetCode = string.Empty;
        public GameObject mapSpace;
        public Mode localizationType = Mode.MapSet;
        public UnityEvent LocalizationInit = new UnityEvent();
        public UnityEvent LocalizationSuccess = new UnityEvent();
        public UnityEvent LocalizationFailure = new UnityEvent();
    }
}
