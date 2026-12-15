using System.Collections.Concurrent;
using Game.Foundation.Net;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Features.Telemetry
{
    /// <summary>
    /// Sends the app's exceptions, errors and failed assertions to POST /error-logs so the admin site lists them.
    /// Console messages may arrive on any thread; they are queued and sent from the main thread by
    /// <see cref="ErrorReporterPump"/>. Throttled by <see cref="ErrorReportThrottle"/>; never runs outside Play mode
    /// or in batch mode (tests, builds), and ignores the failures of its own requests.
    /// </summary>
    public static class ErrorReporter
    {
        private const int MaxQueued = 50;

        private struct Pending
        {
            public LogType Type;
            public string Message;
            public string StackTrace;
        }

        private static readonly ConcurrentQueue<Pending> Queue = new ConcurrentQueue<Pending>();
        private static ErrorReportThrottle throttle = new ErrorReportThrottle();
        private static bool installed;

        /// <summary>Turns reporting off at runtime (e.g. for a research session that must not use the network).</summary>
        public static bool Enabled { get; set; } = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Uninstall();
            throttle = new ErrorReportThrottle();
            Enabled = true;
            while (Queue.TryDequeue(out _))
            {
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (installed || !Application.isPlaying || Application.isBatchMode)
            {
                return;
            }

            installed = true;
            Application.logMessageReceivedThreaded += OnLogMessage;
            Application.quitting += Uninstall;

            var pump = new GameObject("ErrorReporter") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(pump);
            pump.AddComponent<ErrorReporterPump>();
        }

        private static void Uninstall()
        {
            if (!installed)
            {
                return;
            }

            installed = false;
            Application.logMessageReceivedThreaded -= OnLogMessage;
            Application.quitting -= Uninstall;
        }

        /// <summary>Any thread: only filters and queues, never touches Unity objects.</summary>
        private static void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (!Enabled || !ErrorReport.IsReported(type) || ErrorReport.IsOwnFailure(message) || Queue.Count >= MaxQueued)
            {
                return;
            }

            Queue.Enqueue(new Pending { Type = type, Message = message, StackTrace = stackTrace });
        }

        /// <summary>Main thread (<see cref="ErrorReporterPump"/>): sends what the throttle lets through.</summary>
        internal static void Drain()
        {
            while (Queue.TryDequeue(out Pending pending))
            {
                string key = JsonBody.Truncate(pending.Message ?? string.Empty, ErrorReport.MaxMessageLength);
                if (!Enabled || !throttle.ShouldReport(key, Time.realtimeSinceStartupAsDouble))
                {
                    continue;
                }

                Send(pending);
            }
        }

        private static void Send(Pending pending)
        {
            string page = NavigationManager.pageHistory.Count > 0 ? NavigationManager.pageHistory.Peek().ToString() : null;
            string context = ErrorReport.Context(SceneManager.GetActiveScene().name, page);
            string json = ErrorReport.ToJson(pending.Type, pending.Message, pending.StackTrace, context,
                ClientPlatform.Current, Application.version);
            try
            {
                BackendRequest.Send(
                    BackendRequest.Json(ErrorReport.Endpoint, "POST", json),
                    null,
                    (code, message) => Debug.Log($"{ErrorReport.LogPrefix} Report not sent ({code}): {message}"));
            }
            catch (System.Exception exception)
            {
                // Logged as a plain message with the reporter's prefix: never reported again.
                Debug.Log(ErrorReport.LogPrefix + " Report not sent: " + exception.Message);
            }
        }
    }
}
