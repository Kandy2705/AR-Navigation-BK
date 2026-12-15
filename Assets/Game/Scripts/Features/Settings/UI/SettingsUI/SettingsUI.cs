using Game.Features.Auth;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Settings
{
    /// <summary>
    /// "Cài đặt": account (profile, route history), about (support, contact, feedback), logout (with confirmation) and
    /// the bottom tab bar. A guest sees the same list; the account entries ask them to sign in and the last row signs in
    /// instead of out.
    /// </summary>
    public class SettingsUI : UiPage
    {
        public const string LogoutTitle = "Đăng xuất";
        public const string LogoutLabel = "Logout";
        public const string GuestSignInLabel = "Đăng nhập";

        /// <summary>Where logging out lands: the welcome screen, which offers both "Đăng nhập" and "Đăng ký".</summary>
        public const PageID AfterLogoutPage = PageID.WelcomePage;
        public const string LogoutMessage = "Bạn có chắc chắn muốn đăng xuất ra khỏi tài khoản này";

        [SerializeField] private Button profileButton;
        [SerializeField] private Button supportButton;
        [SerializeField] private Button contactButton;
        [SerializeField] private Button logoutButton;
        [SerializeField] private UiBottomNav bottomNav;
        [SerializeField] private UiModal logoutModal;
        [Tooltip("\"Lộ trình gần đây\": the signed-in user's recent trips.")]
        [SerializeField] private Button routeHistoryButton;
        [Tooltip("\"Gửi góp ý\": the feedback form (guests too).")]
        [SerializeField] private Button feedbackButton;

        private UiConfirmPrompt prompt;
        private TMP_Text logoutLabel;

        private void Awake()
        {
            prompt = new UiConfirmPrompt(logoutModal);
            logoutLabel = logoutButton.GetComponentInChildren<TMP_Text>(true);
            profileButton.onClick.AddListener(() => OpenAccountPage(PageID.Profile));
            supportButton.onClick.AddListener(() => OpenPage(PageID.SupportCenter));
            contactButton.onClick.AddListener(() => OpenPage(PageID.Contact));
            logoutButton.onClick.AddListener(LogoutOrSignIn);
            if (routeHistoryButton != null)
            {
                routeHistoryButton.onClick.AddListener(() => OpenAccountPage(PageID.RouteHistory));
            }

            if (feedbackButton != null)
            {
                feedbackButton.onClick.AddListener(() => OpenPage(PageID.Feedback));
            }

            bottomNav.TabClicked += tab => UiBottomNav.Navigate(Navigation, tab);
        }

        protected override void OnShow()
        {
            bottomNav.Select(UiBottomNav.SettingsTab);
            logoutModal.Hide();
            if (logoutLabel != null)
            {
                logoutLabel.text = SignInGate.Allows ? LogoutLabel : GuestSignInLabel;
            }
        }

        /// <summary>Profile and route history need an account; a guest is asked to sign in instead.</summary>
        private void OpenAccountPage(PageID target)
        {
            if (!SignInGate.Allows)
            {
                SignInGate.Ask(prompt, Navigation);
                return;
            }

            OpenPage(target);
        }

        private void LogoutOrSignIn()
        {
            if (!SignInGate.Allows)
            {
                SignInGate.OpenSignIn(Navigation);
                return;
            }

            prompt.Ask(LogoutTitle, LogoutMessage, LogoutTitle, "Hủy", SignOut, UiTheme.DangerText);
        }

        private void SignOut()
        {
            AccountSession.SignOut();
            if (Navigation != null)
            {
                Navigation.ResetTo(AfterLogoutPage);
            }
        }
    }
}
