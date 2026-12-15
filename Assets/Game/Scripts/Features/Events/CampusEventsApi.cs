using System;
using System.Collections.Generic;
using Game.Foundation.Net;

namespace Game.Features.Events
{
    /// <summary>GET /events/upcoming; open to guests.</summary>
    public interface ICampusEventsApi
    {
        /// <param name="buildingId">Only this building's events; null for every building.</param>
        /// <param name="days">How far ahead (1..90); 0 for the server's default (30).</param>
        void LoadUpcoming(string buildingId, int days, Action<List<CampusEvent>> onSuccess, Action<long, string> onError);
    }

    public sealed class RestCampusEventsApi : ICampusEventsApi
    {
        public const string Endpoint = AppConst.BASE_API + "/events/upcoming";

        public void LoadUpcoming(string buildingId, int days, Action<List<CampusEvent>> onSuccess, Action<long, string> onError)
        {
            string url = BackendRequest.Url(
                Endpoint,
                new KeyValuePair<string, string>("buildingId", buildingId),
                new KeyValuePair<string, string>("days", days > 0 ? Math.Min(90, days).ToString() : null));
            BackendRequest.Send(
                BackendRequest.Get(url),
                json =>
                {
                    List<CampusEvent> events = CampusEventParser.Parse(json);
                    if (events != null)
                    {
                        onSuccess?.Invoke(events);
                    }
                    else
                    {
                        onError?.Invoke(-1, "Events response could not be read.");
                    }
                },
                onError);
        }
    }

    /// <summary>Where the event lists get their backend; swap <see cref="Api"/> in tests.</summary>
    public static class CampusEventServices
    {
        public static ICampusEventsApi Api { get; set; } = new RestCampusEventsApi();
    }
}
