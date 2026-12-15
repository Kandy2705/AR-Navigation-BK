using System;
using System.Collections.Generic;
using System.Text;
using Game.Features.Auth;
using Proyecto26;
using UnityEngine;

namespace Game.Foundation.Net
{
    /// <summary>
    /// Requests to the endpoints that also serve guests (campus map, logs, feedback, events, guest chat): the signed-in
    /// user's bearer token when there is one, otherwise the install's guest id in X-Guest-Id.
    /// </summary>
    public static class BackendRequest
    {
        public const int TimeoutSeconds = 15;

        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public string message;
        }

        public static Dictionary<string, string> Headers()
        {
            var headers = new Dictionary<string, string>();
            string token = AppSession.AccessToken;
            if (!string.IsNullOrEmpty(token))
            {
                headers["Authorization"] = "Bearer " + token;
            }
            else
            {
                headers[AppSession.GuestIdHeader] = AppSession.GuestId;
            }

            return headers;
        }

        public static RequestHelper Get(string url)
        {
            return new RequestHelper
            {
                Uri = url,
                Method = "GET",
                Headers = Headers(),
                Timeout = TimeoutSeconds,
            };
        }

        public static RequestHelper Delete(string url)
        {
            return new RequestHelper
            {
                Uri = url,
                Method = "DELETE",
                Headers = Headers(),
                Timeout = TimeoutSeconds,
            };
        }

        /// <summary>A request with a JSON body written by <see cref="JsonBody"/>.</summary>
        public static RequestHelper Json(string url, string method, string json)
        {
            return new RequestHelper
            {
                Uri = url,
                Method = method,
                BodyString = json,
                ContentType = "application/json",
                Headers = Headers(),
                Timeout = TimeoutSeconds,
            };
        }

        /// <summary>Sends <paramref name="request"/>; the error callback gets the HTTP status (-1 without one) and a message.</summary>
        public static void Send(RequestHelper request, Action<string> onSuccess, Action<long, string> onError)
        {
            RestClient.Request(request)
                .Then(response => onSuccess?.Invoke(response.Text))
                .Catch(error =>
                {
                    var failed = error as RequestException;
                    onError?.Invoke(failed != null ? failed.StatusCode : -1, ApiError.Describe(error));
                });
        }

        /// <summary><paramref name="url"/> with the non-empty query parameters appended, escaped.</summary>
        public static string Url(string url, params KeyValuePair<string, string>[] query)
        {
            var builder = new StringBuilder(url);
            bool first = !url.Contains("?");
            foreach (KeyValuePair<string, string> parameter in query)
            {
                if (string.IsNullOrEmpty(parameter.Value))
                {
                    continue;
                }

                builder.Append(first ? '?' : '&')
                    .Append(Uri.EscapeDataString(parameter.Key))
                    .Append('=')
                    .Append(Uri.EscapeDataString(parameter.Value));
                first = false;
            }

            return builder.ToString();
        }

        /// <summary>True when the body is the backend's envelope with success = true.</summary>
        public static bool Succeeded(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                Envelope envelope = JsonUtility.FromJson<Envelope>(json);
                return envelope != null && envelope.success;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
