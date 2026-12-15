using System.Collections.Generic;
using Game.Features.Auth;
using Game.Features.Home;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.RouteHistory
{
    /// <summary>
    /// "Lộ trình gần đây": the signed-in user's last trips (destination, start time in Vietnam time, distance, and
    /// "Đã đến" / "Đã hủy" / "Chưa hoàn tất"). Tapping a trip guides there again when the destination is still offered;
    /// "Xóa lịch sử" clears the list after a confirmation. Guests are asked to sign in.
    /// </summary>
    public class RouteHistoryUI : UiPage
    {
        public const string EmptyMessage = "Chưa có lộ trình nào";
        public const string GuestMessage = "Đăng nhập để xem lộ trình gần đây";
        public const string LoadFailedMessage = "Không tải được lộ trình, vui lòng thử lại";
        public const string ClearTitle = "Xóa lịch sử";
        public const string ClearMessage = "Bạn có chắc chắn muốn xóa toàn bộ lộ trình gần đây không?";
        public const string ClearFailedMessage = "Không xóa được lịch sử, vui lòng thử lại";
        public const string UnavailableTitle = "Không thể chỉ đường";

        [SerializeField] private Button backButton;
        [SerializeField] private Button clearButton;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private UiInfoRow rowTemplate;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private UiModal confirmModal;
        [SerializeField] private UiBusyOverlay busy;

        private readonly List<UiInfoRow> rows = new List<UiInfoRow>();
        private List<RouteHistoryItem> items = new List<RouteHistoryItem>();
        private UiConfirmPrompt prompt;

        public IReadOnlyList<UiInfoRow> Rows => rows;

        private void Awake()
        {
            rowTemplate.gameObject.SetActive(false);
            prompt = new UiConfirmPrompt(confirmModal);
            backButton.onClick.AddListener(GoBack);
            clearButton.onClick.AddListener(AskClear);
        }

        protected override void OnShow()
        {
            prompt.Hide();
            busy.Hide();
            items = new List<RouteHistoryItem>();
            if (!SignInGate.Allows)
            {
                Render(GuestMessage);
                SignInGate.Ask(prompt, Navigation);
                return;
            }

            Render(EmptyMessage);
            Load();
        }

        private void Load()
        {
            busy.Show();
            RouteHistoryServices.Api.Load(
                RestRouteHistoryApi.DefaultLimit,
                loaded =>
                {
                    busy.Hide();
                    items = loaded ?? new List<RouteHistoryItem>();
                    Render(EmptyMessage);
                },
                (code, message) =>
                {
                    Debug.LogWarning($"[RouteHistoryUI] Route history not loaded ({code}): {message}");
                    busy.Hide();
                    Render(LoadFailedMessage);
                    if (code == 401)
                    {
                        SignInGate.OpenSignIn(Navigation);
                    }
                });
        }

        private void Render(string emptyText)
        {
            foreach (UiInfoRow row in rows)
            {
                if (row != null)
                {
                    UiGameObjects.Discard(row.gameObject);
                }
            }

            rows.Clear();
            foreach (RouteHistoryItem item in items)
            {
                UiInfoRow row = Instantiate(rowTemplate, listContent);
                row.name = "Row" + (rows.Count + 1);
                row.gameObject.SetActive(true);
                row.Bind(RouteHistoryFormat.Title(item), RouteHistoryFormat.Detail(item),
                    RouteHistoryFormat.StatusLabel(item.status), RouteHistoryFormat.StatusColor(item.status));
                RouteHistoryItem picked = item;
                row.Clicked += () => Reopen(picked);
                rows.Add(row);
            }

            emptyLabel.text = emptyText;
            emptyLabel.gameObject.SetActive(items.Count == 0);
            clearButton.interactable = items.Count > 0;
        }

        /// <summary>Guides to the trip's destination again, or explains that it is no longer offered.</summary>
        public void Reopen(RouteHistoryItem item)
        {
            string choice = DestinationChoices.Find(ArNavigationBridge.DestinationChoices, item?.destinationName, item?.buildingId);
            if (choice == null)
            {
                prompt.Ask(UnavailableTitle,
                    $"“{RouteHistoryFormat.Title(item)}” không còn trong danh sách điểm đến của khuôn viên.",
                    "Đóng", null, null);
                return;
            }

            ArNavigationBridge.RequestNavigation(choice);
            UiBottomNav.Navigate(Navigation, UiBottomNav.ArTab);
        }

        private void AskClear()
        {
            if (items.Count == 0)
            {
                return;
            }

            prompt.Ask(ClearTitle, ClearMessage, "Xóa", "Hủy", Clear, UiTheme.DangerText);
        }

        private void Clear()
        {
            busy.Show();
            RouteHistoryServices.Api.Clear(
                () =>
                {
                    busy.Hide();
                    items = new List<RouteHistoryItem>();
                    Render(EmptyMessage);
                },
                (code, message) =>
                {
                    Debug.LogWarning($"[RouteHistoryUI] Route history not cleared ({code}): {message}");
                    busy.Hide();
                    prompt.Ask(ClearTitle, ClearFailedMessage, "Đóng", null, null);
                });
        }
    }
}
