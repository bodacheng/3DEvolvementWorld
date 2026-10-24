using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private void GenerateTerrainBand(int innerExclusiveRadius, int outerInclusiveRadius)
    {
        int radius = Mathf.Clamp(outerInclusiveRadius, 1, MaxWorldRadius);

        for (int x = -radius; x <= radius; x++)
        {
            for (int z = -radius; z <= radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!IsColumnInBand(column, innerExclusiveRadius, radius) || surfaceHeights.ContainsKey(column))
                {
                    continue;
                }

                int height = SampleTerrainHeight(x, z);
                surfaceHeights[column] = height;

                for (int y = 0; y <= height; y++)
                {
                    bool isTop = y == height;
                    VoxelBlockType type = GetTerrainBlockType(x, z, y, height);
                    SetBlock(new Vector3Int(x, y, z), type, isTop && CountsAsSurface(type));
                }

                if (height < WaterLevel)
                {
                    for (int y = height + 1; y <= WaterLevel; y++)
                    {
                        SetBlock(new Vector3Int(x, y, z), VoxelBlockType.Water, false);
                    }
                }
            }
        }
    }

    private void SetBlock(Vector3Int coordinates, VoxelBlockType type, bool affectsSurface)
    {
        if (!WithinWorldBounds(coordinates))
        {
            return;
        }

        bool changed = false;
        if (blocks.TryGetValue(coordinates, out VoxelBlock existing))
        {
            if (existing.Type == type)
            {
                if (affectsSurface && CountsAsSurface(type))
                {
                    surfaceHeights[new Vector2Int(coordinates.x, coordinates.z)] = coordinates.y;
                }

                return;
            }
            blocks[coordinates] = new VoxelBlock(coordinates, type, IsSolid(type));
            changed = true;
        }
        else
        {
            blocks[coordinates] = new VoxelBlock(coordinates, type, IsSolid(type));
            changed = true;
        }

        if (affectsSurface && CountsAsSurface(type))
        {
            surfaceHeights[new Vector2Int(coordinates.x, coordinates.z)] = coordinates.y;
        }

        if (changed)
        {
            MarkChunkDirty(coordinates);
            MarkDirty();
            TryFlushDirtyChunksImmediate();
        }
    }

    private void RemoveBlock(Vector3Int coordinates)
    {
        if (!blocks.TryGetValue(coordinates, out VoxelBlock block))
        {
            return;
        }

        blocks.Remove(coordinates);
        MarkChunkDirty(coordinates);

        if (CountsAsSurface(block.Type))
        {
            RecalculateSurfaceHeight(new Vector2Int(coordinates.x, coordinates.z));
        }

        MarkDirty();
        TryFlushDirtyChunksImmediate();
    }

    private void ClearBlockSilently(Vector3Int coordinates)
    {
        if (!blocks.TryGetValue(coordinates, out VoxelBlock block))
        {
            return;
        }

        blocks.Remove(coordinates);
        MarkChunkDirty(coordinates);
        TryFlushDirtyChunksImmediate();
    }

    private void RecalculateSurfaceHeight(Vector2Int column)
    {
        for (int y = MaxBuildHeight; y >= 0; y--)
        {
            Vector3Int position = new Vector3Int(column.x, y, column.y);
            if (blocks.TryGetValue(position, out VoxelBlock block) && CountsAsSurface(block.Type))
            {
                surfaceHeights[column] = y;
                return;
            }
        }

        surfaceHeights.Remove(column);
    }

    private void RecalculateSurfaceHeightsInArea(Vector2Int center, int radius)
    {
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                RecalculateSurfaceHeight(new Vector2Int(x, z));
            }
        }
    }

    private void RebuildSurfaceHeights()
    {
        surfaceHeights.Clear();
        for (int x = -currentWorldRadius - 4; x <= currentWorldRadius + 4; x++)
        {
            for (int z = -currentWorldRadius - 4; z <= currentWorldRadius + 4; z++)
            {
                RecalculateSurfaceHeight(new Vector2Int(x, z));
            }
        }
    }

    private Vector2Int GetActivePlayerColumn()
    {
        if (playerRoot == null || !hasLoadedWorld)
        {
            return FindSpawnColumn();
        }

        return new Vector2Int(
            Mathf.RoundToInt(playerRoot.position.x / BlockSize),
            Mathf.RoundToInt(playerRoot.position.z / BlockSize));
    }

    private float GetDistanceFromPlayerColumn(Vector2Int column)
    {
        Vector2Int playerColumn = GetActivePlayerColumn();
        return Vector2.Distance(new Vector2(playerColumn.x, playerColumn.y), new Vector2(column.x, column.y));
    }

    private bool IsColumnInPlayerQuietZone(Vector2Int column, float extraRadius = 0f)
    {
        if (playerRoot == null || !hasLoadedWorld || isLoadingOrGenerating)
        {
            return false;
        }

        return GetDistanceFromPlayerColumn(column) < PlayerQuietRadius + extraRadius;
    }

    private bool IsColumnRemoteEnoughForEvolution(Vector2Int column, int minimumDistanceFromPlayer)
    {
        if (playerRoot == null || !hasLoadedWorld || isLoadingOrGenerating)
        {
            return true;
        }

        return GetDistanceFromPlayerColumn(column) >= minimumDistanceFromPlayer;
    }

    private Vector2Int RandomSurfaceColumn(bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            Vector2Int column = new Vector2Int(
                random.Next(-currentWorldRadius, currentWorldRadius + 1),
                random.Next(-currentWorldRadius, currentWorldRadius + 1));
            if (!IsColumnInsideWorld(column) || !surfaceHeights.ContainsKey(column))
            {
                continue;
            }

            if (preferFarFromPlayer && !IsColumnRemoteEnoughForEvolution(column, minimumDistanceFromPlayer))
            {
                continue;
            }

            if (minimumDistanceFromPlayer > 0 && IsColumnInPlayerQuietZone(column))
            {
                continue;
            }

            if (IsColumnInTraversalReserve(column))
            {
                continue;
            }

            return column;
        }

        if (preferFarFromPlayer || minimumDistanceFromPlayer > 0)
        {
            for (int attempt = 0; attempt < 48; attempt++)
            {
                Vector2Int column = new Vector2Int(
                    random.Next(-currentWorldRadius, currentWorldRadius + 1),
                    random.Next(-currentWorldRadius, currentWorldRadius + 1));
                if (IsColumnInsideWorld(column) && surfaceHeights.ContainsKey(column) && !IsColumnInPlayerQuietZone(column) && !IsColumnInTraversalReserve(column))
                {
                    return column;
                }
            }
        }

        return FindSpawnColumn();
    }

    private Vector2Int RandomFertileColumn(bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector2Int column = RandomSurfaceColumn(preferFarFromPlayer, minimumDistanceFromPlayer);
            if (IsFertileColumn(column))
            {
                return column;
            }
        }

        return FindSpawnColumn();
    }

    private Vector2Int RandomFlatColumn(bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0, int areaRadius = 2, int tolerance = 2)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector2Int column = RandomSurfaceColumn(preferFarFromPlayer, minimumDistanceFromPlayer);
            if (IsFlatArea(column, areaRadius, tolerance))
            {
                return column;
            }
        }

        return FindSpawnColumn();
    }

    private Vector2Int RandomExpansionSurfaceColumn(int innerExclusiveRadius, int outerInclusiveRadius, bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        for (int attempt = 0; attempt < 48; attempt++)
        {
            Vector2Int column = RandomColumnInBand(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
            if (surfaceHeights.ContainsKey(column))
            {
                return column;
            }
        }

        return RandomColumnInBand(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
    }

    private Vector2Int RandomExpansionFertileColumn(int innerExclusiveRadius, int outerInclusiveRadius, bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        for (int attempt = 0; attempt < 48; attempt++)
        {
            Vector2Int column = RandomColumnInBand(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
            if (IsFertileColumn(column))
            {
                return column;
            }
        }

        return RandomExpansionSurfaceColumn(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
    }

    private Vector2Int RandomExpansionFlatColumn(int innerExclusiveRadius, int outerInclusiveRadius, int areaRadius, int tolerance, bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        for (int attempt = 0; attempt < 48; attempt++)
        {
            Vector2Int column = RandomColumnInBand(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
            if (IsFlatArea(column, areaRadius, tolerance))
            {
                return column;
            }
        }

        return RandomColumnInBand(innerExclusiveRadius, outerInclusiveRadius, preferFarFromPlayer, minimumDistanceFromPlayer);
    }

    private Vector2Int RandomColumnInBand(int innerExclusiveRadius, int outerInclusiveRadius, bool preferFarFromPlayer = false, int minimumDistanceFromPlayer = 0)
    {
        int radius = Mathf.Clamp(outerInclusiveRadius, 1, currentWorldRadius);
        for (int attempt = 0; attempt < 64; attempt++)
        {
            Vector2Int column = new Vector2Int(
                random.Next(-radius, radius + 1),
                random.Next(-radius, radius + 1));

            if (!IsColumnInBand(column, innerExclusiveRadius, radius))
            {
                continue;
            }

            if (preferFarFromPlayer && !IsColumnRemoteEnoughForEvolution(column, minimumDistanceFromPlayer))
            {
                continue;
            }

            if (minimumDistanceFromPlayer > 0 && IsColumnInPlayerQuietZone(column))
            {
                continue;
            }

            if (IsColumnInTraversalReserve(column))
            {
                continue;
            }

            return column;
        }

        if (preferFarFromPlayer || minimumDistanceFromPlayer > 0)
        {
            for (int attempt = 0; attempt < 48; attempt++)
            {
                Vector2Int column = new Vector2Int(
                    random.Next(-radius, radius + 1),
                    random.Next(-radius, radius + 1));
                if (IsColumnInBand(column, innerExclusiveRadius, radius) && !IsColumnInPlayerQuietZone(column) && !IsColumnInTraversalReserve(column))
                {
                    return column;
                }
            }
        }

        return FindSpawnColumn();
    }

    private Vector2Int FindSpawnColumn()
    {
        Vector2Int best = Vector2Int.zero;
        int bestScore = int.MinValue;
        Vector2Int fallback = Vector2Int.zero;
        int fallbackScore = int.MinValue;

        for (int x = -5; x <= 5; x++)
        {
            for (int z = -5; z <= 5; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int height))
                {
                    continue;
                }

                int score = height * 10 - (Mathf.Abs(x) + Mathf.Abs(z)) * 3;
                if (score > fallbackScore)
                {
                    fallbackScore = score;
                    fallback = column;
                }

                if (!IsFertileColumn(column))
                {
                    continue;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = column;
                }
            }
        }

        return bestScore > int.MinValue ? best : fallback;
    }

    private int SampleTerrainHeight(int x, int z)
    {
        if (IsHyperAridWorld)
        {
            float duneBands = Mathf.PerlinNoise((x + noiseOffsetX * 0.9f) * 0.034f, (z - noiseOffsetZ * 0.9f) * 0.034f);
            float duneRipples = Mathf.PerlinNoise((x - noiseOffsetX * 0.4f) * 0.11f, (z + noiseOffsetZ * 0.4f) * 0.11f);
            float plateauNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.22f) * 0.02f, (z + noiseOffsetZ * 0.22f) * 0.02f);
            float wadiNoise = Mathf.Abs(Mathf.PerlinNoise((x - noiseOffsetX * 0.64f) * 0.052f, (z - noiseOffsetZ * 0.64f) * 0.052f) - 0.5f) * 2f;
            float mesaNoise = Mathf.Pow(Mathf.PerlinNoise((x + noiseOffsetX * 0.15f) * 0.017f, (z - noiseOffsetZ * 0.15f) * 0.017f), 1.65f);
            float duneHeight = Mathf.Lerp(2.2f, 5.8f, DuneBias) * duneBands + duneRipples * 1.8f;
            float plateauHeight = Mathf.Lerp(1.1f, 4.6f, CanyonBias) * mesaNoise;
            float basinCut = Mathf.Lerp(1.2f, 3.2f, Aridity) * wadiNoise;
            float aridHeight = 5.2f + duneHeight + plateauHeight - basinCut;
            if (TerrainLanguage == "wadi-oasis")
            {
                aridHeight -= wadiNoise * 0.8f;
            }

            return ShapeTerrainHeight(x, z, aridHeight, 4, 22);
        }

        if (IsVolcanicWorld)
        {
            float coneNoise = Mathf.Pow(Mathf.PerlinNoise((x + noiseOffsetX * 0.42f) * 0.026f, (z - noiseOffsetZ * 0.42f) * 0.026f), 2.35f);
            float shelfNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.21f) * 0.048f, (z + noiseOffsetZ * 0.21f) * 0.048f);
            float fissureNoise = Mathf.Abs(Mathf.PerlinNoise((x + noiseOffsetX * 0.14f) * 0.094f, (z - noiseOffsetZ * 0.14f) * 0.094f) - 0.5f) * 2f;
            float ashNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.6f) * 0.072f, (z + noiseOffsetZ * 0.6f) * 0.072f);
            float volcanicHeight =
                6.2f +
                coneNoise * Mathf.Lerp(8.6f, 14.2f, MountainBias) +
                shelfNoise * 3.4f +
                ashNoise * 1.6f -
                fissureNoise * Mathf.Lerp(0.6f, 2.8f, CanyonBias);
            return ShapeTerrainHeight(x, z, volcanicHeight, 4, 30);
        }

        if (IsWetlandWorld)
        {
            float basinNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.33f) * 0.024f, (z - noiseOffsetZ * 0.33f) * 0.024f);
            float channelNoise = Mathf.Abs(Mathf.PerlinNoise((x - noiseOffsetX * 0.72f) * 0.076f, (z + noiseOffsetZ * 0.72f) * 0.076f) - 0.5f) * 2f;
            float hummockNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.18f) * 0.12f, (z - noiseOffsetZ * 0.18f) * 0.12f);
            float deltaNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.11f) * 0.036f, (z + noiseOffsetZ * 0.11f) * 0.036f);
            float wetHeight =
                WaterLevel - 1.8f +
                basinNoise * 2.8f +
                deltaNoise * 1.8f +
                hummockNoise * 1.4f -
                channelNoise * 2.3f;
            return ShapeTerrainHeight(x, z, wetHeight, 3, 15);
        }

        if (IsCoastalWorld)
        {
            float coastNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.28f) * 0.018f, (z - noiseOffsetZ * 0.28f) * 0.018f);
            float shoreBand = 1f - Mathf.Abs(coastNoise - 0.5f) * 2f;
            float beachMask = Mathf.SmoothStep(0f, 1f, shoreBand);
            float shelfNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.17f) * 0.05f, (z + noiseOffsetZ * 0.17f) * 0.05f);
            float cliffNoise = Mathf.Pow(Mathf.PerlinNoise((x + noiseOffsetX * 0.51f) * 0.03f, (z - noiseOffsetZ * 0.51f) * 0.03f), 1.8f);
            float coastalDuneNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.41f) * 0.094f, (z + noiseOffsetZ * 0.41f) * 0.094f);
            float coastalHeight =
                WaterLevel - 2.1f +
                beachMask * 3.1f +
                shelfNoise * 2.4f +
                cliffNoise * Mathf.Lerp(1.8f, 6.2f, MountainBias) * Mathf.Lerp(0.42f, 1f, beachMask) +
                coastalDuneNoise * SandBias * 1.35f;
            return ShapeTerrainHeight(x, z, coastalHeight, 2, 24);
        }

        if (IsFrozenWorld)
        {
            float ridgeNoise = Mathf.Pow(Mathf.PerlinNoise((x + noiseOffsetX * 0.58f) * 0.042f, (z - noiseOffsetZ * 0.58f) * 0.042f), 2.1f);
            float shelfNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.16f) * 0.072f, (z + noiseOffsetZ * 0.16f) * 0.072f);
            float frostErosion = Mathf.Abs(Mathf.PerlinNoise((x + noiseOffsetX * 0.27f) * 0.11f, (z - noiseOffsetZ * 0.27f) * 0.11f) - 0.5f) * 2f;
            float frozenHeight = 5.4f + ridgeNoise * 10.4f + shelfNoise * 2.2f - frostErosion * 1.7f;
            return ShapeTerrainHeight(x, z, frozenHeight, 3, 28);
        }

        float continents = Mathf.PerlinNoise((x + noiseOffsetX) * 0.032f, (z + noiseOffsetZ) * 0.032f);
        float hills = Mathf.PerlinNoise((x - noiseOffsetX * 0.4f) * 0.078f, (z + noiseOffsetZ * 0.4f) * 0.078f);
        float mountains = Mathf.Pow(Mathf.PerlinNoise((x + noiseOffsetX * 0.62f) * 0.045f, (z - noiseOffsetZ * 0.62f) * 0.045f), 2.15f);
        float erosion = Mathf.Abs(Mathf.PerlinNoise((x - noiseOffsetX * 0.8f) * 0.13f, (z - noiseOffsetZ * 0.8f) * 0.13f) - 0.5f) * 2f;
        float lowlands = Mathf.PerlinNoise((x + noiseOffsetX * 0.18f) * 0.02f, (z - noiseOffsetZ * 0.18f) * 0.02f);
        float duneNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.56f) * 0.095f, (z + noiseOffsetZ * 0.56f) * 0.095f);
        float terraceNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.14f) * 0.046f, (z - noiseOffsetZ * 0.14f) * 0.046f);
        float plainNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.22f) * 0.018f, (z + noiseOffsetZ * 0.22f) * 0.018f);
        float mountainStrength = Mathf.Lerp(0.76f, 1.45f, MountainBias);
        float waterDepression = Mathf.Lerp(0.4f, 2.4f, WaterBias);
        float fertilitySmoothing = Mathf.Lerp(2.6f, 1.55f, Mathf.Clamp01(ForestBias * 0.45f + MeadowBias * 0.55f));
        float duneLift = Mathf.Lerp(0f, 2.2f, SandBias) * duneNoise;
        float walkwayBias = Mathf.Clamp01(0.22f + PathBias * 0.5f + MeadowBias * 0.24f - MountainBias * 0.12f);
        float baseHeight =
            4f +
            continents * Mathf.Lerp(5.6f, 7.3f, WaterBias) +
            hills * Mathf.Lerp(2.8f, 4.8f, Mathf.Clamp01(MountainBias * 0.55f + MeadowBias * 0.45f)) +
            mountains * 9.2f * mountainStrength +
            lowlands * Mathf.Lerp(1.2f, 2.8f, WaterBias) +
            duneLift -
            erosion * fertilitySmoothing -
            waterDepression;
        float terraceStep = Mathf.Lerp(2.2f, 1.45f, walkwayBias);
        float terracedHeight = Mathf.Round(baseHeight / terraceStep) * terraceStep;
        float plainMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.48f, 0.76f, plainNoise));
        plainMask *= 1f - Mathf.Clamp01(mountains * 1.25f);
        float terraceMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.38f, 0.82f, terraceNoise));
        float blendedHeight = Mathf.Lerp(baseHeight, terracedHeight, terraceMask * plainMask * walkwayBias);
        return ShapeTerrainHeight(x, z, blendedHeight, 2, 26);
    }

    private int ShapeTerrainHeight(int x, int z, float rawHeight, int minimum, int maximum)
    {
        float verticalScale = IsVolcanicWorld || IsFrozenWorld
            ? 0.72f
            : (IsHyperAridWorld ? 0.58f : 0.52f);
        verticalScale = Mathf.Lerp(verticalScale, 0.78f, Mathf.Clamp01(MountainBias * 0.45f + CanyonBias * 0.2f));
        verticalScale = Mathf.Lerp(verticalScale, 0.48f, Mathf.Clamp01(PathBias * 0.24f + MeadowBias * 0.2f + WaterBias * 0.18f));

        // The field is defined in world coordinates. A growing radius must never
        // change the height of an already sampled column (the old moving taper
        // produced a water trench at every expansion boundary).
        float compressedHeight = WaterLevel + (rawHeight - WaterLevel) * verticalScale;
        compressedHeight += SampleTerrainMicrorelief(x, z);
        float radius = MaxWorldRadius;
        float distance = new Vector2(x, z).magnitude;
        float edgeStart = radius * Mathf.Lerp(0.62f, 0.76f, Mathf.Clamp01(PathBias * 0.42f + MeadowBias * 0.28f + WaterBias * 0.16f));
        float edgeBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edgeStart, radius, distance));
        float edgeTarget = WaterLevel - Mathf.Lerp(0.9f, 1.8f, Mathf.Clamp01(WaterBias * 0.58f + SandBias * 0.22f + MeadowBias * 0.2f));
        float taperedHeight = Mathf.Lerp(compressedHeight, edgeTarget, edgeBlend);

        if (!IsVolcanicWorld && !IsFrozenWorld)
        {
            float safeCeiling = WaterLevel + Mathf.Lerp(5.2f, 8.4f, MountainBias);
            taperedHeight = Mathf.Min(taperedHeight, safeCeiling);
        }

        taperedHeight = BlendLegacyTerrainBoundary(distance, taperedHeight, edgeTarget);
        return Mathf.Clamp(Mathf.RoundToInt(taperedHeight), minimum, maximum);
    }

    private float BlendLegacyTerrainBoundary(float distance, float canonicalHeight, float oldEdgeHeight)
    {
        if (legacyTerrainRadius <= 0 || distance < legacyTerrainRadius)
        {
            return canonicalHeight;
        }

        // v10 and older saves have an artificial low shoreline at their last
        // generated radius. Keep that saved rim intact and join only NEW columns
        // to the improved field. This origin is persisted, never moved outward
        // on subsequent expansions, so the transition cannot repeat forever.
        const float transitionWidth = 8f;
        float blend = Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(legacyTerrainRadius, legacyTerrainRadius + transitionWidth, distance));
        return Mathf.Lerp(oldEdgeHeight, canonicalHeight, blend);
    }

    private VoxelBlockType GetTerrainBlockType(int x, int z, int y, int surfaceHeight)
    {
        if (IsHyperAridWorld)
        {
            float stoneNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.31f) * 0.041f, (z - noiseOffsetZ * 0.31f) * 0.041f);
            bool rockyShelf = surfaceHeight >= WaterLevel + 4 + Mathf.RoundToInt(CanyonBias * 4f) && stoneNoise < 0.44f;
            bool duneCrest = Mathf.PerlinNoise((x - noiseOffsetX * 0.17f) * 0.11f, (z + noiseOffsetZ * 0.17f) * 0.11f) > 0.68f;

            if (y == surfaceHeight)
            {
                if (TerrainLanguage == "wadi-oasis" && WaterBias > 0.2f && surfaceHeight <= WaterLevel + 1 && stoneNoise > 0.56f)
                {
                    return VoxelBlockType.Moss;
                }

                if (rockyShelf)
                {
                    return duneCrest ? VoxelBlockType.Basalt : VoxelBlockType.Stone;
                }

                return VoxelBlockType.Sand;
            }

            if (y >= surfaceHeight - 1)
            {
                return rockyShelf ? VoxelBlockType.Stone : VoxelBlockType.Sand;
            }

            if (y >= surfaceHeight - 3)
            {
                return rockyShelf ? VoxelBlockType.Stone : VoxelBlockType.Dirt;
            }

            return VoxelBlockType.Stone;
        }

        if (IsVolcanicWorld)
        {
            float basaltNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.23f) * 0.053f, (z - noiseOffsetZ * 0.23f) * 0.053f);
            bool ashLowland = surfaceHeight <= WaterLevel + 3 && basaltNoise > 0.56f;
            bool hardenedCrust = surfaceHeight >= WaterLevel + 8 || basaltNoise < 0.44f;

            if (y == surfaceHeight)
            {
                if (ashLowland)
                {
                    return VoxelBlockType.Sand;
                }

                return hardenedCrust ? VoxelBlockType.Basalt : VoxelBlockType.Stone;
            }

            if (y >= surfaceHeight - 1)
            {
                return hardenedCrust ? VoxelBlockType.Basalt : VoxelBlockType.Stone;
            }

            if (y >= surfaceHeight - 3)
            {
                return VoxelBlockType.Stone;
            }

            return VoxelBlockType.Basalt;
        }

        if (IsWetlandWorld)
        {
            float marshNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.19f) * 0.072f, (z + noiseOffsetZ * 0.19f) * 0.072f);
            bool siltBank = surfaceHeight <= WaterLevel + 1 && marshNoise < 0.34f;
            bool mossShelf = surfaceHeight <= WaterLevel + 3 || marshNoise > 0.48f;

            if (y == surfaceHeight)
            {
                if (siltBank)
                {
                    return VoxelBlockType.Sand;
                }

                return mossShelf ? VoxelBlockType.Moss : VoxelBlockType.Grass;
            }

            if (y >= surfaceHeight - 2)
            {
                return siltBank ? VoxelBlockType.Dirt : VoxelBlockType.Dirt;
            }

            return VoxelBlockType.Stone;
        }

        if (IsCoastalWorld)
        {
            float cliffNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.37f) * 0.048f, (z - noiseOffsetZ * 0.37f) * 0.048f);
            bool surfBeach = surfaceHeight <= WaterLevel + 2 + Mathf.RoundToInt(SandBias * 1.4f);
            bool seaCliff = surfaceHeight >= WaterLevel + 5 && cliffNoise < 0.42f;

            if (y == surfaceHeight)
            {
                if (surfBeach)
                {
                    return VoxelBlockType.Sand;
                }

                if (seaCliff)
                {
                    return VoxelBlockType.Stone;
                }

                return VegetationDensity > 0.34f && cliffNoise > 0.52f ? VoxelBlockType.Grass : VoxelBlockType.Moss;
            }

            if (y >= surfaceHeight - 1)
            {
                return seaCliff ? VoxelBlockType.Stone : (surfBeach ? VoxelBlockType.Sand : VoxelBlockType.Dirt);
            }

            if (y >= surfaceHeight - 3)
            {
                return seaCliff ? VoxelBlockType.Stone : VoxelBlockType.Dirt;
            }

            return VoxelBlockType.Stone;
        }

        if (IsFrozenWorld)
        {
            float frostNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.28f) * 0.061f, (z + noiseOffsetZ * 0.28f) * 0.061f);
            bool frozenRock = surfaceHeight >= WaterLevel + 6 || frostNoise < 0.36f;

            if (y == surfaceHeight)
            {
                if (surfaceHeight <= WaterLevel + 1)
                {
                    return VoxelBlockType.Sand;
                }

                return frozenRock ? VoxelBlockType.Stone : VoxelBlockType.Moss;
            }

            if (y >= surfaceHeight - 2)
            {
                return frozenRock ? VoxelBlockType.Stone : VoxelBlockType.Dirt;
            }

            return VoxelBlockType.Stone;
        }

        float moistureNoise = Mathf.PerlinNoise((x - noiseOffsetX * 0.26f) * 0.06f, (z + noiseOffsetZ * 0.26f) * 0.06f);
        float moisture = Mathf.Clamp01(
            moistureNoise +
            (WaterBias - 0.5f) * 0.24f +
            (ForestBias - 0.5f) * 0.16f +
            (MeadowBias - 0.5f) * 0.12f -
            SandBias * 0.22f);
        bool isBeach = surfaceHeight <= WaterLevel + 1 + Mathf.RoundToInt(WaterBias * 1.4f) &&
                       (moisture > 0.24f || SandBias > 0.66f);
        bool rockyHighland = surfaceHeight >= WaterLevel + Mathf.RoundToInt(Mathf.Lerp(7f, 5f, MountainBias)) &&
                             moisture < 0.54f - MountainBias * 0.08f;
        bool alpine = surfaceHeight >= WaterLevel + Mathf.RoundToInt(Mathf.Lerp(11f, 8f, MountainBias));
        bool lushLowland = surfaceHeight <= WaterLevel + 5 && moisture > 0.66f && SandBias < 0.5f;

        if (y == surfaceHeight)
        {
            if (isBeach)
            {
                return VoxelBlockType.Sand;
            }

            if (alpine || rockyHighland)
            {
                return moisture > 0.46f && !alpine && ForestBias > 0.42f ? VoxelBlockType.Moss : VoxelBlockType.Stone;
            }

            if (lushLowland || moisture > Mathf.Lerp(0.64f, 0.52f, ForestBias))
            {
                return VoxelBlockType.Moss;
            }

            return GrassSurfacePreference(x, z, moisture) ? VoxelBlockType.Grass : VoxelBlockType.Moss;
        }

        if (alpine && y >= surfaceHeight - 2)
        {
            return VoxelBlockType.Stone;
        }

        if (rockyHighland && y >= surfaceHeight - 1)
        {
            return VoxelBlockType.Stone;
        }

        if (y >= surfaceHeight - 2)
        {
            return isBeach ? VoxelBlockType.Sand : VoxelBlockType.Dirt;
        }

        return VoxelBlockType.Stone;
    }

    private VoxelBlockType GetBuildingBodyType(EvolvingBuilding building)
    {
        switch (ResolveArchitecturePalette())
        {
            case ArchitecturePalette.Desert:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Sand : VoxelBlockType.Marble;
            case ArchitecturePalette.Classical:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Brick;
            case ArchitecturePalette.Urban:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Slate : VoxelBlockType.Brick;
            case ArchitecturePalette.Maritime:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Wood : VoxelBlockType.Brick;
            case ArchitecturePalette.Sacred:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Basalt;
            case ArchitecturePalette.Fortress:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Basalt : VoxelBlockType.Slate;
            default:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Brick : VoxelBlockType.Slate;
        }
    }

    private VoxelBlockType GetBuildingFloorType(EvolvingBuilding building)
    {
        switch (ResolveArchitecturePalette())
        {
            case ArchitecturePalette.Desert:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Sand;
            case ArchitecturePalette.Classical:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Slate;
            case ArchitecturePalette.Urban:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Slate : VoxelBlockType.Brick;
            case ArchitecturePalette.Maritime:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Wood : VoxelBlockType.Slate;
            case ArchitecturePalette.Sacred:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Slate;
            case ArchitecturePalette.Fortress:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Slate : VoxelBlockType.Brick;
            default:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Wood : VoxelBlockType.Brick;
        }
    }

    private VoxelBlockType GetBuildingRoofType(EvolvingBuilding building)
    {
        switch (ResolveArchitecturePalette())
        {
            case ArchitecturePalette.Desert:
                return building.RoofProfile == 2 ? VoxelBlockType.Basalt : VoxelBlockType.Marble;
            case ArchitecturePalette.Classical:
                return building.RoofProfile == 2 ? VoxelBlockType.Marble : VoxelBlockType.Slate;
            case ArchitecturePalette.Urban:
                return building.RoofProfile == 2 ? VoxelBlockType.Basalt : VoxelBlockType.Slate;
            case ArchitecturePalette.Maritime:
                return building.RoofProfile == 2 ? VoxelBlockType.Slate : VoxelBlockType.Wood;
            case ArchitecturePalette.Sacred:
                return building.RoofProfile == 2 ? VoxelBlockType.Basalt : VoxelBlockType.Marble;
            case ArchitecturePalette.Fortress:
                return building.RoofProfile == 2 ? VoxelBlockType.Basalt : VoxelBlockType.Slate;
            default:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Slate : VoxelBlockType.Brick;
        }
    }

    private VoxelBlockType GetBuildingAccentType(EvolvingBuilding building)
    {
        switch (ResolveArchitecturePalette())
        {
            case ArchitecturePalette.Desert:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Basalt : VoxelBlockType.Marble;
            case ArchitecturePalette.Classical:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Brick : VoxelBlockType.Marble;
            case ArchitecturePalette.Urban:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Marble : VoxelBlockType.Slate;
            case ArchitecturePalette.Maritime:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Wood : VoxelBlockType.Marble;
            case ArchitecturePalette.Sacred:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Glowstone : VoxelBlockType.Marble;
            case ArchitecturePalette.Fortress:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Brick : VoxelBlockType.Marble;
            default:
                return building.StyleSeed % 3 == 0 ? VoxelBlockType.Crystal : VoxelBlockType.Wood;
        }
    }

    private VoxelBlockType GetBuildingLightType(EvolvingBuilding building)
    {
        switch (ResolveArchitecturePalette())
        {
            case ArchitecturePalette.Desert:
                return building.CrownStyle == 2 ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone;
            case ArchitecturePalette.Classical:
                return building.CrownStyle == 2 ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone;
            case ArchitecturePalette.Urban:
                return building.CrownStyle == 2 ? VoxelBlockType.Glowstone : VoxelBlockType.Crystal;
            case ArchitecturePalette.Maritime:
                return building.CrownStyle == 2 ? VoxelBlockType.Glowstone : VoxelBlockType.Crystal;
            case ArchitecturePalette.Sacred:
                return building.CrownStyle == 2 ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone;
            case ArchitecturePalette.Fortress:
                return building.CrownStyle == 2 ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone;
            default:
                return building.StyleSeed % 2 == 0 ? VoxelBlockType.Glowstone : VoxelBlockType.Crystal;
        }
    }

    private ArchitecturePalette ResolveArchitecturePalette()
    {
        if (PreferSandstoneStructures)
        {
            return ArchitecturePalette.Desert;
        }

        if (PrefersClassicalSculpture || CivilizationTheme == "classical")
        {
            return ArchitecturePalette.Classical;
        }

        if (CivilizationTheme == "urban" || IsUrbanWorld)
        {
            return ArchitecturePalette.Urban;
        }

        if (CivilizationTheme == "maritime")
        {
            return ArchitecturePalette.Maritime;
        }

        if (CivilizationTheme == "sacred" || CivilizationTheme == "riverine")
        {
            return ArchitecturePalette.Sacred;
        }

        if (CivilizationTheme == "fortress")
        {
            return ArchitecturePalette.Fortress;
        }

        return ArchitecturePalette.Frontier;
    }

    private enum ArchitecturePalette
    {
        Frontier,
        Desert,
        Classical,
        Urban,
        Maritime,
        Sacred,
        Fortress
    }

    private static bool IsSolid(VoxelBlockType type)
    {
        return type != VoxelBlockType.Water && type != VoxelBlockType.Bloom;
    }

    private static bool CountsAsSurface(VoxelBlockType type)
    {
        return type == VoxelBlockType.Grass ||
               type == VoxelBlockType.Dirt ||
               type == VoxelBlockType.Stone ||
               type == VoxelBlockType.Sand ||
               type == VoxelBlockType.Moss ||
               type == VoxelBlockType.Path;
    }

    private static bool IsFertileSurface(VoxelBlockType type)
    {
        return type == VoxelBlockType.Grass || type == VoxelBlockType.Moss;
    }

    private static Vector3 GridToWorldPosition(Vector3Int coordinates)
    {
        return new Vector3(coordinates.x * BlockSize, coordinates.y * BlockSize, coordinates.z * BlockSize);
    }

    private static Vector3 GridToWorldPosition(float x, float y, float z)
    {
        return new Vector3(x * BlockSize, y * BlockSize, z * BlockSize);
    }

    private static Vector3 GetBlockScale(VoxelBlockType type)
    {
        return type == VoxelBlockType.Bloom ? new Vector3(0.35f, 0.55f, 0.35f) : Vector3.one;
    }

    private static Vector3 GetPositionOffset(VoxelBlockType type)
    {
        return type == VoxelBlockType.Bloom ? new Vector3(0f, -0.2f, 0f) : Vector3.zero;
    }

    private bool WithinWorldBounds(Vector3Int coordinates)
    {
        int horizontalLimit = Mathf.Max(currentWorldRadius + 10, WorldRadius + 10);
        return coordinates.x >= -horizontalLimit &&
               coordinates.x <= horizontalLimit &&
               coordinates.z >= -horizontalLimit &&
               coordinates.z <= horizontalLimit &&
               coordinates.y >= 0 &&
               coordinates.y <= MaxBuildHeight;
    }

    private bool IsColumnInsideWorld(Vector2Int column)
    {
        return IsColumnWithinRadius(column, currentWorldRadius);
    }

    private bool IsColumnInTraversalReserve(Vector2Int column, float extraRadius = 0f)
    {
        if (surfaceHeights.Count == 0)
        {
            return false;
        }

        Vector2Int traversalCenter = FindSpawnColumn();
        return Vector2.Distance(
            new Vector2(traversalCenter.x, traversalCenter.y),
            new Vector2(column.x, column.y)) < TraversalReserveRadius + extraRadius;
    }

    private static bool IsColumnInBand(Vector2Int column, int innerExclusiveRadius, int outerInclusiveRadius)
    {
        int distanceSquared = column.x * column.x + column.y * column.y;
        int innerSquared = innerExclusiveRadius <= 0 ? -1 : innerExclusiveRadius * innerExclusiveRadius;
        int outerSquared = outerInclusiveRadius * outerInclusiveRadius;
        return distanceSquared > innerSquared && distanceSquared <= outerSquared;
    }

    private static bool IsColumnWithinRadius(Vector2Int column, int radius)
    {
        return column.x * column.x + column.y * column.y <= radius * radius;
    }

    private bool IsFertileColumn(Vector2Int column)
    {
        if (!surfaceHeights.TryGetValue(column, out int height))
        {
            return false;
        }

        Vector3Int position = new Vector3Int(column.x, height, column.y);
        return blocks.TryGetValue(position, out VoxelBlock block) && IsFertileSurface(block.Type);
    }

    private bool IsFlatArea(Vector2Int center, int radius, int tolerance)
    {
        if (!surfaceHeights.TryGetValue(center, out int centerHeight))
        {
            return false;
        }

        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int height))
                {
                    return false;
                }

                if (Mathf.Abs(height - centerHeight) > tolerance)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private int GetHighestSurfaceInArea(Vector2Int center, int radius)
    {
        int highest = int.MinValue;
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (surfaceHeights.TryGetValue(column, out int height))
                {
                    highest = Mathf.Max(highest, height);
                }
            }
        }

        return highest == int.MinValue ? 0 : highest;
    }

    private int GetAverageSurfaceHeightInArea(Vector2Int center, int radius)
    {
        int total = 0;
        int count = 0;
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int height))
                {
                    continue;
                }

                total += height;
                count++;
            }
        }

        return count == 0 ? 0 : Mathf.RoundToInt((float)total / count);
    }

    private VoxelBlockType PickSurfaceType(Vector2Int column, int targetY)
    {
        if (IsHyperAridWorld)
        {
            if (TerrainLanguage == "wadi-oasis" && targetY <= WaterLevel + 1 && AllowsRareOasis)
            {
                return VoxelBlockType.Moss;
            }

            if (targetY >= WaterLevel + 5 && CanyonBias > 0.3f && Mathf.PerlinNoise((column.x + noiseOffsetX * 0.2f) * 0.08f, (column.y - noiseOffsetZ * 0.2f) * 0.08f) < 0.34f)
            {
                return VoxelBlockType.Stone;
            }

            return VoxelBlockType.Sand;
        }

        if (IsVolcanicWorld)
        {
            if (targetY <= WaterLevel + 2)
            {
                return VoxelBlockType.Sand;
            }

            float volcanicNoise = Mathf.PerlinNoise((column.x + noiseOffsetX * 0.38f) * 0.094f, (column.y - noiseOffsetZ * 0.38f) * 0.094f);
            if (targetY >= WaterLevel + 9 || volcanicNoise < 0.46f)
            {
                return VoxelBlockType.Basalt;
            }

            return VoxelBlockType.Stone;
        }

        if (IsWetlandWorld)
        {
            if (targetY <= WaterLevel + 1 && Mathf.PerlinNoise((column.x - noiseOffsetX * 0.22f) * 0.082f, (column.y + noiseOffsetZ * 0.22f) * 0.082f) < 0.32f)
            {
                return VoxelBlockType.Sand;
            }

            return targetY <= WaterLevel + 3 ? VoxelBlockType.Moss : VoxelBlockType.Grass;
        }

        if (IsCoastalWorld)
        {
            if (targetY <= WaterLevel + 2 + Mathf.RoundToInt(SandBias * 1.2f))
            {
                return VoxelBlockType.Sand;
            }

            float coastNoise = Mathf.PerlinNoise((column.x + noiseOffsetX * 0.29f) * 0.088f, (column.y - noiseOffsetZ * 0.29f) * 0.088f);
            if (targetY >= WaterLevel + 7 && coastNoise < 0.4f)
            {
                return VoxelBlockType.Stone;
            }

            return VegetationDensity > 0.32f && coastNoise > 0.54f ? VoxelBlockType.Grass : VoxelBlockType.Moss;
        }

        if (IsFrozenWorld)
        {
            if (targetY <= WaterLevel + 1)
            {
                return VoxelBlockType.Sand;
            }

            return targetY >= WaterLevel + 8 ? VoxelBlockType.Stone : VoxelBlockType.Moss;
        }

        if (targetY <= WaterLevel + 1 + Mathf.RoundToInt(WaterBias * 1.4f) || (SandBias > 0.68f && targetY <= WaterLevel + 3))
        {
            return VoxelBlockType.Sand;
        }

        float value = Mathf.PerlinNoise((column.x + noiseOffsetX * 0.4f) * 0.11f, (column.y - noiseOffsetZ * 0.4f) * 0.11f);
        float verdantBias = value + ForestBias * 0.2f + MeadowBias * 0.16f - SandBias * 0.28f;
        if (targetY >= WaterLevel + 8 && MountainBias > 0.72f && value < 0.24f)
        {
            return VoxelBlockType.Stone;
        }

        return verdantBias > 0.58f ? VoxelBlockType.Moss : VoxelBlockType.Grass;
    }

    private VoxelBlockType PickSubsurfaceType(int targetY, int topY)
    {
        if (IsHyperAridWorld)
        {
            return targetY >= topY - 1 ? VoxelBlockType.Sand : VoxelBlockType.Stone;
        }

        if (IsVolcanicWorld)
        {
            return targetY >= topY - 1 ? VoxelBlockType.Stone : VoxelBlockType.Basalt;
        }

        if (IsWetlandWorld)
        {
            return targetY >= topY - 2 ? VoxelBlockType.Dirt : VoxelBlockType.Stone;
        }

        if (IsCoastalWorld)
        {
            if (topY <= WaterLevel + 3 && targetY >= topY - 2)
            {
                return VoxelBlockType.Sand;
            }

            return targetY >= topY - 1 ? VoxelBlockType.Dirt : VoxelBlockType.Stone;
        }

        if (IsFrozenWorld)
        {
            return targetY >= topY - 2 ? VoxelBlockType.Dirt : VoxelBlockType.Stone;
        }

        if (SandBias > 0.68f && targetY >= topY - 2 && topY <= WaterLevel + 5)
        {
            return VoxelBlockType.Sand;
        }

        return targetY >= topY - 1 ? VoxelBlockType.Dirt : VoxelBlockType.Stone;
    }

    private bool GrassSurfacePreference(int x, int z, float moisture)
    {
        float grassNoise = Mathf.PerlinNoise((x + noiseOffsetX * 0.33f) * 0.085f, (z - noiseOffsetZ * 0.33f) * 0.085f);
        float grassThreshold = Mathf.Lerp(0.62f, 0.4f, MeadowBias) - moisture * 0.12f + SandBias * 0.08f;
        return grassNoise > grassThreshold;
    }
}
