using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class OutdoorCellCreatureData
{
    public int archetype;
    public DreamCellBodyGenome body, previous;
}

public sealed partial class EvolvingVoxelGame
{
    private readonly List<OutdoorCellCreatureData> pendingOutdoorCellBodies = new List<OutdoorCellCreatureData>();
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
            if (body != null) saved.Add(new OutdoorCellCreatureData { archetype = (int)creature.Archetype, body = body, previous = creature.CapturePreviousCellBody() });
        }
        foreach (OutdoorCellCreatureData pending in pendingOutdoorCellBodies)
            saved.Add(new OutdoorCellCreatureData { archetype = pending.archetype, body = DreamCellBodyEvolution.Clone(pending.body), previous = DreamCellBodyEvolution.Clone(pending.previous) });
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
            pendingOutdoorCellBodies.Add(new OutdoorCellCreatureData { archetype = record.archetype, body = DreamCellBodyEvolution.Clone(record.body), previous = DreamCellBodyEvolution.Clone(record.previous) });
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
        if (creature == null || pendingOutdoorCellBodies.Count == 0) return;
        int index = pendingOutdoorCellBodies.FindIndex(record => record.archetype == (int)creature.Archetype);
        if (index < 0) index = 0;
        if (creature.RestoreCellBody(pendingOutdoorCellBodies[index].body, pendingOutdoorCellBodies[index].previous)) pendingOutdoorCellBodies.RemoveAt(index);
    }
}
