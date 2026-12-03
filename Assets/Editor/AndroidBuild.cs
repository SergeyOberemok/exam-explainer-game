using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ExamCards.Editor
{
    /// <summary>
    /// Android player settings and the APK build. Run from the menu, or headless:
    /// <c>unity build . --target Android --execute-method ExamCards.Editor.AndroidBuild.BuildApk</c>.
    /// </summary>
    public static class AndroidBuild
    {
        const string PackageName = "com.examcards.game";
        const string OutputPath = "Builds/ExamCards.apk";

        [MenuItem("Tools/ExamCards/Apply Android Settings")]
        public static void ApplySettings()
        {
            var android = NamedBuildTarget.Android;
            PlayerSettings.SetApplicationIdentifier(android, PackageName);
            PlayerSettings.companyName = "ExamCards";
            PlayerSettings.productName = "ExamCards";
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.forceInternetPermission = true;
            // Not GameActivity (Unity's default): typing in a text field made the caret jump and overwrite the address.
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
            // The layout is made for a wide screen.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            // The player types a LAN address (http://...) on the device, so cleartext must work in the APK.
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Tools/ExamCards/Build Android APK")]
        public static void BuildApk()
        {
            ApplySettings();
            var scenes = new[] { "Assets/Scenes/SampleScene.unity" };
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath) ?? "Builds");
            EditorUserBuildSettings.buildAppBundle = false;

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new Exception($"Android build {report.summary.result}: {report.summary.totalErrors} error(s).");
            Debug.Log($"Built {OutputPath} ({report.summary.totalSize / (1024 * 1024)} MB).");
        }
    }
}
