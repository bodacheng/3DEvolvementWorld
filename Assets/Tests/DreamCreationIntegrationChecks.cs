#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class EvolvingVoxelGame
{
    // Uses the synthetic album world's temporary save installed by AlbumDreamChecks.
    public void ValidateDreamCreationIntegration()
    {
        RequireGeneration(IsAlbumDreamWorld && savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal),
            "creation checks require the isolated synthetic album save");
        RequireGeneration(dreamCreatures.Count == 6, "no live creatures for content persistence checks");
        int[] surfaceHashes = new int[6], bodyHashes = new int[6], pixelHashes = new int[6];
        string[] cellularArchives = new string[6];
        for (int i = 0; i < dreamCreatures.Count; i++)
        {
            DreamMonsterAgent agent = dreamCreatures[i].Agent;
            surfaceHashes[i] = agent.SurfaceSignature;
            bodyHashes[i] = agent.CellBodySignature;
            cellularArchives[i] = JsonUtility.ToJson(agent.CaptureMorphology().cellBody);
            RequireGeneration(surfaceHashes[i] != 0 && bodyHashes[i] != 0 && agent.SurfaceTexture != null &&
                agent.CellCount >= 128 && agent.CellCount <= DreamCellBodyEvolution.MaximumCells && agent.CellLinkCount > 0,
                "actual connected cellular body is absent from a live actor");
            RequireGeneration(agent.GetComponentsInChildren<MeshRenderer>(true).Length == 1 &&
                agent.GetComponentsInChildren<Transform>(true).Length < 64,
                "cellular body still renders legacy parts or creates one GameObject per sphere");
            RequireGeneration(agent.CaptureMorphology().surface.sourceSignature == keywordProfile.albumDream.signature,
                "live skin lost its album inspiration");
            pixelHashes[i] = ReadDreamCreationTextureHash(agent.SurfaceTexture);
        }
        PersistStateIfNeeded(true);
        string evolvedJson = File.ReadAllText(savePath);
        RequireGeneration(TryLoadPersistentWorld(), "created content save did not reload");
        for (int i = 0; i < dreamCreatures.Count; i++)
        {
            DreamMonsterAgent agent = dreamCreatures[i].Agent;
            RequireGeneration(surfaceHashes[i] == agent.SurfaceSignature && bodyHashes[i] == agent.CellBodySignature,
                "saved skin or cellular body program changed on reload");
            RequireGeneration(cellularArchives[i] == JsonUtility.ToJson(agent.CaptureMorphology().cellBody),
                "cell connections, learned weights or recurrent state changed on world save/reload");
            RequireGeneration(pixelHashes[i] == ReadDreamCreationTextureHash(agent.SurfaceTexture),
                "actual GPU skin pixels changed on reload");
        }

        // Use genuine v1/v2 records captured before the respective schema changes.
        // Relabeling a newly generated body would hide migration regressions.
        foreach (string legacyFixture in new[] { "LegacyCellBodyV1", "LegacyCellBodyV2" }) {
            var oldCellAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Tests/Fixtures/" + legacyFixture + ".json");
            RequireGeneration(oldCellAsset != null, "missing legacy cell archive fixture");
            DreamCellBodyGenome oldCellBody = JsonUtility.FromJson<DreamCellBodyGenome>(oldCellAsset.text);
            PersistentWorldData beforeAnatomy = JsonUtility.FromJson<PersistentWorldData>(evolvedJson);
            beforeAnatomy.version = oldCellBody.version == 1 ? 17 : 18;
            foreach (DreamCreatureLineage lineage in beforeAnatomy.dreamCreatures.lineages) {
                lineage.morphology.cellBody = JsonUtility.FromJson<DreamCellBodyGenome>(oldCellAsset.text);
                if (lineage.previousMorphology != null)
                    lineage.previousMorphology.cellBody = JsonUtility.FromJson<DreamCellBodyGenome>(oldCellAsset.text);
            }
            File.WriteAllText(savePath, JsonUtility.ToJson(beforeAnatomy));
            RequireGeneration(TryLoadPersistentWorld(), "legacy anatomical development migration failed");
            foreach (DreamCreatureRuntime runtime in dreamCreatures) {
                DreamCellBodyGenome migrated = runtime.Agent.CaptureMorphology().cellBody;
                RequireGeneration(migrated.version == 3 && migrated.anatomy ==
                    (oldCellBody.version == 1 ? runtime.Lineage.morphology.kind : oldCellBody.anatomy) &&
                    DreamCellBodyEvolution.IsValid(migrated), "legacy cells did not adopt the lineage's biological form");
                RequireGeneration(migrated.learningUpdates == oldCellBody.learningUpdates && migrated.signalSteps == oldCellBody.signalSteps &&
                    migrated.elapsedSignalTime == oldCellBody.elapsedSignalTime, "anatomical migration reset cellular experience or recurrent time");
                foreach (DreamCell prior in oldCellBody.cells) {
                    DreamCell current = migrated.cells.Find(cell => cell.id == prior.id);
                    RequireGeneration(current != null && current.bias == prior.bias && current.activity == prior.activity &&
                        current.motorChannel == prior.motorChannel && current.sensoryChannel == prior.sensoryChannel,
                        "anatomical migration discarded an existing neuron's acquired state or input/output role");
                    if (oldCellBody.version == 2) RequireGeneration(current.position == prior.position && current.role == prior.role,
                        "open-ended evolution migration changed an existing anatomical body before any experience");
                }
                foreach (DreamCellLink prior in oldCellBody.links) {
                    DreamCellLink current = migrated.links.Find(edge =>
                        (edge.from == prior.from && edge.to == prior.to) || (edge.from == prior.to && edge.to == prior.from));
                    RequireGeneration(current != null && current.weight == prior.weight && current.eligibility == prior.eligibility,
                        "anatomical migration discarded a learned connection or its credit trace");
                }
                DreamCreatureLineage expected = beforeAnatomy.dreamCreatures.lineages[runtime.Lineage.id];
                RequireGeneration(JsonUtility.ToJson(expected.motions.learning) == JsonUtility.ToJson(runtime.Agent.CaptureMotionLibrary().learning),
                    "anatomical migration discarded learned behavioral policy");
            }

        }

        // A v16 world already learned policies but has no cell-based body. Adding
        // cellular anatomy must preserve its successful policy/experience history.
        PersistentWorldData beforeCells = JsonUtility.FromJson<PersistentWorldData>(evolvedJson);
        beforeCells.version = 16;
        string[] previousLearning = new string[6];
        foreach (DreamCreatureLineage lineage in beforeCells.dreamCreatures.lineages) {
            previousLearning[lineage.id] = JsonUtility.ToJson(lineage.motions.learning);
            lineage.morphology.cellBody = null;
            if (lineage.previousMorphology != null) lineage.previousMorphology.cellBody = null;
        }
        File.WriteAllText(savePath, JsonUtility.ToJson(beforeCells));
        RequireGeneration(TryLoadPersistentWorld(), "version 16 cellular-body migration failed");
        foreach (DreamCreatureRuntime runtime in dreamCreatures) {
            RequireGeneration(DreamCellBodyEvolution.IsValid(runtime.Agent.CaptureMorphology().cellBody),
                "pre-cell world did not create a valid cellular body");
            RequireGeneration(previousLearning[runtime.Lineage.id] == JsonUtility.ToJson(runtime.Agent.CaptureMotionLibrary().learning),
                "cellular migration discarded previously learned behavior");
        }

        // Version 13 worlds contain neither material programs nor structural programs.
        PersistentWorldData legacy = JsonUtility.FromJson<PersistentWorldData>(evolvedJson);
        legacy.version = 13;
        legacy.dreamSceneCreation = null;
        foreach (DreamCreatureLineage lineage in legacy.dreamCreatures.lineages)
        {
            lineage.morphology.surface = null; lineage.morphology.bodyPlan = null; lineage.morphology.cellBody = null;
            lineage.hasPrevious = false; lineage.previousMorphology = null; lineage.previousMotions = null;
        }
        File.WriteAllText(savePath, JsonUtility.ToJson(legacy));
        RequireGeneration(TryLoadPersistentWorld(), "version 13 world migration failed");
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            DreamCreatureMorphology morphology = runtime.Agent.CaptureMorphology();
            RequireGeneration(DreamSurfaceEvolution.IsValid(morphology.surface) && DreamCellBodyEvolution.IsValid(morphology.cellBody),
                "legacy world did not receive actual creation programs");
            RequireGeneration(morphology.surface.sourceSignature == keywordProfile.albumDream.signature,
                "legacy world skin was rebuilt without its saved album recipe");
        }
        File.WriteAllText(savePath, evolvedJson);
        RequireGeneration(TryLoadPersistentWorld(), "could not restore the evolved synthetic world after migration test");
        playerMover.SetInputEnabled(false);
        Debug.Log("DREAM_CREATION_INTEGRATION_PASS: six single-renderer sphere organisms; cellular anatomy/learning survive world reload; real version 17/18 cell archives migrate without forgetting neural state; version 16 migration preserves learned policies; version 13 retains album inspiration; no source photos accessed; " +
            (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ? "GPU readback skipped (no graphics device)." : "actual GPU texture replay verified."));
    }

    private static int ReadDreamCreationTextureHash(Texture2D source)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return source.width * source.height;
        RenderTexture target = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        Texture2D readback = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            readback.Apply();
            int hash = 17;
            unchecked
            {
                foreach (Color32 pixel in readback.GetPixels32())
                    hash = ((hash * 31 + pixel.r) * 31 + pixel.g) * 31 + pixel.b;
            }
            return hash;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Destroy(readback);
        }
    }
}
#endif
