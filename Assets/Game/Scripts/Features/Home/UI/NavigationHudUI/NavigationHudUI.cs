using System.Collections.Generic;
using ARNavB9V2.UI;
using Game.Features.Events;
using Game.Features.Telemetry;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Home
{
    /// <summary>
    /// The guidance overlay of the B9 navigation scene, drawn with uGUI: a status card (what to do, tracking,
    /// where the route goes), a round minimap that expands on tap, the destination picker with start / cancel /
    /// exit, and a research panel (HARMONY version, trial log, CSV export). It only draws
    /// <see cref="IB9NavigationHudModel"/> and forwards taps to it; the navigation rules stay in <see cref="B9NavigationHud"/>.
    /// Inside the app shell it leaves the top bar and the assistant to <see cref="ArHudUI"/> and hides its own cancel button.
    /// </summary>
    public class NavigationHudUI : MonoBehaviour
    {
        public const string PickerTitle = "Chọn điểm đến";
        public const string NoDestinationLabel = "Chọn điểm đến";

        /// <summary>A destination asked for by an app page that the list still does not offer after this long is dropped.</summary>
        public const float PendingNavigationTimeoutSeconds = 30f;

        /// <summary>How often the camera position is sampled for the walked distance of a trip.</summary>
        private const float DistanceSampleSeconds = 0.2f;

        [Tooltip("HUD logic in the navigation scene. Found at start when empty.")]
        [SerializeField] private B9NavigationHud hud;
        [SerializeField] private Canvas canvas;

        [Header("Status")]
        [SerializeField] private RectTransform statusCard;
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private TMP_Text detailLabel;
        [SerializeField] private TMP_Text summaryLabel;
        [SerializeField] private Button researchButton;
        [SerializeField] private Button retryButton;

        [Header("Minimap")]
        [SerializeField] private RectTransform minimapFrame;
        [SerializeField] private Button minimapButton;
        [SerializeField] private RawImage minimapImage;
        [SerializeField] private TMP_Text minimapHint;

        [Header("Destination")]
        [SerializeField] private RectTransform destinationPanel;
        [SerializeField] private Button destinationField;
        [SerializeField] private TMP_Text destinationLabel;
        [Tooltip("\"Xem thông tin tòa\": opens the place's introduction and history (admin page) in a popup; shown only when the place has one.")]
        [SerializeField] private Button placeInfoButton;
        [SerializeField] private Button startButton;
        [SerializeField] private GameObject actionsRow;
        [SerializeField] private Button cancelButton;
        [SerializeField] private Button exitButton;
        [SerializeField] private UiPickerSheet picker;

        [Header("Place information popup")]
        [SerializeField] private GameObject placeInfoPanel;
        [SerializeField] private TMP_Text placeInfoTitle;
        [SerializeField] private TMP_Text placeInfoBody;
        [SerializeField] private ScrollRect placeInfoScroll;
        [SerializeField] private Button placeInfoCloseButton;
        [SerializeField] private Button placeInfoDoneButton;
        [SerializeField] private Button placeInfoScrim;

        [Header("Research")]
        [SerializeField] private GameObject researchPanel;
        [SerializeField] private Button researchCloseButton;
        [SerializeField] private TMP_Text harmonyLabel;
        [SerializeField] private RectTransform versionGrid;
        [SerializeField] private Button versionTemplate;
        [SerializeField] private TMP_Text experimentLabel;
        [SerializeField] private Button markerButton;
        [SerializeField] private Button trialButton;
        [SerializeField] private TMP_Text trialLabel;
        [SerializeField] private Button exportButton;

        [Header("Layout (frame units)")]
        [Tooltip("Status card top inside the app shell, below the AR page's buttons.")]
        [SerializeField] private float shellTop = 104f;
        [Tooltip("Status card top when the navigation scene runs alone: 20 below the frame's 44-unit status bar.")]
        [SerializeField] private float standaloneTop = 64f;
        [Tooltip("Destination panel bottom inside the app shell, above the assistant and its search bar.")]
        [SerializeField] private float shellBottom = 124f;
        [Tooltip("Destination panel bottom when the navigation scene runs alone: 20 above the frame's 34-unit home bar.")]
        [SerializeField] private float standaloneBottom = 54f;
        [SerializeField] private float sideMargin = 16f;
        [SerializeField] private float minimapGap = 12f;
        [SerializeField] private float minimapSize = 96f;
        [SerializeField] private float expandedMinimapSize = 300f;

        [Tooltip("Canvas order while the picker or research panel is open: above AppCanvas (100), so the AR page's assistant does not cover them.")]
        [SerializeField] private int overlaySortingOrder = 150;

        private readonly List<Button> versionButtons = new List<Button>();
        private readonly List<string> versionCodes = new List<string>();
        private IB9NavigationHudModel model;
        private int baseSortingOrder;
        private bool wasArrived;
        private string arrivalPopupShownFor;
        private float nextDistanceSample;

        public IB9NavigationHudModel Model => model;

        public bool IsShown => canvas == null || canvas.enabled;

        private void Awake()
        {
            researchButton.onClick.AddListener(OpenResearch);
            researchCloseButton.onClick.AddListener(CloseResearch);
            retryButton.onClick.AddListener(() => model?.RetryVps());
            minimapButton.onClick.AddListener(() => model?.ToggleMinimap());
            destinationField.onClick.AddListener(OpenPicker);
            startButton.onClick.AddListener(StartOrPick);
            cancelButton.onClick.AddListener(CancelRoute);
            exitButton.onClick.AddListener(() => model?.ExitBuilding());
            markerButton.onClick.AddListener(() => model?.AddResearchMarker());
            trialButton.onClick.AddListener(() => model?.ToggleTrial());
            exportButton.onClick.AddListener(() => model?.ExportLogs());
            versionTemplate.gameObject.SetActive(false);
            researchPanel.SetActive(false);
            if (placeInfoPanel != null)
            {
                placeInfoButton.onClick.AddListener(OpenPlaceInfo);
                placeInfoCloseButton.onClick.AddListener(ClosePlaceInfo);
                placeInfoDoneButton.onClick.AddListener(ClosePlaceInfo);
                placeInfoScrim.onClick.AddListener(ClosePlaceInfo);
                placeInfoPanel.SetActive(false);
            }
            if (canvas != null && !canvas.isRootCanvas)
            {
                // Nested under another canvas (previews, tests) the order only counts with an override.
                canvas.overrideSorting = true;
            }

            baseSortingOrder = canvas != null ? canvas.sortingOrder : 0;
        }

        private void Update()
        {
            UpdateSorting();
            SampleWalkedDistance();
        }

        /// <summary>True while the destination picker or the research panel covers the screen.</summary>
        public bool OverlayOpen => researchPanel.activeSelf || picker.IsVisible || PlaceInfoOpen;

        /// <summary>True while the place information popup is open.</summary>
        public bool PlaceInfoOpen => placeInfoPanel != null && placeInfoPanel.activeSelf;

        private void OnEnable()
        {
            ArNavigationBridge.VisibilityChanged += OnBridgeChanged;
            ArNavigationBridge.ClearRouteRequested += OnClearRouteRequested;
            ArNavigationBridge.NavigationRequested += ConsumePendingNavigation;
            CampusPlaceInfo.Changed += Render;
            CampusEventCache.Changed += Render;
            OnBridgeChanged();
        }

        private void OnDisable()
        {
            ArNavigationBridge.VisibilityChanged -= OnBridgeChanged;
            ArNavigationBridge.ClearRouteRequested -= OnClearRouteRequested;
            ArNavigationBridge.NavigationRequested -= ConsumePendingNavigation;
            CampusPlaceInfo.Changed -= Render;
            CampusEventCache.Changed -= Render;
            ArNavigationBridge.SetHudOverlayOpen(false);
        }

        private void Start()
        {
            if (model != null)
            {
                return;
            }

            if (hud == null)
            {
                hud = FindFirstObjectByType<B9NavigationHud>(FindObjectsInactive.Include);
            }

            if (hud != null)
            {
                Bind(hud);
            }
            else
            {
                Debug.LogWarning("[NavigationHudUI] No B9NavigationHud in the loaded scenes; the overlay stays empty.");
            }
        }

        private void OnDestroy()
        {
            if (model != null)
            {
                model.Changed -= Render;
            }
        }

        /// <summary>Draws <paramref name="source"/> and sends the taps to it (the scene's HUD, or a fake in tests).</summary>
        public void Bind(IB9NavigationHudModel source)
        {
            if (model != null)
            {
                model.Changed -= Render;
            }

            model = source;
            if (model != null)
            {
                model.Changed += Render;
            }

            BuildVersionButtons();
            Render();
        }

        /// <summary>"Bắt đầu": guides to the chosen destination, or opens the picker when none is chosen yet.</summary>
        public void StartOrPick()
        {
            if (model == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(model.SelectedDestination))
            {
                OpenPicker();
                return;
            }

            // The trip is opened before the command, so a refresh it causes cannot close it with a stale state.
            TrackStart(model.SelectedDestination);
            model.StartNavigation();
        }

        /// <summary>
        /// Guides to <paramref name="choice"/> for an app page (route history, events, place search): selects it, or
        /// starts again when it is already selected. False when the list does not offer it.
        /// </summary>
        public bool StartTo(string choice)
        {
            if (model == null || !Offers(choice))
            {
                return false;
            }

            TrackStart(choice);
            if (string.Equals(choice, model.SelectedDestination, System.StringComparison.Ordinal))
            {
                model.StartNavigation();
            }
            else
            {
                model.SelectDestination(choice);
            }

            return true;
        }

        /// <summary>"Hủy" here or "Xóa chỉ đường" on the AR page: the trip ends unfinished.</summary>
        public void CancelRoute()
        {
            NavigationTelemetry.Tracker.Cancel();
            model?.CancelNavigation();
        }

        public void OpenResearch()
        {
            researchPanel.SetActive(true);
            researchPanel.transform.SetAsLastSibling();
            UpdateSorting();
        }

        public void CloseResearch()
        {
            researchPanel.SetActive(false);
            UpdateSorting();
        }

        /// <summary>Opens the popup with the selected place's full introduction and history; does nothing without one.</summary>
        public void OpenPlaceInfo()
        {
            if (placeInfoPanel == null || model == null)
            {
                return;
            }

            string info = PlaceInfoText(model.SelectedDestination);
            if (string.IsNullOrEmpty(info))
            {
                return;
            }

            placeInfoTitle.text = CampusPlaceInfo.PlaceName(model.SelectedDestination);
            placeInfoBody.text = info;
            placeInfoPanel.SetActive(true);
            placeInfoPanel.transform.SetAsLastSibling();
            if (placeInfoScroll != null)
            {
                placeInfoScroll.verticalNormalizedPosition = 1f;
            }

            UpdateSorting();
        }

        public void ClosePlaceInfo()
        {
            if (placeInfoPanel == null)
            {
                return;
            }

            placeInfoPanel.SetActive(false);
            UpdateSorting();
        }

        /// <summary>On reaching the destination the place's information opens once by itself, so the user reads it there.</summary>
        private void ShowPlaceInfoOnArrival(B9NavigationHudState state)
        {
            bool arrived = state.Arrived;
            string destination = model.SelectedDestination;
            if (arrived && !wasArrived && destination != arrivalPopupShownFor
                && HasPlaceInfo(destination) && IsShown && !OverlayOpen)
            {
                arrivalPopupShownFor = destination;
                OpenPlaceInfo();
            }

            if (!arrived && destination != arrivalPopupShownFor)
            {
                arrivalPopupShownFor = null;
            }

            wasArrived = arrived;
        }

        public void OpenPicker()
        {
            if (model == null || model.DestinationChoices.Count == 0)
            {
                return;
            }

            var options = new List<string>(model.DestinationChoices);
            var column = new UiPickerSheet.Column { Options = options, Selected = Mathf.Max(0, options.IndexOf(model.SelectedDestination)) };
            picker.Show(PickerTitle, new List<UiPickerSheet.Column> { column }, picked =>
            {
                if (picked.Length > 0 && picked[0] >= 0 && picked[0] < options.Count && model != null)
                {
                    string choice = options[picked[0]];
                    // Picking the destination already selected changes nothing; another one starts a new trip.
                    if (!string.Equals(choice, model.SelectedDestination, System.StringComparison.Ordinal))
                    {
                        TrackStart(choice);
                    }

                    model.SelectDestination(choice);
                }
            });
            UpdateSorting();
        }

        /// <summary>Redraws everything from the model's current state.</summary>
        public void Render()
        {
            ApplyLayout();
            ApplyVisibility();
            if (model == null)
            {
                return;
            }

            B9NavigationHudState state = model.State;
            statusLabel.text = state.Status;
            detailLabel.text = state.Detail;
            summaryLabel.text = state.Summary;
            retryButton.gameObject.SetActive(state.RetryVisible);

            destinationLabel.text = string.IsNullOrEmpty(model.SelectedDestination) ? NoDestinationLabel : model.SelectedDestination;
            RenderPlaceInfo();
            startButton.gameObject.SetActive(state.StartVisible);
            // The AR page has its own "Xóa chỉ đường"; a second cancel button would only confuse.
            cancelButton.gameObject.SetActive(state.CancelVisible && !ArNavigationBridge.ShellAttached);
            exitButton.gameObject.SetActive(state.ExitVisible);
            actionsRow.SetActive(cancelButton.gameObject.activeSelf || exitButton.gameObject.activeSelf);

            RenderMinimap(state);
            RenderResearch(state);
            TrackArrival(state);
            ShowPlaceInfoOnArrival(state);
            ArNavigationBridge.PublishDestination(state.CancelVisible ? state.ActiveDestination : string.Empty);
            ArNavigationBridge.PublishDestinationChoices(model.DestinationChoices);
            ConsumePendingNavigation();
        }

        /// <summary>
        /// The popup's text: the place's introduction from the admin page, then its upcoming events (with "Đang diễn ra"
        /// for those running now). Empty when there is neither.
        /// </summary>
        public static string PlaceInfoText(string choice)
        {
            string info = CampusPlaceInfo.FullForDestination(choice);
            List<CampusEvent> events = CampusEventCache.ForBuilding(
                CampusPlaceInfo.BuildingIdForDestination(choice), CampusPlaceInfo.PlaceName(choice));
            string section = CampusEventFormat.Section(events);
            if (string.IsNullOrEmpty(section))
            {
                return info;
            }

            return string.IsNullOrEmpty(info) ? section : info + "\n\n" + section;
        }

        private static bool HasPlaceInfo(string choice)
        {
            return !string.IsNullOrEmpty(PlaceInfoText(choice));
        }

        private bool Offers(string choice)
        {
            if (model == null || string.IsNullOrWhiteSpace(choice))
            {
                return false;
            }

            foreach (string offered in model.DestinationChoices)
            {
                if (string.Equals(offered, choice, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Starts a trip an app page asked for once the destination list offers it; stale requests are dropped.</summary>
        private void ConsumePendingNavigation()
        {
            string pending = ArNavigationBridge.PendingNavigation;
            if (pending == null || model == null)
            {
                return;
            }

            if (Offers(pending))
            {
                ArNavigationBridge.TakePendingNavigation();
                StartTo(pending);
            }
            else if (ArNavigationBridge.PendingNavigationAge > PendingNavigationTimeoutSeconds)
            {
                ArNavigationBridge.TakePendingNavigation();
                Debug.LogWarning("[NavigationHudUI] " + pending + " is not in the destination list; the request was dropped.");
            }
        }

        private static void TrackStart(string choice)
        {
            if (string.IsNullOrWhiteSpace(choice))
            {
                return;
            }

            NavigationTelemetry.Tracker.Start(
                DestinationChoices.DisplayName(choice),
                CampusPlaceInfo.BuildingIdForDestination(choice),
                null);
        }

        /// <summary>Ends the running trip on arrival and tells the app shell (which may then offer the feedback form).</summary>
        private static void TrackArrival(B9NavigationHudState state)
        {
            NavigationSessionTracker tracker = NavigationTelemetry.Tracker;
            bool wasActive = tracker.Active;
            string destination = tracker.DestinationName;
            string buildingId = tracker.BuildingId;
            tracker.UpdateArrived(state.Arrived);
            if (wasActive && !tracker.Active)
            {
                ArNavigationBridge.ReportArrival(destination, buildingId);
            }
        }

        private void SampleWalkedDistance()
        {
            NavigationSessionTracker tracker = NavigationTelemetry.Tracker;
            if (!tracker.Active || Time.unscaledTime < nextDistanceSample)
            {
                return;
            }

            nextDistanceSample = Time.unscaledTime + DistanceSampleSeconds;
            Camera camera = Camera.main;
            if (camera != null)
            {
                tracker.SamplePosition(camera.transform.position);
            }
        }

        /// <summary>
        /// "Xem thông tin tòa" shows when the selected place has an introduction on the admin page; the text itself
        /// is only read in the popup, so the panel over the camera stays small.
        /// </summary>
        private void RenderPlaceInfo()
        {
            if (placeInfoButton != null)
            {
                placeInfoButton.gameObject.SetActive(HasPlaceInfo(model.SelectedDestination));
            }
        }

        private void RenderMinimap(B9NavigationHudState state)
        {
            Texture texture = model.MinimapTexture;
            minimapImage.texture = texture;
            minimapImage.color = texture != null ? Color.white : UiTheme.Surface;
            minimapHint.text = state.MinimapHint;

            float size = state.MinimapExpanded ? expandedMinimapSize : minimapSize;
            minimapFrame.sizeDelta = new Vector2(size, size);
            var parent = (RectTransform)minimapFrame.parent;
            float x = state.MinimapExpanded ? -(parent.rect.width - size) * 0.5f : -sideMargin;
            minimapFrame.anchoredPosition = new Vector2(x, minimapFrame.anchoredPosition.y);
            minimapFrame.SetAsLastSibling();
            researchPanel.transform.SetAsLastSibling();
            if (placeInfoPanel != null)
            {
                placeInfoPanel.transform.SetAsLastSibling();
            }

            picker.transform.SetAsLastSibling();
        }

        private void RenderResearch(B9NavigationHudState state)
        {
            harmonyLabel.text = FormatHarmony(state.HarmonyProfile);
            experimentLabel.text = state.Experiment;
            trialLabel.text = state.ExperimentToggleLabel;
            trialButton.interactable = state.ExperimentToggleEnabled;
            markerButton.interactable = state.MarkerEnabled;
            exportButton.interactable = state.ExportEnabled;

            for (int i = 0; i < versionButtons.Count; i++)
            {
                bool selected = versionCodes[i] == state.ActiveVersionCode;
                versionButtons[i].targetGraphic.color = selected ? UiTheme.Accent : UiTheme.Surface;
            }
        }

        /// <summary>
        /// The profile marks enabled parts with "✓", which neither the UI font nor its Liberation fallback can draw;
        /// a green dot (in Liberation) stands in for it on screen.
        /// </summary>
        public static string FormatHarmony(string profile)
        {
            return string.IsNullOrEmpty(profile) ? string.Empty : profile.Replace("✓", "<color=#8CEBB8>●</color>");
        }

        private void BuildVersionButtons()
        {
            foreach (Button button in versionButtons)
            {
                if (button != null)
                {
                    UiGameObjects.Discard(button.gameObject);
                }
            }

            versionButtons.Clear();
            versionCodes.Clear();
            if (model == null)
            {
                return;
            }

            foreach (string code in model.HarmonyVersionCodes)
            {
                Button button = Instantiate(versionTemplate, versionGrid, false);
                button.name = "Version_" + code;
                button.gameObject.SetActive(true);
                button.GetComponentInChildren<TMP_Text>(true).text = code;
                string picked = code;
                button.onClick.AddListener(() => model?.SelectHarmonyVersion(picked));
                versionButtons.Add(button);
                versionCodes.Add(code);
            }
        }

        /// <summary>Inside the shell the card and panel move clear of the AR page's buttons and assistant.</summary>
        private void ApplyLayout()
        {
            bool shell = ArNavigationBridge.ShellAttached;
            float top = shell ? shellTop : standaloneTop;
            statusCard.anchoredPosition = new Vector2(statusCard.anchoredPosition.x, -top);
            float belowCard = top + statusCard.sizeDelta.y + minimapGap;
            minimapFrame.anchoredPosition = new Vector2(minimapFrame.anchoredPosition.x, -belowCard);
            var retry = (RectTransform)retryButton.transform;
            retry.anchoredPosition = new Vector2(retry.anchoredPosition.x, -belowCard);
            destinationPanel.anchoredPosition = new Vector2(destinationPanel.anchoredPosition.x, shell ? shellBottom : standaloneBottom);
        }

        private void UpdateSorting()
        {
            if (canvas == null)
            {
                return;
            }

            ArNavigationBridge.SetHudOverlayOpen(OverlayOpen);
            int order = OverlayOpen ? overlaySortingOrder : baseSortingOrder;
            if (canvas.sortingOrder != order)
            {
                canvas.sortingOrder = order;
            }
        }

        private void ApplyVisibility()
        {
            if (canvas != null)
            {
                canvas.enabled = ArNavigationBridge.HudVisible;
            }
        }

        private void OnBridgeChanged()
        {
            Render();
        }

        private void OnClearRouteRequested()
        {
            CancelRoute();
        }
    }
}
