using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Build-only smoke check. Does not launch the player or request Photos access.</summary>
public static class AlbumDreamBuildValidation
{
    // Batch use: -executeMethod AlbumDreamBuildValidation.BuildMac -batchmode -quit
    public static void BuildMac()
    {
        const string scene = "Assets/Scenes/SampleScene.unity";
        string directory = Path.Combine(Path.GetTempPath(), "albumdream-build-validation");
        string player = Path.Combine(directory, "AlbumDream.app");
        try
        {
            if (!File.Exists(scene)) throw new BuildFailedException("The SampleScene build input is missing.");
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
                throw new BuildFailedException("macOS standalone build support is not installed in this Unity editor.");
            Directory.CreateDirectory(directory);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = player,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.Development
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Album Dream macOS build validation failed: " +
                    (report == null ? "no report" : report.summary.result + ", errors=" + report.summary.totalErrors));
            string plist = Path.Combine(player, "Contents", "Info.plist");
            if (!File.Exists(plist) || !File.ReadAllText(plist).Contains("NSPhotoLibraryUsageDescription"))
                throw new BuildFailedException("Built macOS player has no Photos privacy description.");
            if (Directory.GetDirectories(Path.Combine(player, "Contents"), "AlbumDreamPhotos.bundle", SearchOption.AllDirectories).Length == 0)
                throw new BuildFailedException("Built macOS player does not contain AlbumDreamPhotos.bundle.");
            Debug.Log("ALBUMDREAM_MAC_BUILD_PASS: " + player + "; bytes=" + report.summary.totalSize);
        }
        catch (Exception exception)
        {
            Debug.LogError("ALBUMDREAM_MAC_BUILD_FAIL: " + exception.Message);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }
}
