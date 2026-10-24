#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

// Synthetic pixels only. These checks never open a picker, request permission,
// enumerate an album, or read the user's actual photo library or world save.
public sealed partial class EvolvingVoxelGame
{
    private string albumValidationOriginalSavePath;
    private string albumValidationDirectory;

    private static AlbumDreamPhotoPixels AlbumCheckSolid(byte r, byte g, byte b, byte alpha = 255)
    {
        Color32[] pixels = new Color32[64 * 64];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(r, g, b, alpha);
        return new AlbumDreamPhotoPixels(pixels, 64, 64);
    }

    public static void ValidateAlbumDreamAlgorithms()
    {
        AlbumDreamPhotoPixels red = AlbumCheckSolid(255, 0, 0);
        AlbumDreamPhotoPixels blue = AlbumCheckSolid(0, 0, 255);
        AlbumDreamPhotoPixels black = AlbumCheckSolid(0, 0, 0);
        AlbumDreamProfile a = AlbumDreamAnalysis.Analyze(new[] { red });
        AlbumDreamProfile b = AlbumDreamAnalysis.Analyze(new[] { blue });
        RequireGeneration(a.paletteR[0] == 1f && a.paletteG[0] == 0f && b.paletteB[0] == 1f, "album palette does not reflect source pixels");
        RequireGeneration(a.contrast == 0f && a.edgeComplexity == 0f && a.symmetry == 1f, "solid photo feature extraction");
        RequireGeneration(a.signature != b.signature, "photo colours do not change dream recipe");
        AlbumDreamProfile forward = AlbumDreamAnalysis.Analyze(new[] { red, blue, black });
        AlbumDreamProfile reverse = AlbumDreamAnalysis.Analyze(new[] { black, blue, red });
        RequireGeneration(JsonUtility.ToJson(forward) == JsonUtility.ToJson(reverse), "album selection order changes aggregate");

        AlbumDreamPhotoPixels checker = AlbumCheckSolid(0, 0, 0);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            if ((x + y) % 2 == 0) checker.pixels[y * 64 + x] = new Color32(255, 255, 255, 255);
        AlbumDreamProfile c = AlbumDreamAnalysis.Analyze(new[] { checker });
        RequireGeneration(c.contrast > 0.99f && c.edgeComplexity > 0.99f && c.symmetry == 0f, "checkerboard contrast/edge/symmetry measurement");
        AlbumDreamProfile transparentRed = AlbumDreamAnalysis.Analyze(new[] { AlbumCheckSolid(255, 0, 0, 0) });
        AlbumDreamProfile transparentBlue = AlbumDreamAnalysis.Analyze(new[] { AlbumCheckSolid(0, 0, 255, 0) });
        RequireGeneration(transparentRed.signature == transparentBlue.signature, "hidden transparent pixels affect dream");

        string recipe = JsonUtility.ToJson(forward);
        AlbumDreamProfile restored = AlbumDreamAnalysis.Sanitize(JsonUtility.FromJson<AlbumDreamProfile>(recipe));
        RequireGeneration(JsonUtility.ToJson(restored) == recipe, "dream recipe changes after JSON roundtrip");
        a.paletteR[0] = float.NaN;
        a.spatialPalette[5] = 999;
        a.distortion = float.PositiveInfinity;
        AlbumDreamProfile clean = AlbumDreamAnalysis.Sanitize(a);
        RequireGeneration(clean != null && clean.paletteR[0] == 0.5f && clean.spatialPalette[5] == 2 && clean.distortion == 0.65f, "dream recipe finite/range sanitization");
        RequireGeneration(float.IsNaN(a.paletteR[0]) && a.spatialPalette[5] == 999, "dream sanitization mutates input");
        a.spatialLuma = new int[1];
        RequireGeneration(AlbumDreamAnalysis.Sanitize(a) == null, "malformed dream grid accepted");
        b.version = 999;
        RequireGeneration(AlbumDreamAnalysis.Sanitize(b) == null, "unknown dream recipe version accepted");

        int rejected = 0;
        try { AlbumDreamAnalysis.Analyze(null); } catch (ArgumentException) { rejected++; }
        try { AlbumDreamAnalysis.Analyze(new AlbumDreamPhotoPixels[0]); } catch (ArgumentException) { rejected++; }
        try { AlbumDreamAnalysis.Analyze(new AlbumDreamPhotoPixels[AlbumDreamAnalysis.MaximumPhotos + 1]); } catch (ArgumentException) { rejected++; }
        try { AlbumDreamAnalysis.Analyze(new[] { new AlbumDreamPhotoPixels(new Color32[2], 2, 2) }); } catch (ArgumentException) { rejected++; }
        RequireGeneration(rejected == 4, "album analyzer input validation");
        AlbumDreamPhotoPixels[] maximum = new AlbumDreamPhotoPixels[AlbumDreamAnalysis.MaximumPhotos];
        for (int i = 0; i < maximum.Length; i++) maximum[i] = red;
        RequireGeneration(AlbumDreamAnalysis.Analyze(maximum).sourcePhotoCount == AlbumDreamAnalysis.MaximumPhotos, "maximum photo selection rejected");
        AlbumDreamProfile singleColourAlbum = AlbumDreamAnalysis.Analyze(maximum);
        maximum[maximum.Length - 1] = blue;
        AlbumDreamProfile latePhotoAlbum = AlbumDreamAnalysis.Analyze(maximum);
        RequireGeneration(singleColourAlbum.signature != latePhotoAlbum.signature &&
            singleColourAlbum.meanLuminance != latePhotoAlbum.meanLuminance,
            "photos beyond the old 12-photo limit did not contribute to the combined world recipe");
        RequireGeneration(AlbumDreamAnalysis.Sanitize(latePhotoAlbum).sourcePhotoCount == maximum.Length,
            "large album recipe cannot survive persistence validation");
        ValidateEditorAlbumSelection();
        Debug.Log("ALBUM_CHECK: synthetic palette/statistics, order invariance, transparency, sanitization, limits and recipe roundtrip passed.");
    }

    private static void ValidateEditorAlbumSelection()
    {
        string directory = Path.Combine(Application.temporaryCachePath, "AlbumCollectionChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            for (int i = 0; i < 70; i++) File.WriteAllBytes(Path.Combine(directory, $"photo-{i:D3}.JPG"), Array.Empty<byte>());
            File.WriteAllText(Path.Combine(directory, "not-an-image.txt"), "synthetic file");
            Directory.CreateDirectory(Path.Combine(directory, "other-album"));
            File.WriteAllBytes(Path.Combine(directory, "other-album", "excluded.png"), Array.Empty<byte>());
            string[] selected = AlbumPhotoImportBridge.SelectEditorAlbumPaths(directory, 64, out int total);
            RequireGeneration(total == 70 && selected.Length == 64 &&
                Path.GetFileName(selected[0]) == "photo-000.JPG" && Path.GetFileName(selected[63]) == "photo-069.JPG",
                "album folder must sample across its complete image collection without reading adjacent albums");
            for (int i = 1; i < selected.Length; i++)
                RequireGeneration(string.CompareOrdinal(selected[i - 1], selected[i]) < 0, "album folder sampling duplicated an image");
            string[] again = AlbumPhotoImportBridge.SelectEditorAlbumPaths(directory, 64, out _);
            RequireGeneration(string.Join("|", selected) == string.Join("|", again), "same album folder sampling is unstable");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static string AlbumCheckPng(AlbumDreamPhotoPixels source)
    {
        Texture2D texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try
        {
            texture.SetPixels32(source.pixels);
            texture.Apply(false, false);
            return Convert.ToBase64String(texture.EncodeToPNG());
        }
        finally { Destroy(texture); }
    }

    private void AlbumCheckEvent(string request, string kind, string image = null, AlbumDreamSubject[] subjects = null,
        int total = 0, int selected = 0, int processed = 0)
    {
        OnAlbumPhotoEvent(JsonUtility.ToJson(new AlbumPhotoEvent { requestId = request, kind = kind, image = image, subjects = subjects, total = total, selected = selected, processed = processed }));
    }

    private static bool AlbumCheckPixelsCleared(Color32[] pixels)
    {
        foreach (Color32 pixel in pixels)
            if (pixel.r != 0 || pixel.g != 0 || pixel.b != 0 || pixel.a != 0) return false;
        return true;
    }

    private int AlbumCheckMeshFingerprint()
    {
        Mesh mesh = backroomsChunks[new BackroomsTopology.Key(0, 0)].Mesh;
        unchecked
        {
            int signature = mesh.vertexCount;
            foreach (Vector3 vertex in mesh.vertices) signature = signature * 31 + vertex.GetHashCode();
            return signature;
        }
    }

    public void ValidateAlbumDreamRuntime()
    {
        enabled = false;
        albumValidationOriginalSavePath = savePath;
        albumValidationDirectory = Path.Combine(Application.temporaryCachePath, "AlbumDreamChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(albumValidationDirectory);
        savePath = Path.Combine(albumValidationDirectory, "synthetic-world.json");
        string redPng = AlbumCheckPng(AlbumCheckSolid(255, 0, 0));
        string bluePng = AlbumCheckPng(AlbumCheckSolid(0, 0, 255));

        RequireGeneration(!TryReadAlbumThumbnail("not base64", out _), "malformed image encoding accepted");
        byte[] hostile = Convert.FromBase64String(redPng);
        hostile[16] = 0x7f; hostile[17] = 0xff; hostile[18] = 0xff; hostile[19] = 0xff;
        RequireGeneration(!TryReadAlbumThumbnail(Convert.ToBase64String(hostile), out _), "oversized PNG reached decoder");
        hostile[16] = hostile[17] = hostile[18] = hostile[19] = 0;
        RequireGeneration(!TryReadAlbumThumbnail(Convert.ToBase64String(hostile), out _), "zero-width PNG accepted");
        RequireGeneration(TryReadAlbumThumbnail(redPng, out AlbumDreamPhotoPixels decoded) && decoded.width == 64 && decoded.height == 64, "valid normalized PNG rejected");
        Array.Clear(decoded.pixels, 0, decoded.pixels.Length);

        ClearAlbumDreamSelection();
        AlbumCheckEvent("unsolicited", "photo", redPng);
        RequireGeneration(albumPhotoSamples.Count == 0 && pendingAlbumDream == null, "photo callback accepted before consent/import state");
        albumImportRequest = "cancelled-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent("wrong-request", "photo", redPng);
        RequireGeneration(albumPhotoSamples.Count == 0, "wrong request photo accepted");
        AlbumCheckEvent(albumImportRequest, "photo", redPng);
        Color32[] cancelledPixels = albumPhotoSamples[0].pixels;
        ClearAlbumDreamSelection();
        AlbumCheckEvent("cancelled-synthetic-request", "photo", bluePng);
        AlbumCheckEvent("cancelled-synthetic-request", "complete");
        RequireGeneration(albumPhotoSamples.Count == 0 && pendingAlbumDream == null && AlbumCheckPixelsCleared(cancelledPixels), "late cancel callback or cancelled pixels retained");

        string worldBeforeFailures = CurrentWorldKeyword;
        foreach (string terminal in new[] { "denied", "error", "cancel", "timeout" })
        {
            string failedRequest = "synthetic-" + terminal;
            albumImportRequest = failedRequest;
            albumDreamImportState = AlbumDreamImportState.Importing;
            albumImportDeadline = Time.realtimeSinceStartup + 30f;
            AlbumCheckEvent(failedRequest, "photo", redPng);
            Color32[] rejectedPixels = albumPhotoSamples[0].pixels;
            if (terminal == "timeout")
            {
                albumImportDeadline = Time.realtimeSinceStartup - 1f;
                TickAlbumDreamImport();
            }
            else AlbumCheckEvent(failedRequest, terminal);
            RequireGeneration(albumDreamImportState == AlbumDreamImportState.Consent && string.IsNullOrEmpty(albumImportRequest) &&
                pendingAlbumDream == null && albumPhotoSamples.Count == 0 && AlbumCheckPixelsCleared(rejectedPixels),
                terminal + " failed to invalidate import and clear photo memory");
            AlbumCheckEvent(failedRequest, "photo", bluePng);
            AlbumCheckEvent(failedRequest, "complete");
            RequireGeneration(pendingAlbumDream == null && albumPhotoSamples.Count == 0 && CurrentWorldKeyword == worldBeforeFailures && !File.Exists(savePath),
                terminal + " late callback changed world or created a save");
            ClearAlbumDreamSelection();
        }

        albumImportRequest = "empty-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent(albumImportRequest, "complete");
        RequireGeneration(albumDreamImportState == AlbumDreamImportState.Consent && pendingAlbumDream == null &&
            albumPhotoSamples.Count == 0 && string.IsNullOrEmpty(albumImportRequest) &&
            CurrentWorldKeyword == worldBeforeFailures && !File.Exists(savePath), "empty completion generated recipe or changed world");
        ClearAlbumDreamSelection();

        albumImportRequest = "single-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent(albumImportRequest, "photo", redPng);
        Color32[] singlePixels = albumPhotoSamples[0].pixels;
        AlbumCheckEvent(albumImportRequest, "complete");
        RequireGeneration(pendingAlbumDream == null && albumDreamImportState == AlbumDreamImportState.Consent &&
            AlbumCheckPixelsCleared(singlePixels), "one photograph incorrectly completed a collection import");
        ClearAlbumDreamSelection();

        albumImportRequest = "capped-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent(albumImportRequest, "collection", total: 120, selected: MaxAlbumPhotos);
        AlbumCheckEvent(albumImportRequest, "progress", total: 120, selected: MaxAlbumPhotos, processed: 20);
        RequireGeneration(albumTotalPhotos == 120 && albumSelectedPhotos == MaxAlbumPhotos && albumProcessedPhotos == 20 &&
            albumImportDeadline > Time.realtimeSinceStartup + 50f, "album progress or active-work timeout was not updated");
        AlbumCheckEvent("wrong-request", "progress", total: 1, selected: 1, processed: 1);
        RequireGeneration(albumTotalPhotos == 120 && albumProcessedPhotos == 20, "foreign progress changed the active collection");
        for (int i = 0; i <= MaxAlbumPhotos; i++) AlbumCheckEvent(albumImportRequest, "photo", i == MaxAlbumPhotos ? bluePng : redPng);
        RequireGeneration(albumPhotoSamples.Count == MaxAlbumPhotos, "native callback import exceeded the album cap");
        AlbumCheckEvent(albumImportRequest, "complete");
        RequireGeneration(pendingAlbumDream != null && pendingAlbumDream.sourcePhotoCount == MaxAlbumPhotos &&
            pendingAlbumDream.paletteR[0] == 1f && pendingAlbumDream.paletteB[0] == 0f && albumPhotoSamples.Count == 0,
            "overflow callback influenced capped dream recipe");
        ClearAlbumDreamSelection();

        albumImportRequest = "disabled-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent(albumImportRequest, "photo", redPng);
        Color32[] disabledPixels = albumPhotoSamples[0].pixels;
        OnDisable(); // Exercise the real lifecycle path without opening a native picker.
        AlbumCheckEvent("disabled-synthetic-request", "photo", bluePng);
        AlbumCheckEvent("disabled-synthetic-request", "complete");
        RequireGeneration(albumDreamImportState == AlbumDreamImportState.Closed && pendingAlbumDream == null &&
            albumPhotoSamples.Count == 0 && string.IsNullOrEmpty(albumImportRequest) && AlbumCheckPixelsCleared(disabledPixels) &&
            CurrentWorldKeyword == worldBeforeFailures, "OnDisable retained photo data or accepted a late callback");

        albumImportRequest = "active-synthetic-request";
        albumDreamImportState = AlbumDreamImportState.Importing;
        AlbumCheckEvent(albumImportRequest, "photo", "invalid");
        RequireGeneration(albumSkippedPhotos == 1 && albumPhotoSamples.Count == 0, "invalid photo failed to skip");
        AlbumCheckEvent(albumImportRequest, "photo", redPng, new[] {
            new AlbumDreamSubject { kind = "human", confidence = .95f, bodyAspect = .5f, limbRatio = .9f, proportionsMeasured = true },
            new AlbumDreamSubject { kind = "quadruped", confidence = .87f, bodyAspect = 1.7f, limbRatio = .6f, proportionsMeasured = true }
        });
        Color32[] completedPixels = albumPhotoSamples[0].pixels;
        AlbumCheckEvent(albumImportRequest, "photo", redPng);
        AlbumCheckEvent("wrong-request", "complete");
        RequireGeneration(albumDreamImportState == AlbumDreamImportState.Importing, "wrong request completed current import");
        AlbumCheckEvent(albumImportRequest, "complete");
        RequireGeneration(albumDreamImportState == AlbumDreamImportState.Review && pendingAlbumDream != null &&
            albumPhotoSamples.Count == 0 && AlbumCheckPixelsCleared(completedPixels), "analysis did not release thumbnail memory");
        RequireGeneration(pendingAlbumDream.creatureSeeds.Length == 2 && pendingAlbumDream.creatureSeeds[0].kind == "human" &&
            pendingAlbumDream.creatureSeeds[1].kind == "quadruped", "native subject JSON did not reach the reviewed creature recipe");
        string pending = JsonUtility.ToJson(pendingAlbumDream);
        AlbumCheckEvent("active-synthetic-request", "photo", bluePng);
        RequireGeneration(JsonUtility.ToJson(pendingAlbumDream) == pending && albumPhotoSamples.Count == 0, "late completed-request callback changed recipe");

        GenerateAlbumDream();
        RequireGeneration(IsAlbumDreamWorld && IsBackroomsWorld && blocks.Count == 0, "album recipe did not generate a streamed dream world");
        RequireGeneration(pendingAlbumDream == null && albumPhotoSamples.Count == 0 && albumDreamImportState == AlbumDreamImportState.Closed, "generation retained pending photo data");
        RequireGeneration(!referenceFetchInProgress && !creatureReferenceFetchInProgress && !openAssetFetchInProgress, "album dream started network reference fetching");
        playerMover.SetInputEnabled(false);
        int fixedSeed = worldSeed;
        int redMesh = AlbumCheckMeshFingerprint();
        Color redWall = backroomsMaterials[0].color;
        int collisionCount = backroomsChunks[new BackroomsTopology.Key(0, 0)].Root.GetComponents<BoxCollider>().Length;

        keywordProfile.albumDream = AlbumDreamAnalysis.Analyze(new[] { AlbumCheckSolid(0, 0, 255) });
        InitializeBackroomsWorld();
        RequireGeneration(worldSeed == fixedSeed && redWall != backroomsMaterials[0].color && redMesh != AlbumCheckMeshFingerprint(), "actual dream mesh/material do not change with source pixels at fixed seed");
        RequireGeneration(collisionCount == backroomsChunks[new BackroomsTopology.Key(0, 0)].Root.GetComponents<BoxCollider>().Length, "photo motifs unexpectedly introduce colliders");

        // A non-photographic four-colour pattern makes the screenshot inspectable.
        AlbumDreamPhotoPixels patterned = AlbumCheckSolid(0, 0, 0);
        Color32[] colors = { new Color32(181, 85, 111, 255), new Color32(36, 75, 83, 255),
            new Color32(218, 171, 111, 255), new Color32(64, 39, 81, 255) };
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++) patterned.pixels[y * 64 + x] = colors[((x / 8) * 3 + y / 8 + (x > 20 && x < 44 ? 1 : 0)) % colors.Length];
        keywordProfile.albumDream = AlbumDreamAnalysis.Analyze(new[] { patterned }, 0.86f);
        InitializeBackroomsWorld();
        string recipeBefore = JsonUtility.ToJson(keywordProfile.albumDream);
        int meshBefore = AlbumCheckMeshFingerprint();
        Color wallBefore = backroomsMaterials[0].color;
        PersistStateIfNeeded(true);
        string serialized = File.ReadAllText(savePath);
        RequireGeneration(!serialized.Contains(redPng) && !serialized.Contains(bluePng) && !serialized.Contains("pixels") && !serialized.Contains("requestId"), "snapshot contains source photo payload");
        RequireGeneration(TryLoadPersistentWorld() && IsAlbumDreamWorld && worldSeed == fixedSeed, "album dream save reload failed");
        RequireGeneration(recipeBefore == JsonUtility.ToJson(keywordProfile.albumDream) && meshBefore == AlbumCheckMeshFingerprint() && wallBefore == backroomsMaterials[0].color, "dream recipe/geometry/material changed after reload");
        playerMover.SetInputEnabled(false);
        RefreshSavedWorldSnapshot();
        RequireGeneration(hasSavedWorldSnapshot && savedWorldIsAlbumDream, "menu does not recognize saved album dream");
        Debug.Log("ALBUM_CHECK: bounded PNG decoding, consent state, request isolation, denied/error/cancel/timeout, empty completion, 64-photo collection cap, collection progress, one-photo rejection, OnDisable and late callbacks, memory release, fixed-seed visual differences, collision count, local-only flags and dream save/load passed.");
    }

    public void PrepareAlbumDreamValidationView()
    {
        RequireGeneration(IsAlbumDreamWorld, "album screenshot requires generated dream world");
        BackroomsChunkRuntime chunk = backroomsChunks[GetBackroomsPlayerChunk()];
        Vector3 relative = playerRoot.position - chunk.Root.position;
        int x = Mathf.Clamp(Mathf.FloorToInt(relative.x / BackroomsRoomSize), 0, 3);
        int z = Mathf.Clamp(Mathf.FloorToInt(relative.z / BackroomsRoomSize), 0, 3);
        long gx = chunk.Layout.Address.X * BackroomsTopology.RoomsPerChunk + x;
        long gz = chunk.Layout.Address.Z * BackroomsTopology.RoomsPerChunk + z;
        ulong variation = BackroomsTopology.Hash(worldSeed ^ keywordProfile.albumDream.signature, gx, gz, 727);
        float side = (variation & 1) == 0 ? -1f : 1f;
        float rear = (variation & 2) == 0 ? -1f : 1f;
        Vector3 center = chunk.Root.position + new Vector3((x + 0.5f) * BackroomsRoomSize, 0.68f, (z + 0.5f) * BackroomsRoomSize);
        Vector3 eye = center + new Vector3(-side * 0.22f, 0f, -rear * 0.40f);
        Vector3 target = center + new Vector3(side * 0.48f, 0.10f, rear * 0.92f);
        playerCamera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
        UpdateBackroomsAtmosphere();
    }

    public void ValidateAlbumDreamCleanup()
    {
        RequireGeneration(!string.IsNullOrEmpty(albumValidationDirectory) && savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal), "cleanup may only use isolated synthetic save directory");
        PersistStateIfNeeded(true);
        string dreamJson = File.ReadAllText(savePath);
        File.WriteAllText(savePath + ".bak", dreamJson);
        File.WriteAllText(savePath + ".tmp", dreamJson);
        string sibling = Path.Combine(albumValidationDirectory, "unrelated.json");
        File.WriteAllText(sibling, "unrelated world sentinel");
        ForgetAlbumDreamData();
        RequireGeneration(!File.Exists(savePath) && !File.Exists(savePath + ".bak") && !File.Exists(savePath + ".tmp"), "forget dream did not delete dream save copies");
        RequireGeneration(!IsAlbumDreamWorld && !hasLoadedWorld && pendingAlbumDream == null && albumPhotoSamples.Count == 0, "forget dream retained live recipe or may autosave it again");
        RequireGeneration(File.ReadAllText(sibling) == "unrelated world sentinel", "forget dream removed an unrelated file");
        PersistentWorldData outdoor = JsonUtility.FromJson<PersistentWorldData>(dreamJson);
        outdoor.keywordProfile = CreateDefaultKeywordProfile("森林山谷");
        outdoor.backrooms = null;
        outdoor.blocks.Add(new PersistentBlockData { x = 0, y = 0, z = 0, type = 0 });
        string outdoorJson = JsonUtility.ToJson(outdoor);
        File.WriteAllText(savePath, dreamJson);
        File.WriteAllText(savePath + ".bak", outdoorJson);
        ForgetAlbumDreamData();
        RequireGeneration(!File.Exists(savePath) && File.ReadAllText(savePath + ".bak") == outdoorJson, "forget dream removed unrelated outdoor backup");
        RequireGeneration(File.ReadAllText(sibling) == "unrelated world sentinel", "second cleanup removed unrelated file");
        File.WriteAllText(savePath, outdoorJson);
        File.WriteAllText(savePath + ".bak", dreamJson);
        KeywordWorldProfileData normalProfile = CreateDefaultKeywordProfile("森林山谷");
        keywordProfile = normalProfile;
        ForgetAlbumDreamData();
        RequireGeneration(File.ReadAllText(savePath) == outdoorJson && !File.Exists(savePath + ".bak") &&
            ReferenceEquals(keywordProfile, normalProfile) && !IsAlbumDreamWorld && hasSavedWorldSnapshot && !savedWorldIsAlbumDream,
            "forget backup-only dream removed or reclassified normal primary world");
        savePath = albumValidationOriginalSavePath;
        Debug.Log("ALBUM_CHECK: forget removes dream primary/backup/temp and live recipe, preserves unrelated outdoor backup/files and normal primary with dream-only backup, prevents autosave recreation.");
    }
}
#endif
