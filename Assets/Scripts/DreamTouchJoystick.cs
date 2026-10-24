using UnityEngine;
using UnityEngine.EventSystems;

[DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
public sealed class DreamTouchJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler,
    IPointerUpHandler, IInitializePotentialDragHandler, ICancelHandler
{
    [Tooltip("The centred thumb graphic. Its anchors and pivot should be centred on the joystick.")]
    public RectTransform handle;
    [Min(1f)] public float movementRadius = 64f;
    [Range(0f, .8f)] public float deadZone = .08f;

    private int? pointer;
    private PointerEventData activeEvent;
    public Vector2 Value { get; private set; }
    public bool IsPressed => pointer.HasValue;

    public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!isActiveAndEnabled || pointer.HasValue || eventData.button != PointerEventData.InputButton.Left) return;
        pointer = eventData.pointerId;
        activeEvent = eventData;
        UpdatePosition(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (isActiveAndEnabled && pointer == eventData.pointerId) UpdatePosition(eventData);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (pointer == eventData.pointerId) ResetInput();
    }

    private void UpdatePosition(PointerEventData eventData)
    {
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out Vector2 position)) return;
        Vector2 displacement = Vector2.ClampMagnitude(position - rect.rect.center, Mathf.Max(1f, movementRadius));
        Vector2 raw = displacement / Mathf.Max(1f, movementRadius);
        float strength = Mathf.InverseLerp(Mathf.Clamp(deadZone, 0f, .8f), 1f, raw.magnitude);
        Value = raw.sqrMagnitude > .00001f ? raw.normalized * strength : Vector2.zero;
        if (handle != null) handle.anchoredPosition = displacement;
    }

    public void ResetInput()
    {
        pointer = null;
        activeEvent = null;
        Value = Vector2.zero;
        if (handle != null) handle.anchoredPosition = Vector2.zero;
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
