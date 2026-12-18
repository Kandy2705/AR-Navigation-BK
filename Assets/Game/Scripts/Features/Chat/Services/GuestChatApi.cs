using System;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.Chat
{
    /// <summary>The assistant for guests: POST /guest/chat answers one question; nothing is stored, so there is no history.</summary>
    public interface IGuestChatApi
    {
        /// <summary>Asks one question; the reply comes with the place to guide to when it asked for directions (else null).</summary>
        void Ask(string message, Action<string, ChatNavigation> onReply, Action<long, string> onError);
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
            public ChatNavigation navigation;
        }

        public void Ask(string message, Action<string, ChatNavigation> onReply, Action<long, string> onError)
        {
            string json = new JsonBody().Add("message", message?.Trim(), MaxMessageLength).ToString();
            BackendRequest.Send(
                BackendRequest.Json(Endpoint, "POST", json),
                body =>
                {
                    string reply = ParseReply(body);
                    if (reply != null)
                    {
                        onReply?.Invoke(reply, ParseNavigation(body));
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
            Envelope envelope = Parse(json);
            return envelope != null && envelope.success && envelope.data != null ? envelope.data.reply ?? string.Empty : null;
        }

        /// <summary>data.navigation of a successful answer; null when it offers no place to guide to.</summary>
        public static ChatNavigation ParseNavigation(string json)
        {
            Envelope envelope = Parse(json);
            ChatNavigation navigation = envelope != null && envelope.success ? envelope.data?.navigation : null;
            return ChatNavigation.HasPlace(navigation) ? navigation : null;
        }

        private static Envelope Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<Envelope>(json);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
