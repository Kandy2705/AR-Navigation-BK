using System;
using System.Globalization;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.RouteHistory
{
    /// <summary>How a trip reads in "Lộ trình gần đây": status badge, Vietnam time, distance and duration.</summary>
    public static class RouteHistoryFormat
    {
        public const string ArrivedLabel = "Đã đến";
        public const string CancelledLabel = "Đã hủy";
        public const string UnfinishedLabel = "Chưa hoàn tất";
        public const string UnnamedDestination = "Điểm đến không tên";

        private static readonly CultureInfo Vietnamese = CreateVietnamese();

        public static string StatusLabel(string status)
        {
            if (string.Equals(status, RouteHistoryItem.Arrived, StringComparison.OrdinalIgnoreCase))
            {
                return ArrivedLabel;
            }

            return string.Equals(status, RouteHistoryItem.Cancelled, StringComparison.OrdinalIgnoreCase) ? CancelledLabel : UnfinishedLabel;
        }

        /// <summary>Green for arrived, red for cancelled, gray for a trip that never finished.</summary>
        public static Color StatusColor(string status)
        {
            switch (StatusLabel(status))
            {
                case ArrivedLabel:
                    return new Color(0.16f, 0.55f, 0.34f, 1f);
                case CancelledLabel:
                    return new Color(0.75f, 0.24f, 0.26f, 1f);
                default:
                    return new Color(0.33f, 0.33f, 0.36f, 1f);
            }
        }

        public static string Title(RouteHistoryItem item)
        {
            return string.IsNullOrWhiteSpace(item?.destinationName) ? UnnamedDestination : item.destinationName.Trim();
        }

        /// <summary>"15/12/2026 10:05 · 152 m · 1 phút 35 giây": start time in Vietnam, then what is known of the trip.</summary>
        public static string Detail(RouteHistoryItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            string text = VietnamTime.FormatDateTime(item.startedAt);
            text = Join(text, Distance(item.Distance));
            text = Join(text, Duration(item.Duration));
            return text;
        }

        /// <summary>"85 m", "1,2 km"; empty when unknown.</summary>
        public static string Distance(double? meters)
        {
            if (!meters.HasValue || meters.Value < 0d)
            {
                return string.Empty;
            }

            return meters.Value < 1000d
                ? Math.Round(meters.Value).ToString("0", CultureInfo.InvariantCulture) + " m"
                : (meters.Value / 1000d).ToString("0.#", Vietnamese) + " km";
        }

        /// <summary>"45 giây", "1 phút 35 giây", "1 giờ 5 phút"; empty when unknown.</summary>
        public static string Duration(double? seconds)
        {
            if (!seconds.HasValue || seconds.Value < 0d)
            {
                return string.Empty;
            }

            int total = (int)Math.Round(seconds.Value);
            int hours = total / 3600;
            int minutes = total % 3600 / 60;
            int rest = total % 60;
            if (hours > 0)
            {
                return minutes > 0 ? $"{hours} giờ {minutes} phút" : $"{hours} giờ";
            }

            if (minutes > 0)
            {
                return rest > 0 ? $"{minutes} phút {rest} giây" : $"{minutes} phút";
            }

            return $"{rest} giây";
        }

        private static string Join(string left, string right)
        {
            if (string.IsNullOrEmpty(right))
            {
                return left;
            }

            return string.IsNullOrEmpty(left) ? right : left + " · " + right;
        }

        private static CultureInfo CreateVietnamese()
        {
            // Decimal comma as written in Vietnamese ("1,2 km"), without depending on the phone's culture data.
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NumberDecimalSeparator = ",";
            culture.NumberFormat.NumberGroupSeparator = ".";
            return culture;
        }
    }
}
