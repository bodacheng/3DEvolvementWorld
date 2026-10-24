using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private readonly Dictionary<VoxelBlockType, Texture2D> precisionTextures = new();

    private float SampleTerrainMicrorelief(float x, float z)
    {
        // Fixed, rotated octaves add local ridges without changing biome heights
        // or relying on generation order, time, radius, or the evolving grammar.
        float warpX = (Mathf.PerlinNoise((x + noiseOffsetX) * 0.021f, (z + noiseOffsetZ) * 0.021f) - 0.5f) * 3.4f;
        float warpZ = (Mathf.PerlinNoise((x - noiseOffsetZ) * 0.021f, (z + noiseOffsetX) * 0.021f) - 0.5f) * 3.4f;
        float sampleX = x + warpX + noiseOffsetX * 0.37f;
        float sampleZ = z + warpZ + noiseOffsetZ * 0.37f;
        float broad = Mathf.PerlinNoise(sampleX * 0.065f, sampleZ * 0.065f) * 2f - 1f;
        float fine = Mathf.PerlinNoise((sampleX * 0.8f - sampleZ * 0.6f) * 0.145f,
            (sampleX * 0.6f + sampleZ * 0.8f) * 0.145f) * 2f - 1f;
        float grain = Mathf.PerlinNoise(sampleX * 0.29f, sampleZ * 0.29f) * 2f - 1f;
        float biomeStrength = IsWetlandWorld || IsCoastalWorld ? 0.38f : (IsVolcanicWorld || IsFrozenWorld ? 0.9f : 0.65f);
        return Mathf.Clamp(broad * 0.66f + fine * 0.25f + grain * 0.09f, -1f, 1f) * biomeStrength;
    }

    private void EnsurePrecisionMaterial(VoxelBlockType type, Material material)
    {
        if (material == null || precisionTextures.ContainsKey(type))
        {
            return;
        }

        const int size = 64;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float tone = SamplePrecisionTextureTone(type, x, y, size);
                pixels[y * size + x] = new Color(tone, tone, tone, 1f);
            }
        }

        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = $"Precision_{type}",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
            hideFlags = HideFlags.DontSave
        };
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        precisionTextures[type] = texture;

        // Both project-supported Lit shaders consume these standard properties.
        // Vertex colors would silently do nothing with the existing URP shader.
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", texture);
    }

    private static float SamplePrecisionTextureTone(VoxelBlockType type, int x, int y, int size)
    {
        float u = (float)x / size;
        float v = (float)y / size;
        float grain = PrecisionHash01(x, y, (int)type);
        float tone = 0.86f + grain * 0.14f;
        float tau = Mathf.PI * 2f;
        switch (type)
        {
            case VoxelBlockType.Brick:
                int row = y / 16;
                bool mortar = y % 16 < 2 || (x + (row % 2) * 16) % 32 < 2;
                tone = mortar ? 0.62f : 0.88f + grain * 0.12f;
                break;
            case VoxelBlockType.Wood:
                float grainWave = Mathf.Sin((u * 8f + Mathf.Sin(v * tau) * 0.18f) * tau);
                tone = 0.82f + grainWave * 0.09f + grain * 0.08f;
                break;
            case VoxelBlockType.Marble:
            case VoxelBlockType.Crystal:
                float vein = Mathf.Abs(Mathf.Sin((u * 2f + v * 3f + Mathf.Sin(v * tau) * 0.2f) * tau));
                tone = vein < 0.12f ? 0.72f : 0.92f + grain * 0.08f;
                break;
            case VoxelBlockType.Slate:
            case VoxelBlockType.Basalt:
            case VoxelBlockType.Stone:
                tone = 0.84f + grain * 0.12f + Mathf.Sin((v * 4f + Mathf.Sin(u * tau) * 0.1f) * tau) * 0.04f;
                break;
            case VoxelBlockType.Grass:
            case VoxelBlockType.Moss:
            case VoxelBlockType.Leaves:
                float fibers = Mathf.Sin((u * 12f + v * 5f) * tau);
                tone = 0.86f + grain * 0.09f + fibers * 0.05f;
                break;
            case VoxelBlockType.Sand:
                tone = 0.91f + grain * 0.05f + Mathf.Sin((u * 4f + Mathf.Sin(v * tau) * 0.15f) * tau) * 0.04f;
                break;
            case VoxelBlockType.Water:
                tone = 0.97f + Mathf.Sin((u * 2f + v * 3f) * tau) * 0.03f;
                break;
            case VoxelBlockType.Bloom:
                tone = 0.88f + Mathf.Sin(u * Mathf.PI) * 0.1f + grain * 0.02f;
                break;
        }

        return Mathf.Clamp01(tone);
    }

    private static float PrecisionHash01(int x, int z, int salt)
    {
        unchecked
        {
            uint hash = (uint)x * 0x8DA6B343u ^ (uint)z * 0xD8163841u ^ (uint)salt * 0xCB1AB31Fu;
            hash ^= hash >> 16;
            hash *= 0x7FEB352Du;
            hash ^= hash >> 15;
            hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            return (hash & 0x00FFFFFFu) / 16777215f;
        }
    }

    private void ReleasePrecisionRendering()
    {
        foreach (Texture2D texture in precisionTextures.Values)
        {
            if (texture != null) Destroy(texture);
        }
        precisionTextures.Clear();
    }

    private void AddFlowerGeometry(Dictionary<VoxelBlockType, ChunkMeshBuffers> renderBuffers, Vector3Int coordinates, int minX, int minZ)
    {
        ChunkMeshBuffers petals = GetPrecisionBuffers(renderBuffers, VoxelBlockType.Bloom);
        ChunkMeshBuffers stem = GetPrecisionBuffers(renderBuffers, VoxelBlockType.Wood);
        ChunkMeshBuffers leaves = GetPrecisionBuffers(renderBuffers, VoxelBlockType.Leaves);
        Vector3 basePoint = new Vector3(coordinates.x - minX, coordinates.y - 0.49f, coordinates.z - minZ) * BlockSize;
        float variation = PrecisionHash01(coordinates.x, coordinates.z, worldSeed);
        float height = Mathf.Lerp(0.45f, 0.64f, variation) * BlockSize;
        float stemWidth = 0.025f * BlockSize;
        Vector3 crown = basePoint + Vector3.up * height;
        AddPrecisionQuad(stem, basePoint - Vector3.right * stemWidth, basePoint + Vector3.right * stemWidth,
            crown + Vector3.right * stemWidth, crown - Vector3.right * stemWidth, true);
        AddPrecisionQuad(stem, basePoint - Vector3.forward * stemWidth, basePoint + Vector3.forward * stemWidth,
            crown + Vector3.forward * stemWidth, crown - Vector3.forward * stemWidth, true);

        // A folded five-petal silhouette replaces the old emissive cube. This
        // remains render-only: flowers retain their existing non-solid behavior.
        for (int i = 0; i < 5; i++)
        {
            float angle = (i / 5f + variation) * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 tangent = new Vector3(-radial.z, 0f, radial.x);
            Vector3 shoulder = crown + radial * (0.13f * BlockSize);
            AddPrecisionQuad(petals, crown,
                shoulder + tangent * (0.075f * BlockSize),
                crown + radial * (0.23f * BlockSize) + Vector3.up * (0.065f * BlockSize),
                shoulder - tangent * (0.075f * BlockSize), true);
        }

        for (int i = 0; i < 2; i++)
        {
            float sign = i == 0 ? -1f : 1f;
            Vector3 start = basePoint + Vector3.up * (height * (0.35f + i * 0.2f));
            Vector3 tip = start + new Vector3(sign * 0.18f, 0.08f, 0.06f) * BlockSize;
            Vector3 middle = Vector3.Lerp(start, tip, 0.55f);
            AddPrecisionQuad(leaves, start, middle + Vector3.forward * (0.055f * BlockSize), tip,
                middle - Vector3.forward * (0.055f * BlockSize), true);
        }
    }

    private static ChunkMeshBuffers GetPrecisionBuffers(Dictionary<VoxelBlockType, ChunkMeshBuffers> buffers, VoxelBlockType type)
    {
        if (!buffers.TryGetValue(type, out ChunkMeshBuffers result))
        {
            result = new ChunkMeshBuffers();
            buffers[type] = result;
        }
        return result;
    }

    private static void AddPrecisionQuad(ChunkMeshBuffers buffers, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool doubleSided)
    {
        int vertexStart = buffers.Vertices.Count;
        Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
        buffers.Vertices.Add(a);
        buffers.Vertices.Add(b);
        buffers.Vertices.Add(c);
        buffers.Vertices.Add(d);
        for (int i = 0; i < 4; i++) buffers.Normals.Add(normal);
        buffers.Uvs.Add(new Vector2(0f, 0f));
        buffers.Uvs.Add(new Vector2(1f, 0f));
        buffers.Uvs.Add(new Vector2(1f, 1f));
        buffers.Uvs.Add(new Vector2(0f, 1f));
        AddQuadTriangles(buffers, vertexStart);
        if (doubleSided) AddPrecisionQuad(buffers, d, c, b, a, false);
    }
}
