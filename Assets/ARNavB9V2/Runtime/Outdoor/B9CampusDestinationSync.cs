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
        public static B9CampusDestinationMerger.Result Apply(
            B9OutdoorRouteController route,
            B9NavigationHud hud,
            IReadOnlyList<B9RemoteCampusPlace> places)
        {
            if (route == null || route.OutdoorMap == null)
                return null;

            B9CampusDestinationCatalog authored = route.AuthoredCampusDestinations;
            B9OutdoorMapDefinition map = route.OutdoorMap;
            B9CampusDestinationMerger.Result result = B9CampusDestinationMerger.Merge(
                authored != null ? authored.Destinations : null,
                places,
                map.EntranceLatitude,
                map.EntranceLongitude);

            var runtimeCatalog = ScriptableObject.CreateInstance<B9CampusDestinationCatalog>();
            runtimeCatalog.name = "CampusDestinations (campus map)";
            runtimeCatalog.hideFlags = HideFlags.DontSave;
            runtimeCatalog.SetDestinations(result.Destinations);

            route.ApplyRuntimeDestinations(runtimeCatalog, result.Added);
            if (hud != null)
                hud.ReplaceCampusDestinations(runtimeCatalog);
            return result;
        }
    }
}
