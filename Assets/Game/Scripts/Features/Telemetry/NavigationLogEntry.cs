using Game.Foundation.Net;

namespace Game.Features.Telemetry
{
    /// <summary>One NavigationLogRequest of POST /navigation/logs (searches and trips, for the admin statistics).</summary>
    public sealed class NavigationLogEntry
    {
        public const string Search = "Search";
        public const string NavigationStart = "NavigationStart";
        public const string NavigationArrive = "NavigationArrive";
        public const string NavigationCancel = "NavigationCancel";

        public const int MaxNameLength = 200;
        public const int MaxQueryLength = 200;

        public string EventType;
        public string SessionId;
        public string BuildingId;
        public string RoomId;
        public string DestinationName;
        public string Query;
        public double? DistanceMeters;
        public double? DurationSeconds;

        /// <summary>
        /// The request body. Empty ids, the query of anything but a search and negative distances or durations are
        /// left out; the destination name is required, so a search without one sends its query in its place.
        /// </summary>
        public string ToJson(string platform)
        {
            string name = Clean(DestinationName);
            string query = EventType == Search ? Clean(Query) : null;
            if (name == null)
            {
                name = query ?? string.Empty;
            }

            return new JsonBody()
                .Add("eventType", EventType)
                .Add("sessionId", Clean(SessionId))
                .Add("buildingId", Clean(BuildingId))
                .Add("roomId", Clean(RoomId))
                .Add("destinationName", name, MaxNameLength)
                .Add("query", query, MaxQueryLength)
                .Add("platform", platform)
                .Add("distanceMeters", NonNegative(DistanceMeters))
                .Add("durationSeconds", NonNegative(DurationSeconds))
                .ToString();
        }

        private static string Clean(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static double? NonNegative(double? value)
        {
            return value.HasValue && value.Value >= 0d ? value : null;
        }
    }
}
