using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private void EnsurePrimaryTraversalZone()
    {
        Vector2Int hub = FindSpawnColumn();
        int radius = TraversalReserveRadius;
        FlattenTraversalArea(hub, radius);

        Vector2Int[] avenues =
        {
            Vector2Int.right,
            Vector2Int.left,
            Vector2Int.up,
            Vector2Int.down
        };

        for (int i = 0; i < avenues.Length; i++)
        {
            Vector2Int avenueCenter = hub + avenues[i] * Mathf.Max(3, radius / 2);
            FlattenTraversalArea(avenueCenter, Mathf.Max(4, radius - 4));
        }

        ClearTraversalZoneObstacles(hub, radius + 1);
        RecalculateSurfaceHeightsInArea(hub, radius + 2);
    }

    private void SeedInitialLandscapePrecision()
    {
        int detailBoost = BlockSize <= 0.262f ? 2 : (BlockSize <= 0.33f ? 1 : 0);
        int terracePasses = Mathf.Clamp(5 + detailBoost + Mathf.RoundToInt(PathBias * 4f + MeadowBias * 2f + Monumentality), 5, 13);
        SeedWalkableTerraces(0, currentWorldRadius, terracePasses);

        int clusterPasses = Mathf.Clamp(18 + detailBoost * 2 + Mathf.RoundToInt(MountainBias * 4f + MeadowBias * 2f + Monumentality * 2f), 18, 30);
        for (int i = 0; i < clusterPasses; i++)
        {
            AddLandscapePrecisionCluster(RandomSurfaceColumn(), random.Next(2, 5 + detailBoost));
        }
    }

    private void PolishExpansionBand(int innerExclusiveRadius, int outerInclusiveRadius)
    {
        int detailBoost = BlockSize <= 0.262f ? 2 : (BlockSize <= 0.33f ? 1 : 0);
        int terracePasses = Mathf.Clamp(3 + detailBoost + (outerInclusiveRadius - innerExclusiveRadius) + Mathf.RoundToInt(PathBias * 2f + Monumentality), 3, 11);
        SeedWalkableTerraces(innerExclusiveRadius, outerInclusiveRadius, terracePasses);

        int passes = Mathf.Clamp(outerInclusiveRadius - innerExclusiveRadius + 4 + detailBoost + Mathf.RoundToInt(Monumentality * 1.2f), 5, 11);
        for (int i = 0; i < passes; i++)
        {
            AddLandscapePrecisionCluster(
                RandomExpansionSurfaceColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius),
                random.Next(3, 6 + detailBoost));
        }
    }

    private bool TryEnhanceEnvironmentPrecision(out string message)
    {
        if (random.NextDouble() > 0.58 && TryShapeWalkableTerrace(out message))
        {
            return true;
        }

        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int center = currentWorldRadius > WorldRadius + 4 && random.NextDouble() > 0.45
                ? RandomExpansionSurfaceColumn(Mathf.Max(6, currentWorldRadius - 10), currentWorldRadius, true, RemoteEvolutionMinRadius)
                : RandomSurfaceColumn(true, RemoteEvolutionMinRadius);

            if (AddLandscapePrecisionCluster(center, random.Next(3, 6)) > 0)
            {
                message = "演化：灌丛、湿地边、碎石肩、台地边和道路肩部把环境精度又推高了一层。";
                return true;
            }
        }

        message = "演化：环境细节模块正在寻找下一块可以继续雕刻的地表。";
        return false;
    }

    private void SeedWalkableTerraces(int innerExclusiveRadius, int outerInclusiveRadius, int passes)
    {
        for (int i = 0; i < passes; i++)
        {
            Vector2Int center = innerExclusiveRadius <= 0
                ? RandomFlatColumn(false, 0, 3, 4)
                : RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 3, 4, true, RemoteEvolutionMinRadius);
            CreateWalkableTerraceAt(center, random.Next(4, 7));
        }
    }

    private bool TryShapeWalkableTerrace(out string message)
    {
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = currentWorldRadius > WorldRadius + 4
                ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 12), currentWorldRadius, 3, 4, true, RemoteEvolutionMinRadius)
                : RandomFlatColumn(true, RemoteEvolutionMinRadius, 3, 4);
            if (CreateWalkableTerraceAt(center, random.Next(4, 7)))
            {
                message = "演化：远处地表被抛光成了更平缓的台地，新的可步行区域扩展开了。";
                return true;
            }
        }

        message = "演化：地形精修器正在寻找下一块适合展开的平缓台地。";
        return false;
    }

    private bool CreateWalkableTerraceAt(Vector2Int center, int radius)
    {
        if (!surfaceHeights.TryGetValue(center, out int centerHeight) ||
            centerHeight <= WaterLevel ||
            IsFeatureTooCloseToBuilding(center, radius + 5f) ||
            IsColumnInPlayerQuietZone(center, radius + 2f))
        {
            return false;
        }

        int averageHeight = GetAverageSurfaceHeightInArea(center, radius);
        int highestHeight = GetHighestSurfaceInArea(center, radius);
        if (averageHeight <= WaterLevel)
        {
            return false;
        }

        int plateauHeight = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(centerHeight, averageHeight, 0.72f)), WaterLevel + 1, MaxBuildHeight - 5);
        int touched = 0;

        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int currentHeight) || IsColumnInPlayerQuietZone(column))
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                if (distance > radius + 0.3f)
                {
                    continue;
                }

                Vector3Int groundPosition = new Vector3Int(x, currentHeight, z);
                if (blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock) && groundBlock.Type == VoxelBlockType.Water)
                {
                    continue;
                }

                float innerRadius = radius * 0.56f;
                float flattenStrength = distance <= innerRadius
                    ? 1f
                    : 1f - Mathf.InverseLerp(innerRadius, radius + 0.3f, distance);
                int targetHeight = Mathf.RoundToInt(Mathf.Lerp(currentHeight, plateauHeight, flattenStrength * 0.92f));
                if (distance <= radius * 0.32f)
                {
                    targetHeight = plateauHeight;
                }

                targetHeight = Mathf.Clamp(targetHeight, WaterLevel + 1, MaxBuildHeight - 4);
                if (Mathf.Abs(targetHeight - currentHeight) == 0 && highestHeight - averageHeight <= 1)
                {
                    continue;
                }

                if (targetHeight > currentHeight)
                {
                    for (int layer = currentHeight + 1; layer <= targetHeight; layer++)
                    {
                        bool isTop = layer == targetHeight;
                        VoxelBlockType type = isTop ? PickSurfaceType(column, layer) : PickSubsurfaceType(layer, targetHeight);
                        SetBlock(new Vector3Int(column.x, layer, column.y), type, isTop && CountsAsSurface(type));
                    }
                }
                else
                {
                    ClearColumnRange(column, targetHeight + 1, Mathf.Min(MaxBuildHeight, currentHeight + 8));
                    VoxelBlockType type = PickSurfaceType(column, targetHeight);
                    SetBlock(new Vector3Int(column.x, targetHeight, column.y), type, CountsAsSurface(type));
                }

                touched++;
            }
        }

        if (touched <= 4)
        {
            return false;
        }

        RecalculateSurfaceHeightsInArea(center, radius + 1);
        SoftenSurfaceContoursAround(center, radius + 2);
        return true;
    }

    private void ClearColumnRange(Vector2Int column, int startY, int endY)
    {
        for (int y = startY; y <= endY; y++)
        {
            ClearBlockSilently(new Vector3Int(column.x, y, column.y));
        }
    }

    private int AddLandscapePrecisionCluster(Vector2Int center, int radius)
    {
        int placed = 0;
        // Better detail must not turn into unbounded obstacle density. The
        // learned grammar chooses habitats; each pass has a hard work budget.
        int placementBudget = Mathf.Clamp(radius * 3 + AdaptiveDetailLevel * 4, 12, 30);

        for (int x = center.x - radius; x <= center.x + radius && placed < placementBudget; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius && placed < placementBudget; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int surfaceY))
                {
                    continue;
                }

                if (IsColumnInPlayerQuietZone(column))
                {
                    continue;
                }

                if (IsColumnInTraversalReserve(column, 1f))
                {
                    continue;
                }

                if (Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z)) > radius + 0.25f)
                {
                    continue;
                }

                Vector3Int groundPosition = new Vector3Int(x, surfaceY, z);
                if (!blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock))
                {
                    continue;
                }

                Vector3Int aboveGround = new Vector3Int(x, surfaceY + 1, z);
                if (blocks.ContainsKey(aboveGround))
                {
                    continue;
                }

                // Leave the walking surface and building entrances clear.
                if (groundBlock.Type == VoxelBlockType.Path || IsFeatureTooCloseToBuilding(column, 2f))
                {
                    continue;
                }

                float habitatPatch = Mathf.PerlinNoise((x + noiseOffsetX) * 0.16f, (z + noiseOffsetZ) * 0.16f);
                float suitability = Mathf.Clamp01(0.4f + habitatPatch * 0.42f + AdaptiveTerrainDetail(x, z) * 0.2f);
                if (random.NextDouble() > suitability)
                {
                    continue;
                }

                bool nearWater = HasAdjacentSurfaceType(column, VoxelBlockType.Water, 1);
                bool nearPath = HasAdjacentSurfaceType(column, VoxelBlockType.Path, 1);
                int localRelief = GetLocalHeightRange(column, 1);

                if (IsAridWorld)
                {
                    if (AllowsRareOasis && nearWater && localRelief <= 1 && (groundBlock.Type == VoxelBlockType.Sand || groundBlock.Type == VoxelBlockType.Moss) && random.NextDouble() > 0.72)
                    {
                        SetBlock(groundPosition, VoxelBlockType.Moss, true);
                        if (random.NextDouble() > 0.58)
                        {
                            SetBlock(aboveGround, VoxelBlockType.Bloom, false);
                            placed++;
                        }

                        placed++;
                        continue;
                    }

                    if ((groundBlock.Type == VoxelBlockType.Sand || groundBlock.Type == VoxelBlockType.Path) && nearPath && localRelief <= 1 && random.NextDouble() > 0.64)
                    {
                        SetBlock(aboveGround, random.NextDouble() > 0.55 ? VoxelBlockType.Stone : VoxelBlockType.Brick, false);
                        placed++;
                        continue;
                    }

                    if ((groundBlock.Type == VoxelBlockType.Sand || groundBlock.Type == VoxelBlockType.Stone || groundBlock.Type == VoxelBlockType.Basalt) && localRelief >= 2 && random.NextDouble() > 0.58)
                    {
                        VoxelBlockType slopeType = groundBlock.Type == VoxelBlockType.Sand ? VoxelBlockType.Stone : VoxelBlockType.Basalt;
                        SetBlock(groundPosition, slopeType, true);
                        SetBlock(aboveGround, slopeType, false);
                        placed += 2;
                        continue;
                    }

                    if ((groundBlock.Type == VoxelBlockType.Sand || groundBlock.Type == VoxelBlockType.Stone || groundBlock.Type == VoxelBlockType.Basalt) && random.NextDouble() > 0.72)
                    {
                        SetBlock(aboveGround, random.NextDouble() > 0.48 ? VoxelBlockType.Basalt : VoxelBlockType.Brick, false);
                        placed++;
                    }

                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss) && random.NextDouble() > 0.84)
                {
                    SetBlock(aboveGround, VoxelBlockType.Wood, false);
                    SetBlock(new Vector3Int(x, surfaceY + 2, z), VoxelBlockType.Leaves, false);
                    if (!blocks.ContainsKey(new Vector3Int(x + 1, surfaceY + 2, z)) && random.NextDouble() > 0.45)
                    {
                        SetBlock(new Vector3Int(x + 1, surfaceY + 2, z), VoxelBlockType.Leaves, false);
                    }

                    if (!blocks.ContainsKey(new Vector3Int(x - 1, surfaceY + 2, z)) && random.NextDouble() > 0.45)
                    {
                        SetBlock(new Vector3Int(x - 1, surfaceY + 2, z), VoxelBlockType.Leaves, false);
                    }

                    placed += 3;
                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss) && nearWater && localRelief <= 2 && random.NextDouble() > 0.68)
                {
                    SetBlock(aboveGround, VoxelBlockType.Wood, false);
                    if (!blocks.ContainsKey(new Vector3Int(x, surfaceY + 2, z)))
                    {
                        SetBlock(new Vector3Int(x, surfaceY + 2, z), random.NextDouble() > 0.52 ? VoxelBlockType.Leaves : VoxelBlockType.Bloom, false);
                    }

                    if (random.NextDouble() > 0.58 && !blocks.ContainsKey(new Vector3Int(x + 1, surfaceY + 2, z)))
                    {
                        SetBlock(new Vector3Int(x + 1, surfaceY + 2, z), VoxelBlockType.Leaves, false);
                    }

                    placed += 2;
                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss) && nearPath && localRelief <= 1 && random.NextDouble() > 0.7)
                {
                    SetBlock(groundPosition, groundBlock.Type == VoxelBlockType.Grass ? VoxelBlockType.Moss : VoxelBlockType.Grass, true);
                    if (random.NextDouble() > 0.52)
                    {
                        SetBlock(aboveGround, VoxelBlockType.Basalt, false);
                        placed++;
                    }

                    if (random.NextDouble() > 0.66 && !blocks.ContainsKey(new Vector3Int(x, surfaceY + 2, z)))
                    {
                        SetBlock(new Vector3Int(x, surfaceY + 2, z), VoxelBlockType.Bloom, false);
                        placed++;
                    }

                    placed++;
                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss) && localRelief <= 1 && !nearPath && random.NextDouble() > 0.76)
                {
                    SetBlock(groundPosition, random.NextDouble() > 0.5 ? VoxelBlockType.Moss : VoxelBlockType.Grass, true);
                    if (random.NextDouble() > 0.62)
                    {
                        Vector2Int accentColumn = column + new Vector2Int(random.Next(-1, 2), random.Next(-1, 2));
                        if (surfaceHeights.TryGetValue(accentColumn, out int accentY) && !IsColumnInPlayerQuietZone(accentColumn))
                        {
                            SetBlock(new Vector3Int(accentColumn.x, accentY, accentColumn.y), VoxelBlockType.Moss, true);
                        }
                    }

                    placed++;
                    continue;
                }

                if (localRelief >= 3 && (groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss || groundBlock.Type == VoxelBlockType.Stone) && random.NextDouble() > 0.64)
                {
                    VoxelBlockType slopeType = groundBlock.Type == VoxelBlockType.Stone ? VoxelBlockType.Basalt : VoxelBlockType.Stone;
                    SetBlock(groundPosition, slopeType, true);
                    SetBlock(aboveGround, slopeType, false);
                    if (nearWater && !blocks.ContainsKey(new Vector3Int(x, surfaceY + 2, z)) && random.NextDouble() > 0.55)
                    {
                        SetBlock(new Vector3Int(x, surfaceY + 2, z), VoxelBlockType.Moss, false);
                        placed++;
                    }

                    placed += 2;
                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Grass || groundBlock.Type == VoxelBlockType.Moss) && (nearWater || nearPath) && random.NextDouble() > 0.52)
                {
                    SetBlock(aboveGround, VoxelBlockType.Bloom, false);
                    placed++;
                    continue;
                }

                if ((groundBlock.Type == VoxelBlockType.Stone || groundBlock.Type == VoxelBlockType.Basalt || groundBlock.Type == VoxelBlockType.Sand) && random.NextDouble() > 0.72)
                {
                    VoxelBlockType rockDetail = groundBlock.Type == VoxelBlockType.Sand ? VoxelBlockType.Moss : VoxelBlockType.Basalt;
                    SetBlock(aboveGround, rockDetail, false);
                    placed++;

                    if (nearWater && !blocks.ContainsKey(new Vector3Int(x, surfaceY + 2, z)) && random.NextDouble() > 0.6)
                    {
                        SetBlock(new Vector3Int(x, surfaceY + 2, z), VoxelBlockType.Bloom, false);
                        placed++;
                    }
                }
            }
        }

        if (placed > 0 && (BlockSize <= 0.33f || evolutionStage >= 9))
        {
            SoftenSurfaceContoursAround(center, radius + 1);
        }

        return placed;
    }

    private void SoftenSurfaceContoursAround(Vector2Int center, int radius)
    {
        List<Vector3Int> adjustments = new();
        int maxAdjustments = Mathf.Clamp(radius * 10, 24, 72);

        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int currentHeight) ||
                    currentHeight <= WaterLevel ||
                    IsColumnInPlayerQuietZone(column) ||
                    IsColumnInTraversalReserve(column, 1f))
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                if (distance > radius + 0.4f)
                {
                    continue;
                }

                int neighborCount = 0;
                int neighborTotal = 0;
                int maxDelta = 0;
                for (int i = 0; i < CardinalOffsets.Length; i++)
                {
                    Vector2Int neighbor = column + CardinalOffsets[i];
                    if (!surfaceHeights.TryGetValue(neighbor, out int neighborHeight))
                    {
                        continue;
                    }

                    neighborCount++;
                    neighborTotal += neighborHeight;
                    maxDelta = Mathf.Max(maxDelta, Mathf.Abs(currentHeight - neighborHeight));
                }

                if (neighborCount < 3 || maxDelta < 2)
                {
                    continue;
                }

                int averageHeight = Mathf.RoundToInt((float)neighborTotal / neighborCount);
                int targetHeight = currentHeight;
                if (currentHeight > averageHeight + 1)
                {
                    targetHeight = currentHeight - 1;
                }
                else if (currentHeight + 1 < averageHeight && distance > radius * 0.38f)
                {
                    targetHeight = currentHeight + 1;
                }

                targetHeight = Mathf.Clamp(targetHeight, WaterLevel + 1, MaxBuildHeight - 4);
                if (targetHeight == currentHeight)
                {
                    continue;
                }

                adjustments.Add(new Vector3Int(column.x, targetHeight, column.y));
                if (adjustments.Count >= maxAdjustments)
                {
                    break;
                }
            }

            if (adjustments.Count >= maxAdjustments)
            {
                break;
            }
        }

        if (adjustments.Count == 0)
        {
            return;
        }

        for (int i = 0; i < adjustments.Count; i++)
        {
            Vector3Int adjustment = adjustments[i];
            AdjustSurfaceColumnHeight(new Vector2Int(adjustment.x, adjustment.z), adjustment.y);
        }

        RecalculateSurfaceHeightsInArea(center, radius + 1);
    }

    private void AdjustSurfaceColumnHeight(Vector2Int column, int targetHeight)
    {
        if (!surfaceHeights.TryGetValue(column, out int currentHeight) || currentHeight == targetHeight)
        {
            return;
        }

        targetHeight = Mathf.Clamp(targetHeight, WaterLevel + 1, MaxBuildHeight - 4);
        if (targetHeight > currentHeight)
        {
            for (int y = currentHeight + 1; y <= targetHeight; y++)
            {
                bool isTop = y == targetHeight;
                VoxelBlockType type = isTop ? PickSurfaceType(column, y) : PickSubsurfaceType(y, targetHeight);
                SetBlock(new Vector3Int(column.x, y, column.y), type, isTop && CountsAsSurface(type));
            }
        }
        else
        {
            ClearColumnRange(column, targetHeight + 1, currentHeight);
            VoxelBlockType type = PickSurfaceType(column, targetHeight);
            SetBlock(new Vector3Int(column.x, targetHeight, column.y), type, CountsAsSurface(type));
        }
    }

    private void FlattenTraversalArea(Vector2Int center, int radius)
    {
        if (!surfaceHeights.TryGetValue(center, out int centerHeight))
        {
            return;
        }

        int averageHeight = GetAverageSurfaceHeightInArea(center, radius);
        if (averageHeight <= WaterLevel)
        {
            return;
        }

        int terraceHeight = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(centerHeight, averageHeight, 0.78f)), WaterLevel + 1, MaxBuildHeight - 4);
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int currentHeight))
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                if (distance > radius + 0.35f)
                {
                    continue;
                }

                int targetHeight = distance <= radius * 0.72f
                    ? terraceHeight
                    : Mathf.RoundToInt(Mathf.Lerp(currentHeight, terraceHeight, 1f - Mathf.InverseLerp(radius * 0.72f, radius + 0.35f, distance)));
                targetHeight = Mathf.Clamp(targetHeight, WaterLevel + 1, MaxBuildHeight - 4);

                if (targetHeight > currentHeight)
                {
                    for (int y = currentHeight + 1; y <= targetHeight; y++)
                    {
                        bool isTop = y == targetHeight;
                        VoxelBlockType type = isTop ? PickSurfaceType(column, y) : PickSubsurfaceType(y, targetHeight);
                        SetBlock(new Vector3Int(column.x, y, column.y), type, isTop && CountsAsSurface(type));
                    }
                }
                else if (targetHeight < currentHeight)
                {
                    ClearColumnRange(column, targetHeight + 1, Mathf.Min(MaxBuildHeight, currentHeight + 10));
                    VoxelBlockType type = PickSurfaceType(column, targetHeight);
                    SetBlock(new Vector3Int(column.x, targetHeight, column.y), type, CountsAsSurface(type));
                }
            }
        }
    }

    private void ClearTraversalZoneObstacles(Vector2Int center, int radius)
    {
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int surfaceY))
                {
                    continue;
                }

                if (Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z)) > radius + 0.25f)
                {
                    continue;
                }

                ClearColumnRange(column, surfaceY + 1, Mathf.Min(MaxBuildHeight, surfaceY + 12));
            }
        }
    }

    private int GetLocalHeightRange(Vector2Int center, int radius)
    {
        int minHeight = int.MaxValue;
        int maxHeight = int.MinValue;

        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int surfaceY))
                {
                    continue;
                }

                minHeight = Mathf.Min(minHeight, surfaceY);
                maxHeight = Mathf.Max(maxHeight, surfaceY);
            }
        }

        return minHeight == int.MaxValue ? 0 : maxHeight - minHeight;
    }

    private bool HasAdjacentSurfaceType(Vector2Int center, VoxelBlockType type, int radius)
    {
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out int surfaceY))
                {
                    continue;
                }

                if (blocks.TryGetValue(new Vector3Int(column.x, surfaceY, column.y), out VoxelBlock block) && block.Type == type)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
