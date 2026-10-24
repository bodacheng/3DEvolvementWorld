using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.AddressableAssets.ResourceLocators;

/// <summary>Retains local Addressables handles for the lifetime of the procedural world.</summary>
public static class WorldAssets
{
    public const string OpaqueAddress = "WorldLitOpaque";
    public const string EmissiveAddress = "WorldLitEmissive";
    public const string CellMaterialAddress = "DreamCellBody";
    public const string UIPrefabAddress = "DreamRoomUI";
    public const string ContentRoot = "Assets/LocalContent";
    public const string OpaquePath = ContentRoot + "/Materials/WorldLitOpaque.mat";
    public const string EmissivePath = ContentRoot + "/Materials/WorldLitEmissive.mat";
    public const string CellMaterialPath = ContentRoot + "/Materials/DreamCellBody.mat";
    public const string CellShaderPath = ContentRoot + "/Shaders/DreamCellBody.shader";
    public const string UIPrefabPath = ContentRoot + "/UI/DreamRoomUI.prefab";

    private static AsyncOperationHandle<IResourceLocator> initialization;
    private static AsyncOperationHandle<Material> opaque;
    private static AsyncOperationHandle<Material> emissive;
    private static AsyncOperationHandle<GameObject> uiPrefab;
    private static AsyncOperationHandle<Material> cellMaterial;
    private static bool loading;
    public static bool IsReady { get; private set; }
    public static string Error { get; private set; }
    public static GameObject UIPrefab => uiPrefab.IsValid() && uiPrefab.Status == AsyncOperationStatus.Succeeded ? uiPrefab.Result : null;

    public static IEnumerator Initialize()
    {
        if (IsReady || Error != null) yield break;
        if (loading)
        {
            while (loading) yield return null;
            yield break;
        }
        loading = true;
        Error = null;
        initialization = Addressables.InitializeAsync(false);
        yield return initialization;
        if (initialization.Status != AsyncOperationStatus.Succeeded)
        {
            Fail("Local Addressables catalog failed to initialize", initialization.OperationException);
            yield break;
        }

        // Async loading avoids blocking the main thread during iOS bundle initialization.
        opaque = Addressables.LoadAssetAsync<Material>(OpaqueAddress);
        emissive = Addressables.LoadAssetAsync<Material>(EmissiveAddress);
        uiPrefab = Addressables.LoadAssetAsync<GameObject>(UIPrefabAddress);
        cellMaterial = Addressables.LoadAssetAsync<Material>(CellMaterialAddress);
        yield return opaque;
        yield return emissive;
        yield return uiPrefab;
        yield return cellMaterial;
        if (opaque.Status != AsyncOperationStatus.Succeeded || emissive.Status != AsyncOperationStatus.Succeeded)
        {
            Fail("Local world materials failed to load", opaque.OperationException ?? emissive.OperationException);
            yield break;
        }
        if (!Valid(opaque.Result) || !Valid(emissive.Result) || !emissive.Result.IsKeywordEnabled("_EMISSION"))
        {
            Fail("Local world materials are missing their URP Lit shader variants", null);
            yield break;
        }
        if (uiPrefab.Status != AsyncOperationStatus.Succeeded || uiPrefab.Result == null ||
            uiPrefab.Result.GetComponent<DreamRoomUIView>() == null)
        {
            Fail("Local UI prefab failed to load or is missing DreamRoomUIView", uiPrefab.OperationException);
            yield break;
        }
        if (cellMaterial.Status != AsyncOperationStatus.Succeeded || cellMaterial.Result == null ||
            cellMaterial.Result.shader == null || cellMaterial.Result.shader.name != "DreamRoom/CellBody") {
            Fail("Local cellular creature material failed to load", cellMaterial.OperationException);
            yield break;
        }
        IsReady = true;
        loading = false;
    }

    public static Material GetLitTemplate(bool useEmission = false)
    {
        if (!IsReady) throw new InvalidOperationException("Wait for WorldAssets.Initialize before creating world materials. " + Error);
        return useEmission ? emissive.Result : opaque.Result;
    }

    public static Material GetCellTemplate()
    {
        if (!IsReady) throw new InvalidOperationException("Wait for WorldAssets.Initialize before creating cell bodies. " + Error);
        return cellMaterial.Result;
    }

    private static bool Valid(Material material)
    {
        return material != null && material.shader != null && material.shader.name == "Universal Render Pipeline/Lit";
    }

    private static void Fail(string message, Exception cause)
    {
        // A successful UI load must remain usable to display a material/catalog
        // failure in a player build, where the scene preview has been stripped.
        if (UIPrefab != null && UIPrefab.GetComponent<DreamRoomUIView>() != null) {
            IsReady = false; loading = false;
            if (opaque.IsValid()) Addressables.Release(opaque);
            if (emissive.IsValid()) Addressables.Release(emissive);
            if (cellMaterial.IsValid()) Addressables.Release(cellMaterial);
            opaque = default; emissive = default; cellMaterial = default;
        } else Release();
        Error = message + (cause == null ? "." : ": " + cause.Message);
        Debug.LogError(Error);
    }

    // Domain reload may be disabled in the Editor; never retain invalid handles between sessions.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Release()
    {
        IsReady = false;
        loading = false;
        Error = null;
        if (opaque.IsValid()) Addressables.Release(opaque);
        if (emissive.IsValid()) Addressables.Release(emissive);
        if (uiPrefab.IsValid()) Addressables.Release(uiPrefab);
        if (cellMaterial.IsValid()) Addressables.Release(cellMaterial);
        if (initialization.IsValid()) Addressables.Release(initialization);
        opaque = default;
        emissive = default;
        uiPrefab = default;
        cellMaterial = default;
        initialization = default;
    }
}
