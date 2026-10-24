using System;
using System.Collections.Generic;
using UnityEngine;

// A deliberately lossy visual recipe. This contains no file paths, EXIF, source
// pixels, faces, identity, or claims about the photographer's mental state.
// Optional subject seeds contain only coarse morphology and quantized colours.
[Serializable]
public sealed class AlbumDreamProfile
{
    public int version = 1;
    public int sourcePhotoCount;
    public float distortion = 0.65f;
    public float[] paletteR = new float[3];
    public float[] paletteG = new float[3];
    public float[] paletteB = new float[3];
    public float meanLuminance;
    public float contrast;
    public float saturation;
    public float edgeComplexity;
    public float symmetry;
    // One combined 8x8 grid for the entire selection; four luminance levels and
    // three palette indices discard fine details and all original source pixels.
    public int[] spatialLuma = new int[64];
    public int[] spatialPalette = new int[64];
    public int signature;
    public AlbumCreatureSeed[] creatureSeeds = Array.Empty<AlbumCreatureSeed>();
}

// Transient native inference output. Only a coarse category and optional body
// proportions cross into managed code. No facial landmarks or image coordinates.
[Serializable]
public sealed class AlbumDreamSubject
{
    public string kind;
    public float confidence;
    public float bodyAspect = 0.5f;
    public float limbRatio = 0.8f;
    public bool proportionsMeasured;
}

// A stylized design seed, not a reconstruction or identifier of a real person.
[Serializable]
public sealed class AlbumCreatureSeed
{
    public string kind;
    public float confidence;
    public float bodyAspect;
    public float limbRatio;
    public bool proportionsMeasured;
    public float colorR, colorG, colorB;
    public int pattern;
    public int signature;
}

// Temporary input only. Callers discard this and destroy the decoded texture
// after analysis; only AlbumDreamProfile is eligible for world persistence.
public sealed class AlbumDreamPhotoPixels
{
    public Color32[] pixels;
    public int width;
    public int height;
    public AlbumDreamSubject[] subjects;

    public AlbumDreamPhotoPixels(Color32[] pixels, int width, int height)
    {
        this.pixels = pixels;
        this.width = width;
        this.height = height;
    }
}

public static class AlbumDreamAnalysis
{
    public const int MaximumPhotos = 64;
    public const int MaximumCreatureSeeds = 12;
    public const int GridSize = 8;
    private const int SampleSize = 64;
    private const int HistogramSize = 512;

    // Integer accumulation makes the aggregate independent of picker ordering.
    // No inference model or network request is involved in these measurements.
    public static AlbumDreamProfile Analyze(IReadOnlyList<AlbumDreamPhotoPixels> images, float distortion = 0.65f)
    {
        if (images == null || images.Count < 1 || images.Count > MaximumPhotos)
            throw new ArgumentException("Choose between 1 and 64 photos.", nameof(images));

        long[] histogram = new long[HistogramSize];
        long[] red = new long[HistogramSize];
        long[] green = new long[HistogramSize];
        long[] blue = new long[HistogramSize];
        long[] gridRed = new long[64];
        long[] gridGreen = new long[64];
        long[] gridBlue = new long[64];
        long[] gridLuminance = new long[64];
        long luminanceSum = 0, luminanceSquares = 0, saturationSum = 0;
        long edgeDifference = 0, edgeCount = 0, symmetryDifference = 0;
        int[] luminances = new int[SampleSize * SampleSize];

        foreach (AlbumDreamPhotoPixels image in images)
        {
            if (image == null || image.pixels == null || image.width < 1 || image.height < 1 ||
                image.width > 4096 || image.height > 4096 ||
                (long)image.width * image.height != image.pixels.LongLength)
                throw new ArgumentException("Each photo must contain valid bounded pixel dimensions.", nameof(images));

            for (int y = 0; y < SampleSize; y++)
            for (int x = 0; x < SampleSize; x++)
            {
                int sourceX = Math.Min(image.width - 1, (2 * x + 1) * image.width / (2 * SampleSize));
                int sourceY = Math.Min(image.height - 1, (2 * y + 1) * image.height / (2 * SampleSize));
                Color32 pixel = image.pixels[sourceY * image.width + sourceX];
                // Transparent imported images composite onto neutral grey, so
                // hidden RGB data never becomes a palette or visual feature.
                int r = (pixel.r * pixel.a + 128 * (255 - pixel.a) + 127) / 255;
                int g = (pixel.g * pixel.a + 128 * (255 - pixel.a) + 127) / 255;
                int b = (pixel.b * pixel.a + 128 * (255 - pixel.a) + 127) / 255;
                int luma = (54 * r + 183 * g + 19 * b) / 256;
                int max = Math.Max(r, Math.Max(g, b));
                int min = Math.Min(r, Math.Min(g, b));
                int bin = (r >> 5) * 64 + (g >> 5) * 8 + (b >> 5);
                histogram[bin]++;
                red[bin] += r; green[bin] += g; blue[bin] += b;
                luminanceSum += luma;
                luminanceSquares += luma * luma;
                saturationSum += max == 0 ? 0 : 255 * (max - min) / max;
                int grid = y / 8 * GridSize + x / 8;
                gridRed[grid] += r; gridGreen[grid] += g; gridBlue[grid] += b;
                gridLuminance[grid] += luma;
                luminances[y * SampleSize + x] = luma;
            }

            for (int y = 0; y < SampleSize; y++)
            for (int x = 0; x < SampleSize; x++)
            {
                int luma = luminances[y * SampleSize + x];
                if (x > 0) { edgeDifference += Math.Abs(luma - luminances[y * SampleSize + x - 1]); edgeCount++; }
                if (y > 0) { edgeDifference += Math.Abs(luma - luminances[(y - 1) * SampleSize + x]); edgeCount++; }
                symmetryDifference += Math.Abs(luma - luminances[y * SampleSize + SampleSize - 1 - x]);
            }
        }

        AlbumDreamProfile profile = new AlbumDreamProfile
        {
            sourcePhotoCount = images.Count,
            distortion = Finite01(distortion, 0.65f)
        };
        long sampleCount = (long)images.Count * SampleSize * SampleSize;
        double mean = (double)luminanceSum / sampleCount;
        double variance = Math.Max(0d, (double)luminanceSquares / sampleCount - mean * mean);
        profile.meanLuminance = (float)(mean / 255d);
        profile.contrast = Mathf.Clamp01((float)(Math.Sqrt(variance) / 127.5d));
        profile.saturation = (float)((double)saturationSum / sampleCount / 255d);
        profile.edgeComplexity = Mathf.Clamp01((float)((double)edgeDifference / Math.Max(1L, edgeCount) / 127.5d));
        profile.symmetry = Mathf.Clamp01(1f - (float)((double)symmetryDifference / sampleCount / 255d));

        // Select distinct populated colour bins by coverage, with a deterministic
        // index tie break. A monochrome selection correctly has one repeated hue.
        int[] chosen = new int[3];
        for (int slot = 0; slot < 3; slot++)
        {
            int best = -1;
            long bestCount = -1;
            for (int bin = 0; bin < HistogramSize; bin++)
            {
                if (histogram[bin] == 0) continue;
                bool nearby = false;
                for (int previous = 0; previous < slot; previous++)
                {
                    int prior = chosen[previous];
                    double dr = (double)red[bin] / histogram[bin] - (double)red[prior] / histogram[prior];
                    double dg = (double)green[bin] / histogram[bin] - (double)green[prior] / histogram[prior];
                    double db = (double)blue[bin] / histogram[bin] - (double)blue[prior] / histogram[prior];
                    if (dr * dr + dg * dg + db * db < 48d * 48d) nearby = true;
                }
                if (!nearby && histogram[bin] > bestCount) { best = bin; bestCount = histogram[bin]; }
            }
            if (best < 0) best = chosen[0];
            chosen[slot] = best;
            profile.paletteR[slot] = (float)((double)red[best] / histogram[best] / 255d);
            profile.paletteG[slot] = (float)((double)green[best] / histogram[best] / 255d);
            profile.paletteB[slot] = (float)((double)blue[best] / histogram[best] / 255d);
        }

        double cellCount = images.Count * 64d;
        for (int cell = 0; cell < 64; cell++)
        {
            profile.spatialLuma[cell] = Mathf.Clamp((int)Math.Round(gridLuminance[cell] / cellCount / 85d), 0, 3);
            double r = gridRed[cell] / cellCount / 255d;
            double g = gridGreen[cell] / cellCount / 255d;
            double b = gridBlue[cell] / cellCount / 255d;
            double bestDistance = double.MaxValue;
            for (int slot = 0; slot < 3; slot++)
            {
                double dr = r - profile.paletteR[slot], dg = g - profile.paletteG[slot], db = b - profile.paletteB[slot];
                double distance = dr * dr + dg * dg + db * db;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                profile.spatialPalette[cell] = slot;
            }
        }
        profile.creatureSeeds = BuildCreatureSeeds(images);
        profile.signature = ComputeSignature(profile);
        return profile;
    }

    public static AlbumDreamProfile Sanitize(AlbumDreamProfile source)
    {
        if (source == null || source.version != 1 || source.sourcePhotoCount < 1 || source.sourcePhotoCount > MaximumPhotos ||
            source.paletteR == null || source.paletteR.Length != 3 || source.paletteG == null || source.paletteG.Length != 3 ||
            source.paletteB == null || source.paletteB.Length != 3 || source.spatialLuma == null || source.spatialLuma.Length != 64 ||
            source.spatialPalette == null || source.spatialPalette.Length != 64) return null;
        AlbumDreamProfile clean = new AlbumDreamProfile
        {
            sourcePhotoCount = source.sourcePhotoCount,
            distortion = Finite01(source.distortion, 0.65f),
            meanLuminance = Finite01(source.meanLuminance, 0.5f),
            contrast = Finite01(source.contrast, 0.25f),
            saturation = Finite01(source.saturation, 0.25f),
            edgeComplexity = Finite01(source.edgeComplexity, 0.25f),
            symmetry = Finite01(source.symmetry, 0.5f)
        };
        for (int slot = 0; slot < 3; slot++)
        {
            clean.paletteR[slot] = Finite01(source.paletteR[slot], 0.5f);
            clean.paletteG[slot] = Finite01(source.paletteG[slot], 0.5f);
            clean.paletteB[slot] = Finite01(source.paletteB[slot], 0.5f);
        }
        for (int cell = 0; cell < 64; cell++)
        {
            clean.spatialLuma[cell] = Mathf.Clamp(source.spatialLuma[cell], 0, 3);
            clean.spatialPalette[cell] = Mathf.Clamp(source.spatialPalette[cell], 0, 2);
        }
        clean.creatureSeeds = SanitizeCreatureSeeds(source.creatureSeeds);
        clean.signature = ComputeSignature(clean);
        return clean;
    }

    // Native detectors may fail or see no supported subject. An empty result is
    // intentional: callers can create an abstract creature without claiming that
    // a human or animal was recognized. Colours never infer a semantic category.
    private static AlbumCreatureSeed[] BuildCreatureSeeds(IReadOnlyList<AlbumDreamPhotoPixels> images)
    {
        var seeds = new List<AlbumCreatureSeed>();
        foreach (var image in images)
        {
            if (image.subjects == null) continue;
            long r = 0, g = 0, b = 0;
            int count = 0, transitions = 0, previous = -1;
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int sx = Math.Min(image.width - 1, (2 * x + 1) * image.width / 16);
                int sy = Math.Min(image.height - 1, (2 * y + 1) * image.height / 16);
                Color32 pixel = image.pixels[sy * image.width + sx];
                int cr = (pixel.r * pixel.a + 128 * (255 - pixel.a)) / 255;
                int cg = (pixel.g * pixel.a + 128 * (255 - pixel.a)) / 255;
                int cb = (pixel.b * pixel.a + 128 * (255 - pixel.a)) / 255;
                r += cr; g += cg; b += cb; count++;
                int luma = (cr + cg + cb) / 96;
                if (previous >= 0 && Math.Abs(luma - previous) > 1) transitions++;
                previous = luma;
            }
            for (int i = 0; i < Math.Min(4, image.subjects.Length); i++)
            {
                AlbumDreamSubject subject = image.subjects[i];
                if (subject == null) continue;
                seeds.Add(new AlbumCreatureSeed {
                    kind = subject.kind, confidence = subject.confidence,
                    bodyAspect = subject.bodyAspect, limbRatio = subject.limbRatio,
                    proportionsMeasured = subject.proportionsMeasured,
                    colorR = r / (255f * count), colorG = g / (255f * count), colorB = b / (255f * count),
                    pattern = Math.Min(3, transitions / 8)
                });
            }
        }
        return SanitizeCreatureSeeds(seeds.ToArray());
    }

    public static AlbumCreatureSeed[] SanitizeCreatureSeeds(AlbumCreatureSeed[] source)
    {
        var seeds = new List<AlbumCreatureSeed>();
        if (source == null) return seeds.ToArray();
        // Bound work even for malformed saved JSON or native output.
        for (int i = 0; i < Math.Min(MaximumPhotos * 4, source.Length); i++)
        {
            var seed = source[i];
            if (seed == null || !IsSubjectKind(seed.kind) || float.IsNaN(seed.confidence) ||
                float.IsInfinity(seed.confidence) || seed.confidence < 0.65f) continue;
            bool measured = seed.proportionsMeasured;
            var clean = new AlbumCreatureSeed {
                kind = seed.kind,
                confidence = Quantize(Finite01(seed.confidence, 0f), 20),
                proportionsMeasured = measured,
                bodyAspect = measured ? Quantize(FiniteRange(seed.bodyAspect, 0.2f, 3f, 0.5f), 8) : DefaultAspect(seed.kind),
                limbRatio = measured ? Quantize(FiniteRange(seed.limbRatio, 0.2f, 1.5f, 0.8f), 8) : 0.75f,
                colorR = Quantize(Finite01(seed.colorR, 0.5f), 7),
                colorG = Quantize(Finite01(seed.colorG, 0.5f), 7),
                colorB = Quantize(Finite01(seed.colorB, 0.5f), 7),
                pattern = Mathf.Clamp(seed.pattern, 0, 3)
            };
            clean.signature = SeedSignature(clean);
            seeds.Add(clean);
        }
        seeds.Sort((a, b) => { int order = b.confidence.CompareTo(a.confidence); return order != 0 ? order : a.signature.CompareTo(b.signature); });
        // Identical coarse observations are indistinguishable and need one seed.
        var seen = new HashSet<int>();
        for (int i = 0; i < seeds.Count;)
        {
            if (!seen.Add(seeds[i].signature)) seeds.RemoveAt(i);
            else i++;
        }
        if (seeds.Count > MaximumCreatureSeeds) seeds.RemoveRange(MaximumCreatureSeeds, seeds.Count - MaximumCreatureSeeds);
        return seeds.ToArray();
    }

    private static bool IsSubjectKind(string kind) => kind == "human" || kind == "quadruped" || kind == "bird" || kind == "animal";
    private static float DefaultAspect(string kind) => kind == "human" ? 0.5f : kind == "bird" ? 0.75f : 1.5f;
    private static float Quantize(float value, int scale) => Mathf.Round(value * scale) / scale;
    private static float FiniteRange(float value, float min, float max, float fallback) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);
    private static int SeedSignature(AlbumCreatureSeed seed)
    {
        unchecked {
            uint hash = 2166136261u;
            foreach (char c in seed.kind) hash = (hash ^ c) * 16777619u;
            hash = (hash ^ (uint)Mathf.RoundToInt(seed.bodyAspect * 8)) * 16777619u;
            hash = (hash ^ (uint)Mathf.RoundToInt(seed.limbRatio * 8)) * 16777619u;
            hash = (hash ^ (seed.proportionsMeasured ? 1u : 0u)) * 16777619u;
            hash = (hash ^ (uint)Mathf.RoundToInt(seed.colorR * 7)) * 16777619u;
            hash = (hash ^ (uint)Mathf.RoundToInt(seed.colorG * 7)) * 16777619u;
            hash = (hash ^ (uint)Mathf.RoundToInt(seed.colorB * 7)) * 16777619u;
            return (int)((hash ^ (uint)seed.pattern) * 16777619u);
        }
    }

    private static float Finite01(float value, float fallback) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp01(value);

    private static int ComputeSignature(AlbumDreamProfile profile)
    {
        unchecked
        {
            uint hash = 2166136261u;
            for (int slot = 0; slot < 3; slot++)
            {
                hash = (hash ^ (uint)Mathf.RoundToInt(profile.paletteR[slot] * 31f)) * 16777619u;
                hash = (hash ^ (uint)Mathf.RoundToInt(profile.paletteG[slot] * 31f)) * 16777619u;
                hash = (hash ^ (uint)Mathf.RoundToInt(profile.paletteB[slot] * 31f)) * 16777619u;
            }
            for (int cell = 0; cell < 64; cell++)
                hash = (hash ^ (uint)(profile.spatialLuma[cell] * 3 + profile.spatialPalette[cell])) * 16777619u;
            // Preserve all version-1 signatures for legacy/unknown photos.
            if (profile.creatureSeeds != null)
                foreach (var seed in profile.creatureSeeds) hash = (hash ^ (uint)seed.signature) * 16777619u;
            return (int)hash;
        }
    }
}
