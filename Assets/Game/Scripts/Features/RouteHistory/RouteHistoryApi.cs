using System;
using System.Collections.Generic;
using Game.Foundation.Net;

namespace Game.Features.RouteHistory
{
    /// <summary>GET and DELETE /navigation/history (signed-in users only).</summary>
    public interface IRouteHistoryApi
    {
        void Load(int limit, Action<List<RouteHistoryItem>> onSuccess, Action<long, string> onError);

        void Clear(Action onSuccess, Action<long, string> onError);
    }

    public sealed class RestRouteHistoryApi : IRouteHistoryApi
    {
        public const string Endpoint = AppConst.BASE_API + "/navigation/history";
        public const int DefaultLimit = 20;

        public void Load(int limit, Action<List<RouteHistoryItem>> onSuccess, Action<long, string> onError)
        {
            int clamped = Math.Max(1, Math.Min(100, limit));
            string url = BackendRequest.Url(Endpoint, new KeyValuePair<string, string>("limit", clamped.ToString()));
            BackendRequest.Send(
                BackendRequest.Get(url),
                json =>
                {
                    List<RouteHistoryItem> items = RouteHistoryParser.Parse(json);
                    if (items != null)
                    {
                        onSuccess?.Invoke(items);
                    }
                    else
                    {
                        onError?.Invoke(-1, "Route history response could not be read.");
                    }
                },
                onError);
        }

        public void Clear(Action onSuccess, Action<long, string> onError)
        {
            BackendRequest.Send(BackendRequest.Delete(Endpoint), _ => onSuccess?.Invoke(), onError);
        }
    }

    /// <summary>Where "Lộ trình gần đây" gets its backend; swap <see cref="Api"/> in tests.</summary>
    public static class RouteHistoryServices
    {
        public static IRouteHistoryApi Api { get; set; } = new RestRouteHistoryApi();
    }
}
