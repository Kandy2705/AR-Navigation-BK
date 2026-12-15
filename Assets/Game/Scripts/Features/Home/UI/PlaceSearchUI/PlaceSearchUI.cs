using System.Collections.Generic;
using Game.Features.Events;
using Game.Features.Telemetry;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Home
{
    /// <summary>
    /// "Tìm địa điểm": searches the guidance overlay's destinations (accent-insensitive) and lists the campus's upcoming
    /// events with an "Đang diễn ra" badge. Tapping a place or an event's building guides there on the AR page. A search
    /// is logged once the text stays still or is submitted (never per keystroke). Open to guests.
    /// </summary>
    public class PlaceSearchUI : UiPage
    {
        public const string EventsSection = "Sự kiện sắp diễn ra";
        public const string PlacesSection = "Tất cả địa điểm";
        public const string ResultsSection = "Địa điểm";
        public const string MatchingEventsSection = "Sự kiện";
        public const string NoMatchMessage = "Không tìm thấy địa điểm phù hợp";
        public const string LoadingMessage = "Mở trang AR chỉ đường để tải danh sách địa điểm";
        public const string OutdoorDetail = "Chỉ đường ngoài trời";
        public const string IndoorDetail = "Chỉ đường trong tòa nhà";
        public const string UnavailableTitle = "Không thể chỉ đường";
        public const string UnavailableMessage = "Tòa nhà của sự kiện này chưa có trong danh sách điểm đến.";
        public const int MaxEvents = 10;

        private static readonly Color HappeningNowColor = new Color(0.16f, 0.55f, 0.34f, 1f);

        [SerializeField] private Button backButton;
        [SerializeField] private TMP_InputField queryInput;
        [SerializeField] private RectTransform listContent;
        [SerializeField] private TMP_Text sectionTemplate;
        [SerializeField] private UiInfoRow rowTemplate;
        [SerializeField] private TMP_Text emptyLabel;
        [SerializeField] private UiModal noticeModal;

        private readonly List<GameObject> items = new List<GameObject>();
        private readonly List<UiInfoRow> rows = new List<UiInfoRow>();
        private SearchLogDebouncer searchLog;
        private UiConfirmPrompt notice;

        public IReadOnlyList<UiInfoRow> Rows => rows;

        private void Awake()
        {
            sectionTemplate.gameObject.SetActive(false);
            rowTemplate.gameObject.SetActive(false);
            notice = new UiConfirmPrompt(noticeModal);
            searchLog = new SearchLogDebouncer(LogSearch);
            backButton.onClick.AddListener(GoBack);
            queryInput.onValueChanged.AddListener(OnQueryChanged);
            queryInput.onSubmit.AddListener(text => searchLog.Submit(text));
            CampusEventCache.Changed += Render;
            ArNavigationBridge.DestinationChoicesChanged += Render;
        }

        private void OnDestroy()
        {
            CampusEventCache.Changed -= Render;
            ArNavigationBridge.DestinationChoicesChanged -= Render;
        }

        private void Update()
        {
            searchLog.Tick(Time.realtimeSinceStartupAsDouble);
        }

        protected override void OnShow()
        {
            notice.Hide();
            searchLog.Reset();
            queryInput.SetTextWithoutNotify(string.Empty);
            CampusEventCache.Refresh();
            Render();
        }

        protected override void OnHide()
        {
            // Text typed just before leaving still counts as one search.
            searchLog.Submit(queryInput.text);
            searchLog.Reset();
        }

        /// <summary>Types <paramref name="query"/> as the user would (tests).</summary>
        public void SetQuery(string query)
        {
            queryInput.text = query ?? string.Empty;
        }

        private void OnQueryChanged(string query)
        {
            searchLog.Change(query, Time.realtimeSinceStartupAsDouble);
            Render();
        }

        private void Render()
        {
            Clear();
            string query = queryInput.text?.Trim() ?? string.Empty;
            IReadOnlyList<string> choices = ArNavigationBridge.DestinationChoices;
            bool searching = query.Length > 0;

            List<CampusEvent> events = Events(query);
            if (!searching && events.Count > 0)
            {
                AddSection(EventsSection);
                AddEvents(events);
            }

            List<string> places = DestinationChoices.Search(choices, query);
            if (places.Count > 0)
            {
                AddSection(searching ? ResultsSection : PlacesSection);
                foreach (string choice in places)
                {
                    string picked = choice;
                    AddRow(DestinationChoices.DisplayName(choice),
                        DestinationChoices.IsOutdoor(choice) ? OutdoorDetail : IndoorDetail,
                        null, null, () => Navigate(picked));
                }
            }

            if (searching && events.Count > 0)
            {
                AddSection(MatchingEventsSection);
                AddEvents(events);
            }

            bool nothing = rows.Count == 0;
            emptyLabel.text = searching ? NoMatchMessage : LoadingMessage;
            emptyLabel.gameObject.SetActive(nothing && (searching || choices.Count == 0));
        }

        /// <summary>Upcoming events, or those whose title, building or place matches the query.</summary>
        private static List<CampusEvent> Events(string query)
        {
            var result = new List<CampusEvent>();
            foreach (CampusEvent item in CampusEventCache.Events)
            {
                if (result.Count >= MaxEvents)
                {
                    break;
                }

                if (query.Length == 0
                    || DestinationChoices.Matches(item.title, query)
                    || DestinationChoices.Matches(item.buildingName, query)
                    || DestinationChoices.Matches(item.locationNote, query))
                {
                    result.Add(item);
                }
            }

            return result;
        }

        private void AddEvents(List<CampusEvent> events)
        {
            foreach (CampusEvent item in events)
            {
                CampusEvent picked = item;
                AddRow(item.title, CampusEventFormat.Detail(item),
                    item.isHappeningNow ? CampusEventFormat.HappeningNowLabel : null, HappeningNowColor,
                    () => NavigateToEvent(picked));
            }
        }

        private void NavigateToEvent(CampusEvent item)
        {
            IReadOnlyList<string> choices = ArNavigationBridge.DestinationChoices;
            string choice = DestinationChoices.FindBuilding(choices, item.buildingName)
                            ?? DestinationChoices.Find(choices, null, item.buildingId);
            if (choice == null)
            {
                notice.Ask(UnavailableTitle, UnavailableMessage, "Đóng", null, null);
                return;
            }

            Navigate(choice);
        }

        private void Navigate(string choice)
        {
            searchLog.Submit(queryInput.text);
            ArNavigationBridge.RequestNavigation(choice);
            UiBottomNav.Navigate(Navigation, UiBottomNav.ArTab);
        }

        private void LogSearch(string query)
        {
            List<string> results = DestinationChoices.Search(ArNavigationBridge.DestinationChoices, query, 1);
            string top = results.Count > 0 ? results[0] : null;
            NavigationTelemetry.LogSearch(
                query,
                top != null ? DestinationChoices.DisplayName(top) : null,
                top != null ? CampusPlaceInfo.BuildingIdForDestination(top) : null);
        }

        private void AddSection(string title)
        {
            TMP_Text label = Instantiate(sectionTemplate, listContent);
            label.name = "Section" + (items.Count + 1);
            label.text = title;
            label.gameObject.SetActive(true);
            items.Add(label.gameObject);
        }

        private void AddRow(string title, string detail, string badge, Color? badgeColor, System.Action onClick)
        {
            UiInfoRow row = Instantiate(rowTemplate, listContent);
            row.name = "Row" + (rows.Count + 1);
            row.gameObject.SetActive(true);
            row.Bind(title, detail, badge, badgeColor);
            row.Clicked += onClick;
            rows.Add(row);
            items.Add(row.gameObject);
        }

        private void Clear()
        {
            foreach (GameObject item in items)
            {
                if (item != null)
                {
                    UiGameObjects.Discard(item);
                }
            }

            items.Clear();
            rows.Clear();
        }
    }
}
