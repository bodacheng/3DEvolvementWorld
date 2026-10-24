using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

/// <summary>CI entry point: local Addressables followed by a release iOS export.</summary>
public static class EnvTestIOSBuild
{
    public static void Build()
    {
        try
        {
#if UNITY_IOS
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS)
                throw new BuildFailedException("Launch Unity with -buildTarget iOS.");
            string bundle = Required("APP_BUNDLE_ID");
            string team = Required("APPLE_TEAM_ID");
            string version = Required("APP_VERSION");
            string number = Required("IOS_BUILD_NUMBER");
            if (!Regex.IsMatch(bundle, @"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$") || !Regex.IsMatch(team, @"^[A-Z0-9]{10}$"))
                throw new BuildFailedException("Invalid iOS bundle identifier or Apple team identifier.");
            if (!Regex.IsMatch(version, @"^[0-9]+(\.[0-9]+){0,2}$") || !Regex.IsMatch(number, @"^[1-9][0-9]*$"))
                throw new BuildFailedException("App version must be numeric and iOS build number must be a positive integer.");
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0 || scenes.Any(scene => !File.Exists(scene)))
                throw new BuildFailedException("All enabled build scenes must exist.");

            PlayerSettings.productName = Environment.GetEnvironmentVariable("APP_PRODUCT_NAME") ?? "DreamRoom";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, bundle);
            PlayerSettings.bundleVersion = version;
            PlayerSettings.iOS.buildNumber = number;
            PlayerSettings.iOS.appleDeveloperTeamID = team;
            PlayerSettings.iOS.appleEnableAutomaticSigning = true;
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            EditorUserBuildSettings.development = false;
            EditorUserBuildSettings.allowDebugging = false;
            EditorUserBuildSettings.connectProfiler = false;
            ConfigureProjectDefaults();
            EnvTestAddressables.ConfigureLocal();
            // ConfigureLocal sets BuildWithPlayer: build content exactly once for this target.
            AssetDatabase.SaveAssets();
            const string output = "Builds/iOS";
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = scenes, locationPathName = output, target = BuildTarget.iOS, options = BuildOptions.None
            });
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("iOS export failed: " + (report == null ? "no build report" : report.summary.result + ", errors=" + report.summary.totalErrors));
            ConfigureArchiveSigning(output, bundle, team);
            var plist = new PlistDocument();
            string plistPath = Path.Combine(output, "Info.plist");
            plist.ReadFromFile(plistPath);
            // This game has no non-exempt encryption; photos and generated content stay local.
            plist.root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
            plist.WriteToFile(plistPath);
            string streaming = Path.Combine(output, "Data/Raw/aa");
            if (!Directory.Exists(streaming) || Directory.GetFiles(streaming, "*.bundle", SearchOption.AllDirectories).Length == 0)
                throw new BuildFailedException("Export contains no local Addressables bundles under Data/Raw/aa.");
            Directory.CreateDirectory("Logs/Jenkins");
            File.WriteAllText("Logs/Jenkins/unity-build.txt", "result=Succeeded\nbundle=" + bundle + "\nversion=" + version + "\nbuild=" + number + "\nbytes=" + report.summary.totalSize + "\n");
            Debug.Log("DREAMROOM_IOS_EXPORT_PASS: " + output);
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

#if UNITY_IOS
    [Serializable]
    sealed class SigningMetadata
    {
        public string bundleId;
        public string teamId;
        public string profileUuid;
        public string certificateSha1;
    }

    static void ConfigureArchiveSigning(string output, string bundle, string team)
    {
        const string metadataPath = "Logs/Jenkins/signing.json";
        if (!File.Exists(metadataPath)) throw new BuildFailedException("Run ci/prepare-ios-signing.py before exporting the CI player.");
        var signing = JsonUtility.FromJson<SigningMetadata>(File.ReadAllText(metadataPath));
        if (signing == null || signing.bundleId != bundle || signing.teamId != team ||
            !Regex.IsMatch(signing.profileUuid ?? "", @"^[A-Fa-f0-9-]{36}$") ||
            !Regex.IsMatch(signing.certificateSha1 ?? "", @"^[A-F0-9]{40}$"))
            throw new BuildFailedException("Signing metadata does not match this iOS build.");
        string projectPath = PBXProject.GetPBXProjectPath(output);
        var project = new PBXProject();
        project.ReadFromFile(projectPath);
        string appTarget = project.GetUnityMainTargetGuid();
        string frameworkTarget = project.GetUnityFrameworkTargetGuid();
        foreach (string target in new[] { appTarget, frameworkTarget })
        {
            project.SetBuildProperty(target, "CODE_SIGN_STYLE", "Manual");
            project.SetBuildProperty(target, "DEVELOPMENT_TEAM", team);
            project.SetBuildProperty(target, "CODE_SIGN_IDENTITY", signing.certificateSha1);
            project.SetBuildProperty(target, "CODE_SIGN_IDENTITY[sdk=iphoneos*]", signing.certificateSha1);
        }
        // Provisioning is an app capability. Never apply the app profile globally
        // or attach it to the UnityFramework library target.
        project.SetBuildProperty(appTarget, "PROVISIONING_PROFILE", signing.profileUuid);
        project.SetBuildProperty(appTarget, "PROVISIONING_PROFILE_SPECIFIER", signing.profileUuid);
        project.SetBuildProperty(frameworkTarget, "PROVISIONING_PROFILE", "");
        project.SetBuildProperty(frameworkTarget, "PROVISIONING_PROFILE_SPECIFIER", "");
        project.WriteToFile(projectPath);
    }
#endif

    public static void ConfigureProjectDefaults()
    {
        ConfigureAppIcon();
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
        AssetDatabase.SaveAssets();
    }

    static void ConfigureAppIcon()
    {
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/AppIcon.png");
        if (texture == null || texture.width != 1024 || texture.height != 1024)
            throw new BuildFailedException("iOS AppIcon must be 1024x1024.");
        var target = NamedBuildTarget.iOS;
        foreach (var kind in PlayerSettings.GetSupportedIconKinds(target))
        {
            var slots = PlayerSettings.GetPlatformIcons(target, kind);
            foreach (var slot in slots) slot.SetTexture(texture, 0);
            PlayerSettings.SetPlatformIcons(target, kind, slots);
        }
    }

    static string Required(string name)
    {
        string value = Environment.GetEnvironmentVariable(name)?.Trim();
        if (string.IsNullOrEmpty(value)) throw new BuildFailedException("Required build environment variable is missing: " + name);
        return value;
    }
}
