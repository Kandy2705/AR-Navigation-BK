#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Game.EditorTools.Build
{
    /// <summary>
    /// The profile photo picker uses the NativeGallery package (com.yasirkula.nativegallery) on iOS and Android,
    /// behind the NATIVE_GALLERY define. This adds the define for both platforms, only once the package is
    /// installed, so the project still compiles without it.
    /// </summary>
    public static class NativeGalleryDefine
    {
        public const string Symbol = "NATIVE_GALLERY";

        private static readonly NamedBuildTarget[] Targets = { NamedBuildTarget.iOS, NamedBuildTarget.Android };

        [MenuItem("Tools/Build/Enable Native Gallery Define")]
        public static void Enable()
        {
            if (!PackageInstalled())
            {
                Debug.LogError("[NativeGalleryDefine] com.yasirkula.nativegallery is not installed; the define would break the device build.");
                return;
            }

            foreach (NamedBuildTarget target in Targets)
            {
                string[] symbols = PlayerSettings.GetScriptingDefineSymbols(target)
                    .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (symbols.Contains(Symbol))
                {
                    continue;
                }

                PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", symbols.Append(Symbol)));
                Debug.Log("[NativeGalleryDefine] " + Symbol + " added for " + target.TargetName);
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Compiles only the iOS player scripts (no build), so device-only code such as the NativeGallery picker is
        /// checked without exporting the Xcode project. Results go to the console.
        /// </summary>
        [MenuItem("Tools/Build/Check iOS Player Scripts Compile")]
        public static void CheckIosScripts()
        {
            var settings = new UnityEditor.Build.Player.ScriptCompilationSettings
            {
                target = BuildTarget.iOS,
                group = BuildTargetGroup.iOS,
            };
            string output = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ARNavIosScriptCheck");
            UnityEditor.Build.Player.ScriptCompilationResult result =
                UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(settings, output);
            bool ok = result.assemblies != null && result.assemblies.Contains("Assembly-CSharp.dll");
            Debug.Log("[NativeGalleryDefine] iOS player scripts " + (ok ? "compiled" : "FAILED") + ": "
                      + (result.assemblies != null ? string.Join(", ", result.assemblies) : "none"));
        }

        public static bool PackageInstalled()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetType("NativeGallery", false) != null);
        }
    }
}
#endif
