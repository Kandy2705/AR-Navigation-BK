#if UNITY_EDITOR
using Game.Foundation.UI;
using NUnit.Framework;
using UnityEngine;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// The Figma frame (375x812) already keeps a 44-unit status bar and a 34-unit home bar, so the safe area only
    /// adds what a phone needs beyond them. Applying the whole safe area pushed titles down and lifted the tab bar.
    /// </summary>
    [Category("TestAR")]
    public sealed class UiSafeAreaEditModeTests
    {
        [Test]
        public void ExtraVerticalInsets_OnAPhoneWithADynamicIsland_AddsOnlyWhatPassesTheStatusBar()
        {
            // iPhone 18 Pro class: 1206x2622 px (402x874 pt @3x), safe area 62 pt from the top, 34 pt from the bottom.
            const float height = 2622f;
            float pixelsPerUnit = 1206f / 375f;

            Vector2 insets = UiSafeArea.ExtraVerticalInsets(height, 34f * 3f, height - 62f * 3f, pixelsPerUnit);

            Assert.AreEqual(0f, insets.x, 0.01f, "the home bar fits inside the 34 units the frame keeps");
            Assert.AreEqual(62f * 3f - 44f * pixelsPerUnit, insets.y, 0.01f);
            Assert.Less(insets.y / 3f, 20f, "only a few points, not the whole 62 pt");
        }

        [Test]
        public void ExtraVerticalInsets_OnAPhoneWithoutANotch_AddsNothing()
        {
            // iPhone SE: 750x1334 px @2x, 20 pt status bar, no home bar.
            Vector2 insets = UiSafeArea.ExtraVerticalInsets(1334f, 0f, 1334f - 40f, 2f);

            Assert.AreEqual(Vector2.zero, insets);
        }

        [Test]
        public void ExtraVerticalInsets_WhenTheSafeAreaIsTheWholeScreen_AddsNothing()
        {
            Assert.AreEqual(Vector2.zero, UiSafeArea.ExtraVerticalInsets(2000f, 0f, 2000f, 2.4f));
        }
    }
}
#endif
