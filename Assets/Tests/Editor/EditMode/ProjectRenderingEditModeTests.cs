#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// The project renders with URP. Without its pipeline asset Unity silently falls back to the built-in pipeline
    /// and every URP material (route ribbon, maps) draws magenta on the phone; that happened once when the asset,
    /// then named like a material, was deleted in a clean-up.
    /// </summary>
    [Category("TestAR")]
    public sealed class ProjectRenderingEditModeTests
    {
        [Test]
        public void GraphicsSettings_WhenTheProjectLoads_UsesTheUrpPipelineAsset()
        {
            RenderPipelineAsset pipeline = GraphicsSettings.defaultRenderPipeline;

            Assert.NotNull(pipeline, "Graphics settings point at a missing render pipeline asset");
            Assert.AreEqual("UniversalRenderPipelineAsset", pipeline.GetType().Name);
        }

        [Test]
        public void QualityLevels_WhenTheProjectLoads_EachHasAUrpPipelineAsset()
        {
            for (int level = 0; level < QualitySettings.names.Length; level++)
            {
                RenderPipelineAsset pipeline = QualitySettings.GetRenderPipelineAssetAt(level);
                Assert.NotNull(pipeline, $"Quality level {QualitySettings.names[level]} points at a missing pipeline asset");
                Assert.AreEqual("UniversalRenderPipelineAsset", pipeline.GetType().Name, QualitySettings.names[level]);
            }
        }

        [Test]
        public void UrpRenderer_WhenTheProjectLoads_DrawsTheArCameraBackground()
        {
            var pipeline = new SerializedObject(GraphicsSettings.defaultRenderPipeline);
            SerializedProperty renderers = pipeline.FindProperty("m_RendererDataList");
            Assert.Greater(renderers.arraySize, 0);

            Object rendererData = renderers.GetArrayElementAtIndex(0).objectReferenceValue;
            Assert.NotNull(rendererData, "URP renderer data is missing");
            SerializedProperty features = new SerializedObject(rendererData).FindProperty("m_RendererFeatures");

            bool hasArBackground = false;
            for (int i = 0; i < features.arraySize; i++)
            {
                Object feature = features.GetArrayElementAtIndex(i).objectReferenceValue;
                hasArBackground |= feature != null && feature.GetType().Name == "ARBackgroundRendererFeature";
            }

            Assert.IsTrue(hasArBackground, "ARFoundation needs ARBackgroundRendererFeature on the URP renderer to draw the camera");
        }
    }
}
#endif
