using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

// All controls are authored in the world UI prefab. This component only reads and
// clears their state; it never constructs UI at runtime.
[DisallowMultipleComponent]
public sealed class DreamMobileControls : MonoBehaviour
{
    public DreamTouchJoystick joystick;
    public DreamTouchLookPad lookPad;
    public DreamTouchButton sprint;
    public DreamTouchButton ascend;

    private bool controlsEnabled = true;
    private bool ascentEnabled;
    public Vector2 MoveInput { get { ValidatePointerOwnership(); return isActiveAndEnabled && controlsEnabled && joystick != null ? joystick.Value : Vector2.zero; } }
    public bool IsSprinting { get { ValidatePointerOwnership(); return isActiveAndEnabled && controlsEnabled && sprint != null && sprint.IsPressed; } }
    public bool IsAscending { get { ValidatePointerOwnership(); return isActiveAndEnabled && controlsEnabled && ascentEnabled && ascend != null && ascend.IsPressed; } }

    public void Configure(bool active, bool allowAscend)
    {
        if (!active || ascentEnabled != allowAscend) ResetInput();
        controlsEnabled = active;
        ascentEnabled = allowAscend;
        if (ascend != null) ascend.gameObject.SetActive(active && allowAscend);
        if (gameObject.activeSelf != active) gameObject.SetActive(active);
    }

    public Vector2 ConsumeLookDelta()
    {
        ValidatePointerOwnership();
        Vector2 delta = lookPad != null ? lookPad.ConsumeDelta() : Vector2.zero;
        return isActiveAndEnabled && controlsEnabled ? delta : Vector2.zero;
    }

    public void ResetInput()
    {
        if (joystick != null) joystick.ResetInput();
        if (lookPad != null) lookPad.ResetInput();
        if (sprint != null) sprint.ResetInput();
        if (ascend != null) ascend.ResetInput();
    }

    // The InputSystem can retire event data without sending pointer-up when its
    // module is disabled or a device disappears. It clears pointerPress/device in
    // that same event object; checking ownership also catches disable/enable in one frame.
    internal static bool PointerWasRemoved(PointerEventData data, GameObject owner, int pointerId)
    {
        if (!(data is ExtendedPointerEventData extended)) return false;
        return extended.device == null || !extended.device.added || extended.pointerId != pointerId || extended.pointerPress != owner;
    }

    private void ValidatePointerOwnership()
    {
        if (joystick != null) joystick.ValidatePointerOwnership();
        if (lookPad != null) lookPad.ValidatePointerOwnership();
        if (sprint != null) sprint.ValidatePointerOwnership();
        if (ascend != null) ascend.ValidatePointerOwnership();
    }

    private void OnEnable() { ResetInput(); InputSystem.onDeviceChange += OnDeviceChange; }
    private void Update() => ValidatePointerOwnership();
    private void OnDisable() { InputSystem.onDeviceChange -= OnDeviceChange; ResetInput(); }
    private void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected ||
            change == InputDeviceChange.Disabled || change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset)
            ResetInput();
    }
    private void OnApplicationFocus(bool focused) { if (!focused) ResetInput(); }
    private void OnApplicationPause(bool paused) { if (paused) ResetInput(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SetLandscapeOrientation()
    {
        if (!Application.isMobilePlatform) return;
        Screen.autorotateToPortrait = false;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = true;
        Screen.autorotateToLandscapeRight = true;
        Screen.orientation = ScreenOrientation.AutoRotation;
    }
}
