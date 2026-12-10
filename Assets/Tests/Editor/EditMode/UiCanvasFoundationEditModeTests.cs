#if UNITY_EDITOR
using System.Collections.Generic;
using Game.Foundation.UI;
using Game.Foundation.UI.EditorTools;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// Phase 0 of the UI Toolkit → Canvas migration: design tokens, base sprites, TMP fonts,
    /// the AppCanvas prefab and the UiPage base behaviour. The generated assets are committed;
    /// when one is missing run Tools ▸ UI Canvas ▸ Run Phase 0 Setup.
    /// </summary>
    [Category("TestAR")]
    public sealed class UiCanvasFoundationEditModeTests
    {
        private const string SetupHint = " — run Tools/UI Canvas/Run Phase 0 Setup";

        [Test]
        public void UiTheme_Primary_MatchesFigmaButtonColor()
        {
            Assert.AreEqual(UiTheme.Hex("#3B3189"), UiTheme.Primary);
        }

        [Test]
        public void UiTheme_Background_MatchesFigmaFrameColor()
        {
            Assert.AreEqual(UiTheme.Hex("#191919"), UiTheme.Background);
        }

        [Test]
        public void UiTheme_ReferenceResolution_IsFigmaFrame()
        {
            Assert.AreEqual(new Vector2(375f, 812f), UiTheme.ReferenceResolution);
        }

        [Test]
        public void UiTheme_Hex_WhenInvalid_ReturnsMagentaSoItIsNoticed()
        {
            Assert.AreEqual(Color.magenta, UiTheme.Hex("not-a-color"));
        }

        [Test]
        public void RoundedSprite_WhenImported_HasUniformNineSliceBorder()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(UiCanvasPaths.RoundedSprite);
            Assert.NotNull(sprite, "ui_rounded_9slice.png" + SetupHint);

            float corner = UiCanvasPaths.RoundedCornerPixels;
            Assert.AreEqual(new Vector4(corner, corner, corner, corner), sprite.border);
        }

        [Test]
        public void CircleSprite_WhenImported_Exists()
        {
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<Sprite>(UiCanvasPaths.CircleSprite), "ui_circle.png" + SetupHint);
        }

        [TestCase("Light")]
        [TestCase("Regular")]
        [TestCase("Medium")]
        [TestCase("SemiBold")]
        [TestCase("Bold")]
        public void UiFont_WhenGenerated_IsDynamicBeVietnamProWithAFallback(string weight)
        {
            TMP_FontAsset font = LoadUiFont(weight);
            Assert.AreEqual(TMPro.AtlasPopulationMode.Dynamic, font.atlasPopulationMode);
            Assert.NotNull(font.sourceFontFile, weight);
            StringAssert.StartsWith("BeVietnamPro", font.sourceFontFile.name);
            Assert.IsNotEmpty(font.fallbackFontAssetTable, "rare symbols still come from Liberation Sans");
        }

        // Poppins had no glyph for these, so they were borrowed from the fallback and looked off.
        [TestCase("Light")]
        [TestCase("Regular")]
        [TestCase("Medium")]
        [TestCase("SemiBold")]
        [TestCase("Bold")]
        public void UiFont_WhenGenerated_DrawsEveryVietnameseLetterItself(string weight)
        {
            const string vietnamese = "ăâđêôơưàáảãạằắẳẵặầấẩẫậèéẻẽẹềếểễệìíỉĩịòóỏõọồốổỗộờớởỡợùúủũụừứửữựỳýỷỹỵĂÂĐÊÔƠƯỊỜẦ";
            TMP_FontAsset font = LoadUiFont(weight);

            // No fallback search; tryAddCharacter adds each glyph from the TTF to the dynamic atlas when it exists.
            bool all = font.HasCharacters(vietnamese, out uint[] missing, false, true);

            var letters = new List<char>();
            if (missing != null)
            {
                foreach (uint code in missing)
                {
                    letters.Add((char)code);
                }
            }

            Assert.IsTrue(all, weight + " is missing: " + new string(letters.ToArray()));
        }

        // The screens' line spacing was tuned for a 150% line (Poppins); the new font keeps it.
        [TestCase("Regular")]
        [TestCase("SemiBold")]
        public void UiFont_WhenGenerated_KeepsTheLineHeightTheLayoutsWereTunedFor(string weight)
        {
            TMP_FontAsset font = LoadUiFont(weight);

            Assert.AreEqual(font.faceInfo.pointSize * UiCanvasFontGenerator.DesignLineHeightEm, font.faceInfo.lineHeight, 0.01f);
        }

        // TextMeshPro/Mobile/Distance Field (TMP's default for Android targets) draws a smeared foot under every glyph.
        [TestCase("Light")]
        [TestCase("Regular")]
        [TestCase("Medium")]
        [TestCase("SemiBold")]
        [TestCase("Bold")]
        public void UiFont_WhenGenerated_UsesStandardSdfShaderAlsoForItsFallback(string weight)
        {
            TMP_FontAsset font = LoadUiFont(weight);
            Assert.AreEqual(UiCanvasPaths.SdfShaderName, font.material.shader.name, weight);

            TMP_FontAsset fallback = font.fallbackFontAssetTable[0];
            Assert.AreEqual(UiCanvasPaths.SdfShaderName, fallback.material.shader.name,
                "fallback glyphs are drawn with the fallback's own material");
        }

        private static TMP_FontAsset LoadUiFont(string weight)
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(UiCanvasPaths.FontAsset(weight));
            Assert.NotNull(font, UiCanvasPaths.FontFamily + "-" + weight + " SDF" + SetupHint);
            return font;
        }

        [Test]
        public void AppCanvasPrefab_WhenBuilt_ScalesFromFigmaFrameMatchingWidth()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiCanvasPaths.AppCanvasPrefab);
            Assert.NotNull(prefab, "AppCanvas.prefab" + SetupHint);

            var canvas = prefab.GetComponent<Canvas>();
            var scaler = prefab.GetComponent<CanvasScaler>();
            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(UiTheme.ReferenceResolution, scaler.referenceResolution);
            Assert.AreEqual(0f, scaler.matchWidthOrHeight);
        }

        [Test]
        public void AppCanvasPrefab_WhenBuilt_HasPagesModalsAndEventSystemGuard()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiCanvasPaths.AppCanvasPrefab);
            Assert.NotNull(prefab, "AppCanvas.prefab" + SetupHint);

            Assert.NotNull(prefab.transform.Find(UiCanvasPrefabBuilder.PagesName), "Pages container");
            Assert.NotNull(prefab.transform.Find(UiCanvasPrefabBuilder.ModalsName), "Modals container");
            Assert.NotNull(prefab.GetComponent<GraphicRaycaster>(), "GraphicRaycaster");
            Assert.NotNull(prefab.GetComponent<UiEventSystemEnsurer>(), "UiEventSystemEnsurer");
        }

        [Test]
        public void UiPage_ShowThenHide_TogglesActiveWithoutAnimationInEditMode()
        {
            var go = new GameObject("TestPage", typeof(RectTransform), typeof(CanvasGroup), typeof(UiPage));
            go.SetActive(false);
            try
            {
                var page = go.GetComponent<UiPage>();
                int shown = 0;
                int hidden = 0;
                page.Shown += _ => shown++;
                page.Hidden += _ => hidden++;

                page.Show();
                Assert.IsTrue(go.activeSelf, "active after Show");
                Assert.IsTrue(page.IsVisible);
                Assert.AreEqual(1f, go.GetComponent<CanvasGroup>().alpha);

                page.Hide();
                Assert.IsFalse(go.activeSelf, "inactive after Hide");
                Assert.IsFalse(page.IsVisible);
                Assert.AreEqual(1, shown);
                Assert.AreEqual(1, hidden);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void UiPage_HideImmediate_WhenAlreadyInactive_DoesNotThrow()
        {
            var go = new GameObject("TestPage", typeof(RectTransform), typeof(CanvasGroup), typeof(UiPage));
            go.SetActive(false);
            try
            {
                Assert.DoesNotThrow(() => go.GetComponent<UiPage>().HideImmediate());
                Assert.IsFalse(go.activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
#endif
