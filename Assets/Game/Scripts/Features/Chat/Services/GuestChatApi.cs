using System;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.Chat
{
    /// <summary>The assistant for guests: POST /guest/chat answers one question; nothing is stored, so there is no history.</summary>
    public interface IGuestChatApi
    {
        void Ask(string message, Action<string> onReply, Action<long, string> onError);
    }

    public sealed class RestGuestChatApi : IGuestChatApi
    {
        public const string Endpoint = AppConst.BASE_API + "/guest/chat";
        public const int MaxMessageLength = 1000;

        [Serializable]
        private sealed class Envelope
        {
            public bool success;
            public Reply data;
        }

        [Serializable]
        private sealed class Reply
        {
            public string reply;
        }

        public void Ask(string message, Action<string> onReply, Action<long, string> onError)
        {
            string json = new JsonBody().Add("message", message?.Trim(), MaxMessageLength).ToString();
            BackendRequest.Send(
                BackendRequest.Json(Endpoint, "POST", json),
                body =>
                {
                    string reply = ParseReply(body);
                    if (reply != null)
                    {
                        onReply?.Invoke(reply);
                    }
                    else
                    {
                        onError?.Invoke(-1, "Guest chat response could not be read.");
                    }
                },
                onError);
        }

        /// <summary>data.reply of { success, data: { reply } }; null when the response is not a successful answer.</summary>
        public static string ParseReply(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                Envelope envelope = JsonUtility.FromJson<Envelope>(json);
                return envelope != null && envelope.success && envelope.data != null ? envelope.data.reply ?? string.Empty : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
