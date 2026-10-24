using UnityEngine;
using UnityEngine.UI;

/// <summary>Authored uGUI references. Edit DreamRoomUI.prefab to change hierarchy, layout and styling.</summary>
[DisallowMultipleComponent]
public sealed class DreamRoomUIView : MonoBehaviour
{
    public Canvas uiCanvas;
    public RectTransform uiSafeArea, uiLoadingRoot, uiHudRoot, uiHudPanel, uiToolbar;
    public RectTransform uiReferences, uiTouchHints;
    public Text uiLoadingText, uiHudTitle, uiHudDetails, uiStatusText, uiPauseLabel, uiToggleLabel;
    public Button uiPauseEvolution, uiRollbackEvolution, uiSaveAndMenu, uiForgetDream;
    public Text uiReferenceInfo, uiCreatureReferenceInfo, uiOpenAssetInfo;
    public RawImage uiReferencePreview, uiCreaturePreview, uiOpenAssetPreview;
    public Button uiRefreshReference, uiRefreshCreature, uiRefreshAsset;
    public RectTransform uiMenuRoot, uiAlbumRoot;
    public RectTransform uiAlbumConsent, uiAlbumImporting, uiAlbumReview;
    public InputField uiKeywordInput;
    public Button uiGenerateKeyword, uiContinueWorld, uiGenerateBackrooms, uiOpenAlbum, uiDeleteAlbumData;
    public Button uiImportAlbum, uiGenerateAlbum, uiReselectAlbum, uiCloseAlbum;
    public Text uiMenuMessage, uiSavedWorld, uiAlbumAvailability, uiAlbumMessage, uiAlbumProgress;
    public Text uiAlbumCount, uiAlbumMetrics, uiAlbumSubjects, uiDistortionLabel, uiCloseAlbumLabel;
    public Slider uiDistortionSlider;
    public Image[] uiAlbumPalette = new Image[3];
    public Button uiToggleWorldInfo, uiResetPlayer, uiRebuildWorld;
    public Text uiAndroidDiagnosticsNotice;
    public DreamMobileControls mobileControls;
    [Tooltip("Use the device CJK font when a label still uses Unity's default font. Assigned custom fonts are preserved.")]
    public bool useDeviceFontForDefaultLabels = true;
    [Tooltip("Start with the world information panel collapsed on touch devices so movement controls remain visible.")]
    public bool collapseInformationOnMobile = true;
    private Font deviceFont;
    private DreamRoomUIFit[] responsiveFits;

    private void Awake()
    {
        responsiveFits = GetComponentsInChildren<DreamRoomUIFit>(true);
        if (uiAndroidDiagnosticsNotice != null)
            uiAndroidDiagnosticsNotice.gameObject.SetActive(Application.platform == RuntimePlatform.Android);
        if (useDeviceFontForDefaultLabels) UseDeviceFont();
    }

    private void LateUpdate()
    {
        Rect screen = Screen.safeArea;
        if (screen.width <= 0f || screen.height <= 0f) screen = new Rect(0, 0, Screen.width, Screen.height);
        ApplySafeArea(new Rect(screen.x / Mathf.Max(1, Screen.width), screen.y / Mathf.Max(1, Screen.height),
            screen.width / Mathf.Max(1, Screen.width), screen.height / Mathf.Max(1, Screen.height)));
    }

    public void ApplySafeArea(Rect normalizedArea)
    {
        if (uiSafeArea == null) return;
        Vector2 lower = new Vector2(Mathf.Clamp01(normalizedArea.xMin), Mathf.Clamp01(normalizedArea.yMin));
        Vector2 upper = new Vector2(Mathf.Clamp01(normalizedArea.xMax), Mathf.Clamp01(normalizedArea.yMax));
        if (uiSafeArea.anchorMin != lower) uiSafeArea.anchorMin = lower;
        if (uiSafeArea.anchorMax != upper) uiSafeArea.anchorMax = upper;
        RefreshResponsiveLayout();
    }

    public void RefreshResponsiveLayout()
    {
        if (responsiveFits == null) responsiveFits = GetComponentsInChildren<DreamRoomUIFit>(true);
        foreach (DreamRoomUIFit fit in responsiveFits)
            if (fit != null && fit.enabled) fit.RefreshSize();
    }

    private void UseDeviceFont()
    {
        Font builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        deviceFont = Font.CreateDynamicFontFromOSFont(new[] { "PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC",
            "Noto Sans SC", "Droid Sans Fallback", "Arial Unicode MS", "Arial", "sans-serif" }, 18);
        if (deviceFont == null) return;
        foreach (Text label in GetComponentsInChildren<Text>(true))
            if (label.font == null || label.font == builtin) label.font = deviceFont;
    }

    private void OnDestroy()
    {
        if (deviceFont != null) Destroy(deviceFont);
    }
}
