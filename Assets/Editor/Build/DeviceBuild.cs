#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.EditorTools.Build
{
    /// <summary>
    /// Command-line builds for trying a change on a phone. Both build the scenes ticked in the build settings
    /// (AppShell first) and exit with code 1 when the build fails.
    /// <list type="bullet">
    /// <item>Android APK: <c>Unity -batchmode -quit -projectPath . -buildTarget Android -executeMethod Game.EditorTools.Build.DeviceBuild.BuildAndroid -buildOutput &lt;file.apk&gt; [-development]</c></item>
    /// <item>iOS Xcode project: <c>Unity -batchmode -quit -projectPath . -buildTarget iOS -executeMethod Game.EditorTools.Build.DeviceBuild.BuildIos -buildOutput &lt;folder&gt; [-development]</c>,
    /// then sign and install with xcodebuild / Xcode (the signing team is not stored in the project).</item>
    /// </list>
    /// </summary>
    public static class DeviceBuild
    {
        [MenuItem("Tools/Build/Android APK (device test)")]
        public static void BuildAndroidFromMenu()
        {
            string path = EditorUtility.SaveFilePanel("Android APK", "", "ARNav.apk", "apk");
            if (!string.IsNullOrEmpty(path))
            {
                Run(BuildTarget.Android, path, development: false);
            }
        }

        [MenuItem("Tools/Build/iOS Xcode Project (device test)")]
        public static void BuildIosFromMenu()
        {
            string path = EditorUtility.SaveFolderPanel("iOS Xcode project", "", "ARNav-iOS");
            if (!string.IsNullOrEmpty(path))
            {
                Run(BuildTarget.iOS, path, development: false);
            }
        }

        public static void BuildAndroid()
        {
            BuildFromCommandLine(BuildTarget.Android, "Builds/Android/ARNav.apk");
        }

        public static void BuildIos()
        {
            BuildFromCommandLine(BuildTarget.iOS, "Builds/iOS");
        }

        private static void BuildFromCommandLine(BuildTarget target, string defaultOutput)
        {
            string[] args = Environment.GetCommandLineArgs();
            string output = ArgumentAfter(args, "-buildOutput") ?? Path.GetFullPath(defaultOutput);
            bool ok = Run(target, output, args.Contains("-development"));
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        private static bool Run(BuildTarget target, string output, bool development)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            string folder = target == BuildTarget.iOS ? output : Path.GetDirectoryName(output);
            Directory.CreateDirectory(folder);
            if (target == BuildTarget.Android)
            {
                EditorUserBuildSettings.buildAppBundle = false;
            }

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = target,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log($"[DeviceBuild] {target} {summary.result}: {output} ({summary.totalErrors} errors, "
                      + $"{summary.totalTime.TotalMinutes:0.0} min) scenes: {string.Join(" | ", scenes)}");
            return summary.result == BuildResult.Succeeded;
        }

        private static string ArgumentAfter(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
#endif
