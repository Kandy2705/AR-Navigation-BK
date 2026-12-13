using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARNavB9V2.Outdoor
{
    [DisallowMultipleComponent]
    public sealed class B9OutdoorDestinationAnchor : MonoBehaviour
    {
        /// <summary>One point the destination can be reached at (a gate), placed on the campus NavMesh.</summary>
        [Serializable]
        public sealed class TargetPoint
        {
            [SerializeField] private string name;
            [SerializeField] private double latitude;
            [SerializeField] private double longitude;
            [SerializeField] private Transform point;

            public TargetPoint(string label, double pointLatitude, double pointLongitude, Transform pointTransform)
            {
                name = label;
                latitude = pointLatitude;
                longitude = pointLongitude;
                point = pointTransform;
            }

            public string Name => name;
            public double Latitude => latitude;
            public double Longitude => longitude;
            public Transform Point => point;
        }

        [SerializeField] private string destinationId;
        [SerializeField] private string displayName;
        [SerializeField] private double latitude;
        [SerializeField] private double longitude;
        [SerializeField] private float arrivalRadiusMeters = 12f;
        [Tooltip("Alternative points (gates) of this destination; the route guides to the nearest. Empty: the anchor itself.")]
        [SerializeField] private List<TargetPoint> targetPoints = new List<TargetPoint>();

        public string DestinationId => destinationId;
        public string DisplayName => displayName;
        public double Latitude => latitude;
        public double Longitude => longitude;
        public float ArrivalRadiusMeters => arrivalRadiusMeters;
        public IReadOnlyList<TargetPoint> TargetPoints => targetPoints ??= new List<TargetPoint>();

        /// <summary>True when the route should choose among several points.</summary>
        public bool HasAlternativeTargets => targetPoints != null && targetPoints.Count > 1;

        public void Configure(
            string id,
            string label,
            double destinationLatitude,
            double destinationLongitude,
            float arrivalRadius)
        {
            destinationId = id;
            displayName = label;
            latitude = destinationLatitude;
            longitude = destinationLongitude;
            arrivalRadiusMeters = Mathf.Max(2f, arrivalRadius);
        }

        public void AddTargetPoint(string label, double pointLatitude, double pointLongitude, Transform point)
        {
            if (point == null)
                return;
            targetPoints ??= new List<TargetPoint>();
            targetPoints.Add(new TargetPoint(label, pointLatitude, pointLongitude, point));
        }
    }
}
