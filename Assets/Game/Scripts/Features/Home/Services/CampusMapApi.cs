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
                    List<B9RemoteCampusPlace> places = CampusMapResponseParser.Parse(response.Text);
                    if (places != null)
                    {
                        onSuccess?.Invoke(places);
                    }
                    else
                    {
                        onError?.Invoke("Campus map response could not be read.");
                    }
                })
                .Catch(error => onError?.Invoke(error.Message));
        }
    }

    /// <summary>Reads the {success, data: {buildings: [...]}} envelope of campus/map.</summary>
    public static class CampusMapResponseParser
    {
        /// <summary>JsonUtility cannot read null into a double; buildings without coordinates send null.</summary>
        private const double Missing = -999d;

        private static readonly Regex NullCoordinate =
            new Regex("\"(latitude|longitude)\"\\s*:\\s*null", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public MapData data;
        }

        [Serializable]
        private sealed class MapData
        {
            public List<BuildingData> buildings;
        }

        [Serializable]
        private sealed class BuildingData
        {
            public string id;
            public string name;
            public string content;
            public double latitude;
            public double longitude;
        }

        /// <summary>The buildings of the response, or null when it is not a successful campus map.</summary>
        public static List<B9RemoteCampusPlace> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            Envelope envelope;
            try
            {
                string readable = NullCoordinate.Replace(json, match => "\"" + match.Groups[1].Value + "\":" + Missing.ToString(System.Globalization.CultureInfo.InvariantCulture));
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

            var places = new List<B9RemoteCampusPlace>();
            if (envelope.data.buildings == null)
            {
                return places;
            }

            foreach (BuildingData building in envelope.data.buildings)
            {
                if (building == null)
                {
                    continue;
                }

                bool located = building.latitude != Missing && building.longitude != Missing;
                places.Add(new B9RemoteCampusPlace(
                    building.id,
                    building.name,
                    located ? building.latitude : (double?)null,
                    located ? building.longitude : (double?)null,
                    building.content));
            }

            return places;
        }
    }
}
