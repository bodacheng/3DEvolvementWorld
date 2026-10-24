using UnityEngine;
using UnityEngine.UI;

public sealed partial class EvolvingVoxelGame
{
    private RectTransform uiMenuRoot, uiAlbumRoot;
    private RectTransform uiAlbumConsent, uiAlbumImporting, uiAlbumReview;
    private InputField uiKeywordInput;
    private Button uiGenerateKeyword, uiContinueWorld, uiGenerateBackrooms, uiOpenAlbum, uiDeleteAlbumData;
    private Button uiImportAlbum, uiGenerateAlbum, uiReselectAlbum, uiCloseAlbum;
    private Text uiMenuMessage, uiSavedWorld, uiAlbumAvailability, uiAlbumMessage, uiAlbumProgress;
    private Text uiAlbumCount, uiAlbumMetrics, uiAlbumSubjects, uiDistortionLabel, uiCloseAlbumLabel;
    private Slider uiDistortionSlider;
    private Image[] uiAlbumPalette;

    private bool CanUseStartupMenu => sessionState == WorldSessionState.MainMenu &&
        albumDreamImportState == AlbumDreamImportState.Closed;

    private void BindWorldMenuActions()
    {
        BindUI(uiKeywordInput, value => { if (CanUseStartupMenu) menuKeywordInput = value; });
        BindUI(uiGenerateKeyword, () => {
            if (CanUseStartupMenu && !string.IsNullOrWhiteSpace(menuKeywordInput))
                StartCoroutine(GenerateWorldFromKeywordCoroutine(menuKeywordInput));
        });
        BindUI(uiContinueWorld, () => {
            if (CanUseStartupMenu && hasSavedWorldSnapshot) ContinueFromSavedWorld();
        });
        BindUI(uiGenerateBackrooms, () => {
            if (!CanUseStartupMenu) return;
            menuKeywordInput = "后室";
            StartCoroutine(GenerateWorldFromKeywordCoroutine(menuKeywordInput));
        });
        BindUI(uiOpenAlbum, () => {
            if (CanUseStartupMenu && AlbumPhotoImportBridge.IsAvailable) OpenAlbumDreamMenu();
        });
        BindUI(uiDeleteAlbumData, () => {
            if (CanUseStartupMenu) ForgetAlbumDreamData();
        });
        BindUI(uiImportAlbum, () => {
            if (sessionState == WorldSessionState.MainMenu &&
                albumDreamImportState == AlbumDreamImportState.Consent && AlbumPhotoImportBridge.IsAvailable)
                BeginAlbumDreamImport();
        });
        BindUI(uiDistortionSlider, value => {
            if (sessionState == WorldSessionState.MainMenu && albumDreamImportState == AlbumDreamImportState.Review)
                albumDreamDistortion = Mathf.Clamp01(value);
        });
        BindUI(uiGenerateAlbum, () => {
            if (sessionState == WorldSessionState.MainMenu &&
                albumDreamImportState == AlbumDreamImportState.Review && pendingAlbumDream != null)
                GenerateAlbumDream();
        });
        BindUI(uiReselectAlbum, () => {
            if (sessionState == WorldSessionState.MainMenu && albumDreamImportState == AlbumDreamImportState.Review)
                OpenAlbumDreamMenu();
        });
        BindUI(uiCloseAlbum, () => {
            if (sessionState == WorldSessionState.MainMenu && albumDreamImportState != AlbumDreamImportState.Closed)
                ClearAlbumDreamSelection();
        });
    }

    private void RefreshWorldMenus()
    {
        bool menuEnabled = CanUseStartupMenu;
        // Do not replace the live edit buffer or composition while the field owns focus.
        if (!uiKeywordInput.isFocused && uiKeywordInput.text != (menuKeywordInput ?? string.Empty))
            uiKeywordInput.SetTextWithoutNotify(menuKeywordInput ?? string.Empty);
        uiKeywordInput.interactable = menuEnabled;
        uiGenerateKeyword.interactable = menuEnabled && !string.IsNullOrWhiteSpace(menuKeywordInput);
        uiContinueWorld.interactable = menuEnabled && hasSavedWorldSnapshot;
        uiGenerateBackrooms.interactable = menuEnabled;
        uiOpenAlbum.interactable = menuEnabled && AlbumPhotoImportBridge.IsAvailable;
        uiDeleteAlbumData.interactable = menuEnabled;
        uiMenuMessage.text = sessionState == WorldSessionState.Generating
            ? (IsBackroomsKeyword(menuKeywordInput) ? "正在本机生成后室…" : "正在分析关键词与场景特征，请稍等...") : menuMessage;
        uiSavedWorld.text = hasSavedWorldSnapshot
            ? $"上次世界关键词 {savedWorldKeyword}\n主题摘要 {savedWorldSummary}\n世界年龄 {savedWorldAge:0.0}s   阶段 {savedWorldStage}   半径 {savedWorldRadius}"
            : "还没有找到上次生成世界的存档。";

        bool reviewing = albumDreamImportState == AlbumDreamImportState.Review && pendingAlbumDream != null;
        bool importing = albumDreamImportState == AlbumDreamImportState.Importing;
        bool albumEnabled = sessionState == WorldSessionState.MainMenu;
        uiAlbumConsent.gameObject.SetActive(!reviewing && !importing);
        uiAlbumImporting.gameObject.SetActive(importing);
        uiAlbumReview.gameObject.SetActive(reviewing);
        uiAlbumAvailability.text = AlbumPhotoImportBridge.AvailabilityNote;
        uiImportAlbum.interactable = albumEnabled && albumDreamImportState == AlbumDreamImportState.Consent &&
            AlbumPhotoImportBridge.IsAvailable;
        uiGenerateAlbum.interactable = albumEnabled && reviewing;
        uiReselectAlbum.interactable = albumEnabled && reviewing;
        uiDistortionSlider.interactable = albumEnabled && reviewing;
        uiCloseAlbum.interactable = albumEnabled && albumDreamImportState != AlbumDreamImportState.Closed;
        uiCloseAlbumLabel.text = importing ? "取消导入并返回" : "清除本次选择并返回";
        uiAlbumMessage.text = albumImportMessage;
        uiAlbumProgress.text = albumSelectedPhotos > 0
            ? $"可访问 {albumTotalPhotos} 张 · 进度 {albumProcessedPhotos}/{albumSelectedPhotos} · 已读取 {albumPhotoSamples.Count} 张"
            : "等待选择相册…";

        if (!reviewing) return;
        uiAlbumCount.text = $"可访问 {Mathf.Max(albumTotalPhotos, pendingAlbumDream.sourcePhotoCount)} 张 · 已合并 {pendingAlbumDream.sourcePhotoCount} 张的线索";
        for (int i = 0; i < uiAlbumPalette.Length; i++)
            uiAlbumPalette[i].color = new Color(pendingAlbumDream.paletteR[i], pendingAlbumDream.paletteG[i], pendingAlbumDream.paletteB[i]);
        uiAlbumMetrics.text = $"明度 {pendingAlbumDream.meanLuminance:P0}   对比 {pendingAlbumDream.contrast:P0}   轮廓复杂度 {pendingAlbumDream.edgeComplexity:P0}";
        int subjects = pendingAlbumDream.creatureSeeds?.Length ?? 0;
        uiAlbumSubjects.text = subjects > 0
            ? $"检测到 {subjects} 个生物形态线索 · 生成艺术化变体，不复制人物身份"
            : "未检测到可靠的人物/动物线索，将使用程序生成的生物形态。";
        uiDistortionLabel.text = $"扭曲强度 {albumDreamDistortion:P0}     朦胧 ← → 失序";
        uiDistortionSlider.SetValueWithoutNotify(albumDreamDistortion);
    }
}
