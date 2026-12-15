using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ARNavB9V2.Data;

namespace Game.Features.Home
{
    /// <summary>
    /// Works with the guidance overlay's destination labels ("[Ngoài] Tòa B9", "[Trong] B9 · B9-104"): the name that is
    /// logged and shown, accent-insensitive search, and finding the label again from a logged trip or an event's
    /// building. Pure, so EditMode tests check every rule.
    /// </summary>
    public static class DestinationChoices
    {
        public const string OutdoorTag = "[Ngoài]";
        public const string IndoorTag = "[Trong]";

        /// <summary>"[Ngoài] Tòa B9" → "Tòa B9"; "[Trong] B9 · B9-104" → "B9 · B9-104".</summary>
        public static string DisplayName(string choiceLabel)
        {
            if (string.IsNullOrWhiteSpace(choiceLabel))
            {
                return string.Empty;
            }

            string name = choiceLabel.Trim();
            if (name.StartsWith("[", StringComparison.Ordinal))
            {
                int close = name.IndexOf(']');
                if (close >= 0)
                {
                    name = name.Substring(close + 1);
                }
            }

            return name.Trim();
        }

        public static bool IsOutdoor(string choiceLabel)
        {
            return choiceLabel != null && choiceLabel.TrimStart().StartsWith(OutdoorTag, StringComparison.Ordinal);
        }

        /// <summary>
        /// The label a logged trip went to: the same display name, else the outdoor label of its building (by id through
        /// <paramref name="buildingNameForId"/>, then by name). Null when the destination is no longer offered.
        /// </summary>
        public static string Find(IReadOnlyList<string> choices, string destinationName, string buildingId,
            Func<string, string> buildingNameForId = null)
        {
            if (choices == null || choices.Count == 0)
            {
                return null;
            }

            string wanted = destinationName?.Trim();
            if (!string.IsNullOrEmpty(wanted))
            {
                foreach (string choice in choices)
                {
                    if (string.Equals(DisplayName(choice), wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        return choice;
                    }
                }
            }

            string byId = string.IsNullOrWhiteSpace(buildingId) ? null : (buildingNameForId ?? CampusPlaceInfo.BuildingName)(buildingId);
            return FindBuilding(choices, byId) ?? FindBuilding(choices, wanted);
        }

        /// <summary>The outdoor label of a building ("Tòa B9", "b9" → "[Ngoài] Tòa B9"); null when not offered.</summary>
        public static string FindBuilding(IReadOnlyList<string> choices, string buildingName)
        {
            string key = B9CampusDestinationMerger.NormalizeName(buildingName);
            if (choices == null || string.IsNullOrEmpty(key))
            {
                return null;
            }

            foreach (string choice in choices)
            {
                if (IsOutdoor(choice) && B9CampusDestinationMerger.NormalizeName(DisplayName(choice)) == key)
                {
                    return choice;
                }
            }

            return null;
        }

        /// <summary>Labels whose name contains every word of <paramref name="query"/>, ignoring case and accents ("toa b9").</summary>
        public static List<string> Search(IReadOnlyList<string> choices, string query, int max = 50)
        {
            var result = new List<string>();
            if (choices == null)
            {
                return result;
            }

            string[] words = Fold(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string choice in choices)
            {
                if (result.Count >= max)
                {
                    break;
                }

                if (ContainsAll(Fold(DisplayName(choice)), words))
                {
                    result.Add(choice);
                }
            }

            return result;
        }

        /// <summary>True when the text contains every word of the query (both folded), e.g. an event title.</summary>
        public static bool Matches(string text, string query)
        {
            string[] words = Fold(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 0 && ContainsAll(Fold(text), words);
        }

        /// <summary>Lower case without Vietnamese accents ("Tòa Đ1" → "toa d1"), punctuation turned into spaces.</summary>
        public static string Fold(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            string decomposed = text.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
            var folded = new StringBuilder(decomposed.Length);
            bool space = false;
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                if (char.IsLetterOrDigit(c) || c == '-')
                {
                    folded.Append(c);
                    space = false;
                }
                else if (!space && folded.Length > 0)
                {
                    folded.Append(' ');
                    space = true;
                }
            }

            return folded.ToString().Trim();
        }

        private static bool ContainsAll(string text, string[] words)
        {
            foreach (string word in words)
            {
                if (text.IndexOf(word, StringComparison.Ordinal) < 0)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
