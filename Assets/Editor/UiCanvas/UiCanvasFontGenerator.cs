#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace Game.Foundation.UI.EditorTools
{
    /// <summary>
    /// Builds the dynamic TMP font assets of the UI font, Be Vietnam Pro, which has every Vietnamese letter.
    /// The UI used Poppins before; Poppins has no ơ, ư, ạ, ả, ấ, ị, ờ ... so those came from a fallback font and
    /// looked off. <see cref="SwitchFromPoppins"/> converted the Poppins assets in place: same files' GUIDs, so every
    /// prefab and scene keeps its font references and no screen had to be rebuilt.
    ///
    /// The line height is kept at Poppins' 150%: the screens' line spacing was tuned against it (Be Vietnam Pro's
    /// own is 126.5%, which would pull multi-line text together).
    ///
    /// All assets use the standard "TextMeshPro/Distance Field" shader. TMP picks the "Mobile/Distance Field"
    /// variant for Android targets, and in this Unity version (6000.3, Metal editor) it draws a faint smeared
    /// foot under every glyph, with any font and any camera. The fallback has to use the same shader or the
    /// glyphs drawn through it show the artifact. Liberation Sans stays as the fallback for rare symbols.
    /// </summary>
    public static class UiCanvasFontGenerator
    {
        private const int SamplingPointSize = 90;
        private const int AtlasPadding = 9;
        private const int AtlasSize = 1024;

        /// <summary>Line height (in ems) the layouts were tuned for: Poppins' natural line.</summary>
        public const float DesignLineHeightEm = 1.5f;

        [MenuItem("Tools/UI Canvas/Generate UI TMP Fonts")]
        public static void Generate()
        {
            Directory.CreateDirectory(UiCanvasPaths.Fonts);

            TMP_FontAsset fallback = EnsureFont(UiCanvasPaths.FallbackFontAsset, UiCanvasPaths.FallbackSourceTtf, "LiberationSans-Fallback SDF", null);
            foreach (string weight in UiCanvasPaths.FontWeights)
            {
                TMP_FontAsset asset = EnsureFont(
                    UiCanvasPaths.FontAsset(weight),
                    UiCanvasPaths.FontSource(weight),
                    UiCanvasPaths.FontFamily + "-" + weight + " SDF",
                    fallback);
                KeepDesignLineHeight(asset);
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[UiCanvas] " + UiCanvasPaths.FontFamily + " TMP font assets ready in " + UiCanvasPaths.Fonts);
        }

        /// <summary>
        /// Converts the Poppins TMP assets to Be Vietnam Pro in place: renames each file (its GUID stays), points it at
        /// the new TTF, takes the new face metrics and clears the old glyphs and atlas. Safe to run again.
        /// </summary>
        [MenuItem("Tools/UI Canvas/Switch UI Font From Poppins To Be Vietnam Pro")]
        public static void SwitchFromPoppins()
        {
            foreach (string weight in UiCanvasPaths.FontWeights)
            {
                string legacy = UiCanvasPaths.LegacyPoppinsFontAsset(weight);
                string target = UiCanvasPaths.FontAsset(weight);
                if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(target) == null
                    && AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(legacy) != null)
                {
                    string error = AssetDatabase.MoveAsset(legacy, target);
                    if (!string.IsNullOrEmpty(error))
                    {
                        Debug.LogError("[UiCanvas] Could not rename " + legacy + ": " + error);
                        continue;
                    }
                }

                var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(target);
                var source = AssetDatabase.LoadAssetAtPath<Font>(UiCanvasPaths.FontSource(weight));
                if (asset == null || source == null)
                {
                    continue; // Generate() creates what is missing.
                }

                ReplaceSourceFont(asset, source, UiCanvasPaths.FontFamily + "-" + weight + " SDF");
            }

            Generate();
        }

        private static void ReplaceSourceFont(TMP_FontAsset asset, Font source, string assetName)
        {
            if (asset.sourceFontFile == source)
            {
                return;
            }

            // A throw-away asset reads the new face metrics with the same sampling as the existing one.
            TMP_FontAsset probe = TMP_FontAsset.CreateFontAsset(
                source, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize, AtlasPopulationMode.Dynamic, true);
            FaceInfo face = probe.faceInfo;
            DestroyProbe(probe);

            // SourceFont_EditorRef is internal: it also stores the TTF's GUID and the runtime reference.
            PropertyInfo sourceRef = typeof(TMP_FontAsset).GetProperty("SourceFont_EditorRef", BindingFlags.Instance | BindingFlags.NonPublic);
            if (sourceRef == null)
            {
                Debug.LogError("[UiCanvas] This TMP version has no SourceFont_EditorRef; regenerate the font assets instead.");
                return;
            }

            sourceRef.SetValue(asset, source);
            asset.faceInfo = face;

            FontAssetCreationSettings settings = asset.creationSettings;
            settings.sourceFontFileName = source.name;
            settings.sourceFontFileGUID = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            asset.creationSettings = settings;

            asset.name = assetName;
            if (asset.material != null)
            {
                asset.material.name = assetName + " Material";
                EditorUtility.SetDirty(asset.material);
            }

            foreach (Texture2D atlas in asset.atlasTextures)
            {
                if (atlas != null)
                {
                    atlas.name = assetName + " Atlas";
                    EditorUtility.SetDirty(atlas);
                }
            }

            // Poppins glyphs and kerning must go: the dynamic atlas refills from the new TTF on first use.
            asset.ClearFontAssetData(false);
            EditorUtility.SetDirty(asset);
            Debug.Log("[UiCanvas] " + AssetDatabase.GetAssetPath(asset) + " now uses " + source.name);
        }

        private static void DestroyProbe(TMP_FontAsset probe)
        {
            if (probe.material != null)
            {
                Object.DestroyImmediate(probe.material);
            }

            foreach (Texture2D atlas in probe.atlasTextures)
            {
                if (atlas != null)
                {
                    Object.DestroyImmediate(atlas);
                }
            }

            Object.DestroyImmediate(probe);
        }

        /// <summary>Sets the line advance to <see cref="DesignLineHeightEm"/>; ascender and descender stay the font's own.</summary>
        private static void KeepDesignLineHeight(TMP_FontAsset asset)
        {
            if (asset == null)
            {
                return;
            }

            FaceInfo face = asset.faceInfo;
            float wanted = face.pointSize * DesignLineHeightEm;
            if (Mathf.Abs(face.lineHeight - wanted) < 0.01f)
            {
                return;
            }

            face.lineHeight = wanted;
            asset.faceInfo = face;
            EditorUtility.SetDirty(asset);
        }

        /// <summary>Creates the asset when missing, then (re)applies the shader and fallback so old assets are repaired too.</summary>
        private static TMP_FontAsset EnsureFont(string assetPath, string sourcePath, string assetName, TMP_FontAsset fallback)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (asset == null)
            {
                var source = AssetDatabase.LoadAssetAtPath<Font>(sourcePath);
                if (source == null)
                {
                    Debug.LogError("[UiCanvas] Missing source font " + sourcePath);
                    return null;
                }

                asset = TMP_FontAsset.CreateFontAsset(
                    source, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize, AtlasPopulationMode.Dynamic, true);
                asset.name = assetName;
                AssetDatabase.CreateAsset(asset, assetPath);

                if (asset.material != null)
                {
                    asset.material.name = asset.name + " Material";
                    AssetDatabase.AddObjectToAsset(asset.material, asset);
                }

                foreach (Texture2D atlas in asset.atlasTextures)
                {
                    atlas.name = asset.name + " Atlas";
                    AssetDatabase.AddObjectToAsset(atlas, asset);
                }
            }

            Shader sdf = Shader.Find(UiCanvasPaths.SdfShaderName);
            if (sdf != null && asset.material != null && asset.material.shader != sdf)
            {
                asset.material.shader = sdf;
                EditorUtility.SetDirty(asset.material);
            }

            var wanted = new List<TMP_FontAsset>();
            if (fallback != null)
            {
                wanted.Add(fallback);
            }

            if (!SameList(asset.fallbackFontAssetTable, wanted))
            {
                asset.fallbackFontAssetTable = wanted;
            }

            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static bool SameList(List<TMP_FontAsset> a, List<TMP_FontAsset> b)
        {
            if (a == null || a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
#endif
