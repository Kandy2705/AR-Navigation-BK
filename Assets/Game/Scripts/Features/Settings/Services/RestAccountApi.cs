using System;
using Proyecto26;
using UnityEngine;

namespace Game.Features.Settings
{
    /// <summary>
    /// Password change through users/request-password-change and users/change-password (the backend checks the
    /// old password); email change through users/request-email-change and users/change-email, which mail the
    /// code to the new address and need the signed-in user's bearer token; profile fields through
    /// PUT users/update-customer (name, phone, gender, birthday; also with the bearer token); the profile picture
    /// through PUT users/avatar (multipart field "file").
    /// </summary>
    public sealed class RestAccountApi : IAccountApi
    {
        private readonly ChangePasswordService service = new ChangePasswordService();

        public int OtpCooldownSeconds => ChangePasswordService.GetRemainingCooldown();

        public void RequestPasswordOtp(string email, Action onSuccess, Action<string> onError)
        {
            service.RequestOTP(email)
                .Then(_ =>
                {
                    ChangePasswordService.SaveCooldown();
                    onSuccess();
                })
                .Catch(error => onError(Describe(error)));
        }

        public void ChangePassword(string email, string oldPassword, string newPassword, string otp, Action onSuccess, Action<string> onError)
        {
            service.VerifyAndChangePassword(email, oldPassword, newPassword, otp)
                .Then(_ => onSuccess())
                .Catch(error => onError(Describe(error)));
        }

        private const string RequestEmailEndpoint = AppConst.BASE_API + "/users/request-email-change";
        private const string ChangeEmailEndpoint = AppConst.BASE_API + "/users/change-email";

        public void RequestEmailOtp(string newEmail, Action onSuccess, Action<string> onError)
        {
            RestClient.Post(RequestEmailEndpoint, new EmailChangeReq { newEmail = newEmail })
                .Then(_ => onSuccess())
                .Catch(error => onError(Describe(error)));
        }

        public void ChangeEmail(string newEmail, string otp, Action onSuccess, Action<string> onError)
        {
            RestClient.Post(ChangeEmailEndpoint, new EmailChangeReq { newEmail = newEmail, otpCode = otp })
                .Then(_ => onSuccess())
                .Catch(error => onError(Describe(error)));
        }

        private const string UpdateProfileEndpoint = AppConst.BASE_API + "/users/update-customer";

        public void UpdateProfile(ProfileUpdate update, Action<RegisterRes> onSuccess, Action<string> onError)
        {
            var body = new UpdateCustomerReq
            {
                name = update.Name,
                phone = update.Phone,
                gender = update.Gender,
                birthday = update.Birthday.HasValue ? Game.Features.Auth.BirthdayFormat.Backend(update.Birthday.Value) : null,
            };

            RestClient.Put(UpdateProfileEndpoint, body)
                .Then(response => onSuccess(ParseProfile(response.Text)))
                .Catch(error => onError(Describe(error)));
        }

        private const string AvatarEndpoint = AppConst.BASE_API + "/users/avatar";

        public void UploadAvatar(byte[] jpeg, Action<RegisterRes> onSuccess, Action<string> onError)
        {
            var request = new RequestHelper
            {
                Uri = AvatarEndpoint,
                Method = "PUT",
                FormSections = new System.Collections.Generic.List<UnityEngine.Networking.IMultipartFormSection>
                {
                    new UnityEngine.Networking.MultipartFormFileSection("file", jpeg, "avatar.jpg", "image/jpeg"),
                },
            };

            RestClient.Request(request)
                .Then(response => onSuccess(ParseProfile(response.Text)))
                .Catch(error => onError(Describe(error)));
        }

        /// <summary>The user in the backend's {success, data, message} wrapper, or null when it is not there.</summary>
        public static RegisterRes ParseProfile(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            try
            {
                ProfileResponseWrapper wrapper = JsonUtility.FromJson<ProfileResponseWrapper>(json);
                return wrapper != null && wrapper.data != null && !string.IsNullOrEmpty(wrapper.data.name) ? wrapper.data : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        [Serializable]
        private class UpdateCustomerReq
        {
            public string name;
            public string phone;
            public string gender;
            public string birthday;
        }

        [Serializable]
        private class EmailChangeReq
        {
            public string newEmail;
            public string otpCode;
        }

        /// <summary>The backend's own message when the response carries one, otherwise a generic text.</summary>
        public static string Describe(Exception error) => Game.Features.Auth.ApiError.Describe(error);
    }
}
