#if UNITY_EDITOR
using System;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void ValidateNearbyDreamCellRollback()
    {
        RequireGeneration(IsAlbumDreamWorld && savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal) && dreamCreatures.Count > 0,
            "nearby cell rollback requires the isolated synthetic album world");
        DreamCreaturePersistentData original = CaptureDreamCreatureState();
        Vector3 playerPosition = playerRoot.position;
        float playerYaw = playerRoot.eulerAngles.y;
        try {
            DreamCreatureRuntime target = dreamCreatures[0];
            Vector3 center = DreamCreatureRoomCenter(DreamCreatureRoomAt(playerRoot.position));
            MoveBackroomsPlayer(center + Vector3.up * .02f, playerYaw);
            Vector3 point = center + Vector3.right * .7f;
            target.Agent.ShiftOrigin(target.Agent.Position - point);
            Physics.SyncTransforms();
            target.Agent.LearningEnabled = false;
            for (int tick = 0; tick < 12; tick++) target.Agent.Tick(.025f, point, false, playerRoot.position, true);
            RequireGeneration(target.Agent.IsGrounded && DreamCreatureFlatDistance(target.Agent.Position, playerRoot.position) < 2.8f &&
                DreamCreatureFlatDistance(target.Agent.Position, center) > .6f,
                "nearby rollback fixture did not exercise both former distance restrictions");
            foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages) lineage.hasPrevious = false;
            // This fixture isolates the nearby/off-center rollback restriction.
            // A mature world individual may correctly await a limb's measured
            // outcome, so use a juvenile body for the explicit growth checkpoint.
            DreamCreatureMorphology juvenile = target.Agent.CaptureMorphology();
            juvenile.cellBody = DreamCellBodyEvolution.Create(juvenile.seed, keywordProfile.albumDream, juvenile.kind);
            RequireGeneration(target.Agent.ApplyEvolution(juvenile, target.Agent.CaptureMotionLibrary(), preserveCellLearning: false),
                "nearby rollback fixture could not bind its independent juvenile checkpoint");
            DreamCreatureMorphology checkpoint = target.Agent.CaptureMorphology();
            string savedCells = JsonUtility.ToJson(checkpoint.cellBody);
            target.Lineage.previousMorphology = CloneDreamCreatureMorphology(checkpoint);
            target.Lineage.previousMotions = target.Agent.CaptureMotionLibrary();
            target.Lineage.previousSpatial = CloneDreamSpatialMemory(target.Lineage.spatial);
            target.Lineage.hasPrevious = true;
            DreamCreatureMorphology grown = target.Agent.CaptureMorphology();
            bool changed = false;
            for (int attempt = 0; attempt < 20 && !changed; attempt++)
                changed = DreamCellBodyEvolution.TryEvolve(grown.cellBody, 93117 + attempt * 91);
            RequireGeneration(changed, "nearby rollback fixture could not grow a candidate");
            // Make the newer acquired state observably distinct so an accidental
            // preserve-learning merge cannot masquerade as an exact rollback.
            grown.cellBody.links[0].weight = Mathf.Clamp(grown.cellBody.links[0].weight + .1f, -1.5f, 1.5f);
            grown.cellBody.learningUpdates++;
            RequireGeneration(target.Agent.ApplyEvolution(grown, target.Agent.CaptureMotionLibrary()), "nearby rollback candidate failed binding");
            RequireGeneration(target.Agent.CellBodySignature != DreamCellBodyEvolution.Signature(checkpoint.cellBody),
                "nearby rollback candidate changed no cellular geometry");
            RequireGeneration(RollbackDreamCreatureEvolution(), "explicit cellular rollback still rejected a nearby off-center creature");
            RequireGeneration(savedCells == JsonUtility.ToJson(target.Agent.CaptureMorphology().cellBody),
                "explicit nearby rollback merged newer learned weights or failed to restore cells/recurrent state");
            RequireGeneration(DreamCreatureEvolutionPaused && !target.Agent.LearningEnabled,
                "explicit cellular rollback did not pause subsequent learning and growth");
            Debug.Log("DREAM_CELL_NEARBY_ROLLBACK_PASS: nearby off-center grounded organism restores exact cells, weights and neural state, then pauses learning");
        }
        finally {
            MoveBackroomsPlayer(playerPosition, playerYaw);
            RestoreDreamCreatureState(original);
            Physics.SyncTransforms();
        }
    }
}
#endif
