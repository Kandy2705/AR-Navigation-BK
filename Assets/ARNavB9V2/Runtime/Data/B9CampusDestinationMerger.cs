using System;
using System.Collections.Generic;

namespace ARNavB9V2.Data
{
    /// <summary>A place the campus management system knows about (one building of GET /campus/map).</summary>
    public readonly struct B9RemoteCampusPlace
    {
        public B9RemoteCampusPlace(string id, string name, double? latitude, double? longitude, string description = null)
        {
            Id = id;
            Name = name;
            Latitude = latitude;
            Longitude = longitude;
            Description = description;
        }

        public string Id { get; }
        public string Name { get; }
        public double? Latitude { get; }
        public double? Longitude { get; }

        /// <summary>The "Mô tả" field of the admin page: introduction and history of the place.</summary>
        public string Description { get; }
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

            /// <summary>Managed places whose coordinates are far off campus.</summary>
            public int OffCampus { get; internal set; }
        }

        public static Result Merge(
            IReadOnlyList<B9CampusDestinationCatalog.Destination> authored,
            IReadOnlyList<B9RemoteCampusPlace> remote,
            double campusLatitude,
            double campusLongitude,
            double maxDistanceMeters = DefaultMaxDistanceMeters)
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

                if (!HasUsableCoordinates(place))
                {
                    result.WithoutCoordinates++;
                    continue;
                }

                double latitude = place.Latitude.Value;
                double longitude = place.Longitude.Value;
                if (B9OutdoorMapDefinition.DistanceMeters(campusLatitude, campusLongitude, latitude, longitude)
                    > maxDistanceMeters)
                {
                    result.OffCampus++;
                    continue;
                }

                if (!addedNames.Add(key))
                    continue;

                string id = RemoteIdPrefix + (string.IsNullOrWhiteSpace(place.Id) ? name : place.Id.Trim());
                added.Add(new B9CampusDestinationCatalog.Destination(
                    id, name, latitude, longitude, false, RemoteArrivalRadiusMeters));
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

        private static bool HasUsableCoordinates(B9RemoteCampusPlace place)
        {
            if (!place.Latitude.HasValue || !place.Longitude.HasValue)
                return false;

            double latitude = place.Latitude.Value;
            double longitude = place.Longitude.Value;
            return !double.IsNaN(latitude) && !double.IsNaN(longitude)
                   && Math.Abs(latitude) <= 90d && Math.Abs(longitude) <= 180d
                   && !(latitude == 0d && longitude == 0d);
        }
    }
}
