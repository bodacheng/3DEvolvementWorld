using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public enum VoxelBlockType
{
    Grass,
    Dirt,
    Stone,
    Sand,
    Water,
    Wood,
    Leaves,
    Crystal,
    Moss,
    Bloom,
    Glowstone,
    Brick,
    Slate,
    Marble,
    Basalt,
    Path
}

public sealed partial class EvolvingVoxelGame : MonoBehaviour
{
    [SerializeField, Tooltip("Explicitly opt in to Wikimedia and Poly Haven reference requests. Packaged content always remains local.")]
    private bool enableOnlineReferences;
    public bool OnlineReferencesEnabled { get => enableOnlineReferences; set => enableOnlineReferences = value; }
    public bool IsContentReady { get; private set; }

    [Serializable]
    private struct SerializableVector3
    {
        public float x;
        public float y;
        public float z;

        public SerializableVector3(Vector3 value)
        {
            x = value.x;
            y = value.y;
            z = value.z;
        }

        public Vector3 ToVector3()
        {
            return new Vector3(x, y, z);
        }
    }

    [Serializable]
    private sealed class PersistentBlockData
    {
        public int x;
        public int y;
        public int z;
        public int type;
    }

    [Serializable]
    private sealed class PersistentBuildingData
    {
        public int centerX;
        public int centerZ;
        public int baseY;
        public int width;
        public int depth;
        public int height;
        public int refinement;
        public int maxRefinement;
        public int styleSeed;
        public int bridgeLength;
        public int archetype;
        public int roofProfile;
        public int facadeRhythm;
        public int entryAxis;
        public int crownStyle;
    }

    [Serializable]
    private sealed class PersistentNoveltyCounterData
    {
        public string key;
        public int count;
    }

    [Serializable]
    private sealed class PersistentFeatureAnchorData
    {
        public string key;
        public int x;
        public int z;
        public int radius;
        public int variant;
    }

    [Serializable]
    private sealed class PersistentWorldData
    {
        public int version;
        public int worldSeed;
        public int currentWorldRadius;
        public float worldAge;
        public float evolutionTimer;
        public int evolutionStage;
        public float noiseOffsetX;
        public float noiseOffsetZ;
        public SerializableVector3 playerPosition;
        public float playerYaw;
        public KeywordWorldProfileData keywordProfile;
        public List<PersistentBlockData> blocks = new();
        public List<PersistentBuildingData> buildings = new();
        public List<PersistentNoveltyCounterData> noveltyCounters = new();
        public List<string> recentFeatureKeys = new();
        public List<PersistentFeatureAnchorData> featureAnchors = new();
        public int featureMutationIndex;
        public BackroomsPersistentData backrooms;
        public AdaptiveEvolutionData adaptiveEvolution;
        public DreamCreaturePersistentData dreamCreatures;
        public DreamSceneCreationData dreamSceneCreation;
        public int legacyTerrainRadius;
    }

    private sealed class EvolvingBuilding
    {
        public Vector2Int Center;
        public int BaseY;
        public int Width;
        public int Depth;
        public int Height;
        public int Refinement;
        public int MaxRefinement;
        public int StyleSeed;
        public int BridgeLength;
        public int Archetype;
        public int RoofProfile;
        public int FacadeRhythm;
        public int EntryAxis;
        public int CrownStyle;
    }

    private sealed class FeatureAnchor
    {
        public string Key;
        public Vector2Int Center;
        public int Radius;
        public int Variant;
    }

    private sealed class Wisp
    {
        public Transform Transform;
        public Vector3 Center;
        public float Radius;
        public float HeightOffset;
        public float Speed;
        public float Phase;
    }

    private const int SaveVersion = 14;
    private const int WorldRadius = 24;
    private const int MaxWorldRadius = 86;
    private const int WaterLevel = 8;
    private const int MaxBuildHeight = 116;
    private const int PlayerQuietRadius = 15;
    private const int MaxRecentFeatureKeys = 10;
    private const int MaxFeatureAnchors = 96;
    private const float BaseEvolutionInterval = 3.75f;
    private const float AutosaveInterval = 10f;
    private const float LegacyBlockSize = 0.58f;
    private const float OlderBlockSize = 0.46f;
    private const float PreviousBlockSize = 0.38f;
    private const float RecentBlockSize = 0.33f;
    private const float BlockSize = 0.262f;
    private const int ChunkSize = 16;
    private const string SaveFileName = "persistent-evolving-voxel-world.json";

    private static readonly Vector2Int[] CardinalOffsets =
    {
        new Vector2Int(1, 0),
        new Vector2Int(-1, 0),
        new Vector2Int(0, 1),
        new Vector2Int(0, -1)
    };

    private readonly Dictionary<Vector3Int, VoxelBlock> blocks = new();
    private readonly Dictionary<Vector2Int, int> surfaceHeights = new();
    private readonly Dictionary<VoxelBlockType, Material> materials = new();
    private readonly Dictionary<Vector2Int, VoxelChunkRenderer> chunkRenderers = new();
    private readonly HashSet<Vector2Int> dirtyChunkKeys = new();
    private readonly List<Wisp> wisps = new();
    private readonly List<EvolvingBuilding> buildings = new();
    private readonly Dictionary<string, int> featureNoveltyCounts = new();
    private readonly List<string> recentFeatureKeys = new();
    private readonly List<FeatureAnchor> featureAnchors = new();

    private Transform worldRoot;
    private Transform chunkRoot;
    private Transform playerRoot;
    private CharacterController playerController;
    private VoxelPlayerController playerMover;
    private Camera playerCamera;
    private Light sun;
    private Material wispMaterial;
    private GUIStyle titleStyle;
    private GUIStyle bodyStyle;
    private GUIStyle compactWrapStyle;
    private System.Random random;
    private string savePath;
    private float noiseOffsetX;
    private float noiseOffsetZ;
    private float worldAge;
    private float evolutionTimer;
    private float autosaveTimer;
    private int evolutionStage;
    private int worldSeed;
    private int currentWorldRadius = WorldRadius;
    private int legacyTerrainRadius;
    private string statusMessage = "世界开始呼吸。";
    private float statusMessageTimer = 8f;
    private bool saveDirty;
    private bool isLoadingOrGenerating;
    private bool hasLoadedWorld;
    private int featureMutationIndex;
    private int blockMutationDepth;

    public static EvolvingVoxelGame Instance { get; private set; }
    public bool CursorLocked => Cursor.lockState == CursorLockMode.Locked;
    public int BuildingCount => buildings.Count;
    public int MonsterCount => IsBackroomsWorld ? DreamCreatureCount : monsters.Count;
    public int CurrentWorldRadius => currentWorldRadius;
    public float WorldUnitScale => BlockSize / LegacyBlockSize;
    public bool IsFirstPersonWorld => IsBackroomsWorld;
    private bool EnableAtmosphericWisps => false;
    private int TraversalReserveRadius => Mathf.Clamp(12 + Mathf.RoundToInt(PathBias * 4f + SettlementDensity * 4f), 12, 18);
    private float TraversalFriendlyDensityScale => Mathf.Lerp(0.38f, 0.62f, Mathf.Clamp01(PathBias * 0.55f + SettlementDensity * 0.45f));
    private float SceneryDensityPressure
    {
        get
        {
            float worldArea = Mathf.Max(320f, Mathf.PI * currentWorldRadius * currentWorldRadius);
            float featureScore =
                buildings.Count * 5.6f +
                featureAnchors.Count * 1.6f +
                monsters.Count * 3.1f +
                GetFeatureFamilyUsage("grove") * 1.85f +
                GetFeatureFamilyUsage("meadow") * 1.4f +
                GetFeatureFamilyUsage("semantic-flora") * 1.25f +
                GetFeatureFamilyUsage("semantic-iconic") * 1.65f +
                GetFeatureFamilyUsage("semantic-mobility") * 1.1f +
                GetFeatureFamilyUsage("building") * 2.1f +
                GetFeatureFamilyUsage("statue") * 1.6f +
                GetFeatureFamilyUsage("sanctuary") * 1.8f +
                GetFeatureFamilyUsage("waterfall") * 1.25f +
                GetFeatureFamilyUsage("boulder") * 0.9f;

            float targetBudget = worldArea * Mathf.Lerp(0.058f, 0.076f, TraversalFriendlyDensityScale);
            return Mathf.Clamp01(featureScore / Mathf.Max(1f, targetBudget));
        }
    }

    private int RemoteEvolutionMinRadius
    {
        get
        {
            int minimum = PlayerQuietRadius + 2;
            int maximum = Mathf.Max(minimum, currentWorldRadius - 3);
            int preferred = Mathf.RoundToInt(currentWorldRadius * 0.58f);
            return Mathf.Clamp(preferred, minimum, maximum);
        }
    }

    public float BuildingPrecision
    {
        get
        {
            if (buildings.Count == 0)
            {
                return 0f;
            }

            int total = 0;
            for (int i = 0; i < buildings.Count; i++)
            {
                total += buildings[i].Refinement;
            }

            return (float)total / buildings.Count;
        }
    }

    public int RichnessScore =>
        blocks.Count +
        evolutionStage * 45 +
        buildings.Count * 140 +
        monsters.Count * 95 +
        Mathf.RoundToInt(BuildingPrecision * 90f);

    private bool ShouldThrottleSceneryGrowth(float bias = 1f)
    {
        float pressure = SceneryDensityPressure;
        if (pressure <= 0.56f)
        {
            return false;
        }

        float throttleChance = Mathf.Lerp(0.12f, 0.94f, Mathf.Clamp01((pressure - 0.56f) / 0.44f)) * Mathf.Max(0.1f, bias);
        return random.NextDouble() < throttleChance;
    }

    private bool TryApplyDensityReliefEvolution(out string message)
    {
        float pressure = SceneryDensityPressure;
        if (pressure <= 0.56f)
        {
            message = "演化：密度调节器判断当前场景仍可继续生长。";
            return false;
        }

        EnsurePrimaryTraversalZone();

        if (pressure > 0.74f && TryShapeWalkableTerrace(out message))
        {
            message = "演化：密度调节器优先把地表整理成更开阔的可步行区域。";
            return true;
        }

        if (TryCreateRoad(out message))
        {
            message = "演化：密度调节器把新增变化转成了更清晰的道路和通行空间。";
            return true;
        }

        if (TryEnhanceEnvironmentPrecision(out message))
        {
            message = "演化：密度调节器选择继续精修地表，而不是再堆积更多物体。";
            return true;
        }

        if (buildings.Count > 0 && TryRefineExistingBuilding(out message))
        {
            message = "演化：密度调节器把演化预算转给了已有建筑的细化。";
            return true;
        }

        message = "演化：密度调节器暂时停止新增大件，让世界先消化已有内容。";
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (UnityEngine.Object.FindAnyObjectByType<EvolvingVoxelGame>() != null)
        {
            return;
        }

        GameObject root = new GameObject("EvolvingVoxelGame");
        root.AddComponent<EvolvingVoxelGame>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        savePath = Path.Combine(Application.persistentDataPath, SaveFileName);
        random = new System.Random(Environment.TickCount ^ DateTime.Now.Millisecond);
        worldSeed = random.Next(1, int.MaxValue);
        noiseOffsetX = random.Next(-10_000, 10_000);
        noiseOffsetZ = random.Next(-10_000, 10_000);

        Application.targetFrameRate = 120;
    }

    private IEnumerator Start()
    {
        if (Instance != this) yield break;
        yield return WorldAssets.Initialize();
        if (!WorldAssets.IsReady) yield break;
        CreateMaterials();
        UpdateMaterialPaletteForCurrentWorld();
        EnsureWorldRoot();
        EnsureLighting();
        EnsurePlayerRig();

        RenderSettings.fog = true;
        RenderSettings.fogDensity = 0.012f;

        ResetWorldRuntimeState();
        InitializeStartupMenu();
        IsContentReady = true;
    }

    private void Update()
    {
        if (!IsContentReady) return;
        TickAlbumDreamImport();
        if (!hasLoadedWorld || sessionState != WorldSessionState.InWorld)
        {
            return;
        }

        worldAge += Time.deltaTime;
        evolutionTimer += Time.deltaTime;
        autosaveTimer += Time.deltaTime;
        statusMessageTimer = Mathf.Max(0f, statusMessageTimer - Time.deltaTime);

        if (IsBackroomsWorld)
        {
            TickBackroomsWorld();
            UpdateBackroomsAtmosphere();
            if (autosaveTimer >= AutosaveInterval)
            {
                // Movement changes the floating-origin snapshot even without voxel mutations.
                MarkDirty();
                PersistStateIfNeeded(false);
            }
            return;
        }

        TickAdaptiveEvolution();

        UpdateSky();
        UpdateWisps();
        TickReferencePhotos();
        TickCreatureReferences();
        TickOpenAssetReferences();

        float evolutionInterval = Mathf.Max(2.35f, BaseEvolutionInterval - evolutionStage * 0.1f);
        if (evolutionTimer >= evolutionInterval)
        {
            evolutionTimer = 0f;
            RunEvolutionPulse();
        }

        if (saveDirty && autosaveTimer >= AutosaveInterval)
        {
            PersistStateIfNeeded(false);
        }
    }

    private void OnDisable()
    {
        ClearAlbumDreamSelection();
        PersistStateIfNeeded(true);
    }

    private void OnApplicationQuit()
    {
        PersistStateIfNeeded(true);
    }

    private void OnDestroy()
    {
        bool ownsContent = Instance == this;
        ClearAlbumDreamSelection();
        if (Instance == this)
        {
            Instance = null;
        }

        foreach (Material material in materials.Values)
        {
            if (material != null)
            {
                Destroy(material);
            }
        }

        if (wispMaterial != null)
        {
            Destroy(wispMaterial);
        }

        ReleaseReferencePhotoResources();
        ReleaseCreatureResources();
        ReleaseOpenAssetResources();
        ReleasePrecisionRendering();
        ResetBackroomsRuntimeState();
        if (ownsContent) WorldAssets.Release();
    }

    private void OnGUI()
    {
        if (!IsContentReady)
        {
            GUI.Box(new Rect(24f, 24f, Mathf.Min(640f, Screen.width - 48f), 88f),
                WorldAssets.Error == null ? "正在加载本地资源…" : "本地资源加载失败，请重新启动应用。");
            return;
        }
        EnsureGuiStyles();

        if (sessionState != WorldSessionState.InWorld)
        {
            DrawStartupMenu();
            return;
        }

        float controlsY = IsBackroomsWorld ? 316f : 270f;
        Rect panelRect = new Rect(16f, 16f, 640f, IsBackroomsWorld ? 340f : 294f);
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.Box(panelRect, GUIContent.none);
        GUI.color = Color.white;

        GUI.Label(new Rect(30f, 28f, 580f, 28f), IsAlbumDreamWorld ? "相册梦境 · 熟悉的陌生之地" : (IsBackroomsWorld ? "后室 · 无尽房间" : "持续演化世界"), titleStyle);
        GUI.Label(new Rect(30f, 58f, 610f, 22f), IsBackroomsWorld
            ? "WASD 移动  鼠标环视  Shift 冲刺  R 安全复位  Esc 释放鼠标"
            : "WASD 移动  Shift 冲刺  Space 升空  R 复位  N 重建  Esc 释放鼠标", bodyStyle);
        GUI.Label(new Rect(30f, 80f, 580f, 22f), $"关键词 {CurrentWorldKeyword}", bodyStyle);
        GUI.Label(new Rect(30f, 102f, 580f, 22f), $"主题摘要 {CurrentWorldSummary}", bodyStyle);
        GUI.Label(new Rect(30f, 124f, 610f, 22f), IsBackroomsWorld ? BackroomsStatus : $"世界年龄 {worldAge:0.0}s   演化阶段 {evolutionStage}   世界半径 {CurrentWorldRadius}", bodyStyle);
        GUI.Label(new Rect(30f, 146f, 580f, 22f), IsBackroomsWorld ? $"第一人称探索 · 室内生物 {DreamCreatureCount} · 邻近房间随行加载" : $"建筑数量 {BuildingCount}   怪物数量 {MonsterCount}   单位尺寸 {BlockSize:0.00}", bodyStyle);
        GUI.Label(new Rect(30f, 168f, 610f, 22f), IsBackroomsWorld ? $"探索时间 {worldAge:0.0}s   自动保存 {(saveDirty ? "等待中" : "已同步")}" : $"近区静默半径 {PlayerQuietRadius}   活动平坦区 {TraversalReserveRadius}   密度压力 {SceneryDensityPressure:0.00}   自动保存 {(saveDirty ? "等待中" : "已同步")}", bodyStyle);
        GUI.Label(new Rect(30f, 190f, 610f, 22f), IsBackroomsWorld ? "运行中创造皮肤、身体结构与房间陈设；通路保持稳定。" : $"丰富度 {RichnessScore}", bodyStyle);
        GUI.Label(new Rect(30f, 216f, 610f, 40f), IsBackroomsWorld ? DreamCreatureStatus : EvolutionSummary, compactWrapStyle);
        if (IsBackroomsWorld) GUI.Label(new Rect(30f, 262f, 610f, 42f), DreamSceneCreationStatus, compactWrapStyle);
        bool paused = IsBackroomsWorld ? DreamCreatureEvolutionPaused && DreamSceneCreationPaused : AdaptiveEvolutionPaused;
        if (GUI.Button(new Rect(30f, controlsY, 130f, 26f), paused ? "恢复规则进化" : "暂停规则进化"))
        {
            if (IsBackroomsWorld) { DreamCreatureEvolutionPaused = !paused; DreamSceneCreationPaused = !paused; }
            else AdaptiveEvolutionPaused = !paused;
            MarkDirty();
        }
        if (GUI.Button(new Rect(172f, controlsY, 130f, 26f), "回退上一版规则"))
        {
            bool restored = IsBackroomsWorld ? RollbackDreamCreatureEvolution() | RollbackDreamSceneCreation() : RollbackAdaptiveEvolution();
            if (restored && IsBackroomsWorld) { DreamCreatureEvolutionPaused = true; DreamSceneCreationPaused = true; }
            SetStatus(restored ? "已回退可恢复的内容配方，并暂停自动进化。" : "尚无可安全回退的版本，请离开生物附近后重试。", 5f);
        }
        GUI.enabled = true;
        if (GUI.Button(new Rect(314f, controlsY, 130f, 26f), "保存并选择世界"))
        {
            ReturnToWorldMenu();
            return;
        }
        if (IsAlbumDreamWorld && GUI.Button(new Rect(456f, controlsY, 176f, 26f), "删除梦境及照片线索"))
        {
            ForgetAlbumDreamData();
            return;
        }

        if (statusMessageTimer > 0f)
        {
            GUI.Label(new Rect(16f, Screen.height - 54f, Screen.width - 32f, 28f), statusMessage, titleStyle);
        }

        DrawResetControlButton();
        DrawWorldRebuildButton();
        if (!IsBackroomsWorld)
        {
            DrawReferencePhotoPanel();
            DrawCreatureReferencePanel();
            DrawOpenAssetReferencePanel();
        }
    }

    private void EnsureWorldRoot()
    {
        worldRoot = new GameObject("VoxelWorld").transform;
        worldRoot.SetParent(transform, false);
        chunkRoot = new GameObject("ChunkMeshes").transform;
        chunkRoot.SetParent(worldRoot, false);
    }

    private void EnsureLighting()
    {
        Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
        foreach (Light candidate in lights)
        {
            if (candidate.type == LightType.Directional)
            {
                sun = candidate;
                break;
            }
        }

        if (sun == null)
        {
            GameObject lightObject = new GameObject("Directional Light");
            sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
        }

        sun.intensity = 1.7f;
        sun.color = new Color(1f, 0.96f, 0.88f);
        sun.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
    }

    private void EnsurePlayerRig()
    {
        float worldScale = WorldUnitScale;
        playerRoot = new GameObject("PlayerRig").transform;
        playerRoot.SetParent(transform, false);

        playerController = playerRoot.gameObject.AddComponent<CharacterController>();
        playerController.radius = 0.28f * worldScale;
        playerController.height = 1.58f * worldScale;
        playerController.center = new Vector3(0f, 0.79f * worldScale, 0f);
        playerController.stepOffset = Mathf.Min(playerController.height * 0.45f, BlockSize * 1.08f);
        playerController.slopeLimit = 55f;

        playerCamera = Camera.main;
        if (playerCamera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            playerCamera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }

        playerCamera.transform.SetParent(playerRoot, false);
        playerCamera.transform.localPosition = new Vector3(0f, 1.45f * worldScale, 0f);
        playerCamera.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
        playerCamera.fieldOfView = 70f;
        playerCamera.nearClipPlane = 0.05f;
        playerCamera.farClipPlane = 420f;
        playerCamera.clearFlags = CameraClearFlags.SolidColor;
        playerCamera.backgroundColor = new Color(0.42f, 0.7f, 0.96f);

        CreatePlayerAvatar();
        SetLayerRecursively(playerRoot.gameObject, LayerMask.NameToLayer("Ignore Raycast"));
        playerRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

        playerMover = playerRoot.gameObject.AddComponent<VoxelPlayerController>();
        playerMover.Initialize(this, playerCamera, playerController);
        playerMover.SetInputEnabled(false);
    }

    private void CreatePlayerAvatar()
    {
        Transform avatarRoot = new GameObject("PlayerAvatar").transform;
        avatarRoot.SetParent(playerRoot, false);
        avatarRoot.localScale = Vector3.one * WorldUnitScale;

        Transform torso = new GameObject("Torso").transform;
        torso.SetParent(avatarRoot, false);
        torso.localPosition = new Vector3(0f, 1.02f, 0f);

        GameObject chest = GameObject.CreatePrimitive(PrimitiveType.Cube);
        chest.name = "Chest";
        chest.transform.SetParent(torso, false);
        chest.transform.localScale = new Vector3(0.52f, 0.72f, 0.3f);
        ApplyAvatarMaterial(chest, VoxelBlockType.Brick);

        Transform headPivot = new GameObject("HeadPivot").transform;
        headPivot.SetParent(avatarRoot, false);
        headPivot.localPosition = new Vector3(0f, 1.56f, 0.02f);

        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Head";
        head.transform.SetParent(headPivot, false);
        head.transform.localScale = new Vector3(0.34f, 0.34f, 0.34f);
        ApplyAvatarMaterial(head, VoxelBlockType.Marble);

        Transform leftArmPivot = new GameObject("LeftArmPivot").transform;
        leftArmPivot.SetParent(avatarRoot, false);
        leftArmPivot.localPosition = new Vector3(-0.34f, 1.28f, 0f);
        GameObject leftArm = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leftArm.name = "LeftArm";
        leftArm.transform.SetParent(leftArmPivot, false);
        leftArm.transform.localPosition = new Vector3(0f, -0.26f, 0f);
        leftArm.transform.localScale = new Vector3(0.16f, 0.52f, 0.16f);
        ApplyAvatarMaterial(leftArm, VoxelBlockType.Slate);

        Transform rightArmPivot = new GameObject("RightArmPivot").transform;
        rightArmPivot.SetParent(avatarRoot, false);
        rightArmPivot.localPosition = new Vector3(0.34f, 1.28f, 0f);
        GameObject rightArm = GameObject.CreatePrimitive(PrimitiveType.Cube);
        rightArm.name = "RightArm";
        rightArm.transform.SetParent(rightArmPivot, false);
        rightArm.transform.localPosition = new Vector3(0f, -0.26f, 0f);
        rightArm.transform.localScale = new Vector3(0.16f, 0.52f, 0.16f);
        ApplyAvatarMaterial(rightArm, VoxelBlockType.Slate);

        Transform leftLegPivot = new GameObject("LeftLegPivot").transform;
        leftLegPivot.SetParent(avatarRoot, false);
        leftLegPivot.localPosition = new Vector3(-0.14f, 0.68f, 0f);
        GameObject leftLeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leftLeg.name = "LeftLeg";
        leftLeg.transform.SetParent(leftLegPivot, false);
        leftLeg.transform.localPosition = new Vector3(0f, -0.3f, 0f);
        leftLeg.transform.localScale = new Vector3(0.18f, 0.6f, 0.18f);
        ApplyAvatarMaterial(leftLeg, VoxelBlockType.Marble);

        Transform rightLegPivot = new GameObject("RightLegPivot").transform;
        rightLegPivot.SetParent(avatarRoot, false);
        rightLegPivot.localPosition = new Vector3(0.14f, 0.68f, 0f);
        GameObject rightLeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
        rightLeg.name = "RightLeg";
        rightLeg.transform.SetParent(rightLegPivot, false);
        rightLeg.transform.localPosition = new Vector3(0f, -0.3f, 0f);
        rightLeg.transform.localScale = new Vector3(0.18f, 0.6f, 0.18f);
        ApplyAvatarMaterial(rightLeg, VoxelBlockType.Marble);

        Transform capePivot = new GameObject("CapePivot").transform;
        capePivot.SetParent(avatarRoot, false);
        capePivot.localPosition = new Vector3(0f, 1.2f, -0.16f);
        GameObject cape = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cape.name = "Cape";
        cape.transform.SetParent(capePivot, false);
        cape.transform.localPosition = new Vector3(0f, -0.26f, -0.02f);
        cape.transform.localScale = new Vector3(0.46f, 0.62f, 0.06f);
        ApplyAvatarMaterial(cape, VoxelBlockType.Slate);

        VoxelCharacterAnimator animator = avatarRoot.gameObject.AddComponent<VoxelCharacterAnimator>();
        animator.Configure(playerRoot, torso, headPivot, leftArmPivot, rightArmPivot, leftLegPivot, rightLegPivot, capePivot);
    }

    private void ApplyAvatarMaterial(GameObject part, VoxelBlockType materialType)
    {
        if (part.TryGetComponent(out Collider collider))
        {
            Destroy(collider);
        }

        if (part.TryGetComponent(out Renderer renderer))
        {
            renderer.sharedMaterial = materials[materialType];
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
    }

    private void GenerateInitialWorld()
    {
        currentWorldRadius = WorldRadius;
        if (IsBackroomsWorld)
        {
            InitializeBackroomsWorld();
            return;
        }
        GenerateTerrainBand(0, currentWorldRadius);
        EnsurePrimaryTraversalZone();

        int treeBursts = AllowsDenseForest
            ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(3f, 14f, ForestBias) * Mathf.Lerp(1f, 0.42f, SandBias) * TraversalFriendlyDensityScale), 1, 9)
            : (AllowsRareOasis ? Mathf.Clamp(Mathf.RoundToInt(OasisBias * 2f), 0, 2) : 0);
        int meadowBursts = AllowsMeadowGrowth
            ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 7f, (MeadowBias + BloomBias) * 0.5f) * Mathf.Lerp(1f, 0.5f, SandBias) * Mathf.Lerp(0.72f, 1f, TraversalFriendlyDensityScale)), 0, 5)
            : (AllowsRareOasis ? 1 : 0);
        int spireBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 4f, Mathf.Max(MountainBias, PreferMonuments ? Monumentality * 0.6f : 0f)) * 0.82f), 1, 3);
        int buildingBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 4f, Mathf.Max(RuinBias, PreferMonuments ? Monumentality : 0f)) * 0.78f), 1, 3);
        int statueBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 4f, Mathf.Clamp01(RuinBias * 0.7f + MountainBias * 0.3f + Monumentality * 0.2f)) * 0.68f), 0, 2);
        int waterfallBursts = AllowsWaterfallFeatures
            ? Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(0f, 3f, Mathf.Clamp01(WaterfallBias * 0.7f + WaterBias * 0.3f))), 0, 3)
            : 0;
        int boulderBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 5f, Mathf.Clamp01(MountainBias * 0.7f + SandBias * 0.3f + CanyonBias * 0.3f)) * 0.78f), 1, 4);
        int sanctuaryBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(0f, 3f, Mathf.Max(RuinBias, PreferMonuments ? Monumentality : 0f)) * 0.72f), 0, 2);

        for (int i = 0; i < treeBursts; i++)
        {
            TryGrowTreeAt(RandomFertileColumn(), false);
        }

        for (int i = 0; i < meadowBursts; i++)
        {
            SpreadMeadow(RandomFertileColumn(), random.Next(2, 4));
        }

        for (int i = 0; i < spireBursts; i++)
        {
            CreateCrystalSpire(RandomSurfaceColumn(), false);
        }

        for (int i = 0; i < buildingBursts; i++)
        {
            TryCreateLivingBuildingAt(RandomFlatColumn(), 1, false);
        }

        for (int i = 0; i < statueBursts; i++)
        {
            TryCreateStatueAt(RandomFlatColumn(), 1, false);
        }

        for (int i = 0; i < waterfallBursts; i++)
        {
            TryCreateWaterfallAt(RandomSurfaceColumn(), false);
        }

        for (int i = 0; i < boulderBursts; i++)
        {
            TryCreateBoulderFieldAt(RandomSurfaceColumn(), false);
        }

        for (int i = 0; i < sanctuaryBursts; i++)
        {
            TryCreateTerracedSanctuaryAt(RandomFlatColumn(), false, false);
        }

        if (IsEgyptianDesertWorld || (IsHyperAridWorld && PreferMonuments))
        {
            int obeliskBursts = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 3f, Monumentality)), 1, 3);
            for (int i = 0; i < obeliskBursts; i++)
            {
                TryCreateObelisk(out _);
            }
        }

        if (RuinBias > 0.48f)
        {
            TryCreateStoneRingAt(RandomFlatColumn(false, 0, 4, 3), false, false);
        }

        if (WaterBias + MeadowBias > 0.98f)
        {
            TryCreateWaterGardenAt(RandomFlatColumn(false, 0, 5, 3), false, false);
        }

        CreateInitialRoadNetwork();
        SeedInitialLandscapePrecision();
        SeedInitialSemanticSceneDetails();
        EnsurePrimaryTraversalZone();
        SpawnWispCluster(GridToWorldPosition(0f, surfaceHeights[new Vector2Int(0, 0)] + 3.5f, 0f), 5);
    }

    private void PositionPlayerAtSpawn()
    {
        if (IsBackroomsWorld)
        {
            PositionPlayerAtBackroomsSpawn();
            return;
        }
        Vector2Int spawnColumn = FindSpawnColumn();
        int surfaceY = surfaceHeights.TryGetValue(spawnColumn, out int height) ? height : WaterLevel + 2;
        playerRoot.position = GridToWorldPosition(spawnColumn.x, surfaceY + 4f, spawnColumn.y);
    }

    private void RunEvolutionPulse()
    {
        evolutionStage++;
        string latestMessage = "世界又悄悄提升了一个版本。";
        BeginBlockMutation();
        try
        {
            bool expanded = TryExpandWorld(out latestMessage);
            float densityPressure = SceneryDensityPressure;
            int operations = Mathf.Min(7, 3 + evolutionStage / 3 + (expanded ? 2 : 0));
            if (densityPressure > 0.64f)
            {
                operations = Mathf.Max(3, operations - Mathf.RoundToInt((densityPressure - 0.64f) * 5f));
            }

            if (!expanded)
            {
                latestMessage = "世界又悄悄提升了一个版本。";
            }

            for (int i = 0; i < operations; i++)
            {
                if (TryApplyDensityReliefEvolution(out latestMessage) && ShouldThrottleSceneryGrowth(0.82f))
                {
                    continue;
                }

                bool throttleScenery = ShouldThrottleSceneryGrowth();
                if (!throttleScenery && TryApplyKeywordDrivenEvolution(out latestMessage))
                {
                    continue;
                }

                if (!throttleScenery && TryApplyReferenceGuidedEvolution(out latestMessage))
                {
                    continue;
                }

                if (!throttleScenery && TryApplyNoveltyDrivenEvolution(out latestMessage))
                {
                    continue;
                }

                if (!throttleScenery && TryApplySemanticContentEvolution(out latestMessage))
                {
                    continue;
                }

                int roll = random.Next(100);
                bool success;

                if (throttleScenery)
                {
                    if (roll > 70)
                    {
                        success = TryEnhanceEnvironmentPrecision(out latestMessage);
                    }
                    else if (roll > 40)
                    {
                        success = TryCreateRoad(out latestMessage);
                    }
                    else if (roll > 18)
                    {
                        success = TryShapeWalkableTerrace(out latestMessage);
                    }
                    else if (buildings.Count > 0)
                    {
                        success = TryRefineExistingBuilding(out latestMessage);
                    }
                    else
                    {
                        success = TryEnhanceEnvironmentPrecision(out latestMessage);
                    }
                }
                else if (evolutionStage >= 10 && roll > 98)
                {
                    success = TrySpawnFloatingIsland(out latestMessage);
                }
                else if (buildings.Count > 0 && roll > 86)
                {
                    success = TryRefineExistingBuilding(out latestMessage);
                }
                else if (roll > 72)
                {
                    success = TryCreateLivingBuilding(out latestMessage);
                }
                else if (roll > 60)
                {
                    success = TryCreateTerracedSanctuary(out latestMessage);
                }
                else if (roll > 48)
                {
                    success = AllowsWaterfallFeatures
                        ? TryCreateWaterfall(out latestMessage)
                        : (TryCreateBoulderField(out latestMessage) || TryRaiseTerrain(out latestMessage));
                }
                else if (roll > 40)
                {
                    success = TryCreateRoad(out latestMessage);
                }
                else if (roll > 33)
                {
                    success = TryEnhanceEnvironmentPrecision(out latestMessage);
                }
                else if (roll > 30)
                {
                    success = TryCreateBoulderField(out latestMessage);
                }
                else if (roll > 22)
                {
                    success = TrySpawnMonster(out latestMessage);
                }
                else if (roll > 16)
                {
                    success = TryCreateStatue(out latestMessage);
                }
                else if (roll > 10)
                {
                    success = TryBuildCrystalSpire(out latestMessage);
                }
                else if (roll > 6)
                {
                    success = TryRaiseTerrain(out latestMessage);
                }
                else if (roll > 2)
                {
                    success = AllowsDenseForest
                        ? TryGrowGrove(out latestMessage)
                        : (AllowsRareOasis ? TryCreateWaterGarden(out latestMessage) : TryEnhanceEnvironmentPrecision(out latestMessage));
                }
                else
                {
                    success = AllowsMeadowGrowth
                        ? TrySpreadMeadow(out latestMessage)
                        : (AllowsRareOasis ? TryCreateWaterGarden(out latestMessage) : TryEnhanceEnvironmentPrecision(out latestMessage));
                }

                if (!success && buildings.Count > 0)
                {
                    success = TryRefineExistingBuilding(out latestMessage);
                }

                if (!success)
                {
                    TryRaiseTerrain(out latestMessage);
                }
            }
        }
        finally
        {
            EndBlockMutation();
        }

        EnsureMonsterPopulation(false);

        if (evolutionStage % 2 == 0 && buildings.Count > 0)
        {
            EvolvingBuilding focus = buildings[random.Next(buildings.Count)];
            SpawnWispCluster(
                GridToWorldPosition(focus.Center.x, focus.BaseY + focus.Height + focus.Refinement + 2.4f, focus.Center.y),
                random.Next(2, 5));
        }

        MarkDirty();
        SetStatus(latestMessage, 5.5f);
    }

    private void CreateMaterials()
    {
        materials[VoxelBlockType.Grass] = CreateLitMaterial(new Color(0.38f, 0.74f, 0.29f), 0.04f, false);
        materials[VoxelBlockType.Dirt] = CreateLitMaterial(new Color(0.48f, 0.3f, 0.16f), 0.02f, false);
        materials[VoxelBlockType.Stone] = CreateLitMaterial(new Color(0.54f, 0.58f, 0.63f), 0.05f, false);
        materials[VoxelBlockType.Sand] = CreateLitMaterial(new Color(0.87f, 0.79f, 0.55f), 0.06f, false);
        materials[VoxelBlockType.Water] = CreateLitMaterial(new Color(0.2f, 0.55f, 0.92f), 0.8f, true);
        materials[VoxelBlockType.Wood] = CreateLitMaterial(new Color(0.47f, 0.31f, 0.14f), 0.04f, false);
        materials[VoxelBlockType.Leaves] = CreateLitMaterial(new Color(0.27f, 0.58f, 0.22f), 0.02f, false);
        materials[VoxelBlockType.Crystal] = CreateLitMaterial(new Color(0.4f, 0.95f, 1f), 0.25f, true);
        materials[VoxelBlockType.Moss] = CreateLitMaterial(new Color(0.3f, 0.62f, 0.36f), 0.04f, false);
        materials[VoxelBlockType.Bloom] = CreateLitMaterial(new Color(1f, 0.62f, 0.76f), 0.12f, true);
        materials[VoxelBlockType.Glowstone] = CreateLitMaterial(new Color(1f, 0.85f, 0.38f), 0.18f, true);
        materials[VoxelBlockType.Brick] = CreateLitMaterial(new Color(0.74f, 0.56f, 0.5f), 0.05f, false);
        materials[VoxelBlockType.Slate] = CreateLitMaterial(new Color(0.24f, 0.28f, 0.33f), 0.12f, false);
        materials[VoxelBlockType.Marble] = CreateLitMaterial(new Color(0.86f, 0.86f, 0.82f), 0.18f, false);
        materials[VoxelBlockType.Basalt] = CreateLitMaterial(new Color(0.16f, 0.18f, 0.2f), 0.06f, false);
        materials[VoxelBlockType.Path] = CreateLitMaterial(new Color(0.43f, 0.38f, 0.33f), 0.03f, false);
        if (EnableAtmosphericWisps)
        {
            wispMaterial = CreateLitMaterial(new Color(0.92f, 1f, 0.65f), 0.2f, true);
        }
    }

    private void UpdateMaterialPaletteForCurrentWorld()
    {
        float arid = Mathf.Clamp01(SandBias * 0.72f + Aridity * 0.28f);
        float lush = Mathf.Clamp01(ForestBias * 0.58f + WaterBias * 0.42f);
        float coastal = IsCoastalWorld ? 1f : Mathf.Clamp01(WaterBias * 0.42f);
        float volcanic = IsVolcanicWorld ? 1f : 0f;
        float frozen = IsFrozenWorld ? 1f : 0f;
        float urban = Mathf.Clamp01(SettlementDensity * 0.68f + VehicleDensity * 0.32f);
        float classical = Mathf.Clamp01(ClassicalBias * 0.72f + Monumentality * 0.28f);

        Color grass = Color.Lerp(new Color(0.34f, 0.73f, 0.34f), new Color(0.58f, 0.64f, 0.28f), arid);
        grass = Color.Lerp(grass, new Color(0.3f, 0.79f, 0.45f), lush * 0.35f);
        grass = Color.Lerp(grass, new Color(0.47f, 0.68f, 0.63f), frozen * 0.55f);

        Color dirt = Color.Lerp(new Color(0.5f, 0.31f, 0.17f), new Color(0.63f, 0.42f, 0.22f), arid * 0.7f);
        Color stone = Color.Lerp(new Color(0.53f, 0.58f, 0.64f), new Color(0.71f, 0.61f, 0.47f), arid * 0.45f);
        stone = Color.Lerp(stone, new Color(0.4f, 0.37f, 0.41f), volcanic * 0.65f);
        stone = Color.Lerp(stone, new Color(0.74f, 0.81f, 0.88f), frozen * 0.35f);

        Color sand = Color.Lerp(new Color(0.87f, 0.79f, 0.55f), new Color(0.95f, 0.77f, 0.44f), arid);
        sand = Color.Lerp(sand, new Color(0.93f, 0.86f, 0.68f), coastal * 0.28f);

        Color water = Color.Lerp(new Color(0.18f, 0.54f, 0.92f), new Color(0.18f, 0.73f, 0.78f), coastal * 0.65f);
        water = Color.Lerp(water, new Color(0.32f, 0.63f, 0.97f), frozen * 0.52f);
        water = Color.Lerp(water, new Color(0.14f, 0.44f, 0.66f), volcanic * 0.22f);

        Color wood = Color.Lerp(new Color(0.49f, 0.32f, 0.14f), new Color(0.68f, 0.44f, 0.22f), arid * 0.4f);
        wood = Color.Lerp(wood, new Color(0.43f, 0.29f, 0.18f), frozen * 0.2f);

        Color leaves = Color.Lerp(new Color(0.24f, 0.57f, 0.22f), new Color(0.61f, 0.67f, 0.31f), arid);
        leaves = Color.Lerp(leaves, new Color(0.26f, 0.67f, 0.48f), coastal * 0.42f);
        leaves = Color.Lerp(leaves, new Color(0.48f, 0.66f, 0.62f), frozen * 0.5f);

        Color crystal = Color.Lerp(new Color(0.39f, 0.95f, 1f), new Color(0.57f, 0.8f, 1f), frozen * 0.75f);
        crystal = Color.Lerp(crystal, new Color(0.42f, 0.86f, 0.92f), coastal * 0.35f);

        Color moss = Color.Lerp(new Color(0.29f, 0.63f, 0.37f), new Color(0.58f, 0.67f, 0.28f), arid);
        moss = Color.Lerp(moss, new Color(0.36f, 0.72f, 0.54f), lush * 0.25f);

        Color bloom = Color.Lerp(new Color(1f, 0.62f, 0.76f), new Color(1f, 0.74f, 0.34f), arid * 0.45f);
        bloom = Color.Lerp(bloom, new Color(0.78f, 0.68f, 1f), frozen * 0.48f);
        bloom = Color.Lerp(bloom, new Color(1f, 0.54f, 0.62f), volcanic * 0.3f);

        Color glowstone = Color.Lerp(new Color(1f, 0.85f, 0.38f), new Color(1f, 0.58f, 0.24f), volcanic * 0.55f);
        glowstone = Color.Lerp(glowstone, new Color(0.92f, 0.86f, 0.54f), classical * 0.2f);

        Color brick = Color.Lerp(new Color(0.74f, 0.56f, 0.5f), new Color(0.82f, 0.64f, 0.45f), arid * 0.45f);
        brick = Color.Lerp(brick, new Color(0.64f, 0.45f, 0.43f), urban * 0.35f);
        brick = Color.Lerp(brick, new Color(0.89f, 0.83f, 0.74f), classical * 0.28f);

        Color slate = Color.Lerp(new Color(0.24f, 0.28f, 0.33f), new Color(0.27f, 0.33f, 0.39f), coastal * 0.32f);
        slate = Color.Lerp(slate, new Color(0.36f, 0.38f, 0.43f), urban * 0.4f);
        slate = Color.Lerp(slate, new Color(0.29f, 0.26f, 0.3f), volcanic * 0.4f);

        Color marble = Color.Lerp(new Color(0.86f, 0.86f, 0.82f), new Color(0.93f, 0.9f, 0.8f), classical * 0.5f);
        marble = Color.Lerp(marble, new Color(0.82f, 0.88f, 0.94f), frozen * 0.42f);

        Color basalt = Color.Lerp(new Color(0.16f, 0.18f, 0.2f), new Color(0.14f, 0.12f, 0.13f), volcanic * 0.7f);
        basalt = Color.Lerp(basalt, new Color(0.2f, 0.22f, 0.27f), frozen * 0.2f);

        Color path = Color.Lerp(new Color(0.43f, 0.38f, 0.33f), new Color(0.57f, 0.46f, 0.28f), arid * 0.55f);
        path = Color.Lerp(path, new Color(0.5f, 0.46f, 0.42f), urban * 0.35f);

        ApplyMaterialColor(VoxelBlockType.Grass, grass, 0f);
        ApplyMaterialColor(VoxelBlockType.Dirt, dirt, 0f);
        ApplyMaterialColor(VoxelBlockType.Stone, stone, 0f);
        ApplyMaterialColor(VoxelBlockType.Sand, sand, 0f);
        ApplyMaterialColor(VoxelBlockType.Water, water, 1.65f);
        ApplyMaterialColor(VoxelBlockType.Wood, wood, 0f);
        ApplyMaterialColor(VoxelBlockType.Leaves, leaves, 0f);
        ApplyMaterialColor(VoxelBlockType.Crystal, crystal, 1.85f);
        ApplyMaterialColor(VoxelBlockType.Moss, moss, 0f);
        ApplyMaterialColor(VoxelBlockType.Bloom, bloom, 1.9f);
        ApplyMaterialColor(VoxelBlockType.Glowstone, glowstone, 2.1f);
        ApplyMaterialColor(VoxelBlockType.Brick, brick, 0f);
        ApplyMaterialColor(VoxelBlockType.Slate, slate, 0f);
        ApplyMaterialColor(VoxelBlockType.Marble, marble, 0.18f);
        ApplyMaterialColor(VoxelBlockType.Basalt, basalt, 0f);
        ApplyMaterialColor(VoxelBlockType.Path, path, 0f);
    }

    private void ApplyMaterialColor(VoxelBlockType type, Color color, float emissionIntensity)
    {
        if (!materials.TryGetValue(type, out Material material) || material == null)
        {
            return;
        }

        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }

        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
        }

        if (material.HasProperty("_EmissionColor"))
        {
            if (emissionIntensity > 0.01f)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emissionIntensity);
            }
            else
            {
                material.SetColor("_EmissionColor", Color.black);
            }
        }
    }

    private Material CreateLitMaterial(Color color, float smoothness, bool emissive)
    {
        // Addressable material dependencies retain the opaque and emission shader variants.
        Material material = new Material(WorldAssets.GetLitTemplate(emissive));

        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }

        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
        }

        if (material.HasProperty("_Smoothness"))
        {
            material.SetFloat("_Smoothness", smoothness);
        }

        if (material.HasProperty("_EmissionColor"))
        {
            if (emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 1.7f);
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
            }
        }

        return material;
    }

    private void UpdateSky()
    {
        if (IsBackroomsWorld)
        {
            UpdateBackroomsAtmosphere();
            return;
        }
        if (sun == null || playerCamera == null)
        {
            return;
        }

        float cycle = Mathf.Repeat(worldAge * 0.025f, 1f);
        float daylight = Mathf.Clamp01(Mathf.Sin((cycle - 0.25f) * Mathf.PI * 2f) * 0.5f + 0.5f);
        float evolutionGlow = Mathf.Clamp01(evolutionStage / 14f);
        Color nightColor = new Color(0.06f, 0.11f, 0.2f);
        Color dayColor = new Color(0.44f, 0.74f, 0.98f);
        Color fogDay = new Color(0.66f, 0.83f, 0.95f);

        if (IsAridWorld)
        {
            dayColor = Color.Lerp(dayColor, new Color(0.92f, 0.76f, 0.47f), 0.38f);
            fogDay = Color.Lerp(fogDay, new Color(0.94f, 0.82f, 0.63f), 0.44f);
        }

        if (IsCoastalWorld)
        {
            dayColor = Color.Lerp(dayColor, new Color(0.38f, 0.84f, 0.92f), 0.32f);
            fogDay = Color.Lerp(fogDay, new Color(0.74f, 0.9f, 0.96f), 0.3f);
        }

        if (IsVolcanicWorld)
        {
            nightColor = Color.Lerp(nightColor, new Color(0.18f, 0.08f, 0.08f), 0.55f);
            dayColor = Color.Lerp(dayColor, new Color(0.72f, 0.63f, 0.72f), 0.28f);
        }

        if (IsFrozenWorld)
        {
            dayColor = Color.Lerp(dayColor, new Color(0.66f, 0.8f, 1f), 0.46f);
            fogDay = Color.Lerp(fogDay, new Color(0.84f, 0.92f, 0.99f), 0.42f);
        }

        Color skyColor = Color.Lerp(nightColor, dayColor, daylight);
        skyColor = Color.Lerp(skyColor, new Color(0.57f, 0.8f, 0.74f), evolutionGlow * 0.18f);
        skyColor = Color.Lerp(skyColor, new Color(1f, 0.64f, 0.46f), Mathf.Pow(1f - daylight, 1.8f) * 0.22f);

        playerCamera.backgroundColor = skyColor;
        RenderSettings.fogColor = Color.Lerp(new Color(0.05f, 0.09f, 0.16f), fogDay, daylight);
        RenderSettings.ambientIntensity = Mathf.Lerp(0.35f, 1.15f, daylight);
        RenderSettings.fogDensity = Mathf.Lerp(0.018f, 0.0085f, daylight) * (IsAridWorld ? 1.08f : (IsCoastalWorld ? 1.04f : 1f));

        sun.transform.rotation = Quaternion.Euler(cycle * 360f - 90f, -32f, 0f);
        sun.intensity = Mathf.Lerp(0.2f, 1.8f, daylight);
        sun.color = Color.Lerp(new Color(0.42f, 0.57f, 0.92f), new Color(1f, 0.95f, 0.85f), daylight);
        if (IsAridWorld)
        {
            sun.color = Color.Lerp(sun.color, new Color(1f, 0.86f, 0.64f), 0.28f);
        }
        else if (IsFrozenWorld)
        {
            sun.color = Color.Lerp(sun.color, new Color(0.84f, 0.9f, 1f), 0.24f);
        }
    }

    private void UpdateWisps()
    {
        if (!EnableAtmosphericWisps)
        {
            ClearRuntimeWisps();
            return;
        }

        for (int i = wisps.Count - 1; i >= 0; i--)
        {
            Wisp wisp = wisps[i];
            if (wisp.Transform == null)
            {
                wisps.RemoveAt(i);
                continue;
            }

            float angle = worldAge * wisp.Speed + wisp.Phase;
            Vector3 offset = new Vector3(
                Mathf.Cos(angle) * wisp.Radius,
                Mathf.Sin(angle * 1.7f) * 0.45f + wisp.HeightOffset,
                Mathf.Sin(angle) * wisp.Radius);
            wisp.Transform.position = wisp.Center + offset;
        }
    }

    private void SpawnWispCluster(Vector3 origin, int count)
    {
        if (!EnableAtmosphericWisps || count <= 0 || worldRoot == null || wispMaterial == null)
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            GameObject orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "Wisp";
            orb.transform.SetParent(worldRoot, false);
            orb.transform.localScale = Vector3.one * Mathf.Lerp(0.14f, 0.24f, (float)random.NextDouble());
            orb.transform.position = origin + new Vector3(
                Mathf.Lerp(-1.2f, 1.2f, (float)random.NextDouble()),
                Mathf.Lerp(-0.4f, 0.8f, (float)random.NextDouble()),
                Mathf.Lerp(-1.2f, 1.2f, (float)random.NextDouble()));

            if (orb.TryGetComponent(out Collider collider))
            {
                collider.enabled = false;
                Destroy(collider);
            }

            if (orb.TryGetComponent(out Renderer renderer))
            {
                renderer.sharedMaterial = wispMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            wisps.Add(new Wisp
            {
                Transform = orb.transform,
                Center = origin,
                Radius = Mathf.Lerp(0.6f, 1.6f, (float)random.NextDouble()),
                HeightOffset = Mathf.Lerp(0.3f, 1.1f, (float)random.NextDouble()),
                Speed = Mathf.Lerp(0.7f, 1.35f, (float)random.NextDouble()),
                Phase = Mathf.Lerp(0f, Mathf.PI * 2f, (float)random.NextDouble())
            });
        }
    }

    private void ClearRuntimeWisps()
    {
        if (wisps.Count == 0)
        {
            return;
        }

        for (int i = wisps.Count - 1; i >= 0; i--)
        {
            if (wisps[i].Transform != null)
            {
                Destroy(wisps[i].Transform.gameObject);
            }
        }

        wisps.Clear();
    }

    private void SetStatus(string message, float duration)
    {
        statusMessage = message;
        statusMessageTimer = duration;
    }

    private void EnsureGuiStyles()
    {
        if (titleStyle != null)
        {
            return;
        }

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor = Color.white;

        bodyStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14
        };
        bodyStyle.normal.textColor = Color.white;

        compactWrapStyle = new GUIStyle(bodyStyle)
        {
            fontSize = 12,
            wordWrap = true
        };
    }

    public Material GetSharedMaterial(VoxelBlockType type)
    {
        return materials.TryGetValue(type, out Material material) ? material : null;
    }

    private static string GetDisplayName(VoxelBlockType type)
    {
        return type switch
        {
            VoxelBlockType.Grass => "草方块",
            VoxelBlockType.Dirt => "泥土",
            VoxelBlockType.Stone => "石头",
            VoxelBlockType.Sand => "沙子",
            VoxelBlockType.Water => "水",
            VoxelBlockType.Wood => "木头",
            VoxelBlockType.Leaves => "树叶",
            VoxelBlockType.Crystal => "晶体",
            VoxelBlockType.Moss => "青苔",
            VoxelBlockType.Bloom => "花簇",
            VoxelBlockType.Glowstone => "辉石",
            VoxelBlockType.Brick => "砖石",
            VoxelBlockType.Slate => "板岩",
            VoxelBlockType.Marble => "大理石",
            VoxelBlockType.Basalt => "玄武岩",
            VoxelBlockType.Path => "道路",
            _ => "方块"
        };
    }

    private static void SetLayerRecursively(GameObject root, int layer)
    {
        root.layer = layer;
        for (int i = 0; i < root.transform.childCount; i++)
        {
            SetLayerRecursively(root.transform.GetChild(i).gameObject, layer);
        }
    }
}
