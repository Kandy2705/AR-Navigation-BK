using System;
using Game.Foundation.Net;

namespace Game.Features.Feedback
{
    /// <summary>POST /feedback; open to guests.</summary>
    public interface IFeedbackApi
    {
        void Send(string json, Action onSuccess, Action<long, string> onError);
    }

    public sealed class RestFeedbackApi : IFeedbackApi
    {
        public const string Endpoint = AppConst.BASE_API + "/feedback";

        public void Send(string json, Action onSuccess, Action<long, string> onError)
        {
            BackendRequest.Send(BackendRequest.Json(Endpoint, "POST", json), _ => onSuccess?.Invoke(), onError);
        }
    }

    /// <summary>Where the feedback screen gets its backend; swap <see cref="Api"/> in tests.</summary>
    public static class FeedbackServices
    {
        public static IFeedbackApi Api { get; set; } = new RestFeedbackApi();
    }
}
