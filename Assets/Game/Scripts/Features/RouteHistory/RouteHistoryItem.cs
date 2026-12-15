using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Game.Features.RouteHistory
{
    /// <summary>One trip of GET /navigation/history (a NavigationStart session).</summary>
    [Serializable]
    public sealed class RouteHistoryItem
    {
        public const string Arrived = "Arrived";
        public const string Cancelled = "Cancelled";
        public const string Started = "Started";

        /// <summary>JsonUtility cannot read null into a number; null distances and durations arrive as this.</summary>
        public const double Missing = -1d;

        public string sessionId;
        public string destinationName;
        public string buildingId;
        public string roomId;
        public string startedAt;
        public string endedAt;
        public string status;
        public double distanceMeters = Missing;
        public double durationSeconds = Missing;

        public double? Distance => distanceMeters >= 0d ? distanceMeters : (double?)null;

        public double? Duration => durationSeconds >= 0d ? durationSeconds : (double?)null;
    }

    /// <summary>Reads { success, data: RouteHistoryItem[] }.</summary>
    public static class RouteHistoryParser
    {
        private static readonly Regex NullNumber =
            new Regex("\"(distanceMeters|durationSeconds)\"\\s*:\\s*null", RegexOptions.CultureInvariant);

        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public List<RouteHistoryItem> data;
        }

        /// <summary>The trips, or null when the response is not a successful list.</summary>
        public static List<RouteHistoryItem> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                string missing = RouteHistoryItem.Missing.ToString(CultureInfo.InvariantCulture);
                string readable = NullNumber.Replace(json, match => "\"" + match.Groups[1].Value + "\":" + missing);
                Envelope envelope = JsonUtility.FromJson<Envelope>(readable);
                if (envelope == null || !envelope.success)
                {
                    return null;
                }

                var items = new List<RouteHistoryItem>();
                if (envelope.data != null)
                {
                    foreach (RouteHistoryItem item in envelope.data)
                    {
                        if (item != null)
                        {
                            items.Add(item);
                        }
                    }
                }

                return items;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
