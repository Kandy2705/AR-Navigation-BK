using System;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.Telemetry
{
    /// <summary>
    /// Where the app's navigation events go: POST /navigation/logs, fire-and-forget. A failed or slow request is only
    /// written to the console (as a warning, so the error reporter does not pick it up); navigation never waits for it.
    /// Signed-in users and guests both log (bearer token or X-Guest-Id).
    /// </summary>
    public static class NavigationTelemetry
    {
        public const string Endpoint = AppConst.BASE_API + "/navigation/logs";

        private static NavigationSessionTracker tracker;

        /// <summary>Receives every event; tests swap it. The default sends it, only while the app is playing.</summary>
        public static Action<NavigationLogEntry> Sink { get; set; } = Send;

        /// <summary>The trip being guided now; shared by the guidance overlay and the app pages that start trips.</summary>
        public static NavigationSessionTracker Tracker =>
            tracker ??= new NavigationSessionTracker(entry => Sink?.Invoke(entry), () => Time.realtimeSinceStartupAsDouble);

        public static void LogSearch(string query, string topDestinationName, string buildingId)
        {
            Sink?.Invoke(new NavigationLogEntry
            {
                EventType = NavigationLogEntry.Search,
                Query = query,
                DestinationName = string.IsNullOrWhiteSpace(topDestinationName) ? query : topDestinationName,
                BuildingId = buildingId,
            });
        }

        /// <summary>Forgets the running trip and restores the default sink (tests, and Play mode without a domain reload).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            tracker = null;
            Sink = Send;
        }

        private static void Send(NavigationLogEntry entry)
        {
            if (entry == null || !Application.isPlaying)
            {
                return;
            }

            try
            {
                string json = entry.ToJson(ClientPlatform.Current);
                BackendRequest.Send(
                    BackendRequest.Json(Endpoint, "POST", json),
                    null,
                    (code, message) => Debug.LogWarning($"[NavigationTelemetry] {entry.EventType} not logged ({code}): {message}"));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NavigationTelemetry] " + entry.EventType + " not logged: " + exception.Message);
            }
        }
    }
}
