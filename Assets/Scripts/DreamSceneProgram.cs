using System;
using System.Collections.Generic;
using UnityEngine;

// A small, bounded shape language: these are data instructions, never executable
// source code. The compiler constructs and checks actual vertices before a
// candidate is allowed into a live room.
[Serializable]
public sealed class DreamSceneInstruction
{
    public int operation; // prism, ring, branches, repeated tiers, opposing forks
    public int repetitions = 3;
    public float radius = .12f;
    public float thickness = .035f;
    public float angle;
    public int cell;
}

[Serializable]
public sealed class DreamSceneGenome
{
    public int version = 1;
    public int id;
    public int generation;
    public int pigmentSeed;
    public DreamSceneInstruction[] instructions;
}

public sealed class DreamSceneCompilation
{
    public readonly List<Vector3> vertices = new();
    public readonly List<Vector2> uv = new();
    public readonly List<int> triangles = new();
    public Color32[] pixels;
    public int parts;
    public int geometrySignature;
    public int textureSignature;
    public Bounds bounds;
}

public static class DreamSceneProgram
{
    public const int MaximumInstructions = 10;
    public const int MaximumParts = 64;
    public const int MaximumVertices = 6144;
    public const int TextureSize = 64;
    public const float RadiusLimit = .225f;
    public const float HeightLimit = 1.12f;

    public static DreamSceneGenome Create(AlbumDreamProfile profile, int seed, int id = 1)
    {
        var random = new System.Random(seed & int.MaxValue);
        int count = 2 + random.Next(3);
        var result = new DreamSceneGenome { id = id, pigmentSeed = seed, instructions = new DreamSceneInstruction[count] };
        for (int i = 0; i < count; i++) result.instructions[i] = NewInstruction(profile, random, i);
        return result;
    }

    public static DreamSceneGenome Mutate(DreamSceneGenome parent, AlbumDreamProfile profile, int seed, int id, int generation)
    {
        DreamSceneGenome result = Clone(parent);
        if (result == null) result = Create(profile, seed, id);
        var random = new System.Random(seed & int.MaxValue);
        var instructions = new List<DreamSceneInstruction>(result.instructions);
        int mode = random.Next(4);
        if (mode == 0 && instructions.Count < MaximumInstructions)
            instructions.Insert(random.Next(instructions.Count + 1), NewInstruction(profile, random, generation));
        else if (mode == 1 && instructions.Count > 2) instructions.RemoveAt(random.Next(instructions.Count));
        else instructions[random.Next(instructions.Count)] = NewInstruction(profile, random, generation);
        result.instructions = instructions.ToArray();
        result.id = id;
        result.generation = generation;
        result.pigmentSeed = seed;
        return result;
    }

    private static DreamSceneInstruction NewInstruction(AlbumDreamProfile profile, System.Random random, int sequence)
    {
        int cell = random.Next(64);
        int level = Grid(profile, cell, false);
        int edge = Math.Abs(level - Grid(profile, (cell + 1) % 64, false));
        return new DreamSceneInstruction
        {
            // Composition changes the instruction topology, not only its tint.
            operation = (random.Next(5) + level + edge + sequence) % 5,
            repetitions = 2 + (random.Next(3) + level) % 4,
            radius = .075f + level * .018f + (float)random.NextDouble() * .025f,
            thickness = .021f + edge * .005f + (float)random.NextDouble() * .015f,
            angle = random.Next(12) * 30f + Grid(profile, cell, true) * 13f,
            cell = cell
        };
    }

    public static DreamSceneGenome Clone(DreamSceneGenome source)
    {
        if (!IsWellFormed(source)) return null;
        var result = new DreamSceneGenome
        {
            version = 1, id = source.id, generation = source.generation, pigmentSeed = source.pigmentSeed,
            instructions = new DreamSceneInstruction[source.instructions.Length]
        };
        for (int i = 0; i < result.instructions.Length; i++)
        {
            DreamSceneInstruction item = source.instructions[i];
            result.instructions[i] = new DreamSceneInstruction { operation = item.operation, repetitions = item.repetitions,
                radius = item.radius, thickness = item.thickness, angle = item.angle, cell = item.cell };
        }
        return result;
    }

    public static bool IsWellFormed(DreamSceneGenome source)
    {
        if (source == null || source.version != 1 || source.id < 1 || source.generation < 0 ||
            source.instructions == null || source.instructions.Length < 2 || source.instructions.Length > MaximumInstructions) return false;
        foreach (DreamSceneInstruction instruction in source.instructions)
            if (instruction == null || instruction.operation < 0 || instruction.operation > 4 ||
                instruction.repetitions < 2 || instruction.repetitions > 5 || instruction.cell < 0 || instruction.cell > 63 ||
                !InRange(instruction.radius, .06f, .18f) || !InRange(instruction.thickness, .018f, .065f) ||
                !InRange(instruction.angle, -720f, 720f)) return false;
        return true;
    }

    public static bool TryCompile(DreamSceneGenome source, AlbumDreamProfile profile, out DreamSceneCompilation result)
    {
        result = null;
        if (!IsWellFormed(source)) return false;
        var mesh = new DreamSceneCompilation();
        // Every construction is bolted to a broad floor plinth and a continuous
        // central spine. Radial components attach to that spine with visible bars.
        Prism(mesh, new Vector3(0f, .035f, 0f), .205f, .07f, 6, 0f, Vector3.up);
        Prism(mesh, new Vector3(0f, .55f, 0f), .026f, 1.03f, 6, 0f, Vector3.up);
        for (int i = 0; i < source.instructions.Length; i++)
        {
            DreamSceneInstruction instruction = source.instructions[i];
            float y = .17f + i * (.78f / Math.Max(1, source.instructions.Length - 1));
            Vector3 center = new Vector3(0f, y, 0f);
            float radius = instruction.radius;
            float thickness = instruction.thickness;
            float angle = instruction.angle;
            int count = instruction.repetitions;
            if (instruction.operation == 0)
                Prism(mesh, center, radius, thickness * 1.5f, count + 2, angle, Vector3.up);
            else if (instruction.operation == 1)
            {
                int segments = count + 4;
                for (int part = 0; part < segments; part++)
                    Beam(mesh, center + Radial(radius, angle + part * 360f / segments),
                        center + Radial(radius, angle + (part + 1) * 360f / segments), thickness);
                Beam(mesh, center - Radial(radius, angle), center + Radial(radius, angle), thickness * .7f);
            }
            else if (instruction.operation == 2)
            {
                for (int part = 0; part < count; part++)
                {
                    Vector3 tip = center + Radial(radius, angle + part * 360f / count);
                    tip.y += thickness * (part % 2 == 0 ? 1f : -1f);
                    Beam(mesh, center, tip, thickness * .55f);
                    Prism(mesh, tip, thickness, thickness * 2f, 3 + part % 3, angle + part * 27f, Vector3.up);
                }
            }
            else if (instruction.operation == 3)
            {
                for (int part = 0; part < count; part++)
                    Prism(mesh, center + Vector3.up * ((part - (count - 1) * .5f) * .025f),
                        radius * (1f - part * .10f), .018f, 3 + count % 4, angle + part * 23f, Vector3.up);
            }
            else
            {
                Vector3 reach = Radial(radius, angle);
                Beam(mesh, center - reach, center + reach, thickness * .7f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 tip = center + reach * side;
                    Beam(mesh, tip, tip + Vector3.up * thickness * 2.3f, thickness);
                    Prism(mesh, tip + Vector3.up * thickness * 2.3f, thickness * 1.3f, thickness, count + 2, angle, Vector3.up);
                }
            }
            if (mesh.parts > MaximumParts || mesh.vertices.Count > MaximumVertices) return false;
        }
        if (mesh.vertices.Count < 24) return false;
        Bounds bounds = new Bounds(mesh.vertices[0], Vector3.zero);
        int signature = 17;
        foreach (Vector3 vertex in mesh.vertices)
        {
            if (!InRange(vertex.x, -RadiusLimit, RadiusLimit) || !InRange(vertex.z, -RadiusLimit, RadiusLimit) ||
                !InRange(vertex.y, -.001f, HeightLimit)) return false;
            bounds.Encapsulate(vertex);
            signature = Mix(signature, Mathf.RoundToInt(vertex.x * 10000f));
            signature = Mix(signature, Mathf.RoundToInt(vertex.y * 10000f));
            signature = Mix(signature, Mathf.RoundToInt(vertex.z * 10000f));
        }
        mesh.bounds = bounds;
        mesh.geometrySignature = signature;
        mesh.pixels = Paint(source, profile);
        signature = 23;
        foreach (Color32 pixel in mesh.pixels) signature = Mix(Mix(Mix(signature, pixel.r), pixel.g), pixel.b);
        mesh.textureSignature = signature;
        result = mesh;
        return true;
    }

    private static Color32[] Paint(DreamSceneGenome source, AlbumDreamProfile profile)
    {
        var result = new Color32[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++)
        for (int x = 0; x < TextureSize; x++)
        {
            DreamSceneInstruction instruction = source.instructions[(y / 8 + x / 16) % source.instructions.Length];
            int gx = (x / 8 + instruction.cell % 8 + y / (3 + instruction.repetitions)) & 7;
            int gy = (y / 8 + instruction.cell / 8 + (instruction.operation % 2 == 0 ? x / 12 : 7 - x / 12)) & 7;
            int cell = gy * 8 + gx;
            int level = Grid(profile, cell, false);
            int edge = Math.Abs(level - Grid(profile, (cell + 8) & 63, false));
            int palette = (Grid(profile, cell, true) + instruction.operation + (source.pigmentSeed & 3)) % 3;
            Color colour = Palette(profile, palette);
            float grain = (BackroomsTopology.Hash(source.pigmentSeed, x, y, instruction.cell) & 255) / 255f;
            float line = (x + y * (instruction.operation + 1)) % (instruction.repetitions + 3) == 0 ? .22f : 0f;
            float brightness = .52f + level * .12f + grain * .10f - edge * .045f - line;
            result[y * TextureSize + x] = Color.Lerp(colour, new Color(.86f, .81f, .67f), .17f) * brightness;
        }
        return result;
    }

    private static Color Palette(AlbumDreamProfile profile, int index)
    {
        if (profile == null || profile.paletteR == null || profile.paletteR.Length != 3 || profile.paletteG == null ||
            profile.paletteG.Length != 3 || profile.paletteB == null || profile.paletteB.Length != 3)
            return index == 0 ? new Color(.65f, .56f, .24f) : index == 1 ? new Color(.24f, .33f, .36f) : new Color(.57f, .30f, .26f);
        return new Color(profile.paletteR[index], profile.paletteG[index], profile.paletteB[index]);
    }

    private static int Grid(AlbumDreamProfile profile, int cell, bool palette)
    {
        int[] grid = profile == null ? null : palette ? profile.spatialPalette : profile.spatialLuma;
        return grid != null && grid.Length == 64 ? Mathf.Clamp(grid[cell & 63], 0, palette ? 2 : 3) : (cell * 13 + cell / 8) % (palette ? 3 : 4);
    }

    private static Vector3 Radial(float radius, float degrees) =>
        new Vector3(Mathf.Cos(degrees * Mathf.Deg2Rad) * radius, 0f, Mathf.Sin(degrees * Mathf.Deg2Rad) * radius);

    private static void Beam(DreamSceneCompilation mesh, Vector3 start, Vector3 end, float width) =>
        Prism(mesh, (start + end) * .5f, width * .5f, (end - start).magnitude, 4, 45f, (end - start).normalized);

    private static void Prism(DreamSceneCompilation mesh, Vector3 center, float radius, float height, int sides, float angle, Vector3 axis)
    {
        mesh.parts++;
        Quaternion rotation = Quaternion.FromToRotation(Vector3.up, axis);
        Vector3 up = axis * height * .5f;
        for (int side = 0; side < sides; side++)
        {
            Vector3 a = rotation * Radial(radius, angle + side * 360f / sides);
            Vector3 b = rotation * Radial(radius, angle + (side + 1) * 360f / sides);
            Quad(mesh, center + a - up, center + a + up, center + b + up, center + b - up);
            Triangle(mesh, center + up, center + b + up, center + a + up);
            Triangle(mesh, center - up, center + a - up, center + b - up);
        }
    }

    private static void Quad(DreamSceneCompilation mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int start = mesh.vertices.Count;
        mesh.vertices.Add(a); mesh.vertices.Add(b); mesh.vertices.Add(c); mesh.vertices.Add(d);
        mesh.uv.Add(Vector2.zero); mesh.uv.Add(Vector2.up); mesh.uv.Add(Vector2.one); mesh.uv.Add(Vector2.right);
        mesh.triangles.Add(start); mesh.triangles.Add(start + 1); mesh.triangles.Add(start + 2);
        mesh.triangles.Add(start); mesh.triangles.Add(start + 2); mesh.triangles.Add(start + 3);
    }

    private static void Triangle(DreamSceneCompilation mesh, Vector3 a, Vector3 b, Vector3 c)
    {
        int start = mesh.vertices.Count;
        mesh.vertices.Add(a); mesh.vertices.Add(b); mesh.vertices.Add(c);
        mesh.uv.Add(Vector2.one * .5f); mesh.uv.Add(Vector2.right); mesh.uv.Add(Vector2.up);
        mesh.triangles.Add(start); mesh.triangles.Add(start + 1); mesh.triangles.Add(start + 2);
    }

    private static bool InRange(float value, float low, float high) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= low && value <= high;
    private static int Mix(int hash, int value) => unchecked((hash ^ value) * 16777619);
}
