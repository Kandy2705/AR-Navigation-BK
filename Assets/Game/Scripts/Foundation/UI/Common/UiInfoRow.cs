using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Foundation.UI
{
    /// <summary>
    /// A tappable list row: a title, a second line (time, distance, place) and an optional coloured badge on the right
    /// ("Đã đến", "Đang diễn ra"). The place search and route history lists clone a hidden template of it.
    /// </summary>
    public class UiInfoRow : MonoBehaviour
    {
        [SerializeField] private Button openButton;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private TMP_Text detailLabel;
        [SerializeField] private Image badge;
        [SerializeField] private TMP_Text badgeLabel;

        public event Action Clicked;

        public string Title => titleLabel.text;

        public string Detail => detailLabel.text;

        public bool HasBadge => badge.gameObject.activeSelf;

        public string BadgeText => badgeLabel.text;

        private void Awake()
        {
            openButton.onClick.AddListener(() => Clicked?.Invoke());
        }

        /// <summary>Fills the row; an empty <paramref name="badgeText"/> hides the badge.</summary>
        public void Bind(string title, string detail, string badgeText = null, Color? badgeColor = null)
        {
            titleLabel.text = title ?? string.Empty;
            detailLabel.text = detail ?? string.Empty;
            detailLabel.gameObject.SetActive(!string.IsNullOrEmpty(detail));
            bool showBadge = !string.IsNullOrEmpty(badgeText);
            badge.gameObject.SetActive(showBadge);
            badgeLabel.text = badgeText ?? string.Empty;
            if (showBadge && badgeColor.HasValue)
            {
                badge.color = badgeColor.Value;
            }
        }

        /// <summary>Simulates a tap (tests; edit mode does not run Awake on clones).</summary>
        public void Click()
        {
            Clicked?.Invoke();
        }
    }
}
