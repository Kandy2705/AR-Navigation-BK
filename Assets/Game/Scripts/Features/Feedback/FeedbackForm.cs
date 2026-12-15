using System;
using System.Collections.Generic;
using Game.Foundation.Net;

namespace Game.Features.Feedback
{
    /// <summary>The "Gửi góp ý" form: categories, star labels, checks and the FeedbackRequest of POST /feedback.</summary>
    public static class FeedbackForm
    {
        public const int MinRating = 1;
        public const int MaxRating = 5;
        public const int MaxContentLength = 2000;

        public const string RatingMissing = "Vui lòng chọn số sao đánh giá";
        public const string CategoryMissing = "Vui lòng chọn chủ đề góp ý";
        public const string ContentTooLong = "Nội dung góp ý tối đa 2000 ký tự";

        /// <summary>Backend values, in chip order.</summary>
        public static readonly IReadOnlyList<string> Categories = new[] { "Navigation", "Assistant", "Content", "App", "Other" };

        /// <summary>What the chips say, in the order of <see cref="Categories"/>.</summary>
        public static readonly IReadOnlyList<string> CategoryLabels = new[] { "Chỉ đường", "Trợ lý ảo", "Nội dung", "Ứng dụng", "Khác" };

        private static readonly string[] RatingLabels = { "Rất tệ", "Chưa tốt", "Bình thường", "Tốt", "Rất tốt" };

        public static int IndexOfCategory(string category)
        {
            for (int i = 0; i < Categories.Count; i++)
            {
                if (string.Equals(Categories[i], category, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>"Tốt" for 4 stars; empty without a rating.</summary>
        public static string RatingLabel(int rating)
        {
            return rating >= MinRating && rating <= MaxRating ? RatingLabels[rating - 1] : string.Empty;
        }

        /// <summary>The message to show, or null when the form can be sent.</summary>
        public static string Validate(int rating, int categoryIndex, string content)
        {
            if (rating < MinRating || rating > MaxRating)
            {
                return RatingMissing;
            }

            if (categoryIndex < 0 || categoryIndex >= Categories.Count)
            {
                return CategoryMissing;
            }

            if (content != null && content.Trim().Length > MaxContentLength)
            {
                return ContentTooLong;
            }

            return null;
        }

        /// <summary>The request body; blank content and building are left out.</summary>
        public static string ToJson(int rating, int categoryIndex, string content, string buildingId, string platform)
        {
            string text = string.IsNullOrWhiteSpace(content) ? null : content.Trim();
            return new JsonBody()
                .Add("rating", Math.Max(MinRating, Math.Min(MaxRating, rating)))
                .Add("category", Categories[Math.Max(0, Math.Min(Categories.Count - 1, categoryIndex))])
                .Add("content", text, MaxContentLength)
                .Add("buildingId", string.IsNullOrWhiteSpace(buildingId) ? null : buildingId.Trim())
                .Add("platform", platform)
                .ToString();
        }
    }

    /// <summary>What the feedback screen starts with when another screen opens it (e.g. after arriving somewhere).</summary>
    public static class FeedbackLaunch
    {
        public static string Category { get; private set; }

        public static string BuildingId { get; private set; }

        public static void Prepare(string category, string buildingId)
        {
            Category = category;
            BuildingId = buildingId;
        }

        /// <summary>Reads and forgets the prepared values.</summary>
        public static void Take(out string category, out string buildingId)
        {
            category = Category;
            buildingId = BuildingId;
            Category = null;
            BuildingId = null;
        }
    }
}
