#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void ValidateDreamCreatureRuntime()
    {
        RequireGeneration(IsAlbumDreamWorld && backroomsInitialized, "dream creature checks require the synthetic album world");
        keywordProfile.albumDream.creatureSeeds = new[]
        {
            new AlbumCreatureSeed { kind = "human", confidence = .93f, proportionsMeasured = true, bodyAspect = .6f, limbRatio = 1.1f, colorR = .68f, colorG = .28f, colorB = .19f, pattern = 3, signature = 1107 },
            new AlbumCreatureSeed { kind = "quadruped", confidence = .91f, proportionsMeasured = true, bodyAspect = 1.8f, limbRatio = .55f, colorR = .24f, colorG = .37f, colorB = .61f, pattern = 5, signature = 2701 },
            new AlbumCreatureSeed { kind = "bird", confidence = .89f, proportionsMeasured = false, colorR = .55f, colorG = .43f, colorB = .22f, pattern = 6, signature = 9311 }
        };
        InitializeDreamCreatures();
        Physics.SyncTransforms();
        DreamCreaturePersistentData cleanRoundtrip = JsonUtility.FromJson<DreamCreaturePersistentData>(JsonUtility.ToJson(CaptureDreamCreatureState()));
        RestoreDreamCreatureState(cleanRoundtrip);
        RequireGeneration(!RollbackDreamCreatureEvolution(), "an empty JSON checkpoint created a phantom rollback");
        RequireGeneration(dreamCreatures.Count == DreamCreaturePopulationLimit, "dream population was not created");
        RequireGeneration(dreamCreatureState.lineages[0].morphology.kind == DreamCreatureBodyKind.Human &&
            dreamCreatureState.lineages[1].morphology.kind == DreamCreatureBodyKind.Quadruped &&
            dreamCreatureState.lineages[2].morphology.kind == DreamCreatureBodyKind.Bird, "album subject categories did not select creature rigs");
        RequireGeneration(Mathf.Abs(dreamCreatureState.lineages[0].morphology.bodyColor.r - .68f) < .01f &&
            dreamCreatureState.lineages[0].morphology.bodyRatio != dreamCreatureState.lineages[1].morphology.bodyRatio,
            "album subject palette/proportions did not influence morphology");
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            RequireGeneration(IsDreamCreatureRoomLoaded(DreamCreatureRoomAt(runtime.Agent.Position)), "creature spawned outside loaded geometry");
            RequireGeneration(DreamCreatureFlatDistance(runtime.Agent.Position, playerRoot.position) >= DreamCreatureSpawnDistance,
                "creature spawned on the player");
            RequireGeneration(runtime.Agent.GetComponent<CharacterController>() != null && runtime.Agent.CollisionRadius * 2 < BackroomsDoorWidth &&
                runtime.Agent.CollisionHeight < BackroomsDoorHeight, "creature collider cannot fit the doorway");
        }
        ValidateDreamCreatureGraphAndCollision();

        // A full population should receive one visible proposal each in roughly
        // five seconds, with at most one expensive appearance rebuild per frame.
        int schedulerTrials = dreamCreatureState.morphologyTrials;
        for (int frame = 0; frame < 104; frame++) {
            int before = dreamCreatureState.morphologyTrials;
            TickDreamCreatures(.05f);
            RequireGeneration(dreamCreatureState.morphologyTrials - before <= 1, "fast scheduler rebuilt several appearances in one frame");
        }
        RequireGeneration(dreamCreatureState.morphologyTrials - schedulerTrials >= DreamCreaturePopulationLimit,
            "full population still waits longer than five seconds for visible evolution opportunities");

        // Collect actual action outcomes before evolution; clock pulses without experience
        // must no longer be sufficient to claim a smarter or more varied creature.
        int initialActionCount = 0;
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages) initialActionCount += lineage.motions.actions.Count;
        for (int pulse = 0; pulse < 32; pulse++)
        {
            foreach (DreamCreatureRuntime runtime in dreamCreatures)
            {
                Vector3 center = DreamCreatureRoomCenter(DreamCreatureRoomAt(runtime.Agent.Position));
                runtime.Agent.ShiftOrigin(runtime.Agent.Position - center);
                for (int frame = 0; frame < 140; frame++)
                    runtime.Agent.Tick(.05f, center + Vector3.forward * .25f, true, playerRoot.position, false);
            }
            Physics.SyncTransforms();
            EvolveDreamCreaturePopulation();
        }
        int trials = 0, accepted = 0, actionCount = 0;
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
        {
            trials += lineage.motions.trials;
            accepted += lineage.motions.accepted;
            actionCount += lineage.motions.actions.Count;
            RequireGeneration(lineage.motions.actions.Count <= DreamMotionEvolution.MaximumActions, "unbounded action repertoire");
            foreach (DreamMotionGenome motion in lineage.motions.actions)
                RequireGeneration(DreamMotionEvolution.IsValid(motion), "invalid motion promoted to a live creature");
        }
        RequireGeneration(trials >= 24 && accepted > 0 && actionCount > initialActionCount && dreamCreatureState.morphologyAccepted > 0,
            "live creatures did not gain validated motion and morphology variations");

        int performedBefore = 0;
        foreach (DreamCreatureRuntime runtime in dreamCreatures) performedBefore += runtime.Agent.MotionLibrary.actionsPerformed;
        var performedEvolved = new HashSet<int>();
        for (int tick = 0; tick < 2200; tick++)
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            Vector3 position = runtime.Agent.Position;
            runtime.Agent.Tick(.05f, position, false, position + Vector3.forward * 3f, tick % 2 == 0);
            int signature = runtime.Agent.AppliedMotionSignature;
            foreach (DreamMotionGenome action in runtime.Agent.MotionLibrary.actions)
                if (action.generation > 0 && DreamMotionEvolution.Signature(action) == signature) performedEvolved.Add(signature);
        }
        int performedAfter = 0;
        foreach (DreamCreatureRuntime runtime in dreamCreatures) performedAfter += runtime.Agent.MotionLibrary.actionsPerformed;
        RequireGeneration(performedAfter > performedBefore && performedEvolved.Count > 0, "generated actions were never performed by live rigs");

        DreamCreatureEvolutionPaused = true;
        var pausedLearning = new Dictionary<int, string>();
        var pausedSpatial = new Dictionary<int, string>();
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            pausedLearning[runtime.Lineage.id] = JsonUtility.ToJson(runtime.Agent.MotionLibrary.learning);
            pausedSpatial[runtime.Lineage.id] = JsonUtility.ToJson(runtime.Lineage.spatial);
        }
        int pausedTrials = dreamCreatureState.morphologyTrials;
        int pausedNeuralTrials = 0;
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages) pausedNeuralTrials += lineage.motions.brain.trials;
        for (int tick = 0; tick < 240; tick++) TickDreamCreatures(.05f);
        RequireGeneration(pausedTrials == dreamCreatureState.morphologyTrials, "paused dream evolution continued mutating");
        int afterPausedNeuralTrials = 0;
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages) afterPausedNeuralTrials += lineage.motions.brain.trials;
        RequireGeneration(pausedNeuralTrials == afterPausedNeuralTrials, "pause continued evolving neural circuits");
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            RequireGeneration(pausedLearning[runtime.Lineage.id] == JsonUtility.ToJson(runtime.Agent.MotionLibrary.learning),
                "world pause continued changing learned policy values or experience");
            RequireGeneration(pausedSpatial[runtime.Lineage.id] == JsonUtility.ToJson(runtime.Lineage.spatial),
                "world pause continued changing remembered rooms or player routes");
        }
        DreamCreatureEvolutionPaused = false;
        for (int tick = 0; tick < 4; tick++) TickDreamCreatures(.05f);
        DreamCreaturePersistentData evolved = CaptureDreamCreatureState();
        BackroomsPersistentData location = CaptureBackroomsState();
        int beforeRevision = evolved.lineages[0].morphology.revision;
        // Return each actor to its center before asking to change its collision-contained silhouette.
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            Vector3 safe = DreamCreatureRoomCenter(DreamCreatureRoomAt(runtime.Agent.Position));
            if (DreamCreatureFlatDistance(safe, playerRoot.position) < DreamCreatureSafeEvolutionDistance)
            {
                runtime.Lineage.hasPosition = false;
                RequireGeneration(TryFindDreamCreatureSpawn(runtime.Lineage, out safe), "no safe rollback location");
            }
            runtime.Agent.ShiftOrigin(runtime.Agent.Position - safe);
        }
        var priorLearning = new Dictionary<int, string>();
        var priorSpatial = new Dictionary<int, string>();
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
            if (lineage.hasPrevious)
            {
                priorLearning[lineage.id] = JsonUtility.ToJson(lineage.previousMotions.learning);
                priorSpatial[lineage.id] = JsonUtility.ToJson(lineage.previousSpatial);
            }
        RequireGeneration(RollbackDreamCreatureEvolution() && DreamCreatureEvolutionPaused, "dream rollback failed to restore/pause");
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
            if (priorLearning.TryGetValue(lineage.id, out string expectedLearning))
            {
                RequireGeneration(expectedLearning == JsonUtility.ToJson(lineage.motions.learning),
                    "world rollback lost checkpoint learning values or successful memories");
                RequireGeneration(priorSpatial[lineage.id] == JsonUtility.ToJson(lineage.spatial),
                    "world rollback lost checkpoint room memory or observed player routes");
            }
        RequireGeneration(dreamCreatureState.lineages[0].morphology.revision < beforeRevision, "rollback did not restore the previous morphology");
        RequireGeneration(!RollbackDreamCreatureEvolution(), "dream rollback retained a second checkpoint");
        RestoreDreamCreatureState(evolved);
        PersistStateIfNeeded(true);
        RequireGeneration(TryLoadPersistentWorld(), "evolved dream snapshot failed to reload");
        RequireGeneration(dreamCreatureState.lineages.Count == 6 && dreamCreatureState.morphologyTrials == evolved.morphologyTrials,
            "dream lineage history did not survive a world reload");
        for (int i = 0; i < evolved.lineages.Count; i++)
        {
            DreamCreatureLineage expected = evolved.lineages[i], actual = dreamCreatureState.lineages[i];
            RequireGeneration(JsonUtility.ToJson(expected.morphology) == JsonUtility.ToJson(actual.morphology), "saved dream morphology changed on reload");
            RequireGeneration(JsonUtility.ToJson(expected.motions.brain) == JsonUtility.ToJson(actual.motions.brain),
                "saved neural graph/recurrent memory changed on world reload");
            RequireGeneration(expected.motions.learning.transitions > 0 &&
                JsonUtility.ToJson(expected.motions.learning) == JsonUtility.ToJson(actual.motions.learning),
                "learned policy, outcomes or useful memories changed on full world reload");
            RequireGeneration(expected.spatial != null && expected.spatial.rooms.Count > 0 &&
                JsonUtility.ToJson(expected.spatial) == JsonUtility.ToJson(actual.spatial),
                "learned rooms/player routes changed on full world reload");
            RequireGeneration(expected.motions.accepted == actual.motions.accepted && expected.motions.actions.Count == actual.motions.actions.Count,
                "saved dream action repertoire changed on reload");
            for (int j = 0; j < expected.motions.actions.Count; j++)
                RequireGeneration(DreamMotionEvolution.Signature(expected.motions.actions[j]) == DreamMotionEvolution.Signature(actual.motions.actions[j]),
                    "saved motion program changed on reload");
        }

        var beforeRooms = new List<BackroomsTopology.Key>();
        foreach (DreamCreatureRuntime runtime in dreamCreatures) beforeRooms.Add(DreamCreatureRoomAt(runtime.Agent.Position));
        MoveBackroomsPlayer(playerRoot.position + new Vector3(BackroomsChunkExtent * 7f, 0f, -BackroomsChunkExtent * 5f), 0f);
        RebaseBackroomsOriginIfNeeded();
        for (int i = 0; i < dreamCreatures.Count; i++)
            RequireGeneration(beforeRooms[i].Equals(DreamCreatureRoomAt(dreamCreatures[i].Agent.Position)), "floating-origin shift changes a creature's absolute room");
        for (int step = 0; step < 12; step++)
        {
            MoveBackroomsPlayer(playerRoot.position + new Vector3(BackroomsChunkExtent, 0f, step % 2 == 0 ? BackroomsChunkExtent : 0f), 0f);
            for (int frame = 0; frame < 5; frame++) TickBackroomsWorld();
            TickDreamCreatures(.05f);
            ReconcileDreamCreaturePopulation();
            RequireGeneration(dreamCreatures.Count <= DreamCreaturePopulationLimit &&
                dreamCreatureRoot.GetComponentsInChildren<DreamMonsterAgent>().Length == dreamCreatures.Count,
                "streaming leaked active creature objects");
            foreach (DreamCreatureRuntime runtime in dreamCreatures)
                RequireGeneration(IsDreamCreatureRoomLoaded(DreamCreatureRoomAt(runtime.Agent.Position)), "unloaded creature continued simulating");
        }
        RestoreBackroomsState(location);
        RestoreDreamCreatureState(evolved);
        Physics.SyncTransforms();
        Debug.Log($"DREAM_CREATURE_CHECK: album-derived rigs, actual capsule doors/walls, graph routing, {trials} proposals/{accepted} accepted, {performedEvolved.Count} evolved actions performed, pause/rollback, save and 12 streaming transitions passed.");
    }

    private void ValidateDreamCreatureGraphAndCollision()
    {
        CollectDreamCreatureLoadedRooms();
        int paths = 0;
        BackroomsTopology.Key from = dreamCreatureRoomScratch[0];
        foreach (BackroomsTopology.Key to in dreamCreatureRoomScratch)
        {
            List<BackroomsTopology.Key> path = FindDreamCreatureRoomPath(from, to);
            RequireGeneration(path != null && path.Count <= 400, "loaded room navigation is disconnected or unbounded");
            for (int i = 1; i < path.Count; i++)
            {
                long dx = path[i].X - path[i - 1].X, dz = path[i].Z - path[i - 1].Z;
                RequireGeneration(Math.Abs(dx) + Math.Abs(dz) == 1, "navigation cuts across room corners");
                int direction = dx == 1 ? BackroomsTopology.East : dx == -1 ? BackroomsTopology.West : dz == 1 ? BackroomsTopology.North : BackroomsTopology.South;
                RequireGeneration(CanDreamCreatureTraverse(path[i - 1], direction, out BackroomsTopology.Key next) && next.Equals(path[i]),
                    "navigation crosses a closed or unloaded doorway");
            }
            paths++;
        }
        RequireGeneration(paths >= 144, "navigation did not exercise the loaded neighborhood");
        foreach (DreamCreatureRuntime runtime in dreamCreatures) runtime.Agent.gameObject.SetActive(false);
        GameObject probeObject = null;
        try
        {
            bool found = false;
            BackroomsTopology.Key probeRoom = default;
            int open = 0, closed = 0;
            foreach (BackroomsTopology.Key room in dreamCreatureRoomScratch)
            {
                if (room.Equals(DreamCreatureRoomAt(playerRoot.position))) continue;
                int openCandidate = -1, closedCandidate = -1;
                for (int direction = 0; direction < 4; direction++)
                {
                    bool traversable = CanDreamCreatureTraverse(room, direction, out BackroomsTopology.Key adjacent);
                    if (traversable && !adjacent.Equals(DreamCreatureRoomAt(playerRoot.position))) openCandidate = direction;
                    else if (!traversable && IsDreamCreatureRoomLoaded(adjacent)) closedCandidate = direction;
                }
                if (openCandidate < 0 || closedCandidate < 0) continue;
                probeRoom = room; open = openCandidate; closed = closedCandidate; found = true; break;
            }
            RequireGeneration(found, "could not find open/closed physical room test case");
            foreach (DreamCreatureBodyKind kind in Enum.GetValues(typeof(DreamCreatureBodyKind)))
            {
                Vector3 start = DreamCreatureRoomCenter(probeRoom);
                Vector3 openDirection = new Vector3(BackroomsTopology.DeltaX[open], 0f, BackroomsTopology.DeltaZ[open]);
                Vector3 target = start + openDirection * BackroomsRoomSize;
                probeObject = new GameObject("Synthetic dream collision probe " + kind);
                DreamMonsterAgent probe = probeObject.AddComponent<DreamMonsterAgent>();
                probe.Initialize(new DreamCreatureMorphology { kind = kind, bodyRatio = 1.25f, widthRatio = 1.2f, limbRatio = 1.25f },
                    DreamMotionEvolution.CreateDefault(731), start, 731);
                var trackedProbe = new DreamCreatureRuntime { Agent = probe, LastPosition = start,
                    Lineage = new DreamCreatureLineage { id = 900 + (int)kind, spatial = new DreamSpatialMemory() } };
                ObserveDreamCreatureEnvironment(trackedProbe, DreamCreatureRoomAt(start), false, .05f);
                Physics.SyncTransforms();
                for (int tick = 0; tick < 2600 && DreamCreatureFlatDistance(probe.Position, target) > .12f; tick++)
                {
                    probe.Tick(.05f, target, true, start + Vector3.up * 10f, false);
                    ObserveDreamCreatureEnvironment(trackedProbe, DreamCreatureRoomAt(probe.Position), false, .05f);
                    trackedProbe.LastPosition = probe.Position;
                }
                RequireGeneration(DreamCreatureFlatDistance(probe.Position, target) <= .12f, "physical " + kind + " capsule cannot pass an open doorway");
                RequireGeneration(probe.Position.y > -.1f && probe.Position.y < .1f && probe.IsGrounded, "creature left its floor");
                RequireGeneration(trackedProbe.Lineage.spatial.rooms.Count >= 2,
                    "physical room crossing did not update bounded navigation memory");
                RequireGeneration(probe.MotionLibrary.learning.replay.Exists(experience => !experience.before.visible && experience.reward > .3f) ||
                    probe.MotionLibrary.learning.validation.Exists(experience => !experience.before.visible && experience.reward > .3f),
                    "physical discovery of a new room did not contribute its exploration reward");
                probe.ShiftOrigin(probe.Position - start);
                Vector3 closedDirection = new Vector3(BackroomsTopology.DeltaX[closed], 0f, BackroomsTopology.DeltaZ[closed]);
                Vector3 forbidden = start + closedDirection * BackroomsRoomSize;
                Physics.SyncTransforms();
                for (int tick = 0; tick < 1500; tick++) probe.Tick(.05f, forbidden, true, start + Vector3.up * 10f, false);
                var chunkKey = new BackroomsTopology.Key(BackroomsTopology.FloorDiv(probeRoom.X, BackroomsTopology.RoomsPerChunk),
                    BackroomsTopology.FloorDiv(probeRoom.Z, BackroomsTopology.RoomsPerChunk));
                int localX = (int)(probeRoom.X - chunkKey.X * BackroomsTopology.RoomsPerChunk);
                int localZ = (int)(probeRoom.Z - chunkKey.Z * BackroomsTopology.RoomsPerChunk);
                float wallOffset = backroomsChunks[chunkKey].Layout.WallOffset(localX, localZ, closed) *
                    (closed == BackroomsTopology.North || closed == BackroomsTopology.East ? 1f : -1f);
                RequireGeneration(Vector3.Dot(probe.Position - start, closedDirection) < BackroomsRoomSize * (.5f + wallOffset) - .15f && probe.CollisionStops > 0,
                    "physical " + kind + " capsule crossed a closed wall");
                probeObject.SetActive(false); Destroy(probeObject); probeObject = null;
            }
        }
        finally
        {
            if (probeObject != null) { probeObject.SetActive(false); Destroy(probeObject); }
            foreach (DreamCreatureRuntime runtime in dreamCreatures) runtime.Agent.gameObject.SetActive(true);
            Physics.SyncTransforms();
        }
    }

    public void PrepareDreamCreatureValidationView()
    {
        RequireGeneration(dreamCreatures.Count >= 3, "no creatures for the validation view");
        BackroomsTopology.Key room = DreamCreatureRoomAt(playerRoot.position);
        Vector3 center = DreamCreatureRoomCenter(room);
        MoveBackroomsPlayer(center + new Vector3(0f, .02f, -.92f), 0f);
        for (int i = 0; i < dreamCreatures.Count; i++)
        {
            DreamCreatureRuntime runtime = dreamCreatures[i];
            if (i >= 3) { runtime.Agent.gameObject.SetActive(false); continue; }
            Vector3 point = center + new Vector3((i - 1) * .63f, 0f, i == 1 ? .48f : .2f);
            runtime.Agent.ShiftOrigin(runtime.Agent.Position - point);
            runtime.Agent.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            for (int frame = 0; frame < 80; frame++) runtime.Agent.Tick(.025f, point, false, playerRoot.position, true);
        }
        Physics.SyncTransforms();
        playerCamera.transform.SetPositionAndRotation(center + new Vector3(0f, .63f, -1.04f),
            Quaternion.LookRotation(new Vector3(0f, -.11f, 1f)));
        playerCamera.fieldOfView = 77f;
        UpdateBackroomsAtmosphere();
        UpdateBackroomsLocalLights();
    }
}
#endif
