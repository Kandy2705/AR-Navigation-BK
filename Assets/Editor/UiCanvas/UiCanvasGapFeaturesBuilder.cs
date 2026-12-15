#if UNITY_EDITOR
using System.IO;
using Game.Features.Feedback;
using Game.Features.Home;
using Game.Features.RouteHistory;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static Game.Foundation.UI.EditorTools.UiCanvasBuilderKit;
using static Game.Foundation.UI.EditorTools.UiCanvasListKit;

namespace Game.Foundation.UI.EditorTools
{
    /// <summary>
    /// The screens added with the thesis gap features: "Tìm địa điểm" (destination search and upcoming events),
    /// "Lộ trình gần đây" (route history) and "Gửi góp ý" (feedback). Same 375 x 812 frame and shared pieces as the
    /// phase 4-7 screens. Run through Tools/UI Canvas/Run Gap Features Setup.
    /// </summary>
    public static class UiCanvasGapFeaturesBuilder
    {
        public const string PlaceSearchName = "PlaceSearchUI";
        public const string RouteHistoryName = "RouteHistoryUI";
        public const string FeedbackName = "FeedbackUI";

        private const float InfoRowHeight = 72f;
        private const float StarSize = 44f;
        private const float StarGap = 8f;
        private static readonly Color StarOff = new Color(0.33f, 0.33f, 0.36f, 1f);

        [MenuItem("Tools/UI Canvas/Build Gap Feature Screens")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[UiCanvas] Stop Play mode before building the gap feature screens.");
                return;
            }

            UiCanvasAuthBuilder.EnsureStatusOverlay();
            EnsureConfirmSheet();
            EnsureBusyOverlay();
            BuildPlaceSearch();
            BuildRouteHistory();
            BuildFeedback();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[UiCanvas] Place search, route history and feedback prefabs built");
        }

        private static void BuildPlaceSearch()
        {
            var page = NewPage<PlaceSearchUI>(PlaceSearchName);
            SetPageId(page, PageID.PlaceSearch);
            AddBackground(page.transform, UiTheme.BackgroundDeep);

            RectTransform content = NewStretch(page.transform, "Content");
            content.gameObject.AddComponent<UiSafeArea>();

            Button back = AddIconButton(content, "BackButton", Icon(UiCanvasPaths.BackIconFile),
                TopLeft, new Vector2(9.5f, -(TitleCenterY - 20f)), new Vector2(40f, 40f), new Vector2(24f, 24f), Color.white);
            RectTransform box = NewRect(content, "QueryBox", TopLeft, new Vector2(60f, -(TitleCenterY - 28f)), new Vector2(299f, 56f));
            AddImage(box, Rounded16(), UiTheme.SurfaceAlt, Image.Type.Sliced);
            RectTransform outline = NewStretch(box, "Outline");
            AddImage(outline, Icon(UiCanvasPaths.OutlineR16File), UiTheme.Border, Image.Type.Sliced);
            TMP_InputField query = AddTmpInput(box, "Input", "Tìm tòa nhà, phòng học…", "Light", 14f, new Vector2(16f, 16f), TextAlignmentOptions.MidlineLeft);

            RectTransform list = AddListArea(content, "List", 128f, 0f, 10f, SideMargin);
            TextMeshProUGUI section = AddSectionTemplate(list);
            UiInfoRow row = AddInfoRowTemplate(list);

            TextMeshProUGUI empty = AddText(content, "EmptyLabel", PlaceSearchUI.NoMatchMessage, "Light", 16f, UiTheme.Placeholder,
                TextAlignmentOptions.Center, Middle, new Vector2(0f, 40f), new Vector2(300f, 48f));
            empty.gameObject.SetActive(false);

            UiModal notice = AddConfirmSheet(page.transform);

            SetReference(page, "backButton", back);
            SetReference(page, "queryInput", query);
            SetReference(page, "listContent", list);
            SetReference(page, "sectionTemplate", section);
            SetReference(page, "rowTemplate", row);
            SetReference(page, "emptyLabel", empty);
            SetReference(page, "noticeModal", notice);
            Save(page.gameObject, PlaceSearchName);
        }

        private static void BuildRouteHistory()
        {
            var page = NewPage<RouteHistoryUI>(RouteHistoryName);
            SetPageId(page, PageID.RouteHistory);
            AddBackground(page.transform, UiTheme.BackgroundDeep);

            RectTransform content = NewStretch(page.transform, "Content");
            content.gameObject.AddComponent<UiSafeArea>();

            Button back = AddTitleBar(content, "Lộ trình gần đây");
            Button clear = AddCornerIconButton(content, "ClearButton", Icon(UiCanvasIconGenerator.Trash),
                new Vector2(1f, 1f), new Vector2(-13f, -(TitleCenterY - 20f)));

            RectTransform list = AddListArea(content, "List", 124f, 0f, 12f, SideMargin);
            UiInfoRow row = AddInfoRowTemplate(list);

            TextMeshProUGUI empty = AddText(content, "EmptyLabel", RouteHistoryUI.EmptyMessage, "Light", 16f, UiTheme.Placeholder,
                TextAlignmentOptions.Center, Middle, new Vector2(0f, 40f), new Vector2(300f, 48f));
            empty.gameObject.SetActive(false);

            UiModal confirm = AddConfirmSheet(page.transform);
            UiBusyOverlay busy = AddBusyOverlay(page.transform);

            SetReference(page, "backButton", back);
            SetReference(page, "clearButton", clear);
            SetReference(page, "listContent", list);
            SetReference(page, "rowTemplate", row);
            SetReference(page, "emptyLabel", empty);
            SetReference(page, "confirmModal", confirm);
            SetReference(page, "busy", busy);
            Save(page.gameObject, RouteHistoryName);
        }

        private static void BuildFeedback()
        {
            var page = NewPage<FeedbackUI>(FeedbackName);
            SetPageId(page, PageID.Feedback);
            AddBackground(page.transform, UiTheme.BackgroundDeep);

            RectTransform content = NewStretch(page.transform, "Content");
            content.gameObject.AddComponent<UiSafeArea>();

            Button back = AddTitleBar(content, "Gửi góp ý");

            AddFormLabel(content, "RatingTitle", "Bạn đánh giá ứng dụng thế nào?", 120f);
            UiStarRating stars = AddStarRow(content, 152f);
            TextMeshProUGUI ratingLabel = AddText(content, "RatingLabel", "Chạm vào sao để đánh giá", "Light", 14f, UiTheme.TextSubtitle,
                TextAlignmentOptions.Center, TopCenter, new Vector2(0f, -202f), new Vector2(ContentWidth, 22f));

            AddFormLabel(content, "CategoryTitle", "Chủ đề", 238f);
            UiChipRow chips = AddChipRow(content, "CategoryChips", 266f, SupportChips);

            AddFormLabel(content, "ContentTitle", "Nội dung góp ý (không bắt buộc)", 332f);
            RectTransform box = NewRect(content, "ContentBox", TopLeft, new Vector2(SideMargin, -362f), new Vector2(ContentWidth, 160f));
            AddImage(box, Rounded16(), UiTheme.SurfaceAlt, Image.Type.Sliced);
            RectTransform outline = NewStretch(box, "Outline");
            AddImage(outline, Icon(UiCanvasPaths.OutlineR16File), UiTheme.Border, Image.Type.Sliced);
            TMP_InputField input = AddTmpInput(box, "Input", "Chia sẻ thêm để chúng tôi cải thiện ứng dụng…", "Light", 14f,
                new Vector2(14f, 14f), TextAlignmentOptions.TopLeft);
            input.lineType = TMP_InputField.LineType.MultiLineNewline;
            input.characterLimit = FeedbackForm.MaxContentLength;
            RectTransform area = input.textViewport;
            area.offsetMin = new Vector2(14f, 12f);
            area.offsetMax = new Vector2(-14f, -12f);

            TextMeshProUGUI counter = AddText(content, "CounterLabel", "0/" + FeedbackForm.MaxContentLength, "Regular", 12f, UiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, TopLeft, new Vector2(SideMargin, -528f), new Vector2(ContentWidth, 18f));
            TextMeshProUGUI error = AddErrorLabel(content, 552f);

            Button send = AddPillButton(content, "SendButton", "Gửi góp ý", UiTheme.Primary,
                BottomCenter, new Vector2(0f, 32f), ContentWidth);

            UiBusyOverlay busy = AddBusyOverlay(page.transform);
            UiStatusOverlay success = AddStatusOverlay(page.transform);

            SetReference(page, "backButton", back);
            SetReference(page, "starRating", stars);
            SetReference(page, "ratingLabel", ratingLabel);
            SetReference(page, "categoryChips", chips);
            SetReference(page, "contentInput", input);
            SetReference(page, "counterLabel", counter);
            SetReference(page, "errorLabel", error);
            SetReference(page, "sendButton", send);
            SetReference(page, "busy", busy);
            SetReference(page, "successOverlay", success);
            Save(page.gameObject, FeedbackName);
        }

        // ---------------------------------------------------------------- pieces

        private static void AddFormLabel(Transform parent, string name, string text, float top)
        {
            AddText(parent, name, text, "Regular", 16f, UiTheme.TextTitle, TextAlignmentOptions.MidlineLeft,
                TopLeft, new Vector2(SideMargin, -top), new Vector2(ContentWidth, 24f));
        }

        /// <summary>Five star buttons, centered, each a 44 px tap target with a tinted star.</summary>
        private static UiStarRating AddStarRow(Transform parent, float top)
        {
            const int count = 5;
            float width = count * StarSize + (count - 1) * StarGap;
            RectTransform row = NewRect(parent, "Stars", TopCenter, new Vector2(0f, -top), new Vector2(width, StarSize));
            var rating = row.gameObject.AddComponent<UiStarRating>();

            var buttons = new Button[count];
            var icons = new Image[count];
            for (int i = 0; i < count; i++)
            {
                RectTransform star = NewRect(row, "Star" + (i + 1), TopLeft, new Vector2(i * (StarSize + StarGap), 0f), new Vector2(StarSize, StarSize));
                Image hit = AddImage(star, null, Color.clear);
                hit.raycastTarget = true;
                buttons[i] = star.gameObject.AddComponent<Button>();
                buttons[i].targetGraphic = hit;
                buttons[i].transition = Selectable.Transition.None;
                RectTransform icon = NewRect(star, "Icon", Middle, Vector2.zero, new Vector2(34f, 34f));
                icons[i] = AddImage(icon, Icon(UiCanvasIconGenerator.Star), StarOff);
            }

            var serialized = new SerializedObject(rating);
            SerializedProperty starArray = serialized.FindProperty("stars");
            SerializedProperty iconArray = serialized.FindProperty("icons");
            starArray.arraySize = count;
            iconArray.arraySize = count;
            for (int i = 0; i < count; i++)
            {
                starArray.GetArrayElementAtIndex(i).objectReferenceValue = buttons[i];
                iconArray.GetArrayElementAtIndex(i).objectReferenceValue = icons[i];
            }

            serialized.FindProperty("offColor").colorValue = StarOff;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return rating;
        }

        /// <summary>Hidden heading the place search clones above each group ("Sự kiện sắp diễn ra", "Địa điểm").</summary>
        private static TextMeshProUGUI AddSectionTemplate(RectTransform listContent)
        {
            TextMeshProUGUI label = AddText(listContent, "SectionTemplate", "Mục", "SemiBold", 14f, UiTheme.TextSubtitle,
                TextAlignmentOptions.BottomLeft, TopLeft, Vector2.zero, new Vector2(ContentWidth, 28f));
            label.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
            label.gameObject.SetActive(false);
            return label;
        }

        /// <summary>
        /// The hidden row the place search and route history lists clone: title, a second line, and a coloured badge
        /// on the right ("Đã đến", "Đang diễn ra").
        /// </summary>
        public static UiInfoRow AddInfoRowTemplate(RectTransform listContent)
        {
            var root = new GameObject("RowTemplate", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(listContent, false);
            root.gameObject.AddComponent<LayoutElement>().preferredHeight = InfoRowHeight;
            var row = root.gameObject.AddComponent<UiInfoRow>();

            Image surface = AddImage(root, Rounded16(), UiTheme.Surface, Image.Type.Sliced);
            surface.raycastTarget = true;
            var open = root.gameObject.AddComponent<Button>();
            open.targetGraphic = surface;
            open.transition = Selectable.Transition.None;

            RectTransform block = NewStretch(root, "Text");
            block.offsetMin = new Vector2(16f, 0f);
            block.offsetMax = new Vector2(-112f, 0f);
            var layout = block.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            TextMeshProUGUI title = AddText(block, "Title", "Tòa B9", "SemiBold", 14f, UiTheme.TextTitle,
                TextAlignmentOptions.TopLeft, TopLeft, Vector2.zero, new Vector2(200f, 22f));
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.maxVisibleLines = 1;
            TextMeshProUGUI detail = AddText(block, "Detail", "15/12/2026 08:30 · 152 m", "Regular", 12f, UiTheme.TextSubtitle,
                TextAlignmentOptions.TopLeft, TopLeft, Vector2.zero, new Vector2(200f, 18f));
            detail.overflowMode = TextOverflowModes.Ellipsis;
            detail.maxVisibleLines = 2;

            RectTransform badgeRect = NewRect(root, "Badge", MiddleRight, new Vector2(-12f, 0f), new Vector2(92f, 24f));
            Image badge = AddImage(badgeRect, Rounded16(), UiTheme.Accent, Image.Type.Sliced);
            TextMeshProUGUI badgeLabel = AddStretchText(badgeRect, "Label", "Đã đến", "Medium", 11f, Color.white, TextAlignmentOptions.Center);
            badgeLabel.textWrappingMode = TextWrappingModes.NoWrap;

            SetReference(row, "openButton", open);
            SetReference(row, "titleLabel", title);
            SetReference(row, "detailLabel", detail);
            SetReference(row, "badge", badge);
            SetReference(row, "badgeLabel", badgeLabel);
            root.gameObject.SetActive(false);
            return row;
        }

        private static UiStatusOverlay AddStatusOverlay(Transform page)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiCanvasAuthBuilder.StatusOverlayPrefab);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, page);
            instance.transform.SetAsLastSibling();
            return instance.GetComponent<UiStatusOverlay>();
        }

        private static void Save(GameObject root, string screenName)
        {
            string path = UiCanvasPaths.ScreenPrefab(screenName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }
    }
}
#endif
