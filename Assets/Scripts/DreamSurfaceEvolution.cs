using System;
using System.Collections.Generic;
using UnityEngine;

public enum DreamSurfaceMotif { PhotoContours, Cracks, Eyes, Fibers, Scales, Marbling }

[Serializable]
public sealed class DreamSurfaceInstruction
{
    public DreamSurfaceMotif motif;
    public float frequency = 3f;
    public float rotation;
    public float phase;
    public float weight = 0.7f;
    public float warp = 0.3f;
    // 0: ink, 1: pale raised marks, 2: accent pigmentation.
    public int blend;
}

// This is a small executable drawing recipe, not an original photograph. The
// only photograph layout retained is the existing four-level 8x8 aggregate.
[Serializable]
public sealed class DreamSurfaceGenome
{
    public int version = 1;
    public int seed;
    public int sourceSignature;
    public int generation, trials, accepted, rejected;
    public Color bodyColor = new Color(0.51f, 0.43f, 0.29f, 1f);
    public Color accentColor = new Color(0.78f, 0.3f, 0.19f, 1f);
    public Color[] palette = new Color[3];
    public int[] spatialLuma = new int[64];
    public int[] spatialPalette = new int[64];
    public List<DreamSurfaceInstruction> instructions = new List<DreamSurfaceInstruction>();
    public int[] recentSignatures = Array.Empty<int>();
}

// Rendering is deliberately CPU bounded (at most 256x256 pixels and 8 drawing
// operations). Call when a lineage changes, retain its texture, and destroy it
// on replacement; this class has no Update, asset IO, network, or global cache.
public static class DreamSurfaceEvolution
{
    public const int MaximumInstructions = 8;
    public const int MaximumHistory = 24;
    public const int MaximumTextureSize = 256;
    private const float Tau = 6.28318530718f;

    public static DreamSurfaceGenome Create(AlbumDreamProfile profile, int seed, Color body, Color accent)
    {
        var clean = AlbumDreamAnalysis.Sanitize(profile);
        var genome = new DreamSurfaceGenome {
            seed = seed, sourceSignature = clean != null ? clean.signature : 0,
            bodyColor = CleanColor(body, new Color(0.51f, 0.43f, 0.29f)),
            accentColor = CleanColor(accent, new Color(0.78f, 0.3f, 0.19f))
        };
        for (int i = 0; i < 3; i++) genome.palette[i] = clean == null
            ? Color.Lerp(genome.bodyColor, genome.accentColor, i * 0.5f)
            : new Color(clean.paletteR[i], clean.paletteG[i], clean.paletteB[i], 1f);
        var random = new System.Random(seed);
        for (int i = 0; i < 64; i++)
        {
            genome.spatialLuma[i] = clean != null ? clean.spatialLuma[i] : random.Next(4);
            genome.spatialPalette[i] = clean != null ? clean.spatialPalette[i] : (i / 8 + i % 8) % 3;
        }
        // The photo structure always contributes both broad colour patches and
        // contour seams; other operations make the skin more than a recolour.
        genome.instructions.Add(new DreamSurfaceInstruction { motif = DreamSurfaceMotif.PhotoContours,
            frequency = 2.3f, phase = Unit(random), weight = 0.82f, warp = 0.23f, blend = 0 });
        genome.instructions.Add(RandomInstruction(random, (DreamSurfaceMotif)(1 + random.Next(5))));
        genome.instructions.Add(RandomInstruction(random, (DreamSurfaceMotif)(1 + random.Next(5))));
        genome.instructions[1].blend = 1;
        genome.instructions[2].blend = 2;
        genome.recentSignatures = new[] { Signature(genome) };
        return genome;
    }

    // Invalid and pre-feature save records are explicitly absent, allowing the
    // owning lineage to regenerate from its saved album recipe and morphology.
    public static DreamSurfaceGenome Clone(DreamSurfaceGenome source)
    {
        if (!IsValid(source)) return null;
        var clone = new DreamSurfaceGenome {
            version = source.version, seed = source.seed, sourceSignature = source.sourceSignature,
            generation = source.generation, trials = source.trials, accepted = source.accepted, rejected = source.rejected,
            bodyColor = source.bodyColor, accentColor = source.accentColor,
            palette = (Color[])source.palette.Clone(), spatialLuma = (int[])source.spatialLuma.Clone(),
            spatialPalette = (int[])source.spatialPalette.Clone(), recentSignatures = (int[])source.recentSignatures.Clone()
        };
        foreach (var instruction in source.instructions) clone.instructions.Add(CloneInstruction(instruction));
        return clone;
    }

    // Candidate programs grow detail layers, then exchange or reorder operations at the budget.
    // A changed integer ID alone never counts as new content: accepted programs
    // must produce visibly different pixels while passing the image budget.
    public static bool TryEvolve(DreamSurfaceGenome genome, int seed)
    {
        if (!IsValid(genome)) return false;
        var random = new System.Random(seed ^ Signature(genome));
        Color32[] priorPixels = Render(genome, 32);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            genome.trials = Increment(genome.trials);
            var candidate = Clone(genome);
            candidate.generation = Increment(genome.generation);
            MutateProgram(candidate, random);
            int signature = Signature(candidate);
            bool duplicate = signature == Signature(genome) || Array.IndexOf(genome.recentSignatures, signature) >= 0;
            Color32[] pixels = duplicate ? null : Render(candidate, 32);
            if (duplicate || !HasUsefulDetail(pixels) || PixelDifference(priorPixels, pixels) < 0.035f)
            {
                genome.rejected = Increment(genome.rejected);
                continue;
            }
            genome.instructions = candidate.instructions;
            genome.generation = candidate.generation;
            genome.accepted = Increment(genome.accepted);
            int length = Math.Min(MaximumHistory, genome.recentSignatures.Length + 1);
            var history = new int[length];
            int retained = length - 1;
            Array.Copy(genome.recentSignatures, Math.Max(0, genome.recentSignatures.Length - retained), history, 0, retained);
            history[length - 1] = signature;
            genome.recentSignatures = history;
            return true;
        }
        return false;
    }

    public static Color32[] GeneratePixels(DreamSurfaceGenome genome, int size = 128)
    {
        size = Mathf.Clamp(size, 16, MaximumTextureSize);
        if (!IsValid(genome)) genome = Create(null, 1093, new Color(0.51f, 0.43f, 0.29f), new Color(0.78f, 0.3f, 0.19f));
        return Render(genome, size);
    }

    public static int TextureSize(DreamSurfaceGenome genome) => genome != null && genome.generation >= 4 ? MaximumTextureSize : 128;

    public static Texture2D CreateTexture(DreamSurfaceGenome genome, int size = 128)
    {
        size = Mathf.Clamp(size, 16, MaximumTextureSize);
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false) {
            name = "DreamSurface_" + Signature(genome), wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear, anisoLevel = 2
        };
        texture.SetPixels32(GeneratePixels(genome, size));
        texture.Apply(true, true);
        return texture;
    }

    public static int Signature(DreamSurfaceGenome genome)
    {
        if (!IsValid(genome)) return 0;
        unchecked
        {
            int hash = 15162863;
            hash = Mix(hash, genome.seed); hash = Mix(hash, genome.sourceSignature); hash = Mix(hash, TextureSize(genome));
            hash = HashColor(hash, genome.bodyColor); hash = HashColor(hash, genome.accentColor);
            foreach (var color in genome.palette) hash = HashColor(hash, color);
            for (int i = 0; i < 64; i++) { hash = Mix(hash, genome.spatialLuma[i]); hash = Mix(hash, genome.spatialPalette[i]); }
            foreach (var instruction in genome.instructions)
            {
                hash = Mix(hash, (int)instruction.motif); hash = Mix(hash, instruction.blend);
                hash = Mix(hash, Mathf.RoundToInt(instruction.frequency * 1024f));
                hash = Mix(hash, Mathf.RoundToInt(instruction.rotation * 1024f));
                hash = Mix(hash, Mathf.RoundToInt(instruction.phase * 1024f));
                hash = Mix(hash, Mathf.RoundToInt(instruction.weight * 1024f));
                hash = Mix(hash, Mathf.RoundToInt(instruction.warp * 1024f));
            }
            return hash == 0 ? 1 : hash;
        }
    }

    public static bool IsValid(DreamSurfaceGenome genome)
    {
        if (genome == null || genome.version != 1 || genome.generation < 0 || genome.trials < 0 || genome.accepted < 0 || genome.rejected < 0 ||
            !ValidColor(genome.bodyColor) || !ValidColor(genome.accentColor) || genome.palette == null || genome.palette.Length != 3 ||
            genome.spatialLuma == null || genome.spatialLuma.Length != 64 || genome.spatialPalette == null || genome.spatialPalette.Length != 64 ||
            genome.recentSignatures == null || genome.recentSignatures.Length > MaximumHistory ||
            genome.instructions == null || genome.instructions.Count < 2 || genome.instructions.Count > MaximumInstructions) return false;
        foreach (var color in genome.palette) if (!ValidColor(color)) return false;
        for (int i = 0; i < 64; i++) if (genome.spatialLuma[i] < 0 || genome.spatialLuma[i] > 3 || genome.spatialPalette[i] < 0 || genome.spatialPalette[i] > 2) return false;
        foreach (var instruction in genome.instructions)
            if (instruction == null || (int)instruction.motif < 0 || (int)instruction.motif > 5 || instruction.blend < 0 || instruction.blend > 2 ||
                !Within(instruction.frequency, 1.2f, 7f) || !Within(instruction.rotation, -3.142f, 3.142f) || !Within(instruction.phase, 0f, 1f) ||
                !Within(instruction.weight, 0.25f, 0.94f) || !Within(instruction.warp, 0f, 0.8f)) return false;
        return true;
    }

    private static void MutateProgram(DreamSurfaceGenome genome, System.Random random)
    {
        int index = random.Next(genome.instructions.Count);
        int operation = random.Next(5);
        if (genome.instructions.Count < MaximumInstructions)
            genome.instructions.Insert(index, RandomInstruction(random, (DreamSurfaceMotif)random.Next(6)));
        else if (operation == 1)
            genome.instructions[index] = RandomInstruction(random, (DreamSurfaceMotif)random.Next(6));
        else if (operation == 2)
            genome.instructions[index] = RandomInstruction(random, (DreamSurfaceMotif)random.Next(6));
        else if (operation == 3)
        {
            int other = (index + 1 + random.Next(genome.instructions.Count - 1)) % genome.instructions.Count;
            var moved = genome.instructions[index]; genome.instructions[index] = genome.instructions[other]; genome.instructions[other] = moved;
            // Equal blend modes may commute almost perfectly; also change the
            // moved operation's phase so meaningful reorderings remain likely.
            moved.phase = Unit(random);
        }
        else
        {
            var instruction = genome.instructions[index];
            instruction.frequency = Mathf.Clamp(instruction.frequency + (Unit(random) - 0.5f) * 2.4f, 1.2f, 7f);
            instruction.rotation = (Unit(random) - 0.5f) * Tau;
            instruction.phase = Unit(random);
            instruction.weight = Mathf.Clamp(instruction.weight + (Unit(random) - 0.5f) * 0.5f, 0.25f, 0.94f);
            instruction.warp = Unit(random) * 0.8f;
            instruction.blend = random.Next(3);
        }
        // Keep the aggregate photographic contours represented in every recipe.
        bool hasContours = false;
        foreach (var instruction in genome.instructions) if (instruction.motif == DreamSurfaceMotif.PhotoContours) hasContours = true;
        if (!hasContours) genome.instructions[0].motif = DreamSurfaceMotif.PhotoContours;
    }

    private static DreamSurfaceInstruction RandomInstruction(System.Random random, DreamSurfaceMotif motif)
    {
        return new DreamSurfaceInstruction { motif = motif, frequency = 1.6f + Unit(random) * 3.8f,
            rotation = (Unit(random) - 0.5f) * Tau, phase = Unit(random), weight = 0.5f + Unit(random) * 0.4f,
            warp = 0.12f + Unit(random) * 0.5f, blend = random.Next(3) };
    }

    private static DreamSurfaceInstruction CloneInstruction(DreamSurfaceInstruction instruction)
    {
        return new DreamSurfaceInstruction { motif = instruction.motif, frequency = instruction.frequency, rotation = instruction.rotation,
            phase = instruction.phase, weight = instruction.weight, warp = instruction.warp, blend = instruction.blend };
    }

    private static Color32[] Render(DreamSurfaceGenome genome, int size)
    {
        var pixels = new Color32[size * size];
        // Cached trigonometry per program, rather than recomputing orientation
        // for each operation at every pixel.
        var cosine = new float[genome.instructions.Count];
        var sine = new float[genome.instructions.Count];
        for (int i = 0; i < cosine.Length; i++) { cosine[i] = Mathf.Cos(genome.instructions[i].rotation); sine[i] = Mathf.Sin(genome.instructions[i].rotation); }
        float seedPhase = (genome.seed & 1023) / 1024f;
        Color dark = Color.Lerp(genome.bodyColor * 0.12f, new Color(0.025f, 0.018f, 0.025f), 0.7f);
        Color light = Color.Lerp(genome.accentColor, new Color(0.96f, 0.9f, 0.72f), 0.7f);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
            float luma = Grid(genome.spatialLuma, u, v) / 3f;
            float palettePosition = Grid(genome.spatialPalette, u, v);
            int colorIndex = Mathf.Clamp(Mathf.FloorToInt(palettePosition), 0, 2);
            Color photoColor = Color.Lerp(genome.palette[colorIndex], genome.palette[Math.Min(2, colorIndex + 1)], palettePosition - colorIndex);
            Color color = Color.Lerp(genome.bodyColor, photoColor, 0.67f) * (0.45f + luma * 0.95f);
            for (int i = 0; i < genome.instructions.Count; i++)
            {
                var instruction = genome.instructions[i];
                float rx = (u - 0.5f) * cosine[i] - (v - 0.5f) * sine[i];
                float ry = (u - 0.5f) * sine[i] + (v - 0.5f) * cosine[i];
                float px = rx * instruction.frequency + instruction.phase + seedPhase;
                float py = ry * instruction.frequency + instruction.phase * 0.61f;
                float warp = Mathf.Sin((py + luma) * Tau) * instruction.warp * 0.22f;
                px += warp; py += Mathf.Sin((px - luma) * Tau) * instruction.warp * 0.15f;
                float mask = Motif(instruction.motif, px, py, luma, instruction.warp);
                Color ink = instruction.blend == 0 ? dark : instruction.blend == 1 ? light : genome.accentColor;
                color = Color.Lerp(color, ink, mask * instruction.weight);
            }
            color.a = 1f;
            pixels[y * size + x] = (Color32)color;
        }
        return pixels;
    }

    private static float Motif(DreamSurfaceMotif motif, float x, float y, float photoLuma, float warp)
    {
        float fx = Fraction(x), fy = Fraction(y);
        switch (motif)
        {
            case DreamSurfaceMotif.PhotoContours:
                return Line(Mathf.Sin((photoLuma * 2.5f + x * 0.17f + y * 0.11f) * Tau), 0.22f);
            case DreamSurfaceMotif.Cracks:
            {
                float a = Mathf.Sin((x + Mathf.Sin(y * 3.7f) * 0.22f) * Tau);
                float b = Mathf.Sin((y + Mathf.Sin(x * 4.2f) * 0.16f) * Tau);
                return Mathf.Max(Line(a, 0.12f), Line(b, 0.095f) * 0.72f);
            }
            case DreamSurfaceMotif.Eyes:
            {
                float dx = (fx - 0.5f) * 1.6f, dy = (fy - 0.5f) * 3.2f;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float outline = Line(distance - 0.49f, 0.075f);
                float pupil = 1f - Smooth(0.075f, 0.15f, Mathf.Sqrt(dx * dx * 2.5f + dy * dy));
                return Mathf.Max(outline * 0.9f, pupil);
            }
            case DreamSurfaceMotif.Fibers:
                return Mathf.Pow(0.5f + 0.5f * Mathf.Sin((x * 2.1f + Mathf.Sin(y * 2.6f) * (0.3f + warp)) * Tau), 7f);
            case DreamSurfaceMotif.Scales:
            {
                float stagger = ((Mathf.FloorToInt(y) & 1) == 0) ? 0f : 0.5f;
                float dx = Fraction(x + stagger) - 0.5f;
                float distance = Mathf.Sqrt(dx * dx + (fy - 0.15f) * (fy - 0.15f));
                return Line(distance - 0.54f, 0.07f) * Smooth(0.05f, 0.2f, fy);
            }
            default:
                return Smooth(0.18f, 0.78f, Mathf.Sin((x * 0.7f + y * 0.8f + Mathf.Sin(y * 3.1f + x * 2.6f) * 0.31f + photoLuma * 0.5f) * Tau));
        }
    }

    // Interpolate quantized aggregate cells. Periodic indexing allows any body
    // part to reuse the material without storing additional source images.
    private static float Grid(int[] values, float u, float v)
    {
        float x = u * 8f - 0.5f, y = v * 8f - 0.5f;
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float tx = Smooth(0f, 1f, x - ix), ty = Smooth(0f, 1f, y - iy);
        int x0 = ix & 7, x1 = (ix + 1) & 7, y0 = (iy & 7) * 8, y1 = ((iy + 1) & 7) * 8;
        return Mathf.Lerp(Mathf.Lerp(values[y0 + x0], values[y0 + x1], tx), Mathf.Lerp(values[y1 + x0], values[y1 + x1], tx), ty);
    }

    private static bool HasUsefulDetail(Color32[] pixels)
    {
        if (pixels == null || pixels.Length != 1024) return false;
        double sum = 0d, squares = 0d, adjacent = 0d;
        int pairs = 0; float minimum = 1f, maximum = 0f;
        for (int i = 0; i < pixels.Length; i++)
        {
            float luma = Luma(pixels[i]); sum += luma; squares += luma * luma;
            minimum = Mathf.Min(minimum, luma); maximum = Mathf.Max(maximum, luma);
            if (i % 32 > 0) { adjacent += Math.Abs(luma - Luma(pixels[i - 1])); pairs++; }
            if (i >= 32) { adjacent += Math.Abs(luma - Luma(pixels[i - 32])); pairs++; }
        }
        double mean = sum / pixels.Length;
        double variance = squares / pixels.Length - mean * mean;
        // Reject almost uniform skins and high-frequency static. These are
        // bounded appearance heuristics, not a claim of universal aesthetics.
        return maximum - minimum >= 0.16f && variance >= 0.0017d && adjacent / pairs < 0.22d;
    }

    private static float PixelDifference(Color32[] a, Color32[] b)
    {
        long difference = 0;
        for (int i = 0; i < a.Length; i++) difference += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
        return difference / (a.Length * 765f);
    }

    private static float Luma(Color32 color) => (color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f) / 255f;
    private static float Fraction(float value) => value - Mathf.Floor(value);
    private static float Line(float value, float width) => 1f - Smooth(width * 0.35f, width, Mathf.Abs(value));
    private static float Smooth(float low, float high, float value) { float t = Mathf.Clamp01((value - low) / (high - low)); return t * t * (3f - 2f * t); }
    private static float Unit(System.Random random) => (float)random.NextDouble();
    private static int Increment(int value) => value == int.MaxValue ? value : value + 1;
    private static int Mix(int hash, int value) { unchecked { return (hash ^ value) * 16777619; } }
    private static int HashColor(int hash, Color color) { hash = Mix(hash, Mathf.RoundToInt(color.r * 65535f)); hash = Mix(hash, Mathf.RoundToInt(color.g * 65535f)); return Mix(hash, Mathf.RoundToInt(color.b * 65535f)); }
    private static bool Within(float value, float minimum, float maximum) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= minimum && value <= maximum;
    private static bool ValidColor(Color color) => Within(color.r, 0f, 1f) && Within(color.g, 0f, 1f) && Within(color.b, 0f, 1f) && Within(color.a, 0f, 1f);
    private static Color CleanColor(Color color, Color fallback)
    {
        return new Color(Within(color.r, 0f, 1f) ? color.r : fallback.r, Within(color.g, 0f, 1f) ? color.g : fallback.g,
            Within(color.b, 0f, 1f) ? color.b : fallback.b, 1f);
    }
}
