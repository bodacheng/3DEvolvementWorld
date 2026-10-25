using System;
using System.IO;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private void ResetWorldRuntimeState()
    {
        ResetExplorationMap();
        ResetBackroomsRuntimeState();
        foreach (VoxelChunkRenderer chunkRenderer in chunkRenderers.Values)
        {
            if (chunkRenderer == null)
            {
                continue;
            }

            foreach (Mesh mesh in chunkRenderer.Meshes.Values)
            {
                if (mesh != null)
                {
                    Destroy(mesh);
                }
            }

            if (chunkRenderer.ColliderMesh != null)
            {
                Destroy(chunkRenderer.ColliderMesh);
            }

            if (chunkRenderer.Root != null)
            {
                Destroy(chunkRenderer.Root.gameObject);
            }
        }

        chunkRenderers.Clear();
        dirtyChunkKeys.Clear();
        blockMutationDepth = 0;
        blocks.Clear();
        surfaceHeights.Clear();
        buildings.Clear();
        featureNoveltyCounts.Clear();
        recentFeatureKeys.Clear();
        featureAnchors.Clear();
        featureMutationIndex = 0;

        for (int i = 0; i < wisps.Count; i++)
        {
            if (wisps[i].Transform != null)
            {
                Destroy(wisps[i].Transform.gameObject);
            }
        }

        wisps.Clear();
        ResetCreatureRuntimeState();
        ResetOpenAssetRuntimeState();

        if (chunkRoot != null)
        {
            Destroy(chunkRoot.gameObject);
            chunkRoot = null;
        }

        EnsureChunkRoot();
    }

    private bool TryLoadPersistentWorld()
    {
        if (!File.Exists(savePath))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(savePath);
            PersistentWorldData data = JsonUtility.FromJson<PersistentWorldData>(json);
            if (data == null || data.version > SaveVersion ||
                ((data.blocks == null || data.blocks.Count == 0) && data.backrooms == null))
            {
                return false;
            }

            worldSeed = data.worldSeed != 0 ? data.worldSeed : worldSeed;
            currentWorldRadius = data.currentWorldRadius > 0
                ? Mathf.Clamp(data.currentWorldRadius, WorldRadius, MaxWorldRadius)
                : WorldRadius;
            legacyTerrainRadius = data.version <= 10 ? currentWorldRadius : Mathf.Clamp(data.legacyTerrainRadius, 0, MaxWorldRadius);
            random = new System.Random(worldSeed ^ Mathf.Max(1, data.evolutionStage));
            noiseOffsetX = data.noiseOffsetX;
            noiseOffsetZ = data.noiseOffsetZ;
            worldAge = data.worldAge;
            evolutionTimer = data.evolutionTimer;
            evolutionStage = data.evolutionStage;
            autosaveTimer = 0f;
            keywordProfile = CloneProfile(data.keywordProfile);
            RestoreAdaptiveEvolution(data.adaptiveEvolution);
            UpdateMaterialPaletteForCurrentWorld();

            isLoadingOrGenerating = true;
            if (playerController != null) playerController.enabled = false;
            if (IsBackroomsWorld)
            {
                ResetWorldRuntimeState();
                RestoreBackroomsState(data.backrooms);
                RestoreDreamCreatureState(data.dreamCreatures);
                RestoreDreamSceneCreation(data.dreamSceneCreation);
                RestoreExplorationMap(data.explorationMap);
                isLoadingOrGenerating = false;
                saveDirty = false;
                return true;
            }

            // A Backrooms snapshot cannot be interpreted as outdoor voxels.
            if (data.blocks == null || data.blocks.Count == 0) return false;
            BeginBlockMutation();
            try
            {
                ResetWorldRuntimeState();

                for (int i = 0; i < data.blocks.Count; i++)
                {
                    PersistentBlockData blockData = data.blocks[i];
                    SetBlock(
                        new Vector3Int(blockData.x, blockData.y, blockData.z),
                        (VoxelBlockType)blockData.type,
                        false);
                }
            }
            finally
            {
                EndBlockMutation();
            }

            if (data.buildings != null)
            {
                for (int i = 0; i < data.buildings.Count; i++)
                {
                    PersistentBuildingData buildingData = data.buildings[i];
                    buildings.Add(new EvolvingBuilding
                    {
                        Center = new Vector2Int(buildingData.centerX, buildingData.centerZ),
                        BaseY = buildingData.baseY,
                        Width = buildingData.width,
                        Depth = buildingData.depth,
                        Height = buildingData.height,
                        Refinement = buildingData.refinement,
                        MaxRefinement = Mathf.Max(1, buildingData.maxRefinement),
                        StyleSeed = buildingData.styleSeed,
                        BridgeLength = Mathf.Max(2, buildingData.bridgeLength),
                        Archetype = buildingData.archetype,
                        RoofProfile = buildingData.roofProfile,
                        FacadeRhythm = Mathf.Max(0, buildingData.facadeRhythm),
                        EntryAxis = buildingData.entryAxis,
                        CrownStyle = buildingData.crownStyle
                    });
                }
            }

            if (data.noveltyCounters != null)
            {
                for (int i = 0; i < data.noveltyCounters.Count; i++)
                {
                    PersistentNoveltyCounterData counterData = data.noveltyCounters[i];
                    if (counterData == null || string.IsNullOrWhiteSpace(counterData.key))
                    {
                        continue;
                    }

                    featureNoveltyCounts[counterData.key] = Mathf.Max(0, counterData.count);
                }
            }

            if (data.recentFeatureKeys != null)
            {
                for (int i = 0; i < data.recentFeatureKeys.Count; i++)
                {
                    string key = data.recentFeatureKeys[i];
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        recentFeatureKeys.Add(key);
                    }
                }
            }

            if (data.featureAnchors != null)
            {
                for (int i = 0; i < data.featureAnchors.Count; i++)
                {
                    PersistentFeatureAnchorData anchorData = data.featureAnchors[i];
                    if (anchorData == null || string.IsNullOrWhiteSpace(anchorData.key))
                    {
                        continue;
                    }

                    featureAnchors.Add(new FeatureAnchor
                    {
                        Key = anchorData.key,
                        Center = new Vector2Int(anchorData.x, anchorData.z),
                        Radius = Mathf.Max(1, anchorData.radius),
                        Variant = anchorData.variant
                    });
                }
            }

            featureMutationIndex = Mathf.Max(0, data.featureMutationIndex);

            RebuildSurfaceHeights();
            isLoadingOrGenerating = false;
            saveDirty = false;

            Vector3 loadedPlayerPosition = data.playerPosition.ToVector3();
            if (data.version >= 10)
            {
                playerRoot.position = loadedPlayerPosition;
            }
            else if (data.version >= 9)
            {
                float scaleRatio = BlockSize / RecentBlockSize;
                playerRoot.position = loadedPlayerPosition * scaleRatio;
            }
            else if (data.version >= 8)
            {
                float scaleRatio = BlockSize / PreviousBlockSize;
                playerRoot.position = loadedPlayerPosition * scaleRatio;
            }
            else if (data.version >= 6)
            {
                float scaleRatio = BlockSize / OlderBlockSize;
                playerRoot.position = loadedPlayerPosition * scaleRatio;
            }
            else if (data.version >= 3)
            {
                float scaleRatio = BlockSize / LegacyBlockSize;
                playerRoot.position = loadedPlayerPosition * scaleRatio;
            }
            else
            {
                playerRoot.position = GridToWorldPosition(loadedPlayerPosition.x, loadedPlayerPosition.y, loadedPlayerPosition.z);
            }

            playerRoot.rotation = Quaternion.Euler(0f, data.playerYaw, 0f);
            if (data.outdoorCellCreatures != null && data.outdoorCellCreatures.Count > 0)
            {
                EnsureMonsterPopulation(true);
                RestoreOutdoorCellCreatures(data.outdoorCellCreatures);
            }
            RestoreExplorationMap(data.explorationMap);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to load persistent evolving world from {savePath}: {exception.Message}");
            isLoadingOrGenerating = false;
            return false;
        }
        finally
        {
            isLoadingOrGenerating = false;
            if (playerController != null) playerController.enabled = true;
        }
    }

    private void PersistStateIfNeeded(bool force)
    {
        if (!Application.isPlaying || !hasLoadedWorld)
        {
            return;
        }

        if (!force && !saveDirty)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savePath) ?? Application.persistentDataPath);
            // Commit a complete snapshot atomically and keep the previous valid save.
            string temporaryPath = savePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonUtility.ToJson(BuildPersistentWorldData(), true));
            if (File.Exists(savePath))
            {
                File.Replace(temporaryPath, savePath, savePath + ".bak");
            }
            else
            {
                File.Move(temporaryPath, savePath);
            }
            saveDirty = false;
            autosaveTimer = 0f;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to persist evolving world to {savePath}: {exception.Message}");
        }
    }

    private PersistentWorldData BuildPersistentWorldData()
    {
        PersistentWorldData data = new PersistentWorldData
        {
            version = SaveVersion,
            worldSeed = worldSeed,
            currentWorldRadius = currentWorldRadius,
            worldAge = worldAge,
            evolutionTimer = evolutionTimer,
            evolutionStage = evolutionStage,
            noiseOffsetX = noiseOffsetX,
            noiseOffsetZ = noiseOffsetZ,
            playerPosition = new SerializableVector3(playerRoot != null ? playerRoot.position : Vector3.zero),
            playerYaw = playerRoot != null ? playerRoot.eulerAngles.y : 0f,
            keywordProfile = CloneProfile(keywordProfile),
            featureMutationIndex = featureMutationIndex,
            backrooms = IsBackroomsWorld ? CaptureBackroomsState() : null,
            adaptiveEvolution = CaptureAdaptiveEvolution(),
            dreamCreatures = IsBackroomsWorld ? CaptureDreamCreatureState() : null,
            outdoorCellCreatures = IsBackroomsWorld ? null : CaptureOutdoorCellCreatures(),
            dreamSceneCreation = IsBackroomsWorld ? CaptureDreamSceneCreation() : null,
            explorationMap = CaptureExplorationMap(),
            legacyTerrainRadius = legacyTerrainRadius
        };

        foreach (var entry in blocks)
        {
            if (entry.Value == null)
            {
                continue;
            }

            data.blocks.Add(new PersistentBlockData
            {
                x = entry.Key.x,
                y = entry.Key.y,
                z = entry.Key.z,
                type = (int)entry.Value.Type
            });
        }

        for (int i = 0; i < buildings.Count; i++)
        {
            EvolvingBuilding building = buildings[i];
            data.buildings.Add(new PersistentBuildingData
            {
                centerX = building.Center.x,
                centerZ = building.Center.y,
                baseY = building.BaseY,
                width = building.Width,
                depth = building.Depth,
                height = building.Height,
                refinement = building.Refinement,
                maxRefinement = building.MaxRefinement,
                styleSeed = building.StyleSeed,
                bridgeLength = building.BridgeLength,
                archetype = building.Archetype,
                roofProfile = building.RoofProfile,
                facadeRhythm = building.FacadeRhythm,
                entryAxis = building.EntryAxis,
                crownStyle = building.CrownStyle
            });
        }

        foreach (var entry in featureNoveltyCounts)
        {
            data.noveltyCounters.Add(new PersistentNoveltyCounterData
            {
                key = entry.Key,
                count = entry.Value
            });
        }

        for (int i = 0; i < recentFeatureKeys.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(recentFeatureKeys[i]))
            {
                data.recentFeatureKeys.Add(recentFeatureKeys[i]);
            }
        }

        for (int i = 0; i < featureAnchors.Count; i++)
        {
            FeatureAnchor anchor = featureAnchors[i];
            if (anchor == null || string.IsNullOrWhiteSpace(anchor.Key))
            {
                continue;
            }

            data.featureAnchors.Add(new PersistentFeatureAnchorData
            {
                key = anchor.Key,
                x = anchor.Center.x,
                z = anchor.Center.y,
                radius = anchor.Radius,
                variant = anchor.Variant
            });
        }

        return data;
    }

    private void MarkDirty()
    {
        if (isLoadingOrGenerating)
        {
            return;
        }

        saveDirty = true;
    }
}
