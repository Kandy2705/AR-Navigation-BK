using System.Collections.Generic;
using ARNavB9V2.Data;
using ARNavB9V2.UI;
using UnityEngine;

namespace ARNavB9V2.Outdoor
{
    /// <summary>
    /// Puts the places of the campus management system into the running navigation scene: a runtime copy of the
    /// destination catalog (the authored asset is never changed), an anchor per new place, and a rebuilt picker.
    /// </summary>
    public static class B9CampusDestinationSync
    {
        private static string loggedOriginMismatch;
        private static string loggedNoCampusMatch;

        public static B9CampusDestinationMerger.Result Apply(
            B9OutdoorRouteController route,
            B9NavigationHud hud,
            IReadOnlyList<B9RemoteCampusPlace> places)
        {
            return Apply(route, hud, places, null);
        }

        /// <summary>
        /// As above, keeping only the places of the campus the outdoor map belongs to when the server sends
        /// <paramref name="campuses"/> (see <see cref="ResolveMapCampusId"/>).
        /// </summary>
        public static B9CampusDestinationMerger.Result Apply(
            B9OutdoorRouteController route,
            B9NavigationHud hud,
            IReadOnlyList<B9RemoteCampusPlace> places,
            IReadOnlyList<B9RemoteCampus> campuses)
        {
            if (route == null || route.OutdoorMap == null)
                return null;

            B9CampusDestinationCatalog authored = route.AuthoredCampusDestinations;
            B9OutdoorMapDefinition map = route.OutdoorMap;
            B9CampusDestinationMerger.Result result = B9CampusDestinationMerger.Merge(
                authored != null ? authored.Destinations : null,
                places,
                map.EntranceLatitude,
                map.EntranceLongitude,
                B9CampusDestinationMerger.DefaultMaxDistanceMeters,
                ResolveMapCampusId(campuses, map));

            var runtimeCatalog = ScriptableObject.CreateInstance<B9CampusDestinationCatalog>();
            runtimeCatalog.name = "CampusDestinations (campus map)";
            runtimeCatalog.hideFlags = HideFlags.DontSave;
            runtimeCatalog.SetDestinations(result.Destinations);

            route.ApplyRuntimeDestinations(runtimeCatalog, result.Added);
            if (hud != null)
                hud.ReplaceCampusDestinations(runtimeCatalog);
            return result;
        }

        /// <summary>
        /// Id of the managed campus whose origin is the outdoor map's origin (within
        /// <see cref="B9CampusMatcher.MatchToleranceMeters"/>); null when no campuses are sent or none matches, and
        /// places are then only checked by distance as before campuses existed. Positions always use the map's own
        /// origin, the one its NavMesh was baked with; a server origin more than
        /// <see cref="B9CampusMatcher.OriginMismatchWarningMeters"/> away is logged once.
        /// </summary>
        public static string ResolveMapCampusId(IReadOnlyList<B9RemoteCampus> campuses, B9OutdoorMapDefinition map)
        {
            if (campuses == null || campuses.Count == 0 || map == null)
                return null;

            B9GeoOrigin mapOrigin = map.Origin;
            if (!B9CampusMatcher.TryMatch(campuses, mapOrigin, out B9RemoteCampus campus, out double offset))
            {
                string key = map.MapId + "|" + campuses.Count;
                if (loggedNoCampusMatch != key)
                {
                    loggedNoCampusMatch = key;
                    Debug.LogWarning($"[B9CampusDestinationSync] None of the {campuses.Count} campuses has its origin "
                                     + $"within {B9CampusMatcher.MatchToleranceMeters:0} m of the {map.MapId} map origin "
                                     + $"{mapOrigin}; places are checked by distance only.");
                }
                return null;
            }

            if (offset > B9CampusMatcher.OriginMismatchWarningMeters)
            {
                string key = campus.Id + "|" + campus.Origin;
                if (loggedOriginMismatch != key)
                {
                    loggedOriginMismatch = key;
                    Debug.Log($"[B9CampusDestinationSync] Campus \"{campus.Name}\" ({campus.Id}) origin {campus.Origin} is "
                              + $"{offset:0.0} m from the {map.MapId} map origin {mapOrigin}; positions keep using the "
                              + "map origin, which the outdoor NavMesh was built with.");
                }
            }

            return campus.Id.Trim();
        }
    }
}
