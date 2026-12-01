using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ExamCards.Editor
{
    /// <summary>
    /// Builds the Windows player for testing or use on a PC. Menu, or headless:
    /// <c>unity build . --target StandaloneWindows64 --execute-method ExamCards.Editor.WindowsBuild.Build</c>.
    /// </summary>
    public static class WindowsBuild
    {
        const string OutputPath = "Builds/Windows/ExamCards.exe";

        [MenuItem("Tools/ExamCards/Build Windows Player")]
        public static void Build()
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new Exception($"Windows build {report.summary.result}: {report.summary.totalErrors} error(s).");
            Debug.Log($"Built {OutputPath} ({report.summary.totalSize / (1024 * 1024)} MB).");
        }
    }
}
