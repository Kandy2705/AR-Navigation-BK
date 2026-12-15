using System;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Foundation.UI
{
    /// <summary>One to five stars: tapping the n-th star sets the rating to n and fills the stars up to it.</summary>
    public class UiStarRating : MonoBehaviour
    {
        [SerializeField] private Button[] stars;
        [SerializeField] private Image[] icons;
        [SerializeField] private Color onColor = new Color(1f, 0.76f, 0.2f, 1f);
        [SerializeField] private Color offColor = new Color(0.33f, 0.33f, 0.36f, 1f);

        /// <summary>Raised with the new rating after a tap.</summary>
        public event Action<int> Changed;

        /// <summary>0 until a star is tapped.</summary>
        public int Value { get; private set; }

        public int Count => stars.Length;

        private void Awake()
        {
            for (int i = 0; i < stars.Length; i++)
            {
                int rating = i + 1;
                stars[i].onClick.AddListener(() => Set(rating, true));
            }
        }

        public void Set(int rating, bool notify)
        {
            Value = Mathf.Clamp(rating, 0, stars.Length);
            for (int i = 0; i < icons.Length; i++)
            {
                icons[i].color = i < Value ? onColor : offColor;
            }

            if (notify)
            {
                Changed?.Invoke(Value);
            }
        }
    }
}
