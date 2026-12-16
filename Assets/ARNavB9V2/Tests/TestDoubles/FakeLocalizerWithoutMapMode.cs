using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>Its localization type enum has no "Map" value, so single-map mode cannot be selected.</summary>
    public sealed class FakeLocalizerWithoutMapMode : MonoBehaviour
    {
        public enum Mode
        {
            MapSet,
        }

        public string mapOrMapsetCode = string.Empty;
        public GameObject mapSpace;
        public Mode localizationType = Mode.MapSet;
    }
}
