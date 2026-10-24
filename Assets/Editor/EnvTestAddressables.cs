using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEngine;

/// <summary>Source-controlled local content, reproducible from the Editor and Jenkins.</summary>
public static class EnvTestAddressables
{
    public const string GroupName = "Local Content";
    public const string ProfileName = "Local";

    [MenuItem("Tools/Content/Configure Local Addressables")]
    public static void ConfigureLocal()
    {
        EnsureFolder(WorldAssets.ContentRoot);
        EnsureFolder(WorldAssets.ContentRoot + "/Materials");
        MigrateMaterial("WorldLitOpaque");
        MigrateMaterial("WorldLitEmissive");
        EnsureCellMaterial();

        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        if (settings == null) throw new BuildFailedException("Addressables settings could not be created.");
        string profile = settings.profileSettings.GetProfileId(ProfileName);
        if (string.IsNullOrEmpty(profile)) profile = settings.profileSettings.AddProfile(ProfileName, settings.activeProfileId);
        settings.activeProfileId = profile;
        settings.profileSettings.SetValue(profile, AddressableAssetSettings.kLocalBuildPath, AddressableAssetSettings.kLocalBuildPathValue);
        settings.profileSettings.SetValue(profile, AddressableAssetSettings.kLocalLoadPath, AddressableAssetSettings.kLocalLoadPathValue);
        settings.BuildRemoteCatalog = false;
        settings.DisableCatalogUpdateOnStartup = true;
        settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer;

        AddressableAssetGroup group = settings.FindGroup(GroupName);
        if (group == null)
            group = settings.CreateGroup(GroupName, true, false, false, null,
                typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
        settings.DefaultGroup = group;
        foreach (AddressableAssetGroup existing in settings.groups)
        {
            if (existing == null) continue;
            BundledAssetGroupSchema schema = existing.GetSchema<BundledAssetGroupSchema>();
            if (schema == null) continue; // Unity's built-in scene/resource bookkeeping group.
            schema.UseDefaultSchemaSettings = false;
            schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
            schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
            schema.IncludeInBuild = true;
            schema.UseUnityWebRequestForLocalBundles = false;
            schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
            schema.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
            ContentUpdateGroupSchema update = existing.GetSchema<ContentUpdateGroupSchema>();
            if (update != null) update.StaticContent = true;
            EditorUtility.SetDirty(schema);
            if (update != null) EditorUtility.SetDirty(update);
        }

        settings.AddLabel("local");
        foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { WorldAssets.ContentRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(path)) continue;
            AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group, false, false);
            string address = path == WorldAssets.OpaquePath ? WorldAssets.OpaqueAddress :
                path == WorldAssets.EmissivePath ? WorldAssets.EmissiveAddress :
                path == WorldAssets.UIPrefabPath ? WorldAssets.UIPrefabAddress :
                path == WorldAssets.CellMaterialPath ? WorldAssets.CellMaterialAddress :
                path.Substring(WorldAssets.ContentRoot.Length + 1);
            entry.SetAddress(address, false);
            entry.SetLabel("local", true, false, false);
        }

        // Packed mode is the reproducible content builder; Editor play mode remains fast asset-database mode.
        for (int index = 0; index < settings.DataBuilders.Count; index++)
            if (settings.DataBuilders[index] is BuildScriptPackedMode) settings.ActivePlayerDataBuilderIndex = index;
        settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
        EditorUtility.SetDirty(group);
        AssetDatabase.SaveAssets();
        ValidateLocal();
        Debug.Log("ADDRESSABLES_LOCAL_CONFIGURED: " + group.entries.Count + " assets; remote catalog disabled; player builds include local bundles.");
    }

    [MenuItem("Tools/Content/Validate Local Addressables")]
    public static void ValidateLocal()
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null || settings.BuildRemoteCatalog || !settings.DisableCatalogUpdateOnStartup)
            throw new BuildFailedException("Local Addressables settings are missing or allow a remote catalog.");
        if (!(settings.ActivePlayerDataBuilder is BuildScriptPackedMode))
            throw new BuildFailedException("Addressables must use the packed content builder.");
        string profile = settings.activeProfileId;
        if (settings.profileSettings.GetValueByName(profile, AddressableAssetSettings.kLocalBuildPath) != AddressableAssetSettings.kLocalBuildPathValue ||
            settings.profileSettings.GetValueByName(profile, AddressableAssetSettings.kLocalLoadPath) != AddressableAssetSettings.kLocalLoadPathValue)
            throw new BuildFailedException("Local Addressables paths must resolve to the packaged StreamingAssets content.");
        HashSet<string> addresses = new HashSet<string>(StringComparer.Ordinal);
        foreach (AddressableAssetGroup group in settings.groups)
        {
            if (group == null) continue;
            BundledAssetGroupSchema schema = group.GetSchema<BundledAssetGroupSchema>();
            if (schema == null) continue;
            if (!schema.IncludeInBuild || schema.BuildPath.GetName(settings) != AddressableAssetSettings.kLocalBuildPath ||
                schema.LoadPath.GetName(settings) != AddressableAssetSettings.kLocalLoadPath || schema.UseUnityWebRequestForLocalBundles)
                throw new BuildFailedException("Addressables group is not packaged locally: " + group.Name);
            foreach (AddressableAssetEntry entry in group.entries)
            {
                if (!addresses.Add(entry.address)) throw new BuildFailedException("Duplicate Addressables address: " + entry.address);
                if (entry.AssetPath.Contains("/Resources/")) throw new BuildFailedException("Move Addressable content out of Resources: " + entry.AssetPath);
            }
        }
        ValidateMaterial(settings, WorldAssets.OpaquePath, WorldAssets.OpaqueAddress, false);
        ValidateMaterial(settings, WorldAssets.EmissivePath, WorldAssets.EmissiveAddress, true);
        GameObject ui = AssetDatabase.LoadAssetAtPath<GameObject>(WorldAssets.UIPrefabPath);
        AddressableAssetEntry uiEntry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(WorldAssets.UIPrefabPath));
        if (ui == null || ui.GetComponent<DreamRoomUIView>() == null || uiEntry == null || uiEntry.address != WorldAssets.UIPrefabAddress)
            throw new BuildFailedException("Author the UI prefab and register its local Addressables entry: " + WorldAssets.UIPrefabPath);
        DreamRoomUIPrefabAuthoring.ValidatePrefab(ui);
        Material cell = AssetDatabase.LoadAssetAtPath<Material>(WorldAssets.CellMaterialPath);
        AddressableAssetEntry cellEntry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(WorldAssets.CellMaterialPath));
        if (cell == null || cell.shader == null || cell.shader.name != "DreamRoom/CellBody" ||
            cellEntry == null || cellEntry.address != WorldAssets.CellMaterialAddress)
            throw new BuildFailedException("Cell creature shader/material must be retained in local Addressables.");
        foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { WorldAssets.ContentRoot }))
        {
            if (!AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(guid)) && settings.FindAssetEntry(guid) == null)
                throw new BuildFailedException("Local content is missing an Addressables entry: " + AssetDatabase.GUIDToAssetPath(guid));
        }
    }

    [MenuItem("Tools/Content/Build Local Addressables")]
    public static void BuildLocal()
    {
        ConfigureLocal();
        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
        if (result == null || !string.IsNullOrEmpty(result.Error))
            throw new BuildFailedException("Local Addressables build failed: " + (result == null ? "no build result" : result.Error));
        Debug.Log("ADDRESSABLES_LOCAL_BUILD_PASS: " + EditorUserBuildSettings.activeBuildTarget + "; output=" + result.OutputPath);
    }

    private static void ValidateMaterial(AddressableAssetSettings settings, string path, string address, bool emission)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        AddressableAssetEntry entry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
        if (entry == null || entry.address != address || material == null || material.shader == null ||
            material.shader.name != "Universal Render Pipeline/Lit" || material.IsKeywordEnabled("_EMISSION") != emission)
            throw new BuildFailedException("Local material or required URP shader variant is invalid: " + path);
    }

    private static void EnsureCellMaterial()
    {
        if (AssetDatabase.LoadAssetAtPath<Material>(WorldAssets.CellMaterialPath) != null) return;
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(WorldAssets.CellShaderPath);
        if (shader == null) throw new BuildFailedException("Cell body shader is missing: " + WorldAssets.CellShaderPath);
        var material = new Material(shader) { name = WorldAssets.CellMaterialAddress };
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_GlowStrength", 1.5f);
        AssetDatabase.CreateAsset(material, WorldAssets.CellMaterialPath);
    }

    private static void MigrateMaterial(string name)
    {
        string oldPath = "Assets/Resources/" + name + ".mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(oldPath) == null) return;
        string destination = WorldAssets.ContentRoot + "/Materials/" + name + ".mat";
        string error = AssetDatabase.MoveAsset(oldPath, destination);
        if (!string.IsNullOrEmpty(error)) throw new BuildFailedException("Cannot migrate " + oldPath + ": " + error);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}

// Runs before AddressablesPlayerBuildProcessor (order 1), including normal Editor Build clicks.
public sealed class EnvTestLocalContentBuildProcessor : BuildPlayerProcessor
{
    public override int callbackOrder => 0;
    public override void PrepareForBuild(BuildPlayerContext context) => EnvTestAddressables.ConfigureLocal();
}
