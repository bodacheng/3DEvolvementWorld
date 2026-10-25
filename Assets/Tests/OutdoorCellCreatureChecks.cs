#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void ValidateOutdoorCellCreatures()
    {
        RequireGeneration(!IsBackroomsWorld && hasLoadedWorld, "outdoor cell checks require the isolated outdoor runtime");
        bool wasPaused = AdaptiveEvolutionPaused;
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Outdoor cellular locomotion test floor";
        Vector3 origin = new Vector3(7400, 0, 7400);
        floor.transform.position = origin + Vector3.down * .1f;
        floor.transform.localScale = new Vector3(80, .2f, 80);
        var agents = new List<VoxelMonsterAgent>();
        try {
            AdaptiveEvolutionPaused = false;
            foreach (ScenicMonsterArchetype kind in new[] { ScenicMonsterArchetype.Lupine, ScenicMonsterArchetype.Warden, ScenicMonsterArchetype.Flamewing, ScenicMonsterArchetype.Frostwing }) {
                var agent = new GameObject("Outdoor cellular physics fixture").AddComponent<VoxelMonsterAgent>();
                agents.Add(agent);
                agent.Initialize(this, kind, origin + Vector3.right * agents.Count * 3f + Vector3.up * .04f, 6017 + (int)kind);
                agent.enabled = false;
                Physics.SyncTransforms();
                RequireGeneration(agent.CellCount == DreamCellBodyEvolution.InitialCells && agent.GetComponentsInChildren<Renderer>().Length == 1,
                    "outdoor creature retained preset body parts or failed to initialize its cell organism");
                RequireGeneration(agent.GetComponentsInChildren<Collider>().Length == 1 && agent.GetComponent<CharacterController>() != null,
                    "outdoor cell body created per-sphere colliders");
                if (kind == ScenicMonsterArchetype.Flamewing || kind == ScenicMonsterArchetype.Frostwing) {
                    RequireGeneration(agent.CanEmitBreath && agent.TryEmitBreath() && !agent.TryEmitBreath(),
                        "cellular flying creature lost its existing breath ability or cooldown");
                    agent.Tick(.02f);
                    DreamSphereBreath breath = agent.GetComponentInChildren<DreamSphereBreath>(true);
                    RequireGeneration(agent.IsBreathing && breath != null && breath.VisibleSphereCount == 32 &&
                        agent.BreathIsFrost == (kind == ScenicMonsterArchetype.Frostwing),
                        "fire/frost breath no longer emits its bounded small-sphere jet");
                } else RequireGeneration(!agent.TryEmitBreath(), "ground creature acquired an unrelated breath ability");
                int initial = DreamCellBodyEvolution.Signature(agent.CaptureCellBody());
                Vector3 start = agent.transform.position;
                for (int frame = 0; frame < 650; frame++) agent.Tick(.02f);
                DreamCellBodyGenome evolved = agent.CaptureCellBody();
                RequireGeneration(agent.CellGeneration >= 2 && agent.CellCount > DreamCellBodyEvolution.InitialCells &&
                    DreamCellBodyEvolution.Signature(evolved) != initial, "outdoor creature did not visibly grow within thirteen seconds");
                RequireGeneration(agent.CellLearningUpdates > 0 && (agent.transform.position - start).magnitude > .05f,
                    "outdoor cells did not learn from actual ground/flight displacement");
                RequireGeneration(agent.CellRenderer.Mesh.vertexCount == agent.CellCount * DreamCellBodyRenderer.VerticesPerCell,
                    "outdoor visible mesh does not consist entirely of its small spheres");
                string saved = JsonUtility.ToJson(evolved);
                DreamCellBodyGenome checkpoint = agent.CapturePreviousCellBody();
                string previous = JsonUtility.ToJson(checkpoint);
                RequireGeneration(checkpoint != null && agent.RestoreCellBody(JsonUtility.FromJson<DreamCellBodyGenome>(saved),
                    JsonUtility.FromJson<DreamCellBodyGenome>(previous)) && JsonUtility.ToJson(agent.CaptureCellBody()) == saved &&
                    JsonUtility.ToJson(agent.CapturePreviousCellBody()) == previous, "outdoor cell restore lost weights, geometry or rollback checkpoint");
                RequireGeneration(agent.TryRollbackCellBody() && JsonUtility.ToJson(agent.CaptureCellBody()) == previous &&
                    agent.CapturePreviousCellBody() == null && !agent.TryRollbackCellBody(),
                    "outdoor cell rollback did not restore the exact pre-growth learned state once");
                agent.RestoreCellBody(evolved, checkpoint);
                int generation = agent.CellGeneration, learning = agent.CellLearningUpdates;
                AdaptiveEvolutionPaused = true;
                for (int frame = 0; frame < 350; frame++) agent.Tick(.02f);
                RequireGeneration(agent.CellGeneration == generation && agent.CellLearningUpdates == learning,
                    "pausing evolution did not freeze outdoor growth and synaptic learning");
                if (kind == ScenicMonsterArchetype.Lupine || kind == ScenicMonsterArchetype.Warden) {
                    DreamCreatureBodyKind expected = kind == ScenicMonsterArchetype.Lupine ? DreamCreatureBodyKind.Quadruped : DreamCreatureBodyKind.Human;
                    DreamCellBodyGenome mature = agent.CaptureCellBody();
                    RequireGeneration(mature.anatomy == expected, "outdoor ground creature lost its human/quadruped development program");
                    for (int attempt = 0; mature.generation < 6 && attempt < 100; attempt++)
                        DreamCellBodyEvolution.TryEvolve(mature, 317 + attempt * 89);
                    DreamBodyCreationChecks.ValidateAdultAnatomy(mature);
                    RequireGeneration(agent.RestoreCellBody(mature), "outdoor adult anatomy was rejected by the production renderer");
                    float travel = 0f, lift = 0f; int stepping = 0;
                    for (int frame = 0; frame < 240; frame++) {
                        Vector3 priorPosition = agent.transform.position; float phase = agent.CellGaitPhase;
                        agent.Tick(.02f);
                        float moved = Vector3.ProjectOnPlane(agent.transform.position - priorPosition, Vector3.up).magnitude;
                        travel += moved; lift = Mathf.Max(lift, agent.CellFootLift);
                        if (moved > .00005f && phase != agent.CellGaitPhase && agent.CellWalkingAmount > .2f) stepping++;
                    }
                    RequireGeneration(agent.CellMaturity == 1f && travel > .05f && stepping > 10 && lift > .012f,
                        "outdoor mature body moved without developing a visible coordinated human/quadruped gait");
                    RequireGeneration(agent.CellGeneration == mature.generation && agent.CellLearningUpdates == mature.learningUpdates,
                        "anatomical locomotion bypassed the shared evolution pause");
                }
                AdaptiveEvolutionPaused = false;
            }

            // Exercise the actual world save/reload path, not only JSON on a cell.
            EnsureMonsterPopulation(true);
            RequireGeneration(monsters.Count > 0, "outdoor persistence has no population");
            foreach (VoxelMonsterAgent agent in monsters) for (int frame = 0; frame < 310; frame++) agent.Tick(.02f);
            List<OutdoorCellCreatureData> before = CaptureOutdoorCellCreatures();
            var signatures = new List<string>();
            foreach (OutdoorCellCreatureData saved in before) signatures.Add(OutdoorCellArchiveSignature(saved));
            PersistStateIfNeeded(true);
            RequireGeneration(TryLoadPersistentWorld(), "cellular outdoor save failed to reload");
            List<OutdoorCellCreatureData> after = CaptureOutdoorCellCreatures();
            RequireGeneration(after.Count == before.Count, "outdoor reload lost cell organisms when rebuilding the population");
            foreach (OutdoorCellCreatureData saved in after)
                RequireGeneration(signatures.Remove(OutdoorCellArchiveSignature(saved)),
                    "outdoor reload changed acquired synapses, cell topology or rollback checkpoint");
            RequireGeneration(signatures.Count == 0, "outdoor reload omitted a learned cell lineage");
            var rollbackExpected = new List<string>();
            foreach (OutdoorCellCreatureData saved in after)
                rollbackExpected.Add(JsonUtility.ToJson(saved.previous ?? saved.body));
            adaptiveEvolution.previous = null; // Exercise cell-only rollback through the actual HUD action target.
            RequireGeneration(RollbackAdaptiveEvolution() && AdaptiveEvolutionPaused,
                "cell-only world rollback failed or did not pause further evolution");
            foreach (OutdoorCellCreatureData restored in CaptureOutdoorCellCreatures())
                RequireGeneration(restored.previous == null && rollbackExpected.Remove(JsonUtility.ToJson(restored.body)),
                    "world rollback changed the archived cell weights or retained a second rollback");
            RequireGeneration(rollbackExpected.Count == 0 && !RollbackAdaptiveEvolution(), "world cell rollback did not consume all checkpoints exactly once");
            Debug.Log("OUTDOOR_CELL_CREATURES_PASS: mature Human/Quadruped ground anatomy and measured cell gait, entire ground/flight bodies use small spheres, fire/frost sphere jets retained, actual motion learning, visible growth under 13s, pause, world save/reload with exact one-step cellular rollback");
        }
        finally {
            AdaptiveEvolutionPaused = wasPaused;
            foreach (VoxelMonsterAgent agent in agents) if (agent != null) DestroyImmediate(agent.gameObject);
            DestroyImmediate(floor);
        }
    }

    private static string OutdoorCellArchiveSignature(OutdoorCellCreatureData saved) =>
        saved.individualId + "|" + saved.branchSeed + "|" + saved.encounters + "|" +
        JsonUtility.ToJson(saved.body) + "|" + JsonUtility.ToJson(saved.previous);
}
#endif
