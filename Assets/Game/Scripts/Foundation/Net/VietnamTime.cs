using System;
using System.Globalization;

namespace Game.Foundation.Net
{
    /// <summary>
    /// The backend sends ISO-8601 UTC times; the app shows them in Vietnam time (UTC+7, no daylight saving), the same
    /// on every phone whatever its time zone.
    /// </summary>
    public static class VietnamTime
    {
        public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

        /// <summary>The instant of an ISO-8601 time as UTC; a time without a zone is read as UTC. False when unreadable.</summary>
        public static bool TryParseUtc(string iso, out DateTime utc)
        {
            utc = default;
            if (string.IsNullOrWhiteSpace(iso))
            {
                return false;
            }

            if (DateTimeOffset.TryParse(iso.Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset parsed))
            {
                utc = parsed.UtcDateTime;
                return true;
            }

            return false;
        }

        /// <summary>The wall-clock time in Vietnam for a UTC instant (Kind = Unspecified).</summary>
        public static DateTime FromUtc(DateTime utc)
        {
            DateTime asUtc = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return DateTime.SpecifyKind(asUtc + Offset, DateTimeKind.Unspecified);
        }

        /// <summary>"15/12/2026 10:00" in Vietnam time; empty when the text is not a time.</summary>
        public static string FormatDateTime(string iso)
        {
            return TryParseUtc(iso, out DateTime utc)
                ? FromUtc(utc).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                : string.Empty;
        }
    }
}
