using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    [Serializable] private sealed class DreamCreatureArchiveRecord
    {
        public int version = 1, worldSeed;
        public string archiveId;
        public DreamCreatureLineage individual;
    }
    [Serializable] private sealed class DreamCreatureRegionIndex
    {
        public List<string> individuals = new List<string>();
    }
    private readonly Dictionary<BackroomsTopology.Key, DreamCreatureRegionIndex> dreamCreatureRegionCache = new();
    private readonly HashSet<string> dreamCreatureArchived = new();

    private void ResetDreamCreatureArchiveCache()
    {
        dreamCreatureRegionCache.Clear();
        dreamCreatureArchived.Clear();
    }
    private static bool IsCreatureArchiveId(string id) => Guid.TryParseExact(id, "N", out _);
    private void EnsureDreamCreatureArchiveIdentity()
    {
        if (dreamCreatureState != null && !IsCreatureArchiveId(dreamCreatureState.archiveId))
            dreamCreatureState.archiveId = Guid.NewGuid().ToString("N");
    }
    private static void EnsureDreamCreatureIdentity(DreamCreatureLineage lineage)
    {
        if (!IsCreatureArchiveId(lineage.individualId)) {
            lineage.individualId = Guid.NewGuid().ToString("N");
            lineage.branchSeed = Guid.ParseExact(lineage.individualId, "N").GetHashCode();
        }
    }
    private string DreamCreatureArchiveDirectory(string archiveId)
    {
        if (!IsCreatureArchiveId(archiveId) || string.IsNullOrEmpty(savePath)) return null;
        return Path.Combine(Path.GetDirectoryName(savePath) ?? Application.persistentDataPath,
            "CreatureArchives", archiveId);
    }
    private BackroomsTopology.Key DreamCreatureArchiveRegion(DreamCreatureLineage lineage)
        => new BackroomsTopology.Key(BackroomsTopology.FloorDiv(lineage.roomX, BackroomsTopology.RoomsPerChunk),
            BackroomsTopology.FloorDiv(lineage.roomZ, BackroomsTopology.RoomsPerChunk));
    private static string DreamCreatureRegionName(BackroomsTopology.Key region) => "region_" + region.X + "_" + region.Z + ".json";

    private DreamCreatureRegionIndex ReadDreamCreatureRegion(BackroomsTopology.Key region)
    {
        if (dreamCreatureRegionCache.TryGetValue(region, out DreamCreatureRegionIndex cached)) return cached;
        string directory = DreamCreatureArchiveDirectory(dreamCreatureState?.archiveId);
        var index = new DreamCreatureRegionIndex();
        if (directory != null) {
            string path = Path.Combine(directory, DreamCreatureRegionName(region));
            if (File.Exists(path)) {
                try { index = JsonUtility.FromJson<DreamCreatureRegionIndex>(File.ReadAllText(path)) ?? index; }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException) {
                    Debug.LogWarning("Could not read a creature region index: " + error.Message);
                }
            }
        }
        if (index.individuals == null) index.individuals = new List<string>();
        // This only evicts a read cache. All explored regions remain on disk.
        if (dreamCreatureRegionCache.Count >= 64) dreamCreatureRegionCache.Clear();
        dreamCreatureRegionCache[region] = index;
        return index;
    }

    private bool ArchiveDreamCreature(DreamCreatureLineage lineage)
    {
        if (lineage == null || !lineage.hasPosition || dreamCreatureState == null) return false;
        EnsureDreamCreatureArchiveIdentity(); EnsureDreamCreatureIdentity(lineage);
        string directory = DreamCreatureArchiveDirectory(dreamCreatureState.archiveId);
        if (directory == null) return false;
        try {
            Directory.CreateDirectory(directory);
            var record = new DreamCreatureArchiveRecord { worldSeed = worldSeed,
                archiveId = dreamCreatureState.archiveId, individual = lineage };
            string path = Path.Combine(directory, lineage.individualId + ".json.gz");
            string temporary = path + ".tmp";
            using (var file = File.Create(temporary))
            using (var zip = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
            using (var writer = new StreamWriter(zip, Encoding.UTF8)) writer.Write(JsonUtility.ToJson(record));
            ReplaceCreatureArchiveFile(temporary, path);
            BackroomsTopology.Key region = DreamCreatureArchiveRegion(lineage);
            DreamCreatureRegionIndex index = ReadDreamCreatureRegion(region);
            if (!index.individuals.Contains(lineage.individualId)) index.individuals.Add(lineage.individualId);
            path = Path.Combine(directory, DreamCreatureRegionName(region));
            File.WriteAllText(path + ".tmp", JsonUtility.ToJson(index));
            ReplaceCreatureArchiveFile(path + ".tmp", path);
            dreamCreatureArchived.Add(lineage.individualId);
            return true;
        } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException) {
            Debug.LogWarning("Could not preserve this creature; its lineage remains in memory: " + error.Message);
            SetStatus("生物存档暂时无法写入，已保留当前个体，暂停生成继承分支。", 5f);
            return false;
        }
    }
    private static void ReplaceCreatureArchiveFile(string temporary, string path)
    {
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }

    private DreamCreatureLineage ReadArchivedDreamCreature(string individualId, int slot)
    {
        string directory = DreamCreatureArchiveDirectory(dreamCreatureState?.archiveId);
        if (directory == null || !IsCreatureArchiveId(individualId)) return null;
        string path = Path.Combine(directory, individualId + ".json.gz");
        if (!File.Exists(path)) return null;
        try {
            DreamCreatureArchiveRecord record;
            using (var file = File.OpenRead(path))
            using (var zip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(zip, Encoding.UTF8))
                record = JsonUtility.FromJson<DreamCreatureArchiveRecord>(reader.ReadToEnd());
            if (record == null || record.version != 1 || record.worldSeed != worldSeed ||
                record.archiveId != dreamCreatureState.archiveId || record.individual?.individualId != individualId ||
                !DreamCellBodyEvolution.IsValid(record.individual.morphology?.cellBody)) return null;
            var copy = CloneDreamCreatureLineage(record.individual, slot);
            EnsureDreamCreatureCreationRecipes(copy.morphology);
            if (copy.hasPrevious) EnsureDreamCreatureCreationRecipes(copy.previousMorphology);
            return copy;
        } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException) {
            Debug.LogWarning("Could not restore an archived creature: " + error.Message); return null;
        }
    }

    private bool TryFindArchivedDreamCreature(int slot, out DreamCreatureLineage restored, out Vector3 spawn)
    {
        restored = null; spawn = Vector3.zero;
        var regions = new List<BackroomsTopology.Key>(backroomsChunks.Keys);
        BackroomsTopology.Key playerRegion = GetBackroomsPlayerChunk();
        regions.Sort((a, b) => (Math.Abs((double)a.X - playerRegion.X) + Math.Abs((double)a.Z - playerRegion.Z))
            .CompareTo(Math.Abs((double)b.X - playerRegion.X) + Math.Abs((double)b.Z - playerRegion.Z)));
        foreach (BackroomsTopology.Key region in regions) {
            DreamCreatureRegionIndex index = ReadDreamCreatureRegion(region);
            for (int i = index.individuals.Count - 1; i >= 0; i--) {
                string identity = index.individuals[i];
                bool active = false;
                foreach (DreamCreatureRuntime current in dreamCreatures)
                    if (current.Lineage.individualId == identity) { active = true; break; }
                if (active) continue;
                // On reload, later slots have not spawned yet. Their main-save
                // state is newer than any dormant copy and must not be claimed.
                bool reserved = false;
                foreach (DreamCreatureLineage held in dreamCreatureState.lineages)
                    if (held.id != slot && held.individualId == identity) { reserved = true; break; }
                if (reserved) continue;
                DreamCreatureLineage candidate = ReadArchivedDreamCreature(identity, slot);
                // Old region indices can retain a moved individual's ID. The one
                // canonical record determines where it actually lives now.
                if (candidate == null || !candidate.hasPosition || !DreamCreatureArchiveRegion(candidate).Equals(region)) continue;
                var room = new BackroomsTopology.Key(candidate.roomX, candidate.roomZ);
                if (!IsDreamCreatureRoomLoaded(room)) continue;
                Vector3 point = DreamCreatureRoomCenter(room);
                if (!IsDreamCreatureSpawnClear(point)) continue;
                restored = candidate; spawn = point; return true;
            }
        }
        return false;
    }

    private static DreamCreatureLineage CloneDreamCreatureLineage(DreamCreatureLineage source, int slot)
    {
        return new DreamCreatureLineage {
            id = slot, individualId = source.individualId, parentIndividualId = source.parentIndividualId,
            branchSeed = source.branchSeed, encounters = Mathf.Max(0, source.encounters), inheritedGeneration = Mathf.Max(0, source.inheritedGeneration),
            morphology = CloneDreamCreatureMorphology(source.morphology), motions = DreamMotionEvolution.Clone(source.motions),
            spatial = CloneDreamSpatialMemory(source.spatial), hasPrevious = source.hasPrevious && source.previousMorphology != null && source.previousMotions != null,
            previousMorphology = source.hasPrevious ? CloneDreamCreatureMorphology(source.previousMorphology) : null,
            previousMotions = source.hasPrevious ? DreamMotionEvolution.Clone(source.previousMotions) : null,
            previousSpatial = source.hasPrevious ? CloneDreamSpatialMemory(source.previousSpatial) : null,
            hasPosition = source.hasPosition, roomX = source.roomX, roomZ = source.roomZ
        };
    }
    private DreamCreatureLineage ForkDreamCreatureLineage(DreamCreatureLineage ancestor)
    {
        EnsureDreamCreatureIdentity(ancestor);
        DreamCreatureLineage branch = CloneDreamCreatureLineage(ancestor, ancestor.id);
        branch.parentIndividualId = ancestor.individualId;
        branch.individualId = null; EnsureDreamCreatureIdentity(branch);
        branch.inheritedGeneration = ancestor.morphology?.cellBody?.generation ?? 0;
        branch.encounters = 0; branch.hasPosition = false;
        // The new individual inherits successful controls, recurrent memories and
        // its current experimental state; it gets a new structural exploration seed.
        branch.hasPrevious = false; branch.previousMorphology = null; branch.previousMotions = null; branch.previousSpatial = null;
        return branch;
    }
    private void DeleteDreamCreatureArchive(string archiveId)
    {
        string directory = DreamCreatureArchiveDirectory(archiveId);
        if (directory != null && Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
