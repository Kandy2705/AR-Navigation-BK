using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.Events
{
    /// <summary>One CampusEventResponse of GET /events/upcoming (published events that have not ended).</summary>
    [Serializable]
    public sealed class CampusEvent
    {
        public string id;
        public string title;
        public string description;
        public string buildingId;
        public string buildingName;
        public string roomId;
        public string roomCode;
        public string locationNote;
        public string startTime;
        public string endTime;
        public string status;
        public bool isHappeningNow;
    }

    /// <summary>Reads { success, data: CampusEventResponse[] }.</summary>
    public static class CampusEventParser
    {
        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public List<CampusEvent> data;
        }

        /// <summary>The events in start order, or null when the response is not a successful list.</summary>
        public static List<CampusEvent> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                Envelope envelope = JsonUtility.FromJson<Envelope>(json);
                if (envelope == null || !envelope.success)
                {
                    return null;
                }

                var events = new List<CampusEvent>();
                if (envelope.data != null)
                {
                    foreach (CampusEvent item in envelope.data)
                    {
                        if (item != null && !string.IsNullOrWhiteSpace(item.title))
                        {
                            events.Add(item);
                        }
                    }
                }

                return events;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>How an event reads in the app (times in Vietnam time).</summary>
    public static class CampusEventFormat
    {
        public const string HappeningNowLabel = "Đang diễn ra";

        /// <summary>"15/12 08:00 – 10:30" on one day, "15/12 08:00 – 16/12 17:00" across days; empty when unreadable.</summary>
        public static string TimeRange(CampusEvent item)
        {
            if (item == null || !VietnamTime.TryParseUtc(item.startTime, out DateTime startUtc))
            {
                return string.Empty;
            }

            DateTime start = VietnamTime.FromUtc(startUtc);
            string from = start.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
            if (!VietnamTime.TryParseUtc(item.endTime, out DateTime endUtc))
            {
                return from;
            }

            DateTime end = VietnamTime.FromUtc(endUtc);
            string to = end.Date == start.Date
                ? end.ToString("HH:mm", CultureInfo.InvariantCulture)
                : end.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
            return from + " – " + to;
        }

        /// <summary>"Tòa B9 · Phòng 104 · Sảnh tầng trệt": where it happens, as far as known.</summary>
        public static string Place(CampusEvent item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            AddPart(parts, item.buildingName);
            if (!string.IsNullOrWhiteSpace(item.roomCode))
            {
                parts.Add("Phòng " + item.roomCode.Trim());
            }

            AddPart(parts, item.locationNote);
            return string.Join(" · ", parts);
        }

        /// <summary>Second line of an event row: time, then place.</summary>
        public static string Detail(CampusEvent item)
        {
            string time = TimeRange(item);
            string place = Place(item);
            if (string.IsNullOrEmpty(place))
            {
                return time;
            }

            return string.IsNullOrEmpty(time) ? place : time + " · " + place;
        }

        /// <summary>The events listed under a place's description in the guidance overlay's information popup.</summary>
        public static string Section(IReadOnlyList<CampusEvent> events)
        {
            if (events == null || events.Count == 0)
            {
                return string.Empty;
            }

            var text = new StringBuilder("<b>Sự kiện sắp diễn ra</b>");
            foreach (CampusEvent item in events)
            {
                text.Append("\n• ").Append(item.title.Trim());
                if (item.isHappeningNow)
                {
                    text.Append(" <color=#8CEBB8>(").Append(HappeningNowLabel).Append(")</color>");
                }

                string time = TimeRange(item);
                string where = string.IsNullOrWhiteSpace(item.roomCode) ? item.locationNote?.Trim() : "Phòng " + item.roomCode.Trim();
                string detail = string.IsNullOrEmpty(where) ? time : string.IsNullOrEmpty(time) ? where : time + " · " + where;
                if (!string.IsNullOrEmpty(detail))
                {
                    text.Append("\n  ").Append(detail);
                }
            }

            return text.ToString();
        }

        private static void AddPart(List<string> parts, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parts.Add(value.Trim());
            }
        }
    }
}
