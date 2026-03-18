using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private void SeedInitialSemanticSceneDetails()
    {
        float densityScale = Mathf.Lerp(0.74f, 1f, TraversalFriendlyDensityScale);
        int ecologyPasses = Mathf.Clamp(Mathf.RoundToInt((1f + PropDensity * 3f + SucculentDensity * 2f) * densityScale), 1, 4);
        int mobilityPasses = SupportsRoadVehicles ? Mathf.Clamp(Mathf.RoundToInt((SettlementDensity * 3f + VehicleDensity * 2f) * densityScale), 0, 2) : 0;
        int iconPasses = Mathf.Clamp(Mathf.RoundToInt((Monumentality * 2f + ClassicalBias * 2f) * 0.72f), 0, 2);

        for (int i = 0; i < ecologyPasses; i++)
        {
            TryCreateAdaptiveEcologyProp(out _);
        }

        for (int i = 0; i < mobilityPasses; i++)
        {
            TryCreateSemanticMobilityProp(out _);
        }

        for (int i = 0; i < iconPasses; i++)
        {
            TryCreateSemanticIconicProp(out _);
        }
    }

    private void PopulateExpansionSemanticDetails(int innerExclusiveRadius, int outerInclusiveRadius)
    {
        float densityScale = Mathf.Lerp(0.72f, 1f, TraversalFriendlyDensityScale);
        int ecologyPasses = Mathf.Clamp(1 + Mathf.RoundToInt((PropDensity * 2.5f + SucculentDensity * 1.5f) * densityScale), 1, 3);
        int mobilityPasses = SupportsRoadVehicles ? Mathf.Clamp(Mathf.RoundToInt((SettlementDensity * 2f + VehicleDensity * 2f) * densityScale), 0, 2) : 0;
        int iconPasses = Mathf.Clamp(Mathf.RoundToInt((Monumentality * 1.6f + ClassicalBias * 1.8f) * 0.72f), 0, 2);

        for (int i = 0; i < ecologyPasses; i++)
        {
            Vector2Int center = RandomExpansionSurfaceColumn(innerExclusiveRadius, outerInclusiveRadius, true, RemoteEvolutionMinRadius);
            TryCreateAdaptiveEcologyPropAt(center, true);
        }

        for (int i = 0; i < mobilityPasses; i++)
        {
            TryCreateSemanticMobilityProp(out _);
        }

        for (int i = 0; i < iconPasses; i++)
        {
            Vector2Int center = RandomExpansionFlatColumn(innerExclusiveRadius, outerInclusiveRadius, 3, 3, true, RemoteEvolutionMinRadius);
            TryCreateSemanticIconicPropAt(center, true);
        }
    }

    private bool TryApplySemanticContentEvolution(out string message)
    {
        message = "演化：场景语义层正在组织新的生态、交通和文明细节。";
        if (sessionState != WorldSessionState.InWorld || random.NextDouble() > 0.42)
        {
            return false;
        }

        if (ShouldThrottleSceneryGrowth(0.88f))
        {
            message = "演化：语义层暂时减少新增物件，把预算优先让给可步行空间和现有场景抛光。";
            return false;
        }

        float ecologyWeight = GetFeatureNoveltyWeight("semantic-flora", 4) * (0.14f + PropDensity * 0.6f + SucculentDensity * 0.5f + VegetationDensity * 0.22f);
        float mobilityWeight = SupportsRoadVehicles
            ? GetFeatureNoveltyWeight("semantic-mobility", 3) * (0.08f + SettlementDensity * 0.45f + VehicleDensity * 0.9f + PathBias * 0.18f)
            : 0f;
        float iconicWeight = GetFeatureNoveltyWeight("semantic-iconic", 4) * (0.1f + Monumentality * 0.48f + ClassicalBias * 0.52f + RuinBias * 0.18f);
        float total = ecologyWeight + mobilityWeight + iconicWeight;
        if (total <= 0.001f)
        {
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= ecologyWeight) <= 0f)
        {
            return TryCreateAdaptiveEcologyProp(out message);
        }

        if ((roll -= mobilityWeight) <= 0f)
        {
            return TryCreateSemanticMobilityProp(out message);
        }

        return TryCreateSemanticIconicProp(out message);
    }

    private bool TryCreateAdaptiveEcologyProp(out string message)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int center = currentWorldRadius > WorldRadius + 4
                ? RandomExpansionSurfaceColumn(Mathf.Max(6, currentWorldRadius - 14), currentWorldRadius, true, RemoteEvolutionMinRadius)
                : RandomSurfaceColumn(true, RemoteEvolutionMinRadius);
            if (!TryCreateAdaptiveEcologyPropAt(center, evolutionStage >= 7))
            {
                continue;
            }

            message = SupportsSucculentFlora
                ? "演化：环境语义层补进了更贴合气候的耐旱植物群。"
                : (FloraTheme == "reed-marsh"
                    ? "演化：水边长出了更接近真实湿地的芦苇和浅滩植被。"
                    : "演化：场景补进了更贴近主题的生态小物与地表植被。");
            return true;
        }

        message = "演化：生态语义模块正在寻找下一片适合长出细节植被的地表。";
        return false;
    }

    private bool TryCreateAdaptiveEcologyPropAt(Vector2Int center, bool evolved)
    {
        if (OpenAssetSuggestsSucculentFlora())
        {
            return TryCreateSucculentClusterAt(center, true);
        }

        if (OpenAssetSuggestsWetlandFlora())
        {
            return TryCreateReedClusterAt(center, true);
        }

        if (OpenAssetSuggestsUrbanPlanter())
        {
            return TryCreateStreetPlanterAt(center, true);
        }

        if (SupportsSucculentFlora)
        {
            return TryCreateSucculentClusterAt(center, evolved);
        }

        if (FloraTheme == "reed-marsh")
        {
            return TryCreateReedClusterAt(center, evolved);
        }

        if (IsUrbanWorld || SettlementDensity > 0.5f)
        {
            return TryCreateStreetPlanterAt(center, evolved);
        }

        return TryCreateShrubPatchAt(center, evolved);
    }

    private bool TryCreateSucculentClusterAt(Vector2Int center, bool evolved)
    {
        if (!surfaceHeights.TryGetValue(center, out int baseY) ||
            baseY <= WaterLevel ||
            IsColumnInTraversalReserve(center, 4f) ||
            IsColumnInPlayerQuietZone(center, 4f) ||
            IsFeatureTooCloseToFamily(center, "semantic-flora", 8f))
        {
            return false;
        }

        Vector3Int basePosition = new Vector3Int(center.x, baseY, center.y);
        if (!blocks.TryGetValue(basePosition, out VoxelBlock groundBlock) ||
            (groundBlock.Type != VoxelBlockType.Sand && groundBlock.Type != VoxelBlockType.Stone && groundBlock.Type != VoxelBlockType.Path && groundBlock.Type != VoxelBlockType.Moss))
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-flora", 4, center.x * 53 + center.y * 19);
        int precisionTier = GetGlobalObjectPrecisionTier(evolved);
        int plantCount = evolved ? random.Next(3, 6) : random.Next(2, 4);
        int placed = 0;

        for (int i = 0; i < plantCount; i++)
        {
            Vector2Int column = center + new Vector2Int(random.Next(-2, 3), random.Next(-2, 3));
            if (!surfaceHeights.TryGetValue(column, out int surfaceY) || surfaceY <= WaterLevel)
            {
                continue;
            }

            int height = random.Next(evolved ? 4 : 3, evolved ? 8 : 6) + Mathf.Max(0, precisionTier - 2);
            VoxelBlockType body = random.NextDouble() > 0.48 ? VoxelBlockType.Moss : VoxelBlockType.Leaves;
            BuildSucculentPlant(column, surfaceY, height, body, variant, precisionTier);

            if (random.NextDouble() > 0.5)
            {
                SetBlock(new Vector3Int(column.x, surfaceY, column.y), VoxelBlockType.Sand, true);
                if (precisionTier >= 2)
                {
                    foreach (Vector2Int offset in CardinalOffsets)
                    {
                        SetBlock(new Vector3Int(column.x + offset.x, surfaceY, column.y + offset.y), VoxelBlockType.Sand, true);
                    }
                }
            }

            placed++;
        }

        if (placed == 0)
        {
            return false;
        }

        RegisterFeatureCreation("semantic-flora", variant, center, 4);
        return true;
    }

    private void BuildSucculentPlant(Vector2Int column, int surfaceY, int height, VoxelBlockType body, int variant, int precisionTier)
    {
        Vector2Int ribAxis = variant % 2 == 0 ? Vector2Int.right : Vector2Int.up;
        Vector2Int secondaryAxis = new Vector2Int(-ribAxis.y, ribAxis.x);
        for (int y = 1; y <= height; y++)
        {
            SetBlock(new Vector3Int(column.x, surfaceY + y, column.y), body, false);
            if (precisionTier >= 2 && y > 1 && y < height)
            {
                SetBlock(new Vector3Int(column.x + ribAxis.x, surfaceY + y, column.y + ribAxis.y), body, false);
                SetBlock(new Vector3Int(column.x - ribAxis.x, surfaceY + y, column.y - ribAxis.y), body, false);
            }

            if (precisionTier >= 3 && y > 2 && y < height - 1 && y % 2 == 0)
            {
                SetBlock(new Vector3Int(column.x + secondaryAxis.x, surfaceY + y, column.y + secondaryAxis.y), body, false);
                SetBlock(new Vector3Int(column.x - secondaryAxis.x, surfaceY + y, column.y - secondaryAxis.y), body, false);
            }
        }

        if (variant != 1)
        {
            Vector2Int armDirection = variant == 3 ? secondaryAxis : ribAxis;
            int armY = surfaceY + Mathf.Clamp(height - 2, 2, height);
            SetBlock(new Vector3Int(column.x + armDirection.x, armY, column.y + armDirection.y), body, false);
            SetBlock(new Vector3Int(column.x + armDirection.x, armY + 1, column.y + armDirection.y), body, false);
            if (precisionTier >= 2)
            {
                SetBlock(new Vector3Int(column.x + armDirection.x * 2, armY + 1, column.y + armDirection.y * 2), body, false);
            }
        }

        if (variant >= 2)
        {
            Vector2Int armDirection = variant == 3 ? -secondaryAxis : -ribAxis;
            int armY = surfaceY + Mathf.Clamp(height - 3, 2, height - 1);
            SetBlock(new Vector3Int(column.x + armDirection.x, armY, column.y + armDirection.y), body, false);
            if (height >= 5)
            {
                SetBlock(new Vector3Int(column.x + armDirection.x, armY + 1, column.y + armDirection.y), body, false);
            }
        }

        if (precisionTier >= 4)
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
                Vector2Int diagonal = diagonalOffsets[i];
                if (random.NextDouble() > 0.55)
                {
                    SetBlock(new Vector3Int(column.x + diagonal.x, surfaceY + height - 1, column.y + diagonal.y), body, false);
                }
            }
        }

        SetBlock(new Vector3Int(column.x, surfaceY + height + 1, column.y), random.NextDouble() > 0.58 ? VoxelBlockType.Bloom : body, false);
        if (precisionTier >= 2)
        {
            foreach (Vector2Int offset in CardinalOffsets)
            {
                if (random.NextDouble() > 0.45)
                {
                    SetBlock(new Vector3Int(column.x + offset.x, surfaceY + height, column.y + offset.y), body, false);
                }
            }
        }
    }

    private bool TryCreateReedClusterAt(Vector2Int center, bool evolved)
    {
        if (!surfaceHeights.TryGetValue(center, out int baseY) ||
            baseY <= WaterLevel ||
            !HasAdjacentSurfaceType(center, VoxelBlockType.Water, 2) ||
            IsColumnInTraversalReserve(center, 4f) ||
            IsColumnInPlayerQuietZone(center, 4f) ||
            IsFeatureTooCloseToFamily(center, "semantic-flora", 8f))
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-flora", 4, center.x * 61 + center.y * 17);
        int tuftCount = evolved ? random.Next(5, 10) : random.Next(4, 7);
        int placed = 0;

        for (int i = 0; i < tuftCount; i++)
        {
            Vector2Int column = center + new Vector2Int(random.Next(-2, 3), random.Next(-2, 3));
            if (!surfaceHeights.TryGetValue(column, out int surfaceY) || surfaceY <= WaterLevel)
            {
                continue;
            }

            int height = random.Next(2, evolved ? 6 : 5);
            for (int y = 1; y <= height; y++)
            {
                SetBlock(new Vector3Int(column.x, surfaceY + y, column.y), VoxelBlockType.Wood, false);
            }

            SetBlock(new Vector3Int(column.x, surfaceY + height + 1, column.y), random.NextDouble() > 0.4 ? VoxelBlockType.Leaves : VoxelBlockType.Bloom, false);
            if (variant >= 2 && random.NextDouble() > 0.5)
            {
                SetBlock(new Vector3Int(column.x + 1, surfaceY + height, column.y), VoxelBlockType.Leaves, false);
            }

            SetBlock(new Vector3Int(column.x, surfaceY, column.y), VoxelBlockType.Moss, true);
            placed++;
        }

        if (placed == 0)
        {
            return false;
        }

        RegisterFeatureCreation("semantic-flora", variant, center, 4);
        return true;
    }

    private bool TryCreateStreetPlanterAt(Vector2Int center, bool evolved)
    {
        if (!TryFindRoadAnchor(true, out Vector2Int roadCenter, out _, out _, out int roadY) ||
            IsColumnInTraversalReserve(roadCenter, 4f) ||
            IsFeatureTooCloseToFamily(roadCenter, "semantic-flora", 7f))
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-flora", 4, roadCenter.x * 29 + roadCenter.y * 71);
        int precisionTier = GetGlobalObjectPrecisionTier(evolved);
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                Vector2Int column = new Vector2Int(roadCenter.x + dx, roadCenter.y + dz);
                ClearColumnRange(column, roadY + 1, roadY + 5);
                SetBlock(new Vector3Int(column.x, roadY, column.y), Mathf.Abs(dx) == 1 || Mathf.Abs(dz) == 1 ? VoxelBlockType.Brick : VoxelBlockType.Moss, true);
                if (precisionTier >= 2 && (Mathf.Abs(dx) == 1 || Mathf.Abs(dz) == 1))
                {
                    SetBlock(new Vector3Int(column.x, roadY + 1, column.y), VoxelBlockType.Brick, false);
                }
            }
        }

        int trunkHeight = (evolved ? 3 : 2) + Mathf.Max(0, precisionTier - 2);
        for (int y = 1; y <= trunkHeight; y++)
        {
            SetBlock(new Vector3Int(roadCenter.x, roadY + y + (precisionTier >= 2 ? 1 : 0), roadCenter.y), VoxelBlockType.Wood, false);
        }

        StampRoundedFoliageCluster(
            roadCenter,
            roadY + trunkHeight + 2,
            precisionTier >= 3 ? 2 : 1,
            1,
            VoxelBlockType.Leaves,
            variant >= 2 || precisionTier >= 2,
            VoxelBlockType.Bloom);

        RegisterFeatureCreation("semantic-flora", variant, roadCenter, 3);
        return true;
    }

    private bool TryCreateShrubPatchAt(Vector2Int center, bool evolved)
    {
        if (!surfaceHeights.TryGetValue(center, out int baseY) ||
            baseY <= WaterLevel ||
            IsColumnInTraversalReserve(center, 4f) ||
            IsColumnInPlayerQuietZone(center, 4f) ||
            IsFeatureTooCloseToFamily(center, "semantic-flora", 7f))
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-flora", 4, center.x * 47 + center.y * 13);
        int precisionTier = GetGlobalObjectPrecisionTier(evolved);
        int shrubs = evolved ? random.Next(4, 7) : random.Next(3, 5);
        int placed = 0;

        for (int i = 0; i < shrubs; i++)
        {
            Vector2Int column = center + new Vector2Int(random.Next(-2, 3), random.Next(-2, 3));
            if (!surfaceHeights.TryGetValue(column, out int surfaceY) || surfaceY <= WaterLevel)
            {
                continue;
            }

            SetBlock(new Vector3Int(column.x, surfaceY, column.y), random.NextDouble() > 0.45 ? VoxelBlockType.Moss : VoxelBlockType.Grass, true);
            if (precisionTier >= 2)
            {
                SetBlock(new Vector3Int(column.x, surfaceY + 1, column.y), VoxelBlockType.Wood, false);
            }

            StampRoundedFoliageCluster(
                column,
                surfaceY + (precisionTier >= 2 ? 2 : 1),
                precisionTier >= 3 ? 2 : 1,
                1,
                VoxelBlockType.Leaves,
                variant >= 2 && random.NextDouble() > 0.4,
                VoxelBlockType.Bloom);

            placed++;
        }

        if (placed == 0)
        {
            return false;
        }

        RegisterFeatureCreation("semantic-flora", variant, center, 4);
        return true;
    }

    private bool TryCreateSemanticMobilityProp(out string message)
    {
        if (!SupportsRoadVehicles)
        {
            message = "演化：当前世界的交通语义更偏步行和地标，不会主动长出路面载具。";
            return false;
        }

        for (int attempt = 0; attempt < 18; attempt++)
        {
            if (!TryFindRoadAnchor(true, out Vector2Int roadCenter, out Vector2Int forward, out Vector2Int side, out int roadY))
            {
                continue;
            }

            if (!TryCreateSemanticMobilityPropAt(roadCenter, forward, side, roadY, evolutionStage >= 8))
            {
                continue;
            }

            message = MobilityTheme == "automotive"
                ? "演化：道路系统开始出现更贴近现代城市语义的车辆与停靠点。"
                : "演化：道路旁出现了更符合世界主题的运输道具。";
            return true;
        }

        message = "演化：交通语义模块正在寻找下一条足够平整的道路。";
        return false;
    }

    private bool TryCreateSemanticMobilityPropAt(Vector2Int center, Vector2Int forward, Vector2Int side, int roadY, bool evolved)
    {
        if (IsColumnInTraversalReserve(center, 4f) || IsColumnInPlayerQuietZone(center, 4f) || IsFeatureTooCloseToFamily(center, "semantic-mobility", 8f))
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-mobility", 3, center.x * 83 + center.y * 11);
        int precisionTier = GetGlobalObjectPrecisionTier(evolved);
        bool automotive = OpenAssetSuggestsAutomotiveVehicle() || ((MobilityTheme == "automotive" || VehicleDensity > 0.38f) && !OpenAssetSuggestsCartVehicle());
        MobilityConceptProfile mobilityConcept = GetMobilityConceptProfile(automotive);
        VoxelBlockType wheel = VoxelBlockType.Basalt;
        VoxelBlockType body = automotive
            ? (HasOpenAssetToken("metal", "industrial") ? VoxelBlockType.Slate : (PrefersClassicalSculpture ? VoxelBlockType.Marble : (CivilizationTheme == "urban" ? VoxelBlockType.Slate : VoxelBlockType.Brick)))
            : (CivilizationTheme == "maritime" ? VoxelBlockType.Wood : VoxelBlockType.Brick);
        VoxelBlockType trim = automotive ? VoxelBlockType.Glowstone : VoxelBlockType.Wood;
        int halfLength = mobilityConcept.HalfLength;
        int halfWidth = mobilityConcept.HalfWidth;

        for (int length = -halfLength; length <= halfLength; length++)
        {
            for (int width = -halfWidth; width <= halfWidth; width++)
            {
                Vector2Int column = center + forward * length + side * width;
                ClearColumnRange(column, roadY + 1, roadY + 5);
            }
        }

        Vector2Int frontLeft = center + forward * halfLength + side * halfWidth;
        Vector2Int frontRight = center + forward * halfLength - side * halfWidth;
        Vector2Int backLeft = center - forward * halfLength + side * halfWidth;
        Vector2Int backRight = center - forward * halfLength - side * halfWidth;
        SetBlock(new Vector3Int(frontLeft.x, roadY + 1, frontLeft.y), wheel, false);
        SetBlock(new Vector3Int(frontRight.x, roadY + 1, frontRight.y), wheel, false);
        SetBlock(new Vector3Int(backLeft.x, roadY + 1, backLeft.y), wheel, false);
        SetBlock(new Vector3Int(backRight.x, roadY + 1, backRight.y), wheel, false);

        for (int length = -halfLength; length <= halfLength; length++)
        {
            for (int width = -halfWidth; width <= halfWidth; width++)
            {
                Vector2Int column = center + forward * length + side * width;
                SetBlock(new Vector3Int(column.x, roadY + 2, column.y), body, false);
                if (automotive && Mathf.Abs(length) < halfLength)
                {
                    SetBlock(new Vector3Int(column.x, roadY + 3, column.y), body, false);
                }
            }
        }

        if (automotive)
        {
            SetBlock(new Vector3Int(frontLeft.x, roadY + 2, frontLeft.y), trim, false);
            SetBlock(new Vector3Int(frontRight.x, roadY + 2, frontRight.y), trim, false);
            if (evolved || variant >= 1 || precisionTier >= 2)
            {
                for (int length = -1; length <= 1; length++)
                {
                    Vector2Int roofCenter = center + forward * length;
                    SetBlock(new Vector3Int(roofCenter.x, roadY + 4, roofCenter.y), body, false);
                    SetBlock(new Vector3Int(roofCenter.x + side.x, roadY + 4, roofCenter.y + side.y), body, false);
                    SetBlock(new Vector3Int(roofCenter.x - side.x, roadY + 4, roofCenter.y - side.y), body, false);
                }
            }

            if (precisionTier >= 2)
            {
                Vector2Int hood = center + forward;
                SetBlock(new Vector3Int(hood.x, roadY + 4, hood.y), trim, false);
                SetBlock(new Vector3Int(hood.x + side.x, roadY + 4, hood.y + side.y), trim, false);
                SetBlock(new Vector3Int(hood.x - side.x, roadY + 4, hood.y - side.y), trim, false);
                Vector2Int rear = center - forward;
                SetBlock(new Vector3Int(rear.x, roadY + 4, rear.y), body, false);
            }

            if (precisionTier >= 3)
            {
                SetBlock(new Vector3Int(frontLeft.x, roadY + 3, frontLeft.y), trim, false);
                SetBlock(new Vector3Int(frontRight.x, roadY + 3, frontRight.y), trim, false);
                SetBlock(new Vector3Int(backLeft.x, roadY + 3, backLeft.y), trim, false);
                SetBlock(new Vector3Int(backRight.x, roadY + 3, backRight.y), trim, false);
            }

            if (precisionTier >= 4)
            {
                Vector2Int windshield = center + forward;
                Vector2Int rearWindow = center - forward;
                SetBlock(new Vector3Int(windshield.x + side.x, roadY + 5, windshield.y + side.y), trim, false);
                SetBlock(new Vector3Int(windshield.x - side.x, roadY + 5, windshield.y - side.y), trim, false);
                SetBlock(new Vector3Int(rearWindow.x + side.x, roadY + 5, rearWindow.y + side.y), trim, false);
                SetBlock(new Vector3Int(rearWindow.x - side.x, roadY + 5, rearWindow.y - side.y), trim, false);
                SetBlock(new Vector3Int(center.x + side.x * 2, roadY + 3, center.y + side.y * 2), wheel, false);
                SetBlock(new Vector3Int(center.x - side.x * 2, roadY + 3, center.y - side.y * 2), wheel, false);
            }

            if (mobilityConcept.Kind == MobilityConceptKind.Cargo || mobilityConcept.HasCargoBox)
            {
                for (int length = -halfLength; length <= 0; length++)
                {
                    for (int width = -halfWidth; width <= halfWidth; width++)
                    {
                        Vector2Int cargoColumn = center + forward * length + side * width;
                        SetBlock(new Vector3Int(cargoColumn.x, roadY + 4, cargoColumn.y), body, false);
                        if (precisionTier >= 2)
                        {
                            SetBlock(new Vector3Int(cargoColumn.x, roadY + 5, cargoColumn.y), body, false);
                        }
                    }
                }
            }
            else if (mobilityConcept.HasCargoBed)
            {
                for (int length = -halfLength; length <= -1; length++)
                {
                    for (int width = -halfWidth; width <= halfWidth; width++)
                    {
                        Vector2Int bedColumn = center + forward * length + side * width;
                        SetBlock(new Vector3Int(bedColumn.x, roadY + 3, bedColumn.y), body, false);
                        if (Mathf.Abs(width) == halfWidth)
                        {
                            SetBlock(new Vector3Int(bedColumn.x, roadY + 4, bedColumn.y), trim, false);
                        }
                    }
                }
            }
            else
            {
                SetBlock(new Vector3Int(center.x - forward.x * halfLength, roadY + 4, center.y - forward.y * halfLength), body, false);
            }

            if (mobilityConcept.HasRoofRack && precisionTier >= 2)
            {
                for (int length = -1; length <= 1; length++)
                {
                    Vector2Int rackColumn = center + forward * length;
                    SetBlock(new Vector3Int(rackColumn.x + side.x, roadY + 5, rackColumn.y + side.y), trim, false);
                    SetBlock(new Vector3Int(rackColumn.x - side.x, roadY + 5, rackColumn.y - side.y), trim, false);
                }
            }
        }
        else
        {
            for (int length = -1; length <= 1; length++)
            {
                for (int width = -1; width <= 1; width++)
                {
                    Vector2Int column = center + forward * length + side * width;
                    if (Mathf.Abs(length) == 1 || Mathf.Abs(width) == 1)
                    {
                        SetBlock(new Vector3Int(column.x, roadY + 3, column.y), trim, false);
                    }
                }
            }

            if (variant >= 1 || precisionTier >= 2)
            {
                SetBlock(new Vector3Int(center.x + side.x, roadY + 4, center.y + side.y), trim, false);
                SetBlock(new Vector3Int(center.x - side.x, roadY + 4, center.y - side.y), trim, false);
            }

            if (precisionTier >= 3)
            {
                SetBlock(new Vector3Int(center.x + forward.x * 2, roadY + 3, center.y + forward.y * 2), VoxelBlockType.Wood, false);
                SetBlock(new Vector3Int(center.x + forward.x * 2, roadY + 4, center.y + forward.y * 2), trim, false);
            }

            if (precisionTier >= 4)
            {
                SetBlock(new Vector3Int(center.x + side.x * 2, roadY + 4, center.y + side.y * 2), trim, false);
                SetBlock(new Vector3Int(center.x - side.x * 2, roadY + 4, center.y - side.y * 2), trim, false);
                SetBlock(new Vector3Int(center.x, roadY + 5, center.y), trim, false);
            }

            if (mobilityConcept.HasCanopy)
            {
                for (int lateral = -1; lateral <= 1; lateral += 2)
                {
                    Vector2Int postColumn = center + side * lateral;
                    SetBlock(new Vector3Int(postColumn.x, roadY + 4, postColumn.y), trim, false);
                    SetBlock(new Vector3Int(postColumn.x, roadY + 5, postColumn.y), trim, false);
                }

                SetBlock(new Vector3Int(center.x, roadY + 6, center.y), trim, false);
            }
        }

        RegisterFeatureCreation("semantic-mobility", variant, center, 4);
        return true;
    }

    private bool TryFindRoadAnchor(bool preferRemote, out Vector2Int roadCenter, out Vector2Int forward, out Vector2Int side, out int roadY)
    {
        roadCenter = FindSpawnColumn();
        forward = Vector2Int.right;
        side = Vector2Int.up;
        roadY = 0;

        for (int attempt = 0; attempt < 32; attempt++)
        {
            Vector2Int seed = preferRemote && currentWorldRadius > WorldRadius + 4
                ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 14), currentWorldRadius, 2, 2, true, RemoteEvolutionMinRadius)
                : RandomFlatColumn(true, RemoteEvolutionMinRadius, 2, 2);

            if (!TryFindNearestRoadColumn(seed, 2, out roadCenter, out roadY))
            {
                continue;
            }

            bool eastWest = IsRoadColumn(roadCenter + Vector2Int.right) || IsRoadColumn(roadCenter + Vector2Int.left);
            bool northSouth = IsRoadColumn(roadCenter + Vector2Int.up) || IsRoadColumn(roadCenter + Vector2Int.down);
            if (!eastWest && !northSouth)
            {
                continue;
            }

            forward = eastWest && !northSouth ? Vector2Int.right : (northSouth && !eastWest ? Vector2Int.up : (random.NextDouble() > 0.5 ? Vector2Int.right : Vector2Int.up));
            side = new Vector2Int(-forward.y, forward.x);
            return true;
        }

        return false;
    }

    private bool TryFindNearestRoadColumn(Vector2Int seed, int searchRadius, out Vector2Int roadCenter, out int roadY)
    {
        roadCenter = seed;
        roadY = 0;
        for (int radius = 0; radius <= searchRadius; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dz = -radius; dz <= radius; dz++)
                {
                    Vector2Int candidate = seed + new Vector2Int(dx, dz);
                    if (!IsRoadColumn(candidate))
                    {
                        continue;
                    }

                    roadCenter = candidate;
                    roadY = surfaceHeights[candidate];
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsRoadColumn(Vector2Int column)
    {
        return surfaceHeights.TryGetValue(column, out int surfaceY) &&
               blocks.TryGetValue(new Vector3Int(column.x, surfaceY, column.y), out VoxelBlock block) &&
               block.Type == VoxelBlockType.Path;
    }

    private bool TryCreateSemanticIconicProp(out string message)
    {
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2Int center = currentWorldRadius > WorldRadius + 4
                ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 14), currentWorldRadius, 3, 3, true, RemoteEvolutionMinRadius)
                : RandomFlatColumn(true, RemoteEvolutionMinRadius, 3, 3);
            if (!TryCreateSemanticIconicPropAt(center, evolutionStage >= 8))
            {
                continue;
            }

            message = PrefersClassicalSculpture
                ? "演化：文明语义层写入了一座更接近古典神像的纪念雕塑。"
                : "演化：场景补进了一处更贴近主题母题的纪念地标。";
            return true;
        }

        message = "演化：文明图像模块正在寻找下一片适合安放标志物的高地。";
        return false;
    }

    private bool TryCreateSemanticIconicPropAt(Vector2Int center, bool elaborate)
    {
        if (!IsColumnInsideWorld(center) ||
            !IsFlatArea(center, 3, 2) ||
            IsColumnInTraversalReserve(center, 6f) ||
            IsColumnInPlayerQuietZone(center, 5f) ||
            IsFeatureTooCloseToFamily(center, "semantic-iconic", 12f) ||
            IsFeatureTooCloseToBuilding(center, 8f))
        {
            return false;
        }

        int baseY = GetHighestSurfaceInArea(center, 3);
        if (baseY <= WaterLevel)
        {
            return false;
        }

        int variant = SelectNovelFeatureVariant("semantic-iconic", 4, center.x * 73 + center.y * 37);
        bool assetDrivenStatue = OpenAssetSuggestsIconicStatue();
        bool assetDrivenColumn = OpenAssetSuggestsColumnMonument();
        IconicConceptProfile iconicConcept = GetIconicConceptProfile(elaborate || assetDrivenStatue);
        VoxelBlockType body = (PrefersClassicalSculpture || HasOpenAssetToken("marble", "stone", "limestone"))
            ? VoxelBlockType.Marble
            : (IconographyTheme == "guardian" ? VoxelBlockType.Stone : (IconographyTheme == "wayfinder" || assetDrivenColumn ? VoxelBlockType.Slate : VoxelBlockType.Brick));
        VoxelBlockType accent = (PrefersClassicalSculpture || HasOpenAssetToken("bronze", "gold", "ornate"))
            ? VoxelBlockType.Glowstone
            : (IconographyTheme == "guardian" ? VoxelBlockType.Basalt : VoxelBlockType.Marble);
        elaborate |= assetDrivenStatue;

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

        if (iconicConcept.Kind == IconicConceptKind.Humanoid || PrefersClassicalSculpture || assetDrivenStatue)
        {
            Vector2Int forward = variant % 2 == 0 ? Vector2Int.up : Vector2Int.right;
            Vector2Int side = new Vector2Int(-forward.y, forward.x);
            BuildHumanoidStatueFigure(center, baseY, forward, side, body, accent, variant, iconicConcept.DetailTier, true);
        }
        else if (iconicConcept.Kind == IconicConceptKind.Guardian)
        {
            Vector2Int forward = variant % 2 == 0 ? Vector2Int.up : Vector2Int.right;
            Vector2Int side = new Vector2Int(-forward.y, forward.x);
            BuildGuardianStatueFigure(center, baseY, forward, side, body, accent, iconicConcept.DetailTier, iconicConcept.Winged);
        }
        else if (iconicConcept.Kind == IconicConceptKind.Obelisk)
        {
            BuildObeliskIconFigure(center, baseY, body, accent, iconicConcept.Elaborate);
        }
        else if (iconicConcept.Kind == IconicConceptKind.Column || IconographyTheme == "wayfinder" || IconographyTheme == "maritime-marker" || assetDrivenColumn)
        {
            BuildColumnIconFigure(center, baseY, body, accent, iconicConcept.Elaborate);
        }
        else
        {
            for (int y = baseY + 3; y <= baseY + 8; y++)
            {
                for (int x = center.x - 1; x <= center.x + 1; x++)
                {
                    SetBlock(new Vector3Int(x, y, center.y), body, false);
                }
            }

            SetBlock(new Vector3Int(center.x, baseY + 9, center.y), accent, false);
            SetBlock(new Vector3Int(center.x, baseY + 10, center.y), accent, false);
            if (elaborate || variant >= 1)
            {
                SetBlock(new Vector3Int(center.x - 2, baseY + 7, center.y), body, false);
                SetBlock(new Vector3Int(center.x + 2, baseY + 7, center.y), body, false);
            }
        }

        RegisterFeatureCreation("semantic-iconic", variant, center, 5);
        return true;
    }
}
