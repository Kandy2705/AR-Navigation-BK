using Game.Foundation.UI;
using UnityEngine;

namespace Game.Features.Auth
{
    /// <summary>
    /// What account screens (profile, chat history, route history, change email or password) show a guest: a friendly
    /// "Đăng nhập để dùng tính năng này" with a button to the sign-in screen.
    /// </summary>
    public static class SignInGate
    {
        public const string Title = "Đăng nhập để dùng tính năng này";
        public const string Message = "Bạn đang dùng ứng dụng với tư cách khách. Đăng nhập để lưu lịch sử trò chuyện, xem lại lộ trình và quản lý tài khoản.";
        public const string SignInLabel = "Đăng nhập";
        public const string LaterLabel = "Để sau";

        /// <summary>True when the feature can be used: everyone but a guest.</summary>
        public static bool Allows => !AppSession.IsGuest;

        /// <summary>Asks the guest to sign in; "Đăng nhập" opens the sign-in screen, "Để sau" closes the sheet.</summary>
        public static void Ask(UiConfirmPrompt prompt, NavigationManager navigation)
        {
            if (prompt == null)
            {
                OpenSignIn(navigation);
                return;
            }

            prompt.Ask(Title, Message, SignInLabel, LaterLabel, () => OpenSignIn(navigation));
        }

        public static void OpenSignIn(NavigationManager navigation)
        {
            if (navigation != null && navigation.HasRoute(PageID.Login))
            {
                navigation.Navigate(PageID.Login);
                return;
            }

            Debug.Log("[SignInGate] Login screen is not available.");
        }
    }
}
