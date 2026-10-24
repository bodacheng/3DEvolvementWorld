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
        for (int i = 0; i < dreamCreatures.Count; i++)
        {
            DreamMonsterAgent agent = dreamCreatures[i].Agent;
            surfaceHashes[i] = agent.SurfaceSignature;
            bodyHashes[i] = agent.BodyPlanSignature;
            RequireGeneration(surfaceHashes[i] != 0 && bodyHashes[i] != 0 && agent.SurfaceTexture != null &&
                agent.GeneratedDetailCount > 0 && agent.GeneratedDetailCount <= 24, "created skin/body is absent from a live actor");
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
            RequireGeneration(surfaceHashes[i] == agent.SurfaceSignature && bodyHashes[i] == agent.BodyPlanSignature,
                "saved skin or body program changed on reload");
            RequireGeneration(pixelHashes[i] == ReadDreamCreationTextureHash(agent.SurfaceTexture),
                "actual GPU skin pixels changed on reload");
        }

        // Version 13 worlds contain neither material programs nor structural programs.
        PersistentWorldData legacy = JsonUtility.FromJson<PersistentWorldData>(evolvedJson);
        legacy.version = 13;
        legacy.dreamSceneCreation = null;
        foreach (DreamCreatureLineage lineage in legacy.dreamCreatures.lineages)
        {
            lineage.morphology.surface = null; lineage.morphology.bodyPlan = null;
            lineage.hasPrevious = false; lineage.previousMorphology = null; lineage.previousMotions = null;
        }
        File.WriteAllText(savePath, JsonUtility.ToJson(legacy));
        RequireGeneration(TryLoadPersistentWorld(), "version 13 world migration failed");
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            DreamCreatureMorphology morphology = runtime.Agent.CaptureMorphology();
            RequireGeneration(DreamSurfaceEvolution.IsValid(morphology.surface) && DreamBodyPlanEvolution.IsValid(morphology.bodyPlan),
                "legacy world did not receive actual creation programs");
            RequireGeneration(morphology.surface.sourceSignature == keywordProfile.albumDream.signature,
                "legacy world skin was rebuilt without its saved album recipe");
        }
        File.WriteAllText(savePath, evolvedJson);
        RequireGeneration(TryLoadPersistentWorld(), "could not restore the evolved synthetic world after migration test");
        playerMover.SetInputEnabled(false);
        Debug.Log("DREAM_CREATION_INTEGRATION_PASS: six actual textured/structured rigs; content survives world reload; version 13 migration retains album inspiration; no source photos accessed; " +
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
