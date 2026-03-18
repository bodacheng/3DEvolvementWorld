using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private static string BuildFeatureVariantKey(string family, int variant)
    {
        return $"{family}:{variant}";
    }

    private int GetFeatureVariantUsage(string family, int variant)
    {
        return featureNoveltyCounts.TryGetValue(BuildFeatureVariantKey(family, variant), out int count) ? count : 0;
    }

    private int GetFeatureFamilyUsage(string family)
    {
        int total = 0;
        string prefix = $"{family}:";
        foreach (var entry in featureNoveltyCounts)
        {
            if (entry.Key.StartsWith(prefix))
            {
                total += entry.Value;
            }
        }

        return total;
    }

    private bool WasFeatureFamilyRecent(string family, int recentWindow = 4)
    {
        string prefix = $"{family}:";
        int start = Mathf.Max(0, recentFeatureKeys.Count - recentWindow);
        for (int i = recentFeatureKeys.Count - 1; i >= start; i--)
        {
            if (!string.IsNullOrWhiteSpace(recentFeatureKeys[i]) && recentFeatureKeys[i].StartsWith(prefix))
            {
                return true;
            }
        }

        return false;
    }

    private bool WasFeatureVariantRecent(string family, int variant, int recentWindow = 6)
    {
        string key = BuildFeatureVariantKey(family, variant);
        int start = Mathf.Max(0, recentFeatureKeys.Count - recentWindow);
        for (int i = recentFeatureKeys.Count - 1; i >= start; i--)
        {
            if (recentFeatureKeys[i] == key)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsFeatureTooCloseToFamily(Vector2Int center, string family, float minDistance)
    {
        for (int i = 0; i < featureAnchors.Count; i++)
        {
            FeatureAnchor anchor = featureAnchors[i];
            if (anchor == null || anchor.Key != family)
            {
                continue;
            }

            float distance = Vector2.Distance(
                new Vector2(center.x, center.y),
                new Vector2(anchor.Center.x, anchor.Center.y));
            float paddedDistance = minDistance + (anchor.Radius + 1) * 0.3f;
            if (distance < paddedDistance)
            {
                return true;
            }
        }

        return false;
    }

    private int SelectNovelFeatureVariant(string family, int variantCount, int biasSeed = 0)
    {
        int preferredStart = Mathf.Abs(worldSeed ^ featureMutationIndex * 7919 ^ biasSeed) % Mathf.Max(1, variantCount);
        int bestVariant = 0;
        float bestScore = float.MaxValue;

        for (int offset = 0; offset < variantCount; offset++)
        {
            int variant = (preferredStart + offset) % variantCount;
            float score = GetFeatureVariantUsage(family, variant) * 3.4f;
            if (WasFeatureVariantRecent(family, variant))
            {
                score += 6f;
            }

            score += offset * 0.08f;
            if (score < bestScore || (Mathf.Abs(score - bestScore) < 0.01f && random.NextDouble() > 0.5))
            {
                bestScore = score;
                bestVariant = variant;
            }
        }

        featureMutationIndex++;
        return bestVariant;
    }

    private float GetFeatureNoveltyWeight(string family, int variantCount)
    {
        int usage = GetFeatureFamilyUsage(family);
        float weight = 1.35f / (1f + usage * 0.55f);
        if (WasFeatureFamilyRecent(family))
        {
            weight *= 0.42f;
        }

        int unseenVariants = 0;
        for (int variant = 0; variant < variantCount; variant++)
        {
            if (GetFeatureVariantUsage(family, variant) == 0)
            {
                unseenVariants++;
            }
        }

        weight += unseenVariants * 0.22f;
        return weight;
    }

    private void RegisterFeatureCreation(string family, int variant, Vector2Int center, int radius)
    {
        string key = BuildFeatureVariantKey(family, variant);
        featureNoveltyCounts[key] = GetFeatureVariantUsage(family, variant) + 1;
        recentFeatureKeys.Add(key);
        while (recentFeatureKeys.Count > MaxRecentFeatureKeys)
        {
            recentFeatureKeys.RemoveAt(0);
        }

        featureAnchors.Add(new FeatureAnchor
        {
            Key = family,
            Center = center,
            Radius = Mathf.Max(1, radius),
            Variant = variant
        });
        while (featureAnchors.Count > MaxFeatureAnchors)
        {
            featureAnchors.RemoveAt(0);
        }
    }

    private bool TryApplyNoveltyDrivenEvolution(out string message)
    {
        message = "演化：新颖性引擎正在筛选下一批更少重复的新事物。";
        if (sessionState != WorldSessionState.InWorld || random.NextDouble() > 0.36)
        {
            return false;
        }

        if (ShouldThrottleSceneryGrowth(0.92f))
        {
            message = "演化：新颖性引擎先暂停继续铺新地标，把空间留给通行和已有结构细化。";
            return false;
        }

        float ringWeight = GetFeatureNoveltyWeight("stone-ring", 3) * (0.35f + RuinBias * 0.75f + MountainBias * 0.28f);
        float gardenWeight = GetFeatureNoveltyWeight("water-garden", 3) * (0.3f + WaterBias * 0.52f + MeadowBias * 0.42f + PathBias * 0.25f);
        float buildingWeight = GetFeatureNoveltyWeight("building", 4) * (0.28f + RuinBias * 0.74f);
        float statueWeight = GetFeatureNoveltyWeight("statue", 3) * (0.22f + RuinBias * 0.55f + MountainBias * 0.22f);
        float sanctuaryWeight = GetFeatureNoveltyWeight("sanctuary", 3) * (0.2f + RuinBias * 0.6f + WaterBias * 0.18f);
        float waterfallWeight = GetFeatureNoveltyWeight("waterfall", 3) * (0.18f + WaterBias * 0.65f + WaterfallBias * 0.62f);
        float crystalWeight = GetFeatureNoveltyWeight("crystal", 3) * (0.16f + MountainBias * 0.58f);
        float total = ringWeight + gardenWeight + buildingWeight + statueWeight + sanctuaryWeight + waterfallWeight + crystalWeight;
        if (total <= 0.001f)
        {
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= ringWeight) <= 0f)
        {
            return TryCreateStoneRing(out message);
        }

        if ((roll -= gardenWeight) <= 0f)
        {
            return TryCreateWaterGarden(out message);
        }

        if ((roll -= buildingWeight) <= 0f)
        {
            return TryCreateLivingBuilding(out message);
        }

        if ((roll -= statueWeight) <= 0f)
        {
            return TryCreateStatue(out message);
        }

        if ((roll -= sanctuaryWeight) <= 0f)
        {
            return TryCreateTerracedSanctuary(out message);
        }

        if ((roll -= waterfallWeight) <= 0f)
        {
            return TryCreateWaterfall(out message);
        }

        return TryBuildCrystalSpire(out message);
    }

    private bool TryCreateStoneRing(out string message)
    {
        bool ornate = evolutionStage >= 8;
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = RandomFlatColumn(true, RemoteEvolutionMinRadius, 4, 3);
            if (TryCreateStoneRingAt(center, ornate, true))
            {
                message = ornate
                    ? "演化：远处地表长出了一圈更复杂的石环与祭坛，场景开始出现新的遗迹语言。"
                    : "演化：一座新的石环地标被写进了世界。";
                return true;
            }
        }

        message = "演化：石环模块正在寻找下一片稳固而平缓的空地。";
        return false;
    }

    private bool TryCreateStoneRingAt(Vector2Int center, bool ornate, bool spawnWisps)
    {
        if (!IsColumnInsideWorld(center) ||
            !IsFlatArea(center, 4, 3) ||
            IsColumnInTraversalReserve(center, 6f) ||
            IsColumnInPlayerQuietZone(center, 6f) ||
            IsFeatureTooCloseToFamily(center, "stone-ring", 15f) ||
            IsFeatureTooCloseToBuilding(center, 11f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 4);
        if (baseY <= WaterLevel + 1)
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("stone-ring", 3, center.x * 31 + center.y * 17);
        int ringRadius = variant == 1 ? 4 : 5;
        VoxelBlockType outer = ornate ? VoxelBlockType.Marble : VoxelBlockType.Slate;
        VoxelBlockType accent = variant == 2 ? VoxelBlockType.Crystal : (ornate ? VoxelBlockType.Basalt : VoxelBlockType.Brick);
        VoxelBlockType centerFill = IsAridWorld
            ? (variant == 1 && AllowsRareOasis ? VoxelBlockType.Water : (variant == 2 ? VoxelBlockType.Path : VoxelBlockType.Sand))
            : (variant == 1 ? VoxelBlockType.Water : VoxelBlockType.Moss);

        for (int x = center.x - ringRadius; x <= center.x + ringRadius; x++)
        {
            for (int z = center.y - ringRadius; z <= center.y + ringRadius; z++)
            {
                float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                if (distance > ringRadius + 0.35f)
                {
                    continue;
                }

                if (distance >= ringRadius - 0.65f)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), outer, false);
                    if (distance <= ringRadius - 0.15f && (Mathf.Abs(x - center.x) + Mathf.Abs(z - center.y)) % 2 == 0)
                    {
                        SetBlock(new Vector3Int(x, baseY + 2, z), accent, false);
                    }
                }
                else if (distance <= ringRadius - 2.25f)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), centerFill, CountsAsSurface(centerFill));
                    if (variant == 2 && Mathf.Abs(x - center.x) == Mathf.Abs(z - center.y) && Mathf.Abs(x - center.x) <= 2)
                    {
                        SetBlock(new Vector3Int(x, baseY + 2, z), VoxelBlockType.Path, false);
                    }
                }
            }
        }

        Vector2Int[] cardinalPillars =
        {
            new Vector2Int(0, -ringRadius),
            new Vector2Int(ringRadius, 0),
            new Vector2Int(0, ringRadius),
            new Vector2Int(-ringRadius, 0)
        };
        int pillarHeight = ornate ? 4 : 3;
        for (int i = 0; i < cardinalPillars.Length; i++)
        {
            Vector2Int offset = cardinalPillars[i];
            for (int y = 2; y <= pillarHeight; y++)
            {
                SetBlock(new Vector3Int(center.x + offset.x, baseY + y, center.y + offset.y), outer, false);
            }

            SetBlock(new Vector3Int(center.x + offset.x, baseY + pillarHeight + 1, center.y + offset.y), accent, false);
        }

        if (variant == 1)
        {
            SetBlock(new Vector3Int(center.x, baseY + 2, center.y), VoxelBlockType.Glowstone, false);
            if (!IsAridWorld || AllowsRareOasis)
            {
                SetBlock(new Vector3Int(center.x, baseY + 1, center.y - 1), VoxelBlockType.Water, false);
                SetBlock(new Vector3Int(center.x, baseY + 1, center.y + 1), VoxelBlockType.Water, false);
            }
        }
        else if (variant == 2)
        {
            for (int y = baseY + 2; y <= baseY + 6; y++)
            {
                SetBlock(new Vector3Int(center.x, y, center.y - ringRadius), accent, false);
                SetBlock(new Vector3Int(center.x, y, center.y + ringRadius), accent, false);
            }
        }
        else
        {
            SetBlock(new Vector3Int(center.x, baseY + 2, center.y), accent, false);
            SetBlock(new Vector3Int(center.x, baseY + 3, center.y), ornate ? VoxelBlockType.Glowstone : VoxelBlockType.Crystal, false);
        }

        RecalculateSurfaceHeightsInArea(center, ringRadius + 1);
        RegisterFeatureCreation("stone-ring", variant, center, ringRadius + 1);

        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + pillarHeight + 2.2f, center.y), ornate ? 4 : 2);
        }

        return true;
    }

    private bool TryCreateObelisk(out string message)
    {
        bool grand = evolutionStage >= 8 || PreferMonuments;
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = RandomFlatColumn(true, RemoteEvolutionMinRadius, 3, 3);
            if (TryCreateObeliskAt(center, grand, true))
            {
                message = grand
                    ? "演化：远处升起了一座更高更完整的方尖碑，世界的文明感被明显拉高了。"
                    : "演化：一座新的方尖碑地标被写进了世界。";
                return true;
            }
        }

        message = "演化：方尖碑模块正在寻找下一片足够稳固的高台。";
        return false;
    }

    private bool TryCreateObeliskAt(Vector2Int center, bool grand, bool spawnWisps)
    {
        if (!IsColumnInsideWorld(center) ||
            !IsFlatArea(center, 3, 2) ||
            IsColumnInTraversalReserve(center, 5f) ||
            IsColumnInPlayerQuietZone(center, 5f) ||
            IsFeatureTooCloseToFamily(center, "obelisk", 15f) ||
            IsFeatureTooCloseToBuilding(center, 10f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 3);
        if (baseY <= WaterLevel + 1)
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("obelisk", 3, center.x * 19 + center.y * 41);
        VoxelBlockType foundation = IsAridWorld ? VoxelBlockType.Sand : VoxelBlockType.Path;
        VoxelBlockType shaft = PreferSandstoneStructures ? VoxelBlockType.Marble : (grand ? VoxelBlockType.Marble : VoxelBlockType.Brick);
        VoxelBlockType trim = PreferSandstoneStructures ? VoxelBlockType.Brick : VoxelBlockType.Basalt;
        VoxelBlockType cap = variant == 1 ? VoxelBlockType.Glowstone : (PreferSandstoneStructures ? VoxelBlockType.Brick : VoxelBlockType.Crystal);
        int plinthRadius = grand ? 2 : 1;
        int shaftRadius = variant == 2 && grand ? 1 : 0;
        int height = grand ? random.Next(10, 14) : random.Next(7, 10);
        int precisionTier = GetGlobalObjectPrecisionTier(grand, true);

        for (int x = center.x - plinthRadius - 1; x <= center.x + plinthRadius + 1; x++)
        {
            for (int z = center.y - plinthRadius - 1; z <= center.y + plinthRadius + 1; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out _))
                {
                    continue;
                }

                int chebyshev = Mathf.Max(Mathf.Abs(x - center.x), Mathf.Abs(z - center.y));
                if (chebyshev <= plinthRadius + 1)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), chebyshev <= plinthRadius ? trim : foundation, true);
                    if (precisionTier >= 2 && chebyshev == plinthRadius + 1 && (Mathf.Abs(x - center.x) == plinthRadius + 1 || Mathf.Abs(z - center.y) == plinthRadius + 1))
                    {
                        SetBlock(new Vector3Int(x, baseY + 2, z), foundation, false);
                    }
                }
            }
        }

        for (int y = 2; y <= height; y++)
        {
            int localRadius = shaftRadius;
            if (precisionTier >= 2 && y >= height - 2)
            {
                localRadius = 0;
            }
            else if (precisionTier >= 3 && shaftRadius > 0 && y >= height - 4)
            {
                localRadius = shaftRadius - 1;
            }

            for (int dx = -localRadius; dx <= localRadius; dx++)
            {
                for (int dz = -localRadius; dz <= localRadius; dz++)
                {
                    SetBlock(new Vector3Int(center.x + dx, baseY + y, center.y + dz), shaft, false);
                }
            }

            if (variant == 1 && y % 3 == 0)
            {
                SetBlock(new Vector3Int(center.x + localRadius + 1, baseY + y, center.y), trim, false);
                SetBlock(new Vector3Int(center.x - localRadius - 1, baseY + y, center.y), trim, false);
            }

            if (precisionTier >= 2 && y > 2 && y < height && y % 2 == 0)
            {
                SetBlock(new Vector3Int(center.x, baseY + y, center.y + localRadius + 1), trim, false);
                SetBlock(new Vector3Int(center.x, baseY + y, center.y - localRadius - 1), trim, false);
            }

            if (precisionTier >= 3 && y == height - 3)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    SetBlock(new Vector3Int(center.x + dx, baseY + y, center.y), trim, false);
                }
            }
        }

        SetBlock(new Vector3Int(center.x, baseY + height + 1, center.y), cap, false);
        if (variant == 2)
        {
            SetBlock(new Vector3Int(center.x, baseY + height, center.y + 1), trim, false);
            SetBlock(new Vector3Int(center.x, baseY + height, center.y - 1), trim, false);
        }

        for (int y = 2; y <= Mathf.Min(4, height - 1); y++)
        {
            SetBlock(new Vector3Int(center.x + plinthRadius + 1, baseY + y, center.y), trim, false);
            SetBlock(new Vector3Int(center.x - plinthRadius - 1, baseY + y, center.y), trim, false);
        }

        RecalculateSurfaceHeightsInArea(center, plinthRadius + 2);
        RegisterFeatureCreation("obelisk", variant, center, plinthRadius + 2);

        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + height + 2.4f, center.y), grand ? 4 : 2);
        }

        return true;
    }

    private bool TryCreateWaterGarden(out string message)
    {
        if (IsAridWorld && !AllowsRareOasis)
        {
            message = "演化：当前世界过于干旱，水庭模块只会在极少数绿洲盆地被唤醒。";
            return false;
        }

        bool ornate = evolutionStage >= 9;
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = RandomFlatColumn(true, RemoteEvolutionMinRadius, 5, 3);
            if (TryCreateWaterGardenAt(center, ornate, true))
            {
                message = ornate
                    ? "演化：新的水庭与步道花圃在远处展开，场景开始长出更复杂的生活性空间。"
                    : "演化：地景中出现了一座带水池与步道的小型水庭。";
                return true;
            }
        }

        message = "演化：水庭模块正在寻找下一片适合展开的平地。";
        return false;
    }

    private bool TryCreateWaterGardenAt(Vector2Int center, bool ornate, bool spawnWisps)
    {
        if (!IsColumnInsideWorld(center) ||
            !IsFlatArea(center, 5, 3) ||
            IsColumnInTraversalReserve(center, 7f) ||
            IsColumnInPlayerQuietZone(center, 6f) ||
            IsFeatureTooCloseToFamily(center, "water-garden", 16f) ||
            IsFeatureTooCloseToBuilding(center, 10f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 5);
        if (baseY <= WaterLevel + 1)
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("water-garden", 3, center.x * 29 + center.y * 11);
        VoxelBlockType edge = ornate ? VoxelBlockType.Marble : VoxelBlockType.Brick;
        VoxelBlockType path = IsAridWorld ? VoxelBlockType.Path : (variant == 1 ? VoxelBlockType.Path : VoxelBlockType.Moss);
        VoxelBlockType accent = variant == 2 ? VoxelBlockType.Basalt : VoxelBlockType.Glowstone;
        int precisionTier = GetGlobalObjectPrecisionTier(ornate);

        for (int x = center.x - 5; x <= center.x + 5; x++)
        {
            for (int z = center.y - 5; z <= center.y + 5; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!surfaceHeights.TryGetValue(column, out _))
                {
                    continue;
                }

                int chebyshev = Mathf.Max(Mathf.Abs(x - center.x), Mathf.Abs(z - center.y));
                if (chebyshev == 5)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), edge, false);
                    continue;
                }

                bool crossWalk = x == center.x || z == center.y;
                bool basin = variant == 0
                    ? (Mathf.Abs(x - center.x) <= 1 && Mathf.Abs(z - center.y) <= 1)
                    : variant == 1
                        ? (Mathf.Abs(x - center.x) <= 1 && Mathf.Abs(z - center.y) <= 3)
                        : (Mathf.Abs(x - center.x) == Mathf.Abs(z - center.y) && Mathf.Abs(x - center.x) <= 2);

                if (basin)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), VoxelBlockType.Water, false);
                    if (random.NextDouble() > 0.68)
                    {
                        SetBlock(new Vector3Int(x, baseY + 2, z), VoxelBlockType.Bloom, false);
                    }
                }
                else if (crossWalk || chebyshev <= 3)
                {
                    SetBlock(new Vector3Int(x, baseY + 1, z), path, true);
                }

                if (chebyshev == 3 && random.NextDouble() > 0.72)
                {
                    SetBlock(new Vector3Int(x, baseY + 2, z), VoxelBlockType.Bloom, false);
                }
            }
        }

        Vector2Int[] cornerBeds =
        {
            new Vector2Int(-3, -3),
            new Vector2Int(-3, 3),
            new Vector2Int(3, -3),
            new Vector2Int(3, 3)
        };
        for (int i = 0; i < cornerBeds.Length; i++)
        {
            Vector2Int bed = center + cornerBeds[i];
            SetBlock(new Vector3Int(bed.x, baseY + 1, bed.y), edge, false);
            SetBlock(new Vector3Int(bed.x, baseY + 2, bed.y), accent, false);
            if (precisionTier >= 2)
            {
                StampRoundedFoliageCluster(bed, baseY + 3, precisionTier >= 3 ? 2 : 1, 1, VoxelBlockType.Leaves, true, VoxelBlockType.Bloom);
            }
            else if (random.NextDouble() > 0.4)
            {
                SetBlock(new Vector3Int(bed.x, baseY + 3, bed.y), VoxelBlockType.Bloom, false);
            }
        }

        if (variant == 2)
        {
            SetBlock(new Vector3Int(center.x, baseY + 2, center.y), accent, false);
            SetBlock(new Vector3Int(center.x, baseY + 3, center.y), VoxelBlockType.Crystal, false);
        }

        RecalculateSurfaceHeightsInArea(center, 6);
        RegisterFeatureCreation("water-garden", variant, center, 6);

        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + 4.4f, center.y), ornate ? 4 : 2);
        }

        return true;
    }

    private bool TryCreateLivingBuilding(out string message)
    {
        for (int attempt = 0; attempt < 18; attempt++)
        {
            if (TryCreateLivingBuildingAt(RandomFlatColumn(true, RemoteEvolutionMinRadius, 3, 3), 1, true))
            {
                message = "演化：程序把一栋新建筑从粗糙草图推进到第一版原型。";
                return true;
            }
        }

        message = "演化：建筑引擎正在寻找下一片可施工地。";
        return false;
    }

    private bool TryCreateLivingBuildingAt(Vector2Int center, int initialRefinement, bool spawnWisps)
    {
        int archetype = SelectNovelFeatureVariant("building", 4, center.x * 17 + center.y * 31);
        int width = random.NextDouble() > 0.74 ? 15 : random.NextDouble() > 0.4 ? 13 : 11;
        int depth = random.NextDouble() > 0.74 ? 15 : random.NextDouble() > 0.4 ? 13 : 11;
        if (archetype == 1)
        {
            width += 2;
        }
        else if (archetype == 2)
        {
            depth += 2;
        }
        else if (archetype == 3)
        {
            width += 2;
            depth += 2;
        }

        int halfWidth = width / 2;
        int halfDepth = depth / 2;
        int radius = Mathf.Max(halfWidth, halfDepth) + 2;

        if (!IsColumnInsideWorld(center) ||
            !IsFlatArea(center, radius, 3) ||
            IsColumnInTraversalReserve(center, radius + 2f) ||
            IsColumnInPlayerQuietZone(center, radius + 2f) ||
            IsFeatureTooCloseToFamily(center, "building", Mathf.Max(width, depth) + 5f))
        {
            return false;
        }

        for (int i = 0; i < buildings.Count; i++)
        {
            float distance = Vector2.Distance(
                new Vector2(buildings[i].Center.x, buildings[i].Center.y),
                new Vector2(center.x, center.y));
            if (distance < Mathf.Max(width, depth) + 3f)
            {
                return false;
            }
        }

        int baseY = GetHighestSurfaceInArea(center, radius);
        if (baseY <= WaterLevel)
        {
            return false;
        }

        EvolvingBuilding building = new EvolvingBuilding
        {
            Center = center,
            BaseY = baseY,
            Width = width,
            Depth = depth,
            Height = random.Next(11, 17) + (evolutionStage >= 10 ? 1 : 0),
            Refinement = 0,
            MaxRefinement = 9,
            StyleSeed = random.Next(1, int.MaxValue),
            BridgeLength = random.Next(3, 7),
            Archetype = archetype,
            RoofProfile = random.Next(0, 3),
            FacadeRhythm = random.Next(0, 3),
            EntryAxis = random.Next(0, 4),
            CrownStyle = random.Next(0, 3)
        };

        buildings.Add(building);
        RenderBuildingToLevel(building, Mathf.Clamp(initialRefinement, 1, building.MaxRefinement));
        RegisterFeatureCreation("building", building.Archetype, center, radius + 1);

        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + 3.2f, center.y), 3);
        }

        return true;
    }

    private bool TryRefineExistingBuilding(out string message)
    {
        List<EvolvingBuilding> candidates = new();
        for (int i = 0; i < buildings.Count; i++)
        {
            if (buildings[i].Refinement < buildings[i].MaxRefinement)
            {
                candidates.Add(buildings[i]);
            }
        }

        if (candidates.Count == 0)
        {
            message = "演化：现有建筑已经很精细了，系统开始寻找新的地块。";
            return false;
        }

        EvolvingBuilding target = candidates[random.Next(candidates.Count)];
        int nextRefinement = Mathf.Min(target.MaxRefinement, target.Refinement + 1);
        RenderBuildingToLevel(target, nextRefinement);
        SpawnWispCluster(
            GridToWorldPosition(target.Center.x, target.BaseY + target.Height + nextRefinement + 1.6f, target.Center.y),
            Mathf.Clamp(nextRefinement - 1, 1, 4));

        message = nextRefinement switch
        {
            2 => "演化：一栋建筑补上了墙体、门洞和内部空间。",
            3 => "演化：建筑开始出现楼层、窗洞和更细的结构分层。",
            4 => "演化：建筑长出了屋顶、外挑平台和更清晰的轮廓。",
            5 => "演化：建筑加入了支撑、拱门和更加精密的立面节奏。",
            6 => "演化：建筑进入高精度阶段，开始长出塔冠、桥廊和装饰层。",
            7 => "演化：建筑补上了更完整的檐口、窗框和入口层次。",
            8 => "演化：建筑进入超细化阶段，开始长出屋顶灯亭、柱列和更密的立面节拍。",
            _ => "演化：建筑继续向高细节雕刻推进，外立面开始出现更强的进深、遮檐和窗台起伏。"
        };

        return true;
    }

    private bool TryCreateTerracedSanctuary(out string message)
    {
        bool ornate = evolutionStage >= 11;

        for (int attempt = 0; attempt < 18; attempt++)
        {
            if (TryCreateTerracedSanctuaryAt(RandomFlatColumn(true, RemoteEvolutionMinRadius, 4, 3), ornate, true))
            {
                message = ornate
                    ? "演化：一座更高精度的阶台圣所与光桥被写进了地景。"
                    : "演化：地表长出了一座带台阶与庭院的阶台圣所。";
                return true;
            }
        }

        message = "演化：圣所模块正在寻找下一片平缓高地。";
        return false;
    }

    private bool TryCreateTerracedSanctuaryAt(Vector2Int center, bool ornate, bool spawnWisps)
    {
        if (!IsColumnInsideWorld(center) || !IsFlatArea(center, 4, 3) || IsColumnInTraversalReserve(center, 7f) || IsFeatureTooCloseToBuilding(center, 12f) || IsColumnInPlayerQuietZone(center, 6f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 4);
        if (baseY <= WaterLevel + 1)
        {
            return false;
        }

        VoxelBlockType edge = ornate ? VoxelBlockType.Marble : VoxelBlockType.Slate;
        VoxelBlockType fill = ornate ? VoxelBlockType.Moss : VoxelBlockType.Grass;
        VoxelBlockType pillar = ornate ? VoxelBlockType.Basalt : VoxelBlockType.Brick;
        VoxelBlockType light = ornate ? VoxelBlockType.Glowstone : VoxelBlockType.Crystal;
        int variant = SelectNovelFeatureVariant("sanctuary", 3, center.x * 13 + center.y * 23);

        BuildTerraceLayer(center, baseY + 1, 4, edge, fill);
        BuildTerraceLayer(center, baseY + 2, 3, edge, VoxelBlockType.Moss);
        BuildTerraceLayer(center, baseY + 3, 1, edge, fill);

        for (int step = 0; step < 3; step++)
        {
            int y = baseY + 1 + step;
            int z = center.y - 5 + step;
            SetBlock(new Vector3Int(center.x, y, z), edge, false);
            SetBlock(new Vector3Int(center.x, y, z + 1), edge, false);
            if (variant == 2)
            {
                SetBlock(new Vector3Int(center.x - 1, y, z), edge, false);
                SetBlock(new Vector3Int(center.x + 1, y, z + 1), edge, false);
            }
        }

        Vector2Int[] pillarOffsets =
        {
            new Vector2Int(-2, -2),
            new Vector2Int(-2, 2),
            new Vector2Int(2, -2),
            new Vector2Int(2, 2)
        };

        for (int i = 0; i < pillarOffsets.Length; i++)
        {
            Vector2Int offset = pillarOffsets[i];
            for (int y = baseY + 4; y <= baseY + 7; y++)
            {
                SetBlock(new Vector3Int(center.x + offset.x, y, center.y + offset.y), pillar, false);
            }

            SetBlock(new Vector3Int(center.x + offset.x, baseY + 8, center.y + offset.y), light, false);
        }

        for (int x = center.x - 1; x <= center.x + 1; x++)
        {
            for (int z = center.y - 1; z <= center.y + 1; z++)
            {
                VoxelBlockType centerType = variant == 1 && Mathf.Abs(x - center.x) + Mathf.Abs(z - center.y) <= 1
                    ? VoxelBlockType.Water
                    : fill;
                SetBlock(new Vector3Int(x, baseY + 4, z), centerType, CountsAsSurface(centerType));
            }
        }

        SetBlock(new Vector3Int(center.x, baseY + 5, center.y), light, false);
        SetBlock(new Vector3Int(center.x, baseY + 4, center.y - 1), VoxelBlockType.Water, false);
        SetBlock(new Vector3Int(center.x, baseY + 4, center.y + 1), VoxelBlockType.Water, false);

        if (variant == 1)
        {
            for (int offset = -2; offset <= 2; offset++)
            {
                SetBlock(new Vector3Int(center.x - 2, baseY + 4, center.y + offset), edge, false);
                SetBlock(new Vector3Int(center.x + 2, baseY + 4, center.y + offset), edge, false);
            }

            SetBlock(new Vector3Int(center.x, baseY + 6, center.y), VoxelBlockType.Crystal, false);
        }

        if (ornate)
        {
            for (int x = center.x - 2; x <= center.x + 2; x++)
            {
                SetBlock(new Vector3Int(x, baseY + 8, center.y - 2), edge, false);
                SetBlock(new Vector3Int(x, baseY + 8, center.y + 2), edge, false);
            }

            for (int z = center.y - 2; z <= center.y + 2; z++)
            {
                SetBlock(new Vector3Int(center.x - 2, baseY + 8, z), edge, false);
                SetBlock(new Vector3Int(center.x + 2, baseY + 8, z), edge, false);
            }

            SetBlock(new Vector3Int(center.x, baseY + 9, center.y), light, false);
            SetBlock(new Vector3Int(center.x, baseY + 8, center.y), VoxelBlockType.Marble, false);

            if (variant == 2)
            {
                for (int y = baseY + 8; y <= baseY + 11; y++)
                {
                    SetBlock(new Vector3Int(center.x - 3, y, center.y), pillar, false);
                    SetBlock(new Vector3Int(center.x + 3, y, center.y), pillar, false);
                }
            }
        }

        for (int x = center.x - 4; x <= center.x + 4; x++)
        {
            for (int z = center.y - 4; z <= center.y + 4; z++)
            {
                if (Mathf.Max(Mathf.Abs(x - center.x), Mathf.Abs(z - center.y)) != 4)
                {
                    continue;
                }

                if (random.NextDouble() > 0.72)
                {
                    SetBlock(new Vector3Int(x, baseY + 2, z), VoxelBlockType.Bloom, false);
                }
            }
        }

        RecalculateSurfaceHeightsInArea(center, 5);
        RegisterFeatureCreation("sanctuary", variant, center, 6);

        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + 8.8f, center.y), ornate ? 4 : 2);
        }

        return true;
    }

    private void BuildTerraceLayer(Vector2Int center, int y, int radius, VoxelBlockType edgeType, VoxelBlockType fillType)
    {
        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
            {
                int chebyshev = Mathf.Max(Mathf.Abs(x - center.x), Mathf.Abs(z - center.y));
                VoxelBlockType type = chebyshev == radius ? edgeType : fillType;
                SetBlock(new Vector3Int(x, y, z), type, type == fillType && CountsAsSurface(type));
            }
        }
    }

    private bool TryCreateStatue(out string message)
    {
        int detailTier = evolutionStage >= 10 ? 2 : 1;

        for (int attempt = 0; attempt < 18; attempt++)
        {
            if (TryCreateStatueAt(RandomFlatColumn(true, RemoteEvolutionMinRadius, 3, 2), detailTier, true))
            {
                message = detailTier >= 2
                    ? "演化：一座更接近真人姿态的守望雕像被刻进了地景。"
                    : "演化：地表出现了一座有明确站姿的人形石像。";
                return true;
            }
        }

        message = "演化：雕像模块正在寻找足够稳定的地基。";
        return false;
    }

    private bool TryCreateStatueAt(Vector2Int center, int detailTier, bool spawnWisps)
    {
        if (!IsColumnInsideWorld(center) || !IsFlatArea(center, 3, 2) || IsColumnInTraversalReserve(center, 6f) || IsFeatureTooCloseToBuilding(center, 9f) || IsColumnInPlayerQuietZone(center, 5f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 3);
        if (baseY <= WaterLevel)
        {
            return false;
        }

        VoxelBlockType stone = detailTier >= 2 ? VoxelBlockType.Marble : VoxelBlockType.Slate;
        VoxelBlockType accent = detailTier >= 2 ? VoxelBlockType.Basalt : VoxelBlockType.Brick;
        int variant = SelectNovelFeatureVariant("statue", 3, center.x * 41 + center.y * 19);
        Vector2Int forward = random.NextDouble() > 0.5 ? Vector2Int.up : Vector2Int.right;
        Vector2Int side = new Vector2Int(-forward.y, forward.x);

        for (int dx = -3; dx <= 3; dx++)
        {
            for (int dz = -3; dz <= 3; dz++)
            {
                ClearColumnRange(new Vector2Int(center.x + dx, center.y + dz), baseY + 3, baseY + 20);
            }
        }

        for (int x = center.x - 2; x <= center.x + 2; x++)
        {
            for (int z = center.y - 2; z <= center.y + 2; z++)
            {
                SetBlock(new Vector3Int(x, baseY + 1, z), accent, false);
                if (Mathf.Abs(x - center.x) <= 1 && Mathf.Abs(z - center.y) <= 1)
                {
                    SetBlock(new Vector3Int(x, baseY + 2, z), accent, false);
                }
            }
        }
        BuildHumanoidStatueFigure(center, baseY, forward, side, stone, accent, variant, detailTier, detailTier >= 2);

        RegisterFeatureCreation("statue", variant, center, 5);
        if (spawnWisps)
        {
            SpawnWispCluster(GridToWorldPosition(center.x, baseY + (detailTier >= 2 ? 18.2f : 16.4f), center.y), detailTier >= 2 ? 4 : 2);
        }

        return true;
    }

    private void BuildHumanoidStatueFigure(
        Vector2Int center,
        int pedestalY,
        Vector2Int forward,
        Vector2Int side,
        VoxelBlockType body,
        VoxelBlockType accent,
        int poseVariant,
        int detailTier,
        bool heroic)
    {
        int figureBaseY = pedestalY + 3;
        int legTopY = figureBaseY + (heroic ? 4 : 3);
        int pelvisY = legTopY + 1;
        int torsoTopY = pelvisY + (heroic ? 5 : 4);
        int shoulderY = torsoTopY - 1;
        int neckY = torsoTopY + 1;
        int headBaseY = torsoTopY + 2;
        int headTopY = headBaseY + (heroic ? 2 : 1);
        int pose = Mathf.Abs(poseVariant) % 4;
        int leftFootZ = pose == 1 ? 1 : (pose == 2 ? -1 : 0);
        int rightFootZ = pose == 1 ? -1 : (pose == 2 ? 1 : 0);

        BuildHumanoidStatueLeg(center, forward, side, -1, leftFootZ, figureBaseY, legTopY, body, accent);
        BuildHumanoidStatueLeg(center, forward, side, 1, rightFootZ, figureBaseY, legTopY, body, accent);

        FillHumanoidStatueVolume(center, forward, side, -1, 1, pelvisY, pelvisY + 1, -1, 1, body);
        FillHumanoidStatueVolume(center, forward, side, 0, 0, pelvisY + 1, torsoTopY, -1, 1, body);
        FillHumanoidStatueVolume(center, forward, side, -1, 1, pelvisY + 2, shoulderY, 0, 0, body);
        FillHumanoidStatueVolume(center, forward, side, -2, 2, shoulderY, shoulderY, 0, 0, body);
        SetHumanoidStatueBlock(center, forward, side, 0, neckY, 0, body);

        if (detailTier >= 2)
        {
            for (int y = pelvisY + 1; y <= shoulderY; y++)
            {
                SetHumanoidStatueBlock(center, forward, side, pose == 1 ? 1 : -1, y, -1, accent);
            }

            SetHumanoidStatueBlock(center, forward, side, -1, pelvisY + 1, 1, accent);
            SetHumanoidStatueBlock(center, forward, side, 1, pelvisY + 1, 1, accent);
            SetHumanoidStatueBlock(center, forward, side, 0, pelvisY + 2, 1, accent);
        }

        switch (pose)
        {
            case 0:
                for (int y = pelvisY + 1; y <= shoulderY; y++)
                {
                    SetHumanoidStatueBlock(center, forward, side, -2, y, 0, body);
                }

                for (int y = shoulderY; y <= headTopY + 1; y++)
                {
                    SetHumanoidStatueBlock(center, forward, side, 2, y, 0, body);
                }

                SetHumanoidStatueBlock(center, forward, side, 2, headTopY + 1, 1, accent);
                break;

            case 1:
                for (int y = pelvisY + 1; y <= shoulderY; y++)
                {
                    SetHumanoidStatueBlock(center, forward, side, -2, y, 0, body);
                    SetHumanoidStatueBlock(center, forward, side, 2, y, -1, body);
                }

                SetHumanoidStatueBlock(center, forward, side, -2, shoulderY, 1, body);
                SetHumanoidStatueBlock(center, forward, side, -2, shoulderY - 1, 2, accent);
                SetHumanoidStatueBlock(center, forward, side, 2, pelvisY + 1, -1, accent);
                break;

            case 2:
                for (int y = pelvisY + 1; y <= shoulderY; y++)
                {
                    SetHumanoidStatueBlock(center, forward, side, -2, y, 0, body);
                }

                FillHumanoidStatueVolume(center, forward, side, 1, 3, shoulderY, shoulderY, 0, 0, body);
                SetHumanoidStatueBlock(center, forward, side, 3, shoulderY - 1, 1, accent);
                if (detailTier >= 2)
                {
                    for (int y = figureBaseY; y <= headTopY + 1; y++)
                    {
                        SetHumanoidStatueBlock(center, forward, side, -3, y, 1, accent);
                    }
                }
                break;

            default:
                FillHumanoidStatueVolume(center, forward, side, -3, 3, shoulderY, shoulderY, 0, 0, body);
                SetHumanoidStatueBlock(center, forward, side, -3, shoulderY - 1, 1, accent);
                SetHumanoidStatueBlock(center, forward, side, 3, shoulderY - 1, 1, accent);
                break;
        }

        for (int y = headBaseY; y <= headTopY; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (Mathf.Abs(x) + Mathf.Abs(z) > 1 && y < headTopY)
                    {
                        continue;
                    }

                    SetHumanoidStatueBlock(center, forward, side, x, y, z, body);
                }
            }
        }

        SetHumanoidStatueBlock(center, forward, side, 0, headBaseY + 1, 1, accent);
        if (detailTier >= 2)
        {
            SetHumanoidStatueBlock(center, forward, side, -1, headBaseY + 1, 1, accent);
            SetHumanoidStatueBlock(center, forward, side, 1, headBaseY + 1, 1, accent);
        }

        if (heroic)
        {
            SetHumanoidStatueBlock(center, forward, side, 0, headTopY + 1, 0, accent);
            SetHumanoidStatueBlock(center, forward, side, -1, headTopY + 1, 0, accent);
            SetHumanoidStatueBlock(center, forward, side, 1, headTopY + 1, 0, accent);
        }
    }

    private void BuildHumanoidStatueLeg(
        Vector2Int center,
        Vector2Int forward,
        Vector2Int side,
        int localX,
        int footZ,
        int figureBaseY,
        int legTopY,
        VoxelBlockType body,
        VoxelBlockType accent)
    {
        for (int y = figureBaseY; y <= figureBaseY + 1; y++)
        {
            SetHumanoidStatueBlock(center, forward, side, localX, y, footZ, body);
        }

        for (int y = figureBaseY + 2; y <= legTopY; y++)
        {
            SetHumanoidStatueBlock(center, forward, side, localX, y, 0, body);
        }

        SetHumanoidStatueBlock(center, forward, side, localX, figureBaseY, footZ + (footZ == 0 ? 1 : footZ), accent);
    }

    private void FillHumanoidStatueVolume(
        Vector2Int center,
        Vector2Int forward,
        Vector2Int side,
        int minX,
        int maxX,
        int minY,
        int maxY,
        int minZ,
        int maxZ,
        VoxelBlockType type)
    {
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    SetHumanoidStatueBlock(center, forward, side, x, y, z, type);
                }
            }
        }
    }

    private void SetHumanoidStatueBlock(
        Vector2Int center,
        Vector2Int forward,
        Vector2Int side,
        int localX,
        int worldY,
        int localZ,
        VoxelBlockType type)
    {
        Vector2Int column = center + side * localX + forward * localZ;
        SetBlock(new Vector3Int(column.x, worldY, column.y), type, false);
    }

    private int GetGlobalObjectPrecisionTier(bool evolved = false, bool monumental = false)
    {
        int precision = 1;
        if (evolutionStage >= 7 || BlockSize <= 0.262f)
        {
            precision++;
        }

        if (evolved || monumental || evolutionStage >= 12)
        {
            precision++;
        }

        if (OpenAssetBoostsObjectPrecision())
        {
            precision++;
        }

        return Mathf.Clamp(precision, 1, 4);
    }

    private void StampRoundedFoliageCluster(
        Vector2Int center,
        int baseY,
        int radius,
        int verticalRadius,
        VoxelBlockType foliage,
        bool accentAtTop,
        VoxelBlockType accent)
    {
        for (int dx = -radius; dx <= radius; dx++)
        {
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dy = -verticalRadius; dy <= verticalRadius; dy++)
                {
                    Vector3Int position = new Vector3Int(center.x + dx, baseY + dy, center.y + dz);
                    if (!WithinWorldBounds(position))
                    {
                        continue;
                    }

                    float nx = dx / (radius + 0.45f);
                    float ny = dy / (verticalRadius + 0.75f);
                    float nz = dz / (radius + 0.45f);
                    float shape = nx * nx + ny * ny + nz * nz;
                    float edgeNoise = Mathf.PerlinNoise(
                        (center.x + dx + noiseOffsetX * 0.17f) * 0.23f,
                        (center.y + dz - noiseOffsetZ * 0.17f) * 0.23f);
                    if (shape > Mathf.Lerp(0.92f, 1.12f, edgeNoise))
                    {
                        continue;
                    }

                    if (!blocks.ContainsKey(position))
                    {
                        SetBlock(position, foliage, false);
                    }
                }
            }
        }

        if (accentAtTop)
        {
            SetBlock(new Vector3Int(center.x, baseY + verticalRadius + 1, center.y), accent, false);
        }
    }

    private bool TryCreateWaterfall(out string message)
    {
        if (!AllowsWaterfallFeatures)
        {
            message = "演化：当前世界不支持稳定瀑布，水系演化被重新分配给更干旱的地貌模块。";
            return false;
        }

        bool grand = evolutionStage >= 9;

        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (TryCreateWaterfallAt(RandomSurfaceColumn(true, RemoteEvolutionMinRadius), grand))
            {
                message = grand
                    ? "演化：悬崖边形成了更宽更完整的瀑布系统。"
                    : "演化：一条新的瀑布把高地和低地连接了起来。";
                return true;
            }
        }

        message = "演化：水系模块正在寻找合适的断崖与落差。";
        return false;
    }

    private bool TryCreateWaterfallAt(Vector2Int sourceColumn, bool grand)
    {
        if (!surfaceHeights.TryGetValue(sourceColumn, out int topY) ||
            topY < WaterLevel + 4 ||
            IsColumnInPlayerQuietZone(sourceColumn, 5f) ||
            IsFeatureTooCloseToFamily(sourceColumn, "waterfall", 12f))
        {
            return false;
        }

        Vector2Int bestDirection = Vector2Int.zero;
        int bestDrop = 0;
        int bottomY = 0;

        for (int i = 0; i < CardinalOffsets.Length; i++)
        {
            Vector2Int direction = CardinalOffsets[i];
            Vector2Int edgeColumn = sourceColumn + direction;
            if (!surfaceHeights.TryGetValue(edgeColumn, out int edgeHeight))
            {
                continue;
            }

            int drop = topY - edgeHeight;
            if (drop > bestDrop)
            {
                bestDrop = drop;
                bestDirection = direction;
                bottomY = edgeHeight;
            }
        }

        if (bestDrop < (grand ? 5 : 4))
        {
            return false;
        }

        Vector2Int side = new Vector2Int(-bestDirection.y, bestDirection.x);
        int variant = SelectNovelFeatureVariant("waterfall", 3, sourceColumn.x * 43 + sourceColumn.y * 17);
        int width = grand ? 2 : 1;
        if (variant == 1)
        {
            width += 1;
        }

        int lipY = topY + 1;

        for (int depth = -1; depth <= 0; depth++)
        {
            for (int w = -width - 1; w <= width + 1; w++)
            {
                Vector2Int column = sourceColumn - bestDirection * depth + side * w;
                if (!IsColumnInsideWorld(column))
                {
                    continue;
                }

                VoxelBlockType topType = Mathf.Abs(w) <= width ? VoxelBlockType.Water : VoxelBlockType.Moss;
                SetBlock(new Vector3Int(column.x, topY + 1, column.y), topType, false);
                if (Mathf.Abs(w) > width)
                {
                    SetBlock(new Vector3Int(column.x, topY, column.y), VoxelBlockType.Moss, true);
                }
            }
        }

        for (int y = lipY; y >= bottomY + 1; y--)
        {
            for (int w = -width; w <= width; w++)
            {
                Vector2Int column = sourceColumn + bestDirection + side * w;
                Vector3Int position = new Vector3Int(column.x, y, column.y);
                ClearBlockSilently(position);
                SetBlock(position, VoxelBlockType.Water, false);

                if (variant == 1)
                {
                    Vector3Int mirrored = new Vector3Int(column.x + side.x * (width + 1), y, column.y + side.y * (width + 1));
                    ClearBlockSilently(mirrored);
                    SetBlock(mirrored, VoxelBlockType.Water, false);
                }

                if (variant == 2 && y > bottomY + 2 && (y - bottomY) % 2 == 0)
                {
                    SetBlock(new Vector3Int(column.x - bestDirection.x, y - 1, column.y - bestDirection.y), VoxelBlockType.Moss, true);
                }

                if (grand)
                {
                    SetBlock(new Vector3Int(column.x + side.x * (width + 1), y, column.y + side.y * (width + 1)), VoxelBlockType.Basalt, false);
                    SetBlock(new Vector3Int(column.x - side.x * (width + 1), y, column.y - side.y * (width + 1)), VoxelBlockType.Basalt, false);
                }
            }
        }

        Vector2Int poolCenter = sourceColumn + bestDirection;
        int poolRadius = grand ? 3 : 2;
        if (variant == 1)
        {
            poolRadius += 1;
        }

        for (int x = poolCenter.x - poolRadius; x <= poolCenter.x + poolRadius; x++)
        {
            for (int z = poolCenter.y - poolRadius; z <= poolCenter.y + poolRadius; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (!IsColumnInsideWorld(column))
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(poolCenter.x, poolCenter.y), new Vector2(x, z));
                if (distance > poolRadius + 0.35f)
                {
                    continue;
                }

                SetBlock(new Vector3Int(x, bottomY + 1, z), VoxelBlockType.Water, false);
                if (distance > poolRadius - 0.3f)
                {
                    SetBlock(new Vector3Int(x, bottomY, z), VoxelBlockType.Moss, true);
                    if (random.NextDouble() > 0.55)
                    {
                        SetBlock(new Vector3Int(x, bottomY + 2, z), VoxelBlockType.Bloom, false);
                    }
                }
                else if (variant == 2 && random.NextDouble() > 0.74)
                {
                    SetBlock(new Vector3Int(x, bottomY + 2, z), VoxelBlockType.Crystal, false);
                }
            }
        }

        RegisterFeatureCreation("waterfall", variant, poolCenter, poolRadius + 1);
        SpawnWispCluster(GridToWorldPosition(poolCenter.x, bottomY + 2.4f, poolCenter.y), grand ? 3 : 1);
        return true;
    }

    private bool IsFeatureTooCloseToBuilding(Vector2Int center, float minDistance)
    {
        for (int i = 0; i < buildings.Count; i++)
        {
            float distance = Vector2.Distance(
                new Vector2(center.x, center.y),
                new Vector2(buildings[i].Center.x, buildings[i].Center.y));
            if (distance < minDistance)
            {
                return true;
            }
        }

        return false;
    }

    private void GetBuildingEntryData(EvolvingBuilding building, out int doorX, out int doorZ, out Vector2Int outwardDirection)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        switch (Mathf.Abs(building.EntryAxis) % 4)
        {
            case 0:
                doorX = building.Center.x;
                doorZ = building.Center.y - halfDepth;
                outwardDirection = new Vector2Int(0, -1);
                break;
            case 1:
                doorX = building.Center.x + halfWidth;
                doorZ = building.Center.y;
                outwardDirection = new Vector2Int(1, 0);
                break;
            case 2:
                doorX = building.Center.x;
                doorZ = building.Center.y + halfDepth;
                outwardDirection = new Vector2Int(0, 1);
                break;
            default:
                doorX = building.Center.x - halfWidth;
                doorZ = building.Center.y;
                outwardDirection = new Vector2Int(-1, 0);
                break;
        }
    }

    private static Vector2Int GetLateralDirection(Vector2Int outwardDirection)
    {
        return new Vector2Int(-outwardDirection.y, outwardDirection.x);
    }

    private int GetBuildingWindowSpacing(EvolvingBuilding building)
    {
        return 2 + Mathf.Clamp(building.FacadeRhythm, 0, 2);
    }

    private void RenderBuildingEntrySteps(EvolvingBuilding building, VoxelBlockType floor, VoxelBlockType accent)
    {
        GetBuildingEntryData(building, out int doorX, out int doorZ, out Vector2Int outwardDirection);
        Vector2Int lateralDirection = GetLateralDirection(outwardDirection);
        Vector2Int doorColumn = new Vector2Int(doorX, doorZ);

        for (int lateral = -2; lateral <= 2; lateral++)
        {
            int stairLift = Mathf.Max(0, 2 - Mathf.Abs(lateral));
            for (int step = 1; step <= stairLift + 1; step++)
            {
                Vector2Int column = doorColumn + lateralDirection * lateral + outwardDirection * step;
                int y = building.BaseY + step;
                SetBlock(new Vector3Int(column.x, y, column.y), floor, false);
            }
        }

        for (int post = -1; post <= 1; post += 2)
        {
            Vector2Int postColumn = doorColumn + lateralDirection * 3 * post + outwardDirection * 2;
            SetBlock(new Vector3Int(postColumn.x, building.BaseY + 2, postColumn.y), accent, false);
            SetBlock(new Vector3Int(postColumn.x, building.BaseY + 3, postColumn.y), accent, false);
        }
    }

    private void RenderBuildingToLevel(EvolvingBuilding building, int targetRefinement)
    {
        Dictionary<Vector2Int, int> groundMap = CaptureGroundHeights(building, 3);
        ClearBuildingEnvelope(building, 3);

        RenderBuildingFoundation(building, groundMap);
        RenderBuildingSkeleton(building);

        if (targetRefinement >= 2)
        {
            RenderBuildingWalls(building);
        }

        if (targetRefinement >= 3)
        {
            RenderBuildingUpperFloor(building);
        }

        if (targetRefinement >= 4)
        {
            RenderBuildingRoof(building);
        }

        if (targetRefinement >= 5)
        {
            RenderBuildingButtresses(building);
        }

        if (targetRefinement >= 6)
        {
            RenderBuildingCrown(building);
        }

        if (targetRefinement >= 7)
        {
            RenderBuildingFacadeDetails(building);
        }

        if (targetRefinement >= 8)
        {
            RenderBuildingMicroDetails(building);
        }

        if (targetRefinement >= 9)
        {
            RenderBuildingSurfaceRelief(building);
        }

        building.Refinement = targetRefinement;
        RecalculateSurfaceHeightsInArea(building.Center, Mathf.Max(building.Width, building.Depth) / 2 + 4);
        MarkDirty();
    }

    private Dictionary<Vector2Int, int> CaptureGroundHeights(EvolvingBuilding building, int margin)
    {
        Dictionary<Vector2Int, int> result = new();
        int halfWidth = building.Width / 2 + margin;
        int halfDepth = building.Depth / 2 + margin;

        for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
        {
            for (int z = building.Center.y - halfDepth; z <= building.Center.y + halfDepth; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                if (surfaceHeights.TryGetValue(column, out int height))
                {
                    result[column] = height;
                }
            }
        }

        return result;
    }

    private void ClearBuildingEnvelope(EvolvingBuilding building, int margin)
    {
        int halfWidth = building.Width / 2 + margin;
        int halfDepth = building.Depth / 2 + margin;
        int topY = Mathf.Min(MaxBuildHeight, building.BaseY + building.Height + 10);
        List<Vector3Int> toRemove = new();

        for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
        {
            for (int z = building.Center.y - halfDepth; z <= building.Center.y + halfDepth; z++)
            {
                for (int y = 1; y <= topY; y++)
                {
                    Vector3Int position = new Vector3Int(x, y, z);
                    if (blocks.ContainsKey(position))
                    {
                        toRemove.Add(position);
                    }
                }
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            ClearBlockSilently(toRemove[i]);
        }
    }

    private void RenderBuildingFoundation(EvolvingBuilding building, Dictionary<Vector2Int, int> groundMap)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        VoxelBlockType body = GetBuildingBodyType(building);
        VoxelBlockType floor = GetBuildingFloorType(building);

        for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
        {
            for (int z = building.Center.y - halfDepth; z <= building.Center.y + halfDepth; z++)
            {
                Vector2Int column = new Vector2Int(x, z);
                int groundY = groundMap.TryGetValue(column, out int height) ? height : building.BaseY - 1;

                for (int y = groundY + 1; y <= building.BaseY; y++)
                {
                    SetBlock(new Vector3Int(x, y, z), body, false);
                }

                SetBlock(new Vector3Int(x, building.BaseY + 1, z), floor, false);
            }
        }
    }

    private void RenderBuildingSkeleton(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int topY = building.BaseY + building.Height;
        VoxelBlockType body = GetBuildingBodyType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);

        Vector2Int[] corners =
        {
            new Vector2Int(-halfWidth, -halfDepth),
            new Vector2Int(-halfWidth, halfDepth),
            new Vector2Int(halfWidth, -halfDepth),
            new Vector2Int(halfWidth, halfDepth)
        };

        for (int i = 0; i < corners.Length; i++)
        {
            Vector2Int corner = corners[i];
            for (int y = building.BaseY + 2; y <= topY; y++)
            {
                VoxelBlockType type = y == topY ? accent : body;
                SetBlock(new Vector3Int(building.Center.x + corner.x, y, building.Center.y + corner.y), type, false);
            }
        }

        for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
        {
            SetBlock(new Vector3Int(x, topY, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(x, topY, building.Center.y + halfDepth), accent, false);
        }

        for (int z = building.Center.y - halfDepth; z <= building.Center.y + halfDepth; z++)
        {
            SetBlock(new Vector3Int(building.Center.x - halfWidth, topY, z), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, topY, z), accent, false);
        }

        if (building.Archetype == 1 || building.Archetype == 3)
        {
            for (int y = building.BaseY + 2; y <= topY - 1; y++)
            {
                SetBlock(new Vector3Int(building.Center.x, y, building.Center.y - halfDepth), accent, false);
                SetBlock(new Vector3Int(building.Center.x, y, building.Center.y + halfDepth), accent, false);
            }
        }

        if (building.Archetype == 2)
        {
            for (int y = building.BaseY + 2; y <= topY - 2; y++)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth, y, building.Center.y), accent, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth, y, building.Center.y), accent, false);
            }
        }
    }

    private void RenderBuildingWalls(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int topY = building.BaseY + building.Height - 1;
        VoxelBlockType body = GetBuildingBodyType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);
        int windowSpacing = GetBuildingWindowSpacing(building);

        for (int y = building.BaseY + 2; y <= topY; y++)
        {
            for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
            {
                SetBlock(new Vector3Int(x, y, building.Center.y - halfDepth), body, false);
                SetBlock(new Vector3Int(x, y, building.Center.y + halfDepth), body, false);
            }

            for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z++)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth, y, z), body, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth, y, z), body, false);
            }
        }

        GetBuildingEntryData(building, out int doorX, out int doorZ, out _);
        ClearBlockSilently(new Vector3Int(doorX, building.BaseY + 2, doorZ));
        ClearBlockSilently(new Vector3Int(doorX, building.BaseY + 3, doorZ));
        SetBlock(new Vector3Int(doorX, building.BaseY + 4, doorZ), accent, false);

        for (int x = building.Center.x - halfWidth + 1; x <= building.Center.x + halfWidth - 1; x++)
        {
            if (Mathf.Abs(x - building.Center.x) % windowSpacing != 0)
            {
                continue;
            }

            ClearBlockSilently(new Vector3Int(x, building.BaseY + 3, building.Center.y - halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 4, building.Center.y - halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 3, building.Center.y + halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 4, building.Center.y + halfDepth));
            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y + halfDepth), accent, false);
        }

        for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z++)
        {
            if (Mathf.Abs(z - building.Center.y) % windowSpacing != 0)
            {
                continue;
            }

            ClearBlockSilently(new Vector3Int(building.Center.x - halfWidth, building.BaseY + 3, z));
            ClearBlockSilently(new Vector3Int(building.Center.x - halfWidth, building.BaseY + 4, z));
            ClearBlockSilently(new Vector3Int(building.Center.x + halfWidth, building.BaseY + 3, z));
            ClearBlockSilently(new Vector3Int(building.Center.x + halfWidth, building.BaseY + 4, z));
            SetBlock(new Vector3Int(building.Center.x - halfWidth, building.BaseY + 2, z), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, building.BaseY + 2, z), accent, false);
        }
    }

    private void RenderBuildingUpperFloor(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int midY = building.BaseY + Mathf.Max(2, building.Height / 2 + 1);
        int towerTop = building.BaseY + building.Height + 1;
        VoxelBlockType floor = GetBuildingFloorType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);

        for (int x = building.Center.x - halfWidth + 1; x <= building.Center.x + halfWidth - 1; x++)
        {
            for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z++)
            {
                if (building.Archetype == 2 && Mathf.Abs(x - building.Center.x) <= 1 && Mathf.Abs(z - building.Center.y) <= 1)
                {
                    continue;
                }

                SetBlock(new Vector3Int(x, midY, z), floor, false);
            }
        }

        int windowSpacing = GetBuildingWindowSpacing(building);
        for (int x = building.Center.x - halfWidth + 1; x <= building.Center.x + halfWidth - 1; x += windowSpacing)
        {
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 3, building.Center.y - halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 4, building.Center.y - halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 3, building.Center.y + halfDepth));
            ClearBlockSilently(new Vector3Int(x, building.BaseY + 4, building.Center.y + halfDepth));
            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y + halfDepth), accent, false);
        }

        for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z += windowSpacing)
        {
            ClearBlockSilently(new Vector3Int(building.Center.x - halfWidth, building.BaseY + 3, z));
            ClearBlockSilently(new Vector3Int(building.Center.x + halfWidth, building.BaseY + 3, z));
            SetBlock(new Vector3Int(building.Center.x - halfWidth, building.BaseY + 2, z), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, building.BaseY + 2, z), accent, false);
        }

        Vector2Int[] corners =
        {
            new Vector2Int(-halfWidth, -halfDepth),
            new Vector2Int(-halfWidth, halfDepth),
            new Vector2Int(halfWidth, -halfDepth),
            new Vector2Int(halfWidth, halfDepth)
        };

        for (int i = 0; i < corners.Length; i++)
        {
            Vector2Int corner = corners[i];
            SetBlock(new Vector3Int(building.Center.x + corner.x, towerTop, building.Center.y + corner.y), accent, false);
            SetBlock(new Vector3Int(building.Center.x + corner.x, towerTop + 1, building.Center.y + corner.y), GetBuildingLightType(building), false);
        }

        if (building.Archetype == 1)
        {
            for (int z = building.Center.y - halfDepth + 2; z <= building.Center.y + halfDepth - 2; z++)
            {
                SetBlock(new Vector3Int(building.Center.x, midY + 1, z), accent, false);
            }
        }
    }

    private void RenderBuildingRoof(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int roofY = building.BaseY + building.Height + 2;
        VoxelBlockType roof = GetBuildingRoofType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);

        for (int x = building.Center.x - halfWidth - 1; x <= building.Center.x + halfWidth + 1; x++)
        {
            for (int z = building.Center.y - halfDepth - 1; z <= building.Center.y + halfDepth + 1; z++)
            {
                int y;
                switch (building.RoofProfile)
                {
                    case 1:
                    {
                        float distance = Mathf.Abs(z - building.Center.y) / (float)(halfDepth + 1);
                        y = roofY - Mathf.RoundToInt(distance * 3f);
                        break;
                    }
                    case 2:
                    {
                        float distance = Mathf.Max(
                            Mathf.Abs(x - building.Center.x) / (float)(halfWidth + 1),
                            Mathf.Abs(z - building.Center.y) / (float)(halfDepth + 1));
                        y = roofY - Mathf.RoundToInt(distance * 1.2f);
                        break;
                    }
                    default:
                    {
                        float distance = Mathf.Max(
                            Mathf.Abs(x - building.Center.x) / (float)(halfWidth + 1),
                            Mathf.Abs(z - building.Center.y) / (float)(halfDepth + 1));
                        y = roofY - Mathf.RoundToInt(distance * 2f);
                        break;
                    }
                }

                SetBlock(new Vector3Int(x, y, z), roof, false);
            }
        }

        GetBuildingEntryData(building, out int doorX, out int doorZ, out Vector2Int outwardDirection);
        Vector2Int lateralDirection = GetLateralDirection(outwardDirection);
        for (int lateral = -1; lateral <= 1; lateral++)
        {
            Vector2Int column = new Vector2Int(doorX, doorZ) + lateralDirection * lateral + outwardDirection * 2;
            SetBlock(new Vector3Int(column.x, roofY - 1, column.y), roof, false);
            SetBlock(new Vector3Int(column.x, roofY, column.y), accent, false);
        }

        if (building.RoofProfile == 2)
        {
            for (int x = building.Center.x - halfWidth + 1; x <= building.Center.x + halfWidth - 1; x++)
            {
                for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z++)
                {
                    if (Mathf.Abs(x - building.Center.x) <= 1 && Mathf.Abs(z - building.Center.y) <= 1)
                    {
                        ClearBlockSilently(new Vector3Int(x, roofY, z));
                    }
                }
            }
        }
    }

    private void RenderBuildingButtresses(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        VoxelBlockType body = GetBuildingBodyType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);
        int archY = building.BaseY + 4;

        for (int i = 0; i < 2; i++)
        {
            int direction = i == 0 ? -1 : 1;
            for (int y = building.BaseY + 2; y <= building.BaseY + building.Height - 1; y++)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, y, building.Center.y + direction * halfDepth), body, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, y, building.Center.y + direction * halfDepth), body, false);
            }
        }

        for (int x = building.Center.x - 1; x <= building.Center.x + 1; x++)
        {
            SetBlock(new Vector3Int(x, archY, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(x, archY + 1, building.Center.y - halfDepth + 1), accent, false);
        }

        SetBlock(new Vector3Int(building.Center.x, building.BaseY + building.Height + 3, building.Center.y), GetBuildingLightType(building), false);
    }

    private void RenderBuildingCrown(EvolvingBuilding building)
    {
        int crownBaseY = building.BaseY + building.Height + 3;
        VoxelBlockType accent = GetBuildingAccentType(building);
        VoxelBlockType light = GetBuildingLightType(building);
        switch (building.CrownStyle)
        {
            case 1:
                for (int y = 0; y < 3; y++)
                {
                    SetBlock(new Vector3Int(building.Center.x - 1, crownBaseY + y, building.Center.y), accent, false);
                    SetBlock(new Vector3Int(building.Center.x + 1, crownBaseY + y, building.Center.y), accent, false);
                    SetBlock(new Vector3Int(building.Center.x, crownBaseY + y, building.Center.y - 1), accent, false);
                    SetBlock(new Vector3Int(building.Center.x, crownBaseY + y, building.Center.y + 1), accent, false);
                }

                SetBlock(new Vector3Int(building.Center.x, crownBaseY + 3, building.Center.y), light, false);
                break;
            case 2:
                for (int y = 0; y < 5; y++)
                {
                    SetBlock(new Vector3Int(building.Center.x - 1, crownBaseY + y, building.Center.y), accent, false);
                    SetBlock(new Vector3Int(building.Center.x + 1, crownBaseY + y, building.Center.y), accent, false);
                }

                SetBlock(new Vector3Int(building.Center.x - 1, crownBaseY + 5, building.Center.y), light, false);
                SetBlock(new Vector3Int(building.Center.x + 1, crownBaseY + 5, building.Center.y), light, false);
                break;
            default:
                for (int y = 0; y < 4; y++)
                {
                    SetBlock(new Vector3Int(building.Center.x, crownBaseY + y, building.Center.y), accent, false);
                }

                SetBlock(new Vector3Int(building.Center.x, crownBaseY + 4, building.Center.y), light, false);
                break;
        }

        GetBuildingEntryData(building, out int doorX, out int doorZ, out Vector2Int outwardDirection);
        for (int step = 1; step <= building.BridgeLength; step++)
        {
            Vector2Int column = new Vector2Int(doorX, doorZ) + outwardDirection * (step + 1);
            SetBlock(new Vector3Int(column.x, crownBaseY - 1, column.y), GetBuildingRoofType(building), false);
            if (step == building.BridgeLength)
            {
                SetBlock(new Vector3Int(column.x, crownBaseY, column.y), VoxelBlockType.Moss, false);
                SetBlock(new Vector3Int(column.x, crownBaseY + 1, column.y), VoxelBlockType.Bloom, false);
            }
        }
    }

    private void RenderBuildingFacadeDetails(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int facadeTopY = building.BaseY + building.Height;
        int parapetY = facadeTopY + 3;
        VoxelBlockType accent = GetBuildingAccentType(building);
        VoxelBlockType light = GetBuildingLightType(building);
        VoxelBlockType floor = GetBuildingFloorType(building);
        VoxelBlockType roof = GetBuildingRoofType(building);

        int[] facadeXs =
        {
            building.Center.x - halfWidth,
            building.Center.x,
            building.Center.x + halfWidth
        };

        int[] facadeZs =
        {
            building.Center.y - halfDepth,
            building.Center.y,
            building.Center.y + halfDepth
        };

        for (int i = 0; i < facadeXs.Length; i++)
        {
            int x = facadeXs[i];
            for (int y = building.BaseY + 3; y <= facadeTopY; y += 2)
            {
                SetBlock(new Vector3Int(x, y, building.Center.y - halfDepth), accent, false);
                SetBlock(new Vector3Int(x, y, building.Center.y + halfDepth), accent, false);
            }
        }

        for (int i = 0; i < facadeZs.Length; i++)
        {
            int z = facadeZs[i];
            for (int y = building.BaseY + 3; y <= facadeTopY; y += 2)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth, y, z), accent, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth, y, z), accent, false);
            }
        }

        for (int x = building.Center.x - halfWidth; x <= building.Center.x + halfWidth; x++)
        {
            SetBlock(new Vector3Int(x, parapetY, building.Center.y - halfDepth), roof, false);
            SetBlock(new Vector3Int(x, parapetY, building.Center.y + halfDepth), roof, false);
            if (Mathf.Abs(x - building.Center.x) % 2 == 0)
            {
                SetBlock(new Vector3Int(x, parapetY + 1, building.Center.y - halfDepth), accent, false);
                SetBlock(new Vector3Int(x, parapetY + 1, building.Center.y + halfDepth), accent, false);
            }
        }

        for (int z = building.Center.y - halfDepth; z <= building.Center.y + halfDepth; z++)
        {
            SetBlock(new Vector3Int(building.Center.x - halfWidth, parapetY, z), roof, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, parapetY, z), roof, false);
            if (Mathf.Abs(z - building.Center.y) % 2 == 0)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth, parapetY + 1, z), accent, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth, parapetY + 1, z), accent, false);
            }
        }

        SetBlock(new Vector3Int(building.Center.x - halfWidth, parapetY + 2, building.Center.y - halfDepth), light, false);
        SetBlock(new Vector3Int(building.Center.x + halfWidth, parapetY + 2, building.Center.y - halfDepth), light, false);
        SetBlock(new Vector3Int(building.Center.x - halfWidth, parapetY + 2, building.Center.y + halfDepth), light, false);
        SetBlock(new Vector3Int(building.Center.x + halfWidth, parapetY + 2, building.Center.y + halfDepth), light, false);

        RenderBuildingEntrySteps(building, floor, accent);

        if (building.Archetype == 3)
        {
            for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z += 2)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, building.BaseY + 4, z), accent, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, building.BaseY + 4, z), accent, false);
            }
        }
    }

    private void RenderBuildingMicroDetails(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int roofY = building.BaseY + building.Height + 2;
        int lanternBaseY = roofY + 1;
        VoxelBlockType accent = GetBuildingAccentType(building);
        VoxelBlockType roof = GetBuildingRoofType(building);
        VoxelBlockType light = GetBuildingLightType(building);
        VoxelBlockType floor = GetBuildingFloorType(building);

        for (int cornerX = -1; cornerX <= 1; cornerX += 2)
        {
            for (int cornerZ = -1; cornerZ <= 1; cornerZ += 2)
            {
                int x = building.Center.x + cornerX * halfWidth;
                int z = building.Center.y + cornerZ * halfDepth;
                SetBlock(new Vector3Int(x, lanternBaseY + 2, z), light, false);
                SetBlock(new Vector3Int(x, lanternBaseY + 1, z), accent, false);
            }
        }

        for (int x = building.Center.x - 2; x <= building.Center.x + 2; x++)
        {
            SetBlock(new Vector3Int(x, lanternBaseY, building.Center.y), roof, false);
        }

        for (int z = building.Center.y - 2; z <= building.Center.y + 2; z++)
        {
            SetBlock(new Vector3Int(building.Center.x, lanternBaseY, z), roof, false);
        }

        SetBlock(new Vector3Int(building.Center.x, lanternBaseY + 1, building.Center.y), accent, false);
        SetBlock(new Vector3Int(building.Center.x, lanternBaseY + 2, building.Center.y), light, false);

        GetBuildingEntryData(building, out int doorX, out int doorZ, out Vector2Int outwardDirection);
        Vector2Int lateralDirection = GetLateralDirection(outwardDirection);
        for (int lateral = -1; lateral <= 1; lateral++)
        {
            Vector2Int postColumn = new Vector2Int(doorX, doorZ) + lateralDirection * (lateral * 2) + outwardDirection * 2;
            SetBlock(new Vector3Int(postColumn.x, building.BaseY + 2, postColumn.y), accent, false);
            SetBlock(new Vector3Int(postColumn.x, building.BaseY + 3, postColumn.y), accent, false);
            SetBlock(new Vector3Int(postColumn.x, building.BaseY + 4, postColumn.y), light, false);
        }

        for (int span = -halfWidth + 2; span <= halfWidth - 2; span += 2)
        {
            SetBlock(new Vector3Int(building.Center.x + span, building.BaseY + 5, building.Center.y - halfDepth - 1), floor, false);
            SetBlock(new Vector3Int(building.Center.x + span, building.BaseY + 5, building.Center.y + halfDepth + 1), floor, false);
        }
    }

    private void RenderBuildingSurfaceRelief(EvolvingBuilding building)
    {
        int halfWidth = building.Width / 2;
        int halfDepth = building.Depth / 2;
        int facadeTopY = building.BaseY + building.Height;
        int corniceY = facadeTopY + 1;
        int upperLintelY = Mathf.Min(facadeTopY, building.BaseY + 5);
        VoxelBlockType body = GetBuildingBodyType(building);
        VoxelBlockType accent = GetBuildingAccentType(building);
        VoxelBlockType roof = GetBuildingRoofType(building);
        VoxelBlockType light = GetBuildingLightType(building);
        int windowSpacing = GetBuildingWindowSpacing(building);

        for (int x = building.Center.x - halfWidth - 1; x <= building.Center.x + halfWidth + 1; x++)
        {
            SetBlock(new Vector3Int(x, corniceY, building.Center.y - halfDepth - 1), roof, false);
            SetBlock(new Vector3Int(x, corniceY, building.Center.y + halfDepth + 1), roof, false);
            if (Mathf.Abs(x - building.Center.x) % Mathf.Max(2, windowSpacing) == 0)
            {
                SetBlock(new Vector3Int(x, corniceY + 1, building.Center.y - halfDepth - 1), accent, false);
                SetBlock(new Vector3Int(x, corniceY + 1, building.Center.y + halfDepth + 1), accent, false);
            }
        }

        for (int z = building.Center.y - halfDepth - 1; z <= building.Center.y + halfDepth + 1; z++)
        {
            SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, corniceY, z), roof, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, corniceY, z), roof, false);
            if (Mathf.Abs(z - building.Center.y) % Mathf.Max(2, windowSpacing) == 0)
            {
                SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, corniceY + 1, z), accent, false);
                SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, corniceY + 1, z), accent, false);
            }
        }

        for (int y = building.BaseY + 2; y <= facadeTopY; y++)
        {
            if ((y - building.BaseY) % 3 != 0)
            {
                continue;
            }

            SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, y, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, y, building.Center.y + halfDepth), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, y, building.Center.y - halfDepth), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, y, building.Center.y + halfDepth), accent, false);
            SetBlock(new Vector3Int(building.Center.x - halfWidth, y, building.Center.y - halfDepth - 1), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, y, building.Center.y - halfDepth - 1), accent, false);
            SetBlock(new Vector3Int(building.Center.x - halfWidth, y, building.Center.y + halfDepth + 1), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth, y, building.Center.y + halfDepth + 1), accent, false);
        }

        for (int x = building.Center.x - halfWidth + 1; x <= building.Center.x + halfWidth - 1; x++)
        {
            if (Mathf.Abs(x - building.Center.x) % windowSpacing != 0)
            {
                continue;
            }

            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y - halfDepth - 1), accent, false);
            SetBlock(new Vector3Int(x, upperLintelY, building.Center.y - halfDepth - 1), roof, false);
            SetBlock(new Vector3Int(x, building.BaseY + 2, building.Center.y + halfDepth + 1), accent, false);
            SetBlock(new Vector3Int(x, upperLintelY, building.Center.y + halfDepth + 1), roof, false);
        }

        for (int z = building.Center.y - halfDepth + 1; z <= building.Center.y + halfDepth - 1; z++)
        {
            if (Mathf.Abs(z - building.Center.y) % windowSpacing != 0)
            {
                continue;
            }

            SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, building.BaseY + 2, z), accent, false);
            SetBlock(new Vector3Int(building.Center.x - halfWidth - 1, upperLintelY, z), roof, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, building.BaseY + 2, z), accent, false);
            SetBlock(new Vector3Int(building.Center.x + halfWidth + 1, upperLintelY, z), roof, false);
        }

        GetBuildingEntryData(building, out int doorX, out int doorZ, out Vector2Int outwardDirection);
        Vector2Int lateralDirection = GetLateralDirection(outwardDirection);
        for (int lateral = -2; lateral <= 2; lateral++)
        {
            Vector2Int awningColumn = new Vector2Int(doorX, doorZ) + lateralDirection * lateral + outwardDirection * 2;
            SetBlock(new Vector3Int(awningColumn.x, building.BaseY + 5, awningColumn.y), roof, false);
            if (Mathf.Abs(lateral) <= 1)
            {
                SetBlock(new Vector3Int(awningColumn.x, building.BaseY + 6, awningColumn.y), accent, false);
            }
        }

        Vector2Int lampColumn = new Vector2Int(doorX, doorZ) + outwardDirection * 3;
        SetBlock(new Vector3Int(lampColumn.x, building.BaseY + 3, lampColumn.y), body, false);
        SetBlock(new Vector3Int(lampColumn.x, building.BaseY + 4, lampColumn.y), light, false);
    }

    private bool TryRaiseTerrain(out string message)
    {
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = RandomSurfaceColumn(true, RemoteEvolutionMinRadius);
            if (!surfaceHeights.TryGetValue(center, out int baseHeight) || baseHeight >= MaxBuildHeight - 6)
            {
                continue;
            }

            int heightLimit = IsVolcanicWorld || IsFrozenWorld
                ? WaterLevel + 10
                : (IsHyperAridWorld ? WaterLevel + 8 : WaterLevel + 6);
            if (baseHeight > heightLimit)
            {
                continue;
            }

            int radius = random.Next(4, 8);
            int rise = IsVolcanicWorld || IsFrozenWorld
                ? random.Next(1, 3)
                : 1;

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

                    float normalized = 1f - distance / (radius + 0.35f);
                    int addHeight = Mathf.RoundToInt(Mathf.Pow(Mathf.Clamp01(normalized), 1.45f) * rise);
                    if (addHeight <= 0)
                    {
                        continue;
                    }

                    for (int layer = 1; layer <= addHeight; layer++)
                    {
                        int targetY = currentHeight + layer;
                        if (targetY > MaxBuildHeight)
                        {
                            break;
                        }

                        bool isTop = layer == addHeight;
                        VoxelBlockType type = isTop ? PickSurfaceType(column, targetY) : PickSubsurfaceType(targetY, currentHeight + addHeight);
                        SetBlock(new Vector3Int(column.x, targetY, column.y), type, isTop && CountsAsSurface(type));
                    }
                }
            }

            RegisterFeatureCreation("terrain", rise - 1, center, radius + 1);
            message = "演化：地表被重新拉平和推展，新的缓坡与宽台地出现了。";
            return true;
        }

        message = "演化：地形模块正在寻找下一片适合横向铺展的区域。";
        return false;
    }

    private bool TryGrowGrove(out string message)
    {
        if (!AllowsDenseForest)
        {
            if (!AllowsRareOasis)
            {
                message = "演化：当前世界不会继续长出成片树林。";
                return false;
            }

            for (int attempt = 0; attempt < 14; attempt++)
            {
                Vector2Int oasisCenter = RandomFlatColumn(true, RemoteEvolutionMinRadius, 4, 3);
                if (!TryCreateWaterGardenAt(oasisCenter, false, true))
                {
                    continue;
                }

                TryGrowTreeAt(oasisCenter, false);
                RegisterFeatureCreation("oasis", 0, oasisCenter, 5);
                message = "演化：干旱地表只在少数低地长出了一小片绿洲植被。";
                return true;
            }

            message = "演化：绿洲模块正在寻找下一片能保住水分的盆地。";
            return false;
        }

        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int center = RandomFertileColumn(true, RemoteEvolutionMinRadius);
            int grown = 0;
            int treeCount = random.Next(2, 5);

            for (int i = 0; i < treeCount; i++)
            {
                Vector2Int column = center + new Vector2Int(random.Next(-2, 3), random.Next(-2, 3));
                if (TryGrowTreeAt(column, evolutionStage >= 6))
                {
                    grown++;
                }
            }

            if (grown > 0)
            {
                SpreadMeadow(center, random.Next(2, 4));
                RegisterFeatureCreation("grove", Mathf.Clamp(treeCount - 2, 0, 2), center, 4);
                message = evolutionStage >= 6
                    ? "演化：树林不再只是扩张，而是在长出发光层和更丰富的植被层次。"
                    : "演化：一片新树林自己把空地补满了。";
                return true;
            }
        }

        message = "演化：林地系统正在筛选下一批树种。";
        return false;
    }

    private bool TrySpreadMeadow(out string message)
    {
        if (!AllowsMeadowGrowth)
        {
            if (AllowsRareOasis && TryCreateWaterGarden(out message))
            {
                message = "演化：极少量绿洲植被在远处聚拢成了一圈低矮的湿润边缘。";
                return true;
            }

            message = "演化：当前世界不会继续把地表推向大片草甸。";
            return false;
        }

        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int center = RandomFertileColumn(true, RemoteEvolutionMinRadius);
            int placed = SpreadMeadow(center, random.Next(2, 5));
            if (placed > 0)
            {
                RegisterFeatureCreation("meadow", Mathf.Clamp(placed / 5, 0, 2), center, 4);
                message = evolutionStage >= 8
                    ? "演化：花簇、苔层和光点把空地的细节密度继续提高了。"
                    : "演化：地表又长出了一批更细的花草层。";
                return true;
            }
        }

        message = "演化：草地系统正在等待新的可填充区域。";
        return false;
    }

    private bool TryBuildCrystalSpire(out string message)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int column = RandomSurfaceColumn(true, RemoteEvolutionMinRadius);
            if (CreateCrystalSpire(column, evolutionStage >= 5))
            {
                message = evolutionStage >= 5
                    ? "演化：一座更复杂的晶体脊柱加入了世界的高频细节。"
                    : "演化：一组晶体从岩层里刷新了地貌精度。";
                return true;
            }
        }

        message = "演化：晶体生成器正在扫描更适合出芽的岩层。";
        return false;
    }

    private bool TrySpawnFloatingIsland(out string message)
    {
        for (int attempt = 0; attempt < 14; attempt++)
        {
            Vector2Int center = RandomSurfaceColumn(true, RemoteEvolutionMinRadius);
            if (!surfaceHeights.TryGetValue(center, out int baseHeight))
            {
                continue;
            }

            int topY = baseHeight + random.Next(8, 12);
            if (topY > MaxBuildHeight)
            {
                continue;
            }

            int radius = random.Next(2, 4);
            for (int x = center.x - radius; x <= center.x + radius; x++)
            {
                for (int z = center.y - radius; z <= center.y + radius; z++)
                {
                    Vector2Int column = new Vector2Int(x, z);
                    if (!IsColumnInsideWorld(column))
                    {
                        continue;
                    }

                    float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                    if (distance > radius + 0.3f)
                    {
                        continue;
                    }

                    int thickness = Mathf.Clamp(Mathf.RoundToInt((radius + 0.3f - distance) * 1.8f), 1, 3);
                    for (int depth = thickness; depth >= 1; depth--)
                    {
                        int targetY = topY - depth;
                        VoxelBlockType type = depth == 1 ? VoxelBlockType.Dirt : VoxelBlockType.Stone;
                        SetBlock(new Vector3Int(x, targetY, z), type, false);
                    }

                    VoxelBlockType surfaceType = random.NextDouble() > 0.35 ? VoxelBlockType.Moss : VoxelBlockType.Grass;
                    SetBlock(new Vector3Int(x, topY, z), surfaceType, true);

                    if (distance > radius - 0.7f && random.NextDouble() > 0.66)
                    {
                        int hangingLength = random.Next(1, 3);
                        for (int j = 1; j <= hangingLength; j++)
                        {
                            SetBlock(new Vector3Int(x, topY - thickness - j, z), VoxelBlockType.Leaves, false);
                        }
                    }
                }
            }

            TryGrowTreeAt(center, true);
            RegisterFeatureCreation("floating-island", Mathf.Clamp(radius - 2, 0, 2), center, radius + 3);
            SpawnWispCluster(GridToWorldPosition(center.x, topY + 2.6f, center.y), random.Next(3, 6));
            message = "演化：高空层被激活，一座浮空岛被持久地写进了世界。";
            return true;
        }

        message = "演化：高空模块正在等待下一次浮空地块收敛。";
        return false;
    }

    private int SpreadMeadow(Vector2Int center, int radius)
    {
        if (IsColumnInPlayerQuietZone(center, radius + 1f) || IsColumnInTraversalReserve(center, radius))
        {
            return 0;
        }

        int placed = 0;

        for (int x = center.x - radius; x <= center.x + radius; x++)
        {
            for (int z = center.y - radius; z <= center.y + radius; z++)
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

                if (IsColumnInTraversalReserve(column))
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(center.x, center.y), new Vector2(x, z));
                if (distance > radius + 0.2f)
                {
                    continue;
                }

                Vector3Int groundPosition = new Vector3Int(x, surfaceY, z);
                if (!blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock))
                {
                    continue;
                }

                if (!IsFertileSurface(groundBlock.Type))
                {
                    continue;
                }

                if (random.NextDouble() > 0.65)
                {
                    SetBlock(groundPosition, VoxelBlockType.Moss, true);
                }

                Vector3Int flowerPosition = new Vector3Int(x, surfaceY + 1, z);
                if (!blocks.ContainsKey(flowerPosition) && random.NextDouble() > 0.35)
                {
                    SetBlock(flowerPosition, VoxelBlockType.Bloom, false);
                    placed++;
                }
            }
        }

        return placed;
    }

    private bool TryGrowTreeAt(Vector2Int column, bool evolved)
    {
        if (!surfaceHeights.TryGetValue(column, out int surfaceY) || IsColumnInPlayerQuietZone(column, 1f) || IsColumnInTraversalReserve(column, 2f))
        {
            return false;
        }

        Vector3Int groundPosition = new Vector3Int(column.x, surfaceY, column.y);
        if (!blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock) || !IsFertileSurface(groundBlock.Type))
        {
            return false;
        }

        if (HasNearbyTreeMass(column, evolved ? 5 : 4))
        {
            return false;
        }

        int precisionTier = GetGlobalObjectPrecisionTier(evolved);
        FloraConceptProfile floraConcept = GetFloraConceptProfile(evolved);
        int trunkHeight = random.Next(floraConcept.TrunkMin, floraConcept.TrunkMax + 1);
        for (int y = 1; y <= trunkHeight + 2; y++)
        {
            Vector3Int checkPosition = new Vector3Int(column.x, surfaceY + y, column.y);
            if (blocks.TryGetValue(checkPosition, out VoxelBlock existing) && existing.IsSolid)
            {
                return false;
            }
        }

        for (int y = 1; y <= trunkHeight; y++)
        {
            SetBlock(new Vector3Int(column.x, surfaceY + y, column.y), VoxelBlockType.Wood, false);
        }

        int canopyRadius = floraConcept.CanopyRadius;
        int canopyY = surfaceY + trunkHeight;
        if (floraConcept.Kind == FloraConceptKind.Palm)
        {
            int frondY = canopyY + 1;
            SetBlock(new Vector3Int(column.x, frondY + 1, column.y), VoxelBlockType.Leaves, false);
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                Vector2Int offset = CardinalOffsets[i];
                int frondLength = canopyRadius + 1;
                for (int step = 1; step <= frondLength; step++)
                {
                    int y = frondY + (step == 1 ? 1 : (step == frondLength ? 0 : 1));
                    Vector2Int frond = column + offset * step;
                    SetBlock(new Vector3Int(frond.x, y, frond.y), VoxelBlockType.Leaves, false);
                }
            }

            if (precisionTier >= 3)
            {
                Vector2Int[] diagonalOffsets =
                {
                    new Vector2Int(1, 1),
                    new Vector2Int(1, -1),
                    new Vector2Int(-1, 1),
                    new Vector2Int(-1, -1)
                };
                for (int i = 0; i < diagonalOffsets.Length; i++)
                {
                    Vector2Int diagonal = column + diagonalOffsets[i] * 2;
                    SetBlock(new Vector3Int(diagonal.x, frondY, diagonal.y), VoxelBlockType.Leaves, false);
                }
            }
        }
        else if (floraConcept.Kind == FloraConceptKind.Conifer)
        {
            for (int layer = 0; layer <= floraConcept.CanopyVerticalRadius + 2; layer++)
            {
                int layerRadius = Mathf.Max(1, canopyRadius - Mathf.FloorToInt(layer * 0.6f));
                int layerY = canopyY + 1 - layer;
                StampRoundedFoliageCluster(column, layerY, layerRadius, 1, VoxelBlockType.Leaves, false, VoxelBlockType.Bloom);
            }

            SetBlock(new Vector3Int(column.x, canopyY + 2, column.y), VoxelBlockType.Leaves, false);
        }
        else if (floraConcept.Kind == FloraConceptKind.Shrub)
        {
            StampRoundedFoliageCluster(column, canopyY, canopyRadius + 1, floraConcept.CanopyVerticalRadius, VoxelBlockType.Leaves, precisionTier >= 3, VoxelBlockType.Bloom);
            if (precisionTier >= 3)
            {
                for (int i = 0; i < CardinalOffsets.Length; i++)
                {
                    Vector2Int offset = CardinalOffsets[i];
                    SetBlock(new Vector3Int(column.x + offset.x, canopyY - 1, column.y + offset.y), VoxelBlockType.Wood, false);
                }
            }
        }
        else
        {
            StampRoundedFoliageCluster(column, canopyY + (precisionTier >= 2 ? 1 : 0), canopyRadius, floraConcept.CanopyVerticalRadius, VoxelBlockType.Leaves, evolved, VoxelBlockType.Bloom);

            if (floraConcept.HasSideBranches && precisionTier >= 2)
            {
                int branchHeight = canopyY - 1;
                for (int i = 0; i < CardinalOffsets.Length; i++)
                {
                    Vector2Int offset = CardinalOffsets[i];
                    if (random.NextDouble() <= (precisionTier >= 3 ? 0.2 : 0.38))
                    {
                        continue;
                    }

                    int branchLength = precisionTier >= 3 ? 2 : 1;
                    Vector2Int branchEnd = column;
                    for (int step = 1; step <= branchLength; step++)
                    {
                        branchEnd = column + offset * step;
                        SetBlock(new Vector3Int(branchEnd.x, branchHeight + (step > 1 ? 1 : 0), branchEnd.y), VoxelBlockType.Wood, false);
                    }

                    StampRoundedFoliageCluster(branchEnd, branchHeight + 1, 1 + (precisionTier >= 3 ? 1 : 0), 1, VoxelBlockType.Leaves, precisionTier >= 3 && random.NextDouble() > 0.45, VoxelBlockType.Bloom);
                }
            }
        }

        if (precisionTier >= 4)
        {
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                Vector2Int root = column + CardinalOffsets[i];
                SetBlock(new Vector3Int(root.x, surfaceY + 1, root.y), VoxelBlockType.Wood, false);
            }

            Vector2Int[] diagonalOffsets =
            {
                new Vector2Int(1, 1),
                new Vector2Int(1, -1),
                new Vector2Int(-1, 1),
                new Vector2Int(-1, -1)
            };

            int diagonalBranchY = canopyY;
            for (int i = 0; i < diagonalOffsets.Length; i++)
            {
                if (random.NextDouble() <= 0.38)
                {
                    continue;
                }

                Vector2Int diagonal = diagonalOffsets[i];
                Vector2Int branchMid = column + diagonal;
                Vector2Int branchTip = column + diagonal * 2;
                SetBlock(new Vector3Int(branchMid.x, diagonalBranchY, branchMid.y), VoxelBlockType.Wood, false);
                SetBlock(new Vector3Int(branchTip.x, diagonalBranchY + 1, branchTip.y), VoxelBlockType.Wood, false);
                StampRoundedFoliageCluster(branchTip, diagonalBranchY + 2, 2, 1, VoxelBlockType.Leaves, random.NextDouble() > 0.52, VoxelBlockType.Bloom);
            }
        }

        if (evolved && random.NextDouble() > 0.45)
        {
            SetBlock(new Vector3Int(column.x, canopyY + 3, column.y), VoxelBlockType.Bloom, false);
        }

        return true;
    }

    private bool HasNearbyTreeMass(Vector2Int center, int radius)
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

                for (int y = surfaceY + 1; y <= Mathf.Min(MaxBuildHeight, surfaceY + 10); y++)
                {
                    if (!blocks.TryGetValue(new Vector3Int(column.x, y, column.y), out VoxelBlock block))
                    {
                        continue;
                    }

                    if (block.Type == VoxelBlockType.Wood || block.Type == VoxelBlockType.Leaves)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private bool CreateCrystalSpire(Vector2Int column, bool evolved)
    {
        if (!surfaceHeights.TryGetValue(column, out int surfaceY) ||
            IsColumnInPlayerQuietZone(column, 2f) ||
            IsFeatureTooCloseToFamily(column, "crystal", 9f))
        {
            return false;
        }

        Vector3Int groundPosition = new Vector3Int(column.x, surfaceY, column.y);
        if (!blocks.TryGetValue(groundPosition, out VoxelBlock groundBlock) || groundBlock.Type == VoxelBlockType.Water)
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("crystal", 3, column.x * 37 + column.y * 13);
        int height = evolved ? random.Next(6, 10) : random.Next(4, 7);
        for (int y = 1; y <= height; y++)
        {
            SetBlock(new Vector3Int(column.x, surfaceY + y, column.y), VoxelBlockType.Crystal, false);
        }

        foreach (Vector2Int offset in CardinalOffsets)
        {
            if (random.NextDouble() > 0.45)
            {
                SetBlock(new Vector3Int(column.x + offset.x, surfaceY + 1, column.y + offset.y), VoxelBlockType.Crystal, false);
            }
        }

        if (variant == 1)
        {
            for (int y = surfaceY + 2; y <= surfaceY + height - 1; y += 2)
            {
                SetBlock(new Vector3Int(column.x + 1, y, column.y), VoxelBlockType.Crystal, false);
                SetBlock(new Vector3Int(column.x - 1, y - 1, column.y), VoxelBlockType.Crystal, false);
            }
        }
        else if (variant == 2)
        {
            foreach (Vector2Int offset in CardinalOffsets)
            {
                SetBlock(new Vector3Int(column.x + offset.x * 2, surfaceY + 2, column.y + offset.y * 2), VoxelBlockType.Crystal, false);
            }
        }

        if (evolved)
        {
            SetBlock(new Vector3Int(column.x, surfaceY + height + 1, column.y), VoxelBlockType.Glowstone, false);
        }

        RegisterFeatureCreation("crystal", variant, column, 5);
        SpawnWispCluster(GridToWorldPosition(column.x, surfaceY + height + 1.6f, column.y), evolved ? 2 : 1);
        return true;
    }
}
