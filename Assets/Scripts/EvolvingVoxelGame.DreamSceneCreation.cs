using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class EvolvingVoxelGame
{
    [Serializable]
    private sealed class DreamScenePlacement
    {
        public long x, z;
        public DreamSceneGenome program;
    }

    [Serializable]
    private sealed class DreamSceneCreationData
    {
        public int version = 1;
        public int generation;
        public int trials;
        public int accepted;
        public int rejected;
        public int nextId = 1;
        public bool paused;
        public List<DreamSceneGenome> archive = new();
        public List<DreamScenePlacement> placements = new();
        public bool hasCheckpoint;
        public List<DreamSceneGenome> previousArchive = new();
        public List<DreamScenePlacement> previousPlacements = new();
        public int previousGeneration;
        public int previousAccepted;
    }

    private sealed class DreamSceneRuntime
    {
        public BackroomsTopology.Key address;
        public DreamSceneGenome program;
        public Transform root;
        public Mesh mesh;
        public Texture2D texture;
        public Material material;
        public int geometrySignature;
        public int textureSignature;
    }

    private const int DreamSceneArchiveLimit = 12;
    private const int DreamSceneInstanceLimit = 25;
    private const float DreamSceneCreationInterval = 15f;
    private const float DreamSceneReplacementDistance = 3.5f;
    private readonly Dictionary<BackroomsTopology.Key, DreamSceneRuntime> dreamSceneInstances = new();
    private readonly List<BackroomsTopology.Key> dreamSceneDeadKeys = new();
    private DreamSceneCreationData dreamSceneCreation;
    private float dreamSceneCreationClock;
    private float dreamSceneReconcileClock;

    private bool DreamSceneCreationPaused
    {
        get => dreamSceneCreation != null && dreamSceneCreation.paused;
        set { if (dreamSceneCreation == null) return; dreamSceneCreation.paused = value; MarkDirty(); }
    }

    private string DreamSceneCreationStatus => dreamSceneCreation == null ? "场景创作准备中" :
        $"场景创作 {(dreamSceneCreation.paused ? "已暂停" : "进行中")} · 第 {dreamSceneCreation.generation} 代 · " +
        $"新结构 {dreamSceneCreation.accepted} / 尝试 {dreamSceneCreation.trials} · 展示 {dreamSceneInstances.Count}";

    private AlbumDreamProfile DreamScenePhotoRecipe => IsAlbumDreamWorld ? keywordProfile.albumDream : null;

    private void InitializeDreamSceneCreation()
    {
        ResetDreamSceneCreation();
        if (!IsBackroomsWorld || backroomsChunks.Count == 0) return;
        dreamSceneCreation = NewDreamSceneCreationData();
        ReconcileDreamSceneInstances();
    }

    private DreamSceneCreationData NewDreamSceneCreationData()
    {
        var data = new DreamSceneCreationData();
        for (int attempt = 0; attempt < 24 && data.archive.Count < 4; attempt++)
        {
            int seed = unchecked((int)BackroomsTopology.Hash(worldSeed, attempt, 0, 1861));
            DreamSceneGenome candidate = DreamSceneProgram.Create(DreamScenePhotoRecipe, seed, data.nextId);
            if (!DreamSceneProgram.TryCompile(candidate, DreamScenePhotoRecipe, out _)) continue;
            data.archive.Add(candidate);
            data.nextId++;
        }
        return data;
    }

    private void TickDreamSceneCreation(float dt)
    {
        if (!IsBackroomsWorld || !backroomsInitialized) return;
        if (dreamSceneCreation == null) InitializeDreamSceneCreation();
        if (dreamSceneCreation == null) return;
        dt = float.IsNaN(dt) || float.IsInfinity(dt) ? 0f : Mathf.Clamp(dt, 0f, .25f);
        dreamSceneReconcileClock += dt;
        if (dreamSceneReconcileClock >= .25f)
        {
            dreamSceneReconcileClock = 0f;
            ReconcileDreamSceneInstances();
        }
        if (dreamSceneCreation.paused) return;
        dreamSceneCreationClock += dt;
        if (dreamSceneCreationClock < DreamSceneCreationInterval) return;
        dreamSceneCreationClock = 0f;
        TryCreateDreamSceneContent();
    }

    private bool TryCreateDreamSceneContent()
    {
        if (dreamSceneCreation == null || dreamSceneCreation.paused || dreamSceneCreation.archive.Count == 0) return false;
        DreamSceneRuntime target = FindDreamSceneReplacement();
        // An accepted program must be shown immediately in a safe loaded room;
        // do not report an invisible archive-only success.
        if (target == null) return false;
        dreamSceneCreation.trials = Math.Min(1000000000, dreamSceneCreation.trials + 1);
        int seed = unchecked((int)BackroomsTopology.Hash(worldSeed, dreamSceneCreation.trials, dreamSceneCreation.generation, 1871));
        int parentIndex = (int)(BackroomsTopology.Hash(seed, 0, 0, 1873) % (uint)dreamSceneCreation.archive.Count);
        int generation = Math.Min(1000000000, dreamSceneCreation.generation + 1);
        int id = dreamSceneCreation.nextId;
        DreamSceneGenome candidate = DreamSceneProgram.Mutate(dreamSceneCreation.archive[parentIndex], DreamScenePhotoRecipe, seed, id, generation);
        if (!DreamSceneProgram.TryCompile(candidate, DreamScenePhotoRecipe, out DreamSceneCompilation compiled) || !IsNovelDreamScene(compiled))
        {
            dreamSceneCreation.rejected = Math.Min(1000000000, dreamSceneCreation.rejected + 1);
            MarkDirty();
            return false;
        }
        dreamSceneCreation.previousArchive = CloneDreamSceneArchive(dreamSceneCreation.archive);
        dreamSceneCreation.previousPlacements = CaptureDreamScenePlacements();
        dreamSceneCreation.previousGeneration = dreamSceneCreation.generation;
        dreamSceneCreation.previousAccepted = dreamSceneCreation.accepted;
        dreamSceneCreation.hasCheckpoint = true;
        dreamSceneCreation.archive.Add(candidate);
        while (dreamSceneCreation.archive.Count > DreamSceneArchiveLimit) dreamSceneCreation.archive.RemoveAt(0);
        dreamSceneCreation.generation = generation;
        dreamSceneCreation.accepted = Math.Min(1000000000, dreamSceneCreation.accepted + 1);
        dreamSceneCreation.nextId = id >= 2000000000 ? 1 : id + 1;
        BackroomsTopology.Key address = target.address;
        ReleaseDreamSceneInstance(target);
        dreamSceneInstances.Remove(address);
        BuildDreamSceneInstance(address, candidate, compiled);
        dreamSceneCreation.placements = CaptureDreamScenePlacements();
        MarkDirty();
        return true;
    }

    private bool IsNovelDreamScene(DreamSceneCompilation candidate)
    {
        foreach (DreamSceneGenome program in dreamSceneCreation.archive)
        {
            if (!DreamSceneProgram.TryCompile(program, DreamScenePhotoRecipe, out DreamSceneCompilation existing)) continue;
            if (candidate.geometrySignature == existing.geometrySignature || candidate.textureSignature == existing.textureSignature) return false;
        }
        return true;
    }

    private DreamSceneRuntime FindDreamSceneReplacement()
    {
        DreamSceneRuntime selected = null;
        DreamSceneRuntime alternate = null;
        bool selectedNearby = false;
        float nearest = float.PositiveInfinity;
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
        {
            if (instance.root == null || !backroomsChunks.ContainsKey(instance.address)) continue;
            float distance = playerRoot == null ? 16f : (instance.root.position - playerRoot.position).sqrMagnitude;
            if (distance < DreamSceneReplacementDistance * DreamSceneReplacementDistance) continue;
            bool nearby = distance <= 81f;
            if (alternate == null || instance.program.generation < alternate.program.generation) alternate = instance;
            // Prefer rooms the player can encounter soon, then rotate through
            // their oldest structures rather than rewriting one corner forever.
            if (selected == null || (nearby && !selectedNearby) || (nearby == selectedNearby &&
                (instance.program.generation < selected.program.generation ||
                (instance.program.generation == selected.program.generation && distance < nearest))))
            {
                nearest = distance;
                selectedNearby = nearby;
                selected = instance;
            }
        }
        // A location with only one nearby showcase still shares new work with
        // another loaded room instead of immediately replacing its last result.
        if (selected != null && alternate != null && selected.program.generation == dreamSceneCreation.generation &&
            alternate.program.generation < selected.program.generation) selected = alternate;
        return selected;
    }

    private void ReconcileDreamSceneInstances()
    {
        if (dreamSceneCreation == null || dreamSceneCreation.archive.Count == 0) return;
        bool changed = false;
        dreamSceneDeadKeys.Clear();
        foreach (var pair in dreamSceneInstances)
            if (pair.Value.root == null || !backroomsChunks.ContainsKey(pair.Key)) dreamSceneDeadKeys.Add(pair.Key);
        foreach (BackroomsTopology.Key key in dreamSceneDeadKeys)
        {
            ReleaseDreamSceneInstance(dreamSceneInstances[key]);
            dreamSceneInstances.Remove(key);
            changed = true;
        }
        foreach (BackroomsTopology.Key address in backroomsChunks.Keys)
        {
            if (dreamSceneInstances.Count >= DreamSceneInstanceLimit) break;
            if (dreamSceneInstances.ContainsKey(address)) continue;
            DreamSceneGenome program = FindSavedDreamSceneProgram(address);
            if (program == null)
            {
                int index = (int)(BackroomsTopology.Hash(worldSeed, address.X, address.Z, 1877) % (uint)dreamSceneCreation.archive.Count);
                program = dreamSceneCreation.archive[index];
            }
            if (DreamSceneProgram.TryCompile(program, DreamScenePhotoRecipe, out DreamSceneCompilation compiled))
            {
                BuildDreamSceneInstance(address, program, compiled);
                changed = true;
            }
        }
        if (changed) dreamSceneCreation.placements = CaptureDreamScenePlacements();
    }

    private DreamSceneGenome FindSavedDreamSceneProgram(BackroomsTopology.Key address)
    {
        foreach (DreamScenePlacement placement in dreamSceneCreation.placements)
            if (placement.x == address.X && placement.z == address.Z) return placement.program;
        return null;
    }

    private Vector3 DreamSceneLocalPosition(BackroomsTopology.Key address)
    {
        ulong placement = BackroomsTopology.Hash(worldSeed, address.X, address.Z, 1879);
        int room = (int)(placement % 16);
        int x = room % BackroomsTopology.RoomsPerChunk;
        int z = room / BackroomsTopology.RoomsPerChunk;
        // The opposite corner to the existing memory frame also avoids the old
        // floor ribs. All vertices remain >= .655m from the room's central axes,
        // clear of the .82m door-to-door cross and its wall/door clearance.
        long globalX = address.X * BackroomsTopology.RoomsPerChunk + x;
        long globalZ = address.Z * BackroomsTopology.RoomsPerChunk + z;
        int signature = DreamScenePhotoRecipe == null ? 0 : DreamScenePhotoRecipe.signature;
        ulong corner = BackroomsTopology.Hash(worldSeed ^ signature, globalX, globalZ, 727);
        float side = (corner & 1) == 0 ? -1f : 1f;
        float rear = (corner & 2) == 0 ? -1f : 1f;
        return new Vector3((x + .5f) * BackroomsRoomSize + side * .88f, 0f,
            (z + .5f) * BackroomsRoomSize - rear * .88f);
    }

    private void BuildDreamSceneInstance(BackroomsTopology.Key address, DreamSceneGenome program, DreamSceneCompilation compiled)
    {
        if (!backroomsChunks.TryGetValue(address, out BackroomsChunkRuntime chunk) || chunk.Root == null ||
            dreamSceneInstances.Count >= DreamSceneInstanceLimit) return;
        Transform root = new GameObject($"Created room structure {program.id} · generation {program.generation}").transform;
        root.SetParent(chunk.Root, false);
        root.localPosition = DreamSceneLocalPosition(address);
        Mesh mesh = new Mesh { name = "Compiled dream scene program " + program.id };
        mesh.SetVertices(compiled.vertices);
        mesh.SetUVs(0, compiled.uv);
        mesh.SetTriangles(compiled.triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        Texture2D texture = new Texture2D(DreamSceneProgram.TextureSize, DreamSceneProgram.TextureSize, TextureFormat.RGB24, true)
        { name = "Created dream pigment " + program.id, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        texture.SetPixels32(compiled.pixels);
        texture.Apply(true, false);
        Material material = new Material(WorldAssets.GetLitTemplate());
        material.name = "Compiled dream material " + program.id;
        material.color = Color.white;
        material.mainTexture = texture;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .24f);
        root.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = root.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        dreamSceneInstances[address] = new DreamSceneRuntime { address = address, program = DreamSceneProgram.Clone(program), root = root,
            mesh = mesh, texture = texture, material = material, geometrySignature = compiled.geometrySignature, textureSignature = compiled.textureSignature };
    }

    private static List<DreamSceneGenome> CloneDreamSceneArchive(List<DreamSceneGenome> source)
    {
        var result = new List<DreamSceneGenome>();
        if (source == null) return result;
        int inspected = 0;
        foreach (DreamSceneGenome program in source)
        {
            if (++inspected > DreamSceneArchiveLimit * 2) break;
            DreamSceneGenome clone = DreamSceneProgram.Clone(program);
            if (clone != null) result.Add(clone);
            if (result.Count >= DreamSceneArchiveLimit) break;
        }
        return result;
    }

    private List<DreamScenePlacement> CaptureDreamScenePlacements()
    {
        var result = new List<DreamScenePlacement>();
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
            if (instance.root != null && backroomsChunks.ContainsKey(instance.address))
                result.Add(new DreamScenePlacement { x = instance.address.X, z = instance.address.Z, program = DreamSceneProgram.Clone(instance.program) });
        result.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
        return result;
    }

    private DreamSceneCreationData CaptureDreamSceneCreation()
    {
        if (dreamSceneCreation == null) return null;
        // Live state has already passed the compiler. Saving copies the bounded
        // recipes; it does not regenerate dozens of textures on the game thread.
        var result = new DreamSceneCreationData
        {
            generation = dreamSceneCreation.generation, trials = dreamSceneCreation.trials,
            accepted = dreamSceneCreation.accepted, rejected = dreamSceneCreation.rejected,
            nextId = dreamSceneCreation.nextId, paused = dreamSceneCreation.paused,
            archive = CloneDreamSceneArchive(dreamSceneCreation.archive), placements = CaptureDreamScenePlacements(),
            hasCheckpoint = dreamSceneCreation.hasCheckpoint, previousArchive = CloneDreamSceneArchive(dreamSceneCreation.previousArchive),
            previousGeneration = dreamSceneCreation.previousGeneration, previousAccepted = dreamSceneCreation.previousAccepted
        };
        foreach (DreamScenePlacement placement in dreamSceneCreation.previousPlacements)
        {
            result.previousPlacements.Add(new DreamScenePlacement { x = placement.x, z = placement.z, program = DreamSceneProgram.Clone(placement.program) });
            if (result.previousPlacements.Count >= DreamSceneInstanceLimit) break;
        }
        return result;
    }

    private DreamSceneCreationData SanitizeDreamSceneCreation(DreamSceneCreationData source)
    {
        if (source == null || source.version != 1) return NewDreamSceneCreationData();
        var result = new DreamSceneCreationData
        {
            generation = Mathf.Clamp(source.generation, 0, 1000000000), trials = Mathf.Clamp(source.trials, 0, 1000000000),
            accepted = Mathf.Clamp(source.accepted, 0, 1000000000), rejected = Mathf.Clamp(source.rejected, 0, 1000000000),
            nextId = Mathf.Clamp(source.nextId, 1, 2000000000), paused = source.paused,
            archive = CloneDreamSceneArchive(source.archive), placements = SanitizeDreamScenePlacements(source.placements),
            hasCheckpoint = source.hasCheckpoint, previousArchive = CloneDreamSceneArchive(source.previousArchive),
            previousPlacements = SanitizeDreamScenePlacements(source.previousPlacements),
            previousGeneration = Mathf.Clamp(source.previousGeneration, 0, 1000000000), previousAccepted = Mathf.Clamp(source.previousAccepted, 0, 1000000000)
        };
        result.archive.RemoveAll(program => !DreamSceneProgram.TryCompile(program, DreamScenePhotoRecipe, out _));
        result.previousArchive.RemoveAll(program => !DreamSceneProgram.TryCompile(program, DreamScenePhotoRecipe, out _));
        if (result.archive.Count == 0) result.archive = NewDreamSceneCreationData().archive;
        result.hasCheckpoint &= result.previousArchive.Count > 0;
        return result;
    }

    private List<DreamScenePlacement> SanitizeDreamScenePlacements(List<DreamScenePlacement> source)
    {
        var result = new List<DreamScenePlacement>();
        if (source == null) return result;
        var seen = new HashSet<BackroomsTopology.Key>();
        int inspected = 0;
        foreach (DreamScenePlacement placement in source)
        {
            if (++inspected > DreamSceneInstanceLimit * 2) break;
            if (placement == null || placement.x < -1000000000000L || placement.x > 1000000000000L ||
                placement.z < -1000000000000L || placement.z > 1000000000000L) continue;
            var key = new BackroomsTopology.Key(placement.x, placement.z);
            if (!seen.Add(key) || !DreamSceneProgram.TryCompile(placement.program, DreamScenePhotoRecipe, out _)) continue;
            result.Add(new DreamScenePlacement { x = placement.x, z = placement.z, program = DreamSceneProgram.Clone(placement.program) });
            if (result.Count >= DreamSceneInstanceLimit) break;
        }
        return result;
    }

    private void RestoreDreamSceneCreation(DreamSceneCreationData data)
    {
        ResetDreamSceneCreation();
        if (!IsBackroomsWorld) return;
        dreamSceneCreation = SanitizeDreamSceneCreation(data);
        ReconcileDreamSceneInstances();
    }

    private bool RollbackDreamSceneCreation()
    {
        if (dreamSceneCreation == null || !dreamSceneCreation.hasCheckpoint || dreamSceneCreation.previousArchive.Count == 0) return false;
        // Rollback is explicit, but still defer any replacement close to the
        // observer; those instances retain their recorded program until streamed.
        dreamSceneCreation.archive = CloneDreamSceneArchive(dreamSceneCreation.previousArchive);
        dreamSceneCreation.generation = dreamSceneCreation.previousGeneration;
        dreamSceneCreation.accepted = dreamSceneCreation.previousAccepted;
        dreamSceneCreation.placements = SanitizeDreamScenePlacements(dreamSceneCreation.previousPlacements);
        dreamSceneCreation.hasCheckpoint = false;
        dreamSceneCreation.paused = true;
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values)
        {
            if (instance.root == null) continue;
            if (playerRoot != null && (instance.root.position - playerRoot.position).sqrMagnitude < DreamSceneReplacementDistance * DreamSceneReplacementDistance) continue;
            DreamSceneGenome previous = FindSavedDreamSceneProgram(instance.address);
            if (previous == null || !DreamSceneProgram.TryCompile(previous, DreamScenePhotoRecipe, out DreamSceneCompilation compiled)) continue;
            // Rebuild after enumeration to avoid modifying the dictionary here.
            ReleaseDreamSceneInstance(instance);
        }
        dreamSceneDeadKeys.Clear();
        foreach (var pair in dreamSceneInstances) if (pair.Value.root == null) dreamSceneDeadKeys.Add(pair.Key);
        foreach (BackroomsTopology.Key key in dreamSceneDeadKeys) dreamSceneInstances.Remove(key);
        ReconcileDreamSceneInstances();
        MarkDirty();
        return true;
    }

    private void ReleaseDreamSceneInstance(DreamSceneRuntime instance)
    {
        if (instance.root != null) { instance.root.gameObject.SetActive(false); Destroy(instance.root.gameObject); }
        if (instance.mesh != null) Destroy(instance.mesh);
        if (instance.texture != null) Destroy(instance.texture);
        if (instance.material != null) Destroy(instance.material);
        instance.root = null; instance.mesh = null; instance.texture = null; instance.material = null;
    }

    private void ResetDreamSceneCreation()
    {
        foreach (DreamSceneRuntime instance in dreamSceneInstances.Values) ReleaseDreamSceneInstance(instance);
        dreamSceneInstances.Clear();
        dreamSceneDeadKeys.Clear();
        dreamSceneCreation = null;
        dreamSceneCreationClock = dreamSceneReconcileClock = 0f;
    }
}
