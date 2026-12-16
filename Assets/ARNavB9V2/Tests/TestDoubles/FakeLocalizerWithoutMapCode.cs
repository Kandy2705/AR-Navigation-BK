using UnityEngine;
using UnityEngine.Events;

namespace ARNavB9V2.Tests
{
    /// <summary>A localizer from another SDK build without a map code member.</summary>
    public sealed class FakeLocalizerWithoutMapCode : MonoBehaviour
    {
        public UnityEvent LocalizationSuccess = new UnityEvent();
        public UnityEvent LocalizationFailure = new UnityEvent();
    }
}
