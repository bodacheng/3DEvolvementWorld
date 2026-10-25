using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class OutdoorCellCreatureData
{
    public int archetype;
    public string individualId;
    public int branchSeed, encounters;
    public DreamCellBodyGenome body, previous;
}

public sealed partial class EvolvingVoxelGame
{
    private readonly List<OutdoorCellCreatureData> pendingOutdoorCellBodies = new List<OutdoorCellCreatureData>();
    private readonly Dictionary<VoxelMonsterAgent, OutdoorCellCreatureData> outdoorCellIdentities = new();

    private OutdoorCellCreatureData EnsureOutdoorCellIdentity(VoxelMonsterAgent creature)
    {
        if (!outdoorCellIdentities.TryGetValue(creature, out OutdoorCellCreatureData identity)) {
            string id = Guid.NewGuid().ToString("N");
            identity = new OutdoorCellCreatureData { individualId = id, branchSeed = Guid.ParseExact(id, "N").GetHashCode(), encounters = 1 };
            outdoorCellIdentities.Add(creature, identity);
            creature.SetCellEvolutionBranchSeed(identity.branchSeed);
        }
        return identity;
    }

    private bool ContinueOutdoorCellLineage(VoxelMonsterAgent previous, VoxelMonsterAgent continuing)
    {
        OutdoorCellCreatureData identity = EnsureOutdoorCellIdentity(previous);
        if (!continuing.RestoreCellBody(previous.CaptureCellBody(), previous.CapturePreviousCellBody())) return false;
        identity.encounters = DreamCreatureIncrement(identity.encounters);
        identity.branchSeed = Guid.NewGuid().GetHashCode();
        outdoorCellIdentities.Remove(previous);
        outdoorCellIdentities[continuing] = identity;
        continuing.SetCellEvolutionBranchSeed(identity.branchSeed);
        return true;
    }
    public bool OutdoorCreatureLearningActive => hasLoadedWorld && sessionState == WorldSessionState.InWorld && !AdaptiveEvolutionPaused;

    public bool TryObserveOutdoorPlayer(Vector3 eye, out Vector3 position, out Vector3 velocity)
    {
        position = velocity = Vector3.zero;
        if (playerRoot == null || !hasLoadedWorld || sessionState != WorldSessionState.InWorld) return false;
        Vector3 target = playerRoot.position + Vector3.up * (.7f * WorldUnitScale);
        if ((target - eye).sqrMagnitude > 400f * WorldUnitScale * WorldUnitScale ||
            Physics.Linecast(eye, target, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
        position = target;
        velocity = playerController != null ? playerController.velocity : Vector3.zero;
        return true;
    }

    public void NotifyOutdoorCellLearning() => MarkDirty();

    private List<OutdoorCellCreatureData> CaptureOutdoorCellCreatures()
    {
        var saved = new List<OutdoorCellCreatureData>();
        if (IsBackroomsWorld) return saved;
        foreach (VoxelMonsterAgent creature in monsters) {
            if (creature == null) continue;
            DreamCellBodyGenome body = creature.CaptureCellBody();
            OutdoorCellCreatureData identity = EnsureOutdoorCellIdentity(creature);
            if (body != null) saved.Add(new OutdoorCellCreatureData { archetype = (int)creature.Archetype, body = body, previous = creature.CapturePreviousCellBody(),
                individualId = identity.individualId, branchSeed = identity.branchSeed, encounters = identity.encounters });
        }
        foreach (OutdoorCellCreatureData pending in pendingOutdoorCellBodies)
            saved.Add(new OutdoorCellCreatureData { archetype = pending.archetype, body = DreamCellBodyEvolution.Clone(pending.body), previous = DreamCellBodyEvolution.Clone(pending.previous),
                individualId = pending.individualId, branchSeed = pending.branchSeed, encounters = pending.encounters });
        return saved;
    }

    private void RestoreOutdoorCellCreatures(List<OutdoorCellCreatureData> saved)
    {
        if (IsBackroomsWorld || saved == null) return;
        pendingOutdoorCellBodies.Clear();
        // Population generation can select a different archetype mix on a later
        // load. Prefer matching locomotion classes, then retain remaining learned
        // organisms on the next available individual rather than silently losing them.
        int budget = Mathf.Min(saved.Count, 24);
        for (int index = 0; index < budget; index++) {
            OutdoorCellCreatureData record = saved[index];
            if (record == null || record.archetype < 0 || record.archetype > (int)ScenicMonsterArchetype.Frostwing ||
                !DreamCellBodyEvolution.IsValid(record.body)) continue;
            pendingOutdoorCellBodies.Add(new OutdoorCellCreatureData { archetype = record.archetype, body = DreamCellBodyEvolution.Clone(record.body), previous = DreamCellBodyEvolution.Clone(record.previous),
                individualId = record.individualId, branchSeed = record.branchSeed, encounters = record.encounters });
        }
        foreach (VoxelMonsterAgent creature in monsters) ApplyPendingOutdoorCellBody(creature);
    }

    private bool RollbackOutdoorCellCreatures()
    {
        bool restored = false;
        foreach (VoxelMonsterAgent creature in monsters)
            if (creature != null) restored |= creature.TryRollbackCellBody();
        foreach (OutdoorCellCreatureData pending in pendingOutdoorCellBodies) {
            if (!DreamCellBodyEvolution.IsValid(pending.previous)) continue;
            pending.body = DreamCellBodyEvolution.Clone(pending.previous);
            pending.previous = null;
            restored = true;
        }
        return restored;
    }

    private void ApplyPendingOutdoorCellBody(VoxelMonsterAgent creature)
    {
        if (creature == null) return;
        EnsureOutdoorCellIdentity(creature);
        if (pendingOutdoorCellBodies.Count == 0) return;
        int index = pendingOutdoorCellBodies.FindIndex(record => record.archetype == (int)creature.Archetype);
        if (index < 0) index = 0;
        OutdoorCellCreatureData record = pendingOutdoorCellBodies[index];
        if (creature.RestoreCellBody(record.body, record.previous)) {
            OutdoorCellCreatureData identity = EnsureOutdoorCellIdentity(creature);
            if (IsCreatureArchiveId(record.individualId)) {
                identity.individualId = record.individualId; identity.branchSeed = record.branchSeed;
                identity.encounters = Mathf.Max(1, record.encounters);
                creature.SetCellEvolutionBranchSeed(identity.branchSeed);
            }
            pendingOutdoorCellBodies.RemoveAt(index);
        }
    }
}
