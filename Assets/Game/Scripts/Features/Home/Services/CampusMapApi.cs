using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ARNavB9V2.Data;
using Proyecto26;
using UnityEngine;

namespace Game.Features.Home
{
    /// <summary>GET campus/map: the buildings managed on the admin page, read with the signed-in user's token.</summary>
    public sealed class CampusMapApi
    {
        public const string Endpoint = AppConst.BASE_API + "/campus/map";
        private const string AccessTokenKey = "ACCESS_TOKEN";

        public void Load(Action<IReadOnlyList<B9RemoteCampusPlace>> onSuccess, Action<string> onError)
        {
            LoadMap(map => onSuccess?.Invoke(map.Places), onError);
        }

        /// <summary>The whole campus map: the campuses (empty from older servers) and the buildings.</summary>
        public void LoadMap(Action<B9RemoteCampusMap> onSuccess, Action<string> onError)
        {
            string token = PlayerPrefs.GetString(AccessTokenKey, string.Empty);
            if (string.IsNullOrEmpty(token))
            {
                onError?.Invoke("Not signed in.");
                return;
            }

            var request = new RequestHelper
            {
                Uri = Endpoint,
                Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
                Timeout = 15,
            };
            RestClient.Get(request)
                .Then(response =>
                {
                    B9RemoteCampusMap map = CampusMapResponseParser.ParseMap(response.Text);
                    if (map != null)
                    {
                        onSuccess?.Invoke(map);
                    }
                    else
                    {
                        onError?.Invoke("Campus map response could not be read.");
                    }
                })
                .Catch(error => onError?.Invoke(error.Message));
        }
    }

    /// <summary>
    /// Reads the {success, data: {campuses: [...], buildings: [...]}} envelope of campus/map. Each building may carry
    /// campusId and entrances: [...]; responses from before campuses and entrances existed read as none of either.
    /// </summary>
    public static class CampusMapResponseParser
    {
        /// <summary>JsonUtility cannot read null into a double; buildings without coordinates send null.</summary>
        private const double Missing = -999d;

        private static readonly Regex NullCoordinate =
            new Regex("\"(latitude|longitude|originLatitude|originLongitude)\"\\s*:\\s*null", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Other numbers and flags a server may send as null; read as 0 / false.</summary>
        private static readonly Regex NullNumber =
            new Regex("\"(originAltitude|radiusMeters|buildingCount|sortOrder)\"\\s*:\\s*null", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NullFlag =
            new Regex("\"(isPrimary)\"\\s*:\\s*null", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public MapData data;
        }

        [Serializable]
        private sealed class MapData
        {
            public List<CampusData> campuses;
            public List<BuildingData> buildings;
        }

        [Serializable]
        private sealed class CampusData
        {
            public string id;
            public string name;
            public string address;
            public double originLatitude = Missing;
            public double originLongitude = Missing;
            public double originAltitude;
            public double radiusMeters;
            public int buildingCount;
        }

        [Serializable]
        private sealed class BuildingData
        {
            public string id;
            public string name;
            public string content;
            public string campusId;
            public double latitude = Missing;
            public double longitude = Missing;
            public List<EntranceData> entrances;
        }

        [Serializable]
        private sealed class EntranceData
        {
            public string id;
            public string buildingId;
            public string name;
            public double latitude = Missing;
            public double longitude = Missing;
            public bool isPrimary;
            public int sortOrder;
        }

        /// <summary>The buildings of the response, or null when it is not a successful campus map.</summary>
        public static List<B9RemoteCampusPlace> Parse(string json)
        {
            B9RemoteCampusMap map = ParseMap(json);
            return map != null ? new List<B9RemoteCampusPlace>(map.Places) : null;
        }

        /// <summary>The campuses and buildings of the response, or null when it is not a successful campus map.</summary>
        public static B9RemoteCampusMap ParseMap(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            Envelope envelope;
            try
            {
                string missing = Missing.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string readable = NullCoordinate.Replace(json, match => "\"" + match.Groups[1].Value + "\":" + missing);
                readable = NullNumber.Replace(readable, match => "\"" + match.Groups[1].Value + "\":0");
                readable = NullFlag.Replace(readable, match => "\"" + match.Groups[1].Value + "\":false");
                envelope = JsonUtility.FromJson<Envelope>(readable);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (envelope == null || !envelope.success || envelope.data == null)
            {
                return null;
            }

            var campuses = new List<B9RemoteCampus>();
            if (envelope.data.campuses != null)
            {
                foreach (CampusData campus in envelope.data.campuses)
                {
                    if (campus == null || string.IsNullOrWhiteSpace(campus.id)
                        || campus.originLatitude == Missing || campus.originLongitude == Missing)
                    {
                        continue;
                    }

                    campuses.Add(new B9RemoteCampus(
                        campus.id,
                        campus.name,
                        campus.originLatitude,
                        campus.originLongitude,
                        campus.originAltitude,
                        campus.radiusMeters,
                        campus.address,
                        campus.buildingCount));
                }
            }

            var places = new List<B9RemoteCampusPlace>();
            if (envelope.data.buildings != null)
            {
                foreach (BuildingData building in envelope.data.buildings)
                {
                    if (building == null)
                    {
                        continue;
                    }

                    var entrances = new List<B9RemoteCampusEntrance>();
                    if (building.entrances != null)
                    {
                        foreach (EntranceData entrance in building.entrances)
                        {
                            if (entrance == null)
                            {
                                continue;
                            }

                            bool entranceLocated = entrance.latitude != Missing && entrance.longitude != Missing;
                            entrances.Add(new B9RemoteCampusEntrance(
                                entrance.id,
                                entrance.name,
                                entranceLocated ? entrance.latitude : (double?)null,
                                entranceLocated ? entrance.longitude : (double?)null,
                                entrance.isPrimary,
                                entrance.sortOrder));
                        }
                    }

                    bool located = building.latitude != Missing && building.longitude != Missing;
                    places.Add(new B9RemoteCampusPlace(
                        building.id,
                        building.name,
                        located ? building.latitude : (double?)null,
                        located ? building.longitude : (double?)null,
                        building.content,
                        string.IsNullOrWhiteSpace(building.campusId) ? null : building.campusId.Trim(),
                        entrances));
                }
            }

            return new B9RemoteCampusMap(campuses, places);
        }
    }
}
