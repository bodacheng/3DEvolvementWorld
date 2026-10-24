using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

/// <summary>Packages the local-only Apple photo adapters; never opens the photo library.</summary>
public sealed class AlbumDreamAppleBuild : IPreprocessBuildWithReport
{
    const string MacSource = "Assets/Plugins/macOS/Source/AlbumDreamPhotos.mm";
    const string MacBundle = "Assets/Plugins/macOS/AlbumDreamPhotos.bundle";
    const string PhotosEntitlement = "com.apple.security.personal-information.photos-library";
    const string Usage = "仅在你选择一个相册或明确选择已授权图库后，在本机合并其中至多 64 张照片的缩略图；较大相册均匀抽样。用颜色、构图和粗略人物/动物轮廓生成世界与生物，不修改、上传照片或识别身份。";
    public int callbackOrder => -100;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.StandaloneOSX) EnsureMacPlugin();
#if UNITY_IOS
        if (report.summary.platform == BuildTarget.iOS &&
            Version.TryParse(PlayerSettings.iOS.targetOSVersionString, out Version version) && version.Major < 14)
            throw new BuildFailedException("Album photo selection requires an iOS deployment target of 14.0 or newer.");
#endif
    }

    [MenuItem("Tools/Album Dream/Rebuild macOS Photos Plugin")]
    public static void RebuildMacPlugin()
    {
#if UNITY_EDITOR_OSX
        Run("/bin/sh", Quote(Path.GetFullPath("Assets/Plugins/macOS/Source/build-macos.sh")));
        AssetDatabase.ImportAsset(MacBundle, ImportAssetOptions.ForceUpdate);
        UnityEngine.Debug.Log("Album Dream: universal macOS Photos plugin rebuilt.");
#else
        throw new BuildFailedException("Rebuilding the macOS photo plugin requires macOS with Xcode command line tools.");
#endif
    }

    static void EnsureMacPlugin()
    {
        string binary = Path.Combine(MacBundle, "Contents/MacOS/AlbumDreamPhotos");
        string stamp = Path.Combine(MacBundle, "Contents/Resources/source.sha256");
        string expected;
        using (SHA256 sha = SHA256.Create())
            expected = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(MacSource))).Replace("-", "").ToLowerInvariant();
        if (!File.Exists(binary) || !File.Exists(stamp) || File.ReadAllText(stamp).Trim() != expected)
            RebuildMacPlugin();
        var importer = AssetImporter.GetAtPath(MacBundle) as PluginImporter;
        if (importer == null || !importer.GetCompatibleWithPlatform(BuildTarget.StandaloneOSX))
            throw new BuildFailedException("AlbumDreamPhotos.bundle must be enabled for macOS in its plugin import settings.");
    }

    [PostProcessBuild(1000)]
    public static void ConfigureApplePlayer(BuildTarget target, string path)
    {
#if UNITY_IOS
        if (target == BuildTarget.iOS)
        {
            string projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string frameworkTarget = project.GetUnityFrameworkTargetGuid();
            // AlbumDreamPhotoPicker contains @try/@catch around UIKit dispatch.
            project.SetBuildProperty(frameworkTarget, "GCC_ENABLE_OBJC_EXCEPTIONS", "YES");
            project.AddFrameworkToProject(frameworkTarget, "Photos.framework", false);
            project.AddFrameworkToProject(frameworkTarget, "ImageIO.framework", false);
            project.AddFrameworkToProject(frameworkTarget, "Vision.framework", false);
            project.WriteToFile(projectPath);
            string plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetString("NSPhotoLibraryUsageDescription", Usage);
            plist.WriteToFile(plistPath);
        }
#endif
        if (target != BuildTarget.StandaloneOSX) return;
        string infoPath = Path.Combine(path, "Contents/Info.plist");
        if (!File.Exists(infoPath))
            throw new BuildFailedException("Album Dream currently supports direct macOS .app builds. Build a macOS player without 'Create Xcode Project', or configure its Photos usage description and Photos entitlement manually.");

        // Unity creates an ad-hoc development signature. Preserve existing entitlements
        // and replace this signature after changing Info.plist. A distribution pipeline
        // should sign this local player with its own identity after this callback.
        string details = Run("/usr/bin/codesign", "-dvv " + Quote(path), false);
        if (details.Contains("Authority="))
            throw new BuildFailedException("Album Dream must configure Photos before distribution signing. Run the signing callback after order 1000; the existing developer signature was not changed.");
        string entitlementXml = Run("/usr/bin/codesign", "-d --entitlements :- " + Quote(path), false);
        int xmlStart = entitlementXml.IndexOf("<?xml", StringComparison.Ordinal);
        int xmlEnd = entitlementXml.LastIndexOf("</plist>", StringComparison.Ordinal);
        XDocument entitlements = xmlStart >= 0 && xmlEnd > xmlStart
            ? XDocument.Parse(entitlementXml.Substring(xmlStart, xmlEnd + 8 - xmlStart))
            : NewPlist();
        Set(entitlements, PhotosEntitlement, new XElement("true"));
        string entitlementPath = Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar) + ".albumdream.entitlements");
        SaveApplePlist(entitlements, entitlementPath);
        var info = XDocument.Load(infoPath);
        Set(info, "NSPhotoLibraryUsageDescription", new XElement("string", Usage));
        SaveApplePlist(info, infoPath);
        Run("/usr/bin/codesign", "--force --sign - --preserve-metadata=identifier,flags,runtime --entitlements " + Quote(entitlementPath) + " " + Quote(path));
        Run("/usr/bin/codesign", "--verify --strict " + Quote(path));
    }

    static XDocument NewPlist() => new XDocument(new XDeclaration("1.0", "UTF-8", null),
        new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
        new XElement("plist", new XAttribute("version", "1.0"), new XElement("dict")));

    static void SaveApplePlist(XDocument document, string path)
    {
        // General XML serializers can emit a BOM, <true />, or an empty DTD
        // internal subset ([]). AMFI and Apple's plist readers reject some of
        // these valid XML forms, so normalize with Apple's own serializer.
        document.DocumentType?.Remove();
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false))) document.Save(writer);
        Run("/usr/bin/plutil", "-convert xml1 " + Quote(path));
    }

    static void Set(XDocument document, string key, XElement value)
    {
        XElement dict = document.Root?.Element("dict");
        if (dict == null) throw new BuildFailedException("Invalid Apple property list.");
        XElement existing = dict.Elements("key").FirstOrDefault(element => element.Value == key);
        if (existing == null) { dict.Add(new XElement("key", key), value); return; }
        XElement oldValue = existing.ElementsAfterSelf().FirstOrDefault();
        if (oldValue == null) existing.AddAfterSelf(value);
        else oldValue.ReplaceWith(value);
    }

    // ProcessStartInfo executes directly, without a shell or command expansion.
    static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    static string Run(string executable, string arguments, bool requireSuccess = true)
    {
        using (var process = new Process())
        {
            process.StartInfo = new ProcessStartInfo(executable, arguments) {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true
            };
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000)) { process.Kill(); throw new BuildFailedException("Apple photo plugin build tool timed out."); }
            string output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            if (requireSuccess && process.ExitCode != 0) throw new BuildFailedException("Apple photo plugin build failed: " + output);
            return output;
        }
    }
}
