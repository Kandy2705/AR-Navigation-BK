using System;
using System.Collections.Generic;

namespace ARNavB9V2.Data
{
    /// <summary>A campus defined on the admin page (campuses[] of GET /campus/map), each with its own ENU origin.</summary>
    public readonly struct B9RemoteCampus
    {
        public B9RemoteCampus(
            string id,
            string name,
            double originLatitude,
            double originLongitude,
            double originAltitude = 0d,
            double radiusMeters = 0d,
            string address = null,
            int buildingCount = 0)
        {
            Id = id;
            Name = name;
            Address = address;
            OriginLatitude = originLatitude;
            OriginLongitude = originLongitude;
            OriginAltitude = originAltitude;
            RadiusMeters = radiusMeters;
            BuildingCount = buildingCount;
        }

        public string Id { get; }
        public string Name { get; }
        public string Address { get; }
        public double OriginLatitude { get; }
        public double OriginLongitude { get; }
        public double OriginAltitude { get; }
        public double RadiusMeters { get; }
        public int BuildingCount { get; }

        public B9GeoOrigin Origin => new B9GeoOrigin(OriginLatitude, OriginLongitude, OriginAltitude);
    }

    /// <summary>What GET /campus/map returns: the campuses (may be empty in older responses) and the buildings.</summary>
    public sealed class B9RemoteCampusMap
    {
        public B9RemoteCampusMap(IReadOnlyList<B9RemoteCampus> campuses, IReadOnlyList<B9RemoteCampusPlace> places)
        {
            Campuses = campuses ?? Array.Empty<B9RemoteCampus>();
            Places = places ?? Array.Empty<B9RemoteCampusPlace>();
        }

        public IReadOnlyList<B9RemoteCampus> Campuses { get; }
        public IReadOnlyList<B9RemoteCampusPlace> Places { get; }
    }

    /// <summary>
    /// Finds which managed campus the app's outdoor map belongs to. The app has one baked NavMesh map, built with
    /// the origin of <see cref="B9OutdoorMapDefinition"/>; the campus whose origin is (almost) that point is the one
    /// whose buildings can be navigated. Pure, so EditMode tests check every rule.
    /// </summary>
    public static class B9CampusMatcher
    {
        /// <summary>A campus origin this close to the map origin is the map's campus.</summary>
        public const double MatchToleranceMeters = 10d;

        /// <summary>Origins further apart than this are reported: positions must use the origin the map was built with.</summary>
        public const double OriginMismatchWarningMeters = 1d;

        /// <summary>
        /// The campus nearest to <paramref name="mapOrigin"/> within <paramref name="toleranceMeters"/>; false when
        /// there are no campuses or none is close enough.
        /// </summary>
        public static bool TryMatch(
            IReadOnlyList<B9RemoteCampus> campuses,
            B9GeoOrigin mapOrigin,
            out B9RemoteCampus campus,
            out double originOffsetMeters,
            double toleranceMeters = MatchToleranceMeters)
        {
            campus = default;
            originOffsetMeters = double.PositiveInfinity;
            if (campuses == null)
                return false;

            bool found = false;
            foreach (B9RemoteCampus candidate in campuses)
            {
                if (string.IsNullOrWhiteSpace(candidate.Id)
                    || double.IsNaN(candidate.OriginLatitude)
                    || double.IsNaN(candidate.OriginLongitude)
                    || Math.Abs(candidate.OriginLatitude) > 90d
                    || Math.Abs(candidate.OriginLongitude) > 180d)
                    continue;

                double offset = mapOrigin.HorizontalDistanceMeters(candidate.Origin);
                if (offset <= toleranceMeters && offset < originOffsetMeters)
                {
                    campus = candidate;
                    originOffsetMeters = offset;
                    found = true;
                }
            }

            if (!found)
                originOffsetMeters = double.PositiveInfinity;
            return found;
        }
    }
}
