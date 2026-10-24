using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    // A bounded lineage archive persists learned movement programs, not photographs.
    [Serializable]
    private sealed class DreamCreaturePersistentData
    {
        public int version = 1;
        public bool paused;
        public float elapsed;
        public int morphologyTrials;
        public int morphologyAccepted;
        public int rollbacks;
        public int spawnSequence;
        public int nextEvolutionLineage;
        public List<DreamCreatureLineage> lineages = new List<DreamCreatureLineage>();
    }

    [Serializable]
    private sealed class DreamCreatureLineage
    {
        public int id;
        public DreamCreatureMorphology morphology;
        public DreamMotionLibrary motions;
        public bool hasPrevious;
        public DreamCreatureMorphology previousMorphology;
        public DreamMotionLibrary previousMotions;
        public bool hasPosition;
        public long roomX;
        public long roomZ;
    }

    private sealed class DreamCreatureRuntime
    {
        public DreamCreatureLineage Lineage;
        public DreamMonsterAgent Agent;
        public readonly Queue<Vector3> Waypoints = new Queue<Vector3>();
        public float RouteWait;
        public float StuckTime;
        public Vector3 LastPosition;
        public int RouteSequence;
        public DreamMonsterBehavior LastBehavior;
        public BackroomsTopology.Key PreviousDestination;
        public bool HasPreviousDestination;
    }

    private const int DreamCreaturePopulationLimit = 6;
    private const float DreamCreatureEvolutionInterval = 3f;
    private const float DreamCreatureSpawnDistance = 3.7f;
    private const float DreamCreatureSafeEvolutionDistance = 2.8f;
    private readonly List<DreamCreatureRuntime> dreamCreatures = new List<DreamCreatureRuntime>();
    private readonly List<BackroomsTopology.Key> dreamCreatureRoomScratch = new List<BackroomsTopology.Key>();
    private DreamCreaturePersistentData dreamCreatureState;
    private Transform dreamCreatureRoot;
    private float dreamCreatureSpawnTimer;
    private string dreamCreatureLastCreation = "正在生成相册皮肤与身体结构";
    private int DreamCreatureCount => dreamCreatures.Count;

    private bool DreamCreatureEvolutionPaused
    {
        get => dreamCreatureState != null && dreamCreatureState.paused;
        set { if (dreamCreatureState != null) { dreamCreatureState.paused = value; MarkDirty(); } }
    }

    private string DreamCreatureStatus
    {
        get
        {
            if (dreamCreatureState == null) return "梦魇尚未苏醒";
            int actions = 0, revision = 0, skins = 0, structures = 0;
            long accepted = 0, trials = 0;
            foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
            {
                if (lineage.motions != null)
                {
                    actions += lineage.motions.actions != null ? lineage.motions.actions.Count : 0;
                    accepted += lineage.motions.accepted;
                    trials += lineage.motions.trials;
                }
                revision = Mathf.Max(revision, lineage.morphology != null ? lineage.morphology.revision : 0);
                if (lineage.morphology?.surface != null) skins = Mathf.Max(skins, lineage.morphology.surface.generation);
                if (lineage.morphology?.bodyPlan != null) structures++;
            }
            return $"梦魇 {dreamCreatures.Count}/{DreamCreaturePopulationLimit}  外形代数 {revision}  动作 {actions}  通过 {accepted}/{trials}" +
                (dreamCreatureState.paused ? " · 暂停" : " · 持续创造") +
                $"\n皮肤代数 {skins} · 结构配方 {structures} · {dreamCreatureLastCreation}";
        }
    }

    private void InitializeDreamCreatures()
    {
        ResetDreamCreatures();
        if (!IsBackroomsWorld || !backroomsInitialized) return;
        dreamCreatureState = new DreamCreaturePersistentData();
        dreamCreatureLastCreation = "已生成皮肤与身体结构";
        for (int i = 0; i < DreamCreaturePopulationLimit; i++)
        {
            DreamCreatureMorphology morphology = CreateDreamCreatureMorphology(i);
            dreamCreatureState.lineages.Add(new DreamCreatureLineage
            {
                id = i,
                morphology = morphology,
                motions = DreamMotionEvolution.CreateDefault(morphology.seed)
            });
        }
        EnsureDreamCreatureRoot();
        ReconcileDreamCreaturePopulation();
    }

    private void ResetDreamCreatures()
    {
        if (dreamCreatureRoot != null)
        {
            dreamCreatureRoot.gameObject.SetActive(false);
            Destroy(dreamCreatureRoot.gameObject);
        }
        dreamCreatureRoot = null;
        dreamCreatures.Clear();
        dreamCreatureRoomScratch.Clear();
        dreamCreatureState = null;
        dreamCreatureSpawnTimer = 0f;
    }

    private void EnsureDreamCreatureRoot()
    {
        if (dreamCreatureRoot != null) return;
        dreamCreatureRoot = new GameObject("Evolving Dream Creatures").transform;
        dreamCreatureRoot.SetParent(backroomsRoot, false);
    }

    private void TickDreamCreatures(float deltaTime)
    {
        if (!IsBackroomsWorld || !backroomsInitialized || playerRoot == null) return;
        if (dreamCreatureState == null) InitializeDreamCreatures();
        float dt = Mathf.Clamp(deltaTime, 0f, 0.1f);
        RemoveUnloadedDreamCreatures();
        dreamCreatureSpawnTimer -= dt;
        if (dreamCreatureSpawnTimer <= 0f)
        {
            ReconcileDreamCreaturePopulation();
            dreamCreatureSpawnTimer = 0.75f;
        }
        foreach (DreamCreatureRuntime creature in dreamCreatures)
        {
            if (creature.Agent == null) continue;
            Vector3 position = creature.Agent.transform.position;
            BackroomsTopology.Key room = DreamCreatureRoomAt(position);
            // Chunk eviction precedes this tick; never simulate a capsule without its floor.
            if (!IsDreamCreatureRoomLoaded(room)) continue;
            creature.Lineage.roomX = room.X;
            creature.Lineage.roomZ = room.Z;
            creature.Lineage.hasPosition = true;
            bool visible = DreamCreatureSeesPlayer(creature);
            creature.RouteWait -= dt;
            while (creature.Waypoints.Count > 0 && DreamCreatureFlatDistance(position, creature.Waypoints.Peek()) < 0.08f)
                creature.Waypoints.Dequeue();
            if (creature.Waypoints.Count == 0 && creature.RouteWait <= 0f)
                PlanDreamCreatureRoute(creature, visible);
            bool hasWaypoint = creature.Waypoints.Count > 0;
            Vector3 waypoint = hasWaypoint ? creature.Waypoints.Peek() : position;
            if (hasWaypoint && !IsDreamCreatureRoomLoaded(DreamCreatureRoomAt(waypoint)))
            {
                creature.Waypoints.Clear();
                hasWaypoint = false;
            }
            creature.Agent.Tick(dt, waypoint, hasWaypoint, playerRoot.position, visible);
            DreamMonsterBehavior behavior = creature.Agent.CurrentBehavior;
            if (behavior != creature.LastBehavior)
            {
                creature.LastBehavior = behavior;
                if (behavior == DreamMonsterBehavior.Approach || behavior == DreamMonsterBehavior.Retreat ||
                    behavior == DreamMonsterBehavior.Avoid || behavior == DreamMonsterBehavior.Explore)
                {
                    // A behavior transition changes its route once, rather than replanning every frame.
                    creature.Waypoints.Clear();
                    creature.RouteWait = 0.15f;
                }
            }
            float moved = DreamCreatureFlatDistance(creature.LastPosition, creature.Agent.transform.position);
            creature.StuckTime = hasWaypoint && moved < 0.0005f ? creature.StuckTime + dt : 0f;
            creature.LastPosition = creature.Agent.transform.position;
            if (creature.StuckTime > 7f)
            {
                // Replan from the current room; never teleport through an obstacle to recover.
                creature.Waypoints.Clear();
                creature.RouteWait = 0.2f;
                creature.StuckTime = 0f;
            }
        }
        if (!dreamCreatureState.paused)
        {
            dreamCreatureState.elapsed += dt;
            if (dreamCreatureState.elapsed >= DreamCreatureEvolutionInterval)
            {
                dreamCreatureState.elapsed %= DreamCreatureEvolutionInterval;
                // Rasterize at most one creature's new skin/body per tick, rather than a burst of six.
                EvolveDreamCreaturePopulation(1);
            }
        }
    }

    private void ReconcileDreamCreaturePopulation()
    {
        if (dreamCreatureState == null || playerRoot == null) return;
        RemoveUnloadedDreamCreatures();
        EnsureDreamCreatureRoot();
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
        {
            if (dreamCreatures.Count >= DreamCreaturePopulationLimit) break;
            bool active = false;
            foreach (DreamCreatureRuntime current in dreamCreatures) if (current.Lineage.id == lineage.id) active = true;
            if (active || !TryFindDreamCreatureSpawn(lineage, out Vector3 spawn)) continue;
            var body = new GameObject("Dream creature " + lineage.id);
            body.transform.SetParent(dreamCreatureRoot, false);
            DreamMonsterAgent agent = body.AddComponent<DreamMonsterAgent>();
            agent.Initialize(lineage.morphology, lineage.motions, spawn, lineage.morphology.seed);
            DreamCreatureRuntime creature = new DreamCreatureRuntime
                { Lineage = lineage, Agent = agent, LastPosition = spawn, LastBehavior = agent.CurrentBehavior };
            dreamCreatures.Add(creature);
            lineage.hasPosition = true;
            BackroomsTopology.Key room = DreamCreatureRoomAt(spawn);
            lineage.roomX = room.X;
            lineage.roomZ = room.Z;
            dreamCreatureState.spawnSequence = DreamCreatureIncrement(dreamCreatureState.spawnSequence);
        }
    }

    private void RemoveUnloadedDreamCreatures()
    {
        for (int i = dreamCreatures.Count - 1; i >= 0; i--)
        {
            DreamCreatureRuntime runtime = dreamCreatures[i];
            if (runtime.Agent != null && IsDreamCreatureRoomLoaded(DreamCreatureRoomAt(runtime.Agent.transform.position))) continue;
            if (runtime.Agent != null)
            {
                runtime.Lineage.motions = runtime.Agent.CaptureMotionLibrary();
                runtime.Agent.gameObject.SetActive(false);
                Destroy(runtime.Agent.gameObject);
            }
            dreamCreatures.RemoveAt(i);
        }
    }

    private bool TryFindDreamCreatureSpawn(DreamCreatureLineage lineage, out Vector3 spawn)
    {
        if (lineage.hasPosition)
        {
            var previousRoom = new BackroomsTopology.Key(lineage.roomX, lineage.roomZ);
            if (IsDreamCreatureRoomLoaded(previousRoom))
            {
                Vector3 previous = DreamCreatureRoomCenter(previousRoom);
                if (IsDreamCreatureSpawnClear(previous)) { spawn = previous; return true; }
            }
        }
        CollectDreamCreatureLoadedRooms();
        int salt = unchecked(lineage.id * 71 + dreamCreatureState.spawnSequence * 17);
        dreamCreatureRoomScratch.Sort((a, b) =>
        {
            // Prefer the nearby loaded maze so encounters remain possible within its fog range.
            int aBand = DreamCreatureFlatDistance(DreamCreatureRoomCenter(a), playerRoot.position) <= 9f ? 0 : 1;
            int bBand = DreamCreatureFlatDistance(DreamCreatureRoomCenter(b), playerRoot.position) <= 9f ? 0 : 1;
            return aBand != bBand ? aBand.CompareTo(bBand) : BackroomsTopology.Hash(worldSeed, a.X, a.Z, salt)
                .CompareTo(BackroomsTopology.Hash(worldSeed, b.X, b.Z, salt));
        });
        foreach (BackroomsTopology.Key room in dreamCreatureRoomScratch)
        {
            Vector3 candidate = DreamCreatureRoomCenter(room);
            if (!IsDreamCreatureSpawnClear(candidate)) continue;
            spawn = candidate;
            return true;
        }
        spawn = Vector3.zero;
        return false;
    }

    private bool IsDreamCreatureSpawnClear(Vector3 point)
    {
        if (DreamCreatureRoomAt(point).Equals(DreamCreatureRoomAt(playerRoot.position)) ||
            DreamCreatureFlatDistance(point, playerRoot.position) < DreamCreatureSpawnDistance) return false;
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
            if (runtime.Agent != null && DreamCreatureFlatDistance(point, runtime.Agent.transform.position) < 1f) return false;
        // The floor is y=0. Keep the lower capsule above it while checking wall/prop clearance.
        return !Physics.CheckCapsule(point + Vector3.up * 0.28f, point + Vector3.up * 0.73f,
            0.25f, ~0, QueryTriggerInteraction.Ignore);
    }

    private void CollectDreamCreatureLoadedRooms()
    {
        dreamCreatureRoomScratch.Clear();
        foreach (BackroomsTopology.Key chunk in backroomsChunks.Keys)
            for (int z = 0; z < BackroomsTopology.RoomsPerChunk; z++)
            for (int x = 0; x < BackroomsTopology.RoomsPerChunk; x++)
                dreamCreatureRoomScratch.Add(new BackroomsTopology.Key(chunk.X * BackroomsTopology.RoomsPerChunk + x,
                    chunk.Z * BackroomsTopology.RoomsPerChunk + z));
    }

    private bool IsDreamCreatureRoomLoaded(BackroomsTopology.Key room)
    {
        return backroomsChunks.ContainsKey(new BackroomsTopology.Key(BackroomsTopology.FloorDiv(room.X, BackroomsTopology.RoomsPerChunk),
            BackroomsTopology.FloorDiv(room.Z, BackroomsTopology.RoomsPerChunk)));
    }

    private BackroomsTopology.Key DreamCreatureRoomAt(Vector3 position)
    {
        return new BackroomsTopology.Key(backroomsOrigin.X * BackroomsTopology.RoomsPerChunk + Mathf.FloorToInt(position.x / BackroomsRoomSize),
            backroomsOrigin.Z * BackroomsTopology.RoomsPerChunk + Mathf.FloorToInt(position.z / BackroomsRoomSize));
    }

    private Vector3 DreamCreatureRoomCenter(BackroomsTopology.Key room)
    {
        return new Vector3(((float)(room.X - backroomsOrigin.X * BackroomsTopology.RoomsPerChunk) + 0.5f) * BackroomsRoomSize, 0.02f,
            ((float)(room.Z - backroomsOrigin.Z * BackroomsTopology.RoomsPerChunk) + 0.5f) * BackroomsRoomSize);
    }

    private bool CanDreamCreatureTraverse(BackroomsTopology.Key room, int direction, out BackroomsTopology.Key next)
    {
        next = new BackroomsTopology.Key(room.X + BackroomsTopology.DeltaX[direction], room.Z + BackroomsTopology.DeltaZ[direction]);
        var chunkKey = new BackroomsTopology.Key(BackroomsTopology.FloorDiv(room.X, BackroomsTopology.RoomsPerChunk),
            BackroomsTopology.FloorDiv(room.Z, BackroomsTopology.RoomsPerChunk));
        if (!backroomsChunks.TryGetValue(chunkKey, out BackroomsChunkRuntime chunk) || !IsDreamCreatureRoomLoaded(next)) return false;
        int x = (int)(room.X - chunkKey.X * BackroomsTopology.RoomsPerChunk);
        int z = (int)(room.Z - chunkKey.Z * BackroomsTopology.RoomsPerChunk);
        return chunk.Layout.IsOpen(x, z, direction);
    }

    private void PlanDreamCreatureRoute(DreamCreatureRuntime creature, bool seesPlayer)
    {
        creature.RouteWait = 1.5f;
        Vector3 current = creature.Agent.transform.position;
        BackroomsTopology.Key from = DreamCreatureRoomAt(current);
        BackroomsTopology.Key playerRoom = DreamCreatureRoomAt(playerRoot.position);
        CollectDreamCreatureLoadedRooms();
        float playerDistance = DreamCreatureFlatDistance(current, playerRoot.position);
        DreamMonsterBehavior behavior = creature.Agent.CurrentBehavior;
        if (behavior == DreamMonsterBehavior.Approach && playerDistance < 2.2f) return;
        int routeSeed = unchecked(creature.Lineage.morphology.seed ^ ++creature.RouteSequence * 397);
        BackroomsTopology.Key destination = from;
        double best = double.NegativeInfinity;
        foreach (BackroomsTopology.Key candidate in dreamCreatureRoomScratch)
        {
            long manhattan = Math.Abs(candidate.X - from.X) + Math.Abs(candidate.Z - from.Z);
            if (candidate.Equals(from) || candidate.Equals(playerRoom) || manhattan > 6) continue;
            if (behavior == DreamMonsterBehavior.Avoid && creature.HasPreviousDestination && candidate.Equals(creature.PreviousDestination)) continue;
            Vector3 center = DreamCreatureRoomCenter(candidate);
            float playerGap = DreamCreatureFlatDistance(center, playerRoot.position);
            // Nearby beings move to other rooms instead of pinning the player in a doorway.
            double score = (BackroomsTopology.Hash(routeSeed, candidate.X, candidate.Z) % 10000) / 10000.0;
            if (behavior == DreamMonsterBehavior.Retreat || playerDistance < 1.6f)
                score += Math.Min(12f, playerGap) * 0.8f;
            else if (behavior == DreamMonsterBehavior.Approach && seesPlayer && playerGap > 1.7f)
                score += 8f / (1f + playerGap);
            if (score > best) { best = score; destination = candidate; }
        }
        if (destination.Equals(from)) return;
        List<BackroomsTopology.Key> path = FindDreamCreatureRoomPath(from, destination);
        if (path == null || path.Count < 2) return;
        creature.PreviousDestination = destination;
        creature.HasPreviousDestination = true;
        creature.Waypoints.Clear();
        // First align with the room center. Successive center/door/center segments cannot cut corners.
        creature.Waypoints.Enqueue(DreamCreatureRoomCenter(from));
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 previous = DreamCreatureRoomCenter(path[i - 1]);
            Vector3 next = DreamCreatureRoomCenter(path[i]);
            creature.Waypoints.Enqueue((previous + next) * 0.5f);
            creature.Waypoints.Enqueue(next);
        }
    }

    private List<BackroomsTopology.Key> FindDreamCreatureRoomPath(BackroomsTopology.Key from, BackroomsTopology.Key to)
    {
        if (!IsDreamCreatureRoomLoaded(from) || !IsDreamCreatureRoomLoaded(to)) return null;
        var previous = new Dictionary<BackroomsTopology.Key, BackroomsTopology.Key> { [from] = from };
        var queue = new Queue<BackroomsTopology.Key>();
        queue.Enqueue(from);
        // At most 25 chunks * 16 rooms. Search never creates geometry or explores unloaded addresses.
        while (queue.Count > 0 && previous.Count <= 400)
        {
            BackroomsTopology.Key room = queue.Dequeue();
            if (room.Equals(to))
            {
                var path = new List<BackroomsTopology.Key> { to };
                while (!room.Equals(from)) { room = previous[room]; path.Add(room); }
                path.Reverse();
                return path;
            }
            for (int direction = 0; direction < 4; direction++)
                if (CanDreamCreatureTraverse(room, direction, out BackroomsTopology.Key next) && !previous.ContainsKey(next))
                { previous[next] = room; queue.Enqueue(next); }
        }
        return null;
    }

    private bool DreamCreatureSeesPlayer(DreamCreatureRuntime creature)
    {
        Vector3 origin = creature.Agent.transform.position + Vector3.up * 0.48f;
        Vector3 target = playerRoot.position + Vector3.up * 0.45f;
        Vector3 delta = target - origin;
        float distance = delta.magnitude;
        if (distance > 10f || distance < 0.01f) return distance < 0.01f;
        RaycastHit[] hits = Physics.RaycastAll(origin, delta / distance, distance, ~0, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            if (hit.transform.IsChildOf(creature.Agent.transform) || hit.transform.IsChildOf(playerRoot)) continue;
            return false;
        }
        return true;
    }

    private void EvolveDreamCreaturePopulation(int candidateBudget = DreamCreaturePopulationLimit)
    {
        if (dreamCreatureState == null || dreamCreatureState.paused) return;
        int start = dreamCreatureState.nextEvolutionLineage;
        int processed = 0;
        for (int i = 0; i < dreamCreatures.Count && processed < Mathf.Clamp(candidateBudget, 1, DreamCreaturePopulationLimit); i++)
        {
            int index = (start + i) % dreamCreatures.Count;
            DreamCreatureRuntime runtime = dreamCreatures[index];
            if (runtime.Agent == null) continue;
            Vector3 position = runtime.Agent.transform.position;
            Vector3 center = DreamCreatureRoomCenter(DreamCreatureRoomAt(position));
            if (DreamCreatureFlatDistance(position, playerRoot.position) < DreamCreatureSafeEvolutionDistance ||
                DreamCreatureFlatDistance(position, center) > 0.6f || !runtime.Agent.IsGrounded) continue;
            processed++;
            dreamCreatureState.nextEvolutionLineage = (index + 1) % dreamCreatures.Count;
            DreamCreatureLineage lineage = runtime.Lineage;
            lineage.motions = runtime.Agent.CaptureMotionLibrary();
            DreamMotionLibrary candidate = DreamMotionEvolution.Clone(lineage.motions);
            bool motionAccepted = DreamMotionEvolution.TryEvolve(candidate, unchecked(worldSeed ^ lineage.morphology.seed));
            dreamCreatureState.morphologyTrials = DreamCreatureIncrement(dreamCreatureState.morphologyTrials);
            DreamCreatureMorphology morphology = MutateDreamCreatureMorphology(lineage.morphology, dreamCreatureState.morphologyTrials);
            // Agent validates all movement programs and its full body envelope before applying.
            if (runtime.Agent.ApplyEvolution(morphology, candidate))
            {
                bool newSkin = DreamSurfaceEvolution.Signature(morphology.surface) != DreamSurfaceEvolution.Signature(lineage.morphology.surface);
                bool newBody = DreamBodyPlanEvolution.Signature(morphology.bodyPlan) != DreamBodyPlanEvolution.Signature(lineage.morphology.bodyPlan);
                if (newSkin || newBody)
                    dreamCreatureLastCreation = $"生物 {lineage.id + 1}：" + (newSkin ? "新皮肤 " : "") + (newBody ? "新结构" : "");
                lineage.previousMorphology = CloneDreamCreatureMorphology(lineage.morphology);
                lineage.previousMotions = DreamMotionEvolution.Clone(lineage.motions);
                lineage.hasPrevious = true;
                lineage.morphology = runtime.Agent.CaptureMorphology();
                lineage.motions = runtime.Agent.CaptureMotionLibrary();
                dreamCreatureState.morphologyAccepted = DreamCreatureIncrement(dreamCreatureState.morphologyAccepted);
            }
            else if (!motionAccepted)
            {
                // Keep rejected-trial statistics even when the body update cannot be applied.
                lineage.motions.trials = candidate.trials;
                lineage.motions.rejected = candidate.rejected;
            }
        }
        MarkDirty();
    }

    private bool RollbackDreamCreatureEvolution()
    {
        if (dreamCreatureState == null) return false;
        bool changed = false;
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
        {
            if (!lineage.hasPrevious || lineage.previousMorphology == null || lineage.previousMotions == null) continue;
            DreamCreatureRuntime active = null;
            foreach (DreamCreatureRuntime runtime in dreamCreatures) if (runtime.Lineage.id == lineage.id) active = runtime;
            if (active != null && active.Agent != null)
            {
                Vector3 position = active.Agent.transform.position;
                if (DreamCreatureFlatDistance(position, playerRoot.position) < DreamCreatureSafeEvolutionDistance ||
                    DreamCreatureFlatDistance(position, DreamCreatureRoomCenter(DreamCreatureRoomAt(position))) > 0.6f) continue;
                if (!active.Agent.ApplyEvolution(lineage.previousMorphology, lineage.previousMotions)) continue;
            }
            lineage.morphology = CloneDreamCreatureMorphology(lineage.previousMorphology);
            lineage.motions = DreamMotionEvolution.Clone(lineage.previousMotions);
            lineage.previousMorphology = null;
            lineage.previousMotions = null;
            lineage.hasPrevious = false;
            changed = true;
        }
        if (changed)
        {
            dreamCreatureState.rollbacks = DreamCreatureIncrement(dreamCreatureState.rollbacks);
            dreamCreatureState.paused = true;
            MarkDirty();
        }
        return changed;
    }

    private void RebaseDreamCreatures(Vector3 shift)
    {
        foreach (DreamCreatureRuntime creature in dreamCreatures)
        {
            if (creature.Agent != null) creature.Agent.ShiftOrigin(shift);
            creature.LastPosition -= shift;
            Vector3[] waypoints = creature.Waypoints.ToArray();
            creature.Waypoints.Clear();
            foreach (Vector3 waypoint in waypoints) creature.Waypoints.Enqueue(waypoint - shift);
        }
    }

    private DreamCreaturePersistentData CaptureDreamCreatureState()
    {
        if (!IsBackroomsWorld || dreamCreatureState == null) return null;
        foreach (DreamCreatureRuntime runtime in dreamCreatures)
        {
            if (runtime.Agent == null) continue;
            runtime.Lineage.motions = runtime.Agent.CaptureMotionLibrary();
            BackroomsTopology.Key room = DreamCreatureRoomAt(runtime.Agent.transform.position);
            runtime.Lineage.roomX = room.X;
            runtime.Lineage.roomZ = room.Z;
            runtime.Lineage.hasPosition = true;
        }
        return CloneDreamCreatureState(dreamCreatureState);
    }

    private void RestoreDreamCreatureState(DreamCreaturePersistentData data)
    {
        ResetDreamCreatures();
        if (!IsBackroomsWorld || !backroomsInitialized) return;
        if (data == null || data.version != 1 || data.lineages == null || data.lineages.Count == 0)
        { InitializeDreamCreatures(); return; }
        dreamCreatureState = CloneDreamCreatureState(data);
        dreamCreatureLastCreation = "已从存档重建皮肤与结构";
        foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
        {
            EnsureDreamCreatureCreationRecipes(lineage.morphology);
            if (lineage.hasPrevious) EnsureDreamCreatureCreationRecipes(lineage.previousMorphology);
        }
        EnsureDreamCreatureRoot();
        ReconcileDreamCreaturePopulation();
    }

    private DreamCreaturePersistentData CloneDreamCreatureState(DreamCreaturePersistentData source)
    {
        var copy = new DreamCreaturePersistentData
        {
            paused = source.paused,
            elapsed = DreamCreatureFinite(source.elapsed) ? Mathf.Clamp(source.elapsed, 0f, DreamCreatureEvolutionInterval) : 0f,
            morphologyTrials = Mathf.Max(0, source.morphologyTrials),
            morphologyAccepted = Mathf.Clamp(source.morphologyAccepted, 0, Mathf.Max(0, source.morphologyTrials)),
            rollbacks = Mathf.Max(0, source.rollbacks),
            spawnSequence = Mathf.Max(0, source.spawnSequence),
            nextEvolutionLineage = Mathf.Clamp(source.nextEvolutionLineage, 0, DreamCreaturePopulationLimit - 1)
        };
        var seen = new HashSet<int>();
        if (source.lineages != null)
        {
            foreach (DreamCreatureLineage lineage in source.lineages)
            {
                if (copy.lineages.Count >= DreamCreaturePopulationLimit) break;
                if (lineage == null || lineage.id < 0 || lineage.id >= DreamCreaturePopulationLimit || !seen.Add(lineage.id)) continue;
                copy.lineages.Add(new DreamCreatureLineage
                {
                    id = lineage.id,
                    morphology = CloneDreamCreatureMorphology(lineage.morphology ?? CreateDreamCreatureMorphology(lineage.id)),
                    motions = DreamMotionEvolution.Clone(lineage.motions),
                    hasPrevious = lineage.hasPrevious && lineage.previousMorphology != null && lineage.previousMotions != null,
                    previousMorphology = lineage.hasPrevious && lineage.previousMorphology != null ? CloneDreamCreatureMorphology(lineage.previousMorphology) : null,
                    previousMotions = lineage.hasPrevious && lineage.previousMotions != null ? DreamMotionEvolution.Clone(lineage.previousMotions) : null,
                    hasPosition = lineage.hasPosition && Math.Abs((double)lineage.roomX) < long.MaxValue / 8.0 && Math.Abs((double)lineage.roomZ) < long.MaxValue / 8.0,
                    roomX = lineage.roomX,
                    roomZ = lineage.roomZ
                });
            }
        }
        for (int id = 0; copy.lineages.Count < DreamCreaturePopulationLimit && id < DreamCreaturePopulationLimit; id++)
        {
            if (seen.Contains(id)) continue;
            DreamCreatureMorphology morphology = CreateDreamCreatureMorphology(id);
            copy.lineages.Add(new DreamCreatureLineage { id = id, morphology = morphology, motions = DreamMotionEvolution.CreateDefault(morphology.seed) });
        }
        return copy;
    }

    private DreamCreatureMorphology CreateDreamCreatureMorphology(int index)
    {
        int seed = unchecked((int)BackroomsTopology.Hash(worldSeed, index, 991, 1807));
        var rng = new System.Random(seed);
        var morphology = new DreamCreatureMorphology
        {
            kind = (DreamCreatureBodyKind)(index % 3),
            bodyRatio = 0.9f + (float)rng.NextDouble() * 0.25f,
            limbRatio = 0.85f + (float)rng.NextDouble() * 0.3f,
            headRatio = 0.85f + (float)rng.NextDouble() * 0.35f,
            widthRatio = 0.85f + (float)rng.NextDouble() * 0.3f,
            bodyColor = Color.Lerp(new Color(0.13f, 0.12f, 0.09f), new Color(0.6f, 0.52f, 0.34f), (float)rng.NextDouble()),
            accentColor = new Color(0.82f, 0.69f, 0.42f),
            pattern = index % 5,
            seed = seed,
            revision = 0
        };
        AlbumCreatureSeed[] subjects = keywordProfile != null && keywordProfile.albumDream != null ? keywordProfile.albumDream.creatureSeeds : null;
        if (subjects != null && subjects.Length > 0)
        {
            AlbumCreatureSeed subject = subjects[index % subjects.Length];
            if (subject != null)
            {
                morphology.kind = subject.kind == "human" ? DreamCreatureBodyKind.Human :
                    subject.kind == "bird" ? DreamCreatureBodyKind.Bird : DreamCreatureBodyKind.Quadruped;
                if (subject.proportionsMeasured)
                {
                    morphology.bodyRatio = Mathf.Lerp(0.82f, 1.2f, Mathf.InverseLerp(0.2f, 3f, subject.bodyAspect));
                    morphology.limbRatio = Mathf.Lerp(0.78f, 1.22f, Mathf.InverseLerp(0.2f, 1.5f, subject.limbRatio));
                }
                morphology.bodyColor = new Color(subject.colorR, subject.colorG, subject.colorB, 1f);
                morphology.accentColor = Color.Lerp(new Color(1f - subject.colorR, 1f - subject.colorG, 1f - subject.colorB), Color.white, 0.25f);
                morphology.pattern = subject.pattern;
                morphology.seed = unchecked(seed ^ subject.signature);
            }
        }
        EnsureDreamCreatureCreationRecipes(morphology);
        return CloneDreamCreatureMorphology(morphology);
    }

    private void EnsureDreamCreatureCreationRecipes(DreamCreatureMorphology morphology)
    {
        if (morphology == null) return;
        AlbumDreamProfile inspiration = IsAlbumDreamWorld ? keywordProfile.albumDream : null;
        if (!DreamSurfaceEvolution.IsValid(morphology.surface))
            morphology.surface = DreamSurfaceEvolution.Create(inspiration, morphology.seed, morphology.bodyColor, morphology.accentColor);
        if (!DreamBodyPlanEvolution.IsValid(morphology.bodyPlan))
            morphology.bodyPlan = DreamBodyPlanEvolution.Create(morphology.kind, inspiration, morphology.seed);
    }

    private static DreamCreatureMorphology CloneDreamCreatureMorphology(DreamCreatureMorphology source)
    {
        source = source ?? new DreamCreatureMorphology();
        Color body = source.bodyColor, accent = source.accentColor;
        return new DreamCreatureMorphology
        {
            kind = Enum.IsDefined(typeof(DreamCreatureBodyKind), source.kind) ? source.kind : DreamCreatureBodyKind.Human,
            bodyRatio = DreamCreatureBound(source.bodyRatio, 0.75f, 1.25f),
            limbRatio = DreamCreatureBound(source.limbRatio, 0.75f, 1.25f),
            headRatio = DreamCreatureBound(source.headRatio, 0.75f, 1.25f),
            widthRatio = DreamCreatureBound(source.widthRatio, 0.75f, 1.2f),
            bodyColor = new Color(DreamCreatureBound(body.r, 0.03f, 1f), DreamCreatureBound(body.g, 0.03f, 1f), DreamCreatureBound(body.b, 0.03f, 1f), 1f),
            accentColor = new Color(DreamCreatureBound(accent.r, 0.03f, 1f), DreamCreatureBound(accent.g, 0.03f, 1f), DreamCreatureBound(accent.b, 0.03f, 1f), 1f),
            pattern = Mathf.Clamp(source.pattern, 0, 7),
            seed = source.seed,
            revision = Mathf.Max(0, source.revision),
            surface = DreamSurfaceEvolution.Clone(source.surface),
            bodyPlan = DreamBodyPlanEvolution.Clone(source.bodyPlan)
        };
    }

    private static DreamCreatureMorphology MutateDreamCreatureMorphology(DreamCreatureMorphology source, int trial)
    {
        DreamCreatureMorphology result = CloneDreamCreatureMorphology(source);
        var rng = new System.Random(unchecked(source.seed ^ trial * 7919));
        float delta = (float)(rng.NextDouble() * 0.16 - 0.08);
        switch (rng.Next(5))
        {
            case 0: result.bodyRatio += delta; break;
            case 1: result.limbRatio += delta; break;
            case 2: result.headRatio += delta; break;
            case 3: result.widthRatio += delta; break;
            default:
                result.pattern = (result.pattern + 1 + rng.Next(7)) % 8;
                result.accentColor = Color.Lerp(result.accentColor, new Color((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble()), 0.12f);
                break;
        }
        result.revision = DreamCreatureIncrement(result.revision);
        DreamSurfaceEvolution.TryEvolve(result.surface, unchecked(source.seed ^ trial * 271));
        DreamBodyPlanEvolution.TryEvolve(result.bodyPlan, unchecked(source.seed ^ trial * 619));
        return CloneDreamCreatureMorphology(result);
    }

    private static bool DreamCreatureFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static float DreamCreatureBound(float value, float low, float high) => DreamCreatureFinite(value) ? Mathf.Clamp(value, low, high) : Mathf.Clamp(1f, low, high);
    private static int DreamCreatureIncrement(int value) => value < int.MaxValue ? value + 1 : int.MaxValue;
    private static float DreamCreatureFlatDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
