using UnityEngine;

namespace Game.Features.Telemetry
{
    /// <summary>Hidden object made by <see cref="ErrorReporter"/>: sends the queued reports from the main thread.</summary>
    public sealed class ErrorReporterPump : MonoBehaviour
    {
        private void Update()
        {
            ErrorReporter.Drain();
        }
    }
}
