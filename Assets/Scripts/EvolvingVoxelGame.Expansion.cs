using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private bool TryExpandWorld(out string message)
    {
        if (currentWorldRadius >= MaxWorldRadius)
        {
            message = "演化：当前地图已经接近这一版的安全扩张上限，系统把更多算力转向内部细化。";
            return false;
        }

        int previousRadius = currentWorldRadius;
        int ringsToAdd = currentWorldRadius < 34 ? 3 : 2;
        if (evolutionStage >= 8 && random.NextDouble() > 0.45)
        {
            ringsToAdd++;
        }

        currentWorldRadius = Mathf.Min(MaxWorldRadius, currentWorldRadius + ringsToAdd);

        bool previousLoadingState = isLoadingOrGenerating;
        try
        {
            isLoadingOrGenerating = true;
            GenerateTerrainBand(previousRadius, currentWorldRadius);
        }
        finally
        {
            isLoadingOrGenerating = previousLoadingState;
        }

        PopulateExpansionBand(previousRadius, currentWorldRadius);
        MarkDirty();

        message = $"演化：地图快速扩张到半径 {currentWorldRadius}，新边缘正在更快地长出道路、岩坡和高细节地标。";
        return true;
    }

    private void PopulateExpansionBand(int innerExclusiveRadius, int outerInclusiveRadius)
    {
        int bandWidth = Mathf.Max(1, outerInclusiveRadius - innerExclusiveRadius);
        float structureBias = Mathf.Max(RuinBias, PreferMonuments ? Monumentality : 0f);
        float densityScale = TraversalFriendlyDensityScale;
        int treeBursts = AllowsDenseForest
            ? Mathf.Clamp(Mathf.RoundToInt((4 + bandWidth * 2) * Mathf.Lerp(0.4f, 1.25f, ForestBias) * Mathf.Lerp(1f, 0.52f, SandBias) * densityScale), 1, 7)
            : 0;
        int meadowBursts = AllowsMeadowGrowth
            ? Mathf.Clamp(Mathf.RoundToInt((2 + bandWidth) * Mathf.Lerp(0.35f, 1.1f, MeadowBias) * Mathf.Lerp(0.76f, 1f, densityScale)), 0, 4)
            : 0;
        int oasisBursts = !AllowsDenseForest && AllowsRareOasis
            ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(0f, 2f, OasisBias)), 0, 2)
            : 0;
        int boulderBursts = Mathf.Clamp(Mathf.RoundToInt((1 + bandWidth) * Mathf.Lerp(0.6f, 1.5f, Mathf.Clamp01(MountainBias * 0.55f + SandBias * 0.2f + CanyonBias * 0.25f)) * 0.82f), 1, IsAridWorld ? 6 : 5);
        int waterfallBursts = AllowsWaterfallFeatures
            ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(0f, Mathf.Max(1, bandWidth), Mathf.Clamp01(WaterfallBias * 0.7f + WaterBias * 0.3f))), 0, 3)
            : 0;
        int structureChance = Mathf.RoundToInt(Mathf.Lerp(18f, 46f, structureBias));
        int obeliskChance = (PreferMonuments || IsEgyptianDesertWorld) ? Mathf.RoundToInt(Mathf.Lerp(16f, 54f, Monumentality)) : 0;
        int roadPasses = Mathf.Clamp(1 + Mathf.RoundToInt(PathBias * 2f + (PreferMonuments ? 0.8f : 0f)), 1, 4);
        int polishPasses = Mathf.Clamp(1 + bandWidth + Mathf.RoundToInt(Monumentality * 2f), 3, 7);

        for (int i = 0; i < treeBursts; i++)
        {
            TryGrowTreeAt(RandomExpansionFertileColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius), evolutionStage >= 4);
        }

        for (int i = 0; i < meadowBursts; i++)
        {
            SpreadMeadow(RandomExpansionFertileColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius), random.Next(2, 5));
        }

        for (int i = 0; i < oasisBursts; i++)
        {
            Vector2Int oasisCenter = RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 4, 3, true, RemoteEvolutionMinRadius);
            if (TryCreateWaterGardenAt(oasisCenter, false, false))
            {
                TryGrowTreeAt(oasisCenter, false);
            }
        }

        for (int i = 0; i < boulderBursts; i++)
        {
            TryCreateBoulderFieldAt(RandomExpansionSurfaceColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius), evolutionStage >= 6);
        }

        for (int i = 0; i < waterfallBursts; i++)
        {
            TryCreateWaterfallAt(RandomExpansionSurfaceColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius), evolutionStage >= 8);
        }

        if (random.Next(100) < structureChance)
        {
            TryCreateLivingBuildingAt(RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 3, 2, true, RemoteEvolutionMinRadius), 1, false);
        }

        if (random.Next(100) < structureChance - 10)
        {
            TryCreateStatueAt(RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 3, 2, true, RemoteEvolutionMinRadius), evolutionStage >= 10 ? 2 : 1, false);
        }

        if (evolutionStage >= 5 && random.Next(100) < structureChance - 6)
        {
            TryCreateTerracedSanctuaryAt(RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 4, 3, true, RemoteEvolutionMinRadius), evolutionStage >= 11, false);
        }

        if (obeliskChance > 0 && random.Next(100) < obeliskChance)
        {
            TryCreateObelisk(out _);
        }

        for (int i = 0; i < roadPasses; i++)
        {
            CreateExpansionRoads(innerExclusiveRadius, outerInclusiveRadius);
        }

        for (int i = 0; i < polishPasses; i++)
        {
            PolishExpansionBand(innerExclusiveRadius, outerInclusiveRadius);
        }

        PopulateExpansionSemanticDetails(innerExclusiveRadius, outerInclusiveRadius);
    }

    private bool TryCreateBoulderField(out string message)
    {
        bool mature = evolutionStage >= 6;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            if (TryCreateBoulderFieldAt(RandomSurfaceColumn(true, RemoteEvolutionMinRadius), mature))
            {
                message = mature
                    ? "演化：一片更自然的岩坡和碎石簇把场景拉近到了现实地貌。"
                    : "演化：地表长出了一组更接近真实山地的岩石簇。";
                return true;
            }
        }

        message = "演化：岩石模块正在寻找更稳定的坡面与高差。";
        return false;
    }

    private bool TryCreateBoulderFieldAt(Vector2Int center, bool mature)
    {
        if (!surfaceHeights.TryGetValue(center, out int baseY) || baseY <= WaterLevel || IsColumnInTraversalReserve(center, 6f) || IsFeatureTooCloseToBuilding(center, 8f) || IsColumnInPlayerQuietZone(center, 5f))
        {
            return false;
        }

        int boulderCount = mature ? random.Next(4, 7) : random.Next(3, 5);
        int placed = 0;

        for (int i = 0; i < boulderCount; i++)
        {
            Vector2Int offset = new Vector2Int(random.Next(-4, 5), random.Next(-4, 5));
            Vector2Int column = center + offset;
            if (!surfaceHeights.TryGetValue(column, out int surfaceY) || surfaceY <= WaterLevel)
            {
                continue;
            }

            VoxelBlockType rock = random.NextDouble() > 0.45 ? VoxelBlockType.Basalt : VoxelBlockType.Stone;
            int footprint = BuildRoundedBoulderAt(column, surfaceY, mature, rock);
            if (footprint <= 0)
            {
                continue;
            }

            placed += footprint;
        }

        if (placed == 0)
        {
            return false;
        }

        RecalculateSurfaceHeightsInArea(center, 7);
        RegisterFeatureCreation("boulder", mature ? 1 : 0, center, 5);
        return true;
    }

    private int BuildRoundedBoulderAt(Vector2Int column, int surfaceY, bool mature, VoxelBlockType rock)
    {
        float baseRadiusX = mature ? random.Next(2, 5) : random.Next(2, 4);
        float baseRadiusZ = mature ? random.Next(2, 5) : random.Next(2, 4);
        float baseHeight = mature ? random.Next(3, 6) : random.Next(2, 4);
        int lobeCount = mature ? random.Next(2, 4) : random.Next(1, 3);
        int sampleRadiusX = Mathf.CeilToInt(baseRadiusX + 2f);
        int sampleRadiusZ = Mathf.CeilToInt(baseRadiusZ + 2f);
        int sampleHeight = Mathf.CeilToInt(baseHeight + 2f);
        HashSet<Vector3Int> filled = new();

        for (int lobe = 0; lobe < lobeCount; lobe++)
        {
            float centerOffsetX = Mathf.Lerp(-0.85f, 0.85f, (float)random.NextDouble());
            float centerOffsetZ = Mathf.Lerp(-0.85f, 0.85f, (float)random.NextDouble());
            float centerOffsetY = Mathf.Lerp(-0.1f, 0.42f, (float)random.NextDouble());
            float radiusX = baseRadiusX * Mathf.Lerp(0.72f, 1.1f, (float)random.NextDouble());
            float radiusZ = baseRadiusZ * Mathf.Lerp(0.72f, 1.1f, (float)random.NextDouble());
            float radiusY = baseHeight * Mathf.Lerp(0.68f, 1.04f, (float)random.NextDouble());

            for (int dx = -sampleRadiusX; dx <= sampleRadiusX; dx++)
            {
                for (int dz = -sampleRadiusZ; dz <= sampleRadiusZ; dz++)
                {
                    for (int dy = -1; dy <= sampleHeight; dy++)
                    {
                        float nx = (dx - centerOffsetX) / (radiusX + 0.45f);
                        float ny = (dy - centerOffsetY) / (radiusY + 0.4f);
                        float nz = (dz - centerOffsetZ) / (radiusZ + 0.45f);
                        float shape = nx * nx + ny * ny + nz * nz;
                        float edgeNoise = Mathf.PerlinNoise(
                            (column.x + dx + noiseOffsetX * 0.31f) * 0.19f,
                            (column.y + dz - noiseOffsetZ * 0.31f) * 0.19f);
                        float threshold = dy <= 0
                            ? 1.16f
                            : Mathf.Lerp(1.01f, 1.12f, edgeNoise);
                        if (shape > threshold)
                        {
                            continue;
                        }

                        filled.Add(new Vector3Int(column.x + dx, surfaceY + dy, column.y + dz));
                    }
                }
            }
        }

        if (filled.Count == 0)
        {
            return 0;
        }

        foreach (Vector3Int position in filled)
        {
            SetBlock(position, rock, false);
        }

        int fringeRadius = Mathf.CeilToInt(Mathf.Max(baseRadiusX, baseRadiusZ)) + 2;
        ScatterBoulderShoulder(column, fringeRadius);
        return filled.Count;
    }

    private void ScatterBoulderShoulder(Vector2Int center, int radius)
    {
        for (int dx = -radius; dx <= radius; dx++)
        {
            for (int dz = -radius; dz <= radius; dz++)
            {
                if (Mathf.Abs(dx) + Mathf.Abs(dz) > radius + 1)
                {
                    continue;
                }

                Vector2Int fringe = new Vector2Int(center.x + dx, center.y + dz);
                if (!surfaceHeights.TryGetValue(fringe, out int fringeY))
                {
                    continue;
                }

                Vector3Int mossPosition = new Vector3Int(fringe.x, fringeY, fringe.y);
                if (IsAridWorld)
                {
                    if (random.NextDouble() > 0.8)
                    {
                        SetBlock(mossPosition, random.NextDouble() > 0.52 ? VoxelBlockType.Stone : VoxelBlockType.Sand, true);
                    }

                    if (random.NextDouble() > 0.91)
                    {
                        SetBlock(new Vector3Int(fringe.x, fringeY + 1, fringe.y), VoxelBlockType.Basalt, false);
                    }

                    continue;
                }

                if (random.NextDouble() > 0.66)
                {
                    SetBlock(mossPosition, VoxelBlockType.Moss, true);
                }

                if (random.NextDouble() > 0.84)
                {
                    SetBlock(new Vector3Int(fringe.x, fringeY + 1, fringe.y), VoxelBlockType.Stone, false);
                }

                if (random.NextDouble() > 0.88)
                {
                    SetBlock(new Vector3Int(fringe.x, fringeY + 2, fringe.y), VoxelBlockType.Bloom, false);
                }
            }
        }
    }
}
