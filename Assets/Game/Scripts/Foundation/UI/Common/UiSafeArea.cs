using UnityEngine;

namespace Game.Foundation.UI
{
    /// <summary>
    /// Keeps content clear of the notch / Dynamic Island and the home bar. Put it on a content child of a
    /// page so full-bleed backgrounds can still extend behind them.
    /// The screens are laid out on the 375x812 Figma frame, which already keeps a 44-unit status bar at the
    /// top and a 34-unit home bar at the bottom. Only the part of <see cref="Screen.safeArea"/> beyond those
    /// is added, otherwise the content would move in twice (title pushed under itself, tab bar lifted).
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class UiSafeArea : MonoBehaviour
    {
        /// <summary>Status bar kept by the Figma frame (iPhone X class), in frame units.</summary>
        public const float DesignTopInset = 44f;

        /// <summary>Home indicator kept by the Figma frame, in frame units.</summary>
        public const float DesignBottomInset = 34f;

        [SerializeField] private bool conformX = true;
        [SerializeField] private bool conformY = true;

        private Rect lastSafeArea;
        private Vector2Int lastScreenSize;

        private void OnEnable()
        {
            Apply();
        }

        private void Update()
        {
            if (Screen.safeArea != lastSafeArea || Screen.width != lastScreenSize.x || Screen.height != lastScreenSize.y)
            {
                Apply();
            }
        }

        private void Apply()
        {
            if (Screen.width <= 0 || Screen.height <= 0)
            {
                return;
            }

            Rect area = Screen.safeArea;
            Vector2 min = area.position;
            Vector2 max = area.position + area.size;

            if (!conformX)
            {
                min.x = 0f;
                max.x = Screen.width;
            }

            if (conformY)
            {
                Vector2 insets = ExtraVerticalInsets(Screen.height, area.yMin, area.yMax, PixelsPerUnit());
                min.y = insets.x;
                max.y = Screen.height - insets.y;
            }
            else
            {
                min.y = 0f;
                max.y = Screen.height;
            }

            min.x /= Screen.width;
            min.y /= Screen.height;
            max.x /= Screen.width;
            max.y /= Screen.height;

            // Some Android devices report NaN on the first frame.
            if (float.IsNaN(min.x) || float.IsNaN(min.y) || float.IsNaN(max.x) || float.IsNaN(max.y))
            {
                return;
            }

            var rect = (RectTransform)transform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            lastSafeArea = area;
            lastScreenSize = new Vector2Int(Screen.width, Screen.height);
        }

        /// <summary>
        /// Bottom (x) and top (y) insets in pixels: how far the safe area reaches past the bars the design
        /// already keeps. 0 on a screen whose notch and home bar fit inside them.
        /// </summary>
        /// <param name="safeBottom">Screen.safeArea.yMin (pixels, from the bottom).</param>
        /// <param name="safeTop">Screen.safeArea.yMax (pixels, from the bottom).</param>
        /// <param name="pixelsPerUnit">Screen pixels per Figma frame unit (the canvas scale factor).</param>
        public static Vector2 ExtraVerticalInsets(float screenHeight, float safeBottom, float safeTop, float pixelsPerUnit)
        {
            float bottom = Mathf.Max(0f, safeBottom - DesignBottomInset * pixelsPerUnit);
            float top = Mathf.Max(0f, screenHeight - safeTop - DesignTopInset * pixelsPerUnit);
            return new Vector2(bottom, top);
        }

        /// <summary>
        /// Every app canvas scales the 375-wide frame to the screen width (CanvasScaler match 0), so this is the
        /// canvas scale; reading the scaler instead could see its value before its first update.
        /// </summary>
        private static float PixelsPerUnit()
        {
            return Screen.width / UiTheme.ReferenceResolution.x;
        }
    }
}
