using System;
using System.Collections.Generic;
using ARNavB9V2.Data;
using UnityEngine;

namespace Game.Features.Events
{
    /// <summary>
    /// The upcoming events of every building, loaded at most every <see cref="MaxAgeSeconds"/> and shared by the
    /// place search page and the guidance overlay's place popup. A failed load keeps the last list.
    /// </summary>
    public static class CampusEventCache
    {
        public const double MaxAgeSeconds = 300d;

        private static readonly List<CampusEvent> Loaded = new List<CampusEvent>();
        private static double loadedAt = double.NegativeInfinity;
        private static bool loading;

        public static IReadOnlyList<CampusEvent> Events => Loaded;

        public static bool HasLoaded { get; private set; }

        /// <summary>Raised after a load changed the list.</summary>
        public static event Action Changed;

        /// <summary>Loads the list when it is older than <see cref="MaxAgeSeconds"/> (or always with <paramref name="force"/>).</summary>
        public static void Refresh(bool force = false)
        {
            if (loading || !Application.isPlaying)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (!force && now - loadedAt < MaxAgeSeconds)
            {
                return;
            }

            loading = true;
            CampusEventServices.Api.LoadUpcoming(
                null,
                0,
                events =>
                {
                    loading = false;
                    loadedAt = Time.realtimeSinceStartupAsDouble;
                    Set(events);
                },
                (code, message) =>
                {
                    loading = false;
                    Debug.LogWarning($"[CampusEventCache] Upcoming events not loaded ({code}): {message}");
                });
        }

        /// <summary>Replaces the list (the load above, and tests).</summary>
        public static void Set(IEnumerable<CampusEvent> events)
        {
            Loaded.Clear();
            if (events != null)
            {
                Loaded.AddRange(events);
            }

            HasLoaded = true;
            Changed?.Invoke();
        }

        /// <summary>The events of one building, matched by id, or by name ("Tòa B9" = "B9") when the id is unknown.</summary>
        public static List<CampusEvent> ForBuilding(string buildingId, string buildingName)
        {
            var result = new List<CampusEvent>();
            string key = B9CampusDestinationMerger.NormalizeName(buildingName);
            foreach (CampusEvent item in Loaded)
            {
                bool sameId = !string.IsNullOrWhiteSpace(buildingId) && string.Equals(item.buildingId, buildingId, StringComparison.OrdinalIgnoreCase);
                bool sameName = !string.IsNullOrEmpty(key) && key == B9CampusDestinationMerger.NormalizeName(item.buildingName);
                if (sameId || sameName)
                {
                    result.Add(item);
                }
            }

            return result;
        }

        /// <summary>Forgets the list and listeners (tests, and Play mode without a domain reload).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            Loaded.Clear();
            loadedAt = double.NegativeInfinity;
            loading = false;
            HasLoaded = false;
            Changed = null;
        }
    }
}
