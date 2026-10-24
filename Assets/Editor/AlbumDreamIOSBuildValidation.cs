using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

/// <summary>Exports an isolated, unsigned iOS test project without opening Photos or uploading a build.</summary>
public static class AlbumDreamIOSBuildValidation
{
    // -batchmode -quit -buildTarget iOS -executeMethod AlbumDreamIOSBuildValidation.BuildIOS
    public static void BuildIOS()
    {
        try
        {
#if UNITY_IOS
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS)
                throw new BuildFailedException("Launch Unity with -buildTarget iOS.");
            string destination = Path.Combine(Path.GetTempPath(), "albumdream-ios-validation");
            Directory.CreateDirectory(destination);
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                locationPathName = destination,
                target = BuildTarget.iOS,
                options = BuildOptions.Development
            });
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("iOS album export failed: " +
                    (report == null ? "no report" : report.summary.result + ", errors=" + report.summary.totalErrors));

            var info = new PlistDocument();
            info.ReadFromFile(Path.Combine(destination, "Info.plist"));
            if (!info.root.values.TryGetValue("NSPhotoLibraryUsageDescription", out PlistElement usage) ||
                string.IsNullOrWhiteSpace(usage.AsString()))
                throw new BuildFailedException("Album selection requires a Photos usage description in the exported app.");
            foreach (string key in new[] { "UISupportedInterfaceOrientations", "UISupportedInterfaceOrientations~ipad" }) {
                if (!info.root.values.TryGetValue(key, out PlistElement orientationElement)) {
                    if (key.EndsWith("~ipad", StringComparison.Ordinal)) continue;
                    throw new BuildFailedException("iOS export has no supported orientations.");
                }
                var orientations = orientationElement.AsArray().values;
                if (orientations.Count != 2 ||
                    !orientations.Exists(value => value.AsString() == "UIInterfaceOrientationLandscapeLeft") ||
                    !orientations.Exists(value => value.AsString() == "UIInterfaceOrientationLandscapeRight"))
                    throw new BuildFailedException("iOS export must support only the two landscape orientations: " + key);
            }
            string project = File.ReadAllText(PBXProject.GetPBXProjectPath(destination));
            foreach (string required in new[] { "Photos.framework", "Vision.framework", "ImageIO.framework", "AlbumDreamPhotoPicker.mm" })
                if (!project.Contains(required))
                    throw new BuildFailedException("iOS export is missing an album dependency: " + required);
            string bundles = Path.Combine(destination, "Data/Raw/aa");
            if (!Directory.Exists(bundles) || Directory.GetFiles(bundles, "*.bundle", SearchOption.AllDirectories).Length == 0)
                throw new BuildFailedException("iOS export is missing local Addressables content.");
            Debug.Log("ALBUMDREAM_IOS_EXPORT_PASS: " + destination + "; landscape-only orientation, album permission, native source, Photos/Vision and local UI content included.");
#else
            throw new BuildFailedException("Install iOS Build Support and launch Unity with -buildTarget iOS.");
#endif
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }
}
