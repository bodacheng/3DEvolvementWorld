using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class EvolvingVoxelGame
{
    [Serializable]
    private sealed class BackroomsPersistentData
    {
        public int version = 2;
        public int layoutVersion = BackroomsTopology.CurrentLayoutVersion;
        public long originChunkX;
        public long originChunkZ;
        public float localX;
        public float localY;
        public float localZ;
        public float yaw;
        public long roomTransitions;
    }

    private sealed class BackroomsChunkRuntime
    {
        public BackroomsTopology.Chunk Layout;
        public Transform Root;
        public Mesh Mesh;
    }

    private const float BackroomsRoomSize = 2.55f;
    private const float BackroomsCeilingHeight = 1.45f;
    private const float BackroomsMaximumCeilingHeight = BackroomsCeilingHeight * 1.62f;
    private const float BackroomsWallThickness = 0.08f;
    private const float BackroomsDoorWidth = 0.82f;
    private const float BackroomsDoorHeight = 1.10f;
    private const float BackroomsChunkExtent = BackroomsRoomSize * BackroomsTopology.RoomsPerChunk;
    private const int BackroomsLoadRadius = 1;
    private const int BackroomsRetainRadius = 2;
    private const int BackroomsChunkBuildsPerFrame = 2;
    private readonly Dictionary<BackroomsTopology.Key, BackroomsChunkRuntime> backroomsChunks = new();
    private readonly List<BackroomsTopology.Key> backroomsPendingChunks = new();
    private readonly List<BackroomsTopology.Key> backroomsRemovalKeys = new();
    private readonly List<Material> backroomsMaterials = new();
    private readonly List<Texture2D> backroomsTextures = new();
    private readonly List<Light> backroomsLights = new();
    private Transform backroomsRoot;
    private AudioClip backroomsHum;
    private BackroomsTopology.Key backroomsOrigin;
    private BackroomsTopology.Key backroomsLastPlayerChunk;
    private long backroomsLastRoomX;
    private long backroomsLastRoomZ;
    private long backroomsRoomTransitions;
    private bool backroomsInitialized;
    private int backroomsLayoutVersion = BackroomsTopology.CurrentLayoutVersion;
    private bool backroomsRenderSettingsCaptured;
    private AmbientMode backroomsPreviousAmbientMode;
    private Color backroomsPreviousAmbientLight;
    private float backroomsPreviousAmbientIntensity;
    private FogMode backroomsPreviousFogMode;
    private float backroomsPreviousFogStart;
    private float backroomsPreviousFogEnd;
    private float backroomsPreviousFogDensity;
    private Color backroomsPreviousFogColor;
    private float backroomsPreviousSunIntensity;
    private float backroomsPreviousFarClip;

    private bool IsBackroomsWorld => IsAlbumDreamWorld || IsBackroomsKeyword(CurrentWorldKeyword);
    private int LoadedBackroomsChunkCount => backroomsChunks.Count;
    private string BackroomsStatus => $"区块 {backroomsLastPlayerChunk}   常驻 {backroomsChunks.Count}/25   房间穿行 {backroomsRoomTransitions}";

    private void InitializeBackroomsWorld()
    {
        ResetBackroomsRuntimeState();
        backroomsOrigin = new BackroomsTopology.Key(0, 0);
        EnsureBackroomsResources();
        BackroomsTopology.Chunk entryLayout = BackroomsTopology.Generate(worldSeed, backroomsOrigin, backroomsLayoutVersion);
        float entryYaw = 0f;
        for (int direction = 0; direction < 4; direction++)
        {
            if (!entryLayout.IsOpen(0, 0, direction)) continue;
            entryYaw = direction * 90f;
            break;
        }
        MoveBackroomsPlayer(new Vector3(BackroomsRoomSize * 0.5f, 0.04f, BackroomsRoomSize * 0.5f), entryYaw);
        backroomsInitialized = true;
        ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
        RememberBackroomsPlayerRoom();
        UpdateBackroomsAtmosphere();
        Physics.SyncTransforms();
        InitializeDreamCreatures();
        InitializeDreamSceneCreation();
        MarkDirty();
    }

    private void TickBackroomsWorld()
    {
        if (!IsBackroomsWorld || playerRoot == null) return;
        if (!backroomsInitialized) InitializeBackroomsWorld();
        RebaseBackroomsOriginIfNeeded();
        BackroomsTopology.Key playerChunk = GetBackroomsPlayerChunk();
        ReconcileBackroomsChunks(playerChunk, false);
        BackroomsTopology.Key currentRoom = GetBackroomsArchitecturalRoom(playerRoot.position);
        long roomX = currentRoom.X;
        long roomZ = currentRoom.Z;
        if (roomX != backroomsLastRoomX || roomZ != backroomsLastRoomZ)
        {
            backroomsRoomTransitions++;
            backroomsLastRoomX = roomX;
            backroomsLastRoomZ = roomZ;
            MarkDirty();
        }

        if (playerRoot.position.y < -0.5f || playerRoot.position.y > BackroomsMaximumCeilingHeight + 0.1f)
            PositionPlayerAtBackroomsSpawn();
        UpdateBackroomsLocalLights();
        TickDreamCreatures(Time.deltaTime);
        TickDreamSceneCreation(Time.deltaTime);
    }

    private void PositionPlayerAtBackroomsSpawn()
    {
        if (!backroomsInitialized) { InitializeBackroomsWorld(); return; }
        // Reset is local: a long expedition is never discarded by the recovery key.
        Vector3 current = playerRoot != null ? playerRoot.position : Vector3.zero;
        int roomX = Mathf.FloorToInt(current.x / BackroomsRoomSize);
        int roomZ = Mathf.FloorToInt(current.z / BackroomsRoomSize);
        Vector3 safe = new Vector3((roomX + 0.5f) * BackroomsRoomSize, 0.04f, (roomZ + 0.5f) * BackroomsRoomSize);
        MoveBackroomsPlayer(safe, playerRoot != null ? playerRoot.eulerAngles.y : 0f);
        ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
        Physics.SyncTransforms();
        MarkDirty();
    }

    private BackroomsPersistentData CaptureBackroomsState()
    {
        if (!IsBackroomsWorld || !backroomsInitialized) return null;
        Vector3 position = playerRoot != null ? playerRoot.position : Vector3.zero;
        return new BackroomsPersistentData
        {
            layoutVersion = backroomsLayoutVersion,
            originChunkX = backroomsOrigin.X,
            originChunkZ = backroomsOrigin.Z,
            localX = position.x,
            localY = position.y,
            localZ = position.z,
            yaw = playerMover != null ? playerMover.ViewYaw : (playerRoot != null ? playerRoot.eulerAngles.y : 0f),
            roomTransitions = backroomsRoomTransitions
        };
    }

    private void RestoreBackroomsState(BackroomsPersistentData data)
    {
        if (data == null || (data.version != 1 && data.version != 2) ||
            (data.version == 2 && (data.layoutVersion < 1 || data.layoutVersion > BackroomsTopology.CurrentLayoutVersion)) ||
            !IsFiniteBackroomsPosition(data))
        {
            InitializeBackroomsWorld();
            return;
        }

        ResetBackroomsRuntimeState();
        // A generous integer margin protects arithmetic when reading a corrupt save.
        const long maxChunkAddress = long.MaxValue / 16;
        if (data.originChunkX < -maxChunkAddress || data.originChunkX > maxChunkAddress ||
            data.originChunkZ < -maxChunkAddress || data.originChunkZ > maxChunkAddress)
        {
            InitializeBackroomsWorld();
            return;
        }
        // Existing saves keep their original architecture and exact player position.
        backroomsLayoutVersion = data.version == 1 ? 1 : data.layoutVersion;
        backroomsOrigin = new BackroomsTopology.Key(data.originChunkX, data.originChunkZ);
        backroomsRoomTransitions = Math.Max(0, data.roomTransitions);
        EnsureBackroomsResources();
        MoveBackroomsPlayer(new Vector3(data.localX, Mathf.Clamp(data.localY, 0.015f, 0.55f), data.localZ), data.yaw);
        backroomsInitialized = true;
        RebaseBackroomsOriginIfNeeded();
        ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
        RememberBackroomsPlayerRoom();
        UpdateBackroomsAtmosphere();
        Physics.SyncTransforms();
    }

    private static bool IsFiniteBackroomsPosition(BackroomsPersistentData data)
    {
        return !float.IsNaN(data.localX) && !float.IsNaN(data.localY) && !float.IsNaN(data.localZ) &&
            !float.IsNaN(data.yaw) && !float.IsInfinity(data.yaw) &&
            Mathf.Abs(data.localX) < 100000f && Mathf.Abs(data.localY) < 100000f && Mathf.Abs(data.localZ) < 100000f;
    }

    private BackroomsTopology.Key GetBackroomsPlayerChunk()
    {
        Vector3 position = playerRoot != null ? playerRoot.position : Vector3.zero;
        return new BackroomsTopology.Key(backroomsOrigin.X + Mathf.FloorToInt(position.x / BackroomsChunkExtent),
            backroomsOrigin.Z + Mathf.FloorToInt(position.z / BackroomsChunkExtent));
    }

    private void RememberBackroomsPlayerRoom()
    {
        Vector3 position = playerRoot != null ? playerRoot.position : Vector3.zero;
        BackroomsTopology.Key room = GetBackroomsArchitecturalRoom(position);
        backroomsLastRoomX = room.X;
        backroomsLastRoomZ = room.Z;
    }

    private BackroomsTopology.Key GetBackroomsArchitecturalRoom(Vector3 position)
    {
        long gx = backroomsOrigin.X * BackroomsTopology.RoomsPerChunk + Mathf.FloorToInt(position.x / BackroomsRoomSize);
        long gz = backroomsOrigin.Z * BackroomsTopology.RoomsPerChunk + Mathf.FloorToInt(position.z / BackroomsRoomSize);
        var address = new BackroomsTopology.Key(BackroomsTopology.FloorDiv(gx, BackroomsTopology.RoomsPerChunk),
            BackroomsTopology.FloorDiv(gz, BackroomsTopology.RoomsPerChunk));
        if (!backroomsChunks.TryGetValue(address, out BackroomsChunkRuntime chunk)) return new BackroomsTopology.Key(gx, gz);
        int x = (int)(gx - address.X * BackroomsTopology.RoomsPerChunk);
        int z = (int)(gz - address.Z * BackroomsTopology.RoomsPerChunk);
        // In a recessed section, the physical boundary differs from the navigation
        // sector border. Resolve that side before reporting a room transition.
        Vector3 local = position - chunk.Root.position;
        float cellX = local.x / BackroomsRoomSize - x;
        float cellZ = local.z / BackroomsRoomSize - z;
        float shoulder = BackroomsTopology.WallShoulderFraction;
        if (cellZ >= shoulder && cellZ <= 1f - shoulder)
        {
            if (x > 0 && cellX < chunk.Layout.WallOffset(x, z, BackroomsTopology.West)) x--;
            else if (x + 1 < BackroomsTopology.RoomsPerChunk && cellX > 1f + chunk.Layout.WallOffset(x, z, BackroomsTopology.East)) x++;
        }
        if (cellX >= shoulder && cellX <= 1f - shoulder)
        {
            if (z > 0 && cellZ < chunk.Layout.WallOffset(x, z, BackroomsTopology.South)) z--;
            else if (z + 1 < BackroomsTopology.RoomsPerChunk && cellZ > 1f + chunk.Layout.WallOffset(x, z, BackroomsTopology.North)) z++;
        }
        int id = chunk.Layout.RoomIds[z * BackroomsTopology.RoomsPerChunk + x];
        return new BackroomsTopology.Key(address.X * BackroomsTopology.RoomsPerChunk + id % BackroomsTopology.RoomsPerChunk,
            address.Z * BackroomsTopology.RoomsPerChunk + id / BackroomsTopology.RoomsPerChunk);
    }

    private void RebaseBackroomsOriginIfNeeded()
    {
        int shiftX = Mathf.FloorToInt(playerRoot.position.x / BackroomsChunkExtent);
        int shiftZ = Mathf.FloorToInt(playerRoot.position.z / BackroomsChunkExtent);
        if (Mathf.Abs(shiftX) < 4 && Mathf.Abs(shiftZ) < 4) return;
        Vector3 shift = new Vector3(shiftX * BackroomsChunkExtent, 0f, shiftZ * BackroomsChunkExtent);
        backroomsOrigin = new BackroomsTopology.Key(backroomsOrigin.X + shiftX, backroomsOrigin.Z + shiftZ);
        foreach (BackroomsChunkRuntime chunk in backroomsChunks.Values)
        {
            // Recompute from integer addresses instead of repeatedly subtracting floats:
            // neighboring modular seams remain exact after arbitrarily many rebases.
            chunk.Root.localPosition = new Vector3((float)(chunk.Layout.Address.X - backroomsOrigin.X) * BackroomsChunkExtent, 0f,
                (float)(chunk.Layout.Address.Z - backroomsOrigin.Z) * BackroomsChunkExtent);
        }
        foreach (Light light in backroomsLights) light.transform.position -= shift;
        RebaseDreamCreatures(shift);
        MoveBackroomsPlayer(playerRoot.position - shift, playerRoot.eulerAngles.y);
        if (playerCamera != null && !playerCamera.transform.IsChildOf(playerRoot)) playerCamera.transform.position -= shift;
        Physics.SyncTransforms();
        MarkDirty();
    }

    private void MoveBackroomsPlayer(Vector3 position, float yaw)
    {
        if (playerRoot == null) return;
        bool wasEnabled = playerController != null && playerController.enabled;
        if (wasEnabled) playerController.enabled = false;
        playerRoot.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        if (wasEnabled) playerController.enabled = true;
    }

    private void ReconcileBackroomsChunks(BackroomsTopology.Key center, bool immediate)
    {
        bool moved = !center.Equals(backroomsLastPlayerChunk);
        backroomsLastPlayerChunk = center;
        backroomsRemovalKeys.Clear();
        foreach (BackroomsTopology.Key address in backroomsChunks.Keys)
            if (Math.Abs(address.X - center.X) > BackroomsRetainRadius || Math.Abs(address.Z - center.Z) > BackroomsRetainRadius)
                backroomsRemovalKeys.Add(address);
        foreach (BackroomsTopology.Key address in backroomsRemovalKeys)
        {
            ReleaseBackroomsChunk(backroomsChunks[address]);
            backroomsChunks.Remove(address);
        }

        // The player chunk is always built synchronously; adjacent chunks fill nearest-first.
        if (!backroomsChunks.ContainsKey(center)) BuildBackroomsChunk(center);
        backroomsPendingChunks.Clear();
        for (int z = -BackroomsLoadRadius; z <= BackroomsLoadRadius; z++)
        for (int x = -BackroomsLoadRadius; x <= BackroomsLoadRadius; x++)
        {
            BackroomsTopology.Key address = new BackroomsTopology.Key(center.X + x, center.Z + z);
            if (!backroomsChunks.ContainsKey(address)) backroomsPendingChunks.Add(address);
        }
        if (backroomsPendingChunks.Count == 0)
        {
            if (moved) MarkDirty();
            return;
        }
        backroomsPendingChunks.Sort((a, b) =>
            (Math.Abs(a.X - center.X) + Math.Abs(a.Z - center.Z)).CompareTo(Math.Abs(b.X - center.X) + Math.Abs(b.Z - center.Z)));
        int count = immediate ? backroomsPendingChunks.Count : Mathf.Min(BackroomsChunkBuildsPerFrame, backroomsPendingChunks.Count);
        for (int i = 0; i < count; i++) BuildBackroomsChunk(backroomsPendingChunks[i]);
        if (moved) MarkDirty();
    }

    private void BuildBackroomsChunk(BackroomsTopology.Key address)
    {
        BackroomsTopology.Chunk layout = BackroomsTopology.Generate(worldSeed, address, backroomsLayoutVersion);
        Transform root = new GameObject("Backrooms " + address).transform;
        root.SetParent(backroomsRoot, false);
        root.localPosition = new Vector3((float)(address.X - backroomsOrigin.X) * BackroomsChunkExtent, 0f,
            (float)(address.Z - backroomsOrigin.Z) * BackroomsChunkExtent);
        BackroomsMeshBuilder mesh = new BackroomsMeshBuilder(root, backroomsMaterials.Count);
        float halfExtent = BackroomsChunkExtent * 0.5f;
        mesh.Box(new Vector3(halfExtent, -0.06f, halfExtent), new Vector3(BackroomsChunkExtent, 0.12f, BackroomsChunkExtent), 1, true);
        if (backroomsLayoutVersion == 1)
            mesh.Box(new Vector3(halfExtent, BackroomsCeilingHeight + 0.04f, halfExtent), new Vector3(BackroomsChunkExtent, 0.08f, BackroomsChunkExtent), 2, true);
        for (int z = 0; z < BackroomsTopology.RoomsPerChunk; z++)
        for (int x = 0; x < BackroomsTopology.RoomsPerChunk; x++)
        {
            if (backroomsLayoutVersion >= 2)
            {
                float ceiling = BackroomsRoomCeiling(layout, x, z);
                mesh.Box(new Vector3((x + 0.5f) * BackroomsRoomSize, ceiling + 0.04f, (z + 0.5f) * BackroomsRoomSize),
                    new Vector3(BackroomsRoomSize, 0.08f, BackroomsRoomSize), 2, true);
            }
            AddBackroomsWall(mesh, layout, x, z, BackroomsTopology.North);
            AddBackroomsWall(mesh, layout, x, z, BackroomsTopology.East);
            if (z == 0) AddBackroomsWall(mesh, layout, x, z, BackroomsTopology.South);
            if (x == 0) AddBackroomsWall(mesh, layout, x, z, BackroomsTopology.West);
            AddBackroomsRoomDetails(mesh, layout, x, z);
        }
        Mesh completed = mesh.Finish();
        root.gameObject.AddComponent<MeshFilter>().sharedMesh = completed;
        MeshRenderer renderer = root.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = backroomsMaterials.ToArray();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        backroomsChunks[address] = new BackroomsChunkRuntime { Layout = layout, Root = root, Mesh = completed };
    }

    private static float BackroomsRoomCeiling(BackroomsTopology.Chunk layout, int x, int z) =>
        BackroomsCeilingHeight * layout.CeilingRatios[z * BackroomsTopology.RoomsPerChunk + x];

    private void AddBackroomsWall(BackroomsMeshBuilder mesh, BackroomsTopology.Chunk layout, int x, int z, int direction)
    {
        if (layout.IsMerged(x, z, direction)) return;
        bool vertical = direction == BackroomsTopology.East || direction == BackroomsTopology.West;
        int nx = x + BackroomsTopology.DeltaX[direction], nz = z + BackroomsTopology.DeltaZ[direction];
        bool boundary = nx < 0 || nz < 0 || nx >= BackroomsTopology.RoomsPerChunk || nz >= BackroomsTopology.RoomsPerChunk;
        float height = BackroomsRoomCeiling(layout, x, z);
        if (!boundary) height = Mathf.Max(height, BackroomsRoomCeiling(layout, nx, nz));
        Vector3 center = new Vector3((x + 0.5f) * BackroomsRoomSize, 0f, (z + 0.5f) * BackroomsRoomSize);
        Vector3 normal = new Vector3(BackroomsTopology.DeltaX[direction], 0f, BackroomsTopology.DeltaZ[direction]);
        center += normal * (BackroomsRoomSize * 0.5f);
        float thickness = boundary ? BackroomsWallThickness * 0.5f : BackroomsWallThickness;
        // At shared boundaries each chunk owns exactly its inner half-wall.
        if (boundary) center -= normal * (thickness * 0.5f);
        float offset = layout.WallOffset(x, z, direction) * BackroomsRoomSize;
        Vector3 along = vertical ? Vector3.forward : Vector3.right;
        Vector3 positiveNormal = vertical ? Vector3.right : Vector3.forward;
        float middleLength = BackroomsRoomSize;
        if (Mathf.Abs(offset) > 0.001f)
        {
            float shoulder = BackroomsRoomSize * BackroomsTopology.WallShoulderFraction;
            middleLength -= shoulder * 2f;
            for (int side = -1; side <= 1; side += 2)
            {
                AddBackroomsWallSegment(mesh, center + along * (side * (BackroomsRoomSize - shoulder) * 0.5f),
                    shoulder, height, 0f, thickness, vertical);
                AddBackroomsWallSegment(mesh, center + along * (side * middleLength * 0.5f) + positiveNormal * (offset * 0.5f),
                    Mathf.Abs(offset) + thickness, height, 0f, thickness, !vertical);
            }
            center += positiveNormal * offset;
        }
        if (!layout.IsOpen(x, z, direction))
        {
            AddBackroomsWallSegment(mesh, center, middleLength, height, 0f, thickness, vertical);
            return;
        }
        float sideLength = (middleLength - BackroomsDoorWidth) * 0.5f;
        float sideOffset = (BackroomsDoorWidth + sideLength) * 0.5f;
        AddBackroomsWallSegment(mesh, center - along * sideOffset, sideLength, height, 0f, thickness, vertical);
        AddBackroomsWallSegment(mesh, center + along * sideOffset, sideLength, height, 0f, thickness, vertical);
        AddBackroomsWallSegment(mesh, center, BackroomsDoorWidth, height - BackroomsDoorHeight, BackroomsDoorHeight, thickness, vertical);
    }

    private void AddBackroomsWallSegment(BackroomsMeshBuilder mesh, Vector3 center, float length, float height, float bottom, float thickness, bool vertical)
    {
        Vector3 size = vertical ? new Vector3(thickness, height, length) : new Vector3(length, height, thickness);
        mesh.Box(center + Vector3.up * (bottom + height * 0.5f), size, 0, true);
        if (bottom > 0f) return;
        Vector3 trimSize = vertical ? new Vector3(thickness + 0.012f, 0.045f, length) : new Vector3(length, 0.045f, thickness + 0.012f);
        mesh.Box(center + Vector3.up * 0.0225f, trimSize, 3, false);
    }

    private void AddBackroomsRoomDetails(BackroomsMeshBuilder mesh, BackroomsTopology.Chunk layout, int x, int z)
    {
        BackroomsTopology.Key address = layout.Address;
        float ceiling = BackroomsRoomCeiling(layout, x, z);
        long globalX = address.X * BackroomsTopology.RoomsPerChunk + x;
        long globalZ = address.Z * BackroomsTopology.RoomsPerChunk + z;
        ulong variation = BackroomsTopology.Hash(worldSeed, globalX, globalZ, 231);
        Vector3 center = new Vector3((x + 0.5f) * BackroomsRoomSize, 0f, (z + 0.5f) * BackroomsRoomSize);
        bool rotate = (variation & 1) != 0;
        Vector3 lampSize = rotate ? new Vector3(0.24f, 0.025f, 0.76f) : new Vector3(0.76f, 0.025f, 0.24f);
        mesh.Box(center + Vector3.up * (ceiling - 0.025f), lampSize + new Vector3(0.035f, 0.02f, 0.035f), 3, false);
        mesh.Box(center + Vector3.up * (ceiling - 0.051f), lampSize, variation % 11 == 0 ? 5 : 4, false);

        // Fine ceiling joints and wall-adjacent details never invade the central
        // door-to-door cross, preserving an 0.82 m passage through every room.
        for (int i = 1; i < 4; i++)
        {
            float offset = -BackroomsRoomSize * 0.5f + i * BackroomsRoomSize * 0.25f;
            mesh.Box(center + new Vector3(offset, ceiling - 0.006f, 0f), new Vector3(0.009f, 0.012f, BackroomsRoomSize), 3, false);
            mesh.Box(center + new Vector3(0f, ceiling - 0.006f, offset), new Vector3(BackroomsRoomSize, 0.012f, 0.009f), 3, false);
        }
        if (variation % 4 == 0)
        {
            float side = (variation & 4) == 0 ? -0.87f : 0.87f;
            mesh.Box(center + new Vector3(side, ceiling * 0.5f, -0.87f), new Vector3(0.18f, ceiling, 0.18f), 0, true);
        }
        if (variation % 3 == 0)
        {
            Vector3 vent = center + new Vector3(0.83f, ceiling - 0.012f, 0.83f);
            mesh.Box(vent, new Vector3(0.29f, 0.014f, 0.21f), 5, false);
            for (int i = -2; i <= 2; i++)
                mesh.Box(vent + new Vector3(i * 0.046f, -0.009f, 0f), new Vector3(0.012f, 0.008f, 0.19f), 3, false);
        }
        if (variation % 5 == 0)
            mesh.Box(center + new Vector3(-0.83f, 0.0015f, 0.81f), new Vector3(0.48f, 0.003f, 0.36f), 5, false);
        AddAlbumDreamRoomDetails(mesh, address, x, z);
    }

    private void EnsureBackroomsResources()
    {
        backroomsRoot = new GameObject("Streamed Backrooms").transform;
        backroomsRoot.SetParent(worldRoot != null ? worldRoot : transform, false);
        Texture2D wallpaper = CreateBackroomsTexture(0);
        Texture2D carpet = CreateBackroomsTexture(1);
        Texture2D ceiling = CreateBackroomsTexture(2);
        backroomsMaterials.Add(CreateBackroomsMaterial("Aged patterned wallpaper", new Color(0.78f, 0.70f, 0.36f), wallpaper));
        backroomsMaterials.Add(CreateBackroomsMaterial("Worn woven carpet", new Color(0.41f, 0.36f, 0.18f), carpet));
        backroomsMaterials.Add(CreateBackroomsMaterial("Acoustic ceiling", new Color(0.75f, 0.73f, 0.57f), ceiling));
        backroomsMaterials.Add(CreateBackroomsMaterial("Skirting and ceiling grid", new Color(0.34f, 0.31f, 0.21f), null));
        Material lamp = CreateBackroomsMaterial("Fluorescent diffuser", new Color(0.94f, 0.95f, 0.73f), null);
        lamp.EnableKeyword("_EMISSION");
        lamp.SetColor("_EmissionColor", new Color(0.91f, 0.95f, 0.66f) * 1.5f);
        backroomsMaterials.Add(lamp);
        backroomsMaterials.Add(CreateBackroomsMaterial("Damp stains and unlit fittings", new Color(0.24f, 0.24f, 0.14f), carpet));
        for (int i = 0; i < 5; i++)
        {
            Light light = new GameObject("Local fluorescent " + i).AddComponent<Light>();
            light.transform.SetParent(backroomsRoot, false);
            light.type = LightType.Point;
            light.range = 2.7f;
            light.color = new Color(1f, 0.95f, 0.65f);
            light.intensity = 0.65f;
            light.shadows = LightShadows.None;
            backroomsLights.Add(light);
        }

        const int sampleRate = 22050;
        float[] samples = new float[sampleRate * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            float time = (float)i / sampleRate;
            samples[i] = (Mathf.Sin(time * 60f * Mathf.PI * 2f) * 0.62f +
                Mathf.Sin(time * 120f * Mathf.PI * 2f) * 0.25f + Mathf.Sin(time * 180f * Mathf.PI * 2f) * 0.13f) * 0.035f;
        }
        backroomsHum = AudioClip.Create("Fluorescent electrical hum", samples.Length, 1, sampleRate, false);
        backroomsHum.SetData(samples, 0);
        AudioSource hum = backroomsRoot.gameObject.AddComponent<AudioSource>();
        hum.clip = backroomsHum;
        hum.loop = true;
        hum.spatialBlend = 0f;
        hum.volume = 0.3f;
        hum.Play();
        ApplyAlbumDreamPalette();
    }

    private Texture2D CreateBackroomsTexture(int style)
    {
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGB24, true);
        texture.name = "Backrooms procedural surface " + style;
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Bilinear;
        texture.anisoLevel = 4;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float grain = (BackroomsTopology.Hash(619, x, y, style) & 255) / 255f;
            float value;
            if (style == 0)
            {
                float diamond = Mathf.Abs(x % 32 - 16) / 16f + Mathf.Abs(y % 32 - 16) / 16f;
                float motif = Mathf.Abs(diamond - 0.68f) < 0.065f ? 0.16f : 0f;
                float seam = x % 64 < 1 ? 0.05f : 0f;
                value = 0.89f + grain * 0.10f - motif - seam;
            }
            else if (style == 1)
            {
                value = 0.72f + grain * 0.26f - ((x + y) % 4 == 0 ? 0.06f : 0f);
            }
            else value = 0.88f + grain * 0.11f - (grain < 0.06f ? 0.18f : 0f);
            pixels[y * size + x] = new Color(value, value, value, 1f);
        }
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        backroomsTextures.Add(texture);
        return texture;
    }

    private Material CreateBackroomsMaterial(string name, Color color, Texture2D texture)
    {
        // Share the retained Resources shader templates with outdoor geometry.
        // Lamps enable _EMISSION afterward; the emissive template retains that
        // variant in packaged players even though this starts as an opaque copy.
        Material material = CreateLitMaterial(color, 0.06f, false);
        material.name = name;
        if (texture != null)
        {
            material.mainTexture = texture;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        }
        return material;
    }

    private void UpdateBackroomsLocalLights()
    {
        if (!backroomsChunks.TryGetValue(GetBackroomsPlayerChunk(), out BackroomsChunkRuntime chunk)) return;
        Vector3 relative = playerRoot.position - chunk.Root.position;
        int roomX = Mathf.Clamp(Mathf.FloorToInt(relative.x / BackroomsRoomSize), 0, BackroomsTopology.RoomsPerChunk - 1);
        int roomZ = Mathf.Clamp(Mathf.FloorToInt(relative.z / BackroomsRoomSize), 0, BackroomsTopology.RoomsPerChunk - 1);
        Vector3 roomCenter = chunk.Root.position + new Vector3((roomX + 0.5f) * BackroomsRoomSize,
            BackroomsRoomCeiling(chunk.Layout, roomX, roomZ) - 0.14f, (roomZ + 0.5f) * BackroomsRoomSize);
        for (int i = 0; i < backroomsLights.Count; i++)
        {
            Light light = backroomsLights[i];
            light.enabled = i == 0 || chunk.Layout.IsOpen(roomX, roomZ, i - 1);
            Vector3 lightPosition = roomCenter;
            if (i > 0)
            {
                int direction = i - 1;
                int nx = roomX + BackroomsTopology.DeltaX[direction], nz = roomZ + BackroomsTopology.DeltaZ[direction];
                lightPosition += new Vector3(BackroomsTopology.DeltaX[direction], 0f, BackroomsTopology.DeltaZ[direction]) * BackroomsRoomSize;
                int n = BackroomsTopology.RoomsPerChunk;
                var neighborAddress = new BackroomsTopology.Key(chunk.Layout.Address.X + BackroomsTopology.FloorDiv(nx, n),
                    chunk.Layout.Address.Z + BackroomsTopology.FloorDiv(nz, n));
                if (backroomsChunks.TryGetValue(neighborAddress, out BackroomsChunkRuntime neighbor))
                    lightPosition.y = BackroomsRoomCeiling(neighbor.Layout, (nx + n) % n, (nz + n) % n) - 0.14f;
            }
            light.transform.position = lightPosition;
            // Slow, small ballast drift avoids rapid flashing while keeping an unsettled tone.
            light.intensity = 0.62f + Mathf.Sin(worldAge * 0.63f + i * 1.79f) * 0.035f;
        }
        UpdateAlbumDreamLocalLights();
    }

    private void UpdateBackroomsAtmosphere()
    {
        if (!IsBackroomsWorld) return;
        if (!backroomsRenderSettingsCaptured)
        {
            backroomsPreviousAmbientMode = RenderSettings.ambientMode;
            backroomsPreviousAmbientLight = RenderSettings.ambientLight;
            backroomsPreviousAmbientIntensity = RenderSettings.ambientIntensity;
            backroomsPreviousFogMode = RenderSettings.fogMode;
            backroomsPreviousFogStart = RenderSettings.fogStartDistance;
            backroomsPreviousFogEnd = RenderSettings.fogEndDistance;
            backroomsPreviousFogDensity = RenderSettings.fogDensity;
            backroomsPreviousFogColor = RenderSettings.fogColor;
            backroomsPreviousSunIntensity = sun != null ? sun.intensity : 1.7f;
            backroomsPreviousFarClip = playerCamera != null ? playerCamera.farClipPlane : 420f;
            backroomsRenderSettingsCaptured = true;
        }
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.42f, 0.40f, 0.26f);
        RenderSettings.ambientIntensity = 0.7f;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogStartDistance = 3.5f;
        RenderSettings.fogEndDistance = 13f;
        RenderSettings.fogColor = new Color(0.12f, 0.115f, 0.06f);
        if (sun != null) sun.intensity = 0f;
        if (playerCamera != null)
        {
            playerCamera.backgroundColor = RenderSettings.fogColor;
            playerCamera.farClipPlane = 40f;
        }
        UpdateBackroomsLocalLights();
        UpdateAlbumDreamAtmosphere();
    }

    private void ResetBackroomsRuntimeState()
    {
        ResetDreamSceneCreation();
        ResetDreamCreatures();
        foreach (BackroomsChunkRuntime chunk in backroomsChunks.Values) ReleaseBackroomsChunk(chunk);
        backroomsChunks.Clear();
        backroomsPendingChunks.Clear();
        backroomsRemovalKeys.Clear();
        backroomsLights.Clear();
        if (backroomsRoot != null)
        {
            backroomsRoot.gameObject.SetActive(false);
            Destroy(backroomsRoot.gameObject);
            backroomsRoot = null;
        }
        foreach (Material material in backroomsMaterials) if (material != null) Destroy(material);
        foreach (Texture2D texture in backroomsTextures) if (texture != null) Destroy(texture);
        backroomsMaterials.Clear();
        backroomsTextures.Clear();
        if (backroomsHum != null) Destroy(backroomsHum);
        backroomsHum = null;
        backroomsInitialized = false;
        backroomsLayoutVersion = BackroomsTopology.CurrentLayoutVersion;
        backroomsOrigin = new BackroomsTopology.Key(0, 0);
        backroomsLastPlayerChunk = new BackroomsTopology.Key(0, 0);
        backroomsRoomTransitions = 0;
        if (!backroomsRenderSettingsCaptured) return;
        RenderSettings.ambientMode = backroomsPreviousAmbientMode;
        RenderSettings.ambientLight = backroomsPreviousAmbientLight;
        RenderSettings.ambientIntensity = backroomsPreviousAmbientIntensity;
        RenderSettings.fogMode = backroomsPreviousFogMode;
        RenderSettings.fogStartDistance = backroomsPreviousFogStart;
        RenderSettings.fogEndDistance = backroomsPreviousFogEnd;
        RenderSettings.fogDensity = backroomsPreviousFogDensity;
        RenderSettings.fogColor = backroomsPreviousFogColor;
        if (sun != null) sun.intensity = backroomsPreviousSunIntensity;
        if (playerCamera != null) playerCamera.farClipPlane = backroomsPreviousFarClip;
        backroomsRenderSettingsCaptured = false;
    }

    private void ReleaseBackroomsChunk(BackroomsChunkRuntime chunk)
    {
        if (chunk.Root != null)
        {
            chunk.Root.gameObject.SetActive(false);
            Destroy(chunk.Root.gameObject);
        }
        if (chunk.Mesh != null) Destroy(chunk.Mesh);
    }

    // One mesh per chunk, one submesh per shared surface material; architecture uses
    // exact box colliders so visual door openings and collision openings coincide.
    private sealed class BackroomsMeshBuilder
    {
        private readonly Transform root;
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector3> normals = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int>[] triangles;

        public BackroomsMeshBuilder(Transform parent, int materialCount)
        {
            root = parent;
            triangles = new List<int>[materialCount];
            for (int i = 0; i < materialCount; i++) triangles[i] = new List<int>();
        }

        public void Box(Vector3 center, Vector3 size, int material, bool collidable)
        {
            Vector3 min = center - size * 0.5f;
            Vector3 max = center + size * 0.5f;
            Quad(new Vector3(min.x, min.y, min.z), new Vector3(min.x, max.y, min.z), new Vector3(max.x, max.y, min.z), new Vector3(max.x, min.y, min.z), Vector3.back, size.x, size.y, material);
            Quad(new Vector3(max.x, min.y, max.z), new Vector3(max.x, max.y, max.z), new Vector3(min.x, max.y, max.z), new Vector3(min.x, min.y, max.z), Vector3.forward, size.x, size.y, material);
            Quad(new Vector3(min.x, min.y, max.z), new Vector3(min.x, max.y, max.z), new Vector3(min.x, max.y, min.z), new Vector3(min.x, min.y, min.z), Vector3.left, size.z, size.y, material);
            Quad(new Vector3(max.x, min.y, min.z), new Vector3(max.x, max.y, min.z), new Vector3(max.x, max.y, max.z), new Vector3(max.x, min.y, max.z), Vector3.right, size.z, size.y, material);
            Quad(new Vector3(min.x, max.y, min.z), new Vector3(min.x, max.y, max.z), new Vector3(max.x, max.y, max.z), new Vector3(max.x, max.y, min.z), Vector3.up, size.x, size.z, material);
            Quad(new Vector3(min.x, min.y, max.z), new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z), new Vector3(max.x, min.y, max.z), Vector3.down, size.x, size.z, material);
            if (!collidable) return;
            BoxCollider collider = root.gameObject.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, float width, float height, int material)
        {
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int i = 0; i < 4; i++) normals.Add(normal);
            const float textureRepeatsPerMeter = 1.6f;
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, height * textureRepeatsPerMeter));
            uvs.Add(new Vector2(width * textureRepeatsPerMeter, height * textureRepeatsPerMeter));
            uvs.Add(new Vector2(width * textureRepeatsPerMeter, 0f));
            triangles[material].Add(start); triangles[material].Add(start + 1); triangles[material].Add(start + 2);
            triangles[material].Add(start); triangles[material].Add(start + 2); triangles[material].Add(start + 3);
        }

        public Mesh Finish()
        {
            Mesh mesh = new Mesh { name = root.name + " architecture", indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i, false);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
