#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

// These checks inject device state into the real prefab's Input Actions and UI
// module. Direct ExecuteEvents calls cannot detect shared-event-data regressions.
public sealed partial class EvolvingVoxelGame
{
    private string phoneValidationSavedWorld;
    private bool phoneValidationUIWasActive;
    private bool phoneValidationTouchPreview;
    private WorldSessionState phoneValidationSession;

    private void ValidatePhoneTouchPipeline()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) {
            Debug.Log("PHONE_TOUCH_PIPELINE_SKIPPED: a graphics device is required for real prefab raycasts");
            return;
        }
        bool previousPreview = uiView.previewTouchControlsInEditor;
        bool previousExpanded = uiHudExpanded;
        WorldSessionState previousSession = sessionState;
        try {
            uiView.previewTouchControlsInEditor = true;
            sessionState = WorldSessionState.InWorld;
            uiHudExpanded = true;
            RefreshWorldUI();
            WithWorldUIValidationViewport(844, 390, new Rect(28, 0, 788, 390), target => {
                using (var touch = new QueuedPhoneTouches(EventSystem.current)) {
                    RenderPhoneTouchUI(target);
                    touch.Tap(701, PhoneTouchCentre(uiView.uiToggleWorldInfo));
                    RefreshWorldUI();
                    RequireGeneration(!uiHudExpanded && !uiHudPanel.gameObject.activeSelf,
                        "queued phone tap did not close the information overlay");
                    DreamMobileControls controls = uiView.mobileControls;
                    controls.Configure(true, true);
                    playerMover.SetInputEnabled(true);
                    Cursor.lockState = CursorLockMode.None;
                    RenderPhoneTouchUI(target);
                    Vector2 move = PhoneTouchCentre(controls.joystick) + new Vector2(50, 0);
                    Vector2 look = PhoneTouchCentre(controls.lookPad);
                    Vector2 sprint = PhoneTouchCentre(controls.sprint);
                    Vector2 ascend = PhoneTouchCentre(controls.ascend);
                    touch.Queue(702, TouchPhase.Began, move);
                    touch.Queue(703, TouchPhase.Began, look);
                    touch.Queue(704, TouchPhase.Began, sprint);
                    touch.Queue(705, TouchPhase.Began, ascend);
                    touch.Pump();
                    RequireGeneration(controls.MoveInput.x > .6f && controls.IsSprinting && controls.IsAscending && controls.lookPad.IsPressed,
                        "real InputSystem multi-touch did not retain move/look/sprint/ascent after module.Process");
                    // A second physical input update catches state incorrectly cleared
                    // after the module has reused eventData for right/middle buttons.
                    touch.Pump();
                    RequireGeneration(controls.MoveInput.x > .6f && controls.IsSprinting && controls.lookPad.IsPressed,
                        "stationary second-frame touches lost their owned controls");
                    float oldYaw = playerMover.ViewYaw;
                    Vector3 oldPosition = playerRoot.transform.position;
                    touch.Queue(703, TouchPhase.Moved, look + new Vector2(30, 0));
                    touch.Pump();
                    playerMover.SendMessage("LateUpdate", SendMessageOptions.RequireReceiver);
                    RequireGeneration(playerMover.ViewYaw > oldYaw + 1f,
                        "real phone look drag did not reach the player camera");
                    RequireGeneration(Vector3.ProjectOnPlane(playerRoot.transform.position - oldPosition, Vector3.up).sqrMagnitude > .000001f,
                        "real phone joystick input did not move the player");
                    // The player moved the camera used by this capture fixture.
                    // A real rendered frame updates ScreenSpaceCamera geometry before
                    // the next touch. Rebuild it here; production uses Overlay mode.
                    RenderPhoneTouchUI(target);
                    move = PhoneTouchCentre(controls.joystick) + new Vector2(50, 0);
                    look = PhoneTouchCentre(controls.lookPad);
                    sprint = PhoneTouchCentre(controls.sprint);
                    ascend = PhoneTouchCentre(controls.ascend);
                    touch.Queue(703, TouchPhase.Ended, look + new Vector2(30, 0));
                    touch.Pump();
                    RequireGeneration(!controls.lookPad.IsPressed && controls.MoveInput.x > .6f && controls.IsSprinting,
                        "lifting the look finger cancelled another finger's movement or sprint");
                    // As in a player LateUpdate, consume the legitimate final flick
                    // once before testing an unrelated later module-reset event.
                    Vector2 releasedFlick = controls.ConsumeLookDelta();
                    RequireGeneration(!float.IsNaN(releasedFlick.x) && !float.IsNaN(releasedFlick.y) &&
                        controls.ConsumeLookDelta() == Vector2.zero, "released look motion was invalid or replayed on a later input frame");
                    touch.Queue(702, TouchPhase.Ended, new Vector2(-100, -100));
                    touch.Queue(704, TouchPhase.Ended, new Vector2(-100, -100));
                    touch.Queue(705, TouchPhase.Canceled, ascend);
                    touch.Pump();
                    RequireGeneration(controls.MoveInput == Vector2.zero && !controls.IsSprinting && !controls.IsAscending,
                        "real touch release outside controls or cancellation left held input");
                    touch.Queue(706, TouchPhase.Began, move);
                    touch.Pump();
                    RequireGeneration(controls.MoveInput.x > .6f, "new touch did not reacquire released movement: " +
                        PhoneTouchDiagnostics(move, controls.joystick) + touch.Describe());
                    touch.Queue(711, TouchPhase.Began, look);
                    touch.Pump();
                    touch.Queue(711, TouchPhase.Moved, look + new Vector2(12, 8));
                    touch.Pump();
                    RequireGeneration(controls.lookPad.IsPressed, "module-reset fixture did not acquire a real look drag");
                    touch.Module.enabled = false;
                    touch.Module.enabled = true;
                    Vector2 retiredMove = controls.MoveInput, retiredLook = controls.ConsumeLookDelta();
                    RequireGeneration(retiredMove == Vector2.zero && retiredLook == Vector2.zero,
                        $"retiring real module pointers retained movement={retiredMove}, look={retiredLook}");
                    touch.Queue(706, TouchPhase.Ended, move);
                    touch.Queue(711, TouchPhase.Ended, look);
                    touch.Pump();
                    touch.Queue(708, TouchPhase.Began, move);
                    touch.Queue(709, TouchPhase.Began, look);
                    touch.Pump();
                    touch.Queue(708, TouchPhase.Moved, move + new Vector2(-15, 20));
                    touch.Pump();
                    RequireGeneration(controls.MoveInput.y > .1f && controls.lookPad.IsPressed,
                        "moving one real finger stole a different finger's stationary look contact");
                    touch.Queue(709, TouchPhase.Moved, look + new Vector2(15, 10));
                    touch.Pump();
                    RequireGeneration(controls.ConsumeLookDelta().sqrMagnitude > 1f && controls.MoveInput.y > .1f,
                        "different-frame multi-touch movement lost pointer ownership");
                    controls.SendMessage("OnApplicationFocus", false, SendMessageOptions.RequireReceiver);
                    RequireGeneration(controls.MoveInput == Vector2.zero && !controls.lookPad.IsPressed,
                        "focus loss retained real queued touch ownership");
                    touch.Queue(708, TouchPhase.Ended, move);
                    touch.Queue(709, TouchPhase.Ended, look);
                    touch.Pump();
                    controls.SendMessage("OnApplicationFocus", true, SendMessageOptions.RequireReceiver);
                    touch.Queue(710, TouchPhase.Began, move);
                    touch.Pump();
                    RequireGeneration(controls.MoveInput.x > .6f, "fresh touch after focus recovery could not reacquire movement");
                    touch.Queue(710, TouchPhase.Ended, move);
                    touch.Pump();
                    RequireGeneration(controls.MoveInput == Vector2.zero, "fresh touch after focus recovery remained held after release");
                    playerMover.SetInputEnabled(false);

                    sessionState = WorldSessionState.MainMenu;
                    ClearAlbumDreamSelection();
                    OpenAlbumDreamMenu();
                    RefreshWorldUI();
                    RenderPhoneTouchUI(target);
                    touch.Tap(707, PhoneTouchCentre(uiCloseAlbum));
                    RefreshWorldUI();
                    RequireGeneration(albumDreamImportState == AlbumDreamImportState.Closed && uiMenuRoot.gameObject.activeInHierarchy,
                        "fixed album close action was unreachable through real phone touch");
                    // Closing the album just activated startup Graphics. Submit
                    // their first visible frame before testing their real raycasts.
                    RenderPhoneTouchUI(target);
                    RequirePhoneButtonVisible(uiGenerateBackrooms);
                    RequirePhoneButtonVisible(uiContinueWorld);
                }
            });
            Debug.Log("PHONE_TOUCH_PIPELINE_PASS: queued TouchState -> prefab Input Actions -> InputSystemUIInputModule; fixed close actions, held multi-touch across updates, actual player move/look, release/cancel/module-reset");
        }
        finally {
            playerMover.SetInputEnabled(false);
            ClearAlbumDreamSelection();
            sessionState = previousSession;
            uiView.previewTouchControlsInEditor = previousPreview;
            uiHudExpanded = previousExpanded;
            RefreshWorldUI();
        }
    }

    // Invoke on consecutive editor-update stages so the real click coroutine gets
    // its normal player-loop continuation. Only the isolated test save is touched.
    public void BeginPhoneBackroomsTouchValidation()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        RequireGeneration(savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal), "phone flow requires an isolated save");
        phoneValidationSavedWorld = File.ReadAllText(savePath);
        phoneValidationUIWasActive = uiCanvas.gameObject.activeSelf;
        phoneValidationTouchPreview = uiView.previewTouchControlsInEditor;
        phoneValidationSession = sessionState;
        uiCanvas.gameObject.SetActive(true);
        uiView.previewTouchControlsInEditor = true;
        sessionState = WorldSessionState.MainMenu;
        ClearAlbumDreamSelection();
        RefreshWorldUI();
        WithWorldUIValidationViewport(844, 390, new Rect(28, 0, 788, 390), target => {
            RenderPhoneTouchUI(target);
            RequirePhoneButtonVisible(uiGenerateBackrooms);
            using (var touch = new QueuedPhoneTouches(EventSystem.current))
                touch.Tap(801, PhoneTouchCentre(uiGenerateBackrooms));
        });
        RequireGeneration(sessionState == WorldSessionState.Generating && menuKeywordInput == "后室",
            "phone tap failed to begin the offline backrooms generation coroutine");
    }

    public void CompletePhoneBackroomsTouchValidation()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        try {
            RequireGeneration(sessionState == WorldSessionState.InWorld && IsBackroomsWorld && !IsAlbumDreamWorld &&
                dreamCreatures.Count > 0, "phone backrooms action did not finish entering a populated offline world");
            RefreshWorldUI();
            RequireGeneration(!uiMenuRoot.gameObject.activeSelf && uiView.mobileControls.gameObject.activeInHierarchy,
                "entering backrooms did not dismiss startup UI and enable phone controls");
            Debug.Log("PHONE_BACKROOMS_FLOW_PASS: real queued phone click entered populated offline backrooms, dismissed menu and activated controls");
        }
        finally {
            File.WriteAllText(savePath, phoneValidationSavedWorld);
            RequireGeneration(TryLoadPersistentWorld(), "phone test could not restore the synthetic album world");
            sessionState = phoneValidationSession;
            uiView.previewTouchControlsInEditor = phoneValidationTouchPreview;
            playerMover.SetInputEnabled(false);
            RefreshWorldUI();
            uiCanvas.gameObject.SetActive(phoneValidationUIWasActive);
            phoneValidationSavedWorld = null;
        }
    }

    private Vector2 PhoneTouchCentre(Component component)
    {
        var rect = (RectTransform)component.transform;
        return RectTransformUtility.WorldToScreenPoint(uiCanvas.worldCamera, rect.TransformPoint(rect.rect.center));
    }

    private string PhoneTouchDiagnostics(Vector2 point, DreamTouchJoystick joystick)
    {
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
        return $"pressed={joystick.IsPressed}, value={joystick.Value}, point={point}, centre={PhoneTouchCentre(joystick)}, hits={(hits.Count == 0 ? "none" : hits[0].gameObject.name)}, cursor={Cursor.lockState}; ";
    }

    private void RequirePhoneButtonVisible(Button button)
    {
        Vector3 point = uiSafeArea.InverseTransformPoint(button.transform.TransformPoint(((RectTransform)button.transform).rect.center));
        RequireGeneration(button.gameObject.activeInHierarchy && uiSafeArea.rect.Contains(point), button.name + " has no visible phone action");
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = PhoneTouchCentre(button) }, hits);
        RequireGeneration(hits.Count > 0 && hits[0].gameObject == button.gameObject,
            $"{button.name} is clipped or covered on phone: hit={(hits.Count == 0 ? "none" : hits[0].gameObject.name)}, depth={button.GetComponent<Graphic>().depth}, point={PhoneTouchCentre(button)}");
    }

    private void RenderPhoneTouchUI(RenderTexture target)
    {
        LayoutWorldUIForValidation(target.width, target.height, new Rect(28, 0, target.width - 56, target.height));
        Canvas.ForceUpdateCanvases();
        target.Create();
        RenderPipeline.SubmitRenderRequest(playerCamera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
        Canvas.ForceUpdateCanvases();
    }

    private sealed class QueuedPhoneTouches : IDisposable
    {
        private readonly Touchscreen device;
        private readonly InputSettings.BackgroundBehavior previousFocus;
        private readonly InputSettings.EditorInputBehaviorInPlayMode previousEditorInput;
        public InputSystemUIInputModule Module { get; }
        public QueuedPhoneTouches(EventSystem events)
        {
            Module = events.GetComponent<InputSystemUIInputModule>();
            previousFocus = InputSystem.settings.backgroundBehavior;
            previousEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            // Batch-mode has no focused GameView. IgnoreFocus alone still sends
            // queued device events to the editor input buffer instead of the game.
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            Module.enabled = false;
            Module.enabled = true;
            events.UpdateModules();
            events.SendMessage("Update", SendMessageOptions.RequireReceiver);
            device = InputSystem.AddDevice<Touchscreen>();
        }
        public void Queue(int id, TouchPhase phase, Vector2 point) => InputSystem.QueueStateEvent(device,
            new TouchState { touchId = id, phase = phase, position = point, pressure = phase == TouchPhase.Ended || phase == TouchPhase.Canceled ? 0 : 1 });
        public void Pump() { InputSystem.Update(); Module.Process(); }
        public void Tap(int id, Vector2 point) { Queue(id, TouchPhase.Began, point); Pump(); Queue(id, TouchPhase.Ended, point); Pump(); }
        public string Describe()
        {
            string description = $"device={device.added}/{device.enabled}, pointAction={Module.point.action.enabled}, clickAction={Module.leftClick.action.enabled}; ";
            foreach (var contact in device.touches)
                if (contact.touchId.ReadValue() != 0) description += $"touch={contact.touchId.ReadValue()}/{contact.phase.ReadValue()}/{contact.position.ReadValue()} ";
            return description;
        }
        public void Dispose()
        {
            if (device.added) InputSystem.RemoveDevice(device);
            Module.enabled = false; Module.enabled = true;
            InputSystem.settings.backgroundBehavior = previousFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorInput;
        }
    }
}
#endif
