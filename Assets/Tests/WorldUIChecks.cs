#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

public sealed partial class EvolvingVoxelGame
{
    // Runs only after AlbumDreamChecks installs its synthetic world and temporary save.
    // It never invokes a photo picker or deletes an album/world through the UI.
    public void ValidateWorldUIRuntime()
    {
        RequireGeneration(IsAlbumDreamWorld && !string.IsNullOrEmpty(albumValidationDirectory) &&
            savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal),
            "uGUI checks require the isolated synthetic world save");
        EnsureWorldUI();
        // The generation fixture disables this MonoBehaviour to freeze world/network
        // simulation. Activate only its UI tree while driving these events explicitly.
        bool wasUIActive = uiCanvas.gameObject.activeSelf;
        uiCanvas.gameObject.SetActive(true);
        Canvas originalCanvas = uiCanvas;
        int elementCount = uiCanvas.GetComponentsInChildren<RectTransform>(true).Length;
        EnsureWorldUI();
        RequireGeneration(uiCanvas == originalCanvas &&
            uiCanvas.GetComponentsInChildren<RectTransform>(true).Length == elementCount,
            "repeated UI initialization duplicated the canvas or controls");
        RequireGeneration(uiCanvas.GetComponent<CanvasScaler>() != null &&
            uiCanvas.GetComponent<GraphicRaycaster>() != null, "uGUI canvas lacks scaling or pointer raycasting");
        EventSystem[] eventSystems = FindObjectsByType<EventSystem>();
        RequireGeneration(eventSystems.Length == 1 && EventSystem.current != null &&
            EventSystem.current.GetComponent<InputSystemUIInputModule>() != null,
            "uGUI must use one active EventSystem with the Input System UI module");
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        RequireGeneration(typeof(EvolvingVoxelGame).GetMethod("OnGUI", privateInstance) == null &&
            typeof(VoxelPlayerController).GetMethod("OnGUI", privateInstance) == null,
            "runtime UI still uses an IMGUI OnGUI entry point");

        WorldSessionState previousSession = sessionState;
        string previousKeyword = menuKeywordInput;
        bool previousSnapshot = hasSavedWorldSnapshot;
        float previousDistortion = albumDreamDistortion;
        bool previousCreaturePause = DreamCreatureEvolutionPaused;
        bool previousScenePause = DreamSceneCreationPaused;
        try
        {
            sessionState = WorldSessionState.MainMenu;
            ClearAlbumDreamSelection();
            RefreshWorldUI();
            RequireGeneration(uiMenuRoot.gameObject.activeInHierarchy && !uiAlbumRoot.gameObject.activeInHierarchy &&
                !uiHudRoot.gameObject.activeInHierarchy, "startup menu visibility is inconsistent with game state");

            InputField keyword = FindUICheck<InputField>("KeywordInput");
            Button generate = FindUICheck<Button>("GenerateKeyword");
            keyword.text = "  ";
            RefreshWorldUI();
            RequireGeneration(menuKeywordInput == "  " && !generate.interactable,
                "empty keyword input did not update the model and disable generation");
            keyword.text = "海岸灯塔 测试";
            RefreshWorldUI();
            RequireGeneration(menuKeywordInput == "海岸灯塔 测试" && generate.interactable,
                "uGUI InputField edits are not connected to keyword generation");
            EventSystem.current.SetSelectedGameObject(keyword.gameObject);
            RequireGeneration(VoxelPlayerController.IsTextInputFocused(),
                "selected uGUI keyword input does not suppress gameplay keyboard shortcuts");
            // Drive InputField's actual editing/IME path, including its deferred focus
            // activation, rather than testing only direct assignment of the text property.
            EventSystem.current.UpdateModules();
            EventSystem.current.SendMessage("Update", SendMessageOptions.RequireReceiver);
            keyword.text = string.Empty;
            keyword.ActivateInputField();
            keyword.SendMessage("LateUpdate", SendMessageOptions.RequireReceiver);
            RequireGeneration(keyword.isFocused, "keyword input did not activate for keyboard editing");
            keyword.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.A, character = 'a' });
            keyword.ProcessEvent(new Event { type = EventType.KeyDown, character = '海' });
            RequireGeneration(keyword.text == "a海" && menuKeywordInput == "a海",
                "focused InputField did not deliver Latin and Chinese characters to the keyword model");
            keyword.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Backspace });
            RequireGeneration(keyword.text == "a" && menuKeywordInput == "a",
                "focused InputField backspace did not update the keyword model");
            keyword.DeactivateInputField();
            keyword.text = "海岸灯塔 测试";
            hasSavedWorldSnapshot = false;
            RefreshWorldUI();
            RequireGeneration(!FindUICheck<Button>("ContinueWorld").interactable,
                "continue is available without a saved world");
            hasSavedWorldSnapshot = previousSnapshot;

            sessionState = WorldSessionState.Generating;
            RefreshWorldUI();
            RequireGeneration(!keyword.interactable && !generate.interactable &&
                !FindUICheck<Button>("ContinueWorld").interactable &&
                !FindUICheck<Button>("GenerateBackrooms").interactable &&
                !FindUICheck<Button>("OpenAlbum").interactable &&
                !FindUICheck<Button>("DeleteAlbumData").interactable,
                "generation does not disable conflicting startup actions");
            RequireGeneration(!VoxelPlayerController.IsTextInputFocused(),
                "disabled keyword field incorrectly retains gameplay input ownership");
            ClickUICheck(FindUICheck<Button>("OpenAlbum"));
            RequireGeneration(albumDreamImportState == AlbumDreamImportState.Closed,
                "disabled album button opened during generation");

            sessionState = WorldSessionState.MainMenu;
            RefreshWorldUI();
            if (AlbumPhotoImportBridge.IsAvailable) ClickUICheck(FindUICheck<Button>("OpenAlbum"));
            else OpenAlbumDreamMenu();
            RefreshWorldUI();
            RequireGeneration(albumDreamImportState == AlbumDreamImportState.Consent &&
                uiAlbumRoot.gameObject.activeInHierarchy && !uiMenuRoot.gameObject.activeInHierarchy &&
                FindUICheck<Button>("ImportAlbum").interactable == AlbumPhotoImportBridge.IsAvailable,
                "album consent state is not represented by its uGUI controls");
            RequireGeneration(!VoxelPlayerController.IsTextInputFocused() && EventSystem.current.currentSelectedGameObject == null,
                "hidden startup input retained keyboard focus over the album menu");

            PrepareSyntheticUIAlbumReview();
            Slider distortion = FindUICheck<Slider>("DistortionSlider");
            distortion.value = .27f;
            RequireGeneration(Mathf.Abs(albumDreamDistortion - .27f) < .0001f,
                "album distortion slider does not update the generated-world setting");
            RequireGeneration(FindUICheck<Button>("GenerateAlbum").interactable,
                "synthetic album review cannot be generated");
            ClickUICheck(FindUICheck<Button>("ReselectAlbum"));
            RefreshWorldUI();
            RequireGeneration(albumDreamImportState == AlbumDreamImportState.Consent && pendingAlbumDream == null &&
                !distortion.gameObject.activeInHierarchy, "reselect did not clear the previous album review");

            albumDreamImportState = AlbumDreamImportState.Importing;
            albumImportRequest = string.Empty; // No native operation exists in this synthetic import.
            albumSelectedPhotos = 8;
            albumProcessedPhotos = 3;
            RefreshWorldUI();
            RequireGeneration(FindUICheck<Text>("AlbumProgress").text.Contains("3/8") &&
                FindUICheck<Button>("CloseAlbum").interactable,
                "import progress or cancellation is unavailable in uGUI");
            ClickUICheck(FindUICheck<Button>("CloseAlbum"));
            RefreshWorldUI();
            RequireGeneration(albumDreamImportState == AlbumDreamImportState.Closed &&
                pendingAlbumDream == null && albumPhotoSamples.Count == 0 && uiMenuRoot.gameObject.activeInHierarchy,
                "album cancel did not return to the startup menu and clear its temporary data");

            ValidateWorldUILayouts();
            sessionState = WorldSessionState.InWorld;
            RefreshWorldUI();
            ValidateWorldUIHud();
            ValidateAuthoredUIAndMobileControls();
            ValidatePhoneTouchPipeline();
        }
        finally
        {
            ClearAlbumDreamSelection();
            menuKeywordInput = previousKeyword;
            hasSavedWorldSnapshot = previousSnapshot;
            albumDreamDistortion = previousDistortion;
            DreamCreatureEvolutionPaused = previousCreaturePause;
            DreamSceneCreationPaused = previousScenePause;
            sessionState = previousSession;
            playerMover.SetInputEnabled(false);
            EventSystem.current.SetSelectedGameObject(null);
            RefreshWorldUI();
            uiCanvas.gameObject.SetActive(wasUIActive);
        }
        Debug.Log("WORLD_UGUI_PASS: real Canvas/Input System events, keyword editing, generation gating, synthetic album review/slider/cancel, responsive safe-area layout and HUD persistence controls; " +
            (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null
                ? "rendered pointer raycasts skipped (no graphics device)." : "rendered pointer blocking verified."));
    }

    private T FindUICheck<T>(string name) where T : Component
    {
        foreach (T component in uiCanvas.GetComponentsInChildren<T>(true))
            if (component.gameObject.name == name) return component;
        throw new InvalidOperationException("uGUI check could not find " + name + " (" + typeof(T).Name + ")");
    }

    private static void ClickUICheck(Button button)
    {
        ExecuteEvents.Execute(button.gameObject,
            new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
            ExecuteEvents.pointerClickHandler);
    }

    private void PrepareSyntheticUIAlbumReview()
    {
        pendingAlbumDream = AlbumDreamAnalysis.Analyze(new[]
        {
            AlbumCheckSolid(205, 119, 63), AlbumCheckSolid(38, 85, 141), AlbumCheckSolid(142, 160, 123)
        });
        albumDreamImportState = AlbumDreamImportState.Review;
        albumTotalPhotos = 3;
        albumImportMessage = "仅用于 UI 验证的合成色块；未读取照片。";
        RefreshWorldUI();
    }

    private void ValidateWorldUILayouts()
    {
        foreach (Vector2 viewport in new[] { new Vector2(1280, 720), new Vector2(390, 844), new Vector2(640, 360) })
        {
            Rect safe = new Rect(8, 20, viewport.x - 16, viewport.y - 40);
            WithWorldUIValidationViewport((int)viewport.x, (int)viewport.y, safe, target =>
            {
                sessionState = WorldSessionState.MainMenu;
                ClearAlbumDreamSelection();
                RefreshWorldUI();
                LayoutWorldUIForValidation(viewport.x, viewport.y, safe);
                Canvas.ForceUpdateCanvases();
                ValidateUIVisiblePanel(uiMenuRoot);
                ValidateUIScrollReachability(uiMenuRoot, FindUICheck<Button>("DeleteAlbumData").transform as RectTransform);
                PrepareSyntheticUIAlbumReview();
                LayoutWorldUIForValidation(viewport.x, viewport.y, safe);
                Canvas.ForceUpdateCanvases();
                ValidateUIVisiblePanel(uiAlbumRoot);
                ValidateUIScrollReachability(uiAlbumRoot, FindUICheck<Button>("CloseAlbum").transform as RectTransform);
            });
        }
        ClearAlbumDreamSelection();
        RefreshWorldUI();
    }

    private void ValidateWorldUIHud()
    {
        RequireGeneration(uiHudRoot.gameObject.activeInHierarchy && !uiMenuRoot.gameObject.activeInHierarchy &&
            !uiAlbumRoot.gameObject.activeInHierarchy, "in-world HUD visibility is inconsistent with game state");
        DreamCreatureEvolutionPaused = false;
        DreamSceneCreationPaused = false;
        RefreshWorldUI();
        ClickUICheck(FindUICheck<Button>("PauseEvolution"));
        RequireGeneration(DreamCreatureEvolutionPaused && DreamSceneCreationPaused,
            "HUD pause does not pause both creature learning and scene evolution");
        RefreshWorldUI();
        ClickUICheck(FindUICheck<Button>("PauseEvolution"));
        RequireGeneration(!DreamCreatureEvolutionPaused && !DreamSceneCreationPaused,
            "HUD resume does not restore both evolution systems");

        WithWorldUIValidationViewport(1280, 720, new Rect(0, 0, 1280, 720), target =>
        {
            RefreshWorldUI();
            LayoutWorldUIForValidation(1280, 720, new Rect(0, 0, 1280, 720));
            Canvas.ForceUpdateCanvases();
            // A newly activated Graphic has depth -1 until Canvas has submitted it
            // for rendering. The geometry check must use a rendered, live canvas.
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            target.Create();
            RenderPipeline.SubmitRenderRequest(playerCamera,
                new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            Canvas.ForceUpdateCanvases();
            RectTransform button = FindUICheck<Button>("ToggleWorldInfo").transform as RectTransform;
            Vector2 hitPoint = RectTransformUtility.WorldToScreenPoint(uiCanvas.worldCamera, button.TransformPoint(button.rect.center));
            var hits = new List<RaycastResult>();
            uiCanvas.GetComponent<GraphicRaycaster>().Raycast(new PointerEventData(EventSystem.current) { position = hitPoint }, hits);
            Graphic graphic = button.GetComponent<Graphic>();
            bool gameplayBlocked = VoxelPlayerController.IsPointerOverUI(hitPoint);
            RequireGeneration(hits.Count > 0 && gameplayBlocked,
                $"uGUI controls are not blocking gameplay pointer capture: point={hitPoint}, canvas={((RectTransform)uiCanvas.transform).rect}, " +
                $"camera={playerCamera.pixelRect}, depth={graphic.depth}, cull={graphic.canvasRenderer.cull}, raycast={graphic.raycastTarget}, " +
                $"directHits={hits.Count}, gameplayBlocked={gameplayBlocked}");
            RequireGeneration(!VoxelPlayerController.IsPointerOverUI(new Vector2(1200, 380)),
                "noninteractive HUD container intercepts the whole game viewport");
        });

        ClickUICheck(FindUICheck<Button>("SaveAndMenu"));
        RefreshWorldUI();
        RequireGeneration(sessionState == WorldSessionState.MainMenu && hasSavedWorldSnapshot && File.Exists(savePath) &&
            uiMenuRoot.gameObject.activeInHierarchy && !uiHudRoot.gameObject.activeInHierarchy,
            "save-and-menu control did not persist the temporary world and open its menu");
        bool pausedInMenu = DreamCreatureEvolutionPaused;
        ClickUICheck(FindUICheck<Button>("PauseEvolution"));
        RequireGeneration(DreamCreatureEvolutionPaused == pausedInMenu,
            "inactive HUD action changed the world from the startup menu");
        ClickUICheck(FindUICheck<Button>("ContinueWorld"));
        RefreshWorldUI();
        RequireGeneration(sessionState == WorldSessionState.InWorld && IsAlbumDreamWorld &&
            uiHudRoot.gameObject.activeInHierarchy && dreamCreatures.Count > 0,
            "continue control did not restore the saved album world and HUD");
        playerMover.SetInputEnabled(false);
    }

    private void ValidateAuthoredUIAndMobileControls()
    {
        RequireGeneration(uiView != null && WorldAssets.UIPrefab != null &&
            WorldAssets.UIPrefab.GetComponent<DreamRoomUIView>() != null,
            "UI must bind an authored Addressable prefab");
        Vector2 originalPosition = uiMenuRoot.anchoredPosition;
        int originalFontSize = uiHudTitle.fontSize;
        Image buttonImage = uiView.uiToggleWorldInfo.GetComponent<Image>();
        Color originalColor = buttonImage.color;
        CanvasScaler scaler = uiCanvas.GetComponent<CanvasScaler>();
        Vector2 originalResolution = scaler.referenceResolution;
        bool originalExpanded = uiHudExpanded;
        try {
            uiMenuRoot.anchoredPosition += new Vector2(7f, -9f);
            uiHudTitle.fontSize = 31;
            buttonImage.color = new Color(.3f, .7f, .8f, .9f);
            scaler.referenceResolution = new Vector2(1200, 680);
            RefreshWorldUI();
            RequireGeneration(uiMenuRoot.anchoredPosition == originalPosition + new Vector2(7f, -9f) &&
                uiHudTitle.fontSize == 31 && buttonImage.color == new Color(.3f, .7f, .8f, .9f) &&
                scaler.referenceResolution == new Vector2(1200, 680),
                "refresh overwrote authored prefab positions, fonts, colors or CanvasScaler settings");
            uiHudExpanded = false;
            RefreshWorldUI();
            WithWorldUIValidationViewport(844, 390, new Rect(28, 0, 788, 390), target => {
                DreamMobileControls controls = uiView.mobileControls;
                controls.Configure(true, true);
                Canvas.ForceUpdateCanvases();
                foreach (RectTransform control in new[] { controls.joystick.transform as RectTransform,
                    controls.lookPad.transform as RectTransform, controls.sprint.transform as RectTransform,
                    controls.ascend.transform as RectTransform }) {
                    Vector3 local = uiSafeArea.InverseTransformPoint(control.TransformPoint(control.rect.center));
                    RequireGeneration(uiSafeArea.rect.Contains(local), control.name + " lies outside landscape safe area");
                }
                if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) {
                    target.Create();
                    RenderPipeline.SubmitRenderRequest(playerCamera,
                        new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    Canvas.ForceUpdateCanvases();
                    foreach (Component control in new Component[] { controls.joystick, controls.lookPad, controls.sprint, controls.ascend }) {
                        var rect = (RectTransform)control.transform;
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(uiCanvas.worldCamera, rect.TransformPoint(rect.rect.center));
                        var hits = new List<RaycastResult>();
                        uiCanvas.GetComponent<GraphicRaycaster>().Raycast(new PointerEventData(EventSystem.current) { position = point }, hits);
                        RequireGeneration(hits.Count > 0 && hits[0].gameObject == control.gameObject,
                            control.name + " is blocked by another authored HUD graphic");
                    }
                }
                controls.Configure(false, false);
            });
        }
        finally {
            uiMenuRoot.anchoredPosition = originalPosition;
            uiHudTitle.fontSize = originalFontSize;
            buttonImage.color = originalColor;
            scaler.referenceResolution = originalResolution;
            uiHudExpanded = originalExpanded;
            RefreshWorldUI();
        }
    }

    private void ValidateUIVisiblePanel(RectTransform panel)
    {
        Rect safe = uiSafeArea.rect;
        var corners = new Vector3[4];
        panel.GetWorldCorners(corners);
        foreach (Vector3 corner in corners)
        {
            Vector3 local = uiSafeArea.InverseTransformPoint(corner);
            RequireGeneration(local.x >= safe.xMin - 1 && local.x <= safe.xMax + 1 &&
                local.y >= safe.yMin - 1 && local.y <= safe.yMax + 1,
                panel.name + " exceeds the responsive safe area");
        }
        RequireGeneration(panel.rect.width > 100 && panel.rect.height > 100,
            panel.name + " collapsed while adapting to a viewport");
    }

    private static void ValidateUIScrollReachability(RectTransform panel, RectTransform bottomControl)
    {
        ScrollRect scroll = panel.GetComponent<ScrollRect>();
        RequireGeneration(scroll != null && scroll.vertical && !scroll.horizontal && scroll.viewport != null &&
            scroll.content != null && scroll.viewport.GetComponent<RectMask2D>() != null,
            panel.name + " cannot scroll overflowing content inside its viewport");
        if (!bottomControl.IsChildOf(scroll.content)) {
            // Closing/cancelling must remain visible in the authored fixed footer,
            // independently of the scroll position of long consent/review text.
            Vector3 fixedCenter = panel.InverseTransformPoint(bottomControl.TransformPoint(bottomControl.rect.center));
            RequireGeneration(panel.rect.Contains(fixedCenter) && bottomControl.rect.height >= 44f,
                panel.name + " fixed footer action is not visible and touchable");
            return;
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 0;
        Canvas.ForceUpdateCanvases();
        Vector3 localCenter = scroll.viewport.InverseTransformPoint(bottomControl.TransformPoint(bottomControl.rect.center));
        Rect view = scroll.viewport.rect;
        RequireGeneration(view.Contains(new Vector2(localCenter.x, localCenter.y)) &&
            bottomControl.rect.width >= 100 && bottomControl.rect.height >= 28,
            panel.name + " cannot reveal a usable final action by scrolling");
        scroll.verticalNormalizedPosition = 1;
        Canvas.ForceUpdateCanvases();
    }

    private void WithWorldUIValidationViewport(int width, int height, Rect safeArea, Action<RenderTexture> inspect)
    {
        CanvasScaler scaler = uiCanvas.GetComponent<CanvasScaler>();
        bool wasScaling = scaler.enabled;
        RenderMode oldMode = uiCanvas.renderMode;
        Camera oldCanvasCamera = uiCanvas.worldCamera;
        float oldPlane = uiCanvas.planeDistance;
        float oldScale = uiCanvas.scaleFactor;
        RenderTexture oldTarget = playerCamera.targetTexture;
        float oldAspect = playerCamera.aspect;
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        try
        {
            scaler.enabled = false;
            uiCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            uiCanvas.worldCamera = playerCamera;
            // Match the production overlay: place the capture canvas immediately
            // beyond the near plane so room walls cannot occlude its controls.
            uiCanvas.planeDistance = playerCamera.nearClipPlane + .001f;
            uiCanvas.scaleFactor = 1f;
            playerCamera.targetTexture = target;
            playerCamera.aspect = width / (float)height;
            Canvas.ForceUpdateCanvases();
            LayoutWorldUIForValidation(width, height, safeArea);
            Canvas.ForceUpdateCanvases();
            inspect(target);
        }
        finally
        {
            playerCamera.targetTexture = oldTarget;
            playerCamera.aspect = oldAspect;
            uiCanvas.renderMode = oldMode;
            uiCanvas.worldCamera = oldCanvasCamera;
            uiCanvas.planeDistance = oldPlane;
            uiCanvas.scaleFactor = oldScale;
            scaler.enabled = wasScaling;
            target.Release();
            Destroy(target);
            LayoutWorldUI();
            Canvas.ForceUpdateCanvases();
        }
    }

    public void CaptureWorldUIValidationViews(string directory)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        WorldSessionState oldSession = sessionState;
        float oldDistortion = albumDreamDistortion;
        string oldKeyword = menuKeywordInput;
        bool wasUIActive = uiCanvas.gameObject.activeSelf;
        bool oldExpanded = uiHudExpanded;
        uiCanvas.gameObject.SetActive(true);
        try
        {
            sessionState = WorldSessionState.MainMenu;
            menuKeywordInput = "海岸灯塔";
            ClearAlbumDreamSelection();
            RefreshWorldUI();
            CaptureWorldUIValidationView(directory, "ugui-startup.png", 1280, 720);
            PrepareSyntheticUIAlbumReview();
            albumDreamDistortion = .65f;
            RefreshWorldUI();
            CaptureWorldUIValidationView(directory, "ugui-album-portrait.png", 390, 844);
            CaptureWorldUIValidationView(directory, "ugui-album-landscape.png", 640, 360);
            CaptureWorldUIValidationView(directory, "ugui-album-landscape-actions.png", 640, 360, true);
            ClearAlbumDreamSelection();
            sessionState = WorldSessionState.InWorld;
            RefreshWorldUI();
            CaptureWorldUIValidationView(directory, "ugui-hud.png", 1280, 720);
            uiHudExpanded = false;
            RefreshWorldUI();
            uiView.mobileControls.Configure(true, !IsFirstPersonWorld);
            CaptureWorldUIValidationView(directory, "ugui-mobile-landscape.png", 844, 390);
        }
        finally
        {
            ClearAlbumDreamSelection();
            sessionState = oldSession;
            albumDreamDistortion = oldDistortion;
            menuKeywordInput = oldKeyword;
            uiHudExpanded = oldExpanded;
            RefreshWorldUI();
            uiCanvas.gameObject.SetActive(wasUIActive);
        }
        Debug.Log("WORLD_UGUI_CAPTURE_PASS: startup, portrait/landscape album review and live HUD rendered as uGUI.");
    }

    private void CaptureWorldUIValidationView(string directory, string name, int width, int height, bool scrollToBottom = false)
    {
        WithWorldUIValidationViewport(width, height, new Rect(0, 0, width, height), target =>
        {
            Canvas.ForceUpdateCanvases();
            ScrollRect scroll = scrollToBottom ? uiAlbumRoot.GetComponent<ScrollRect>() : null;
            float oldScrollPosition = scroll != null ? scroll.verticalNormalizedPosition : 1f;
            if (scroll != null)
            {
                scroll.verticalNormalizedPosition = 0f;
                Canvas.ForceUpdateCanvases();
            }
            target.Create();
            RenderPipeline.SubmitRenderRequest(playerCamera,
                new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            RenderTexture oldActive = RenderTexture.active;
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, name), pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = oldActive;
                Destroy(pixels);
                if (scroll != null) scroll.verticalNormalizedPosition = oldScrollPosition;
            }
        });
    }
}
#endif
