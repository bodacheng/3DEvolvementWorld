using System.Collections.Generic;
using System.Text;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    private enum FloraConceptKind
    {
        Broadleaf,
        Palm,
        Conifer,
        Shrub
    }

    private enum MobilityConceptKind
    {
        Cart,
        Sedan,
        Utility,
        Cargo
    }

    private enum IconicConceptKind
    {
        Humanoid,
        Guardian,
        Column,
        Obelisk
    }

    private sealed class FloraConceptProfile
    {
        public FloraConceptKind Kind;
        public int TrunkMin;
        public int TrunkMax;
        public int CanopyRadius;
        public int CanopyVerticalRadius;
        public bool HasSideBranches;
    }

    private sealed class MobilityConceptProfile
    {
        public MobilityConceptKind Kind;
        public int HalfLength;
        public int HalfWidth;
        public bool HasCargoBed;
        public bool HasCargoBox;
        public bool HasRoofRack;
        public bool HasCanopy;
    }

    private sealed class IconicConceptProfile
    {
        public IconicConceptKind Kind;
        public int DetailTier;
        public bool Elaborate;
        public bool Winged;
    }

    private string BuildWorldConceptCorpus()
    {
        StringBuilder builder = new StringBuilder(768);
        AppendConceptText(builder, CurrentWorldKeyword);
        AppendConceptText(builder, CurrentWorldSummary);
        AppendConceptText(builder, ClimateArchetype);
        AppendConceptText(builder, BiomeArchetype);
        AppendConceptText(builder, CivilizationTheme);
        AppendConceptText(builder, TerrainLanguage);
        AppendConceptText(builder, FloraTheme);
        AppendConceptText(builder, MobilityTheme);
        AppendConceptText(builder, IconographyTheme);
        AppendConceptText(builder, activeReferenceThemeLabel);
        AppendConceptText(builder, activeReferenceTitle);
        AppendConceptText(builder, activeCreatureReferenceLabel);
        AppendConceptText(builder, activeCreatureReferenceTitle);
        AppendConceptText(builder, activeOpenAssetDomainLabel);
        AppendConceptText(builder, activeOpenAssetTitle);

        if (activeOpenAssetReference != null)
        {
            AppendConceptText(builder, activeOpenAssetReference.Name);
            AppendConceptTokens(builder, activeOpenAssetReference.Categories);
            AppendConceptTokens(builder, activeOpenAssetReference.Tags);
            AppendConceptTokens(builder, activeOpenAssetReference.NormalizedTokens);
        }

        return NormalizeKeyword(builder.ToString()).ToLowerInvariant();
    }

    private static void AppendConceptText(StringBuilder builder, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append(' ');
        }

        builder.Append(text);
    }

    private static void AppendConceptTokens(StringBuilder builder, IEnumerable<string> tokens)
    {
        if (tokens == null)
        {
            return;
        }

        foreach (string token in tokens)
        {
            AppendConceptText(builder, token);
        }
    }

    private FloraConceptProfile GetFloraConceptProfile(bool evolved)
    {
        string corpus = BuildWorldConceptCorpus();
        int precisionTier = GetGlobalObjectPrecisionTier(evolved);

        if (ContainsAny(corpus, "palm", "date palm", "coconut", "fan palm", "棕榈", "椰子树"))
        {
            return new FloraConceptProfile
            {
                Kind = FloraConceptKind.Palm,
                TrunkMin = 6 + Mathf.Max(0, precisionTier - 2),
                TrunkMax = 10 + precisionTier,
                CanopyRadius = precisionTier >= 3 ? 2 : 1,
                CanopyVerticalRadius = 1,
                HasSideBranches = false
            };
        }

        if (ContainsAny(corpus, "conifer", "pine", "fir", "spruce", "cedar", "needle", "松", "杉", "针叶"))
        {
            return new FloraConceptProfile
            {
                Kind = FloraConceptKind.Conifer,
                TrunkMin = 6,
                TrunkMax = 9 + precisionTier,
                CanopyRadius = precisionTier >= 3 ? 3 : 2,
                CanopyVerticalRadius = 2 + Mathf.Max(0, precisionTier - 3),
                HasSideBranches = precisionTier >= 3
            };
        }

        if (ContainsAny(corpus, "shrub", "bush", "hedge", "planter", "topiary", "灌木", "树篱", "花池"))
        {
            return new FloraConceptProfile
            {
                Kind = FloraConceptKind.Shrub,
                TrunkMin = 2,
                TrunkMax = 4 + Mathf.Max(0, precisionTier - 2),
                CanopyRadius = precisionTier >= 3 ? 3 : 2,
                CanopyVerticalRadius = precisionTier >= 3 ? 2 : 1,
                HasSideBranches = precisionTier >= 3
            };
        }

        return new FloraConceptProfile
        {
            Kind = FloraConceptKind.Broadleaf,
            TrunkMin = evolved ? 6 : 4,
            TrunkMax = evolved ? 10 + precisionTier : 7 + Mathf.Max(0, precisionTier - 2),
            CanopyRadius = evolved ? 3 + (precisionTier >= 3 ? 1 : 0) : (precisionTier >= 2 ? 3 : 2),
            CanopyVerticalRadius = precisionTier >= 2 ? 2 : 1,
            HasSideBranches = true
        };
    }

    private MobilityConceptProfile GetMobilityConceptProfile(bool automotive)
    {
        string corpus = BuildWorldConceptCorpus();
        if (!automotive || ContainsAny(corpus, "cart", "wagon", "carriage", "caravan", "wagonette", "马车", "货车厢"))
        {
            return new MobilityConceptProfile
            {
                Kind = MobilityConceptKind.Cart,
                HalfLength = OpenAssetSuggestsCartVehicle() ? 2 : 1,
                HalfWidth = 1,
                HasCargoBed = true,
                HasCargoBox = false,
                HasRoofRack = false,
                HasCanopy = ContainsAny(corpus, "canopy", "covered", "篷")
            };
        }

        if (ContainsAny(corpus, "truck", "lorry", "bus", "cargo", "delivery", "freight", "trailer", "卡车", "巴士", "货运"))
        {
            return new MobilityConceptProfile
            {
                Kind = MobilityConceptKind.Cargo,
                HalfLength = 3,
                HalfWidth = 1,
                HasCargoBed = false,
                HasCargoBox = true,
                HasRoofRack = false,
                HasCanopy = false
            };
        }

        if (ContainsAny(corpus, "pickup", "jeep", "suv", "utility", "van", "offroad", "皮卡", "越野", "厢式"))
        {
            return new MobilityConceptProfile
            {
                Kind = MobilityConceptKind.Utility,
                HalfLength = 3,
                HalfWidth = 1,
                HasCargoBed = true,
                HasCargoBox = ContainsAny(corpus, "van", "厢式"),
                HasRoofRack = true,
                HasCanopy = false
            };
        }

        return new MobilityConceptProfile
        {
            Kind = MobilityConceptKind.Sedan,
            HalfLength = 2,
            HalfWidth = 1,
            HasCargoBed = false,
            HasCargoBox = false,
            HasRoofRack = true,
            HasCanopy = false
        };
    }

    private IconicConceptProfile GetIconicConceptProfile(bool elaborate)
    {
        string corpus = BuildWorldConceptCorpus();
        if (ContainsAny(corpus, "obelisk", "stela", "monolith", "spire", "方尖碑", "石碑", "独石"))
        {
            return new IconicConceptProfile
            {
                Kind = IconicConceptKind.Obelisk,
                DetailTier = elaborate ? 3 : 2,
                Elaborate = elaborate,
                Winged = false
            };
        }

        if (ContainsAny(corpus, "guardian", "sphinx", "lion", "bull", "wolf", "eagle", "griffin", "horse", "beast", "守护兽", "狮身", "雄狮", "公牛"))
        {
            return new IconicConceptProfile
            {
                Kind = IconicConceptKind.Guardian,
                DetailTier = elaborate ? 3 : 2,
                Elaborate = elaborate,
                Winged = ContainsAny(corpus, "wing", "winged", "eagle", "griffin", "羽翼")
            };
        }

        if (ContainsAny(corpus, "column", "pillar", "colonnade", "tower", "beacon", "lighthouse", "柱", "柱廊", "灯塔", "塔"))
        {
            return new IconicConceptProfile
            {
                Kind = IconicConceptKind.Column,
                DetailTier = elaborate ? 3 : 2,
                Elaborate = elaborate,
                Winged = false
            };
        }

        return new IconicConceptProfile
        {
            Kind = IconicConceptKind.Humanoid,
            DetailTier = elaborate ? 3 : 2,
            Elaborate = elaborate,
            Winged = ContainsAny(corpus, "angel", "winged", "victory", "天使", "羽翼")
        };
    }

    private bool TryResolveCreatureConceptFromCorpus(out CreatureReferenceKind kind)
    {
        string corpus = BuildWorldConceptCorpus();
        if (ContainsAny(corpus, "dragon", "wyvern", "bird", "eagle", "owl", "hawk", "wing", "dragon", "龙", "翼"))
        {
            kind = IsFrozenWorld ? CreatureReferenceKind.Frostwing : CreatureReferenceKind.Flamewing;
            return true;
        }

        if (ContainsAny(corpus, "lizard", "reptile", "monitor", "crocodile", "蜥蜴", "爬行"))
        {
            kind = CreatureReferenceKind.Crawler;
            return true;
        }

        if (ContainsAny(corpus, "deer", "stag", "elk", "antler", "鹿", "角"))
        {
            kind = CreatureReferenceKind.Antler;
            return true;
        }

        if (ContainsAny(corpus, "wolf", "canine", "dog", "hound", "狼", "犬"))
        {
            kind = CreatureReferenceKind.Lupine;
            return true;
        }

        if (ContainsAny(corpus, "boar", "pig", "tusk", "hog", "野猪", "獠牙"))
        {
            kind = CreatureReferenceKind.Tusk;
            return true;
        }

        if (ContainsAny(corpus, "guardian", "ruin", "sentinel", "守卫", "遗迹"))
        {
            kind = random.NextDouble() > 0.5 ? CreatureReferenceKind.Warden : CreatureReferenceKind.Stalker;
            return true;
        }

        kind = CreatureReferenceKind.Brute;
        return false;
    }

    private void BuildGuardianStatueFigure(
        Vector2Int center,
        int baseY,
        Vector2Int forward,
        Vector2Int side,
        VoxelBlockType body,
        VoxelBlockType accent,
        int detailTier,
        bool winged)
    {
        int bodyBaseY = baseY + 3;
        for (int localX = -1; localX <= 1; localX += 2)
        {
            for (int localZ = -1; localZ <= 1; localZ += 2)
            {
                for (int y = bodyBaseY; y <= bodyBaseY + 2; y++)
                {
                    SetHumanoidStatueBlock(center, forward, side, localX, y, localZ, body);
                }
            }
        }

        FillHumanoidStatueVolume(center, forward, side, -1, 1, bodyBaseY + 3, bodyBaseY + 5, -1, 2, body);
        FillHumanoidStatueVolume(center, forward, side, -1, 1, bodyBaseY + 6, bodyBaseY + 7, 2, 3, body);
        SetHumanoidStatueBlock(center, forward, side, 0, bodyBaseY + 8, 4, accent);
        SetHumanoidStatueBlock(center, forward, side, 0, bodyBaseY + 8, -2, accent);

        if (detailTier >= 2)
        {
            SetHumanoidStatueBlock(center, forward, side, -2, bodyBaseY + 5, 1, accent);
            SetHumanoidStatueBlock(center, forward, side, 2, bodyBaseY + 5, 1, accent);
            SetHumanoidStatueBlock(center, forward, side, -1, bodyBaseY + 7, 4, accent);
            SetHumanoidStatueBlock(center, forward, side, 1, bodyBaseY + 7, 4, accent);
        }

        if (detailTier >= 3)
        {
            SetHumanoidStatueBlock(center, forward, side, -1, bodyBaseY + 8, 3, accent);
            SetHumanoidStatueBlock(center, forward, side, 1, bodyBaseY + 8, 3, accent);
            SetHumanoidStatueBlock(center, forward, side, 0, bodyBaseY + 9, 3, accent);
        }

        if (winged)
        {
            for (int y = bodyBaseY + 4; y <= bodyBaseY + 7; y++)
            {
                SetHumanoidStatueBlock(center, forward, side, -3, y, 1, accent);
                SetHumanoidStatueBlock(center, forward, side, 3, y, 1, accent);
            }
        }
    }

    private void BuildColumnIconFigure(Vector2Int center, int baseY, VoxelBlockType body, VoxelBlockType accent, bool elaborate)
    {
        for (int y = baseY + 3; y <= baseY + 10; y++)
        {
            SetBlock(new Vector3Int(center.x, y, center.y), body, false);
            if (elaborate && y >= baseY + 5 && y <= baseY + 8 && y % 2 == 1)
            {
                SetBlock(new Vector3Int(center.x - 1, y, center.y), accent, false);
                SetBlock(new Vector3Int(center.x + 1, y, center.y), accent, false);
            }
        }

        SetBlock(new Vector3Int(center.x, baseY + 11, center.y), accent, false);
        SetBlock(new Vector3Int(center.x - 1, baseY + 9, center.y), accent, false);
        SetBlock(new Vector3Int(center.x + 1, baseY + 9, center.y), accent, false);
        SetBlock(new Vector3Int(center.x, baseY + 9, center.y - 1), accent, false);
        SetBlock(new Vector3Int(center.x, baseY + 9, center.y + 1), accent, false);
    }

    private void BuildObeliskIconFigure(Vector2Int center, int baseY, VoxelBlockType body, VoxelBlockType accent, bool elaborate)
    {
        for (int y = baseY + 3; y <= baseY + 9; y++)
        {
            int localRadius = y >= baseY + 8 ? 0 : 1;
            for (int x = -localRadius; x <= localRadius; x++)
            {
                for (int z = -localRadius; z <= localRadius; z++)
                {
                    SetBlock(new Vector3Int(center.x + x, y, center.y + z), body, false);
                }
            }
        }

        SetBlock(new Vector3Int(center.x, baseY + 10, center.y), accent, false);
        SetBlock(new Vector3Int(center.x, baseY + 11, center.y), accent, false);

        if (elaborate)
        {
            SetBlock(new Vector3Int(center.x - 2, baseY + 5, center.y), accent, false);
            SetBlock(new Vector3Int(center.x + 2, baseY + 5, center.y), accent, false);
            SetBlock(new Vector3Int(center.x, baseY + 5, center.y - 2), accent, false);
            SetBlock(new Vector3Int(center.x, baseY + 5, center.y + 2), accent, false);
        }
    }
}
