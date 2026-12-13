using System.Collections.Generic;
using ARNavB9V2.UI;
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
        [Tooltip("Introduction and history of the selected place from the admin page (campus map): two lines, then \"…\".")]
        [SerializeField] private TMP_Text placeInfoLabel;
        [Tooltip("Height of the description's two lines (frame units); a one-line text gets a one-line box.")]
        [SerializeField] private float placeInfoMaxHeight = 36f;
        [Tooltip("Lines of the description shown before \"…\" (TextMesh Pro does not save maxVisibleLines, so it is set here).")]
        [SerializeField] private int placeInfoMaxLines = 2;
        [Tooltip("\"Xem thông tin tòa\": opens the full description; shown only when the place has one.")]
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
        private string shownPlaceInfo;
        private bool wasArrived;
        private string arrivalPopupShownFor;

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
            cancelButton.onClick.AddListener(() => model?.CancelNavigation());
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
        }

        /// <summary>True while the destination picker or the research panel covers the screen.</summary>
        public bool OverlayOpen => researchPanel.activeSelf || picker.IsVisible || PlaceInfoOpen;

        /// <summary>True while the place information popup is open.</summary>
        public bool PlaceInfoOpen => placeInfoPanel != null && placeInfoPanel.activeSelf;

        private void OnEnable()
        {
            ArNavigationBridge.VisibilityChanged += OnBridgeChanged;
            ArNavigationBridge.ClearRouteRequested += OnClearRouteRequested;
            ArNavigationBridge.RescanRequested += OnRescanRequested;
            CampusPlaceInfo.Changed += Render;
            OnBridgeChanged();
        }

        private void OnDisable()
        {
            ArNavigationBridge.VisibilityChanged -= OnBridgeChanged;
            ArNavigationBridge.ClearRouteRequested -= OnClearRouteRequested;
            ArNavigationBridge.RescanRequested -= OnRescanRequested;
            CampusPlaceInfo.Changed -= Render;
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

            model.StartNavigation();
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

            string info = CampusPlaceInfo.ForDestination(model.SelectedDestination);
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
                && !string.IsNullOrEmpty(CampusPlaceInfo.ForDestination(destination)) && IsShown && !OverlayOpen)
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
                if (picked.Length > 0 && picked[0] >= 0 && picked[0] < options.Count)
                {
                    model?.SelectDestination(options[picked[0]]);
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
            ShowPlaceInfoOnArrival(state);
            ArNavigationBridge.PublishDestination(state.CancelVisible ? state.ActiveDestination : string.Empty);
        }

        /// <summary>
        /// Shows the selected place's description in at most two lines ending in "…" (set on the label), the box only
        /// as tall as the text needs.
        /// </summary>
        private void RenderPlaceInfo()
        {
            if (placeInfoLabel == null)
            {
                return;
            }

            string info = CampusPlaceInfo.ForDestination(model.SelectedDestination);
            bool visible = !string.IsNullOrEmpty(info);
            placeInfoLabel.gameObject.SetActive(visible);
            if (placeInfoButton != null)
            {
                placeInfoButton.gameObject.SetActive(visible);
            }
            if (!visible || info == shownPlaceInfo)
            {
                shownPlaceInfo = visible ? info : null;
                return;
            }

            shownPlaceInfo = info;
            placeInfoLabel.maxVisibleLines = placeInfoMaxLines;
            placeInfoLabel.text = info;

            float width = ((RectTransform)placeInfoLabel.transform).rect.width;
            float textHeight = width > 0f ? Mathf.Ceil(placeInfoLabel.GetPreferredValues(info, width, 0f).y) : 0f;
            float boxHeight = textHeight > 0f ? Mathf.Min(textHeight, placeInfoMaxHeight) : placeInfoMaxHeight;
            var element = placeInfoLabel.GetComponent<LayoutElement>();
            if (element != null)
            {
                element.minHeight = boxHeight;
                element.preferredHeight = boxHeight;
            }
        }

        /// <summary>Height of the description after the last render (frame units); 0 when hidden.</summary>
        public float PlaceInfoHeight
        {
            get
            {
                if (placeInfoLabel == null || !placeInfoLabel.gameObject.activeSelf)
                {
                    return 0f;
                }

                var element = placeInfoLabel.GetComponent<LayoutElement>();
                return element != null ? element.preferredHeight : 0f;
            }
        }

        private void RenderMinimap(B9NavigationHudState state)
        {
            ArNavigationBridge.PublishMinimapExpanded(state.MinimapExpanded);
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
            model?.CancelNavigation();
        }

        private void OnRescanRequested()
        {
            model?.RetryVps();
        }
    }
}
