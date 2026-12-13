using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARNavB9V2.Data
{
    [CreateAssetMenu(
        fileName = "B9CampusDestinationCatalog",
        menuName = "AR Navigation V2/Campus Destination Catalog")]
    public sealed class B9CampusDestinationCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Destination
        {
            [SerializeField] private string id;
            [SerializeField] private string displayName;
            [SerializeField] private double latitude;
            [SerializeField] private double longitude;
            [SerializeField] private bool indoorNavigationAvailable;
            [SerializeField, Min(2f)] private float arrivalRadiusMeters = 12f;

            public string Id => id;
            public string DisplayName => displayName;
            public double Latitude => latitude;
            public double Longitude => longitude;
            public bool IndoorNavigationAvailable => indoorNavigationAvailable;
            public float ArrivalRadiusMeters => arrivalRadiusMeters;

            /// <summary>
            /// Alternative points the user may be guided to (the entrances of a building, primary first); empty for
            /// a single-point destination. Runtime only: authored destinations keep their one surveyed point.
            /// </summary>
            [NonSerialized] private List<TargetPoint> targetPoints;

            public IReadOnlyList<TargetPoint> TargetPoints =>
                (IReadOnlyList<TargetPoint>)targetPoints ?? Array.Empty<TargetPoint>();

            /// <summary>True when the route should pick the nearest of several points.</summary>
            public bool HasAlternativeTargets => targetPoints != null && targetPoints.Count > 1;

            public Destination(
                string destinationId,
                string label,
                double destinationLatitude,
                double destinationLongitude,
                bool hasIndoorNavigation,
                float arrivalRadius)
            {
                id = destinationId;
                displayName = label;
                latitude = destinationLatitude;
                longitude = destinationLongitude;
                indoorNavigationAvailable = hasIndoorNavigation;
                arrivalRadiusMeters = Mathf.Max(2f, arrivalRadius);
            }

            /// <summary>
            /// A destination with several target points; <see cref="Latitude"/>/<see cref="Longitude"/> are the
            /// first point's (put the primary entrance first).
            /// </summary>
            public Destination(
                string destinationId,
                string label,
                IReadOnlyList<TargetPoint> points,
                bool hasIndoorNavigation,
                float arrivalRadius)
                : this(
                    destinationId,
                    label,
                    points != null && points.Count > 0 ? points[0].Latitude : 0d,
                    points != null && points.Count > 0 ? points[0].Longitude : 0d,
                    hasIndoorNavigation,
                    arrivalRadius)
            {
                if (points != null && points.Count > 0)
                    targetPoints = new List<TargetPoint>(points);
            }
        }

        /// <summary>One point a destination can be reached at, e.g. a gate of a building.</summary>
        public readonly struct TargetPoint
        {
            public TargetPoint(string name, double latitude, double longitude, bool isPrimary = false)
            {
                Name = name;
                Latitude = latitude;
                Longitude = longitude;
                IsPrimary = isPrimary;
            }

            public string Name { get; }
            public double Latitude { get; }
            public double Longitude { get; }
            public bool IsPrimary { get; }
        }

        [SerializeField] private List<Destination> destinations = new List<Destination>();

        public IReadOnlyList<Destination> Destinations => destinations;

        public void SetDestinations(IReadOnlyList<Destination> values)
        {
            destinations = values != null
                ? new List<Destination>(values)
                : new List<Destination>();
        }

        public bool TryGet(string id, out Destination destination)
        {
            destination = null;
            if (string.IsNullOrWhiteSpace(id))
                return false;

            for (int i = 0; i < destinations.Count; i++)
            {
                Destination candidate = destinations[i];
                if (candidate != null && string.Equals(
                        candidate.Id,
                        id.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    destination = candidate;
                    return true;
                }
            }
            return false;
        }
    }
}
