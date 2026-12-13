using System;
using UnityEngine;

namespace ARNavB9V2.Data
{
    /// <summary>
    /// Calibrated coordinate definition for the SchoolGround outdoor map.
    /// World X is East, world Z is North, and one Unity unit is one metre.
    /// </summary>
    [CreateAssetMenu(fileName = "B9OutdoorMapDefinition", menuName = "AR Navigation V2/B9 Outdoor Map Definition")]
    public sealed class B9OutdoorMapDefinition : ScriptableObject
    {
        [SerializeField] private string mapId = "SchoolGround";
        [SerializeField] private double originLatitude;
        [SerializeField] private double originLongitude;
        [SerializeField] private double entranceLatitude;
        [SerializeField] private double entranceLongitude;
        [SerializeField] private Vector3 entranceCampusPosition;
        [SerializeField] private Vector3 schoolGroundBoundsCenter;
        [SerializeField] private Vector3 schoolGroundBoundsSize;
        [SerializeField] private Vector3 editorMockStartCampusPosition;
        [Min(1f)] [SerializeField] private float arrivalRadiusMeters = 15f;

        public string MapId => mapId;
        public double OriginLatitude => originLatitude;
        public double OriginLongitude => originLongitude;
        public double EntranceLatitude => entranceLatitude;
        public double EntranceLongitude => entranceLongitude;
        public Vector3 EntranceCampusPosition => entranceCampusPosition;
        public Bounds SchoolGroundBounds => new Bounds(schoolGroundBoundsCenter, schoolGroundBoundsSize);
        public Vector3 EditorMockStartCampusPosition => editorMockStartCampusPosition;
        public float ArrivalRadiusMeters => arrivalRadiusMeters;

        public void Configure(
            double mapOriginLatitude,
            double mapOriginLongitude,
            Vector3 entrancePosition,
            Bounds mapBounds,
            Vector3 mockStart,
            float arrivalRadius)
        {
            mapId = "SchoolGround";
            originLatitude = mapOriginLatitude;
            originLongitude = mapOriginLongitude;
            entranceCampusPosition = entrancePosition;
            CampusToGps(entrancePosition, out entranceLatitude, out entranceLongitude);
            schoolGroundBoundsCenter = mapBounds.center;
            schoolGroundBoundsSize = mapBounds.size;
            editorMockStartCampusPosition = mockStart;
            arrivalRadiusMeters = Mathf.Max(1f, arrivalRadius);
        }

        /// <summary>
        /// The ENU origin this map (and its baked NavMesh) was built with. Altitude is zero: outdoor navigation is 2D.
        /// </summary>
        public B9GeoOrigin Origin => new B9GeoOrigin(originLatitude, originLongitude, 0d);

        public Vector3 GpsToCampus(double latitude, double longitude)
        {
            // WGS84 ECEF -> local tangent ENU. Unity X is East and Z is North.
            return Origin.GpsToEnu(latitude, longitude);
        }

        public void CampusToGps(Vector3 campusPosition, out double latitude, out double longitude)
        {
            // Local tangent ENU -> WGS84 ECEF. Outdoor navigation is 2D, so Up is zero.
            Origin.EnuToGps(campusPosition.x, campusPosition.z, out latitude, out longitude);
        }

        public static double DistanceMeters(
            double latitudeA,
            double longitudeA,
            double latitudeB,
            double longitudeB)
        {
            return B9GeoOrigin.DistanceMeters(latitudeA, longitudeA, latitudeB, longitudeB);
        }
    }
}
