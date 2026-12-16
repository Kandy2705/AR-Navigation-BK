using UnityEngine;

namespace ARNavB9V2.Tests
{
    /// <summary>A localizer build that takes a map code but has no Map Space member.</summary>
    public sealed class FakeLocalizerWithOnlyMapCode : MonoBehaviour
    {
        public string mapOrMapsetCode = string.Empty;
    }
}
