#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void ValidateDreamCreatureArchive()
    {
        RequireGeneration(IsBackroomsWorld && dreamCreatureState != null && dreamCreatures.Count == 6,
            "archive checks require the isolated populated backrooms world");
        DreamCreaturePersistentData before = CaptureDreamCreatureState();
        BackroomsPersistentData originalLocation = CaptureBackroomsState();
        try {
            DreamCreatureEvolutionPaused = true;
            // Use distinct unobstructed rooms, so re-encounters need no safety
            // relocation and the archive comparison is an actual return visit.
            foreach (DreamCreatureRuntime runtime in dreamCreatures) {
                runtime.Lineage.hasPosition = false;
                RequireGeneration(TryFindDreamCreatureSpawn(runtime.Lineage, out Vector3 place), "no safe archive fixture room");
                runtime.Agent.ShiftOrigin(runtime.Agent.Position - place);
            }
            Physics.SyncTransforms();
            ValidateReservedDreamCreatureArchiveSlot();
            DreamCreaturePersistentData originals = CaptureDreamCreatureState();
            var identities = new Dictionary<string, DreamCreatureLineage>();
            foreach (DreamCreatureLineage lineage in originals.lineages) {
                RequireGeneration(IsCreatureArchiveId(lineage.individualId) && !identities.ContainsKey(lineage.individualId), "creature identity is missing or duplicated");
                identities.Add(lineage.individualId, lineage);
                RequireGeneration(ArchiveDreamCreature(lineage), "could not write the isolated creature archive");
                DreamCreatureLineage disk = ReadArchivedDreamCreature(lineage.individualId, lineage.id);
                RequireGeneration(disk != null && JsonUtility.ToJson(disk.morphology) == JsonUtility.ToJson(lineage.morphology) &&
                    JsonUtility.ToJson(disk.motions) == JsonUtility.ToJson(lineage.motions), "disk archive lost evolved structure, controller trials or learned behavior");
            }
            MoveBackroomsPlayer(playerRoot.position + new Vector3(BackroomsChunkExtent * 12f, 0f, BackroomsChunkExtent * 9f), 0f);
            RebaseBackroomsOriginIfNeeded();
            ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
            Physics.SyncTransforms();
            ReconcileDreamCreaturePopulation();
            RequireGeneration(dreamCreatures.Count == 6, "new exploration region lost its active creature population");
            foreach (DreamCreatureRuntime runtime in dreamCreatures) {
                DreamCreatureLineage branch = runtime.Lineage;
                RequireGeneration(identities.TryGetValue(branch.parentIndividualId ?? "", out DreamCreatureLineage ancestor) &&
                    branch.individualId != ancestor.individualId && branch.branchSeed != ancestor.branchSeed,
                    "new regional creature did not receive an independent inherited evolutionary branch");
                RequireGeneration(JsonUtility.ToJson(branch.morphology.cellBody) == JsonUtility.ToJson(ancestor.morphology.cellBody) &&
                    JsonUtility.ToJson(branch.motions.learning) == JsonUtility.ToJson(ancestor.motions.learning),
                    "regional branch restarted from an infant or forgot its ancestor's acquired experience");
            }
            DreamCreaturePersistentData distant = CaptureDreamCreatureState();
            PersistStateIfNeeded(true);
            RequireGeneration(TryLoadPersistentWorld(), "world with a creature archive could not reload");
            RequireGeneration(dreamCreatureState.archiveId == distant.archiveId, "world reload detached its regional archive");
            foreach (DreamCreatureLineage expected in distant.lineages) {
                DreamCreatureLineage actual = dreamCreatureState.lineages.Find(value => value.individualId == expected.individualId);
                RequireGeneration(actual != null && actual.parentIndividualId == expected.parentIndividualId && actual.branchSeed == expected.branchSeed,
                    "save/reload changed an individual's identity, ancestry or exploration direction");
            }
            Vector3 back = new Vector3((float)((originalLocation.originChunkX - backroomsOrigin.X) * BackroomsChunkExtent + originalLocation.localX),
                originalLocation.localY, (float)((originalLocation.originChunkZ - backroomsOrigin.Z) * BackroomsChunkExtent + originalLocation.localZ));
            MoveBackroomsPlayer(back, originalLocation.yaw);
            RebaseBackroomsOriginIfNeeded();
            ReconcileBackroomsChunks(GetBackroomsPlayerChunk(), true);
            Physics.SyncTransforms();
            ReconcileDreamCreaturePopulation();
            int returned = 0;
            foreach (DreamCreatureRuntime runtime in dreamCreatures) if (identities.TryGetValue(runtime.Lineage.individualId, out DreamCreatureLineage original)) {
                returned++;
                RequireGeneration(JsonUtility.ToJson(runtime.Agent.CaptureMorphology().cellBody) == JsonUtility.ToJson(original.morphology.cellBody) &&
                    JsonUtility.ToJson(runtime.Agent.CaptureMotionLibrary().learning) == JsonUtility.ToJson(original.motions.learning),
                    "re-encountering the same individual reset its evolved body, limb skills or learned policies");
                RequireGeneration(runtime.Lineage.encounters > original.encounters, "the restored individual was not counted as a repeat encounter");
            }
            RequireGeneration(returned == 6, "returning to the original region spawned replacements instead of its six saved residents: " + returned);
            string archive = DreamCreatureArchiveDirectory(originals.archiveId);
            RequireGeneration(Directory.GetFiles(archive, "*.json.gz").Length >= 12 && dreamCreatures.Count <= DreamCreaturePopulationLimit,
                "regional history was truncated to the six active actors");
            Debug.Log("DREAM_CREATURE_ARCHIVE_PASS: stable individuals, complete neural/body/controller archives, independent inherited branches, full world reload, floating-origin return restores all six original residents, dormant history exceeds active population budget");
        } finally {
            RestoreBackroomsState(originalLocation);
            RestoreDreamCreatureState(before);
            Physics.SyncTransforms();
            MarkDirty(); PersistStateIfNeeded(true);
        }
    }

    private void ValidateReservedDreamCreatureArchiveSlot()
    {
        DreamCreaturePersistentData before = CaptureDreamCreatureState();
        string fixtureArchiveId = Guid.NewGuid().ToString("N");
        try {
            ResetDreamCreatures();
            dreamCreatureState = CloneDreamCreatureState(before);
            dreamCreatureState.archiveId = fixtureArchiveId;
            dreamCreatureState.paused = true;
            Physics.SyncTransforms();
            RequireGeneration(dreamCreatures.Count == 0 && dreamCreatureState.lineages.Count == 6,
                "reserved-slot fixture needs six saved lineages before any actor has spawned");

            int reservedIndex = dreamCreatureState.lineages.Count - 1;
            DreamCreatureLineage reserved = dreamCreatureState.lineages[reservedIndex];
            string reservedId = reserved.individualId;
            RequireGeneration(ArchiveDreamCreature(reserved), "could not write the deliberately older reserved-slot archive");
            string olderCells = JsonUtility.ToJson(reserved.morphology.cellBody);
            // Mark the main-save copy as observably newer. A stale archive read must
            // neither duplicate this identity nor replace its acquired state.
            reserved.morphology.cellBody.links[0].weight =
                reserved.morphology.cellBody.links[0].weight >= 0f ? -.1234f : .1234f;
            reserved.morphology.cellBody.learningUpdates = DreamCreatureIncrement(reserved.morphology.cellBody.learningUpdates);
            string newerCells = JsonUtility.ToJson(reserved.morphology.cellBody);
            RequireGeneration(olderCells != newerCells && DreamCellBodyEvolution.IsValid(reserved.morphology.cellBody),
                "reserved-slot fixture did not create a distinct valid newer checkpoint");

            // Positive control: prove that the archive is genuinely reachable and
            // has a clear spawn, rather than passing merely because no archive can
            // be loaded. With the later saved slot temporarily removed, slot zero
            // can find exactly that old resident.
            dreamCreatureState.lineages.RemoveAt(reservedIndex);
            try {
                RequireGeneration(TryFindArchivedDreamCreature(0, out DreamCreatureLineage available, out _) &&
                    available.individualId == reservedId && JsonUtility.ToJson(available.morphology.cellBody) == olderCells,
                    "reserved-slot positive control could not load the old reachable archive");
            } finally { dreamCreatureState.lineages.Insert(reservedIndex, reserved); }
            RequireGeneration(!TryFindArchivedDreamCreature(0, out _, out _),
                "an early slot claimed an individual reserved by a later main-save slot");

            // Exercise the complete reload reconciliation ordering: slot zero's
            // original is outside the loaded region, while the last slot owns the
            // archived identity that would previously have been claimed twice.
            DreamCreatureLineage first = dreamCreatureState.lineages[0];
            first.hasPosition = true;
            first.roomX += BackroomsTopology.RoomsPerChunk * 1000L;
            RequireGeneration(!IsDreamCreatureRoomLoaded(new BackroomsTopology.Key(first.roomX, first.roomZ)),
                "reserved-slot fixture failed to place the early slot outside the loaded region");
            ReconcileDreamCreaturePopulation();
            RequireGeneration(dreamCreatures.Count == 6, "reserved-slot reconciliation lost an active individual");
            var seen = new HashSet<string>();
            DreamCreatureRuntime restored = null;
            foreach (DreamCreatureRuntime runtime in dreamCreatures) {
                RequireGeneration(seen.Add(runtime.Lineage.individualId),
                    "reload reconciliation spawned one persistent individual in two slots");
                if (runtime.Lineage.individualId == reservedId) restored = runtime;
            }
            RequireGeneration(restored != null && restored.Lineage.id == reserved.id &&
                JsonUtility.ToJson(restored.Agent.CaptureMorphology().cellBody) == newerCells,
                "reload replaced the reserved individual's newer learned checkpoint with its older regional archive");
            Debug.Log("DREAM_CREATURE_RESERVED_SLOT_PASS: reachable stale archive cannot steal a later saved slot; all six identities stay unique and the newer learned checkpoint survives reconciliation");
        } finally {
            RestoreDreamCreatureState(before);
            Physics.SyncTransforms();
            DeleteDreamCreatureArchive(fixtureArchiveId);
        }
    }

}
#endif
