using System;
using System.Collections.Generic;

namespace ARNavB9V2.Data
{
    /// <summary>An entrance (gate) of a managed building (building.entrances[] of GET /campus/map).</summary>
    public readonly struct B9RemoteCampusEntrance
    {
        public B9RemoteCampusEntrance(
            string id,
            string name,
            double? latitude,
            double? longitude,
            bool isPrimary = false,
            int sortOrder = 0)
        {
            Id = id;
            Name = name;
            Latitude = latitude;
            Longitude = longitude;
            IsPrimary = isPrimary;
            SortOrder = sortOrder;
        }

        public string Id { get; }
        public string Name { get; }
        public double? Latitude { get; }
        public double? Longitude { get; }
        public bool IsPrimary { get; }
        public int SortOrder { get; }
    }

    /// <summary>A place the campus management system knows about (one building of GET /campus/map).</summary>
    public readonly struct B9RemoteCampusPlace
    {
        private readonly IReadOnlyList<B9RemoteCampusEntrance> entrances;

        public B9RemoteCampusPlace(string id, string name, double? latitude, double? longitude, string description = null)
            : this(id, name, latitude, longitude, description, null, null)
        {
        }

        public B9RemoteCampusPlace(
            string id,
            string name,
            double? latitude,
            double? longitude,
            string description,
            string campusId,
            IReadOnlyList<B9RemoteCampusEntrance> entrances)
        {
            Id = id;
            Name = name;
            Latitude = latitude;
            Longitude = longitude;
            Description = description;
            CampusId = campusId;
            this.entrances = entrances;
        }

        public string Id { get; }
        public string Name { get; }
        public double? Latitude { get; }
        public double? Longitude { get; }

        /// <summary>The "Mô tả" field of the admin page: introduction and history of the place.</summary>
        public string Description { get; }

        /// <summary>Campus the building belongs to; empty in responses from before campuses existed.</summary>
        public string CampusId { get; }

        /// <summary>The building's gates; empty when none are defined (the building's own point is used).</summary>
        public IReadOnlyList<B9RemoteCampusEntrance> Entrances =>
            entrances ?? Array.Empty<B9RemoteCampusEntrance>();
    }

    /// <summary>
    /// Joins the destinations authored in Unity (surveyed entrances, indoor maps) with the places managed on the
    /// admin page. Authored destinations always win; a managed place becomes an outdoor destination only when it is
    /// new, has coordinates and lies on the campus. Pure, so EditMode tests check every rule.
    /// </summary>
    public static class B9CampusDestinationMerger
    {
        /// <summary>Prefix of the ids given to managed places, so they never collide with authored ids (B9, B10…).</summary>
        public const string RemoteIdPrefix = "CM-";

        /// <summary>Places farther than this from the B9 entrance are treated as bad data, not as campus places.</summary>
        public const double DefaultMaxDistanceMeters = 1000d;

        public const float RemoteArrivalRadiusMeters = 12f;

        public sealed class Result
        {
            /// <summary>Authored destinations first (unchanged order), then the added places by name.</summary>
            public List<B9CampusDestinationCatalog.Destination> Destinations { get; } =
                new List<B9CampusDestinationCatalog.Destination>();

            public List<B9CampusDestinationCatalog.Destination> Added { get; } =
                new List<B9CampusDestinationCatalog.Destination>();

            /// <summary>Managed places already authored in Unity (matched by name).</summary>
            public int AlreadyAuthored { get; internal set; }

            /// <summary>Managed places without usable coordinates: listed on the admin page, not navigable yet.</summary>
            public int WithoutCoordinates { get; internal set; }

            /// <summary>Managed places whose coordinates are far off campus, or that belong to another campus.</summary>
            public int OffCampus { get; internal set; }

            /// <summary>Of <see cref="OffCampus"/>: places the server assigns to a campus other than the map's.</summary>
            public int OtherCampus { get; internal set; }
        }

        public static Result Merge(
            IReadOnlyList<B9CampusDestinationCatalog.Destination> authored,
            IReadOnlyList<B9RemoteCampusPlace> remote,
            double campusLatitude,
            double campusLongitude,
            double maxDistanceMeters = DefaultMaxDistanceMeters)
        {
            return Merge(authored, remote, campusLatitude, campusLongitude, maxDistanceMeters, null);
        }

        /// <summary>
        /// As above; when <paramref name="mapCampusId"/> is given, places assigned to another campus are left out
        /// (counted in <see cref="Result.OffCampus"/> and <see cref="Result.OtherCampus"/>). Places without a campus
        /// id (older responses) are only checked by distance.
        /// </summary>
        public static Result Merge(
            IReadOnlyList<B9CampusDestinationCatalog.Destination> authored,
            IReadOnlyList<B9RemoteCampusPlace> remote,
            double campusLatitude,
            double campusLongitude,
            double maxDistanceMeters,
            string mapCampusId)
        {
            var result = new Result();
            var knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (authored != null)
            {
                foreach (B9CampusDestinationCatalog.Destination destination in authored)
                {
                    if (destination == null)
                        continue;
                    result.Destinations.Add(destination);
                    knownNames.Add(NormalizeName(destination.Id));
                    knownNames.Add(NormalizeName(destination.DisplayName));
                }
            }

            if (remote == null)
                return result;

            var added = new List<B9CampusDestinationCatalog.Destination>();
            var addedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (B9RemoteCampusPlace place in remote)
            {
                string name = place.Name?.Trim();
                string key = NormalizeName(name);
                if (string.IsNullOrEmpty(key))
                    continue;

                if (knownNames.Contains(key))
                {
                    result.AlreadyAuthored++;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(mapCampusId)
                    && !string.IsNullOrWhiteSpace(place.CampusId)
                    && !string.Equals(place.CampusId.Trim(), mapCampusId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    // Another campus: its coordinates belong to a different ENU origin and NavMesh.
                    result.OtherCampus++;
                    result.OffCampus++;
                    continue;
                }

                List<B9CampusDestinationCatalog.TargetPoint> points = TargetPoints(place);
                if (points.Count == 0)
                {
                    result.WithoutCoordinates++;
                    continue;
                }

                // A place is on campus when any of its points is; points far off (bad data) are dropped.
                points.RemoveAll(point => B9OutdoorMapDefinition.DistanceMeters(
                                              campusLatitude, campusLongitude, point.Latitude, point.Longitude)
                                          > maxDistanceMeters);
                if (points.Count == 0)
                {
                    result.OffCampus++;
                    continue;
                }

                if (!addedNames.Add(key))
                    continue;

                string id = RemoteIdPrefix + (string.IsNullOrWhiteSpace(place.Id) ? name : place.Id.Trim());
                added.Add(points.Count > 1
                    ? new B9CampusDestinationCatalog.Destination(
                        id, name, points, false, RemoteArrivalRadiusMeters)
                    : new B9CampusDestinationCatalog.Destination(
                        id, name, points[0].Latitude, points[0].Longitude, false, RemoteArrivalRadiusMeters));
            }

            added.Sort((left, right) => string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase));
            result.Added.AddRange(added);
            result.Destinations.AddRange(added);
            return result;
        }

        /// <summary>"Tòa B9", "tòa b9 " and "B9" name the same building.</summary>
        public static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            string trimmed = name.Trim();
            const string buildingWord = "Tòa ";
            if (trimmed.StartsWith(buildingWord, StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(buildingWord.Length).Trim();
            return trimmed.ToUpperInvariant();
        }

        /// <summary>
        /// The points a place can be reached at: its located entrances (primary first, then by sort order), or the
        /// building's own point when it has none. Empty when nothing is located.
        /// </summary>
        public static List<B9CampusDestinationCatalog.TargetPoint> TargetPoints(B9RemoteCampusPlace place)
        {
            var located = new List<B9RemoteCampusEntrance>();
            foreach (B9RemoteCampusEntrance entrance in place.Entrances)
            {
                if (HasUsableCoordinates(entrance.Latitude, entrance.Longitude))
                    located.Add(entrance);
            }

            var points = new List<B9CampusDestinationCatalog.TargetPoint>(Math.Max(1, located.Count));
            if (located.Count > 0)
            {
                // Stable: entrances with the same rank keep the server's order.
                var ordered = new List<KeyValuePair<int, B9RemoteCampusEntrance>>(located.Count);
                for (int i = 0; i < located.Count; i++)
                    ordered.Add(new KeyValuePair<int, B9RemoteCampusEntrance>(i, located[i]));
                ordered.Sort((left, right) =>
                {
                    int primary = right.Value.IsPrimary.CompareTo(left.Value.IsPrimary);
                    if (primary != 0)
                        return primary;
                    int sort = left.Value.SortOrder.CompareTo(right.Value.SortOrder);
                    return sort != 0 ? sort : left.Key.CompareTo(right.Key);
                });

                foreach (KeyValuePair<int, B9RemoteCampusEntrance> pair in ordered)
                {
                    B9RemoteCampusEntrance entrance = pair.Value;
                    points.Add(new B9CampusDestinationCatalog.TargetPoint(
                        entrance.Name?.Trim(),
                        entrance.Latitude.Value,
                        entrance.Longitude.Value,
                        entrance.IsPrimary));
                }
                return points;
            }

            if (HasUsableCoordinates(place.Latitude, place.Longitude))
            {
                points.Add(new B9CampusDestinationCatalog.TargetPoint(
                    null, place.Latitude.Value, place.Longitude.Value, true));
            }
            return points;
        }

        private static bool HasUsableCoordinates(double? latitudeValue, double? longitudeValue)
        {
            if (!latitudeValue.HasValue || !longitudeValue.HasValue)
                return false;

            double latitude = latitudeValue.Value;
            double longitude = longitudeValue.Value;
            return !double.IsNaN(latitude) && !double.IsNaN(longitude)
                   && Math.Abs(latitude) <= 90d && Math.Abs(longitude) <= 180d
                   && !(latitude == 0d && longitude == 0d);
        }
    }
}
