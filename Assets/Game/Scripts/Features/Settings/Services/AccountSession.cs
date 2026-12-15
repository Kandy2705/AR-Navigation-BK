using Game.Features.Auth;
using Game.Features.Chat;
using Proyecto26;
using UnityEngine;

namespace Game.Features.Settings
{
    /// <summary>What is stored about the signed-in user, and how it is dropped on logout.</summary>
    public static class AccountSession
    {
        private const string PasswordKey = LoginSession.LegacyPasswordKey; // only deleted: the app no longer stores it
        private const string AccessTokenKey = "ACCESS_TOKEN";
        private const string RefreshTokenKey = "REFRESH_TOKEN";


        /// <summary>Forgets the user: cached profile, tokens, request header, open chat and any half-finished auth flow. "Remember me" stays.</summary>
        public static void SignOut()
        {
            PlayerPrefs.DeleteKey(AppConst.KEY_CACHE);
            PlayerPrefs.DeleteKey(AccessTokenKey);
            PlayerPrefs.DeleteKey(RefreshTokenKey);
            PlayerPrefs.DeleteKey(PasswordKey);
            PlayerPrefs.Save();

            RestClient.DefaultRequestHeaders.Remove("Authorization");
            ChatState.Clear();
            AuthFlow.Clear();
            AppSession.LeaveGuestMode();
        }

        /// <summary>
        /// Writes saved profile fields into the cached profile: the backend's copy when it sent one back, otherwise
        /// what was sent. Email, id and role stay as cached.
        /// </summary>
        public static void UpdateCachedProfile(RegisterRes fromServer, ProfileUpdate sent)
        {
            string json = PlayerPrefs.GetString(AppConst.KEY_CACHE, string.Empty);
            RegisterRes cached = string.IsNullOrEmpty(json) ? new RegisterRes() : JsonUtility.FromJson<RegisterRes>(json);
            cached.name = fromServer?.name ?? sent.Name;
            cached.phone = fromServer?.phone ?? sent.Phone;
            cached.gender = fromServer?.gender ?? sent.Gender;
            cached.birthday = !string.IsNullOrEmpty(fromServer?.birthday)
                ? fromServer.birthday
                : sent.Birthday.HasValue ? BirthdayFormat.Backend(sent.Birthday.Value) : cached.birthday;
            if (!string.IsNullOrEmpty(fromServer?.avatarUrl))
            {
                cached.avatarUrl = fromServer.avatarUrl;
            }

            PlayerPrefs.SetString(AppConst.KEY_CACHE, JsonUtility.ToJson(cached));
            PlayerPrefs.Save();
        }

        /// <summary>Keeps the new picture's link so the profile screen loads it next time.</summary>
        public static void UpdateCachedAvatar(string avatarUrl)
        {
            string json = PlayerPrefs.GetString(AppConst.KEY_CACHE, string.Empty);
            RegisterRes cached = string.IsNullOrEmpty(json) ? new RegisterRes() : JsonUtility.FromJson<RegisterRes>(json);
            cached.avatarUrl = avatarUrl ?? string.Empty;
            PlayerPrefs.SetString(AppConst.KEY_CACHE, JsonUtility.ToJson(cached));
            PlayerPrefs.Save();
        }

        /// <summary>Writes the new email into the cached profile so the profile screen shows it at once.</summary>
        public static void UpdateCachedEmail(string email)
        {
            string json = PlayerPrefs.GetString(AppConst.KEY_CACHE, string.Empty);
            RegisterRes cached = string.IsNullOrEmpty(json) ? new RegisterRes() : JsonUtility.FromJson<RegisterRes>(json);
            cached.email = email;
            PlayerPrefs.SetString(AppConst.KEY_CACHE, JsonUtility.ToJson(cached));
            PlayerPrefs.Save();
        }
    }
}
