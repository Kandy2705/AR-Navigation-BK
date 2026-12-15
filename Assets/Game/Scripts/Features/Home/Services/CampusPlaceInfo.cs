using System;
using System.Collections.Generic;
using ARNavB9V2.Data;

namespace Game.Features.Home
{
    /// <summary>
    /// What the campus management system says about each place (the "Mô tả" field: introduction, history), looked up
    /// from a destination label of the picker such as "[Ngoài] Tòa A2" or "[Trong] B9 · B9-104".
    /// </summary>
    public static class CampusPlaceInfo
    {
        /// <summary>
        /// Longer descriptions are cut here. The HUD itself shows two lines and ends them in "…", so this only guards
        /// against a runaway admin entry (the longest campus description is about 560 characters).
        /// </summary>
        public const int MaxLength = 600;

        private static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> BuildingIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> BuildingNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Raised after <see cref="Update"/> so the overlay can redraw the selected place.</summary>
        public static event Action Changed;

        public static int Count => Descriptions.Count;

        public static void Update(IReadOnlyList<B9RemoteCampusPlace> places)
        {
            Descriptions.Clear();
            BuildingIds.Clear();
            BuildingNames.Clear();
            if (places != null)
            {
                foreach (B9RemoteCampusPlace place in places)
                {
                    string key = B9CampusDestinationMerger.NormalizeName(place.Name);
                    if (!string.IsNullOrEmpty(key) && !string.IsNullOrWhiteSpace(place.Id) && !BuildingIds.ContainsKey(key))
                    {
                        BuildingIds[key] = place.Id.Trim();
                        BuildingNames[place.Id.Trim()] = place.Name.Trim();
                    }

                    string text = place.Description?.Trim();
                    if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(text))
                    {
                        Descriptions[key] = text;
                    }
                }
            }

            Changed?.Invoke();
        }

        /// <summary>Forgets every description and listener (tests, like <see cref="ArNavigationBridge.Reset"/>).</summary>
        public static void Reset()
        {
            Descriptions.Clear();
            BuildingIds.Clear();
            BuildingNames.Clear();
            Changed = null;
        }

        /// <summary>The place's description for a picker label, shortened to <see cref="MaxLength"/>; empty when unknown.</summary>
        public static string ForDestination(string choiceLabel)
        {
            string text = FullForDestination(choiceLabel);
            return text.Length <= MaxLength ? text : text.Substring(0, MaxLength).TrimEnd() + "…";
        }

        /// <summary>The place's whole description (for the "Xem thông tin tòa" popup); empty when unknown.</summary>
        public static string FullForDestination(string choiceLabel)
        {
            string key = B9CampusDestinationMerger.NormalizeName(PlaceName(choiceLabel));
            return !string.IsNullOrEmpty(key) && Descriptions.TryGetValue(key, out string text) ? text : string.Empty;
        }

        /// <summary>
        /// The campus management system's id of the building a picker label belongs to ("[Trong] B9 · B9-104" → the id
        /// of "Tòa B9"); null when the campus map has not loaded or does not list it.
        /// </summary>
        public static string BuildingIdForDestination(string choiceLabel)
        {
            string key = B9CampusDestinationMerger.NormalizeName(PlaceName(choiceLabel));
            return !string.IsNullOrEmpty(key) && BuildingIds.TryGetValue(key, out string id) ? id : null;
        }

        /// <summary>The name the campus map gives a building id; null when unknown.</summary>
        public static string BuildingName(string buildingId)
        {
            return !string.IsNullOrWhiteSpace(buildingId) && BuildingNames.TryGetValue(buildingId.Trim(), out string name) ? name : null;
        }

        /// <summary>"[Trong] B9 · B9-104" → "B9"; "[Ngoài] Tòa A2" → "Tòa A2".</summary>
        public static string PlaceName(string choiceLabel)
        {
            if (string.IsNullOrWhiteSpace(choiceLabel))
            {
                return string.Empty;
            }

            string name = choiceLabel.Trim();
            if (name.StartsWith("[", StringComparison.Ordinal))
            {
                int close = name.IndexOf(']');
                name = close >= 0 ? name.Substring(close + 1) : name;
            }

            int dot = name.IndexOf('·');
            if (dot >= 0)
            {
                name = name.Substring(0, dot);
            }

            return name.Trim();
        }
    }
}
