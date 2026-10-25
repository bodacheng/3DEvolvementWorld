using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    // Six actors are simulated at once; dormant individuals are paged to the
    // world's creature archive rather than discarded as the player explores.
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
        public string archiveId;
        public List<DreamCreatureLineage> lineages = new List<DreamCreatureLineage>();
    }

    [Serializable]
    private sealed class DreamCreatureLineage
    {
        public int id;
        public string individualId;
        public string parentIndividualId;
        public int branchSeed;
        public int encounters;
        public int inheritedGeneration;
        public DreamCreatureMorphology morphology;
        public DreamMotionLibrary motions;
        public bool hasPrevious;
        public DreamCreatureMorphology previousMorphology;
        public DreamMotionLibrary previousMotions;
        public DreamSpatialMemory previousSpatial;
        public bool hasPosition;
        public long roomX;
        public long roomZ;
        public DreamSpatialMemory spatial;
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
        public bool HasNavigationRoom, HasObservedRoom;
        public BackroomsTopology.Key NavigationRoom, ObservedRoom;
        public Vector3 PreviousObservedPlayerPosition;
    }

    private const int DreamCreaturePopulationLimit = 6;
    private const float DreamCreatureEvolutionInterval = .8f;
    private const float DreamCreatureSpawnDistance = 3.7f;
    private const float DreamCreatureSafeEvolutionDistance = 2.8f;
    private readonly List<DreamCreatureRuntime> dreamCreatures = new List<DreamCreatureRuntime>();
    private readonly List<BackroomsTopology.Key> dreamCreatureRoomScratch = new List<BackroomsTopology.Key>();
    private DreamCreaturePersistentData dreamCreatureState;
    private Transform dreamCreatureRoot;
    private float dreamCreatureSpawnTimer;
    private string dreamCreatureLastCreation = "小球幼体正在分化躯干、头部与肢体";
    private int DreamCreatureCount => dreamCreatures.Count;

    private bool DreamCreatureEvolutionPaused
    {
        get => dreamCreatureState != null && dreamCreatureState.paused;
        set {
            if (dreamCreatureState == null) return;
            dreamCreatureState.paused = value;
            foreach (DreamCreatureRuntime runtime in dreamCreatures)
                if (runtime.Agent != null) runtime.Agent.LearningEnabled = !value;
            MarkDirty();
        }
    }

    private string DreamCreatureStatus
    {
        get
        {
            if (dreamCreatureState == null) return "梦魇尚未苏醒";
            int actions = 0, revision = 0, skins = 0, cells = 0, cellLinks = 0, neurons = 0, synapses = 0, behaviors = 7;
            int appendages = 0, trainedAppendages = 0;
            long appendageUses = 0;
            long cellLearning = 0;
            long accepted = 0, trials = 0, experiences = 0, rewarded = 0;
            foreach (DreamCreatureLineage lineage in dreamCreatureState.lineages)
            {
                if (lineage.motions != null)
                {
                    DreamMonsterAgent active = null;
                    foreach (DreamCreatureRuntime creature in dreamCreatures)
                        if (creature.Lineage.id == lineage.id) { active = creature.Agent; break; }
                    experiences += active != null ? active.LearningTransitions : lineage.motions.learning?.transitions ?? 0;
                    rewarded += active != null ? active.RewardedLearningTransitions : lineage.motions.learning?.rewardedTransitions ?? 0;
                    actions += lineage.motions.actions != null ? lineage.motions.actions.Count : 0;
                    accepted += lineage.motions.accepted;
                    trials += lineage.motions.trials;
                    if (lineage.motions.brain != null) {
                        neurons += lineage.motions.brain.neurons.Count;
                        synapses += lineage.motions.brain.synapses.Count;
                        behaviors = Mathf.Max(behaviors, DreamNeuralEvolution.AvailableBehaviors(lineage.motions.brain));
                    }
                }
                revision = Mathf.Max(revision, lineage.morphology != null ? lineage.morphology.revision : 0);
                if (lineage.morphology?.surface != null) skins = Mathf.Max(skins, lineage.morphology.surface.generation);
                DreamMonsterAgent live = null;
                foreach (DreamCreatureRuntime creature in dreamCreatures)
                    if (creature.Lineage.id == lineage.id) { live = creature.Agent; break; }
                cells += live != null ? live.CellCount : lineage.morphology?.cellBody?.cells.Count ?? 0;
                cellLinks += live != null ? live.CellLinkCount : lineage.morphology?.cellBody?.links.Count ?? 0;
                cellLearning += live != null ? live.CellLearningUpdates : 0;
                if (live != null) {
                    appendages += live.AppendageCount;
                    trainedAppendages += live.TrainedAppendageCount;
                    appendageUses += live.AppendageUseCount;
                }
            }
            return $"梦魇 {dreamCreatures.Count}/{DreamCreaturePopulationLimit}  外形代数 {revision}  动作 {actions}  通过 {accepted}/{trials}" +
                (dreamCreatureState.paused ? " · 暂停" : " · 持续创造") +
                $"\n神经元 {neurons} · 突触 {synapses} · 行为种类 {behaviors}/12" +
                $"\n学习经历 {experiences} · 获得正向反馈 {rewarded}" +
                $"\n小球细胞 {cells} · 传导连接 {cellLinks} · 细胞学习更新 {cellLearning}" +
                $"\n新增肢体 {appendages} · 已掌握 {trainedAppendages} · 实际使用 {appendageUses}" +
                $"\n皮肤代数 {skins} · {dreamCreatureLastCreation}";
        }
    }

    private void InitializeDreamCreatures()
    {
        ResetDreamCreatures();
        if (!IsBackroomsWorld || !backroomsInitialized) return;
        dreamCreatureState = new DreamCreaturePersistentData();
        EnsureDreamCreatureArchiveIdentity();
        dreamCreatureLastCreation = "已生成细胞幼体，成长后形成完整生物形态";
        for (int i = 0; i < DreamCreaturePopulationLimit; i++)
        {
            DreamCreatureMorphology morphology = CreateDreamCreatureMorphology(i);
            dreamCreatureState.lineages.Add(new DreamCreatureLineage
            {
                id = i,
                morphology = morphology,
                motions = DreamMotionEvolution.CreateDefault(morphology.seed),
                spatial = new DreamSpatialMemory()
            });
        }
        EnsureDreamCreatureRoot();
        ReconcileDreamCreaturePopulation();
    }

    private void ResetDreamCreatures()
    {
        ResetDreamCreatureArchiveCache();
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
            creature.Agent.LearningEnabled = !dreamCreatureState.paused;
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
            // Inspect after movement, before LastPosition advances, so room-entry
            // rewards reflect actual travel rather than a zero-length old sample.
            ObserveDreamCreatureEnvironment(creature, DreamCreatureRoomAt(creature.Agent.Position), visible, dt);
            DreamMonsterBehavior behavior = creature.Agent.CurrentBehavior;
            if (behavior != creature.LastBehavior)
            {
                creature.LastBehavior = behavior;
                if (DreamMotionEvolution.IsMovingBehavior(behavior))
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
        for (int slot = 0; slot < dreamCreatureState.lineages.Count; slot++)
        {
            if (dreamCreatures.Count >= DreamCreaturePopulationLimit) break;
            DreamCreatureLineage lineage = dreamCreatureState.lineages[slot];
            EnsureDreamCreatureIdentity(lineage);
            bool active = false;
            foreach (DreamCreatureRuntime current in dreamCreatures)
                if (current.Lineage.id == lineage.id || current.Lineage.individualId == lineage.individualId) active = true;
            if (active) continue;
            Vector3 spawn;
            bool movedToNewRegion = lineage.hasPosition && !IsDreamCreatureRoomLoaded(new BackroomsTopology.Key(lineage.roomX, lineage.roomZ));
            if (movedToNewRegion) {
                // A dormant original stays at its last room. New regions inherit
                // an evolved relative instead of teleporting/restarting that original.
                if (!dreamCreatureArchived.Contains(lineage.individualId) && !ArchiveDreamCreature(lineage)) continue;
                if (TryFindArchivedDreamCreature(lineage.id, out DreamCreatureLineage resident, out spawn)) {
                    lineage = resident;
                } else {
                    DreamCreatureLineage branch = ForkDreamCreatureLineage(lineage);
                    if (!TryFindDreamCreatureSpawn(branch, out spawn)) continue;
                    lineage = branch;
                }
                dreamCreatureState.lineages[slot] = lineage;
            } else if (!TryFindDreamCreatureSpawn(lineage, out spawn)) continue;
            var body = new GameObject("Dream creature " + lineage.individualId.Substring(0, 8));
            body.transform.SetParent(dreamCreatureRoot, false);
            DreamMonsterAgent agent = body.AddComponent<DreamMonsterAgent>();
            agent.Initialize(lineage.morphology, lineage.motions, spawn, lineage.morphology.seed);
            agent.LearningEnabled = !dreamCreatureState.paused;
            DreamCreatureRuntime creature = new DreamCreatureRuntime
                { Lineage = lineage, Agent = agent, LastPosition = spawn, LastBehavior = agent.CurrentBehavior };
            dreamCreatures.Add(creature);
            lineage.hasPosition = true;
            BackroomsTopology.Key room = DreamCreatureRoomAt(spawn);
            lineage.roomX = room.X;
            lineage.roomZ = room.Z;
            lineage.encounters = DreamCreatureIncrement(lineage.encounters);
            dreamCreatureArchived.Remove(lineage.individualId);
            if (lineage.encounters > 1)
                dreamCreatureLastCreation = $"重逢个体 {lineage.individualId.Substring(0, 6)} · 保留第 {lineage.morphology.cellBody.generation} 代与学习记录";
            else if (!string.IsNullOrEmpty(lineage.parentIndividualId))
                dreamCreatureLastCreation = $"继承分支 {lineage.individualId.Substring(0, 6)} · 继承第 {lineage.inheritedGeneration} 代，继续探索新结构";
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
                runtime.Lineage.morphology = runtime.Agent.CaptureMorphology();
                BackroomsTopology.Key room = DreamCreatureRoomAt(runtime.Agent.Position);
                runtime.Lineage.roomX = room.X; runtime.Lineage.roomZ = room.Z; runtime.Lineage.hasPosition = true;
                ArchiveDreamCreature(runtime.Lineage);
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
        CollectDreamCreatureLoadedRooms();
        bool knowsObserver = seesPlayer;
        Vector3 observer = current;
        float observationAge = 0f;
        if (seesPlayer) observer = playerRoot.position;
        else knowsObserver = creature.Agent.TryGetRememberedObserver(out observer, out _, out observationAge);
        BackroomsTopology.Key playerRoom = knowsObserver ? DreamCreatureRoomAt(observer) : default;
        BackroomsTopology.Key searchRoom = playerRoom;
        bool predictsExit = !seesPlayer && knowsObserver && TryPredictObservedPlayerExit(creature.Lineage, playerRoom, out searchRoom);
        float playerDistance = knowsObserver ? DreamCreatureFlatDistance(current, observer) : float.PositiveInfinity;
        DreamMonsterBehavior behavior = creature.Agent.CurrentBehavior;
        if (behavior == DreamMonsterBehavior.Approach && playerDistance < 2.2f) return;
        int routeSeed = unchecked(creature.Lineage.morphology.seed ^ ++creature.RouteSequence * 397);
        BackroomsTopology.Key destination = from;
        double best = double.NegativeInfinity;
        foreach (BackroomsTopology.Key candidate in dreamCreatureRoomScratch)
        {
            long manhattan = Math.Abs(candidate.X - from.X) + Math.Abs(candidate.Z - from.Z);
            if (candidate.Equals(from) || (seesPlayer && candidate.Equals(playerRoom)) || manhattan > 6) continue;
            if (behavior == DreamMonsterBehavior.Avoid && creature.HasPreviousDestination && candidate.Equals(creature.PreviousDestination)) continue;
            Vector3 center = DreamCreatureRoomCenter(candidate);
            float playerGap = knowsObserver ? DreamCreatureFlatDistance(center, observer) : 10f;
            // Nearby beings move to other rooms instead of pinning the player in a doorway.
            double score = (BackroomsTopology.Hash(routeSeed, candidate.X, candidate.Z) % 10000) / 10000.0;
            if (knowsObserver && (behavior == DreamMonsterBehavior.Retreat || playerDistance < 1.6f))
                score += Math.Min(12f, playerGap) * 0.8f;
            else if ((behavior == DreamMonsterBehavior.Approach || behavior == DreamMonsterBehavior.Stalk) && seesPlayer && playerGap > 1.7f)
                score += 8f / (1f + playerGap);
            else if (behavior == DreamMonsterBehavior.Circle && seesPlayer) {
                // Room graph waypoints produce a lateral orbit without cutting through walls.
                Vector3 radial = current - observer;
                Vector3 tangent = new Vector3(-radial.z, 0f, radial.x).normalized;
                score += Vector3.Dot((center - current).normalized, tangent) * 3f - Mathf.Abs(playerGap - 4f) * .45f;
            } else if (behavior == DreamMonsterBehavior.Forage) score -= manhattan * .35f;
            if (!seesPlayer && knowsObserver && (behavior == DreamMonsterBehavior.Approach ||
                behavior == DreamMonsterBehavior.Stalk || behavior == DreamMonsterBehavior.Explore)) {
                Vector3 searchTarget = predictsExit ? DreamCreatureRoomCenter(searchRoom) : observer;
                score += 5f / (1f + DreamCreatureFlatDistance(center, searchTarget)) * Mathf.Clamp01(1f - observationAge / 8f);
            }
            if (behavior == DreamMonsterBehavior.Explore || behavior == DreamMonsterBehavior.Forage)
                score += .8f / (1f + DreamRoomVisits(creature.Lineage.spatial, candidate));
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
            // Every accepted vertex already fits the unchanged capsule at every pose.
            // Grounding is sufficient: observers can now see evolution while the
            // creature crosses a room, rather than only at a distant room center.
            bool safeAppearance = runtime.Agent.IsGrounded;
            processed++;
            dreamCreatureState.nextEvolutionLineage = (index + 1) % dreamCreatures.Count;
            DreamCreatureLineage lineage = runtime.Lineage;
            lineage.motions = runtime.Agent.CaptureMotionLibrary();
            lineage.morphology = runtime.Agent.CaptureMorphology();
            DreamMotionLibrary candidate = DreamMotionEvolution.Clone(lineage.motions);
            bool motionAccepted = DreamMotionEvolution.TryEvolve(candidate, unchecked(worldSeed ^ lineage.morphology.seed));
            // Neural circuits and actions continue evolving in motion or near the observer.
            // Geometry stays inside the same validated collision envelope.
            DreamCreatureMorphology morphology = CloneDreamCreatureMorphology(lineage.morphology);
            if (safeAppearance) {
                dreamCreatureState.morphologyTrials = DreamCreatureIncrement(dreamCreatureState.morphologyTrials);
                morphology = MutateDreamCreatureMorphology(lineage.morphology, unchecked(dreamCreatureState.morphologyTrials ^ lineage.branchSeed));
            }
            // Agent validates all movement programs and its full body envelope before applying.
            if (runtime.Agent.ApplyEvolution(morphology, candidate))
            {
                bool newSkin = DreamSurfaceEvolution.Signature(morphology.surface) != DreamSurfaceEvolution.Signature(lineage.morphology.surface);
                bool newBody = DreamCellBodyEvolution.Signature(morphology.cellBody) != DreamCellBodyEvolution.Signature(lineage.morphology.cellBody);
                if (newSkin || newBody)
                    dreamCreatureLastCreation = $"生物 {lineage.id + 1}：{DreamCreatureAnatomyLabel(morphology.cellBody)} · {runtime.Agent.CellCount} 个小球";
                lineage.previousMorphology = CloneDreamCreatureMorphology(lineage.morphology);
                lineage.previousMotions = DreamMotionEvolution.Clone(lineage.motions);
                lineage.previousSpatial = CloneDreamSpatialMemory(lineage.spatial);
                lineage.hasPrevious = true;
                lineage.morphology = runtime.Agent.CaptureMorphology();
                lineage.motions = runtime.Agent.CaptureMotionLibrary();
                if (safeAppearance) dreamCreatureState.morphologyAccepted = DreamCreatureIncrement(dreamCreatureState.morphologyAccepted);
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
                if (!active.Agent.IsGrounded) continue;
                if (!active.Agent.ApplyEvolution(lineage.previousMorphology, lineage.previousMotions, preserveCellLearning: false)) continue;
            }
            lineage.morphology = CloneDreamCreatureMorphology(lineage.previousMorphology);
            lineage.motions = DreamMotionEvolution.Clone(lineage.previousMotions);
            lineage.spatial = CloneDreamSpatialMemory(lineage.previousSpatial);
            if (active != null) {
                active.HasNavigationRoom = active.HasObservedRoom = false;
                active.Waypoints.Clear();
                active.RouteWait = 0f;
            }
            lineage.previousMorphology = null;
            lineage.previousMotions = null;
            lineage.previousSpatial = null;
            lineage.hasPrevious = false;
            changed = true;
        }
        if (changed)
        {
            dreamCreatureState.rollbacks = DreamCreatureIncrement(dreamCreatureState.rollbacks);
            DreamCreatureEvolutionPaused = true;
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
            creature.HasObservedRoom = false;
            creature.HasNavigationRoom = false;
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
            runtime.Lineage.morphology = runtime.Agent.CaptureMorphology();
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
        EnsureDreamCreatureArchiveIdentity();
        dreamCreatureLastCreation = "已恢复生物形态、发育阶段与已学连接";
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
            nextEvolutionLineage = Mathf.Clamp(source.nextEvolutionLineage, 0, DreamCreaturePopulationLimit - 1),
            archiveId = IsCreatureArchiveId(source.archiveId) ? source.archiveId : Guid.NewGuid().ToString("N")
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
                    individualId = lineage.individualId,
                    parentIndividualId = lineage.parentIndividualId,
                    branchSeed = lineage.branchSeed,
                    encounters = Mathf.Max(0, lineage.encounters),
                    inheritedGeneration = Mathf.Max(0, lineage.inheritedGeneration),
                    morphology = CloneDreamCreatureMorphology(lineage.morphology ?? CreateDreamCreatureMorphology(lineage.id)),
                    motions = DreamMotionEvolution.Clone(lineage.motions),
                    spatial = CloneDreamSpatialMemory(lineage.spatial),
                    hasPrevious = lineage.hasPrevious && lineage.previousMorphology != null && lineage.previousMotions != null,
                    previousMorphology = lineage.hasPrevious && lineage.previousMorphology != null ? CloneDreamCreatureMorphology(lineage.previousMorphology) : null,
                    previousMotions = lineage.hasPrevious && lineage.previousMotions != null ? DreamMotionEvolution.Clone(lineage.previousMotions) : null,
                    previousSpatial = lineage.hasPrevious ? CloneDreamSpatialMemory(lineage.previousSpatial) : null,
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
            copy.lineages.Add(new DreamCreatureLineage { id = id, morphology = morphology,
                motions = DreamMotionEvolution.CreateDefault(morphology.seed), spatial = new DreamSpatialMemory() });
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
        if (!DreamCellBodyEvolution.IsValid(morphology.cellBody))
            morphology.cellBody = DreamCellBodyEvolution.Create(morphology.seed, inspiration, morphology.kind);
        else
            DreamCellBodyEvolution.UpgradeLegacy(morphology.cellBody, morphology.kind);
    }

    private static string DreamCreatureAnatomyLabel(DreamCellBodyGenome body)
    {
        if (body == null) return "细胞幼体";
        if (body.maturity >= .99f) {
            int trained = 0;
            if (body.adaptation?.appendages != null) foreach (DreamCellAppendage limb in body.adaptation.appendages)
                if (limb.state == DreamAppendageState.Retained) trained++;
            return $"持续演化第 {body.generation} 代 · 新肢体 {body.adaptation?.appendages?.Count ?? 0}（掌握 {trained}）";
        }
        string form = body.anatomy == DreamCreatureBodyKind.Human ? "人形" :
            body.anatomy == DreamCreatureBodyKind.Quadruped ? "四足" : "有翼";
        string stage = body.maturity < .34f ? "幼体" : "肢体分化";
        return $"{form} · {stage} {Mathf.RoundToInt(body.maturity * 100f)}%";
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
            bodyPlan = DreamBodyPlanEvolution.Clone(source.bodyPlan),
            cellBody = DreamCellBodyEvolution.Clone(source.cellBody)
        };
    }

    private static DreamCreatureMorphology MutateDreamCreatureMorphology(DreamCreatureMorphology source, int trial)
    {
        DreamCreatureMorphology result = CloneDreamCreatureMorphology(source);
        var rng = new System.Random(unchecked(source.seed ^ trial * 7919));
        // Cells differentiate toward a coherent head, torso and jointed limbs;
        // growth preserves useful synapses instead of replacing the learned body.
        DreamCellBodyEvolution.TryEvolve(result.cellBody, unchecked(source.seed ^ trial * 619));
        result.pattern = (result.pattern + 1 + rng.Next(7)) % 8;
        result.accentColor = Color.Lerp(result.accentColor, new Color((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble()), .3f);
        result.revision = DreamCreatureIncrement(result.revision);
        DreamSurfaceEvolution.TryEvolve(result.surface, unchecked(source.seed ^ trial * 271));
        return CloneDreamCreatureMorphology(result);
    }

    private static bool DreamCreatureFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static float DreamCreatureBound(float value, float low, float high) => DreamCreatureFinite(value) ? Mathf.Clamp(value, low, high) : Mathf.Clamp(1f, low, high);
    private static int DreamCreatureIncrement(int value) => value < int.MaxValue ? value + 1 : int.MaxValue;
    private static float DreamCreatureFlatDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
