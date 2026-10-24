#if UNITY_EDITOR
using System;
using UnityEngine;

public partial class EvolvingVoxelGame
{
    public static void ValidateAlbumSubjectAlgorithms()
    {
        var pixels = new Color32[64];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(217, 47, 100, 255);
        var human = new AlbumDreamPhotoPixels(pixels, 8, 8) { subjects = new[] {
            new AlbumDreamSubject { kind = "human", confidence = 0.92f, bodyAspect = 0.6f, limbRatio = 0.95f, proportionsMeasured = true }
        }};
        var animal = new AlbumDreamPhotoPixels(pixels, 8, 8) { subjects = new[] {
            new AlbumDreamSubject { kind = "quadruped", confidence = 0.88f, bodyAspect = 2.1f, limbRatio = 0.6f, proportionsMeasured = true }
        }};
        var a = AlbumDreamAnalysis.Analyze(new[] { human });
        var b = AlbumDreamAnalysis.Analyze(new[] { animal });
        RequireGeneration(a.creatureSeeds.Length == 1 && a.creatureSeeds[0].kind == "human", "Confirmed human detector result must produce a human seed.");
        RequireGeneration(b.creatureSeeds.Length == 1 && b.creatureSeeds[0].kind == "quadruped", "Confirmed animal detector result must produce a quadruped seed.");
        RequireGeneration(a.signature != b.signature && a.creatureSeeds[0].signature != b.creatureSeeds[0].signature, "Changing native subject class must affect both creature and world seed.");
        RequireGeneration(a.creatureSeeds[0].colorR > a.creatureSeeds[0].colorG, "Creature colour must derive from its selected photograph.");
        var forward = AlbumDreamAnalysis.Analyze(new[] { human, animal });
        var reverse = AlbumDreamAnalysis.Analyze(new[] { animal, human });
        RequireGeneration(JsonUtility.ToJson(forward) == JsonUtility.ToJson(reverse), "Subject seeds must be independent of picker ordering.");
        RequireGeneration(JsonUtility.ToJson(forward) == JsonUtility.ToJson(AlbumDreamAnalysis.Sanitize(forward)), "Subject-bearing profile must survive sanitize roundtrip exactly.");

        var album = new AlbumDreamPhotoPixels[AlbumDreamAnalysis.MaximumPhotos];
        var crowded = new AlbumDreamPhotoPixels(pixels, 8, 8) { subjects = new[] {
            human.subjects[0], human.subjects[0], human.subjects[0], human.subjects[0]
        }};
        for (int i = 0; i < album.Length - 1; i++) album[i] = crowded;
        album[album.Length - 1] = animal;
        var combined = AlbumDreamAnalysis.Analyze(album);
        RequireGeneration(combined.creatureSeeds.Length == 2, "Subjects in the last album photograph were lost to the old 48-observation limit.");
        Array.Reverse(album);
        RequireGeneration(JsonUtility.ToJson(combined) == JsonUtility.ToJson(AlbumDreamAnalysis.Analyze(album)),
            "Large album subject aggregation depends on photo order.");

        var unknown = new AlbumDreamPhotoPixels(pixels, 8, 8) { subjects = new[] {
            new AlbumDreamSubject { kind = "human", confidence = 0.2f },
            new AlbumDreamSubject { kind = "identity", confidence = 1f },
            new AlbumDreamSubject { kind = "quadruped", confidence = float.NaN }
        }};
        var empty = AlbumDreamAnalysis.Analyze(new[] { new AlbumDreamPhotoPixels(pixels, 8, 8) });
        var rejected = AlbumDreamAnalysis.Analyze(new[] { unknown });
        RequireGeneration(rejected.creatureSeeds.Length == 0 && rejected.signature == empty.signature, "Unknown/low confidence results must never invent recognized people or animals.");
        empty.creatureSeeds = null; // Legacy version-1 save without the new field.
        RequireGeneration(AlbumDreamAnalysis.Sanitize(empty).signature == empty.signature && AlbumDreamAnalysis.Sanitize(empty).creatureSeeds.Length == 0, "Legacy colour-only profiles must retain their deterministic seed.");

        var seeds = new AlbumCreatureSeed[80];
        for (int i = 0; i < seeds.Length; i++) seeds[i] = new AlbumCreatureSeed {
            kind = i % 2 == 0 ? "human" : "bird", confidence = 9f, bodyAspect = i * 0.12f,
            limbRatio = float.PositiveInfinity, proportionsMeasured = true,
            colorR = i / 80f, colorG = float.NaN, colorB = -5f, pattern = i
        };
        var bounded = AlbumDreamAnalysis.SanitizeCreatureSeeds(seeds);
        RequireGeneration(bounded.Length <= 12 && bounded.Length > 0, "At most 12 lossy creature seeds may persist.");
        foreach (var seed in bounded) RequireGeneration(seed.bodyAspect >= 0.2f && seed.bodyAspect <= 3f && seed.limbRatio >= 0.2f && seed.limbRatio <= 1.5f && seed.colorG >= 0f && seed.colorG <= 1f && seed.confidence <= 1f && seed.pattern <= 3, "Saved morphology must be finite and physically bounded.");
        var unmeasured = AlbumDreamAnalysis.SanitizeCreatureSeeds(new[] { new AlbumCreatureSeed {
            kind = "human", confidence = 0.9f, proportionsMeasured = false, bodyAspect = 3f, limbRatio = 0.2f
        }});
        RequireGeneration(unmeasured[0].bodyAspect == 0.5f && unmeasured[0].limbRatio == 0.75f && !unmeasured[0].proportionsMeasured, "Image classification must use explicit default anatomy, not claim measured proportions.");
        bounded[0].kind = "changed";
        RequireGeneration(seeds[0].kind == "human", "Sanitization must deep-copy morphology, never mutate imported descriptors.");
        Debug.Log("ALBUM_SUBJECT_ALGORITHMS_PASS: native observation mapping, confidence/unknown filter, photo colours, deterministic signatures, old-save compatibility, bounded morphology.");
    }
}
#endif
