#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Kept in the runtime assembly so checks exercise the actual private generator,
// rather than a copied implementation. No test code is included in player builds.
public sealed partial class EvolvingVoxelGame
{
    private static void RequireGeneration(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Generation check failed: " + message);
    }

    public static void ValidateGeneratorAlgorithms()
    {
        Material opaque = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(WorldAssets.OpaquePath);
        Material emissive = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(WorldAssets.EmissivePath);
        RequireGeneration(opaque != null && emissive != null && opaque.shader != null && opaque.shader == emissive.shader &&
            opaque.shader.name == "Universal Render Pipeline/Lit", "procedural player shader dependencies are missing");
        RequireGeneration(!opaque.IsKeywordEnabled("_EMISSION") && emissive.IsKeywordEnabled("_EMISSION") &&
            emissive.GetColor("_EmissionColor").maxColorComponent > 0f, "opaque/emission build variants are not retained");
        int chunksChecked = 0;
        int concaveRooms = 0;
        var roomSizes = new HashSet<int>();
        var roomAreas = new HashSet<int>();
        foreach (int seed in new[] { 1, 42, -987, int.MaxValue })
        for (long cz = -6; cz <= 6; cz++)
        for (long cx = -6; cx <= 6; cx++)
        {
            var key = new BackroomsTopology.Key(cx * 1000000001L, cz * 1000000033L);
            var chunk = BackroomsTopology.Generate(seed, key);
            var again = BackroomsTopology.Generate(seed, key);
            var east = BackroomsTopology.Generate(seed, new BackroomsTopology.Key(key.X + 1, key.Z));
            var north = BackroomsTopology.Generate(seed, new BackroomsTopology.Key(key.X, key.Z + 1));
            int n = BackroomsTopology.RoomsPerChunk;
            var visited = new HashSet<int> { 0 };
            var queue = new Queue<int>();
            queue.Enqueue(0);
            while (queue.Count > 0)
            {
                int room = queue.Dequeue(), x = room % n, z = room / n;
                for (int d = 0; d < 4; d++)
                {
                    if (!chunk.IsOpen(x, z, d)) continue;
                    int nx = x + BackroomsTopology.DeltaX[d], nz = z + BackroomsTopology.DeltaZ[d];
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n) continue;
                    RequireGeneration(chunk.IsOpen(nx, nz, (d + 2) % 4), "one-way room doorway");
                    if (visited.Add(nz * n + nx)) queue.Enqueue(nz * n + nx);
                }
            }
            RequireGeneration(visited.Count == n * n, "isolated room");
            int eastDoors = 0, northDoors = 0;
            for (int i = 0; i < n; i++)
            {
                bool e = chunk.IsOpen(n - 1, i, BackroomsTopology.East);
                bool u = chunk.IsOpen(i, n - 1, BackroomsTopology.North);
                RequireGeneration(e == east.IsOpen(0, i, BackroomsTopology.West), "east border mismatch");
                RequireGeneration(u == north.IsOpen(i, 0, BackroomsTopology.South), "north border mismatch");
                if (e) eastDoors++;
                if (u) northDoors++;
            }
            RequireGeneration(eastDoors > 0 && northDoors > 0, "disconnected chunks");
            for (int i = 0; i < chunk.Openings.Length; i++)
                RequireGeneration(chunk.Openings[i] == again.Openings[i], "visit order changes maze");
            concaveRooms += ValidateBackroomsFloorPlan(chunk, again, roomSizes, roomAreas);
            chunksChecked++;
        }
        RequireGeneration(concaveRooms > 500 && roomSizes.Count == 6 && roomAreas.Count > 100,
            "architecture regressed to equally sized rectangular rooms");
        int[] legacyGolden = { 2, 9, 3, 14, 3, 12, 5, 1, 5, 3, 12, 5, 15, 14, 10, 12 };
        var legacy = BackroomsTopology.Generate(42, new BackroomsTopology.Key(0, 0), 1);
        for (int i = 0; i < legacyGolden.Length; i++)
        {
            RequireGeneration(legacy.Openings[i] == legacyGolden[i], "legacy save topology changed");
            RequireGeneration(legacy.RoomIds[i] == i && legacy.CeilingRatios[i] == 1f &&
                legacy.CellArea(i % 4, i / 4) == 1f, "legacy save architecture changed");
        }

        int promotions = 0;
        foreach (int seed in new[] { 17, 314, 98765 })
        {
            var champion = AdaptiveGeneratorSearch.CreateDefault();
            var train = AdaptiveGeneratorSearch.Measure(champion, seed, false);
            var holdout = AdaptiveGeneratorSearch.Measure(champion, seed, true);
            float startScore = holdout.score;
            for (int trial = 1; trial <= 240; trial++)
            {
                string oldProgram = JsonUtility.ToJson(champion);
                var candidate = AdaptiveGeneratorSearch.Mutate(champion, seed, trial);
                RequireGeneration(AdaptiveGeneratorSearch.IsValid(candidate), "invalid evolved program");
                RequireGeneration(JsonUtility.ToJson(candidate) == JsonUtility.ToJson(AdaptiveGeneratorSearch.Mutate(champion, seed, trial)), "nondeterministic mutation");
                RequireGeneration(oldProgram == JsonUtility.ToJson(champion), "mutation changed active program before approval");
                var nextTrain = AdaptiveGeneratorSearch.Measure(candidate, seed, false);
                var nextHoldout = AdaptiveGeneratorSearch.Measure(candidate, seed, true);
                if (!AdaptiveGeneratorSearch.ShouldAccept(train, holdout, nextTrain, nextHoldout)) continue;
                RequireGeneration(nextHoldout.score >= holdout.score && nextHoldout.continuity >= holdout.continuity, "holdout regression promoted");
                champion = candidate; train = nextTrain; holdout = nextHoldout; promotions++;
            }
            RequireGeneration(holdout.score > startScore, "search never improves its measured objective");
            var restored = JsonUtility.FromJson<AdaptiveGeneratorProgram>(JsonUtility.ToJson(champion));
            RequireGeneration(AdaptiveGeneratorSearch.Evaluate(champion, -1.3f, 900.2f, seed) == AdaptiveGeneratorSearch.Evaluate(restored, -1.3f, 900.2f, seed), "program save/load changes output");
            restored.instructions[0].strength = float.NaN;
            RequireGeneration(!AdaptiveGeneratorSearch.IsValid(restored), "NaN program accepted");
        }
        Debug.Log($"GENERATION_CHECK: topology {chunksChecked} chunks / {concaveRooms} concave rooms / {roomAreas.Count} room areas, adaptive 720 trials / {promotions} promotions passed.");
    }

    private static int ValidateBackroomsFloorPlan(BackroomsTopology.Chunk chunk, BackroomsTopology.Chunk again,
        HashSet<int> sizes, HashSet<int> areas)
    {
        int n = BackroomsTopology.RoomsPerChunk, rooms = 0, concave = 0;
        float areaSum = 0f;
        for (int id = 0; id < n * n; id++)
        {
            int cells = 0, left = n, right = -1, bottom = n, top = -1;
            float roomArea = 0f;
            var reached = new HashSet<int>();
            var pending = new Queue<int>();
            for (int i = 0; i < n * n; i++)
            {
                RequireGeneration(chunk.RoomIds[i] == again.RoomIds[i] && chunk.CeilingRatios[i] == again.CeilingRatios[i],
                    "visit order changes footprint or height");
                if (chunk.RoomIds[i] != id) continue;
                if (pending.Count == 0) { pending.Enqueue(i); reached.Add(i); }
                cells++;
                int x = i % n, z = i / n;
                left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                bottom = Mathf.Min(bottom, z); top = Mathf.Max(top, z);
                roomArea += chunk.CellArea(x, z);
                RequireGeneration(chunk.CeilingRatios[i] >= 1f && chunk.CeilingRatios[i] <= 1.62f,
                    "ceiling violates room clearance");
                for (int d = 0; d < 4; d++)
                {
                    float offset = chunk.WallOffset(x, z, d);
                    RequireGeneration(offset == again.WallOffset(x, z, d) && Mathf.Abs(offset) <= BackroomsTopology.MaximumWallOffsetFraction,
                        "invalid or unstable recessed wall");
                    int nx = x + BackroomsTopology.DeltaX[d], nz = z + BackroomsTopology.DeltaZ[d];
                    if (nx < 0 || nz < 0 || nx >= n || nz >= n)
                    {
                        RequireGeneration(offset == 0f && !chunk.IsMerged(x, z, d), "recess moved a streaming seam");
                        continue;
                    }
                    RequireGeneration(offset == chunk.WallOffset(nx, nz, (d + 2) % 4), "two sides disagree on wall footprint");
                    if (!chunk.IsMerged(x, z, d)) continue;
                    RequireGeneration(chunk.IsOpen(x, z, d) && offset == 0f &&
                        chunk.CeilingRatios[i] == chunk.CeilingRatios[nz * n + nx], "merged room has a dividing wall or mismatched ceiling");
                }
            }
            if (cells == 0) continue;
            while (pending.Count > 0)
            {
                int i = pending.Dequeue(), x = i % n, z = i / n;
                for (int d = 0; d < 4; d++)
                {
                    if (!chunk.IsMerged(x, z, d)) continue;
                    int adjacent = (z + BackroomsTopology.DeltaZ[d]) * n + x + BackroomsTopology.DeltaX[d];
                    if (reached.Add(adjacent)) pending.Enqueue(adjacent);
                }
            }
            RequireGeneration(reached.Count == cells && cells <= 6, "disconnected or unbounded architectural room");
            if ((right - left + 1) * (top - bottom + 1) > cells) concave++;
            rooms++; sizes.Add(cells); areas.Add(Mathf.RoundToInt(roomArea * 100f)); areaSum += roomArea;
        }
        RequireGeneration(rooms == chunk.RoomCount && rooms >= 4 && rooms <= 9, "fixed or invalid architectural room count");
        RequireGeneration(Mathf.Abs(areaSum - n * n) < 0.001f, "room floor plan overlaps or leaves holes");
        return concave;
    }

    public void ValidateOutdoorRuntime(string testDirectory)
    {
        enabled = false; // Also suppresses network reference refresh during validation.
        Directory.CreateDirectory(testDirectory);
        savePath = Path.Combine(testDirectory, "world.json");
        BuildWorldFromKeywordProfile(CreateDefaultKeywordProfile("森林山谷"), false);
        playerMover.SetInputEnabled(false);
        RequireGeneration(blocks.Count > 1000 && chunkRenderers.Count > 0, "outdoor world was not generated");
        int initialRadius = currentWorldRadius;
        KeywordWorldProfileData originalProfile = keywordProfile;
        foreach (string keyword in new[] { "森林山谷", "沙漠遗迹", "海岸灯塔", "火山峡谷", "雪山神殿" })
        {
            keywordProfile = CreateDefaultKeywordProfile(keyword);
            for (int x = -23; x <= 23; x += 3)
            for (int z = -23; z <= 23; z += 3)
            {
                currentWorldRadius = 24;
                int a = SampleTerrainHeight(x, z);
                currentWorldRadius = 86;
                RequireGeneration(a == SampleTerrainHeight(x, z), "terrain sampling changes with expansion radius");
                RequireGeneration(a >= 0 && a < MaxBuildHeight, "terrain out of bounds");
            }
        }
        keywordProfile = originalProfile;
        currentWorldRadius = initialRadius;
        for (int pulse = 0; pulse < 4; pulse++) RunEvolutionPulse();
        RequireGeneration(currentWorldRadius > initialRadius, "runtime evolution did not expand the outdoor map");
        foreach (VoxelChunkRenderer chunk in chunkRenderers.Values)
        foreach (Mesh mesh in chunk.Meshes.Values)
        {
            if (mesh == null) continue;
            RequireGeneration(mesh.vertexCount == mesh.uv.Length, "render UV count mismatch");
            RequireGeneration(mesh.vertexCount == mesh.normals.Length, "render normals missing");
        }
        int count = blocks.Count;
        PersistStateIfNeeded(true);
        RequireGeneration(File.Exists(savePath), "save missing");
        RequireGeneration(TryLoadPersistentWorld() && blocks.Count == count, "outdoor save roundtrip failed");
        PersistStateIfNeeded(true);
        RequireGeneration(File.Exists(savePath + ".bak"), "previous snapshot backup missing");
        for (int trial = 0; trial < 60; trial++)
        {
            adaptiveEvolution.elapsed = 12f;
            TickAdaptiveEvolution();
        }
        RequireGeneration(adaptiveEvolution.trials == 60 && adaptiveEvolution.accepted > 0, "runtime search did not promote candidates");
        string learnedProgram = JsonUtility.ToJson(adaptiveEvolution.champion);
        PersistStateIfNeeded(true);
        RequireGeneration(TryLoadPersistentWorld() && learnedProgram == JsonUtility.ToJson(adaptiveEvolution.champion), "learned program did not survive reload");
        var evolved = CaptureAdaptiveEvolution();
        evolved.previous = AdaptiveGeneratorSearch.CreateDefault();
        evolved.champion = AdaptiveGeneratorSearch.Mutate(evolved.previous, worldSeed, 2);
        RestoreAdaptiveEvolution(evolved);
        RequireGeneration(RollbackAdaptiveEvolution() && AdaptiveEvolutionPaused, "rollback must restore and pause");
        RequireGeneration(!RollbackAdaptiveEvolution(), "rollback unexpectedly retained a second previous version");
        ValidateCreatureGeometry();
        Debug.Log($"GENERATION_CHECK: outdoor generation / {count} voxels / mesh data / save / backup / rollback passed.");
    }

    private void ValidateCreatureGeometry()
    {
        var signatureSet = new HashSet<int>();
        foreach (ScenicMonsterArchetype archetype in Enum.GetValues(typeof(ScenicMonsterArchetype)))
        {
            var first = new GameObject("ValidationCreatureA").AddComponent<VoxelMonsterAgent>();
            var second = new GameObject("ValidationCreatureB").AddComponent<VoxelMonsterAgent>();
            try
            {
                int seed = 91 + (int)archetype * 1217;
                CreatureGenome genome = AdaptiveGeneratorSearch.CreateGenome(adaptiveEvolution.champion, seed);
                first.Initialize(this, archetype, new Vector3(100f, 1f, 100f), seed, genome);
                second.Initialize(this, archetype, new Vector3(103f, 1f, 100f), seed, genome);
                first.enabled = second.enabled = false;
                RequireGeneration(first.PhenotypeSignature == second.PhenotypeSignature, "same seed changes phenotype");
                RequireGeneration(first.transform.Find("VisualRoot").localScale == second.transform.Find("VisualRoot").localScale, "same genome changes proportions");
                RequireGeneration(first.GetComponentsInChildren<Renderer>().Length == second.GetComponentsInChildren<Renderer>().Length, "same genome changes anatomy");
                RequireGeneration(first.GetComponent<CharacterController>().gameObject.layer == LayerMask.NameToLayer("Ignore Raycast"), "creature ground probe can hit itself");
                foreach (Collider collider in first.GetComponentsInChildren<Collider>())
                    RequireGeneration(collider is CharacterController || !collider.enabled, "decorative creature geometry has collision");
                signatureSet.Add(first.PhenotypeSignature);
            }
            finally
            {
                first.gameObject.SetActive(false); second.gameObject.SetActive(false);
                Destroy(first.gameObject); Destroy(second.gameObject);
            }
        }
        RequireGeneration(signatureSet.Count == Enum.GetValues(typeof(ScenicMonsterArchetype)).Length, "creature archetypes collapse into same descriptor");
        Debug.Log("GENERATION_CHECK: deterministic morphology, all 9 archetypes and creature collider filtering passed.");
    }

    public void ValidateBackroomsRuntime()
    {
        BuildWorldFromKeywordProfile(CreateBackroomsKeywordProfile("后室"), false);
        playerMover.SetInputEnabled(false);
        RequireGeneration(IsBackroomsWorld && blocks.Count == 0, "backrooms generated outdoor terrain");
        RequireGeneration(!playerRoot.Find("PlayerAvatar").gameObject.activeSelf, "avatar blocks first person view");
        ValidateLegacyBackroomsSnapshot();
        ValidateBackroomsRoomIdentity();
        Physics.SyncTransforms();
        RequireGeneration(Physics.Raycast(playerRoot.position + Vector3.up * 0.2f, Vector3.down, 1f, Physics.DefaultRaycastLayers), "backrooms spawn has no floor collider");
        PersistStateIfNeeded(true);
        string before = JsonUtility.ToJson(CaptureBackroomsState());
        RequireGeneration(TryLoadPersistentWorld(), "empty-voxel backrooms snapshot rejected");
        RequireGeneration(before == JsonUtility.ToJson(CaptureBackroomsState()), "backrooms save roundtrip changes address or position");
        RequireGeneration(monsters.Count == 0, "outdoor creatures leaked into backrooms");
        Debug.Log("GENERATION_CHECK: backrooms spawn, collision, first person and save/load passed. " + BackroomsStatus);
    }

    private void ValidateBackroomsRoomIdentity()
    {
        foreach (BackroomsChunkRuntime chunk in backroomsChunks.Values)
        for (int z = 0; z < BackroomsTopology.RoomsPerChunk; z++)
        for (int x = 0; x < BackroomsTopology.RoomsPerChunk; x++)
        {
            Vector3 center = chunk.Root.position + new Vector3((x + 0.5f) * BackroomsRoomSize, 0.04f, (z + 0.5f) * BackroomsRoomSize);
            int id = chunk.Layout.RoomIds[z * BackroomsTopology.RoomsPerChunk + x];
            var identity = new BackroomsTopology.Key(chunk.Layout.Address.X * BackroomsTopology.RoomsPerChunk + id % BackroomsTopology.RoomsPerChunk,
                chunk.Layout.Address.Z * BackroomsTopology.RoomsPerChunk + id / BackroomsTopology.RoomsPerChunk);
            RequireGeneration(GetBackroomsArchitecturalRoom(center).Equals(identity), "room count tracks hidden navigation sectors");
            foreach (int d in new[] { BackroomsTopology.East, BackroomsTopology.North })
            {
                float offset = chunk.Layout.WallOffset(x, z, d);
                if (offset == 0f) continue;
                Vector3 direction = new Vector3(BackroomsTopology.DeltaX[d], 0f, BackroomsTopology.DeltaZ[d]);
                Vector3 probe = center + direction * (BackroomsRoomSize * (0.5f + offset * 0.5f));
                BackroomsTopology.Key expected = offset > 0f ? identity :
                    GetBackroomsArchitecturalRoom(center + direction * BackroomsRoomSize);
                RequireGeneration(GetBackroomsArchitecturalRoom(probe).Equals(expected), "recess belongs to the wrong architectural room");
            }
        }
    }

    private void ValidateLegacyBackroomsSnapshot()
    {
        BackroomsPersistentData current = CaptureBackroomsState();
        RequireGeneration(current.version == 2 && current.layoutVersion == BackroomsTopology.CurrentLayoutVersion,
            "new world did not select irregular architecture");
        var old = JsonUtility.FromJson<BackroomsPersistentData>(
            "{\"version\":1,\"originChunkX\":-17,\"originChunkZ\":23,\"localX\":1.275,\"localY\":0.04,\"localZ\":1.275,\"yaw\":90,\"roomTransitions\":78}");
        RestoreBackroomsState(old);
        RequireGeneration(backroomsLayoutVersion == 1 && backroomsRoomTransitions == 78 &&
            playerRoot.position == new Vector3(1.275f, 0.04f, 1.275f), "legacy save migration moved the player");
        foreach (BackroomsChunkRuntime chunk in backroomsChunks.Values)
            RequireGeneration(chunk.Layout.RoomCount == 16 && chunk.Layout.CeilingRatios[0] == 1f,
                "legacy save silently replaced the architecture");
        BackroomsPersistentData migrated = CaptureBackroomsState();
        RestoreBackroomsState(JsonUtility.FromJson<BackroomsPersistentData>(JsonUtility.ToJson(migrated)));
        RequireGeneration(JsonUtility.ToJson(migrated) == JsonUtility.ToJson(CaptureBackroomsState()),
            "legacy layout version did not survive its next save");
        RestoreBackroomsState(current);
        Debug.Log("GENERATION_CHECK: v1 save keeps exact architecture/position; v2 layout roundtrip passed.");
    }

    public void ValidateBackroomsStreamingStep(int step)
    {
        // Teleport one chunk per step, with reversals and negative coordinates, then
        // allow the bounded queue to catch up just as several rendered frames would.
        MoveBackroomsPlayer(playerRoot.position + new Vector3(BackroomsChunkExtent * (step < 8 ? 1 : -1), 0f,
            step % 2 == 0 ? BackroomsChunkExtent : 0f), 0f);
        for (int frame = 0; frame < 5; frame++) TickBackroomsWorld();
        RequireGeneration(LoadedBackroomsChunkCount >= 9 && LoadedBackroomsChunkCount <= 25, "streamed chunk budget exceeded or neighborhood incomplete");
        RequireGeneration(Mathf.Abs(playerRoot.position.x) < BackroomsChunkExtent * 4.01f &&
            Mathf.Abs(playerRoot.position.z) < BackroomsChunkExtent * 4.01f, "floating origin did not rebase");
        Physics.SyncTransforms();
        int passages = 0;
        foreach (BackroomsChunkRuntime chunk in backroomsChunks.Values)
        for (int z = 0; z < BackroomsTopology.RoomsPerChunk; z++)
        for (int x = 0; x < BackroomsTopology.RoomsPerChunk; x++)
        for (int d = 0; d < 4; d++)
        {
            if (!chunk.Layout.IsOpen(x, z, d)) continue;
            Vector3 center = chunk.Root.position + new Vector3((x + 0.5f) * BackroomsRoomSize, 0f, (z + 0.5f) * BackroomsRoomSize);
            Vector3 direction = new Vector3(BackroomsTopology.DeltaX[d], 0f, BackroomsTopology.DeltaZ[d]);
            RequireGeneration(!Physics.CapsuleCast(center + Vector3.up * 0.16f, center + Vector3.up * 0.60f,
                0.125f, direction, BackroomsRoomSize, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "wall or prop blocks an open doorway");
            if (chunk.Layout.IsMerged(x, z, d))
            {
                Vector3 side = Vector3.Cross(Vector3.up, direction) * 0.55f;
                RequireGeneration(!Physics.CapsuleCast(center + side + Vector3.up * 0.16f,
                    center + side + Vector3.up * 0.60f, 0.125f, direction, BackroomsRoomSize,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "merged room retained a doorway frame");
                RequireGeneration(!Physics.SphereCast(center + Vector3.up * (BackroomsDoorHeight + 0.12f), 0.035f,
                    direction, out _, BackroomsRoomSize, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore),
                    "merged room retained an invisible door header");
            }
            passages++;
        }
        RequireGeneration(passages > 200, "doorway sweep did not inspect loaded geometry");
        if (step == 23) Debug.Log("GENERATION_CHECK: 24 chunk transitions, floating origin, <=25 chunks and actual capsule-clear doorways passed.");
    }

    public void ValidateBackroomsFinalSnapshot()
    {
        playerMover.SetInputEnabled(true);
        playerMover.SetInputEnabled(false);
        PersistStateIfNeeded(true);
        string snapshot = JsonUtility.ToJson(CaptureBackroomsState());
        RequireGeneration(TryLoadPersistentWorld(), "streamed backrooms save reload failed");
        RequireGeneration(snapshot == JsonUtility.ToJson(CaptureBackroomsState()), "distant world snapshot changed after reload");
        RequireGeneration(LoadedBackroomsChunkCount == 9, "reload retained stale chunks");
        RefreshSavedWorldSnapshot();
        RequireGeneration(hasSavedWorldSnapshot, "menu cannot continue backrooms save");
        playerMover.SetInputEnabled(true);
        playerMover.SetInputEnabled(false);
        Debug.Log("GENERATION_CHECK: distant-coordinate snapshot/menu resume passed. " + BackroomsStatus);
    }

    public void PrepareBackroomsValidationView()
    {
        BackroomsChunkRuntime chunk = backroomsChunks[GetBackroomsPlayerChunk()];
        int bestX = 0, bestZ = 0, bestScore = -1;
        Vector3 view = Vector3.forward;
        for (int z = 0; z < BackroomsTopology.RoomsPerChunk; z++)
        for (int x = 0; x < BackroomsTopology.RoomsPerChunk; x++)
        {
            int merged = 0;
            Vector3 facing = Vector3.zero, fallback = Vector3.forward;
            for (int d = 0; d < 4; d++)
            {
                if (!chunk.Layout.IsOpen(x, z, d)) continue;
                fallback = new Vector3(BackroomsTopology.DeltaX[d], 0f, BackroomsTopology.DeltaZ[d]);
                if (!chunk.Layout.IsMerged(x, z, d)) continue;
                merged++; facing += fallback;
            }
            // Favor a bend where several parts of an irregular room are visible.
            int score = merged * 10 + (facing.sqrMagnitude > 1.5f ? 5 : 0);
            if (score <= bestScore) continue;
            bestScore = score; bestX = x; bestZ = z;
            view = facing.sqrMagnitude > 0.1f ? facing.normalized : fallback;
        }
        Vector3 center = chunk.Root.position + new Vector3((bestX + 0.5f) * BackroomsRoomSize, 0.72f,
            (bestZ + 0.5f) * BackroomsRoomSize);
        playerCamera.transform.SetPositionAndRotation(center - view * 0.42f, Quaternion.LookRotation(view));
    }
}
#endif
