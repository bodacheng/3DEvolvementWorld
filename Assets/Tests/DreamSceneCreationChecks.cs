#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public static void ValidateDreamSceneCreationAlgorithms()
    {
        AlbumDreamPhotoPixels vertical = AlbumCheckSolid(29, 57, 103);
        AlbumDreamPhotoPixels horizontal = AlbumCheckSolid(29, 57, 103);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            if (x < 32) vertical.pixels[y * 64 + x] = new Color32(213, 164, 67, 255);
            if (y < 32) horizontal.pixels[y * 64 + x] = new Color32(213, 164, 67, 255);
        }
        AlbumDreamProfile a = AlbumDreamAnalysis.Analyze(new[] { vertical });
        AlbumDreamProfile b = AlbumDreamAnalysis.Analyze(new[] { horizontal });
        for (int i = 0; i < 3; i++) RequireGeneration(a.paletteR[i] == b.paletteR[i] && a.paletteG[i] == b.paletteG[i] &&
            a.paletteB[i] == b.paletteB[i], "scene composition comparison must use the same palette");
        int compositionChanges = 0;
        DreamSceneGenome parent = null;
        for (int seed = 1; seed <= 24; seed++)
        {
            DreamSceneGenome first = DreamSceneProgram.Create(a, seed);
            DreamSceneGenome second = DreamSceneProgram.Create(b, seed);
            if (!DreamSceneProgram.TryCompile(first, a, out DreamSceneCompilation ac) ||
                !DreamSceneProgram.TryCompile(second, b, out DreamSceneCompilation bc)) continue;
            if (ac.geometrySignature != bc.geometrySignature && ac.textureSignature != bc.textureSignature) compositionChanges++;
            parent = first;
            DreamSceneGenome roundtrip = JsonUtility.FromJson<DreamSceneGenome>(JsonUtility.ToJson(first));
            RequireGeneration(DreamSceneProgram.TryCompile(roundtrip, a, out DreamSceneCompilation repeated) &&
                repeated.geometrySignature == ac.geometrySignature && repeated.textureSignature == ac.textureSignature,
                "scene program changes generated vertices/pixels after JSON roundtrip");
        }
        RequireGeneration(compositionChanges >= 8 && parent != null, "same-colour, different-composition albums do not influence scene geometry and texture");
        var shapes = new HashSet<int>();
        var textures = new HashSet<int>();
        int valid = 0;
        for (int i = 1; i <= 160; i++)
        {
            DreamSceneGenome candidate = DreamSceneProgram.Mutate(parent, a, i * 613, i + 1, i);
            if (!DreamSceneProgram.TryCompile(candidate, a, out DreamSceneCompilation compiled)) continue;
            valid++;
            shapes.Add(compiled.geometrySignature);
            textures.Add(compiled.textureSignature);
            RequireGeneration(compiled.parts <= DreamSceneProgram.MaximumParts && compiled.vertices.Count <= DreamSceneProgram.MaximumVertices &&
                compiled.pixels.Length == 4096 && compiled.bounds.min.y >= -.001f && compiled.bounds.max.y <= DreamSceneProgram.HeightLimit,
                "scene compiler admitted an out-of-budget or unsupported construction");
            parent = candidate;
        }
        RequireGeneration(valid > 80 && shapes.Count > 60 && textures.Count > 60, "scene language did not create substantial geometry/pixel diversity");
        DreamSceneGenome malformed = DreamSceneProgram.Clone(parent);
        malformed.instructions[0].radius = float.NaN;
        RequireGeneration(!DreamSceneProgram.TryCompile(malformed, a, out _), "non-finite scene instruction accepted");
        malformed = DreamSceneProgram.Clone(parent);
        malformed.instructions = new DreamSceneInstruction[11];
        RequireGeneration(!DreamSceneProgram.TryCompile(malformed, a, out _), "unbounded scene instruction list accepted");
        RequireGeneration(!DreamSceneProgram.TryCompile(null, a, out _), "null scene genome accepted");
        Debug.Log($"DREAM_SCENE_CHECK: same-palette composition, {shapes.Count} generated meshes/{textures.Count} synthesized textures, compiler budgets, JSON replay and invalid programs passed.");
    }

    public void ValidateDreamSceneCreationRuntime()
    {
        RequireGeneration(IsAlbumDreamWorld && backroomsInitialized, "scene checks require the synthetic album world");
        DreamCreaturePersistentData creaturesBefore = CaptureDreamCreatureState();
        InitializeDreamSceneCreation();
        RequireGeneration(dreamSceneCreation != null && dreamSceneCreation.archive.Count == 4 && dreamSceneInstances.Count == backroomsChunks.Count,
            "live room structures were not compiled and presented");
        DreamSceneCreationData initial = JsonUtility.FromJson<DreamSceneCreationData>(JsonUtility.ToJson(CaptureDreamSceneCreation()));
        RestoreDreamSceneCreation(initial);
        RequireGeneration(!RollbackDreamSceneCreation(), "JSON created an empty scene rollback checkpoint");
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
        {
            RequireGeneration(instance.root.GetComponentsInChildren<Collider>().Length == 0 && instance.root.GetComponent<MeshRenderer>() != null &&
                instance.mesh.vertexCount > 24 && instance.material.GetTexture("_BaseMap") == instance.texture,
                "generated scene was invisible or introduced a navigation collider");
            Vector3 local = instance.root.localPosition;
            float centerX = (Mathf.FloorToInt(local.x / BackroomsRoomSize) + .5f) * BackroomsRoomSize;
            float centerZ = (Mathf.FloorToInt(local.z / BackroomsRoomSize) + .5f) * BackroomsRoomSize;
            RequireGeneration(Mathf.Abs(local.x - centerX) - DreamSceneProgram.RadiusLimit > BackroomsDoorWidth * .5f + .20f &&
                Mathf.Abs(local.z - centerZ) - DreamSceneProgram.RadiusLimit > BackroomsDoorWidth * .5f + .20f,
                "new construction entered the safe door-to-door cross");
        }
        int firstAccepted = dreamSceneCreation.accepted;
        for (int i = 0; i < 40; i++) TryCreateDreamSceneContent();
        int generations = dreamSceneCreation.accepted - firstAccepted;
        RequireGeneration(generations > 15 && dreamSceneCreation.archive.Count <= DreamSceneArchiveLimit && dreamSceneInstances.Count <= DreamSceneInstanceLimit,
            "live scene creation did not promote new programs or obey resource budgets");
        bool visibleGenerated = false;
        int generatedRooms = 0;
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
            if (instance.program.generation > 0 && instance.mesh != null && instance.texture != null && instance.root.gameObject.activeInHierarchy)
            { visibleGenerated = true; generatedRooms++; }
        RequireGeneration(visibleGenerated && generatedRooms >= 2, "accepted scene programs were not presented across multiple loaded rooms");
        DreamSceneCreationPaused = true;
        int pausedTrials = dreamSceneCreation.trials;
        for (int i = 0; i < 100; i++) TickDreamSceneCreation(.25f);
        RequireGeneration(dreamSceneCreation.trials == pausedTrials, "paused scene creation continued");
        DreamSceneCreationPaused = false;
        DreamSceneCreationData evolved = CaptureDreamSceneCreation();
        string before = JsonUtility.ToJson(evolved);
        var fingerprints = new Dictionary<BackroomsTopology.Key, Vector2Int>();
        foreach (var pair in dreamSceneInstances) fingerprints[pair.Key] = new Vector2Int(pair.Value.geometrySignature, pair.Value.textureSignature);
        RestoreDreamSceneCreation(JsonUtility.FromJson<DreamSceneCreationData>(before));
        PersistStateIfNeeded(true);
        RequireGeneration(TryLoadPersistentWorld(), "created scene world failed its actual save/load path");
        RequireGeneration(JsonUtility.ToJson(CaptureDreamSceneCreation()) == before, "scene snapshot did not replay exactly");
        foreach (var pair in dreamSceneInstances)
            RequireGeneration(fingerprints[pair.Key] == new Vector2Int(pair.Value.geometrySignature, pair.Value.textureSignature),
                "scene reload produced different visible geometry or pixels");
        int previousGeneration = dreamSceneCreation.previousGeneration;
        RequireGeneration(RollbackDreamSceneCreation() && DreamSceneCreationPaused && dreamSceneCreation.generation == previousGeneration,
            "scene rollback did not restore the previous program archive and pause");
        RequireGeneration(!RollbackDreamSceneCreation(), "scene rollback checkpoint was reused");
        RestoreDreamSceneCreation(evolved);
        BackroomsPersistentData location = CaptureBackroomsState();
        for (int i = 0; i < 8; i++)
        {
            MoveBackroomsPlayer(new Vector3(BackroomsChunkExtent * (i + 2) + 1.2f, .04f, 1.2f), 0f);
            RebaseBackroomsOriginIfNeeded();
            ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
            ReconcileDreamSceneInstances();
            RequireGeneration(dreamSceneInstances.Count == backroomsChunks.Count && dreamSceneInstances.Count <= DreamSceneInstanceLimit,
                "streaming leaked created scene meshes/materials/textures");
            foreach (var pair in dreamSceneInstances)
                RequireGeneration(pair.Value.root.parent == backroomsChunks[pair.Key].Root, "scene construction lost its floating-origin chunk parent");
        }
        RestoreBackroomsState(location);
        RestoreDreamCreatureState(creaturesBefore);
        RestoreDreamSceneCreation(evolved);
        Physics.SyncTransforms();
        Debug.Log($"DREAM_SCENE_RUNTIME_CHECK: {generations} new programs actually rendered, corner clearance/no new colliders, budgets, pause/rollback, exact visible JSON replay, streaming/rebase and resource ownership passed.");
    }

    public void PrepareDreamSceneCreationValidationView()
    {
        RequireGeneration(dreamSceneInstances.Count > 0, "no created structures for validation view");
        DreamSceneRuntime selected = null;
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
            if (selected == null || (instance.program.generation > 0 && selected.program.generation == 0) ||
                ((instance.program.generation > 0) == (selected.program.generation > 0) && instance.mesh.vertexCount > selected.mesh.vertexCount)) selected = instance;
        Vector3 point = selected.root.position;
        Vector3 relative = selected.root.localPosition;
        Vector3 center = selected.root.parent.position + new Vector3((Mathf.FloorToInt(relative.x / BackroomsRoomSize) + .5f) * BackroomsRoomSize,
            .02f, (Mathf.FloorToInt(relative.z / BackroomsRoomSize) + .5f) * BackroomsRoomSize);
        MoveBackroomsPlayer(center, 0f);
        Vector3 cameraPosition = center + Vector3.up * .66f;
        playerCamera.transform.SetPositionAndRotation(cameraPosition, Quaternion.LookRotation(point + Vector3.up * .54f - cameraPosition));
        playerCamera.fieldOfView = 64f;
        UpdateBackroomsAtmosphere();
        UpdateBackroomsLocalLights();
        Physics.SyncTransforms();
    }
}
#endif
