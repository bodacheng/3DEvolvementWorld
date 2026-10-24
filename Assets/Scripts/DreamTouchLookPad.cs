using UnityEngine;
using UnityEngine.EventSystems;

[DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
public sealed class DreamTouchLookPad : MonoBehaviour, IPointerDownHandler, IDragHandler,
    IPointerUpHandler, IInitializePotentialDragHandler, ICancelHandler
{
    [Tooltip("Camera degrees per drag unit in the Canvas reference resolution.")]
    [Range(.01f, 1f)] public float sensitivity = .22f;

    private int? pointer;
    private PointerEventData activeEvent;
    private Vector2 lastPosition;
    private Vector2 pendingDelta;
    public bool IsPressed => pointer.HasValue;

    public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!isActiveAndEnabled || pointer.HasValue || eventData.button != PointerEventData.InputButton.Left) return;
        if (!LocalPoint(eventData, out lastPosition)) return;
        pointer = eventData.pointerId;
        activeEvent = eventData;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!isActiveAndEnabled || pointer != eventData.pointerId || !LocalPoint(eventData, out Vector2 position)) return;
        pendingDelta += (position - lastPosition) * sensitivity;
        lastPosition = position;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (pointer != eventData.pointerId) return;
        // InputSystem sends pointer-up before the final drag event. Preserve the
        // last segment until the controller consumes it once this frame.
        if (isActiveAndEnabled && LocalPoint(eventData, out Vector2 position))
            pendingDelta += (position - lastPosition) * sensitivity;
        pointer = null;
        activeEvent = null;
        lastPosition = Vector2.zero;
    }

    private bool LocalPoint(PointerEventData eventData, out Vector2 position) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,
            eventData.position, eventData.pressEventCamera, out position);

    // Deltas are consumed once, so a stationary held finger never keeps turning the camera.
    public Vector2 ConsumeDelta()
    {
        Vector2 value = pendingDelta;
        pendingDelta = Vector2.zero;
        return value;
    }

    public void ResetInput()
    {
        pointer = null;
        activeEvent = null;
        pendingDelta = Vector2.zero;
        lastPosition = Vector2.zero;
    }

    internal void ValidatePointerOwnership()
    {
        if (pointer.HasValue && DreamMobileControls.PointerWasRemoved(activeEvent, gameObject, pointer.Value)) ResetInput();
    }

    public void OnCancel(BaseEventData eventData) => ResetInput();
    private void OnDisable() => ResetInput();
    private void OnApplicationFocus(bool focused) { if (!focused) ResetInput(); }
    private void OnApplicationPause(bool paused) { if (paused) ResetInput(); }
}
