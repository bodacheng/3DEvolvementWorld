using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Build-only Android smoke check. Never installs, launches, or opens a photo library.</summary>
public static class AlbumDreamAndroidBuildValidation
{
    // Batch use: -buildTarget Android -executeMethod AlbumDreamAndroidBuildValidation.BuildAndroid -batchmode -quit
    public static void BuildAndroid()
    {
        const string scene = "Assets/Scenes/SampleScene.unity";
        string directory = Path.Combine(Path.GetTempPath(), "albumdream-build-validation");
        string apk = Path.Combine(directory, "AlbumDream.apk");
        bool previousBundle = EditorUserBuildSettings.buildAppBundle;
        bool previousExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            if (!File.Exists(scene)) throw new BuildFailedException("The SampleScene build input is missing.");
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                throw new BuildFailedException("Android build support is not installed in this Unity editor.");
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Run this helper with -buildTarget Android so platform scripts are compiled first.");
            Directory.CreateDirectory(directory);
            // These are editor export choices, not PlayerSettings, and are restored below.
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = apk,
                target = BuildTarget.Android,
                options = BuildOptions.Development
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Album Dream Android build validation failed: " +
                    (report == null ? "no report" : report.summary.result + ", errors=" + report.summary.totalErrors));
            InspectApk(apk);
            Debug.Log("ALBUMDREAM_ANDROID_BUILD_PASS: " + apk + "; bytes=" + report.summary.totalSize +
                "; picker activity, DEX and bundled offline label model present; no broad photo/storage permissions");
        }
        catch (Exception exception)
        {
            Debug.LogError("ALBUMDREAM_ANDROID_BUILD_FAIL: " + exception.Message);
            // EditorApplication.Exit may terminate before finally executes.
            EditorUserBuildSettings.buildAppBundle = previousBundle;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = previousExport;
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
        finally
        {
            EditorUserBuildSettings.buildAppBundle = previousBundle;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = previousExport;
        }
    }

    private static void InspectApk(string path)
    {
        if (!File.Exists(path)) throw new BuildFailedException("Build reported success but the APK is missing.");
        using (var file = File.OpenRead(path))
        using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
        {
            ZipArchiveEntry model = archive.GetEntry("assets/mlkit_label_default_model/mobile_ica_8bit_with_metadata_tflite");
            if (model == null || model.Length < 1024 * 1024)
                throw new BuildFailedException("APK is missing the bundled local subject-label model.");
            ZipArchiveEntry manifest = archive.GetEntry("AndroidManifest.xml");
            if (manifest == null || manifest.Length < 8 || manifest.Length > 4 * 1024 * 1024)
                throw new BuildFailedException("APK has no valid bounded AndroidManifest.xml entry.");
            byte[] manifestBytes;
            using (var source = manifest.Open())
            using (var buffer = new MemoryStream())
            {
                source.CopyTo(buffer);
                manifestBytes = buffer.ToArray();
            }
            // Android binary XML stores its exact strings in either UTF-8 or UTF-16LE.
            string utf8 = Encoding.UTF8.GetString(manifestBytes);
            string utf16 = Encoding.Unicode.GetString(manifestBytes);
            const string activity = "com.albumdream.photos.AlbumDreamPhotoPicker";
            if (!utf8.Contains(activity) && !utf16.Contains(activity))
                throw new BuildFailedException("APK manifest does not include the album photo picker activity.");
            foreach (string permission in new[]
            {
                "android.permission.READ_EXTERNAL_STORAGE", "android.permission.WRITE_EXTERNAL_STORAGE",
                "android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VIDEO",
                "android.permission.READ_MEDIA_VISUAL_USER_SELECTED", "android.permission.ACCESS_MEDIA_LOCATION"
            })
            {
                if (utf8.Contains(permission) || utf16.Contains(permission))
                    throw new BuildFailedException("APK unexpectedly declares broad photo/storage access: " + permission);
            }
            byte[] descriptor = Encoding.ASCII.GetBytes("Lcom/albumdream/photos/AlbumDreamPhotoPicker;");
            bool foundClass = false;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith("classes", StringComparison.Ordinal) ||
                    !entry.FullName.EndsWith(".dex", StringComparison.Ordinal) || entry.Length > 128L * 1024 * 1024)
                    continue;
                using (var source = entry.Open())
                    if (ContainsDescriptor(source, descriptor)) { foundClass = true; break; }
            }
            if (!foundClass)
                throw new BuildFailedException("APK manifest references the picker, but its Java class is absent from DEX.");
        }
    }

    private static bool ContainsDescriptor(Stream source, byte[] descriptor)
    {
        byte[] buffer = new byte[8192];
        int matched = 0;
        int count;
        while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                // This descriptor has no repeated initial 'L', so a one-character
                // restart also handles an occurrence crossing a stream-buffer boundary.
                matched = buffer[i] == descriptor[matched] ? matched + 1 : buffer[i] == descriptor[0] ? 1 : 0;
                if (matched == descriptor.Length) return true;
            }
        }
        return false;
    }
}
