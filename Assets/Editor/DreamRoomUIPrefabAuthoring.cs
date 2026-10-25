using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>One-time authoring tools. Normal builds validate the existing asset without regenerating user layouts.</summary>
public static class DreamRoomUIPrefabAuthoring
{
    public const string PrefabPath = "Assets/LocalContent/UI/DreamRoomUI.prefab";
    public const string ScenePath = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Tools/DreamRoom UI/Upgrade Exploration Map")]
    public static void UpgradeExplorationMap()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try {
            UpgradeExplorationMap(root.GetComponent<DreamRoomUIView>());
            ValidatePrefab(root);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Debug.Log("UI_EXPLORATION_MAP_UPGRADE_PASS: authored map viewport/actions added to existing Addressables prefab; designer hierarchy preserved");
    }

    private static void UpgradeExplorationMap(DreamRoomUIView view)
    {
        // Repair early-authored assets as well as newly added graphics without
        // recreating the existing panel or overwriting designer adjustments.
        if (view.uiMapGraphic != null && view.uiMapGraphic.GetComponent<CanvasRenderer>() == null)
            view.uiMapGraphic.gameObject.AddComponent<CanvasRenderer>();
        // Idempotent: never replace a map panel that a designer has already edited.
        if (view.uiMapRoot != null && view.uiMapGraphic != null && view.uiOpenMap != null) return;
        view.uiOpenMap = DreamUGUI.Button(view.uiToolbar, "OpenExplorationMap", "地图 [M]", null, 44f);
        view.uiMapRoot = DreamUGUI.Rect(view.uiSafeArea, "ExplorationMap"); DreamUGUI.Stretch(view.uiMapRoot);
        Image background = view.uiMapRoot.gameObject.AddComponent<Image>(); background.color = new Color(.025f, .045f, .06f, .98f); background.raycastTarget = true;
        RectTransform header = DreamUGUI.Row(view.uiMapRoot, "MapHeader", 46f);
        MapTopRow(header, 12f, 46f);
        Text title = DreamUGUI.Text(header, "MapTitle", "探索地图", 24); title.alignment = TextAnchor.MiddleLeft;
        view.uiCloseMap = DreamUGUI.Button(header, "CloseMap", "关闭地图 ×", null, 46f);
        LayoutElement close = view.uiCloseMap.GetComponent<LayoutElement>(); close.flexibleWidth = 0f; close.preferredWidth = 152f;
        view.uiMapStatus = DreamUGUI.Text(view.uiMapRoot, "MapStatus", "北 ↑  ·  当前位置与已探索区域", 16);
        RectTransform status = view.uiMapStatus.rectTransform;
        status.anchorMin = new Vector2(0f, 1f); status.anchorMax = Vector2.one; status.pivot = new Vector2(.5f, 1f);
        status.anchoredPosition = new Vector2(0f, -66f); status.sizeDelta = new Vector2(-32f, 50f);
        RectTransform viewport = DreamUGUI.Rect(view.uiMapRoot, "MapViewport"); DreamUGUI.Stretch(viewport);
        viewport.offsetMin = new Vector2(16f, 136f); viewport.offsetMax = new Vector2(-16f, -120f);
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform picture = DreamUGUI.Rect(viewport, "ExploredRoomsAndTrail"); DreamUGUI.Stretch(picture);
        view.uiMapGraphic = picture.gameObject.AddComponent<DreamExplorationMapGraphic>(); view.uiMapGraphic.raycastTarget = true;
        RectTransform actions = DreamUGUI.Row(view.uiMapRoot, "MapActions", 46f);
        actions.anchorMin = Vector2.zero; actions.anchorMax = new Vector2(1f, 0f); actions.pivot = new Vector2(.5f, 0f);
        actions.anchoredPosition = new Vector2(0f, 78f); actions.sizeDelta = new Vector2(-32f, 46f);
        actions.GetComponent<HorizontalLayoutGroup>().spacing = 6f;
        view.uiMapZoomOut = DreamUGUI.Button(actions, "ZoomOut", "−", null, 46f);
        view.uiMapZoomIn = DreamUGUI.Button(actions, "ZoomIn", "+", null, 46f);
        foreach (Button button in new[] { view.uiMapZoomOut, view.uiMapZoomIn }) {
            LayoutElement element = button.GetComponent<LayoutElement>(); element.flexibleWidth = 0f; element.preferredWidth = 46f;
        }
        view.uiMapCenter = DreamUGUI.Button(actions, "CenterOnPlayer", "我的位置", null, 46f);
        view.uiMapMarker = DreamUGUI.Button(actions, "MarkCurrentPosition", "标记这里", null, 46f);
        view.uiMapClearMarker = DreamUGUI.Button(actions, "ClearMarker", "清除路标", null, 46f);
        view.uiMapHome = DreamUGUI.Button(actions, "RouteToSpawn", "起点路线", null, 46f);
        view.uiMapLegend = DreamUGUI.Text(view.uiMapRoot, "MapLegend", "青色：你  ·  绿色：起点  ·  橙色：路标  ·  黄色：返回路线", 14);
        RectTransform legend = view.uiMapLegend.rectTransform;
        legend.anchorMin = Vector2.zero; legend.anchorMax = new Vector2(1f, 0f); legend.pivot = new Vector2(.5f, 0f);
        legend.anchoredPosition = new Vector2(0f, 12f); legend.sizeDelta = new Vector2(-32f, 56f);
        view.uiMapRoot.gameObject.SetActive(false);
    }

    private static void MapTopRow(RectTransform row, float y, float height)
    {
        row.anchorMin = new Vector2(0f, 1f); row.anchorMax = Vector2.one; row.pivot = new Vector2(.5f, 1f);
        row.anchoredPosition = new Vector2(0f, -y); row.sizeDelta = new Vector2(-32f, height);
    }

    [MenuItem("Tools/DreamRoom UI/Upgrade Touch Navigation")]
    public static void UpgradeTouchNavigation()
    {
        // Move the existing authored controls, preserving their colors/fonts and
        // prefab identities. Never regenerate the designer's complete hierarchy.
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try {
            UpgradeTouchNavigation(root.GetComponent<DreamRoomUIView>());
            ValidatePrefab(root);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Debug.Log("UI_TOUCH_NAVIGATION_UPGRADE_PASS: fixed menu entry/close actions and visible world toolbar preserved as authored prefab objects");
    }

    private static void UpgradeTouchNavigation(DreamRoomUIView view)
    {
        RectTransform startupDock = FixedActionDock(view.uiMenuRoot, "StartupActions");
        view.uiGenerateBackrooms.transform.SetParent(startupDock, false);
        view.uiContinueWorld.transform.SetParent(startupDock, false);
        view.uiGenerateBackrooms.GetComponentInChildren<Text>().text = "直接进入后室 · 离线";
        view.uiContinueWorld.GetComponentInChildren<Text>().text = "关闭菜单 · 继续探索";
        DreamUGUI.Size(view.uiGenerateBackrooms.gameObject, 52f);
        DreamUGUI.Size(view.uiContinueWorld.gameObject, 52f);

        RectTransform albumDock = FixedActionDock(view.uiAlbumRoot, "AlbumActions");
        view.uiCloseAlbum.transform.SetParent(albumDock, false);
        DreamUGUI.Size(view.uiCloseAlbum.gameObject, 52f);
        view.uiSaveAndMenu.transform.SetParent(view.uiToolbar, false);
        view.uiSaveAndMenu.GetComponentInChildren<Text>().text = "选择世界";
        view.uiResetPlayer.GetComponentInChildren<Text>().text = "角色复位";
        view.uiRebuildWorld.GetComponentInChildren<Text>().text = "重建世界";
        view.uiToggleLabel.text = "关闭信息 ×";
    }

    private static RectTransform FixedActionDock(RectTransform panel, string name)
    {
        var dock = panel.Find(name) as RectTransform;
        if (dock == null) dock = DreamUGUI.Row(panel, name, 52f);
        dock.anchorMin = new Vector2(0f, 0f); dock.anchorMax = new Vector2(1f, 0f);
        dock.pivot = new Vector2(.5f, 0f);
        dock.offsetMin = new Vector2(20f, 14f); dock.offsetMax = new Vector2(-20f, 66f);
        dock.SetAsLastSibling();
        ScrollRect scroll = panel.GetComponent<ScrollRect>();
        Vector2 inset = scroll.viewport.offsetMin; inset.y = 80f; scroll.viewport.offsetMin = inset;
        if (scroll.verticalScrollbar != null) {
            RectTransform bar = (RectTransform)scroll.verticalScrollbar.transform;
            Vector2 barInset = bar.offsetMin; barInset.y = 84f; bar.offsetMin = barInset;
        }
        return dock;
    }

    [MenuItem("Tools/DreamRoom UI/Create Missing Prefab and Scene Preview")]
    public static void EnsurePrefabAndScene()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) prefab = CreatePrefab();
        ValidatePrefab(prefab);
        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try {
            DreamRoomUIView existing = null;
            foreach (GameObject root in scene.GetRootGameObjects()) {
                existing = root.GetComponentInChildren<DreamRoomUIView>(true);
                if (existing != null) break;
            }
            if (existing == null) {
                var preview = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                preview.tag = "EditorOnly";
                PrefabUtility.RecordPrefabInstancePropertyModifications(preview);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
        finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        AssetDatabase.SaveAssets();
        Debug.Log("DREAMROOM_UI_PREFAB_AUTHORED: " + PrefabPath + "; connected Editor scene preview preserved.");
    }

    public static void CreateAndValidateBatch()
    {
        try {
            EnsurePrefabAndScene();
            AssetDatabase.ForceReserializeAssets(new[] { PrefabPath }, ForceReserializeAssetsOptions.ReserializeAssets);
            EnvTestAddressables.ConfigureLocal();
            ValidateBuildScenes();
            Debug.Log("DREAMROOM_UI_PREFAB_PASS");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error) {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    [MenuItem("Tools/DreamRoom UI/Open UI Prefab")]
    public static void OpenPrefab()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) throw new InvalidOperationException("Create the UI prefab first.");
        AssetDatabase.OpenAsset(prefab);
    }

    private static GameObject CreatePrefab()
    {
        EnsureFolder("Assets/LocalContent/UI");
        RectTransform root = DreamUGUI.Rect(null, "DreamRoom UI");
        try {
            var view = root.gameObject.AddComponent<DreamRoomUIView>();
            view.uiCanvas = root.gameObject.AddComponent<Canvas>();
            view.uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            view.uiCanvas.sortingOrder = 100;
            var scaler = root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = .5f;
            root.gameObject.AddComponent<GraphicRaycaster>();
            var events = new GameObject("UI EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            events.transform.SetParent(root, false);
            view.uiSafeArea = DreamUGUI.Rect(root, "SafeArea"); DreamUGUI.Stretch(view.uiSafeArea);
            view.uiLoadingRoot = DreamUGUI.ScrollPanel(view.uiSafeArea, "Loading", out RectTransform loading);
            DreamUGUI.Text(loading, "LoadingTitle", "DreamRoom", 28);
            view.uiLoadingText = DreamUGUI.Text(loading, "LoadingMessage", "正在加载本地资源…");
            BuildWorldMenus(view, view.uiSafeArea);
            BuildWorldHUD(view, view.uiSafeArea);
            BuildMobileControls(view);
            UpgradeTouchNavigation(view);
            UpgradeExplorationMap(view);
            AuthorLayout(view);
            view.uiLoadingRoot.gameObject.SetActive(false);
            view.uiAlbumRoot.gameObject.SetActive(false);
            view.uiHudRoot.gameObject.SetActive(false);
            view.uiAlbumImporting.gameObject.SetActive(false);
            view.uiAlbumReview.gameObject.SetActive(false);
            view.uiAndroidDiagnosticsNotice.gameObject.SetActive(false);
            ValidatePrefab(root.gameObject);
            return PrefabUtility.SaveAsPrefabAsset(root.gameObject, PrefabPath);
        }
        finally { UnityEngine.Object.DestroyImmediate(root.gameObject); }
    }

    private static void AuthorLayout(DreamRoomUIView view)
    {
        Center(view.uiLoadingRoot, 620f, 180f, 24f);
        Center(view.uiMenuRoot, 680f, 700f, 24f);
        Center(view.uiAlbumRoot, 680f, 740f, 24f);
        TopLeft(view.uiToolbar, 12f, 12f, 640f, 44f, new Vector2(24f, 0f), false);
        TopLeft(view.uiHudPanel, 12f, 66f, 640f, 550f, new Vector2(24f, 148f), true);
        RectTransform status = view.uiStatusText.rectTransform;
        status.anchorMin = status.anchorMax = new Vector2(.5f, 0f);
        status.pivot = new Vector2(.5f, 0f); status.anchoredPosition = new Vector2(0f, 14f);
        status.sizeDelta = new Vector2(760f, 64f);
        Fit(status, new Vector2(760f, 64f), new Vector2(24f, 0f), false);
        view.uiTouchHints.anchorMin = view.uiTouchHints.anchorMax = new Vector2(.5f, 0f);
        view.uiTouchHints.pivot = new Vector2(.5f, 0f);
        view.uiTouchHints.anchoredPosition = new Vector2(0f, 8f);
        view.uiTouchHints.sizeDelta = new Vector2(700f, 42f);
        // The visible joystick/look surfaces carry their own labels on touch devices.
        view.uiTouchHints.gameObject.SetActive(false);
    }

    private static void Center(RectTransform rect, float width, float height, float margin)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(width, height);
        Fit(rect, new Vector2(width, height), Vector2.one * margin, true);
    }

    private static void TopLeft(RectTransform rect, float x, float y, float width, float height, Vector2 margin, bool fitHeight)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
        Fit(rect, new Vector2(width, height), margin, fitHeight);
    }

    private static void Fit(RectTransform rect, Vector2 maximum, Vector2 margin, bool fitHeight)
    {
        var fit = rect.gameObject.AddComponent<DreamRoomUIFit>();
        fit.maximumSize = maximum; fit.minimumMargin = margin; fit.fitHeight = fitHeight;
        fit.ConfigureTracking(); fit.RefreshSize();
    }

    private static void BuildMobileControls(DreamRoomUIView view)
    {
        RectTransform root = DreamUGUI.Rect(view.uiHudRoot, "MobileControls");
        DreamUGUI.Stretch(root);
        // Behind the HUD so a scrolling info panel retains its touch ownership.
        root.SetAsFirstSibling();
        view.mobileControls = root.gameObject.AddComponent<DreamMobileControls>();
        Image look = DreamUGUI.Image(root, "LookPad", new Color(.12f, .22f, .27f, .12f));
        look.raycastTarget = true;
        look.rectTransform.anchorMin = new Vector2(.52f, 0f); look.rectTransform.anchorMax = new Vector2(1f, .74f);
        look.rectTransform.offsetMin = new Vector2(12f, 26f); look.rectTransform.offsetMax = new Vector2(-138f, -12f);
        view.mobileControls.lookPad = look.gameObject.AddComponent<DreamTouchLookPad>();
        Text lookLabel = DreamUGUI.Text(look.transform, "LookLabel", "拖动环视", 20);
        lookLabel.alignment = TextAnchor.LowerCenter; DreamUGUI.Stretch(lookLabel.rectTransform, 14f);

        Image joystick = DreamUGUI.Image(root, "MovementJoystick", new Color(.12f, .22f, .27f, .55f));
        joystick.raycastTarget = true;
        joystick.rectTransform.anchorMin = joystick.rectTransform.anchorMax = new Vector2(0f, 0f);
        joystick.rectTransform.pivot = new Vector2(.5f, .5f);
        joystick.rectTransform.anchoredPosition = new Vector2(146f, 150f);
        joystick.rectTransform.sizeDelta = new Vector2(180f, 180f);
        view.mobileControls.joystick = joystick.gameObject.AddComponent<DreamTouchJoystick>();
        Image handle = DreamUGUI.Image(joystick.transform, "JoystickHandle", new Color(.45f, .83f, .83f, .8f));
        handle.rectTransform.anchorMin = handle.rectTransform.anchorMax = handle.rectTransform.pivot = new Vector2(.5f, .5f);
        handle.rectTransform.anchoredPosition = Vector2.zero; handle.rectTransform.sizeDelta = new Vector2(64f, 64f);
        view.mobileControls.joystick.handle = handle.rectTransform;
        Text move = DreamUGUI.Text(joystick.transform, "MovementLabel", "移动", 20);
        move.alignment = TextAnchor.MiddleCenter; DreamUGUI.Stretch(move.rectTransform);

        view.mobileControls.sprint = HoldButton(root, "SprintHold", "冲刺", new Vector2(-74f, 240f));
        view.mobileControls.ascend = HoldButton(root, "AscendHold", "升空", new Vector2(-74f, 130f));
        root.gameObject.SetActive(false);
    }

    private static DreamTouchButton HoldButton(Transform parent, string name, string label, Vector2 position)
    {
        Image image = DreamUGUI.Image(parent, name, new Color(.12f, .22f, .27f, .85f));
        image.raycastTarget = true;
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(1f, 0f);
        image.rectTransform.pivot = new Vector2(.5f, .5f); image.rectTransform.anchoredPosition = position;
        image.rectTransform.sizeDelta = new Vector2(96f, 90f);
        DreamTouchButton hold = image.gameObject.AddComponent<DreamTouchButton>(); hold.targetGraphic = image;
        Text text = DreamUGUI.Text(image.transform, "Label", label, 22);
        text.alignment = TextAnchor.MiddleCenter; DreamUGUI.Stretch(text.rectTransform, 8f);
        return hold;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    public static void ValidatePrefab(GameObject prefab)
    {
        if (prefab == null) throw new BuildFailedException("DreamRoom UI prefab is missing: " + PrefabPath);
        var view = prefab.GetComponent<DreamRoomUIView>();
        if (view == null || prefab.CompareTag("EditorOnly"))
            throw new BuildFailedException("UI prefab must have DreamRoomUIView and an Untagged root. Only its scene preview is EditorOnly.");
        foreach (var field in typeof(DreamRoomUIView).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)) {
            if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType) && (UnityEngine.Object)field.GetValue(view) == null)
                throw new BuildFailedException("DreamRoom UI prefab has a missing reference: " + field.Name);
        }
        if (view.uiAlbumPalette == null || view.uiAlbumPalette.Length != 3 || Array.Exists(view.uiAlbumPalette, image => image == null))
            throw new BuildFailedException("DreamRoom UI palette requires three authored images.");
        foreach (Text text in prefab.GetComponentsInChildren<Text>(true))
            if (text.font == null) throw new BuildFailedException("UI label requires a persistent font asset: " + text.name);
        if (view.mobileControls.joystick == null || view.mobileControls.lookPad == null ||
            view.mobileControls.sprint == null || view.mobileControls.ascend == null || view.mobileControls.joystick.handle == null)
            throw new BuildFailedException("DreamRoom mobile controls have missing references.");
    }

    public static void ValidateBuildScenes()
    {
        ValidatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
        foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes) {
            if (!buildScene.enabled) continue;
            Scene scene = SceneManager.GetSceneByPath(buildScene.path);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(buildScene.path, OpenSceneMode.Additive);
            try {
                foreach (GameObject root in scene.GetRootGameObjects()) {
                    foreach (DreamRoomUIView view in root.GetComponentsInChildren<DreamRoomUIView>(true))
                        ValidatePreview(view);
                }
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }
    }

    private static void ValidatePreview(DreamRoomUIView view)
    {
        GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(view.gameObject);
        if (root == null || !root.CompareTag("EditorOnly") ||
            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) != PrefabPath)
            throw new BuildFailedException("Scene UI must be the connected EditorOnly DreamRoomUI preview. Player UI loads from Addressables.");
        PropertyModification[] modifications = PrefabUtility.GetPropertyModifications(root);
        if (modifications != null) foreach (PropertyModification modification in modifications) {
            if (PrefabUtility.IsDefaultOverride(modification)) continue;
            // Rect sizes controlled by the responsive component are derived editor
            // output, just like LayoutGroup sizes. Its maximum/margin/enabled fields
            // remain real overrides and must be applied before a build.
            if (modification.target is RectTransform drivenRect) {
                DreamRoomUIFit fit = drivenRect.GetComponent<DreamRoomUIFit>();
                if (fit != null && fit.enabled &&
                    ((modification.propertyPath == "m_SizeDelta.x" && fit.fitWidth) ||
                     (modification.propertyPath == "m_SizeDelta.y" && fit.fitHeight))) continue;
            }
            if (modification.target == PrefabUtility.GetCorrespondingObjectFromSource(root) &&
                modification.propertyPath == "m_TagString" && modification.value == "EditorOnly") continue;
            throw new BuildFailedException("Apply scene UI edits to DreamRoomUI.prefab before building (select DreamRoomUIView > Apply Scene Edits to Addressable Prefab). Unapplied property: " + modification.propertyPath);
        }
        if (PrefabUtility.GetAddedComponents(root).Count > 0 || PrefabUtility.GetRemovedComponents(root).Count > 0 ||
            PrefabUtility.GetAddedGameObjects(root).Count > 0 || PrefabUtility.GetRemovedGameObjects(root).Count > 0)
            throw new BuildFailedException("Apply added/removed UI objects to DreamRoomUI.prefab before building.");
    }
    private static void BuildWorldHUD(DreamRoomUIView view, RectTransform parent)
    {
        view.uiHudRoot = DreamUGUI.Rect(parent, "WorldHUD"); DreamUGUI.Stretch(view.uiHudRoot);
        view.uiToolbar = DreamUGUI.Row(view.uiHudRoot, "WorldToolbar");
        view.uiToggleWorldInfo = DreamUGUI.Button(view.uiToolbar, "ToggleWorldInfo", "收起信息", null);
        view.uiToggleLabel = view.uiToggleWorldInfo.GetComponentInChildren<Text>();
        view.uiResetPlayer = DreamUGUI.Button(view.uiToolbar, "ResetPlayer", "角色复位 [R]", null);
        view.uiRebuildWorld = DreamUGUI.Button(view.uiToolbar, "RebuildWorld", "重建世界 [N]", null);
        view.uiHudPanel = DreamUGUI.ScrollPanel(view.uiHudRoot, "WorldInfo", out RectTransform content);
        view.uiHudTitle = DreamUGUI.Text(content, "WorldTitle", string.Empty, 24);
        view.uiHudDetails = DreamUGUI.Text(content, "WorldDetails", string.Empty, 15);
        RectTransform evolution = DreamUGUI.Row(content, "EvolutionActions", 46f);
        view.uiPauseEvolution = DreamUGUI.Button(evolution, "PauseEvolution", "暂停规则进化", null, 46f);
        view.uiPauseLabel = view.uiPauseEvolution.GetComponentInChildren<Text>();
        view.uiRollbackEvolution = DreamUGUI.Button(evolution, "RollbackEvolution", "回退上一版规则", null, 46f);
        view.uiSaveAndMenu = DreamUGUI.Button(content, "SaveAndMenu", "保存并选择世界", null);
        view.uiForgetDream = DreamUGUI.Button(content, "ForgetDream", "删除梦境及照片线索", null);
        view.uiReferences = DreamUGUI.Column(content, "WorldReferences");
        BuildReferenceCard(view.uiReferences, "SceneReference", "真实场景参考图", null,
            out view.uiReferenceInfo, out view.uiReferencePreview, out view.uiRefreshReference);
        BuildReferenceCard(view.uiReferences, "CreatureReference", "怪物参考图", null,
            out view.uiCreatureReferenceInfo, out view.uiCreaturePreview, out view.uiRefreshCreature);
        BuildReferenceCard(view.uiReferences, "OpenAssetReference", "开源3D参考", null,
            out view.uiOpenAssetInfo, out view.uiOpenAssetPreview, out view.uiRefreshAsset);

        view.uiStatusText = DreamUGUI.Text(view.uiHudRoot, "WorldStatus", string.Empty, 18);
        view.uiStatusText.alignment = TextAnchor.MiddleCenter;
        view.uiTouchHints = DreamUGUI.Row(view.uiHudRoot, "TouchHints", 42f);
        Text move = DreamUGUI.Text(view.uiTouchHints, "MoveHint", "左下区域拖动：移动", 16);
        Text look = DreamUGUI.Text(view.uiTouchHints, "LookHint", "右下区域拖动：环视", 16);
        move.alignment = look.alignment = TextAnchor.MiddleCenter;
        DreamUGUI.Size(move.gameObject, 42f); DreamUGUI.Size(look.gameObject, 42f);
    }

    private static void BuildReferenceCard(Transform parent, string name, string title, UnityEngine.Events.UnityAction refresh,
        out Text info, out RawImage preview, out Button button)
    {
        var column = DreamUGUI.Column(parent, name);
        DreamUGUI.Space(column, 8f);
        DreamUGUI.Text(column, "Title", title, 20);
        info = DreamUGUI.Text(column, "Description", string.Empty, 14);
        preview = DreamUGUI.Rect(column, "Preview").gameObject.AddComponent<RawImage>();
        preview.raycastTarget = false; DreamUGUI.Size(preview.gameObject, 160f);
        button = DreamUGUI.Button(column, "Refresh" + name, "刷新", null);
    }

    private static void BuildWorldMenus(DreamRoomUIView view, RectTransform parent)
    {
        view.uiMenuRoot = DreamUGUI.ScrollPanel(parent, "StartupMenu", out RectTransform menu);
        DreamUGUI.Text(menu, "StartupTitle", "Keyword Scenic World", 28);
        DreamUGUI.Text(menu, "StartupDescription", "输入一个关键词，程序会按相关场景特征生成世界。");
        DreamUGUI.Text(menu, "KeywordExamples", "示例：雪山神殿 / 海岸灯塔 / 沙漠遗迹 / 后室 / backrooms", 14);
        DreamUGUI.Space(menu, 8f);
        DreamUGUI.Text(menu, "KeywordLabel", "新世界关键词");
        view.uiKeywordInput = DreamUGUI.Input(menu, "KeywordInput", string.Empty,
            null);
        view.uiGenerateKeyword = DreamUGUI.Button(menu, "GenerateKeyword", "按关键词生成", null);
        view.uiContinueWorld = DreamUGUI.Button(menu, "ContinueWorld", "进入上次世界", null, 48f);
        view.uiGenerateBackrooms = DreamUGUI.Button(menu, "GenerateBackrooms", "生成后室 · 无限迷宫（离线可用）", null, 48f);
        view.uiMenuMessage = DreamUGUI.Text(menu, "MenuStatus", string.Empty);
        view.uiSavedWorld = DreamUGUI.Text(menu, "SavedWorldSummary", string.Empty, 14);
        DreamUGUI.Space(menu, 8f);
        view.uiOpenAlbum = DreamUGUI.Button(menu, "OpenAlbum", "从相册生成 · 私人梦境", null);
        view.uiDeleteAlbumData = DreamUGUI.Button(menu, "DeleteAlbumData", "删除相册梦境存档及线索", null);
        DreamUGUI.Text(menu, "LocalAlbumNotice", "相册梦境只在本机处理", 14);

        view.uiAlbumRoot = DreamUGUI.ScrollPanel(parent, "AlbumDreamMenu", out RectTransform album);
        DreamUGUI.Text(album, "AlbumTitle", "相册梦境 / 熟悉的陌生之地", 26);
        DreamUGUI.Text(album, "AlbumDescription", "综合相册中多张照片的配色、构图与轮廓，生成失序房间和生物。超过 64 张时均匀抽样；检测到的人物或动物启发生物形态。");
        DreamUGUI.Space(album, 8f);

        view.uiAlbumConsent = DreamUGUI.Column(album, "AlbumConsent");
        view.uiAlbumAvailability = DreamUGUI.Text(view.uiAlbumConsent, "AlbumAvailability", "相册支持状态会在运行时显示");
        DreamUGUI.Text(view.uiAlbumConsent, "AlbumPrivacy", "处理方式：本机检测人物、动物及粗略身形。照片与识别结果不上传，不读取位置与拍摄时间，不识别身份。\n保存量化配色、抽象构图及贴图、结构、动作的生成配方；不保存原图或缩略图。未识别主体的照片仍可启发皮肤与环境。\n这是艺术化联想，不判断真实心理；新内容通过预算、通路或运动约束检查后应用。", 14);

        view.uiAndroidDiagnosticsNotice = DreamUGUI.Text(view.uiAlbumConsent, "AndroidDiagnosticsNotice", "Android：本地模型可离线运行；识别 SDK 可能发送运行诊断数据。", 14);

        view.uiImportAlbum = DreamUGUI.Button(view.uiAlbumConsent, "ImportAlbum", "同意本机处理 · 选择相册并批量读取", null, 52f);

        view.uiAlbumImporting = DreamUGUI.Column(album, "AlbumImporting");
        DreamUGUI.Text(view.uiAlbumImporting, "ImportInstructions", "请在系统窗口中选择相册或相册文件夹。至少需要 2 张可用图片；每批最多分析 64 张，原图不会保存。");
        view.uiAlbumProgress = DreamUGUI.Text(view.uiAlbumImporting, "AlbumProgress", string.Empty);

        view.uiAlbumReview = DreamUGUI.Column(album, "AlbumReview");
        view.uiAlbumCount = DreamUGUI.Text(view.uiAlbumReview, "AlbumPhotoCount", string.Empty);
        RectTransform palette = DreamUGUI.Row(view.uiAlbumReview, "AlbumPalette", 56f);
        for (int i = 0; i < view.uiAlbumPalette.Length; i++)
            view.uiAlbumPalette[i] = DreamUGUI.Image(palette, "Palette" + i, Color.white, 56f);
        view.uiAlbumMetrics = DreamUGUI.Text(view.uiAlbumReview, "AlbumMetrics", string.Empty);
        view.uiAlbumSubjects = DreamUGUI.Text(view.uiAlbumReview, "AlbumSubjects", string.Empty, 14);
        view.uiDistortionLabel = DreamUGUI.Text(view.uiAlbumReview, "DistortionLabel", string.Empty);
        view.uiDistortionSlider = DreamUGUI.Slider(view.uiAlbumReview, "DistortionSlider", .5f, null);
        view.uiGenerateAlbum = DreamUGUI.Button(view.uiAlbumReview, "GenerateAlbum", "由这批相册线索生成梦境", null, 48f);
        view.uiReselectAlbum = DreamUGUI.Button(view.uiAlbumReview, "ReselectAlbum", "清除并重新选择", null);

        DreamUGUI.Space(album, 8f);
        view.uiAlbumMessage = DreamUGUI.Text(album, "AlbumStatus", string.Empty, 14);
        view.uiCloseAlbum = DreamUGUI.Button(album, "CloseAlbum", "清除本次选择并返回", null);
        view.uiCloseAlbumLabel = view.uiCloseAlbum.GetComponentInChildren<Text>();
    }
}

[CustomEditor(typeof(DreamRoomUIView))]
public sealed class DreamRoomUIViewInspector : Editor
{
    public override void OnInspectorGUI()
    {
        EditorGUILayout.HelpBox("此 UI 是 Addressables 管理的真实 Prefab。可以进入 Prefab Mode 调整布局与样式。场景里的实例用于编辑预览；场景调整完成后点击下方按钮应用，构建时从 Addressables 加载。DreamRoomUIFit 的 Maximum Size 控制响应式面板尺寸；禁用该组件可完全手动布局。", MessageType.Info);
        var view = (DreamRoomUIView)target;
        using (new EditorGUI.DisabledScope(Application.isPlaying)) {
            if (GUILayout.Button("Open Addressable UI Prefab")) DreamRoomUIPrefabAuthoring.OpenPrefab();
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(view.gameObject);
            if (root != null && !EditorUtility.IsPersistent(root) && root.CompareTag("EditorOnly") &&
                GUILayout.Button("Apply Scene Edits to Addressable Prefab")) {
                root.tag = "Untagged";
                PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                try { PrefabUtility.ApplyPrefabInstance(root, InteractionMode.UserAction); }
                finally {
                    root.tag = "EditorOnly";
                    PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                    EditorSceneManager.MarkSceneDirty(root.scene);
                }
                AssetDatabase.SaveAssets();
            }
        }
        DrawDefaultInspector();
    }
}

public sealed class DreamRoomUIBuildValidation : IPreprocessBuildWithReport
{
    public int callbackOrder => -100;
    public void OnPreprocessBuild(BuildReport report) => DreamRoomUIPrefabAuthoring.ValidateBuildScenes();
}
