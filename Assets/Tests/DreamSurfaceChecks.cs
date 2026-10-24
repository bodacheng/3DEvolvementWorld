#if UNITY_EDITOR
using System;
using UnityEngine;

public static class DreamSurfaceChecks
{
    public static void ValidateAlgorithms()
    {
        var profile = Profile(false);
        Color body = new Color(0.41f, 0.29f, 0.18f), accent = new Color(0.82f, 0.23f, 0.12f);
        var first = DreamSurfaceEvolution.Create(profile, 9137, body, accent);
        var second = DreamSurfaceEvolution.Create(profile, 9137, body, accent);
        Require(DreamSurfaceEvolution.IsValid(first), "New surface program must satisfy finite bounds.");
        Require(JsonUtility.ToJson(first) == JsonUtility.ToJson(second), "The same album and seed must create the same drawing program.");
        var originalPixels = DreamSurfaceEvolution.GeneratePixels(first, 64);
        Require(SamePixels(originalPixels, DreamSurfaceEvolution.GeneratePixels(second, 64)), "Rendering must be deterministic, independent of Unity random state.");
        var alternativeLayout = DreamSurfaceEvolution.Create(Profile(true), 9137, body, accent);
        Require(DreamSurfaceEvolution.Signature(first) != DreamSurfaceEvolution.Signature(alternativeLayout), "Album composition must affect the saved drawing program.");
        Require(Difference(originalPixels, DreamSurfaceEvolution.GeneratePixels(alternativeLayout, 64)) > 0.025f,
            "Same-colour photos with different composition must visibly change skin pixels.");

        var saved = JsonUtility.ToJson(first);
        var restored = JsonUtility.FromJson<DreamSurfaceGenome>(saved);
        Require(DreamSurfaceEvolution.IsValid(restored) && SamePixels(originalPixels, DreamSurfaceEvolution.GeneratePixels(restored, 64)),
            "A saved recipe must reproduce the actual skin exactly after a JSON round trip.");
        var clone = DreamSurfaceEvolution.Clone(first);
        int initialSignature = DreamSurfaceEvolution.Signature(first);
        int initialCount = clone.instructions.Count;
        bool structuralChange = false, appliedPixelsChanged = false;
        int successes = 0, previousLayers = clone.instructions.Count;
        for (int i = 0; i < 100; i++)
        {
            int previousSignature = DreamSurfaceEvolution.Signature(clone);
            var previous = DreamSurfaceEvolution.GeneratePixels(clone, 32);
            if (DreamSurfaceEvolution.TryEvolve(clone, 1729 + i * 31))
            {
                successes++;
                Require(previousSignature != DreamSurfaceEvolution.Signature(clone), "An accepted surface cannot merely increment a generation number.");
                Require(clone.recentSignatures[clone.recentSignatures.Length - 1] == DreamSurfaceEvolution.Signature(clone),
                    "skin refinement recorded an obsolete resolution tier in its accepted history");
                Require(Difference(previous, DreamSurfaceEvolution.GeneratePixels(clone, 32)) >= 0.035f, "Every accepted skin must produce the stronger visible pixel change.");
                if (clone.generation >= 4) Require(DreamSurfaceEvolution.TextureSize(clone) == 256, "fine skin still waits longer than four accepted generations");
                appliedPixelsChanged = true;
            }
            Require(clone.instructions.Count >= previousLayers, "skin detail layers regressed");
            previousLayers = clone.instructions.Count;
            structuralChange |= clone.instructions.Count != initialCount;
            Require(DreamSurfaceEvolution.IsValid(clone) && clone.instructions.Count >= 2 && clone.instructions.Count <= 8 && clone.recentSignatures.Length <= 24,
                "Repeated creation must remain inside the instruction/history budget.");
            Require(clone.trials == clone.accepted + clone.rejected && clone.generation == clone.accepted,
                "Content statistics must describe evaluated candidates and actually accepted skins.");
        }
        Require(clone.instructions.Count == DreamSurfaceEvolution.MaximumInstructions && DreamSurfaceEvolution.TextureSize(clone) == 256,
            "skin did not grow to its finer layered texture tier");
        Require(successes >= 20 && structuralChange && appliedPixelsChanged, "Evolution must create new visible compositions, including growing and recomposing drawing layers.");
        Require(DreamSurfaceEvolution.Signature(first) == initialSignature && saved == JsonUtility.ToJson(first), "Mutation and cloning must not modify the source program.");
        var replay = JsonUtility.FromJson<DreamSurfaceGenome>(JsonUtility.ToJson(clone));
        Require(SamePixels(DreamSurfaceEvolution.GeneratePixels(clone, 64), DreamSurfaceEvolution.GeneratePixels(replay, 64)), "Multi-generation recipes must reproduce their final image after reload.");

        Require(DreamSurfaceEvolution.Clone(null) == null && !DreamSurfaceEvolution.TryEvolve(null, 1), "A missing old-save field must be harmless.");
        var legacy = JsonUtility.FromJson<DreamSurfaceGenome>("{}");
        Require(!DreamSurfaceEvolution.IsValid(legacy) && DreamSurfaceEvolution.Clone(legacy) == null, "Empty old records must request lineage regeneration instead of being accepted as completed skins.");
        var corrupted = DreamSurfaceEvolution.Clone(first);
        corrupted.instructions[0].frequency = float.NaN;
        Require(!DreamSurfaceEvolution.IsValid(corrupted) && !DreamSurfaceEvolution.TryEvolve(corrupted, 3), "Invalid numbers must never enter a drawing loop.");
        corrupted = DreamSurfaceEvolution.Clone(first); corrupted.spatialLuma = new int[4096];
        Require(!DreamSurfaceEvolution.IsValid(corrupted), "Unbounded saved grids must be rejected.");
        corrupted = DreamSurfaceEvolution.Clone(first); corrupted.instructions[1].motif = (DreamSurfaceMotif)99;
        Require(!DreamSurfaceEvolution.IsValid(corrupted), "Unknown saved operations must be rejected.");
        Require(DreamSurfaceEvolution.GeneratePixels(corrupted, -100).Length == 16 * 16 && DreamSurfaceEvolution.GeneratePixels(null, int.MaxValue).Length == 256 * 256,
            "Malformed records and requested sizes must retain bounded texture allocations.");

        var texture = DreamSurfaceEvolution.CreateTexture(first, 32);
        try
        {
            Require(texture.width == 32 && texture.height == 32 && texture.mipmapCount > 1 && texture.wrapMode == TextureWrapMode.Repeat && !texture.isReadable,
                "The actual runtime texture must be mipmapped, repeatable and release its CPU pixel copy.");
        }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
        Debug.Log("DREAM_SURFACE_ALGORITHMS_PASS: deterministic photo layout, executable motif growth/recomposition, visible novel pixels, bounded evolution, save replay, malformed/legacy records, runtime texture creation.");
    }

    private static AlbumDreamProfile Profile(bool alternateLayout)
    {
        var profile = new AlbumDreamProfile { sourcePhotoCount = 1, contrast = 0.6f, edgeComplexity = 0.5f, symmetry = 0.4f,
            paletteR = new[] { 0.12f, 0.81f, 0.35f }, paletteG = new[] { 0.08f, 0.54f, 0.55f }, paletteB = new[] { 0.05f, 0.2f, 0.64f } };
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            int coordinate = alternateLayout ? y : x;
            profile.spatialLuma[y * 8 + x] = coordinate / 2;
            profile.spatialPalette[y * 8 + x] = coordinate % 3;
        }
        return profile;
    }

    private static bool SamePixels(Color32[] a, Color32[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return false;
        return true;
    }

    private static float Difference(Color32[] a, Color32[] b)
    {
        long total = 0;
        for (int i = 0; i < a.Length; i++) total += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
        return total / (a.Length * 765f);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Dream surface: " + message);
    }
}
#endif
