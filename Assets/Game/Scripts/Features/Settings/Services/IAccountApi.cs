using System;

namespace Game.Features.Settings
{
    /// <summary>
    /// The backend steps of changing the signed-in user's account: password and email (both through a one-time code)
    /// and the profile fields (name, phone, gender, birthday).
    /// </summary>
    public interface IAccountApi
    {
        /// <summary>Seconds before another code may be requested (the backend limits how often a code is sent).</summary>
        int OtpCooldownSeconds { get; }

        void RequestPasswordOtp(string email, Action onSuccess, Action<string> onError);

        void ChangePassword(string email, string oldPassword, string newPassword, string otp, Action onSuccess, Action<string> onError);

        void RequestEmailOtp(string newEmail, Action onSuccess, Action<string> onError);

        void ChangeEmail(string newEmail, string otp, Action onSuccess, Action<string> onError);

        /// <summary>Saves the profile fields; <paramref name="onSuccess"/> gets the profile the backend now holds (null if it sent none back).</summary>
        void UpdateProfile(ProfileUpdate update, Action<RegisterRes> onSuccess, Action<string> onError);

        /// <summary>Replaces the profile picture with <paramref name="jpeg"/>; <paramref name="onSuccess"/> gets the profile with its new link.</summary>
        void UploadAvatar(byte[] jpeg, Action<RegisterRes> onSuccess, Action<string> onError);
    }
}
