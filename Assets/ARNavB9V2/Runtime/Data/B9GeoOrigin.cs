using System;
using UnityEngine;

namespace ARNavB9V2.Data
{
    /// <summary>
    /// A WGS84 point used as the origin of a local East-North-Up frame (one campus). Holds the only copy of the
    /// ECEF/ENU math: <see cref="B9OutdoorMapDefinition"/> and campus matching both go through it.
    /// Unity X is East, Z is North, one unit is one metre.
    /// </summary>
    public readonly struct B9GeoOrigin
    {
        private const double Wgs84SemiMajorAxisMeters = 6378137.0d;
        private const double Wgs84Flattening = 1.0d / 298.257223563d;
        private const double Wgs84EccentricitySquared =
            Wgs84Flattening * (2.0d - Wgs84Flattening);

        public B9GeoOrigin(double latitude, double longitude, double altitude = 0d)
        {
            Latitude = latitude;
            Longitude = longitude;
            Altitude = altitude;
        }

        public double Latitude { get; }
        public double Longitude { get; }
        public double Altitude { get; }

        /// <summary>
        /// The horizontal ENU position of a point at the origin's altitude (outdoor navigation is 2D, so Y is zero).
        /// </summary>
        public Vector3 GpsToEnu(double latitude, double longitude)
        {
            GpsToEnu(latitude, longitude, Altitude, out double east, out double north, out _);
            return new Vector3((float)east, 0f, (float)north);
        }

        /// <summary>WGS84 geodetic -> ECEF -> local tangent ENU at this origin.</summary>
        public void GpsToEnu(
            double latitude,
            double longitude,
            double altitude,
            out double east,
            out double north,
            out double up)
        {
            GeodeticToEcef(Latitude, Longitude, Altitude, out double originX, out double originY, out double originZ);
            GeodeticToEcef(latitude, longitude, altitude, out double positionX, out double positionY, out double positionZ);

            double latitudeRadians = DegreesToRadians(Latitude);
            double longitudeRadians = DegreesToRadians(Longitude);
            double sinLatitude = Math.Sin(latitudeRadians);
            double cosLatitude = Math.Cos(latitudeRadians);
            double sinLongitude = Math.Sin(longitudeRadians);
            double cosLongitude = Math.Cos(longitudeRadians);
            double deltaX = positionX - originX;
            double deltaY = positionY - originY;
            double deltaZ = positionZ - originZ;

            east = -sinLongitude * deltaX + cosLongitude * deltaY;
            north = -sinLatitude * cosLongitude * deltaX
                    - sinLatitude * sinLongitude * deltaY
                    + cosLatitude * deltaZ;
            up = cosLatitude * cosLongitude * deltaX
                 + cosLatitude * sinLongitude * deltaY
                 + sinLatitude * deltaZ;
        }

        /// <summary>Local tangent ENU (Up zero) -> ECEF -> WGS84 latitude/longitude.</summary>
        public void EnuToGps(double east, double north, out double latitude, out double longitude)
        {
            GeodeticToEcef(Latitude, Longitude, Altitude, out double originX, out double originY, out double originZ);

            double latitudeRadians = DegreesToRadians(Latitude);
            double longitudeRadians = DegreesToRadians(Longitude);
            double sinLatitude = Math.Sin(latitudeRadians);
            double cosLatitude = Math.Cos(latitudeRadians);
            double sinLongitude = Math.Sin(longitudeRadians);
            double cosLongitude = Math.Cos(longitudeRadians);

            double positionX = originX - sinLongitude * east
                               - sinLatitude * cosLongitude * north;
            double positionY = originY + cosLongitude * east
                               - sinLatitude * sinLongitude * north;
            double positionZ = originZ + cosLatitude * north;
            EcefToGeodetic(positionX, positionY, positionZ, out latitude, out longitude);
        }

        /// <summary>Great-circle distance in metres between this origin and <paramref name="other"/> (altitude ignored).</summary>
        public double HorizontalDistanceMeters(B9GeoOrigin other)
        {
            return DistanceMeters(Latitude, Longitude, other.Latitude, other.Longitude);
        }

        /// <summary>Haversine distance in metres on a sphere of the WGS84 semi-major axis.</summary>
        public static double DistanceMeters(
            double latitudeA,
            double longitudeA,
            double latitudeB,
            double longitudeB)
        {
            double latA = DegreesToRadians(latitudeA);
            double latB = DegreesToRadians(latitudeB);
            double deltaLat = DegreesToRadians(latitudeB - latitudeA);
            double deltaLon = DegreesToRadians(longitudeB - longitudeA);
            double sinLat = Math.Sin(deltaLat * 0.5d);
            double sinLon = Math.Sin(deltaLon * 0.5d);
            double h = sinLat * sinLat + Math.Cos(latA) * Math.Cos(latB) * sinLon * sinLon;
            return Wgs84SemiMajorAxisMeters * 2.0d * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1.0d - h));
        }

        public override string ToString()
        {
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "({0:0.0000000}, {1:0.0000000}, {2:0.##} m)",
                Latitude,
                Longitude,
                Altitude);
        }

        private static void GeodeticToEcef(
            double latitudeDegrees,
            double longitudeDegrees,
            double altitudeMeters,
            out double x,
            out double y,
            out double z)
        {
            double latitudeRadians = DegreesToRadians(latitudeDegrees);
            double longitudeRadians = DegreesToRadians(longitudeDegrees);
            double sinLatitude = Math.Sin(latitudeRadians);
            double cosLatitude = Math.Cos(latitudeRadians);
            double sinLongitude = Math.Sin(longitudeRadians);
            double cosLongitude = Math.Cos(longitudeRadians);
            double primeVerticalRadius = Wgs84SemiMajorAxisMeters
                                         / Math.Sqrt(
                                             1.0d
                                             - Wgs84EccentricitySquared
                                             * sinLatitude
                                             * sinLatitude);

            x = (primeVerticalRadius + altitudeMeters) * cosLatitude * cosLongitude;
            y = (primeVerticalRadius + altitudeMeters) * cosLatitude * sinLongitude;
            z = (primeVerticalRadius * (1.0d - Wgs84EccentricitySquared) + altitudeMeters)
                * sinLatitude;
        }

        private static void EcefToGeodetic(
            double x,
            double y,
            double z,
            out double latitudeDegrees,
            out double longitudeDegrees)
        {
            double semiMinorAxis = Wgs84SemiMajorAxisMeters * (1.0d - Wgs84Flattening);
            double secondEccentricitySquared =
                (Wgs84SemiMajorAxisMeters * Wgs84SemiMajorAxisMeters
                 - semiMinorAxis * semiMinorAxis)
                / (semiMinorAxis * semiMinorAxis);
            double horizontalRadius = Math.Sqrt(x * x + y * y);
            double bowringAngle = Math.Atan2(
                z * Wgs84SemiMajorAxisMeters,
                horizontalRadius * semiMinorAxis);
            double sinAngle = Math.Sin(bowringAngle);
            double cosAngle = Math.Cos(bowringAngle);
            double latitudeRadians = Math.Atan2(
                z + secondEccentricitySquared * semiMinorAxis * sinAngle * sinAngle * sinAngle,
                horizontalRadius
                - Wgs84EccentricitySquared
                * Wgs84SemiMajorAxisMeters
                * cosAngle
                * cosAngle
                * cosAngle);

            latitudeDegrees = RadiansToDegrees(latitudeRadians);
            longitudeDegrees = RadiansToDegrees(Math.Atan2(y, x));
        }

        private static double DegreesToRadians(double degrees)
        {
            return degrees * Math.PI / 180.0d;
        }

        private static double RadiansToDegrees(double radians)
        {
            return radians * 180.0d / Math.PI;
        }
    }
}
