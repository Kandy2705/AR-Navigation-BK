using System;
using System.Collections.Generic;

namespace Game.Features.Telemetry
{
    /// <summary>
    /// Keeps the error reporter polite: the same message at most once per <see cref="WindowSeconds"/>, and at most
    /// <see cref="MaxReports"/> reports in one run of the app. Pure; the caller passes its clock.
    /// </summary>
    public sealed class ErrorReportThrottle
    {
        public const int DefaultMaxReports = 20;
        public const double DefaultWindowSeconds = 60d;

        private readonly Dictionary<string, double> lastSent = new Dictionary<string, double>(StringComparer.Ordinal);

        public ErrorReportThrottle(int maxReports = DefaultMaxReports, double windowSeconds = DefaultWindowSeconds)
        {
            MaxReports = maxReports;
            WindowSeconds = windowSeconds;
        }

        public int MaxReports { get; }

        public double WindowSeconds { get; }

        public int Sent { get; private set; }

        /// <summary>True when a report of <paramref name="message"/> may go out now; it is then counted as sent.</summary>
        public bool ShouldReport(string message, double now)
        {
            if (Sent >= MaxReports)
            {
                return false;
            }

            string key = message ?? string.Empty;
            if (lastSent.TryGetValue(key, out double last) && now - last < WindowSeconds)
            {
                return false;
            }

            lastSent[key] = now;
            Sent++;
            return true;
        }
    }
}
