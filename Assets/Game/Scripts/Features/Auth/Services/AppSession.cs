using System;
using Proyecto26;
using UnityEngine;

namespace Game.Features.Auth
{
    /// <summary>
    /// Who is using the app: a signed-in user (access token in PlayerPrefs) or a guest who chose "Tiếp tục không cần
    /// đăng nhập". Guests search, navigate, ask the assistant, see events and send feedback; account screens ask them to
    /// sign in. A guest is known to the backend only by a random id made once per install (header X-Guest-Id).
    /// </summary>
    public static class AppSession
    {
        public const string GuestIdKey = "GUEST_ID";
        public const string GuestIdHeader = "X-Guest-Id";

        /// <summary>True after "Tiếp tục không cần đăng nhập" until the user signs in or out. Not kept between launches.</summary>
        public static bool IsGuest { get; private set; }

        /// <summary>Raised when guest mode starts or ends.</summary>
        public static event Action Changed;

        /// <summary>The saved access token; empty for guests (a stale token is never sent from guest mode).</summary>
        public static string AccessToken => IsGuest ? string.Empty : PlayerPrefs.GetString(LoginSession.AccessTokenKey, string.Empty);

        public static bool IsSignedIn => !string.IsNullOrEmpty(AccessToken);

        /// <summary>This install's guest id, made on first use and kept in PlayerPrefs.</summary>
        public static string GuestId => GetOrCreateGuestId(GuestIdKey);

        public static void EnterGuestMode()
        {
            RestClient.DefaultRequestHeaders.Remove("Authorization");
            GetOrCreateGuestId(GuestIdKey);
            SetGuest(true);
        }

        /// <summary>Called when a session starts (sign-in, restored session) and on sign-out.</summary>
        public static void LeaveGuestMode()
        {
            SetGuest(false);
        }

        /// <summary>The id stored under <paramref name="key"/>, or a new UUID saved there. Tests pass their own key.</summary>
        public static string GetOrCreateGuestId(string key)
        {
            string id = PlayerPrefs.GetString(key, string.Empty);
            if (IsUuid(id))
            {
                return id;
            }

            id = Guid.NewGuid().ToString("D");
            PlayerPrefs.SetString(key, id);
            PlayerPrefs.Save();
            return id;
        }

        public static bool IsUuid(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && Guid.TryParseExact(value.Trim(), "D", out _);
        }

        /// <summary>Forgets guest mode and its listeners (tests, and entering Play mode without a domain reload).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            IsGuest = false;
            Changed = null;
        }

        private static void SetGuest(bool value)
        {
            if (IsGuest == value)
            {
                return;
            }

            IsGuest = value;
            Changed?.Invoke();
        }
    }
}
