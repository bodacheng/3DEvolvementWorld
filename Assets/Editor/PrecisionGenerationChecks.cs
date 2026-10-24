using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Uses the smoke runner's isolated instance; does not create a scene or save.
public static class PrecisionGenerationChecks
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    public static void Run(EvolvingVoxelGame world)
    {
        Type gameType = typeof(EvolvingVoxelGame);
        MethodInfo textureSample = gameType.GetMethod("SamplePrecisionTextureTone", PrivateStatic);
        foreach (VoxelBlockType type in Enum.GetValues(typeof(VoxelBlockType)))
        {
            float minimum = 1f;
            float maximum = 0f;
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    float value = (float)textureSample.Invoke(null, new object[] { type, x, y, 64 });
                    Require(!float.IsNaN(value) && !float.IsInfinity(value) && value > 0f && value <= 1f,
                        $"Invalid material detail sample for {type} at {x}, {y}.");
                    minimum = Mathf.Min(minimum, value);
                    maximum = Mathf.Max(maximum, value);
                }
            }
            Require(maximum - minimum > 0.01f, $"Material detail is flat for {type}.");
        }

        MethodInfo terrainSample = gameType.GetMethod("SampleTerrainMicrorelief", PrivateInstance);
        for (int x = -90; x <= 90; x += 3)
        {
            for (int z = -90; z <= 90; z += 3)
            {
                float value = (float)terrainSample.Invoke(world, new object[] { (float)x, (float)z });
                Require(!float.IsNaN(value) && Mathf.Abs(value) <= 0.901f,
                    "Microrelief exceeded its traversal-safe amplitude budget.");
            }
        }

        FieldInfo legacyRadius = gameType.GetField("legacyTerrainRadius", PrivateInstance);
        object savedRadius = legacyRadius.GetValue(world);
        try
        {
            legacyRadius.SetValue(world, 24);
            MethodInfo legacyBlend = gameType.GetMethod("BlendLegacyTerrainBoundary", PrivateInstance);
            float last = 6f;
            for (int distance = 24; distance <= 32; distance++)
            {
                float height = (float)legacyBlend.Invoke(world, new object[] { (float)distance, 14f, 6f });
                Require(height >= last && height - last <= 1.5f, "Legacy terrain transition contains an abrupt ledge.");
                last = height;
            }
            Require(Mathf.Abs(last - 14f) < 0.001f, "Legacy transition did not rejoin the canonical terrain.");
            legacyRadius.SetValue(world, 0);
            float unmodified = (float)legacyBlend.Invoke(world, new object[] { 25f, 14f, 6f });
            Require(unmodified == 14f, "Legacy migration changed a newly generated world.");
        }
        finally { legacyRadius.SetValue(world, savedRadius); }

        // Negative coordinates and local chunk origin exercise regeneration.
        Vector3Int position = new Vector3Int(-17, 12, 19);
        Type bufferType = gameType.GetNestedType("ChunkMeshBuffers", BindingFlags.NonPublic);
        Type dictionaryType = typeof(Dictionary<,>).MakeGenericType(typeof(VoxelBlockType), bufferType);
        IDictionary first = (IDictionary)Activator.CreateInstance(dictionaryType);
        IDictionary second = (IDictionary)Activator.CreateInstance(dictionaryType);
        MethodInfo flower = gameType.GetMethod("AddFlowerGeometry", PrivateInstance);
        flower.Invoke(world, new object[] { first, position, -32, 16 });
        flower.Invoke(world, new object[] { second, position, -32, 16 });
        float blockSize = (float)gameType.GetField("BlockSize", PrivateStatic).GetRawConstantValue();
        Vector3 center = new Vector3(15, 12, 3) * blockSize;
        int totalVertices = 0;
        foreach (DictionaryEntry entry in first)
        {
            List<Vector3> vertices = (List<Vector3>)bufferType.GetField("Vertices").GetValue(entry.Value);
            List<Vector3> repeat = (List<Vector3>)bufferType.GetField("Vertices").GetValue(second[entry.Key]);
            List<int> triangles = (List<int>)bufferType.GetField("Triangles").GetValue(entry.Value);
            totalVertices += vertices.Count;
            Require(vertices.Count == repeat.Count, "Flower regeneration changed its geometry size.");
            for (int i = 0; i < vertices.Count; i++)
            {
                Require(vertices[i] == repeat[i], "Flower regeneration changed an existing shape.");
                Vector3 offset = vertices[i] - center;
                Require(Mathf.Abs(offset.x) < blockSize * 0.5f && Mathf.Abs(offset.y) < blockSize * 0.5f &&
                    Mathf.Abs(offset.z) < blockSize * 0.5f, "Decorative flower crossed its voxel bounds.");
            }
            for (int i = 0; i < triangles.Count; i += 3)
            {
                Vector3 a = vertices[triangles[i]];
                Vector3 b = vertices[triangles[i + 1]];
                Vector3 c = vertices[triangles[i + 2]];
                Require(Vector3.Cross(b - a, c - a).sqrMagnitude > 1e-12f, "Flower emitted a degenerate triangle.");
            }
        }
        Require(totalVertices > 24 && totalVertices <= 96, "Flower detail exceeded its mesh budget.");
        Debug.Log("Precision generation checks passed: bounded terrain detail, textured materials, deterministic flower geometry.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
