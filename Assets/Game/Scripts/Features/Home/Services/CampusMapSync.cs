using System.Collections.Generic;
using ARNavB9V2.Data;
using ARNavB9V2.Outdoor;
using ARNavB9V2.UI;
using UnityEngine;

namespace Game.Features.Home
{
    /// <summary>
    /// When the navigation scene is up inside the app shell, loads the campus map from the backend and adds the
    /// places managed on the admin page to the outdoor destinations. Without network the authored list stays.
    /// </summary>
    public static class CampusMapSync
    {
        public static void Run(CampusMapApi api = null)
        {
            // Upcoming events are shown in the place popup next to the campus map's descriptions.
            Game.Features.Events.CampusEventCache.Refresh();
            (api ?? new CampusMapApi()).LoadMap(
                map => Apply(map),
                error => Debug.LogWarning("[CampusMapSync] Campus map not loaded, keeping the built-in destinations: " + error));
        }

        /// <summary>Applies <paramref name="places"/> to the loaded navigation scene; null when it is not loaded.</summary>
        public static B9CampusDestinationMerger.Result Apply(IReadOnlyList<B9RemoteCampusPlace> places)
        {
            return Apply(places, null);
        }

        /// <summary>
        /// Applies the campus map: only the buildings of the campus the outdoor map belongs to become destinations
        /// when the server sends campuses; null when the navigation scene is not loaded.
        /// </summary>
        public static B9CampusDestinationMerger.Result Apply(B9RemoteCampusMap map)
        {
            return Apply(map?.Places, map?.Campuses);
        }

        private static B9CampusDestinationMerger.Result Apply(
            IReadOnlyList<B9RemoteCampusPlace> places,
            IReadOnlyList<B9RemoteCampus> campuses)
        {
            CampusPlaceInfo.Update(places);
            var route = Object.FindFirstObjectByType<B9OutdoorRouteController>(FindObjectsInactive.Include);
            var hud = Object.FindFirstObjectByType<B9NavigationHud>(FindObjectsInactive.Include);
            B9CampusDestinationMerger.Result result = B9CampusDestinationSync.Apply(route, hud, places, campuses);
            if (result == null)
            {
                Debug.LogWarning("[CampusMapSync] No outdoor route controller in the loaded scenes.");
                return null;
            }

            var names = new List<string>();
            foreach (B9CampusDestinationCatalog.Destination destination in result.Added)
            {
                names.Add(destination.DisplayName);
            }

            Debug.Log($"[CampusMapSync] {places?.Count ?? 0} places from the campus map: added [{string.Join(", ", names)}], "
                      + $"{result.AlreadyAuthored} already built in, {result.WithoutCoordinates} without coordinates, "
                      + $"{result.OffCampus} off campus ({result.OtherCampus} on other campuses).");
            return result;
        }
    }
}
