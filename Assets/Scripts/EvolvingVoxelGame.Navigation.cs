using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    public void ResetPlayerToSafeGround()
    {
        if (playerRoot == null)
        {
            return;
        }

        if (IsBackroomsWorld)
        {
            PositionPlayerAtBackroomsSpawn();
            SetStatus("已复位到当前房间的安全位置。", 4f);
            return;
        }

        Vector2Int safeColumn = FindNearestWalkableColumn(playerRoot.position, 10);
        if (!surfaceHeights.TryGetValue(safeColumn, out int surfaceY))
        {
            safeColumn = FindSpawnColumn();
            surfaceHeights.TryGetValue(safeColumn, out surfaceY);
        }

        Vector3 safePosition = GridToWorldPosition(safeColumn.x, surfaceY + 3.4f, safeColumn.y);
        if (playerController != null)
        {
            playerController.enabled = false;
        }

        playerRoot.position = safePosition;

        if (playerController != null)
        {
            playerController.enabled = true;
        }

        SetStatus("角色已复位到附近安全位置。", 4f);
    }

    private void DrawResetControlButton()
    {
        Rect buttonRect = new Rect(Screen.width - 172f, 16f, 156f, 32f);
        if (GUI.Button(buttonRect, "角色复位 [R]"))
        {
            ResetPlayerToSafeGround();
        }
    }

    private void DrawWorldRebuildButton()
    {
        Rect buttonRect = new Rect(Screen.width - 336f, 16f, 152f, 32f);
        if (GUI.Button(buttonRect, "重建世界 [N]"))
        {
            RebuildWorldFromScratch();
        }
    }

    private Vector2Int FindNearestWalkableColumn(Vector3 worldPosition, int searchRadius)
    {
        Vector2Int origin = new Vector2Int(
            Mathf.RoundToInt(worldPosition.x / BlockSize),
            Mathf.RoundToInt(worldPosition.z / BlockSize));

        Vector2Int best = FindSpawnColumn();
        float bestScore = float.MaxValue;

        for (int radius = 0; radius <= searchRadius; radius++)
        {
            for (int x = origin.x - radius; x <= origin.x + radius; x++)
            {
                for (int z = origin.y - radius; z <= origin.y + radius; z++)
                {
                    Vector2Int column = new Vector2Int(x, z);
                    if (!IsWalkableColumn(column))
                    {
                        continue;
                    }

                    float score = Vector2.Distance(new Vector2(origin.x, origin.y), new Vector2(x, z));
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = column;
                    }
                }
            }

            if (bestScore < float.MaxValue)
            {
                return best;
            }
        }

        return best;
    }

    private bool IsWalkableColumn(Vector2Int column)
    {
        if (!surfaceHeights.TryGetValue(column, out int surfaceY))
        {
            return false;
        }

        Vector3Int groundPosition = new Vector3Int(column.x, surfaceY, column.y);
        if (!blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock))
        {
            return false;
        }

        if (groundBlock.Type == VoxelBlockType.Water)
        {
            return false;
        }

        for (int headroom = 1; headroom <= 3; headroom++)
        {
            Vector3Int above = new Vector3Int(column.x, surfaceY + headroom, column.y);
            if (blocks.TryGetValue(above, out VoxelBlock obstacle) && obstacle.IsSolid)
            {
                return false;
            }
        }

        return true;
    }

    private void CreateInitialRoadNetwork()
    {
        Vector2Int hub = FindSpawnColumn();
        int scenicLinks = Mathf.Clamp(
            2 + Mathf.RoundToInt(PathBias * 4f + SettlementDensity * 3f + VehicleDensity * 2f),
            2,
            IsUrbanWorld ? 10 : 7);

        for (int i = 0; i < buildings.Count; i++)
        {
            TryCreateRoadBetween(hub, buildings[i].Center, false);
        }

        for (int i = 0; i < scenicLinks; i++)
        {
            TryCreateRoadBetween(hub, RandomFlatColumn(), false);
        }

        if (SupportsRoadVehicles)
        {
            int civicLinks = Mathf.Clamp(1 + Mathf.RoundToInt(SettlementDensity * 3f + VehicleDensity * 3f), 1, 4);
            for (int i = 0; i < civicLinks; i++)
            {
                TryCreateRoadBetween(RandomFlatColumn(), RandomFlatColumn(), false);
            }
        }
    }

    private void CreateExpansionRoads(int innerExclusiveRadius, int outerInclusiveRadius)
    {
        int startInner = Mathf.Max(4, innerExclusiveRadius - 6);
        int startOuter = Mathf.Max(startInner + 2, outerInclusiveRadius - 3);
        Vector2Int hub = RandomExpansionFlatColumn(startInner, startOuter, 3, 4, true, RemoteEvolutionMinRadius);
        int roadLinks = Mathf.Clamp(
            2 + Mathf.RoundToInt(PathBias * 3f + SettlementDensity * 2f + VehicleDensity * 2f),
            2,
            IsUrbanWorld ? 8 : 6);

        for (int i = 0; i < roadLinks; i++)
        {
            Vector2Int target = RandomExpansionFlatColumn(
                Mathf.Max(innerExclusiveRadius + 1, outerInclusiveRadius - 5),
                outerInclusiveRadius,
                3,
                4,
                true,
                RemoteEvolutionMinRadius);
            TryCreateRoadBetween(hub, target, true);
            hub = target;
        }

        if (SupportsRoadVehicles)
        {
            int civicLinks = Mathf.Clamp(Mathf.RoundToInt(SettlementDensity * 2f + VehicleDensity * 2f), 1, 3);
            for (int i = 0; i < civicLinks; i++)
            {
                Vector2Int start = RandomExpansionFlatColumn(startInner, startOuter, 3, 4, true, RemoteEvolutionMinRadius);
                Vector2Int target = RandomExpansionFlatColumn(
                    Mathf.Max(innerExclusiveRadius + 1, outerInclusiveRadius - 4),
                    outerInclusiveRadius,
                    3,
                    4,
                    true,
                    RemoteEvolutionMinRadius);
                TryCreateRoadBetween(start, target, true);
            }
        }
    }

    private bool TryCreateRoad(out string message)
    {
        bool preferRemote = currentWorldRadius > WorldRadius + 2;
        Vector2Int start = preferRemote
            ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 14), Mathf.Max(8, currentWorldRadius - 5), 3, 4, true, RemoteEvolutionMinRadius)
            : RandomFlatColumn(true, RemoteEvolutionMinRadius, 2, 3);
        Vector2Int target = currentWorldRadius > WorldRadius + 2
            ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 8), currentWorldRadius, 3, 4, true, RemoteEvolutionMinRadius)
            : RandomFlatColumn(true, RemoteEvolutionMinRadius, 2, 3);

        if (buildings.Count > 0 && random.NextDouble() > 0.45)
        {
            for (int attempt = 0; attempt < buildings.Count; attempt++)
            {
                Vector2Int candidate = buildings[random.Next(buildings.Count)].Center;
                if (!IsColumnInPlayerQuietZone(candidate, 3f))
                {
                    start = candidate;
                    break;
                }
            }
        }

        if (IsColumnInPlayerQuietZone(start, 2f) || IsColumnInPlayerQuietZone(target, 2f))
        {
            message = "演化：道路系统把新的施工重心继续压到了更远的边缘。";
            return false;
        }

        if (TryCreateRoadBetween(start, target, true))
        {
            message = "演化：一条更平缓、便于行走的道路把重要区域连接了起来。";
            return true;
        }

        message = "演化：道路系统正在寻找下一条更顺畅的通路。";
        return false;
    }

    private bool TryCreateRoadBetween(Vector2Int start, Vector2Int end, bool decorateEdges)
    {
        if (!surfaceHeights.TryGetValue(start, out int startY) || !surfaceHeights.TryGetValue(end, out int endY))
        {
            return false;
        }

        if ((IsColumnInPlayerQuietZone(start, 2f) || IsColumnInPlayerQuietZone(end, 2f)) && hasLoadedWorld)
        {
            return false;
        }

        Vector2Int current = start;
        int roadY = startY;
        int steps = 0;
        int placed = 0;
        int roadHalfWidth = PathBias > 0.74f ? 2 : 1;
        int maxSteps = Mathf.Max(Mathf.Abs(end.x - start.x), Mathf.Abs(end.y - start.y)) * 4 + 24;

        while (steps < maxSteps)
        {
            if (surfaceHeights.TryGetValue(current, out int terrainY))
            {
                if (terrainY > roadY + 1)
                {
                    roadY++;
                }
                else if (terrainY < roadY - 1)
                {
                    roadY--;
                }
                else
                {
                    roadY = terrainY;
                }

                StampRoadAt(current, roadY, roadHalfWidth, decorateEdges && steps % 9 == 0);
                placed++;
            }

            if (current == end)
            {
                break;
            }

            Vector2Int delta = end - current;
            if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y) && delta.x != 0)
            {
                current.x += delta.x > 0 ? 1 : -1;
            }
            else if (delta.y != 0)
            {
                current.y += delta.y > 0 ? 1 : -1;
            }

            steps++;
        }

        return placed > 6;
    }

    private void StampRoadAt(Vector2Int center, int targetY, int halfWidth, bool decorateEdges)
    {
        int shoulderRadius = halfWidth + 2;

        for (int dx = -halfWidth; dx <= halfWidth; dx++)
        {
            for (int dz = -halfWidth; dz <= halfWidth; dz++)
            {
                Vector2Int column = new Vector2Int(center.x + dx, center.y + dz);
                if (!IsColumnInsideWorld(column) || !surfaceHeights.TryGetValue(column, out int terrainY))
                {
                    continue;
                }

                int roadY = Mathf.Clamp(targetY, 1, MaxBuildHeight - 4);

                if (terrainY < roadY)
                {
                    for (int fill = terrainY + 1; fill < roadY; fill++)
                    {
                        SetBlock(new Vector3Int(column.x, fill, column.y), VoxelBlockType.Dirt, false);
                    }
                }

                ClearRoadHeadroom(column, roadY + 1, Mathf.Max(roadY + 4, terrainY + 2));
                SetBlock(new Vector3Int(column.x, roadY, column.y), VoxelBlockType.Path, true);

                if (decorateEdges && Mathf.Abs(dx) + Mathf.Abs(dz) == halfWidth && random.NextDouble() > 0.58)
                {
                    VoxelBlockType edgeDetail = IsAridWorld
                        ? (random.NextDouble() > 0.52 ? VoxelBlockType.Stone : VoxelBlockType.Brick)
                        : VoxelBlockType.Bloom;
                    SetBlock(new Vector3Int(column.x, roadY + 1, column.y), edgeDetail, false);
                }
            }
        }

        for (int dx = -shoulderRadius; dx <= shoulderRadius; dx++)
        {
            for (int dz = -shoulderRadius; dz <= shoulderRadius; dz++)
            {
                int edgeDistance = Mathf.Abs(dx) + Mathf.Abs(dz);
                if (edgeDistance <= halfWidth || edgeDistance > shoulderRadius + 1)
                {
                    continue;
                }

                Vector2Int column = new Vector2Int(center.x + dx, center.y + dz);
                if (!IsColumnInsideWorld(column) || !surfaceHeights.TryGetValue(column, out int terrainY) || IsColumnInPlayerQuietZone(column))
                {
                    continue;
                }

                int shoulderY = Mathf.Clamp(targetY + (edgeDistance <= halfWidth + 1 ? 0 : 1), 1, MaxBuildHeight - 4);
                if (terrainY < shoulderY)
                {
                    for (int fill = terrainY + 1; fill <= shoulderY; fill++)
                    {
                        bool isTop = fill == shoulderY;
                        VoxelBlockType type = isTop
                            ? (edgeDistance <= halfWidth + 1 ? VoxelBlockType.Path : PickSurfaceType(column, fill))
                            : PickSubsurfaceType(fill, shoulderY);
                        SetBlock(new Vector3Int(column.x, fill, column.y), type, isTop && CountsAsSurface(type));
                    }
                }
                else
                {
                    ClearRoadHeadroom(column, shoulderY + 1, Mathf.Max(shoulderY + 3, terrainY + 1));
                    VoxelBlockType shoulderSurface = edgeDistance <= halfWidth + 1
                        ? VoxelBlockType.Path
                        : (IsAridWorld ? PickSurfaceType(column, shoulderY) : (random.NextDouble() > 0.48 ? VoxelBlockType.Moss : PickSurfaceType(column, shoulderY)));
                    SetBlock(new Vector3Int(column.x, shoulderY, column.y), shoulderSurface, true);
                }
            }
        }
    }

    private void ClearRoadHeadroom(Vector2Int column, int startY, int endY)
    {
        for (int y = startY; y <= endY; y++)
        {
            Vector3Int position = new Vector3Int(column.x, y, column.y);
            if (!blocks.TryGetValue(position, out VoxelBlock block))
            {
                continue;
            }

            if (ShouldPreserveRoadObstacle(block.Type))
            {
                continue;
            }

            ClearBlockSilently(position);
        }
    }

    private static bool ShouldPreserveRoadObstacle(VoxelBlockType type)
    {
        return type == VoxelBlockType.Brick ||
               type == VoxelBlockType.Slate ||
               type == VoxelBlockType.Marble ||
               type == VoxelBlockType.Basalt ||
               type == VoxelBlockType.Crystal ||
               type == VoxelBlockType.Glowstone;
    }
}
