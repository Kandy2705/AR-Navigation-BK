using System;
using Game.Features.Auth;
using Game.Features.Chat;
using Game.Features.Feedback;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Home
{
    /// <summary>
    /// The overlay on the camera view: "Lịch sử/Cài đặt" at the top, "Xóa chỉ đường" while a route is active,
    /// and the assistant with its search bar at the bottom, plus the round search and VPS-scan buttons on the right. The page background is transparent so the AR scene
    /// shows through. The B9 navigation scene underneath reports the route through <see cref="ArNavigationBridge"/>.
    /// </summary>
    public class ArHudUI : UiPage
    {
        public const string AskPrompt = "Hãy hỏi tôi";
        public const string SearchPlaceholder = "Nhập địa chỉ nội dung về tôi";
        private const string BuildingPrefix = "Tòa ";
        public const string FeedbackOfferTitle = "Bạn thấy chuyến đi thế nào?";
        public const string FeedbackOfferMessage = "Bạn đã đến nơi. Dành một phút góp ý để chúng tôi chỉ đường tốt hơn nhé!";
        public const string FeedbackOfferConfirm = "Gửi góp ý";
        public const string FeedbackOfferLater = "Để sau";

        /// <summary>The offer waits this long after arriving, so the place popup that opens on arrival comes first.</summary>
        private const float FeedbackOfferDelaySeconds = 2f;

        [SerializeField] private Button menuButton;
        [SerializeField] private Button clearRouteButton;
        [SerializeField] private Button searchBar;
        [SerializeField] private TMP_Text searchLabel;
        [SerializeField] private TMP_Text promptLabel;
        [SerializeField] private UiBusyOverlay busy;
        [Tooltip("\"Tìm địa điểm\": searches the destinations and shows upcoming events.")]
        [SerializeField] private Button placeSearchButton;
        [Tooltip("Sheet offering the feedback form once per run of the app, after the first arrival.")]
        [SerializeField] private UiModal feedbackModal;

        private bool opening;
        private UiConfirmPrompt feedbackPrompt;
        private bool feedbackOffered;
        private bool feedbackPending;
        private float feedbackDueAt;
        private string arrivedBuildingId;

        public string Destination { get; private set; } = string.Empty;

        public bool HasRoute => !string.IsNullOrEmpty(Destination);

        /// <summary>Raised when the user taps "Xóa chỉ đường"; the navigation scene stops guiding.</summary>
        public event Action RouteCleared;

        private void Awake()
        {
            menuButton.onClick.AddListener(OpenHistory);
            clearRouteButton.onClick.AddListener(ClearRoute);
            searchBar.onClick.AddListener(OpenChat);
            if (placeSearchButton != null)
            {
                placeSearchButton.onClick.AddListener(() => OpenPage(PageID.PlaceSearch));
            }

            if (feedbackModal != null)
            {
                feedbackPrompt = new UiConfirmPrompt(feedbackModal);
            }

            ArNavigationBridge.Arrived += OnArrived;

            // The guidance overlay in the navigation scene reports the route here and hides while this page is away.
            Hidden += OnPageHidden;
            ArNavigationBridge.DestinationChanged += OnNavigationDestination;
            ArNavigationBridge.AttachShell();
            Destination = ArNavigationBridge.Destination;
            Render();
        }

        private void OnDestroy()
        {
            Hidden -= OnPageHidden;
            ArNavigationBridge.DestinationChanged -= OnNavigationDestination;
            ArNavigationBridge.Arrived -= OnArrived;
            ArNavigationBridge.DetachShell();
        }

        private void Update()
        {
            OfferFeedbackWhenFree();
        }

        /// <summary>The first arrival of this run offers the feedback form (category "Chỉ đường", that building).</summary>
        private void OnArrived(string destination, string buildingId)
        {
            if (feedbackOffered || feedbackPrompt == null)
            {
                return;
            }

            feedbackPending = true;
            feedbackDueAt = Time.unscaledTime + FeedbackOfferDelaySeconds;
            arrivedBuildingId = buildingId;
        }

        private void OfferFeedbackWhenFree()
        {
            if (!feedbackPending || !IsVisible || ArNavigationBridge.HudOverlayOpen || Time.unscaledTime < feedbackDueAt)
            {
                return;
            }

            feedbackPending = false;
            feedbackOffered = true;
            string buildingId = arrivedBuildingId;
            feedbackPrompt.Ask(FeedbackOfferTitle, FeedbackOfferMessage, FeedbackOfferConfirm, FeedbackOfferLater, () =>
            {
                FeedbackLaunch.Prepare(FeedbackForm.Categories[0], buildingId);
                OpenPage(PageID.Feedback);
            });
        }

        protected override void OnShow()
        {
            opening = false;
            busy.Hide();
            Render();
            ArNavigationBridge.SetArPageVisible(true);
        }

        protected override void OnHide()
        {
            ArNavigationBridge.SetArPageVisible(false);
        }

        /// <summary>Shows the destination in the bar and the prompt ("Đến B4"), and offers "Xóa chỉ đường".</summary>
        public void SetDestination(string name)
        {
            Destination = name?.Trim() ?? string.Empty;
            Render();
        }

        public void ClearRoute()
        {
            Destination = string.Empty;
            Render();
            RouteCleared?.Invoke();
            ArNavigationBridge.RequestClearRoute();
        }

        private void OnNavigationDestination(string name)
        {
            SetDestination(name);
        }

        private void OnPageHidden(UiPage page)
        {
            ArNavigationBridge.SetArPageVisible(false);
        }

        public static string PromptFor(string destination)
        {
            if (string.IsNullOrEmpty(destination))
            {
                return AskPrompt;
            }

            string shortName = destination.StartsWith(BuildingPrefix, StringComparison.OrdinalIgnoreCase)
                ? destination.Substring(BuildingPrefix.Length)
                : destination;
            return "Đến " + shortName.Trim();
        }

        private void Render()
        {
            clearRouteButton.gameObject.SetActive(HasRoute);
            promptLabel.text = PromptFor(Destination);
            searchLabel.text = HasRoute ? Destination : SearchPlaceholder;
            searchLabel.color = HasRoute ? UiTheme.TextPrimary : UiTheme.Placeholder;
        }

        private void OpenHistory()
        {
            // Guests have no history: the settings page offers what they can use (feedback) and the sign-in.
            if (AppSession.IsGuest && Navigation != null && Navigation.HasRoute(PageID.MainSettings))
            {
                Navigation.NavigateFrom(PageID.ARPage, PageID.MainSettings);
                return;
            }

            if (Navigation != null && Navigation.HasRoute(PageID.HistoryPage))
            {
                Navigation.NavigateFrom(PageID.ARPage, PageID.HistoryPage);
            }
            else
            {
                Debug.Log("[ArHudUI] The history screen is not available.");
            }
        }

        private void OpenChat()
        {
            if (opening)
            {
                return;
            }

            if (AppSession.IsGuest)
            {
                // The guest assistant keeps nothing: a fresh local conversation, answered by /guest/chat.
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                OpenPage(PageID.Chatbox);
                return;
            }

            opening = true;
            busy.Show();
            ChatSessionStarter.StartNew(
                ChatServices.Api,
                DateTime.Now,
                () =>
                {
                    busy.Hide();
                    opening = false;
                    OpenPage(PageID.Chatbox);
                },
                () =>
                {
                    busy.Hide();
                    opening = false;
                    OpenPage(PageID.Login);
                });
        }
    }
}
