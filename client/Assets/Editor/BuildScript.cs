using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SystemClient.Editor
{
    /// <summary>
    /// Player builds. Batch mode:
    ///   Unity.exe -batchmode -quit -projectPath client -buildTarget WebGL
    ///     -executeMethod SystemClient.Editor.BuildScript.BuildWeb -logFile build.log
    /// </summary>
    public static class BuildScript
    {
        [MenuItem("SYSTEM/Build/Web (WebGL)")]
        public static void BuildWeb() => Build(BuildTarget.WebGL, "Builds/Web");

        [MenuItem("SYSTEM/Build/Windows")]
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "Builds/Windows/SYSTEM.exe");

        static void Build(BuildTarget target, string location)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                Fail("No enabled scenes in build settings. Run SYSTEM/Build World Scene first.");
                return;
            }

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = location,
                target = target,
                options = BuildOptions.None,
            });

            var s = report.summary;
            Debug.Log($"BuildScript: {target} {s.result} in {s.totalTime.TotalSeconds:F1} s, " +
                      $"{s.totalSize / (1024f * 1024f):F1} MB reported, {s.totalErrors} errors, " +
                      $"{s.totalWarnings} warnings, output {Path.GetFullPath(location)}");

            if (s.result != BuildResult.Succeeded) Fail($"Build {s.result}");
        }

        static void Fail(string message)
        {
            Debug.LogError($"BuildScript: {message}");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
