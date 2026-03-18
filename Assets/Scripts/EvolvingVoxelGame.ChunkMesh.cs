using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class EvolvingVoxelGame
{
    private sealed class VoxelChunkRenderer
    {
        public Vector2Int Key;
        public Transform Root;
        public MeshCollider Collider;
        public Mesh ColliderMesh;
        public readonly Dictionary<VoxelBlockType, MeshFilter> Filters = new();
        public readonly Dictionary<VoxelBlockType, MeshRenderer> Renderers = new();
        public readonly Dictionary<VoxelBlockType, Mesh> Meshes = new();
    }

    private sealed class ChunkMeshBuffers
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<int> Triangles = new();
    }

    private readonly struct VertexKey : IEquatable<VertexKey>
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Z;

        public VertexKey(Vector3 value)
        {
            const float Quantize = 10000f;
            X = Mathf.RoundToInt(value.x * Quantize);
            Y = Mathf.RoundToInt(value.y * Quantize);
            Z = Mathf.RoundToInt(value.z * Quantize);
        }

        public bool Equals(VertexKey other)
        {
            return X == other.X && Y == other.Y && Z == other.Z;
        }

        public override bool Equals(object obj)
        {
            return obj is VertexKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X;
                hash = (hash * 397) ^ Y;
                hash = (hash * 397) ^ Z;
                return hash;
            }
        }
    }

    private static readonly Vector3Int[] FaceNeighborOffsets =
    {
        new Vector3Int(1, 0, 0),
        new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 1, 0),
        new Vector3Int(0, -1, 0),
        new Vector3Int(0, 0, 1),
        new Vector3Int(0, 0, -1)
    };

    private static readonly Vector3[,] FaceVertexOffsets =
    {
        {
            new Vector3(0.5f, -0.5f, -0.5f),
            new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(0.5f, 0.5f, 0.5f),
            new Vector3(0.5f, -0.5f, 0.5f)
        },
        {
            new Vector3(-0.5f, -0.5f, 0.5f),
            new Vector3(-0.5f, 0.5f, 0.5f),
            new Vector3(-0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, -0.5f)
        },
        {
            new Vector3(-0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, 0.5f, 0.5f),
            new Vector3(0.5f, 0.5f, 0.5f),
            new Vector3(0.5f, 0.5f, -0.5f)
        },
        {
            new Vector3(-0.5f, -0.5f, 0.5f),
            new Vector3(-0.5f, -0.5f, -0.5f),
            new Vector3(0.5f, -0.5f, -0.5f),
            new Vector3(0.5f, -0.5f, 0.5f)
        },
        {
            new Vector3(0.5f, -0.5f, 0.5f),
            new Vector3(0.5f, 0.5f, 0.5f),
            new Vector3(-0.5f, 0.5f, 0.5f),
            new Vector3(-0.5f, -0.5f, 0.5f)
        },
        {
            new Vector3(-0.5f, -0.5f, -0.5f),
            new Vector3(-0.5f, 0.5f, -0.5f),
            new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(0.5f, -0.5f, -0.5f)
        }
    };

    private void BeginBlockMutation()
    {
        blockMutationDepth++;
    }

    private void EndBlockMutation()
    {
        blockMutationDepth = Mathf.Max(0, blockMutationDepth - 1);
        if (blockMutationDepth == 0)
        {
            RebuildDirtyChunks();
        }
    }

    private void EnsureChunkRoot()
    {
        if (worldRoot == null)
        {
            return;
        }

        if (chunkRoot != null)
        {
            return;
        }

        chunkRoot = new GameObject("ChunkMeshes").transform;
        chunkRoot.SetParent(worldRoot, false);
    }

    private void MarkChunkDirty(Vector3Int coordinates)
    {
        Vector2Int chunkKey = GetChunkKey(coordinates.x, coordinates.z);
        dirtyChunkKeys.Add(chunkKey);

        int localX = PositiveMod(coordinates.x, ChunkSize);
        int localZ = PositiveMod(coordinates.z, ChunkSize);
        if (localX == 0)
        {
            dirtyChunkKeys.Add(new Vector2Int(chunkKey.x - 1, chunkKey.y));
        }
        else if (localX == ChunkSize - 1)
        {
            dirtyChunkKeys.Add(new Vector2Int(chunkKey.x + 1, chunkKey.y));
        }

        if (localZ == 0)
        {
            dirtyChunkKeys.Add(new Vector2Int(chunkKey.x, chunkKey.y - 1));
        }
        else if (localZ == ChunkSize - 1)
        {
            dirtyChunkKeys.Add(new Vector2Int(chunkKey.x, chunkKey.y + 1));
        }
    }

    private void RebuildDirtyChunks()
    {
        if (dirtyChunkKeys.Count == 0)
        {
            return;
        }

        EnsureChunkRoot();
        Vector2Int[] keys = new Vector2Int[dirtyChunkKeys.Count];
        dirtyChunkKeys.CopyTo(keys);
        dirtyChunkKeys.Clear();

        for (int i = 0; i < keys.Length; i++)
        {
            RebuildChunk(keys[i]);
        }
    }

    private void TryFlushDirtyChunksImmediate()
    {
        if (blockMutationDepth == 0 && !isLoadingOrGenerating)
        {
            RebuildDirtyChunks();
        }
    }

    private void RebuildChunk(Vector2Int chunkKey)
    {
        int minX = chunkKey.x * ChunkSize;
        int minZ = chunkKey.y * ChunkSize;
        int maxX = minX + ChunkSize - 1;
        int maxZ = minZ + ChunkSize - 1;

        Dictionary<VoxelBlockType, ChunkMeshBuffers> renderBuffers = new();
        ChunkMeshBuffers colliderBuffers = new();
        bool hasRenderGeometry = false;
        bool hasColliderGeometry = false;

        for (int x = minX; x <= maxX; x++)
        {
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int y = 0; y <= MaxBuildHeight; y++)
                {
                    Vector3Int coordinates = new Vector3Int(x, y, z);
                    if (!blocks.TryGetValue(coordinates, out VoxelBlock block))
                    {
                        continue;
                    }

                    for (int faceIndex = 0; faceIndex < FaceNeighborOffsets.Length; faceIndex++)
                    {
                        Vector3Int neighborPosition = coordinates + FaceNeighborOffsets[faceIndex];
                        if (!ShouldRenderFace(block, neighborPosition))
                        {
                            continue;
                        }

                        if (!renderBuffers.TryGetValue(block.Type, out ChunkMeshBuffers renderBuffer))
                        {
                            renderBuffer = new ChunkMeshBuffers();
                            renderBuffers[block.Type] = renderBuffer;
                        }

                        AddFace(renderBuffer, coordinates, block.Type, faceIndex, minX, minZ, false);
                        hasRenderGeometry = true;

                        if (block.IsSolid && ShouldCreateColliderFace(neighborPosition))
                        {
                            AddFace(colliderBuffers, coordinates, block.Type, faceIndex, minX, minZ, false);
                            hasColliderGeometry = true;
                        }
                    }
                }
            }
        }

        if (!hasRenderGeometry)
        {
            DestroyChunkRenderer(chunkKey);
            return;
        }

        VoxelChunkRenderer chunkRenderer = GetOrCreateChunkRenderer(chunkKey, minX, minZ);
        foreach (KeyValuePair<VoxelBlockType, ChunkMeshBuffers> entry in renderBuffers)
        {
            ApplyChunkSurfaceMesh(chunkRenderer, entry.Key, BuildMesh(entry.Value, $"Chunk_{chunkKey.x}_{chunkKey.y}_{entry.Key}", ShouldSmoothVisualMesh(entry.Key)));
        }

        foreach (KeyValuePair<VoxelBlockType, MeshFilter> entry in chunkRenderer.Filters)
        {
            if (renderBuffers.ContainsKey(entry.Key))
            {
                continue;
            }

            ApplyChunkSurfaceMesh(chunkRenderer, entry.Key, null);
        }

        ReplaceColliderMesh(chunkRenderer, hasColliderGeometry ? BuildMesh(colliderBuffers, $"ChunkCollider_{chunkKey.x}_{chunkKey.y}", false) : null);
    }

    private VoxelChunkRenderer GetOrCreateChunkRenderer(Vector2Int chunkKey, int minX, int minZ)
    {
        if (chunkRenderers.TryGetValue(chunkKey, out VoxelChunkRenderer existing) && existing.Root != null)
        {
            existing.Root.localPosition = GridToWorldPosition(minX, 0f, minZ);
            return existing;
        }

        EnsureChunkRoot();

        GameObject rootObject = new GameObject($"Chunk_{chunkKey.x}_{chunkKey.y}");
        rootObject.transform.SetParent(chunkRoot, false);
        rootObject.transform.localPosition = GridToWorldPosition(minX, 0f, minZ);

        VoxelChunkRenderer chunkRenderer = new VoxelChunkRenderer
        {
            Key = chunkKey,
            Root = rootObject.transform,
            Collider = rootObject.AddComponent<MeshCollider>()
        };
        chunkRenderers[chunkKey] = chunkRenderer;
        return chunkRenderer;
    }

    private void ApplyChunkSurfaceMesh(VoxelChunkRenderer chunkRenderer, VoxelBlockType type, Mesh mesh)
    {
        if (!chunkRenderer.Filters.TryGetValue(type, out MeshFilter filter))
        {
            GameObject surfaceObject = new GameObject(type.ToString());
            surfaceObject.transform.SetParent(chunkRenderer.Root, false);
            filter = surfaceObject.AddComponent<MeshFilter>();
            MeshRenderer renderer = surfaceObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GetSharedMaterial(type);
            renderer.shadowCastingMode = type == VoxelBlockType.Water || type == VoxelBlockType.Bloom
                ? ShadowCastingMode.Off
                : ShadowCastingMode.On;
            renderer.receiveShadows = type != VoxelBlockType.Water;
            chunkRenderer.Filters[type] = filter;
            chunkRenderer.Renderers[type] = renderer;
        }

        if (chunkRenderer.Meshes.TryGetValue(type, out Mesh previousMesh) && previousMesh != null)
        {
            Destroy(previousMesh);
        }

        chunkRenderer.Meshes[type] = mesh;
        filter.sharedMesh = mesh;
        filter.gameObject.SetActive(mesh != null);
    }

    private void ReplaceColliderMesh(VoxelChunkRenderer chunkRenderer, Mesh mesh)
    {
        if (chunkRenderer.ColliderMesh != null)
        {
            Destroy(chunkRenderer.ColliderMesh);
        }

        chunkRenderer.ColliderMesh = mesh;
        chunkRenderer.Collider.sharedMesh = null;
        chunkRenderer.Collider.sharedMesh = mesh;
    }

    private void DestroyChunkRenderer(Vector2Int chunkKey)
    {
        if (!chunkRenderers.TryGetValue(chunkKey, out VoxelChunkRenderer chunkRenderer))
        {
            return;
        }

        foreach (Mesh mesh in chunkRenderer.Meshes.Values)
        {
            if (mesh != null)
            {
                Destroy(mesh);
            }
        }

        if (chunkRenderer.ColliderMesh != null)
        {
            Destroy(chunkRenderer.ColliderMesh);
        }

        if (chunkRenderer.Root != null)
        {
            Destroy(chunkRenderer.Root.gameObject);
        }

        chunkRenderers.Remove(chunkKey);
    }

    private static int PositiveMod(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private static int FloorDiv(int value, int divisor)
    {
        if (value >= 0)
        {
            return value / divisor;
        }

        return -((-value + divisor - 1) / divisor);
    }

    private static Vector2Int GetChunkKey(int x, int z)
    {
        return new Vector2Int(FloorDiv(x, ChunkSize), FloorDiv(z, ChunkSize));
    }

    private bool ShouldRenderFace(VoxelBlock block, Vector3Int neighborPosition)
    {
        if (!blocks.TryGetValue(neighborPosition, out VoxelBlock neighbor))
        {
            return true;
        }

        if (block.IsSolid)
        {
            return !neighbor.IsSolid;
        }

        return !neighbor.IsSolid && neighbor.Type != block.Type;
    }

    private bool ShouldCreateColliderFace(Vector3Int neighborPosition)
    {
        return !blocks.TryGetValue(neighborPosition, out VoxelBlock neighbor) || !neighbor.IsSolid;
    }

    private void AddFace(ChunkMeshBuffers buffers, Vector3Int coordinates, VoxelBlockType type, int faceIndex, int chunkMinX, int chunkMinZ, bool doubleSided)
    {
        Vector3 scale = Vector3.Scale(GetBlockScale(type), Vector3.one * BlockSize);
        Vector3 center = new Vector3(
            (coordinates.x - chunkMinX) * BlockSize,
            coordinates.y * BlockSize,
            (coordinates.z - chunkMinZ) * BlockSize) + GetPositionOffset(type) * BlockSize;

        int vertexStart = buffers.Vertices.Count;
        for (int i = 0; i < 4; i++)
        {
            buffers.Vertices.Add(center + Vector3.Scale(FaceVertexOffsets[faceIndex, i], scale));
        }

        buffers.Triangles.Add(vertexStart + 0);
        buffers.Triangles.Add(vertexStart + 1);
        buffers.Triangles.Add(vertexStart + 2);
        buffers.Triangles.Add(vertexStart + 0);
        buffers.Triangles.Add(vertexStart + 2);
        buffers.Triangles.Add(vertexStart + 3);

        if (!doubleSided)
        {
            return;
        }

        buffers.Triangles.Add(vertexStart + 0);
        buffers.Triangles.Add(vertexStart + 2);
        buffers.Triangles.Add(vertexStart + 1);
        buffers.Triangles.Add(vertexStart + 0);
        buffers.Triangles.Add(vertexStart + 3);
        buffers.Triangles.Add(vertexStart + 2);
    }

    private static bool ShouldSmoothVisualMesh(VoxelBlockType type)
    {
        return type != VoxelBlockType.Water && type != VoxelBlockType.Bloom;
    }

    private static Mesh BuildMesh(ChunkMeshBuffers buffers, string meshName, bool smoothShading)
    {
        if (buffers.Vertices.Count == 0 || buffers.Triangles.Count == 0)
        {
            return null;
        }

        List<Vector3> vertices;
        List<int> triangles;
        if (smoothShading)
        {
            BuildWeldedGeometry(buffers, out vertices, out triangles);
        }
        else
        {
            vertices = buffers.Vertices;
            triangles = buffers.Triangles;
        }

        Mesh mesh = new Mesh
        {
            name = meshName,
            indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0, true);
        if (smoothShading)
        {
            mesh.RecalculateNormals();
        }

        mesh.RecalculateBounds();
        return mesh;
    }

    private static void BuildWeldedGeometry(ChunkMeshBuffers source, out List<Vector3> vertices, out List<int> triangles)
    {
        vertices = new List<Vector3>(source.Vertices.Count);
        triangles = new List<int>(source.Triangles.Count);
        Dictionary<VertexKey, int> lookup = new(source.Vertices.Count);

        for (int i = 0; i < source.Triangles.Count; i++)
        {
            int sourceIndex = source.Triangles[i];
            Vector3 position = source.Vertices[sourceIndex];
            VertexKey key = new VertexKey(position);
            if (!lookup.TryGetValue(key, out int weldedIndex))
            {
                weldedIndex = vertices.Count;
                vertices.Add(position);
                lookup[key] = weldedIndex;
            }

            triangles.Add(weldedIndex);
        }
    }
}
