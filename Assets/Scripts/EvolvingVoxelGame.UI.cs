using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed partial class EvolvingVoxelGame
{
    private Canvas uiCanvas;
    private RectTransform uiSafeArea, uiLoadingRoot, uiHudRoot, uiHudPanel, uiToolbar;
    private RectTransform uiReferences, uiTouchHints;
    private Text uiLoadingText, uiHudTitle, uiHudDetails, uiStatusText, uiPauseLabel, uiToggleLabel;
    private Button uiPauseEvolution, uiRollbackEvolution, uiSaveAndMenu, uiForgetDream;
    private Text uiReferenceInfo, uiCreatureReferenceInfo, uiOpenAssetInfo;
    private RawImage uiReferencePreview, uiCreaturePreview, uiOpenAssetPreview;
    private Button uiRefreshReference, uiRefreshCreature, uiRefreshAsset;
    private bool uiHudExpanded = true;
    private float uiNextStatusRefresh;
    private WorldSessionState uiLastSession;
    private AlbumDreamImportState uiLastAlbumState;

    private DreamRoomUIView uiView;
    private bool ownsUIInstance;
    private VoxelPlayerController uiBoundPlayer;
    private readonly List<Action> uiUnbindActions = new List<Action>();

    private void EnsureWorldUI()
    {
        if (uiView != null) return;
        // The connected scene instance is directly editable in Editor Play mode.
        // Player builds strip that preview and retain the Addressables prefab handle.
        uiView = FindAnyObjectByType<DreamRoomUIView>(FindObjectsInactive.Include);
        if (uiView == null) {
            if (WorldAssets.UIPrefab == null) return;
            uiView = Instantiate(WorldAssets.UIPrefab, transform).GetComponent<DreamRoomUIView>();
            ownsUIInstance = true;
        }
        uiView.gameObject.SetActive(true);
        uiCanvas = uiView.uiCanvas;
        uiSafeArea = uiView.uiSafeArea;
        uiLoadingRoot = uiView.uiLoadingRoot;
        uiHudRoot = uiView.uiHudRoot;
        uiHudPanel = uiView.uiHudPanel;
        uiToolbar = uiView.uiToolbar;
        uiReferences = uiView.uiReferences;
        uiTouchHints = uiView.uiTouchHints;
        uiLoadingText = uiView.uiLoadingText;
        uiHudTitle = uiView.uiHudTitle;
        uiHudDetails = uiView.uiHudDetails;
        uiStatusText = uiView.uiStatusText;
        uiPauseLabel = uiView.uiPauseLabel;
        uiToggleLabel = uiView.uiToggleLabel;
        uiPauseEvolution = uiView.uiPauseEvolution;
        uiRollbackEvolution = uiView.uiRollbackEvolution;
        uiSaveAndMenu = uiView.uiSaveAndMenu;
        uiForgetDream = uiView.uiForgetDream;
        uiReferenceInfo = uiView.uiReferenceInfo;
        uiCreatureReferenceInfo = uiView.uiCreatureReferenceInfo;
        uiOpenAssetInfo = uiView.uiOpenAssetInfo;
        uiReferencePreview = uiView.uiReferencePreview;
        uiCreaturePreview = uiView.uiCreaturePreview;
        uiOpenAssetPreview = uiView.uiOpenAssetPreview;
        uiRefreshReference = uiView.uiRefreshReference;
        uiRefreshCreature = uiView.uiRefreshCreature;
        uiRefreshAsset = uiView.uiRefreshAsset;
        uiMenuRoot = uiView.uiMenuRoot;
        uiAlbumRoot = uiView.uiAlbumRoot;
        uiAlbumConsent = uiView.uiAlbumConsent;
        uiAlbumImporting = uiView.uiAlbumImporting;
        uiAlbumReview = uiView.uiAlbumReview;
        uiKeywordInput = uiView.uiKeywordInput;
        uiGenerateKeyword = uiView.uiGenerateKeyword;
        uiContinueWorld = uiView.uiContinueWorld;
        uiGenerateBackrooms = uiView.uiGenerateBackrooms;
        uiOpenAlbum = uiView.uiOpenAlbum;
        uiDeleteAlbumData = uiView.uiDeleteAlbumData;
        uiImportAlbum = uiView.uiImportAlbum;
        uiGenerateAlbum = uiView.uiGenerateAlbum;
        uiReselectAlbum = uiView.uiReselectAlbum;
        uiCloseAlbum = uiView.uiCloseAlbum;
        uiMenuMessage = uiView.uiMenuMessage;
        uiSavedWorld = uiView.uiSavedWorld;
        uiAlbumAvailability = uiView.uiAlbumAvailability;
        uiAlbumMessage = uiView.uiAlbumMessage;
        uiAlbumProgress = uiView.uiAlbumProgress;
        uiAlbumCount = uiView.uiAlbumCount;
        uiAlbumMetrics = uiView.uiAlbumMetrics;
        uiAlbumSubjects = uiView.uiAlbumSubjects;
        uiDistortionLabel = uiView.uiDistortionLabel;
        uiCloseAlbumLabel = uiView.uiCloseAlbumLabel;
        uiDistortionSlider = uiView.uiDistortionSlider;
        uiAlbumPalette = uiView.uiAlbumPalette;
        uiHudExpanded = !(uiView.UsesTouchControls && uiView.collapseInformationOnMobile);
        BindWorldUIActions();
        BindWorldMenuActions();
        BindExplorationMapUI();
        LayoutWorldUI();
    }

    private void LateUpdate() => RefreshWorldUI();

    private void OnEnable()
    {
        if (uiCanvas != null) uiCanvas.gameObject.SetActive(true);
    }

    private void BindUI(Button button, UnityAction action)
    {
        button.onClick.AddListener(action);
        uiUnbindActions.Add(() => { if (button != null) button.onClick.RemoveListener(action); });
    }

    private void BindUI(InputField field, UnityAction<string> action)
    {
        field.onValueChanged.AddListener(action);
        uiUnbindActions.Add(() => { if (field != null) field.onValueChanged.RemoveListener(action); });
    }

    private void BindUI(Slider slider, UnityAction<float> action)
    {
        slider.onValueChanged.AddListener(action);
        uiUnbindActions.Add(() => { if (slider != null) slider.onValueChanged.RemoveListener(action); });
    }

    private void ReleaseWorldUI()
    {
        SetExplorationMapOpen(false);
        foreach (Action unbind in uiUnbindActions) unbind();
        uiUnbindActions.Clear();
        if (uiBoundPlayer != null) uiBoundPlayer.SetMobileControls(null);
        uiBoundPlayer = null;
        if (uiView != null) {
            uiView.mobileControls.ResetInput();
            uiView.gameObject.SetActive(false);
            if (ownsUIInstance) Destroy(uiView.gameObject);
        }
        uiView = null; uiCanvas = null; ownsUIInstance = false;
    }

    private void BindWorldUIActions()
    {
        BindUI(uiView.uiToggleWorldInfo, () => {
            if (sessionState != WorldSessionState.InWorld) return;
            uiHudExpanded = !uiHudExpanded;
            RefreshWorldUI();
        });
        BindUI(uiView.uiResetPlayer, () => {
            if (sessionState == WorldSessionState.InWorld) ResetPlayerToSafeGround();
        });
        BindUI(uiView.uiRebuildWorld, () => {
            if (sessionState == WorldSessionState.InWorld) RebuildWorldFromScratch();
        });
        BindUI(uiPauseEvolution, () => {
            if (sessionState != WorldSessionState.InWorld) return;
            bool paused = IsBackroomsWorld ? DreamCreatureEvolutionPaused && DreamSceneCreationPaused : AdaptiveEvolutionPaused;
            if (IsBackroomsWorld) { DreamCreatureEvolutionPaused = !paused; DreamSceneCreationPaused = !paused; }
            else AdaptiveEvolutionPaused = !paused;
            MarkDirty(); uiNextStatusRefresh = 0f;
        });
        BindUI(uiRollbackEvolution, () => {
            if (sessionState != WorldSessionState.InWorld) return;
            bool restored = IsBackroomsWorld ? RollbackDreamCreatureEvolution() | RollbackDreamSceneCreation() : RollbackAdaptiveEvolution();
            if (restored && IsBackroomsWorld) { DreamCreatureEvolutionPaused = true; DreamSceneCreationPaused = true; }
            SetStatus(restored ? "已回退可恢复的内容配方，并暂停自动进化。" : "尚无可回退记录，或需要等待生物落地。", 5f);
            uiNextStatusRefresh = 0f;
        });
        BindUI(uiSaveAndMenu, () => {
            if (sessionState == WorldSessionState.InWorld) ReturnToWorldMenu();
        });
        BindUI(uiForgetDream, () => {
            if (sessionState == WorldSessionState.InWorld && IsAlbumDreamWorld) ForgetAlbumDreamData();
        });
        BindUI(uiRefreshReference, () => {
            if (sessionState == WorldSessionState.InWorld && !IsBackroomsWorld) BeginReferencePhotoRefresh(true);
        });
        BindUI(uiRefreshCreature, () => {
            if (sessionState == WorldSessionState.InWorld && !IsBackroomsWorld) BeginCreatureReferenceRefresh(true);
        });
        BindUI(uiRefreshAsset, () => {
            if (sessionState == WorldSessionState.InWorld && !IsBackroomsWorld) BeginOpenAssetReferenceRefresh(true);
        });
    }

    private void RefreshWorldUI()
    {
        if (Instance != this) return;
        EnsureWorldUI();
        if (uiCanvas == null) return;
        bool inWorld = IsContentReady && sessionState == WorldSessionState.InWorld;
        bool album = IsContentReady && !inWorld && albumDreamImportState != AlbumDreamImportState.Closed;
        uiLoadingRoot.gameObject.SetActive(!IsContentReady);
        uiMenuRoot.gameObject.SetActive(IsContentReady && !inWorld && !album);
        uiAlbumRoot.gameObject.SetActive(album);
        uiHudRoot.gameObject.SetActive(inWorld);
        uiLoadingText.text = WorldAssets.Error == null ? "正在加载本地资源…" : "本地资源加载失败，请重新启动应用。";
        RefreshWorldMenus();
        bool changedView = uiLastSession != sessionState || uiLastAlbumState != albumDreamImportState;
        if (changedView) {
            uiNextStatusRefresh = 0f;
            // Input focus must not survive into a hidden panel or the active world.
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected != null && !selected.activeInHierarchy) EventSystem.current.SetSelectedGameObject(null);
            Canvas.ForceUpdateCanvases();
            uiMenuRoot.GetComponent<ScrollRect>().verticalNormalizedPosition = 1f;
            uiAlbumRoot.GetComponent<ScrollRect>().verticalNormalizedPosition = 1f;
            uiLastSession = sessionState; uiLastAlbumState = albumDreamImportState;
        }
        uiHudPanel.gameObject.SetActive(inWorld && uiHudExpanded);
        uiToggleLabel.text = uiHudExpanded ? "关闭信息 ×" : "世界信息";
        uiTouchHints.gameObject.SetActive(false);
        if (uiBoundPlayer != playerMover) {
            if (uiBoundPlayer != null) uiBoundPlayer.SetMobileControls(null);
            uiBoundPlayer = playerMover;
            if (uiBoundPlayer != null) uiBoundPlayer.SetMobileControls(uiView.mobileControls);
        }
        RefreshExplorationMapUI(inWorld);
        uiView.mobileControls.Configure(inWorld && !mapOpen && uiView.UsesTouchControls, !IsFirstPersonWorld);
        if (inWorld) {
            bool paused = IsBackroomsWorld ? DreamCreatureEvolutionPaused && DreamSceneCreationPaused : AdaptiveEvolutionPaused;
            uiPauseLabel.text = paused ? "恢复规则进化" : "暂停规则进化";
            uiForgetDream.gameObject.SetActive(IsAlbumDreamWorld);
            uiReferences.gameObject.SetActive(!IsBackroomsWorld);
            uiStatusText.gameObject.SetActive(statusMessageTimer > 0f);
            uiStatusText.text = statusMessage;
            if (Time.unscaledTime >= uiNextStatusRefresh) {
                RefreshWorldHUDText();
                uiNextStatusRefresh = Time.unscaledTime + .2f;
            }
        }
        LayoutWorldUI();
    }

    private void RefreshWorldHUDText()
    {
        uiHudTitle.text = IsAlbumDreamWorld ? "相册梦境 · 熟悉的陌生之地" : IsBackroomsWorld ? "后室 · 无尽房间" : "持续演化世界";
        string controls = Application.isMobilePlatform ? "左侧摇杆移动 · 右侧拖动环视 · 按住冲刺/升空键" : IsBackroomsWorld
            ? "WASD 移动 · 鼠标环视 · Shift 冲刺 · M 地图 · R 安全复位 · Esc 释放鼠标"
            : "WASD 移动 · Shift 冲刺 · Space 升空 · M 地图 · R 复位 · N 重建 · Esc 释放鼠标";
        string summary = $"{controls}\n关键词 {CurrentWorldKeyword}\n主题摘要 {CurrentWorldSummary}\n";
        if (IsBackroomsWorld) {
            summary += $"{BackroomsStatus}\n第一人称探索 · 室内生物 {DreamCreatureCount} · 邻近房间随行加载\n" +
                $"探索时间 {worldAge:0.0}s · 自动保存 {(saveDirty ? "等待中" : "已同步")}\n" +
                $"怪物从玩家与环境反馈中学习，保留有效行为并持续演化。\n\n{DreamCreatureStatus}\n\n{DreamSceneCreationStatus}";
        } else {
            summary += $"世界年龄 {worldAge:0.0}s · 演化阶段 {evolutionStage} · 世界半径 {CurrentWorldRadius}\n" +
                $"建筑数量 {BuildingCount} · 怪物数量 {MonsterCount} · 单位尺寸 {BlockSize:0.00}\n" +
                $"近区静默半径 {PlayerQuietRadius} · 活动平坦区 {TraversalReserveRadius} · 密度压力 {SceneryDensityPressure:0.00}\n" +
                $"自动保存 {(saveDirty ? "等待中" : "已同步")} · 丰富度 {RichnessScore}\n\n{EvolutionSummary}";
            RefreshWorldReferenceUI();
        }
        uiHudDetails.text = summary;
    }

    private void RefreshWorldReferenceUI()
    {
        uiReferenceInfo.text = $"状态 {referenceSyncState}\n主题 {activeReferenceThemeLabel}\n{activeReferenceTitle}\n" +
            $"关键词 {ReferenceQueryLabel(activeReferenceQuery)}\n来源 {(string.IsNullOrWhiteSpace(activeReferenceUrl) ? "等待新图" : "Wikimedia Commons")}";
        uiCreatureReferenceInfo.text = $"状态 {creatureReferenceSyncState} · 数量 {monsters.Count}\n" +
            $"人形 {CountMonstersByBodyClass(true)} · 四足 {CountMonstersByBodyClass(false)} · 飞行 {CountFlyingMonsters()}\n" +
            $"主题 {activeCreatureReferenceLabel}\n{activeCreatureReferenceTitle}\n关键词 {ReferenceQueryLabel(activeCreatureReferenceQuery)}\n" +
            $"来源 {(string.IsNullOrWhiteSpace(activeCreatureReferenceUrl) ? "等待新图" : "Wikimedia Commons")}";
        uiOpenAssetInfo.text = $"状态 {openAssetSyncState}\n域 {activeOpenAssetDomainLabel}\n模型 {activeOpenAssetId}\n{activeOpenAssetTitle}\n来源 {activeOpenAssetSource}";
        UpdateReferencePreview(uiReferencePreview, referencePreviewTexture);
        UpdateReferencePreview(uiCreaturePreview, creatureReferencePreviewTexture);
        UpdateReferencePreview(uiOpenAssetPreview, openAssetPreviewTexture);
        uiRefreshReference.interactable = !referenceFetchInProgress;
        uiRefreshCreature.interactable = !creatureReferenceFetchInProgress;
        uiRefreshAsset.interactable = !openAssetFetchInProgress;
    }

    private static string ReferenceQueryLabel(string value) => string.IsNullOrWhiteSpace(value)
        ? "等待自动选择关键词" : value.Replace(" filetype:bitmap", string.Empty);

    private static void UpdateReferencePreview(RawImage preview, Texture texture)
    {
        preview.texture = texture;
        preview.gameObject.SetActive(texture != null);
        if (texture == null) return;
        // Crop, rather than stretch, the original reference image to its preview frame.
        float sourceAspect = (float)texture.width / Mathf.Max(1, texture.height);
        float frameAspect = Mathf.Max(1f, preview.rectTransform.rect.width) / Mathf.Max(1f, preview.rectTransform.rect.height);
        float width = Mathf.Min(1f, frameAspect / sourceAspect), height = Mathf.Min(1f, sourceAspect / frameAspect);
        preview.uvRect = new Rect((1f - width) * .5f, (1f - height) * .5f, width, height);
    }

    private void LayoutWorldUI()
    {
        if (uiView == null) return;
        Rect area = Screen.safeArea;
        if (area.width <= 0f || area.height <= 0f) area = new Rect(0, 0, Screen.width, Screen.height);
        LayoutWorldUIForValidation(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), area);
    }

    // Update only the safe-area anchors. Panel anchors, positions, fonts, colors and
    // CanvasScaler settings remain authored in the prefab (including scene overrides).
    private void LayoutWorldUIForValidation(float width, float height, Rect safeArea)
    {
        uiView.ApplySafeArea(new Rect(safeArea.x / width, safeArea.y / height,
            safeArea.width / width, safeArea.height / height));
    }
}
