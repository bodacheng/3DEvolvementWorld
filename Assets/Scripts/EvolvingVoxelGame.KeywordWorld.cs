using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class EvolvingVoxelGame
{
    private const string DefaultWorldKeyword = "森林山谷";

    [Serializable]
    private sealed class KeywordWorldProfileData
    {
        public string keyword = DefaultWorldKeyword;
        public string summary = "林地 / 河谷 / 道路";
        public float mountainBias = 0.52f;
        public float waterBias = 0.46f;
        public float forestBias = 0.62f;
        public float sandBias = 0.18f;
        public float ruinBias = 0.34f;
        public float pathBias = 0.52f;
        public float bloomBias = 0.48f;
        public float waterfallBias = 0.44f;
        public float meadowBias = 0.5f;
        public float creatureDensity = 0.46f;
        public string climateArchetype = "temperate";
        public string biomeArchetype = "lush-valley";
        public string civilizationTheme = "frontier";
        public string terrainLanguage = "rolling-hills";
        public string floraTheme = "temperate-grove";
        public string mobilityTheme = "footpath";
        public string iconographyTheme = "frontier-marker";
        public float aridity = 0.35f;
        public float vegetationDensity = 0.62f;
        public float monumentality = 0.34f;
        public float settlementDensity = 0.28f;
        public float propDensity = 0.34f;
        public float vehicleDensity = 0.06f;
        public float succulentDensity = 0.04f;
        public float classicalBias = 0.04f;
        public float oasisBias = 0.08f;
        public float duneBias = 0.18f;
        public float canyonBias = 0.28f;
        public bool forbidDenseForest;
        public bool forbidMeadow;
        public bool forbidWaterfall;
        public bool preferMonuments;
        public bool preferSandstoneStructures;
        public AlbumDreamProfile albumDream;
    }

    private enum WorldSessionState
    {
        MainMenu,
        Generating,
        InWorld
    }

    private WorldSessionState sessionState = WorldSessionState.MainMenu;
    private KeywordWorldProfileData keywordProfile = CreateDefaultKeywordProfile(DefaultWorldKeyword);
    private string menuKeywordInput = DefaultWorldKeyword;
    private string menuMessage = "输入关键词后，程序会分析场景线索并据此生成世界。";
    private bool hasSavedWorldSnapshot;
    private string savedWorldKeyword = string.Empty;
    private string savedWorldSummary = string.Empty;
    private float savedWorldAge;
    private int savedWorldStage;
    private int savedWorldRadius;
    private bool savedWorldIsAlbumDream;

    private string CurrentWorldKeyword => keywordProfile != null && !string.IsNullOrWhiteSpace(keywordProfile.keyword)
        ? keywordProfile.keyword
        : DefaultWorldKeyword;

    private string CurrentWorldSummary => keywordProfile != null && !string.IsNullOrWhiteSpace(keywordProfile.summary)
        ? keywordProfile.summary
        : "林地 / 河谷 / 道路";

    private string ClimateArchetype => string.IsNullOrWhiteSpace(keywordProfile?.climateArchetype) ? "temperate" : keywordProfile.climateArchetype;
    private string BiomeArchetype => string.IsNullOrWhiteSpace(keywordProfile?.biomeArchetype) ? "lush-valley" : keywordProfile.biomeArchetype;
    private string CivilizationTheme => string.IsNullOrWhiteSpace(keywordProfile?.civilizationTheme) ? "frontier" : keywordProfile.civilizationTheme;
    private string TerrainLanguage => string.IsNullOrWhiteSpace(keywordProfile?.terrainLanguage) ? "rolling-hills" : keywordProfile.terrainLanguage;
    private string FloraTheme => string.IsNullOrWhiteSpace(keywordProfile?.floraTheme) ? "temperate-grove" : keywordProfile.floraTheme;
    private string MobilityTheme => string.IsNullOrWhiteSpace(keywordProfile?.mobilityTheme) ? "footpath" : keywordProfile.mobilityTheme;
    private string IconographyTheme => string.IsNullOrWhiteSpace(keywordProfile?.iconographyTheme) ? "frontier-marker" : keywordProfile.iconographyTheme;
    private float Aridity => keywordProfile?.aridity ?? 0.35f;
    private float VegetationDensity => keywordProfile?.vegetationDensity ?? 0.62f;
    private float Monumentality => keywordProfile?.monumentality ?? 0.34f;
    private float SettlementDensity => keywordProfile?.settlementDensity ?? 0.28f;
    private float PropDensity => keywordProfile?.propDensity ?? 0.34f;
    private float VehicleDensity => keywordProfile?.vehicleDensity ?? 0.06f;
    private float SucculentDensity => keywordProfile?.succulentDensity ?? 0.04f;
    private float ClassicalBias => keywordProfile?.classicalBias ?? 0.04f;
    private float OasisBias => keywordProfile?.oasisBias ?? 0.08f;
    private float DuneBias => keywordProfile?.duneBias ?? 0.18f;
    private float CanyonBias => keywordProfile?.canyonBias ?? 0.28f;
    private bool ForbidDenseForest => keywordProfile?.forbidDenseForest ?? false;
    private bool ForbidMeadow => keywordProfile?.forbidMeadow ?? false;
    private bool ForbidWaterfall => keywordProfile?.forbidWaterfall ?? false;
    private bool PreferMonuments => keywordProfile?.preferMonuments ?? false;
    private bool PreferSandstoneStructures => keywordProfile?.preferSandstoneStructures ?? false;
    private bool IsHyperAridWorld => ClimateArchetype == "hyper-arid" || BiomeArchetype == "dune-desert" || Aridity >= 0.82f;
    private bool IsAridWorld => IsHyperAridWorld || ClimateArchetype == "arid" || Aridity >= 0.68f || SandBias >= 0.72f;
    private bool IsEgyptianDesertWorld => CivilizationTheme == "ancient-egypt";
    private bool IsCoastalWorld => ProfileIsCoastal(keywordProfile);
    private bool IsWetlandWorld => ProfileIsWetland(keywordProfile);
    private bool IsVolcanicWorld => ProfileIsVolcanic(keywordProfile);
    private bool IsFrozenWorld => ProfileIsFrozen(keywordProfile);
    private bool IsUrbanWorld => ProfileIsUrban(keywordProfile);
    private bool SupportsRoadVehicles => ProfileSupportsRoadVehicles(keywordProfile);
    private bool SupportsSucculentFlora => ProfileSupportsSucculentFlora(keywordProfile);
    private bool PrefersClassicalSculpture => ProfilePrefersClassicalSculpture(keywordProfile);
    private bool AllowsDenseForest => !ForbidDenseForest && VegetationDensity > 0.2f;
    private bool AllowsMeadowGrowth => !ForbidMeadow && VegetationDensity > 0.16f;
    private bool AllowsWaterfallFeatures => !ForbidWaterfall && WaterBias > 0.18f;
    private bool AllowsRareOasis => OasisBias > 0.32f;

    private float MountainBias
    {
        get
        {
            float value = keywordProfile?.mountainBias ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value = Mathf.Lerp(value, 0.18f + CanyonBias * 0.55f, 0.62f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private float WaterBias
    {
        get
        {
            float value = keywordProfile?.waterBias ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value = Mathf.Min(value, 0.12f + OasisBias * 0.28f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private float ForestBias
    {
        get
        {
            float value = Mathf.Lerp(keywordProfile?.forestBias ?? 0.5f, VegetationDensity, 0.55f);
            if (ForbidDenseForest || IsHyperAridWorld)
            {
                value *= 0.08f;
            }

            return Mathf.Clamp01(value);
        }
    }

    private float SandBias
    {
        get
        {
            float value = Mathf.Max(keywordProfile?.sandBias ?? 0.2f, Aridity * 0.62f + DuneBias * 0.38f);
            if (IsHyperAridWorld)
            {
                value = Mathf.Max(value, 0.88f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private float RuinBias
    {
        get
        {
            float value = Mathf.Max(keywordProfile?.ruinBias ?? 0.35f, Monumentality * 0.68f);
            if (PreferMonuments)
            {
                value = Mathf.Max(value, 0.72f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private float PathBias
    {
        get
        {
            float value = keywordProfile?.pathBias ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value = Mathf.Max(value, 0.42f + Monumentality * 0.24f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private float BloomBias
    {
        get
        {
            float value = keywordProfile?.bloomBias ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value *= 0.08f;
            }

            return Mathf.Clamp01(value);
        }
    }

    private float WaterfallBias
    {
        get
        {
            if (ForbidWaterfall)
            {
                return 0f;
            }

            float value = keywordProfile?.waterfallBias ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value *= 0.04f;
            }

            return Mathf.Clamp01(value);
        }
    }

    private float MeadowBias
    {
        get
        {
            float value = Mathf.Lerp(keywordProfile?.meadowBias ?? 0.5f, VegetationDensity, 0.38f);
            if (ForbidMeadow || IsHyperAridWorld)
            {
                value *= 0.06f;
            }

            return Mathf.Clamp01(value);
        }
    }

    private float CreatureDensityBias
    {
        get
        {
            float value = keywordProfile?.creatureDensity ?? 0.5f;
            if (IsHyperAridWorld)
            {
                value = Mathf.Lerp(value, 0.28f, 0.4f);
            }

            return Mathf.Clamp01(value);
        }
    }

    private void InitializeStartupMenu()
    {
        sessionState = WorldSessionState.MainMenu;
        hasLoadedWorld = false;
        menuKeywordInput = DefaultWorldKeyword;
        menuMessage = "输入关键词后，程序会分析场景线索并据此生成世界。";
        RefreshSavedWorldSnapshot();
        SetGameplayMode(false);
    }

    private void RefreshSavedWorldSnapshot()
    {
        hasSavedWorldSnapshot = false;
        savedWorldKeyword = string.Empty;
        savedWorldSummary = string.Empty;
        savedWorldAge = 0f;
        savedWorldStage = 0;
        savedWorldRadius = 0;
        savedWorldIsAlbumDream = false;

        if (string.IsNullOrWhiteSpace(savePath) || !File.Exists(savePath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(savePath);
            PersistentWorldData data = JsonUtility.FromJson<PersistentWorldData>(json);
            if (data == null || ((data.blocks == null || data.blocks.Count == 0) && data.backrooms == null))
            {
                return;
            }

            KeywordWorldProfileData snapshotProfile = data.keywordProfile ?? CreateDefaultKeywordProfile(DefaultWorldKeyword);
            hasSavedWorldSnapshot = true;
            savedWorldKeyword = string.IsNullOrWhiteSpace(snapshotProfile.keyword) ? DefaultWorldKeyword : snapshotProfile.keyword;
            savedWorldSummary = string.IsNullOrWhiteSpace(snapshotProfile.summary) ? "未记录主题摘要" : snapshotProfile.summary;
            savedWorldAge = data.worldAge;
            savedWorldStage = data.evolutionStage;
            savedWorldRadius = data.currentWorldRadius;
            savedWorldIsAlbumDream = AlbumDreamAnalysis.Sanitize(data.keywordProfile?.albumDream) != null;
            if (string.IsNullOrWhiteSpace(menuKeywordInput) || menuKeywordInput == DefaultWorldKeyword)
            {
                menuKeywordInput = savedWorldKeyword;
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to read saved world snapshot: {exception.Message}");
        }
    }

    private void DrawStartupMenu()
    {
        EnsureGuiStyles();
        if (albumDreamImportState != AlbumDreamImportState.Closed)
        {
            DrawAlbumDreamMenu();
            return;
        }

        Rect panelRect = new Rect(Screen.width * 0.5f - 310f, Screen.height * 0.5f - 242f, 620f, 484f);
        GUI.color = new Color(0f, 0f, 0f, 0.56f);
        GUI.Box(panelRect, GUIContent.none);
        GUI.color = Color.white;

        GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 24f, 520f, 30f), "Keyword Scenic World", titleStyle);
        GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 58f, 560f, 22f), "输入一个关键词，程序会按相关场景特征生成世界。", bodyStyle);
        GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 84f, 560f, 22f), "示例：雪山神殿 / 海岸灯塔 / 沙漠遗迹 / 后室 / backrooms", bodyStyle);

        GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 122f, 140f, 22f), "新世界关键词", bodyStyle);
        menuKeywordInput = GUI.TextField(new Rect(panelRect.x + 24f, panelRect.y + 148f, 420f, 32f), menuKeywordInput ?? string.Empty);

        bool isBusy = sessionState == WorldSessionState.Generating;
        GUI.enabled = !isBusy && !string.IsNullOrWhiteSpace(menuKeywordInput);
        if (GUI.Button(new Rect(panelRect.x + 460f, panelRect.y + 148f, 136f, 32f), "按关键词生成"))
        {
            StartCoroutine(GenerateWorldFromKeywordCoroutine(menuKeywordInput));
        }

        GUI.enabled = !isBusy && hasSavedWorldSnapshot;
        if (GUI.Button(new Rect(panelRect.x + 24f, panelRect.y + 206f, 208f, 34f), "进入上次世界"))
        {
            ContinueFromSavedWorld();
        }

        GUI.enabled = !isBusy;
        if (GUI.Button(new Rect(panelRect.x + 250f, panelRect.y + 206f, 346f, 34f), "生成后室 · 无限迷宫（离线可用）"))
        {
            menuKeywordInput = "后室";
            StartCoroutine(GenerateWorldFromKeywordCoroutine(menuKeywordInput));
        }

        GUI.enabled = true;
        GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 252f, 560f, 24f), isBusy ? "正在分析关键词与场景特征，请稍等..." : menuMessage, bodyStyle);

        if (hasSavedWorldSnapshot)
        {
            GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 294f, 560f, 22f), $"上次世界关键词 {savedWorldKeyword}", bodyStyle);
            GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 318f, 560f, 22f), $"主题摘要 {savedWorldSummary}", bodyStyle);
            GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 342f, 560f, 22f), $"世界年龄 {savedWorldAge:0.0}s   阶段 {savedWorldStage}   半径 {savedWorldRadius}", bodyStyle);
        }
        else
        {
            GUI.Label(new Rect(panelRect.x + 24f, panelRect.y + 304f, 560f, 22f), "还没有找到上次生成世界的存档。", bodyStyle);
        }
        GUI.enabled = !isBusy && AlbumPhotoImportBridge.IsAvailable;
        if (GUI.Button(new Rect(panelRect.x + 24f, panelRect.y + 382f, 572f, 38f), "从相册生成 · 私人梦境"))
        {
            OpenAlbumDreamMenu();
        }
        GUI.enabled = !isBusy;
        // Keep cleanup available even after a normal world replaced the main
        // save: an earlier dream can still be present in the backup file.
        if (GUI.Button(new Rect(panelRect.x + 24f, panelRect.y + 434f, 240f, 28f), "删除相册梦境存档及线索"))
        {
            ForgetAlbumDreamData();
        }
        GUI.enabled = true;
        GUI.Label(new Rect(panelRect.x + 278f, panelRect.y + 436f, 320f, 24f), "相册梦境只在本机处理", bodyStyle);
    }

    private IEnumerator GenerateWorldFromKeywordCoroutine(string requestedKeyword)
    {
        string normalizedKeyword = NormalizeKeyword(requestedKeyword);
        sessionState = WorldSessionState.Generating;
        menuMessage = $"正在为“{normalizedKeyword}”搜集真实场景特征...";
        SetGameplayMode(false);

        KeywordWorldProfileData resolvedProfile = null;
        if (IsBackroomsKeyword(normalizedKeyword))
        {
            resolvedProfile = CreateBackroomsKeywordProfile(normalizedKeyword);
            yield return null;
        }
        else
        {
            yield return ResolveKeywordProfileCoroutine(normalizedKeyword, profile => resolvedProfile = profile);
        }
        resolvedProfile ??= CreateDefaultKeywordProfile(normalizedKeyword);

        try
        {
            BuildWorldFromKeywordProfile(resolvedProfile, true);
            menuMessage = $"已经进入“{resolvedProfile.keyword}”世界。";
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to generate keyword world: {exception.Message}");
            menuMessage = $"没能完成“{resolvedProfile.keyword}”世界的生成，请再试一次。";
            RefreshSavedWorldSnapshot();
        }
    }

    private void ContinueFromSavedWorld()
    {
        StopReferenceActivity();
        if (!TryLoadPersistentWorld())
        {
            menuMessage = "没有成功载入上次世界，请重新生成一个新世界。";
            RefreshSavedWorldSnapshot();
            return;
        }

        sessionState = WorldSessionState.InWorld;
        hasLoadedWorld = true;
        SetGameplayMode(true);
        StartWorldReferences();
        SetStatus($"已进入上次世界：{CurrentWorldKeyword}。", 5.5f);
    }

    private void BuildWorldFromKeywordProfile(KeywordWorldProfileData profile, bool overwriteSave)
    {
        bool built = false;
        if (playerController != null)
        {
            playerController.enabled = false;
        }

        try
        {
            sessionState = WorldSessionState.Generating;
            SetGameplayMode(false);
            hasLoadedWorld = false;
            isLoadingOrGenerating = true;
            keywordProfile = CloneProfile(profile);
            UpdateMaterialPaletteForCurrentWorld();
            worldAge = 0f;
            evolutionTimer = 0f;
            autosaveTimer = 0f;
            evolutionStage = 0;
            saveDirty = false;
            legacyTerrainRadius = 0;
            StopReferenceActivity();

            int seedBasis = Environment.TickCount ^ DateTime.Now.Millisecond ^ normalizedHash(keywordProfile.keyword) ^ (keywordProfile.albumDream?.signature ?? 0);
            random = new System.Random(seedBasis);
            worldSeed = random.Next(1, int.MaxValue);
            noiseOffsetX = random.Next(-10_000, 10_000);
            noiseOffsetZ = random.Next(-10_000, 10_000);
            ResetAdaptiveEvolution(worldSeed);

            BeginBlockMutation();
            try
            {
                ResetWorldRuntimeState();
                GenerateInitialWorld();
                PositionPlayerAtSpawn();
            }
            finally
            {
                EndBlockMutation();
            }

            hasLoadedWorld = true;
            sessionState = WorldSessionState.InWorld;
            SetGameplayMode(true);
            StartWorldReferences();
            MarkDirty();
            if (overwriteSave)
            {
                PersistStateIfNeeded(true);
            }
            RefreshSavedWorldSnapshot();
            SetStatus($"关键词世界已生成：{keywordProfile.keyword}。主题 {keywordProfile.summary}。", 6f);
            built = true;
        }
        finally
        {
            isLoadingOrGenerating = false;
            hasLoadedWorld = built;
            if (!built)
            {
                sessionState = WorldSessionState.MainMenu;
                SetGameplayMode(false);
            }

            if (playerController != null)
            {
                playerController.enabled = true;
            }
        }
    }

    private IEnumerator ResolveKeywordProfileCoroutine(string keyword, Action<KeywordWorldProfileData> onResolved)
    {
        if (!OnlineReferencesEnabled)
        {
            onResolved?.Invoke(CreateDefaultKeywordProfile(keyword));
            yield break;
        }
        List<string> searchTerms = BuildKeywordSearchTerms(keyword);

        List<string> collectedTitles = new();
        for (int i = 0; i < searchTerms.Count; i++)
        {
            string requestUrl = CommonsSearchApiPrefix + Uri.EscapeDataString(searchTerms[i]);
            UnityWebRequest request = UnityWebRequest.Get(requestUrl);
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                request.Dispose();
                continue;
            }

            CommonsQueryResponse response = JsonUtility.FromJson<CommonsQueryResponse>(request.downloadHandler.text);
            request.Dispose();

            if (response?.query?.pages == null)
            {
                continue;
            }

            for (int pageIndex = 0; pageIndex < response.query.pages.Length && pageIndex < 4; pageIndex++)
            {
                CommonsPage page = response.query.pages[pageIndex];
                if (!string.IsNullOrWhiteSpace(page?.title))
                {
                    collectedTitles.Add(page.title);
                }
            }

            if (collectedTitles.Count >= 4)
            {
                break;
            }
        }

        onResolved?.Invoke(BuildKeywordProfileFromSignals(keyword, collectedTitles));
    }

    private KeywordWorldProfileData BuildKeywordProfileFromSignals(string keyword, List<string> titles)
    {
        KeywordWorldProfileData profile = CreateDefaultKeywordProfile(keyword);
        HashSet<string> themes = new();
        string promptText = NormalizeKeyword(keyword).ToLowerInvariant();
        ApplyCognitivePreset(profile, promptText, themes);
        ApplyConceptMotifs(profile, promptText, themes, 1f, true);
        ApplySignalBiasAdjustments(profile, promptText, themes, 1f);

        if (titles != null && titles.Count > 0)
        {
            StringBuilder titleBuilder = new StringBuilder();
            for (int i = 0; i < titles.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(titles[i]))
                {
                    continue;
                }

                if (titleBuilder.Length > 0)
                {
                    titleBuilder.Append(' ');
                }

                titleBuilder.Append(titles[i]);
            }

            if (titleBuilder.Length > 0)
            {
                string titleText = titleBuilder.ToString().ToLowerInvariant();
                ApplyConceptMotifs(profile, titleText, themes, 0.42f, false);
                ApplySignalBiasAdjustments(profile, titleText, themes, 0.42f);
            }
        }

        AddFallbackThemes(profile, themes);

        FinalizeConceptProfile(profile, themes);
        profile.summary = BuildThemeSummary(themes);
        return profile;
    }

    private bool TryApplyKeywordDrivenEvolution(out string message)
    {
        message = "演化：关键词主题正在等待下一次细化。";
        if (sessionState != WorldSessionState.InWorld || random.NextDouble() > 0.44)
        {
            return false;
        }

        if (IsAridWorld)
        {
            return TryApplyAridKeywordDrivenEvolution(out message);
        }

        if (IsVolcanicWorld)
        {
            return TryApplyVolcanicKeywordDrivenEvolution(out message);
        }

        if (IsCoastalWorld)
        {
            return TryApplyCoastalKeywordDrivenEvolution(out message);
        }

        if (IsWetlandWorld)
        {
            return TryApplyWetlandKeywordDrivenEvolution(out message);
        }

        float total =
            ForestBias +
            WaterfallBias +
            RuinBias +
            PathBias +
            MountainBias +
            MeadowBias +
            CreatureDensityBias;

        if (total <= 0.001f)
        {
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= ForestBias) <= 0f)
        {
            return TryGrowGrove(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= WaterfallBias) <= 0f)
        {
            return TryCreateWaterfall(out message) || TryCreateWaterGarden(out message) || TryRaiseTerrain(out message);
        }

        if ((roll -= RuinBias) <= 0f)
        {
            return TryCreateStoneRing(out message) || TryCreateTerracedSanctuary(out message) || TryCreateLivingBuilding(out message) || TryCreateStatue(out message);
        }

        if ((roll -= PathBias) <= 0f)
        {
            return TryCreateRoad(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= MountainBias) <= 0f)
        {
            return TryCreateBoulderField(out message) || TryBuildCrystalSpire(out message) || TryRaiseTerrain(out message);
        }

        if ((roll -= MeadowBias) <= 0f)
        {
            return TryCreateWaterGarden(out message) || TrySpreadMeadow(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        return TrySpawnMonster(out message) || TryEnhanceEnvironmentPrecision(out message);
    }

    private bool TryApplyAridKeywordDrivenEvolution(out string message)
    {
        float duneWeight = Mathf.Max(0.18f, DuneBias);
        float ruinWeight = Mathf.Max(RuinBias, PreferMonuments ? Monumentality : 0f);
        float pathWeight = Mathf.Max(0.2f, PathBias);
        float reliefWeight = Mathf.Max(MountainBias, CanyonBias * 0.9f);
        float oasisWeight = AllowsRareOasis ? Mathf.Max(0.06f, OasisBias * 0.55f) : 0f;
        float creatureWeight = Mathf.Max(0.08f, CreatureDensityBias);
        float total = duneWeight + ruinWeight + pathWeight + reliefWeight + oasisWeight + creatureWeight;

        if (total <= 0.001f)
        {
            message = "演化：干旱地貌模块正在等待下一次形态收敛。";
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= duneWeight) <= 0f)
        {
            return TryRaiseTerrain(out message) || TryCreateBoulderField(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= ruinWeight) <= 0f)
        {
            return TryCreateObelisk(out message) || TryCreateTerracedSanctuary(out message) || TryCreateStoneRing(out message) || TryCreateStatue(out message) || TryCreateLivingBuilding(out message);
        }

        if ((roll -= pathWeight) <= 0f)
        {
            return TryCreateRoad(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= reliefWeight) <= 0f)
        {
            return TryCreateBoulderField(out message) || TryBuildCrystalSpire(out message) || TryRaiseTerrain(out message);
        }

        if ((roll -= oasisWeight) <= 0f && AllowsRareOasis)
        {
            return TryCreateWaterGarden(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        return TrySpawnMonster(out message) || TryEnhanceEnvironmentPrecision(out message);
    }

    private bool TryApplyVolcanicKeywordDrivenEvolution(out string message)
    {
        float reliefWeight = Mathf.Max(0.28f, MountainBias * 0.9f + SandBias * 0.3f);
        float ruinWeight = Mathf.Max(0.18f, RuinBias + Monumentality * 0.22f);
        float pathWeight = Mathf.Max(0.16f, PathBias * 0.84f);
        float precisionWeight = Mathf.Max(0.12f, 0.08f + CanyonBias * 0.32f);
        float creatureWeight = Mathf.Max(0.08f, CreatureDensityBias * 0.72f);
        float total = reliefWeight + ruinWeight + pathWeight + precisionWeight + creatureWeight;

        if (total <= 0.001f)
        {
            message = "演化：火山地貌模块正在等待下一次构形。";
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= reliefWeight) <= 0f)
        {
            return TryRaiseTerrain(out message) || TryCreateBoulderField(out message) || TryBuildCrystalSpire(out message);
        }

        if ((roll -= ruinWeight) <= 0f)
        {
            return TryCreateTerracedSanctuary(out message) || TryCreateLivingBuilding(out message) || TryCreateStatue(out message);
        }

        if ((roll -= pathWeight) <= 0f)
        {
            return TryCreateRoad(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= precisionWeight) <= 0f)
        {
            return TryEnhanceEnvironmentPrecision(out message) || TryCreateBoulderField(out message);
        }

        return TrySpawnMonster(out message) || TryEnhanceEnvironmentPrecision(out message);
    }

    private bool TryApplyCoastalKeywordDrivenEvolution(out string message)
    {
        float surfWeight = Mathf.Max(0.24f, WaterBias * 0.9f);
        float harborWeight = Mathf.Max(0.18f, PathBias * 0.68f + RuinBias * 0.32f);
        float cliffWeight = Mathf.Max(0.14f, MountainBias * 0.62f + SandBias * 0.28f);
        float vegetationWeight = Mathf.Max(0.08f, Mathf.Lerp(ForestBias, MeadowBias, 0.52f) * 0.45f);
        float creatureWeight = Mathf.Max(0.08f, CreatureDensityBias * 0.76f);
        float total = surfWeight + harborWeight + cliffWeight + vegetationWeight + creatureWeight;

        if (total <= 0.001f)
        {
            message = "演化：海岸场景正在等待下一次细化。";
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= surfWeight) <= 0f)
        {
            return TryCreateWaterGarden(out message) || TryCreateWaterfall(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= harborWeight) <= 0f)
        {
            return TryCreateRoad(out message) || TryCreateLivingBuilding(out message) || TryCreateStatue(out message);
        }

        if ((roll -= cliffWeight) <= 0f)
        {
            return TryCreateBoulderField(out message) || TryRaiseTerrain(out message);
        }

        if ((roll -= vegetationWeight) <= 0f)
        {
            return TrySpreadMeadow(out message) || TryGrowGrove(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        return TrySpawnMonster(out message) || TryEnhanceEnvironmentPrecision(out message);
    }

    private bool TryApplyWetlandKeywordDrivenEvolution(out string message)
    {
        float waterWeight = Mathf.Max(0.24f, WaterBias);
        float meadowWeight = Mathf.Max(0.18f, MeadowBias * 0.92f);
        float pathWeight = Mathf.Max(0.12f, PathBias * 0.72f);
        float groveWeight = Mathf.Max(0.1f, ForestBias * 0.58f);
        float creatureWeight = Mathf.Max(0.08f, CreatureDensityBias * 0.82f);
        float total = waterWeight + meadowWeight + pathWeight + groveWeight + creatureWeight;

        if (total <= 0.001f)
        {
            message = "演化：湿地水网正在等待下一次扩展。";
            return false;
        }

        float roll = (float)random.NextDouble() * total;
        if ((roll -= waterWeight) <= 0f)
        {
            return TryCreateWaterGarden(out message) || TryEnhanceEnvironmentPrecision(out message) || TryRaiseTerrain(out message);
        }

        if ((roll -= meadowWeight) <= 0f)
        {
            return TrySpreadMeadow(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= pathWeight) <= 0f)
        {
            return TryCreateRoad(out message) || TryEnhanceEnvironmentPrecision(out message);
        }

        if ((roll -= groveWeight) <= 0f)
        {
            return TryGrowGrove(out message) || TryCreateStatue(out message);
        }

        return TrySpawnMonster(out message) || TryEnhanceEnvironmentPrecision(out message);
    }

    private string BuildKeywordAwareSearchQuery(string baseQuery)
    {
        string keyword = NormalizeKeyword(CurrentWorldKeyword);
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return baseQuery;
        }

        return $"{keyword} {baseQuery}";
    }

    private void SetGameplayMode(bool active)
    {
        if (playerController != null)
        {
            playerController.enabled = active;
        }

        if (playerMover != null)
        {
            playerMover.SetInputEnabled(active);
        }
        Transform avatar = playerRoot != null ? playerRoot.Find("PlayerAvatar") : null;
        if (avatar != null)
        {
            avatar.gameObject.SetActive(!IsBackroomsWorld);
        }
    }

    private static bool IsBackroomsKeyword(string keyword)
    {
        string value = (keyword ?? string.Empty).ToLowerInvariant();
        return value.Contains("后室") || value.Contains("後室") || value.Contains("backrooms") ||
               value.Contains("无限房间") || value.Contains("無限房間") || value.Contains("infinite rooms") ||
               value.Contains("无限迷宫") || value.Contains("無限迷宮") || value.Contains("infinite maze") || value.Contains("back rooms");
    }

    private static KeywordWorldProfileData CreateBackroomsKeywordProfile(string keyword)
    {
        KeywordWorldProfileData profile = CreateDefaultKeywordProfile(keyword);
        profile.summary = "无尽房间 / 泛黄墙纸 / 荧光灯嗡鸣 / 连通迷宫";
        profile.biomeArchetype = "backrooms";
        profile.civilizationTheme = "liminal-interior";
        profile.forbidDenseForest = profile.forbidMeadow = profile.forbidWaterfall = true;
        profile.creatureDensity = 0f;
        return profile;
    }

    private void StartWorldReferences()
    {
        if (IsBackroomsWorld) return;
        BeginReferencePhotoRefresh(true);
        BeginCreatureReferenceRefresh(true);
        BeginOpenAssetReferenceRefresh(true);
        EnsureMonsterPopulation(true);
    }

    private void StopReferenceActivity()
    {
        // Coroutines from the previous world must not add objects after a mode switch.
        StopAllCoroutines();
        referenceFetchInProgress = false;
        creatureReferenceFetchInProgress = false;
        openAssetFetchInProgress = false;
    }

    private void ReturnToWorldMenu()
    {
        PersistStateIfNeeded(true);
        StopReferenceActivity();
        ResetWorldRuntimeState();
        InitializeStartupMenu();
    }

    private static KeywordWorldProfileData CreateDefaultKeywordProfile(string keyword)
    {
        KeywordWorldProfileData profile = new KeywordWorldProfileData
        {
            keyword = NormalizeKeyword(keyword),
            summary = "林地 / 河谷 / 道路"
        };
        NormalizeConceptProfile(profile);
        return profile;
    }

    private static KeywordWorldProfileData CloneProfile(KeywordWorldProfileData source)
    {
        if (source == null)
        {
            return CreateDefaultKeywordProfile(DefaultWorldKeyword);
        }

        KeywordWorldProfileData clone = new KeywordWorldProfileData
        {
            keyword = NormalizeKeyword(source.keyword),
            summary = string.IsNullOrWhiteSpace(source.summary) ? "林地 / 河谷 / 道路" : source.summary,
            mountainBias = source.mountainBias,
            waterBias = source.waterBias,
            forestBias = source.forestBias,
            sandBias = source.sandBias,
            ruinBias = source.ruinBias,
            pathBias = source.pathBias,
            bloomBias = source.bloomBias,
            waterfallBias = source.waterfallBias,
            meadowBias = source.meadowBias,
            creatureDensity = source.creatureDensity,
            climateArchetype = string.IsNullOrWhiteSpace(source.climateArchetype) ? "temperate" : source.climateArchetype,
            biomeArchetype = string.IsNullOrWhiteSpace(source.biomeArchetype) ? "lush-valley" : source.biomeArchetype,
            civilizationTheme = string.IsNullOrWhiteSpace(source.civilizationTheme) ? "frontier" : source.civilizationTheme,
            terrainLanguage = string.IsNullOrWhiteSpace(source.terrainLanguage) ? "rolling-hills" : source.terrainLanguage,
            floraTheme = string.IsNullOrWhiteSpace(source.floraTheme) ? "temperate-grove" : source.floraTheme,
            mobilityTheme = string.IsNullOrWhiteSpace(source.mobilityTheme) ? "footpath" : source.mobilityTheme,
            iconographyTheme = string.IsNullOrWhiteSpace(source.iconographyTheme) ? "frontier-marker" : source.iconographyTheme,
            aridity = source.aridity,
            vegetationDensity = source.vegetationDensity,
            monumentality = source.monumentality,
            settlementDensity = source.settlementDensity,
            propDensity = source.propDensity,
            vehicleDensity = source.vehicleDensity,
            succulentDensity = source.succulentDensity,
            classicalBias = source.classicalBias,
            oasisBias = source.oasisBias,
            duneBias = source.duneBias,
            canyonBias = source.canyonBias,
            forbidDenseForest = source.forbidDenseForest,
            forbidMeadow = source.forbidMeadow,
            forbidWaterfall = source.forbidWaterfall,
            preferMonuments = source.preferMonuments,
            preferSandstoneStructures = source.preferSandstoneStructures,
            albumDream = AlbumDreamAnalysis.Sanitize(source.albumDream)
        };
        NormalizeConceptProfile(clone);
        return clone;
    }

    private List<string> BuildKeywordSearchTerms(string keyword)
    {
        string normalized = NormalizeKeyword(keyword).ToLowerInvariant();
        KeywordWorldProfileData inferredProfile = CreateDefaultKeywordProfile(keyword);
        HashSet<string> inferredThemes = new();
        ApplyCognitivePreset(inferredProfile, normalized, inferredThemes);
        ApplyConceptMotifs(inferredProfile, normalized, inferredThemes, 1f, true);
        ApplySignalBiasAdjustments(inferredProfile, normalized, inferredThemes, 1f);
        FinalizeConceptProfile(inferredProfile, inferredThemes);

        List<string> searchTerms = new()
        {
            $"{keyword} landscape filetype:bitmap",
            $"{keyword} scenery filetype:bitmap"
        };

        if (ProfileIsHyperArid(inferredProfile))
        {
            searchTerms.Add($"{keyword} desert filetype:bitmap");
            searchTerms.Add($"{keyword} sandstone ruins architecture filetype:bitmap");
            searchTerms.Add($"{keyword} desert plateau canyon filetype:bitmap");
            searchTerms.Add($"{keyword} obelisk temple desert filetype:bitmap");
            return searchTerms;
        }

        if (ProfileIsVolcanic(inferredProfile))
        {
            searchTerms.Add($"{keyword} volcanic ridge filetype:bitmap");
            searchTerms.Add($"{keyword} crater canyon basalt landscape filetype:bitmap");
            searchTerms.Add($"{keyword} volcanic shrine architecture filetype:bitmap");
            return searchTerms;
        }

        if (ProfileIsWetland(inferredProfile))
        {
            searchTerms.Add($"{keyword} wetland marsh filetype:bitmap");
            searchTerms.Add($"{keyword} river delta channels filetype:bitmap");
            searchTerms.Add($"{keyword} boardwalk reed landscape filetype:bitmap");
            return searchTerms;
        }

        if (ProfileIsCoastal(inferredProfile))
        {
            searchTerms.Add($"{keyword} coast cliff filetype:bitmap");
            searchTerms.Add($"{keyword} lighthouse harbor architecture filetype:bitmap");
            searchTerms.Add($"{keyword} shoreline path sea stack filetype:bitmap");
            return searchTerms;
        }

        if (ProfileIsUrban(inferredProfile))
        {
            searchTerms.Add($"{keyword} urban street scene filetype:bitmap");
            searchTerms.Add($"{keyword} avenue road traffic architecture filetype:bitmap");
            searchTerms.Add($"{keyword} plaza civic district filetype:bitmap");
            return searchTerms;
        }

        if (ProfilePrefersClassicalSculpture(inferredProfile))
        {
            searchTerms.Add($"{keyword} classical statue forum architecture filetype:bitmap");
            searchTerms.Add($"{keyword} marble colonnade monument filetype:bitmap");
            return searchTerms;
        }

        if (ProfileSupportsSucculentFlora(inferredProfile))
        {
            searchTerms.Add($"{keyword} cactus succulent landscape filetype:bitmap");
            searchTerms.Add($"{keyword} arid vegetation filetype:bitmap");
            return searchTerms;
        }

        if (ProfileIsFrozen(inferredProfile))
        {
            searchTerms.Add($"{keyword} snow landscape filetype:bitmap");
            searchTerms.Add($"{keyword} alpine ridge filetype:bitmap");
            return searchTerms;
        }

        if (inferredProfile.biomeArchetype == "jungle")
        {
            searchTerms.Add($"{keyword} forest filetype:bitmap");
            searchTerms.Add($"{keyword} jungle canopy filetype:bitmap");
            return searchTerms;
        }

        if (ContainsAny(normalized, "village", "town", "settlement", "city", "村", "镇", "聚落", "城市"))
        {
            searchTerms.Add($"{keyword} settlement landscape filetype:bitmap");
            searchTerms.Add($"{keyword} architecture street filetype:bitmap");
            return searchTerms;
        }

        searchTerms.Add($"{keyword} nature filetype:bitmap");
        searchTerms.Add($"{keyword} architecture filetype:bitmap");
        return searchTerms;
    }

    private void ApplyCognitivePreset(KeywordWorldProfileData profile, string analysisText, HashSet<string> themes)
    {
        if (ContainsAny(analysisText, "egypt", "egyptian", "giza", "pharaoh", "sphinx", "nile", "埃及", "法老", "金字塔", "狮身人面像"))
        {
            profile.climateArchetype = "hyper-arid";
            profile.biomeArchetype = "dune-desert";
            profile.civilizationTheme = "ancient-egypt";
            profile.terrainLanguage = ContainsAny(analysisText, "nile", "oasis", "绿洲") ? "wadi-oasis" : "dune-sea";
            profile.floraTheme = "succulent-oasis";
            profile.mobilityTheme = "ceremonial-road";
            profile.iconographyTheme = "solar-monument";
            profile.aridity = 0.96f;
            profile.vegetationDensity = ContainsAny(analysisText, "nile", "oasis", "绿洲") ? 0.12f : 0.04f;
            profile.monumentality = 0.9f;
            profile.settlementDensity = 0.26f;
            profile.propDensity = 0.46f;
            profile.vehicleDensity = 0.04f;
            profile.succulentDensity = 0.72f;
            profile.classicalBias = 0.22f;
            profile.oasisBias = ContainsAny(analysisText, "nile", "oasis", "绿洲") ? 0.74f : 0.16f;
            profile.duneBias = 0.92f;
            profile.canyonBias = 0.38f;
            profile.forbidDenseForest = true;
            profile.forbidMeadow = true;
            profile.forbidWaterfall = true;
            profile.preferMonuments = true;
            profile.preferSandstoneStructures = true;
            profile.sandBias = 0.98f;
            profile.waterBias = ContainsAny(analysisText, "nile", "oasis", "绿洲") ? 0.22f : 0.04f;
            profile.forestBias = 0.02f;
            profile.ruinBias = 0.84f;
            profile.pathBias = 0.74f;
            profile.bloomBias = 0.03f;
            profile.waterfallBias = 0.01f;
            profile.meadowBias = 0.02f;
            profile.creatureDensity = 0.28f;
            AddTheme(themes, "埃及沙海");
            AddTheme(themes, "古文明遗迹");
        }
        else if (ContainsAny(analysisText, "volcano", "lava", "magma", "crater", "basalt", "ash", "火山", "熔岩", "火山口", "玄武岩", "火山灰"))
        {
            profile.climateArchetype = "volcanic";
            profile.biomeArchetype = "volcanic-highlands";
            profile.civilizationTheme = ContainsAny(analysisText, "temple", "shrine", "ruin", "遗迹", "神殿", "圣所") ? "sacred" : "frontier";
            profile.terrainLanguage = ContainsAny(analysisText, "rift", "canyon", "gorge", "峡谷", "裂谷") ? "volcanic-rift" : "ash-cone";
            profile.floraTheme = "basalt-scrub";
            profile.mobilityTheme = "footpath";
            profile.iconographyTheme = "guardian";
            profile.aridity = 0.72f;
            profile.vegetationDensity = 0.14f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.48f);
            profile.settlementDensity = 0.16f;
            profile.propDensity = 0.26f;
            profile.vehicleDensity = 0.02f;
            profile.succulentDensity = 0.18f;
            profile.classicalBias = 0.06f;
            profile.oasisBias = 0.02f;
            profile.duneBias = 0.34f;
            profile.canyonBias = 0.62f;
            profile.sandBias = 0.58f;
            profile.waterBias = 0.12f;
            profile.forestBias = 0.08f;
            profile.ruinBias = 0.42f;
            profile.pathBias = 0.48f;
            profile.bloomBias = 0.05f;
            profile.waterfallBias = 0.04f;
            profile.meadowBias = 0.06f;
            profile.creatureDensity = 0.32f;
            AddTheme(themes, "火山高地");
        }
        else if (ContainsAny(analysisText, "desert", "dune", "sahara", "badlands", "沙漠", "沙丘", "荒原"))
        {
            profile.climateArchetype = "arid";
            profile.biomeArchetype = "dune-desert";
            profile.terrainLanguage = ContainsAny(analysisText, "canyon", "mesa", "plateau", "gorge", "峡谷", "台地", "高原") ? "mesa-canyon" : "dune-basin";
            profile.floraTheme = "succulent-scrub";
            profile.mobilityTheme = "caravan";
            profile.iconographyTheme = "guardian";
            profile.aridity = 0.88f;
            profile.vegetationDensity = 0.08f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.38f);
            profile.settlementDensity = 0.18f;
            profile.propDensity = 0.24f;
            profile.vehicleDensity = 0.03f;
            profile.succulentDensity = 0.68f;
            profile.classicalBias = 0.04f;
            profile.oasisBias = Mathf.Max(profile.oasisBias, ContainsAny(analysisText, "oasis", "wadi", "绿洲") ? 0.62f : 0.14f);
            profile.duneBias = 0.86f;
            profile.canyonBias = 0.32f;
            profile.forbidDenseForest = true;
            profile.forbidMeadow = true;
            profile.forbidWaterfall = true;
            profile.sandBias = Mathf.Max(profile.sandBias, 0.9f);
            profile.waterBias = Mathf.Min(profile.waterBias, profile.oasisBias > 0.5f ? 0.18f : 0.06f);
            profile.forestBias = Mathf.Min(profile.forestBias, 0.04f);
            profile.meadowBias = Mathf.Min(profile.meadowBias, 0.04f);
            profile.bloomBias = Mathf.Min(profile.bloomBias, 0.06f);
            AddTheme(themes, "干旱沙地");
        }
        else if (ContainsAny(analysisText, "wetland", "marsh", "swamp", "delta", "bog", "fen", "mangrove", "湿地", "沼泽", "三角洲", "红树林"))
        {
            profile.climateArchetype = "humid";
            profile.biomeArchetype = "wetland";
            profile.civilizationTheme = ContainsAny(analysisText, "temple", "shrine", "ruin", "遗迹", "神殿") ? "sacred" : "riverine";
            profile.terrainLanguage = ContainsAny(analysisText, "delta", "estuary", "三角洲", "河口") ? "river-delta" : "wetland-basin";
            profile.floraTheme = "reed-marsh";
            profile.mobilityTheme = "boardwalk";
            profile.iconographyTheme = "water-shrine";
            profile.aridity = 0.1f;
            profile.vegetationDensity = 0.82f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.28f);
            profile.settlementDensity = 0.24f;
            profile.propDensity = 0.42f;
            profile.vehicleDensity = 0.02f;
            profile.succulentDensity = 0f;
            profile.classicalBias = 0.04f;
            profile.oasisBias = 0.14f;
            profile.duneBias = 0.02f;
            profile.canyonBias = 0.1f;
            profile.sandBias = 0.08f;
            profile.waterBias = 0.88f;
            profile.forestBias = 0.42f;
            profile.ruinBias = 0.28f;
            profile.pathBias = 0.32f;
            profile.bloomBias = 0.36f;
            profile.waterfallBias = 0.12f;
            profile.meadowBias = 0.74f;
            profile.creatureDensity = 0.58f;
            AddTheme(themes, "湿地");
        }
        else if (ContainsAny(analysisText, "coast", "coastal", "shore", "sea", "ocean", "beach", "bay", "harbor", "port", "lighthouse", "island", "海岸", "海边", "海", "海湾", "海滩", "港", "港口", "灯塔", "岛"))
        {
            profile.climateArchetype = "marine";
            profile.biomeArchetype = "coastal";
            profile.civilizationTheme = ContainsAny(analysisText, "harbor", "port", "lighthouse", "港", "港口", "灯塔") ? "maritime" : "frontier";
            profile.terrainLanguage = ContainsAny(analysisText, "harbor", "port", "lighthouse", "港", "码头", "灯塔")
                ? "harbor-bluffs"
                : (ContainsAny(analysisText, "island", "isle", "岛") ? "island-shelf" : "coastal-cliff");
            profile.floraTheme = "wind-scrub";
            profile.mobilityTheme = ContainsAny(analysisText, "harbor", "port", "lighthouse", "港", "港口", "码头", "灯塔") ? "harbor-cart" : "shore-road";
            profile.iconographyTheme = ContainsAny(analysisText, "lighthouse", "灯塔", "beacon", "signal") ? "wayfinder" : "maritime-marker";
            profile.aridity = 0.24f;
            profile.vegetationDensity = 0.42f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.26f);
            profile.settlementDensity = ContainsAny(analysisText, "harbor", "port", "village", "town", "港", "港口", "聚落", "镇") ? 0.44f : 0.28f;
            profile.propDensity = 0.38f;
            profile.vehicleDensity = 0.14f;
            profile.succulentDensity = 0.02f;
            profile.classicalBias = 0.04f;
            profile.oasisBias = 0.04f;
            profile.duneBias = 0.2f;
            profile.canyonBias = 0.22f;
            profile.sandBias = 0.32f;
            profile.waterBias = 0.92f;
            profile.forestBias = 0.24f;
            profile.ruinBias = 0.26f;
            profile.pathBias = 0.52f;
            profile.bloomBias = 0.18f;
            profile.waterfallBias = 0.22f;
            profile.meadowBias = 0.2f;
            profile.creatureDensity = 0.42f;
            AddTheme(themes, "海岸");
        }
        else if (ContainsAny(analysisText, "jungle", "rainforest", "tropical", "丛林", "雨林"))
        {
            profile.climateArchetype = "humid-tropical";
            profile.biomeArchetype = "jungle";
            profile.terrainLanguage = "humid-canopy";
            profile.floraTheme = "canopy";
            profile.mobilityTheme = "footpath";
            profile.iconographyTheme = "totem";
            profile.aridity = 0.08f;
            profile.vegetationDensity = 0.94f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.42f);
            profile.settlementDensity = 0.14f;
            profile.propDensity = 0.26f;
            profile.vehicleDensity = 0.01f;
            profile.succulentDensity = 0f;
            profile.classicalBias = 0.04f;
            AddTheme(themes, "湿热丛林");
        }
        else if (ContainsAny(analysisText, "snow", "ice", "glacier", "frost", "雪", "冰", "冰川"))
        {
            profile.climateArchetype = "cold";
            profile.biomeArchetype = "snowfield";
            profile.terrainLanguage = "frozen-ridge";
            profile.floraTheme = "conifer-sparse";
            profile.mobilityTheme = "footpath";
            profile.iconographyTheme = "cairn";
            profile.aridity = 0.28f;
            profile.vegetationDensity = 0.16f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.3f);
            profile.settlementDensity = 0.18f;
            profile.propDensity = 0.18f;
            profile.vehicleDensity = 0.01f;
            profile.succulentDensity = 0f;
            profile.classicalBias = 0.04f;
            AddTheme(themes, "寒地");
        }
        else if (ContainsAny(analysisText, "mountain", "alps", "peak", "ridge", "cliff", "高山", "雪山", "山岭", "山脊"))
        {
            profile.climateArchetype = "cool-highland";
            profile.biomeArchetype = "alpine";
            profile.terrainLanguage = "alpine-ridge";
            profile.floraTheme = "alpine-scrub";
            profile.mobilityTheme = "footpath";
            profile.iconographyTheme = "cairn";
            profile.aridity = 0.3f;
            profile.vegetationDensity = 0.24f;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.28f);
            profile.settlementDensity = 0.18f;
            profile.propDensity = 0.18f;
            profile.vehicleDensity = 0.02f;
            profile.succulentDensity = 0f;
            profile.classicalBias = 0.04f;
            profile.mountainBias = Mathf.Max(profile.mountainBias, 0.8f);
            profile.waterBias = Mathf.Max(profile.waterBias, 0.34f);
            profile.pathBias = Mathf.Max(profile.pathBias, 0.42f);
            AddTheme(themes, "高山");
        }
    }

    private void FinalizeConceptProfile(KeywordWorldProfileData profile, HashSet<string> themes)
    {
        NormalizeConceptProfile(profile);

        if (ProfileIsArid(profile))
        {
            profile.forbidDenseForest = true;
            profile.forbidMeadow = true;
            profile.forestBias = Mathf.Min(profile.forestBias, 0.04f);
            profile.meadowBias = Mathf.Min(profile.meadowBias, 0.04f);
            profile.bloomBias = Mathf.Min(profile.bloomBias, 0.06f);
            profile.waterBias = Mathf.Min(profile.waterBias, ProfileAllowsRareOasis(profile) ? 0.22f : 0.12f);
            profile.sandBias = Mathf.Max(profile.sandBias, 0.78f);
        }

        if (ProfileIsCoastal(profile))
        {
            profile.waterBias = Mathf.Max(profile.waterBias, 0.78f);
            profile.pathBias = Mathf.Max(profile.pathBias, 0.42f);
            profile.sandBias = Mathf.Max(profile.sandBias, 0.24f);
            profile.mountainBias = Mathf.Max(profile.mountainBias, 0.28f);
            profile.vegetationDensity = Mathf.Min(profile.vegetationDensity, 0.56f);
            profile.propDensity = Mathf.Max(profile.propDensity, 0.34f);
            profile.mobilityTheme = profile.mobilityTheme == "footpath" ? "shore-road" : profile.mobilityTheme;
            profile.iconographyTheme = profile.iconographyTheme == "frontier-marker" ? "maritime-marker" : profile.iconographyTheme;
        }

        if (ProfileIsWetland(profile))
        {
            profile.waterBias = Mathf.Max(profile.waterBias, 0.82f);
            profile.meadowBias = Mathf.Max(profile.meadowBias, 0.66f);
            profile.mountainBias = Mathf.Min(profile.mountainBias, 0.34f);
            profile.sandBias = Mathf.Min(profile.sandBias, 0.18f);
            profile.waterfallBias = Mathf.Min(profile.waterfallBias, 0.2f);
            profile.vegetationDensity = Mathf.Max(profile.vegetationDensity, 0.72f);
            profile.floraTheme = profile.floraTheme == "temperate-grove" ? "reed-marsh" : profile.floraTheme;
            profile.mobilityTheme = profile.mobilityTheme == "footpath" ? "boardwalk" : profile.mobilityTheme;
            profile.propDensity = Mathf.Max(profile.propDensity, 0.38f);
        }

        if (ProfileIsVolcanic(profile))
        {
            profile.mountainBias = Mathf.Max(profile.mountainBias, 0.8f);
            profile.sandBias = Mathf.Max(profile.sandBias, 0.46f);
            profile.waterBias = Mathf.Min(profile.waterBias, 0.22f);
            profile.forestBias = Mathf.Min(profile.forestBias, 0.18f);
            profile.meadowBias = Mathf.Min(profile.meadowBias, 0.12f);
            profile.bloomBias = Mathf.Min(profile.bloomBias, 0.08f);
            profile.canyonBias = Mathf.Max(profile.canyonBias, 0.48f);
            profile.floraTheme = profile.floraTheme == "temperate-grove" ? "basalt-scrub" : profile.floraTheme;
            profile.iconographyTheme = profile.iconographyTheme == "frontier-marker" ? "guardian" : profile.iconographyTheme;
        }

        if (ProfileIsFrozen(profile))
        {
            profile.mountainBias = Mathf.Max(profile.mountainBias, 0.62f);
            profile.vegetationDensity = Mathf.Min(profile.vegetationDensity, 0.24f);
            profile.bloomBias = Mathf.Min(profile.bloomBias, 0.12f);
            profile.pathBias = Mathf.Max(profile.pathBias, 0.34f);
            profile.floraTheme = profile.floraTheme == "temperate-grove" ? "conifer-sparse" : profile.floraTheme;
        }

        if (ProfileIsUrban(profile))
        {
            profile.settlementDensity = Mathf.Max(profile.settlementDensity, 0.68f);
            profile.propDensity = Mathf.Max(profile.propDensity, 0.52f);
            profile.pathBias = Mathf.Max(profile.pathBias, 0.66f);
            profile.vehicleDensity = Mathf.Max(profile.vehicleDensity, 0.42f);
            profile.mobilityTheme = "automotive";
        }

        if (ProfileSupportsSucculentFlora(profile))
        {
            profile.floraTheme = profile.floraTheme == "temperate-grove" ? "succulent-scrub" : profile.floraTheme;
            profile.succulentDensity = Mathf.Max(profile.succulentDensity, ProfileIsArid(profile) ? 0.64f : 0.32f);
            profile.propDensity = Mathf.Max(profile.propDensity, 0.22f);
        }

        if (ProfilePrefersClassicalSculpture(profile))
        {
            profile.classicalBias = Mathf.Max(profile.classicalBias, 0.72f);
            profile.iconographyTheme = "classical-deity";
            profile.preferMonuments = true;
            profile.monumentality = Mathf.Max(profile.monumentality, 0.62f);
        }

        if (profile.forbidDenseForest)
        {
            profile.forestBias = Mathf.Min(profile.forestBias, 0.04f);
        }

        if (profile.forbidMeadow)
        {
            profile.meadowBias = Mathf.Min(profile.meadowBias, 0.04f);
            profile.bloomBias = Mathf.Min(profile.bloomBias, 0.06f);
        }

        if (profile.forbidWaterfall)
        {
            profile.waterfallBias = 0f;
        }

        if (profile.preferMonuments)
        {
            profile.ruinBias = Mathf.Max(profile.ruinBias, 0.72f);
            profile.pathBias = Mathf.Max(profile.pathBias, 0.62f);
        }

        profile.mountainBias = Mathf.Clamp01(profile.mountainBias);
        profile.waterBias = Mathf.Clamp01(profile.waterBias);
        profile.forestBias = Mathf.Clamp01(profile.forestBias);
        profile.sandBias = Mathf.Clamp01(profile.sandBias);
        profile.ruinBias = Mathf.Clamp01(profile.ruinBias);
        profile.pathBias = Mathf.Clamp01(profile.pathBias);
        profile.bloomBias = Mathf.Clamp01(profile.bloomBias);
        profile.waterfallBias = Mathf.Clamp01(profile.waterfallBias);
        profile.meadowBias = Mathf.Clamp01(profile.meadowBias);
        profile.creatureDensity = Mathf.Clamp01(profile.creatureDensity);
        profile.aridity = Mathf.Clamp01(profile.aridity);
        profile.vegetationDensity = Mathf.Clamp01(profile.vegetationDensity);
        profile.monumentality = Mathf.Clamp01(profile.monumentality);
        profile.settlementDensity = Mathf.Clamp01(profile.settlementDensity);
        profile.propDensity = Mathf.Clamp01(profile.propDensity);
        profile.vehicleDensity = Mathf.Clamp01(profile.vehicleDensity);
        profile.succulentDensity = Mathf.Clamp01(profile.succulentDensity);
        profile.classicalBias = Mathf.Clamp01(profile.classicalBias);
        profile.oasisBias = Mathf.Clamp01(profile.oasisBias);
        profile.duneBias = Mathf.Clamp01(profile.duneBias);
        profile.canyonBias = Mathf.Clamp01(profile.canyonBias);

        if (themes.Count == 0)
        {
            if (ProfileIsVolcanic(profile))
            {
                AddTheme(themes, "火山高地");
            }
            else if (ProfileIsCoastal(profile))
            {
                AddTheme(themes, "海岸");
            }
            else if (ProfileIsWetland(profile))
            {
                AddTheme(themes, "湿地");
            }
            else if (profile.biomeArchetype == "dune-desert")
            {
                AddTheme(themes, "沙地");
            }
            else if (profile.biomeArchetype == "jungle")
            {
                AddTheme(themes, "林地");
            }
        }

        if (ProfileIsUrban(profile))
        {
            AddTheme(themes, "城市");
        }

        if (ProfilePrefersClassicalSculpture(profile))
        {
            AddTheme(themes, "古典文明");
        }
    }

    private static void NormalizeConceptProfile(KeywordWorldProfileData profile)
    {
        if (profile == null)
        {
            return;
        }

        profile.keyword = NormalizeKeyword(profile.keyword);
        if (string.IsNullOrWhiteSpace(profile.summary))
        {
            profile.summary = "林地 / 河谷 / 道路";
        }

        profile.climateArchetype = string.IsNullOrWhiteSpace(profile.climateArchetype) ? "temperate" : profile.climateArchetype;
        profile.biomeArchetype = string.IsNullOrWhiteSpace(profile.biomeArchetype) ? "lush-valley" : profile.biomeArchetype;
        profile.civilizationTheme = string.IsNullOrWhiteSpace(profile.civilizationTheme) ? "frontier" : profile.civilizationTheme;
        profile.terrainLanguage = string.IsNullOrWhiteSpace(profile.terrainLanguage) ? "rolling-hills" : profile.terrainLanguage;
        profile.floraTheme = string.IsNullOrWhiteSpace(profile.floraTheme) ? "temperate-grove" : profile.floraTheme;
        profile.mobilityTheme = string.IsNullOrWhiteSpace(profile.mobilityTheme) ? "footpath" : profile.mobilityTheme;
        profile.iconographyTheme = string.IsNullOrWhiteSpace(profile.iconographyTheme) ? "frontier-marker" : profile.iconographyTheme;
        profile.aridity = profile.aridity <= 0f ? 0.35f : Mathf.Clamp01(profile.aridity);
        profile.vegetationDensity = profile.vegetationDensity <= 0f ? 0.62f : Mathf.Clamp01(profile.vegetationDensity);
        profile.monumentality = profile.monumentality <= 0f ? 0.34f : Mathf.Clamp01(profile.monumentality);
        profile.settlementDensity = profile.settlementDensity <= 0f ? 0.28f : Mathf.Clamp01(profile.settlementDensity);
        profile.propDensity = profile.propDensity <= 0f ? 0.34f : Mathf.Clamp01(profile.propDensity);
        profile.vehicleDensity = profile.vehicleDensity < 0f ? 0.06f : Mathf.Clamp01(profile.vehicleDensity);
        profile.succulentDensity = profile.succulentDensity < 0f ? 0.04f : Mathf.Clamp01(profile.succulentDensity);
        profile.classicalBias = profile.classicalBias < 0f ? 0.04f : Mathf.Clamp01(profile.classicalBias);
        profile.oasisBias = profile.oasisBias < 0f ? 0.08f : Mathf.Clamp01(profile.oasisBias);
        profile.duneBias = profile.duneBias <= 0f ? 0.18f : Mathf.Clamp01(profile.duneBias);
        profile.canyonBias = profile.canyonBias <= 0f ? 0.28f : Mathf.Clamp01(profile.canyonBias);
    }

    private void ApplyConceptMotifs(KeywordWorldProfileData profile, string text, HashSet<string> themes, float strength, bool promptDominant)
    {
        if (ContainsAny(text, "oasis", "wadi", "nile", "river valley", "绿洲", "河谷", "尼罗河", "干河谷"))
        {
            profile.waterBias += 0.18f * strength;
            profile.oasisBias += 0.36f * strength;
            profile.pathBias += 0.08f * strength;
            if (promptDominant && ProfileIsArid(profile))
            {
                profile.terrainLanguage = "wadi-oasis";
            }

            AddTheme(themes, "绿洲河谷");
        }

        if (ContainsAny(text, "canyon", "gorge", "mesa", "plateau", "cliff", "rift", "峡谷", "高原", "台地", "崖", "裂谷"))
        {
            profile.mountainBias += 0.18f * strength;
            profile.canyonBias += 0.28f * strength;
            profile.pathBias += 0.06f * strength;
            if (promptDominant && ProfileIsArid(profile))
            {
                profile.terrainLanguage = "mesa-canyon";
            }
            else if (promptDominant && ProfileIsVolcanic(profile))
            {
                profile.terrainLanguage = "volcanic-rift";
            }

            AddTheme(themes, ProfileIsVolcanic(profile) ? "裂谷地貌" : "峡谷");
        }

        if (ContainsAny(text, "coast", "coastal", "shore", "sea", "ocean", "beach", "bay", "island", "海岸", "海边", "海", "海滩", "海湾", "岛"))
        {
            if (promptDominant && !ProfileIsArid(profile))
            {
                profile.biomeArchetype = "coastal";
                if (profile.terrainLanguage == "rolling-hills" || profile.terrainLanguage == "lush-valley")
                {
                    profile.terrainLanguage = ContainsAny(text, "island", "isle", "岛") ? "island-shelf" : "coastal-cliff";
                }

                if (profile.climateArchetype == "temperate" || profile.climateArchetype == "cool-highland")
                {
                    profile.climateArchetype = "marine";
                }
            }

            profile.waterBias += 0.28f * strength;
            profile.sandBias += 0.14f * strength;
            profile.pathBias += 0.08f * strength;
            AddTheme(themes, "海岸");
        }

        if (ContainsAny(text, "harbor", "port", "pier", "lighthouse", "dock", "港", "港口", "码头", "灯塔", "栈桥"))
        {
            profile.waterBias += 0.14f * strength;
            profile.pathBias += 0.24f * strength;
            profile.ruinBias += 0.14f * strength;
            profile.settlementDensity += 0.18f * strength;
            profile.propDensity += 0.16f * strength;
            profile.vehicleDensity += 0.08f * strength;
            if (promptDominant || profile.civilizationTheme == "frontier")
            {
                profile.civilizationTheme = "maritime";
            }

            profile.mobilityTheme = "harbor-cart";
            profile.iconographyTheme = "wayfinder";

            if (promptDominant && ProfileIsCoastal(profile))
            {
                profile.terrainLanguage = "harbor-bluffs";
            }

            AddTheme(themes, "海港聚落");
        }

        if (ContainsAny(text, "wetland", "marsh", "swamp", "delta", "bog", "fen", "mangrove", "reed", "湿地", "沼泽", "三角洲", "红树林", "芦苇"))
        {
            if (promptDominant && !ProfileIsArid(profile))
            {
                profile.climateArchetype = "humid";
                profile.biomeArchetype = "wetland";
                profile.terrainLanguage = ContainsAny(text, "delta", "estuary", "三角洲", "河口") ? "river-delta" : "wetland-basin";
                profile.floraTheme = "reed-marsh";
                profile.mobilityTheme = "boardwalk";
                profile.iconographyTheme = "water-shrine";
                if (profile.civilizationTheme == "frontier")
                {
                    profile.civilizationTheme = "riverine";
                }
            }

            profile.waterBias += 0.32f * strength;
            profile.meadowBias += 0.22f * strength;
            profile.forestBias += 0.08f * strength;
            profile.mountainBias -= 0.1f * strength;
            profile.propDensity += 0.14f * strength;
            AddTheme(themes, ContainsAny(text, "delta", "三角洲", "河口") ? "三角洲" : "湿地");
        }

        if (ContainsAny(text, "volcano", "lava", "magma", "ash", "crater", "basalt", "火山", "熔岩", "火山灰", "火山口", "玄武岩"))
        {
            if (promptDominant)
            {
                profile.climateArchetype = "volcanic";
                profile.biomeArchetype = "volcanic-highlands";
                if (profile.terrainLanguage == "rolling-hills")
                {
                    profile.terrainLanguage = ContainsAny(text, "rift", "canyon", "峡谷", "裂谷") ? "volcanic-rift" : "ash-cone";
                }
            }

            profile.mountainBias += 0.28f * strength;
            profile.sandBias += 0.24f * strength;
            profile.waterBias -= 0.12f * strength;
            profile.forestBias -= 0.14f * strength;
            profile.meadowBias -= 0.16f * strength;
            AddTheme(themes, "火山高地");
        }

        if (ContainsAny(text, "mountain", "alps", "peak", "ridge", "summit", "高山", "山峰", "山脊", "雪山"))
        {
            if (promptDominant && profile.biomeArchetype == "lush-valley" && !ProfileIsWetland(profile) && !ProfileIsCoastal(profile))
            {
                profile.biomeArchetype = "alpine";
                profile.terrainLanguage = ProfileIsFrozen(profile) ? "frozen-ridge" : "alpine-ridge";
                profile.floraTheme = "alpine-scrub";
                if (profile.climateArchetype == "temperate")
                {
                    profile.climateArchetype = "cool-highland";
                }
            }

            profile.mountainBias += 0.22f * strength;
            profile.pathBias += 0.06f * strength;
            AddTheme(themes, ProfileIsFrozen(profile) ? "高山寒地" : "高山");
        }

        if (ContainsAny(text, "temple", "ruin", "shrine", "castle", "fort", "fortress", "citadel", "pagoda", "monastery", "遗迹", "神殿", "寺", "城堡", "要塞", "塔楼", "圣所", "修道院"))
        {
            profile.ruinBias += 0.28f * strength;
            profile.pathBias += 0.12f * strength;
            profile.monumentality += 0.24f * strength;
            profile.propDensity += 0.12f * strength;
            profile.preferMonuments = true;
            if (promptDominant && profile.civilizationTheme == "frontier")
            {
                profile.civilizationTheme = ContainsAny(text, "fort", "fortress", "citadel", "要塞", "堡垒") ? "fortress" : "sacred";
            }

            if (promptDominant && profile.iconographyTheme == "frontier-marker")
            {
                profile.iconographyTheme = profile.civilizationTheme == "fortress" ? "guardian" : "sacred-figure";
            }

            AddTheme(themes, "遗迹");
        }

        if (ContainsAny(text, "village", "town", "settlement", "city", "hamlet", "村", "镇", "聚落", "城市", "城镇"))
        {
            profile.pathBias += 0.18f * strength;
            profile.ruinBias += 0.12f * strength;
            profile.monumentality += 0.08f * strength;
            profile.settlementDensity += 0.28f * strength;
            profile.propDensity += 0.18f * strength;
            if (promptDominant && profile.civilizationTheme == "frontier")
            {
                profile.civilizationTheme = "settlement";
            }

            if (promptDominant && profile.mobilityTheme == "footpath")
            {
                profile.mobilityTheme = ContainsAny(text, "city", "城市") ? "automotive" : "civic-cart";
            }

            AddTheme(themes, "聚落");
        }

        if (ContainsAny(text, "urban", "city", "metropolis", "downtown", "boulevard", "avenue", "plaza", "market", "traffic", "car", "street", "城市", "都市", "街道", "大道", "广场", "市场", "交通", "汽车"))
        {
            profile.pathBias += 0.28f * strength;
            profile.ruinBias += 0.08f * strength;
            profile.settlementDensity += 0.36f * strength;
            profile.propDensity += 0.28f * strength;
            profile.vehicleDensity += 0.32f * strength;
            profile.mobilityTheme = "automotive";
            if (promptDominant && profile.civilizationTheme == "frontier")
            {
                profile.civilizationTheme = "urban";
            }

            AddTheme(themes, "城市");
        }

        if (ContainsAny(text, "roman", "rome", "classical", "imperial", "forum", "colonnade", "marble statue", "古罗马", "罗马", "古典", "帝国", "广场柱廊", "神像"))
        {
            profile.preferMonuments = true;
            profile.monumentality += 0.36f * strength;
            profile.ruinBias += 0.24f * strength;
            profile.pathBias += 0.18f * strength;
            profile.settlementDensity += 0.22f * strength;
            profile.propDensity += 0.18f * strength;
            profile.classicalBias += 0.46f * strength;
            profile.iconographyTheme = "classical-deity";
            if (promptDominant)
            {
                profile.civilizationTheme = "classical";
            }

            AddTheme(themes, "古典文明");
        }

        if (ContainsAny(text, "cactus", "succulent", "yucca", "prickly pear", "仙人掌", "多肉", "龙舌兰"))
        {
            profile.succulentDensity += 0.44f * strength;
            profile.propDensity += 0.14f * strength;
            if (promptDominant && !ProfileIsWetland(profile))
            {
                profile.floraTheme = "succulent-scrub";
            }
        }

        if (ContainsAny(text, "road", "path", "trail", "bridge", "street", "boardwalk", "路", "道路", "桥", "步道", "小径", "栈道"))
        {
            profile.pathBias += 0.28f * strength;
            profile.ruinBias += 0.06f * strength;
            AddTheme(themes, "道路");
        }

        if (!profile.forbidWaterfall && ContainsAny(text, "waterfall", "falls", "cascade", "瀑布", "飞瀑"))
        {
            profile.waterBias += 0.18f * strength;
            profile.waterfallBias += 0.3f * strength;
            AddTheme(themes, "水域");
        }

        if (ContainsAny(text, "plain", "prairie", "grassland", "steppe", "field", "平原", "草原", "原野", "开阔"))
        {
            profile.meadowBias += 0.26f * strength;
            profile.bloomBias += 0.12f * strength;
            profile.mountainBias -= 0.12f * strength;
            if (promptDominant && !ProfileIsArid(profile) && !ProfileIsWetland(profile))
            {
                profile.terrainLanguage = "open-plain";
            }

            AddTheme(themes, "开阔平原");
        }

        if (ContainsAny(text, "barren", "arid", "dry", "sparse", "bleak", "荒凉", "贫瘠", "干旱", "干燥", "少树", "无树"))
        {
            profile.vegetationDensity -= 0.22f * strength;
            profile.forestBias -= 0.18f * strength;
            profile.meadowBias -= 0.16f * strength;
            profile.succulentDensity += 0.12f * strength;
            if (strength >= 0.8f && ProfileIsArid(profile))
            {
                profile.forbidDenseForest = true;
            }
        }

        if (ContainsAny(text, "lush", "verdant", "green", "fertile", "茂密", "葱郁", "绿意", "丰饶", "生机"))
        {
            profile.vegetationDensity += 0.18f * strength;
            profile.forestBias += 0.14f * strength;
            profile.meadowBias += 0.1f * strength;
        }
    }

    private void ApplySignalBiasAdjustments(KeywordWorldProfileData profile, string analysisText, HashSet<string> themes, float strength)
    {
        if (ContainsAny(analysisText, "mountain", "alps", "peak", "ridge", "cliff", "canyon", "gorge", "山", "峰", "岭", "峡谷", "崖"))
        {
            profile.mountainBias += 0.34f * strength;
            profile.pathBias += 0.08f * strength;
            if (!profile.forbidWaterfall)
            {
                profile.waterfallBias += 0.1f * strength;
            }

            AddTheme(themes, ProfileIsFrozen(profile) ? "高山寒地" : "山地");
        }

        if (ContainsAny(analysisText, "river", "lake", "water", "waterfall", "falls", "cascade", "sea", "coast", "beach", "bay", "shore", "海", "湖", "河", "瀑布", "海岸", "海湾"))
        {
            profile.waterBias += 0.36f * strength;
            if (!profile.forbidWaterfall)
            {
                profile.waterfallBias += 0.28f * strength;
            }

            profile.meadowBias += 0.08f * strength;
            AddTheme(themes, ProfileIsWetland(profile) ? "湿地" : "水域");
        }

        float forestScale = ProfileAllowsDenseForest(profile) ? strength * Mathf.Lerp(0.45f, 1f, profile.vegetationDensity) : 0f;
        if (forestScale > 0f && ContainsAny(analysisText, "forest", "woodland", "woods", "jungle", "grove", "trees", "pine", "moss", "森林", "林", "丛林", "树林", "苔"))
        {
            profile.forestBias += 0.38f * forestScale;
            profile.bloomBias += 0.08f * forestScale;
            profile.creatureDensity += 0.12f * forestScale;
            AddTheme(themes, profile.biomeArchetype == "jungle" ? "湿热丛林" : "林地");
        }

        if (ContainsAny(analysisText, "desert", "dune", "sahara", "mesa", "badlands", "沙漠", "沙丘", "荒原"))
        {
            profile.sandBias += 0.48f * strength;
            profile.waterBias -= 0.18f * strength;
            profile.forestBias -= 0.22f * strength;
            profile.meadowBias -= 0.18f * strength;
            AddTheme(themes, "沙地");
        }

        if (ContainsAny(analysisText, "temple", "ruin", "shrine", "castle", "fort", "arch", "pagoda", "遗迹", "神殿", "寺", "城堡", "圣所"))
        {
            profile.ruinBias += 0.42f * strength;
            profile.pathBias += 0.12f * strength;
            AddTheme(themes, "遗迹");
        }

        if (ContainsAny(analysisText, "road", "path", "trail", "bridge", "street", "路", "道路", "桥", "步道", "小径"))
        {
            profile.pathBias += 0.38f * strength;
            profile.ruinBias += 0.06f * strength;
            AddTheme(themes, "道路");
        }

        if (!profile.forbidMeadow && ContainsAny(analysisText, "flower", "meadow", "field", "garden", "prairie", "草地", "花", "花海", "原野"))
        {
            profile.bloomBias += 0.34f * strength;
            profile.meadowBias += 0.34f * strength;
            AddTheme(themes, "花地");
        }

        if (ContainsAny(analysisText, "village", "town", "settlement", "hamlet", "village", "村", "镇", "聚落"))
        {
            profile.pathBias += 0.22f * strength;
            profile.ruinBias += 0.18f * strength;
            profile.settlementDensity += 0.16f * strength;
            AddTheme(themes, "聚落");
        }

        if (ContainsAny(analysisText, "city", "urban", "street", "avenue", "car", "traffic", "城市", "都市", "街道", "大道", "汽车", "交通"))
        {
            profile.pathBias += 0.24f * strength;
            profile.settlementDensity += 0.28f * strength;
            profile.propDensity += 0.24f * strength;
            profile.vehicleDensity += 0.22f * strength;
            profile.mobilityTheme = "automotive";
            AddTheme(themes, "城市");
        }

        if (ContainsAny(analysisText, "roman", "rome", "classical", "forum", "colonnade", "marble statue", "古罗马", "罗马", "古典", "柱廊", "神像"))
        {
            profile.classicalBias += 0.34f * strength;
            profile.monumentality += 0.18f * strength;
            profile.iconographyTheme = "classical-deity";
            AddTheme(themes, "古典文明");
        }

        if (ContainsAny(analysisText, "lighthouse", "harbor", "pier", "港", "码头", "灯塔"))
        {
            profile.waterBias += 0.24f * strength;
            profile.pathBias += 0.18f * strength;
            profile.ruinBias += 0.12f * strength;
            AddTheme(themes, "海岸");
        }

        if (ContainsAny(analysisText, "volcano", "lava", "magma", "火山", "熔岩"))
        {
            profile.mountainBias += 0.32f * strength;
            profile.sandBias += 0.22f * strength;
            profile.waterBias -= 0.12f * strength;
            profile.bloomBias -= 0.12f * strength;
            profile.meadowBias -= 0.16f * strength;
            AddTheme(themes, "火山高地");
        }

        if (ContainsAny(analysisText, "snow", "ice", "glacier", "frost", "雪", "冰", "冰川"))
        {
            profile.mountainBias += 0.24f * strength;
            profile.waterBias += 0.1f * strength;
            profile.forestBias -= 0.08f * strength;
            profile.bloomBias -= 0.18f * strength;
            AddTheme(themes, "寒地");
        }
    }

    private static void AddFallbackThemes(KeywordWorldProfileData profile, HashSet<string> themes)
    {
        if (themes.Count > 0)
        {
            return;
        }

        if (ProfileIsVolcanic(profile))
        {
            AddTheme(themes, "火山高地");
        }

        if (ProfileIsCoastal(profile))
        {
            AddTheme(themes, "海岸");
        }

        if (ProfileIsWetland(profile))
        {
            AddTheme(themes, "湿地");
        }

        if (ProfileIsFrozen(profile))
        {
            AddTheme(themes, "寒地");
        }

        if (themes.Count == 0 && ProfileAllowsDenseForest(profile) && profile.forestBias >= 0.55f)
        {
            AddTheme(themes, "林地");
        }

        if (themes.Count == 0 && profile.waterBias >= 0.55f)
        {
            AddTheme(themes, "水域");
        }

        if (themes.Count == 0)
        {
            AddTheme(themes, "山谷");
            AddTheme(themes, "道路");
        }
    }

    private static string BuildThemeSummary(HashSet<string> themes)
    {
        if (themes == null || themes.Count == 0)
        {
            return "林地 / 河谷 / 道路";
        }

        string[] priority =
        {
            "埃及沙海",
            "古典文明",
            "火山高地",
            "海岸",
            "海港聚落",
            "湿地",
            "三角洲",
            "高山寒地",
            "寒地",
            "高山",
            "绿洲河谷",
            "古文明遗迹",
            "遗迹",
            "开阔平原",
            "水域",
            "林地",
            "湿热丛林",
            "城市",
            "花地",
            "聚落",
            "道路",
            "山谷"
        };

        List<string> ordered = new();
        for (int i = 0; i < priority.Length; i++)
        {
            if (themes.Contains(priority[i]))
            {
                ordered.Add(priority[i]);
            }
        }

        foreach (string theme in themes)
        {
            if (!ordered.Contains(theme))
            {
                ordered.Add(theme);
            }
        }

        return string.Join(" / ", ordered);
    }

    private static void AddTheme(HashSet<string> themes, string theme)
    {
        if (themes != null && !string.IsNullOrWhiteSpace(theme))
        {
            themes.Add(theme);
        }
    }

    private static bool ProfileAllowsDenseForest(KeywordWorldProfileData profile)
    {
        return profile != null && !profile.forbidDenseForest && profile.vegetationDensity > 0.2f;
    }

    private static bool ProfileAllowsRareOasis(KeywordWorldProfileData profile)
    {
        return profile != null && profile.oasisBias > 0.32f;
    }

    private static bool ProfileIsHyperArid(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (profile.climateArchetype == "hyper-arid" || profile.biomeArchetype == "dune-desert" || profile.aridity >= 0.82f);
    }

    private static bool ProfileIsArid(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (ProfileIsHyperArid(profile) || profile.climateArchetype == "arid" || profile.aridity >= 0.68f || profile.sandBias >= 0.72f);
    }

    private static bool ProfileIsCoastal(KeywordWorldProfileData profile)
    {
        if (profile == null)
        {
            return false;
        }

        return profile.biomeArchetype == "coastal" ||
               profile.terrainLanguage == "coastal-cliff" ||
               profile.terrainLanguage == "harbor-bluffs" ||
               profile.terrainLanguage == "island-shelf" ||
               profile.climateArchetype == "marine";
    }

    private static bool ProfileIsWetland(KeywordWorldProfileData profile)
    {
        if (profile == null)
        {
            return false;
        }

        return profile.biomeArchetype == "wetland" ||
               profile.terrainLanguage == "wetland-basin" ||
               profile.terrainLanguage == "river-delta";
    }

    private static bool ProfileIsVolcanic(KeywordWorldProfileData profile)
    {
        if (profile == null)
        {
            return false;
        }

        return profile.climateArchetype == "volcanic" ||
               profile.biomeArchetype == "volcanic-highlands" ||
               profile.terrainLanguage == "volcanic-rift" ||
               profile.terrainLanguage == "ash-cone";
    }

    private static bool ProfileIsFrozen(KeywordWorldProfileData profile)
    {
        if (profile == null)
        {
            return false;
        }

        return profile.climateArchetype == "cold" ||
               profile.biomeArchetype == "snowfield" ||
               profile.terrainLanguage == "frozen-ridge";
    }

    private static bool ProfileIsUrban(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (profile.civilizationTheme == "urban" ||
                profile.mobilityTheme == "automotive" ||
                profile.settlementDensity >= 0.62f);
    }

    private static bool ProfileSupportsRoadVehicles(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (profile.mobilityTheme == "automotive" ||
                profile.mobilityTheme == "civic-cart" ||
                profile.mobilityTheme == "harbor-cart" ||
                profile.vehicleDensity >= 0.24f);
    }

    private static bool ProfileSupportsSucculentFlora(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (profile.floraTheme == "succulent-scrub" ||
                profile.floraTheme == "succulent-oasis" ||
                profile.succulentDensity >= 0.3f);
    }

    private static bool ProfilePrefersClassicalSculpture(KeywordWorldProfileData profile)
    {
        return profile != null &&
               (profile.iconographyTheme == "classical-deity" ||
                profile.civilizationTheme == "classical" ||
                profile.classicalBias >= 0.38f);
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
        {
            if (text.Contains(needles[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeKeyword(string keyword)
    {
        return string.IsNullOrWhiteSpace(keyword) ? DefaultWorldKeyword : keyword.Trim();
    }

    private static int normalizedHash(string text)
    {
        unchecked
        {
            int hash = 17;
            string normalized = NormalizeKeyword(text);
            for (int i = 0; i < normalized.Length; i++)
            {
                hash = hash * 31 + normalized[i];
            }

            return hash;
        }
    }
}
