using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class DreamTouchButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, ICancelHandler
{
    public Graphic targetGraphic;
    [Tooltip("Multiplies the authored Graphic color while held; the base Image color is never overwritten.")]
    [ColorUsage(true, true)] public Color pressedTint = new Color(1.35f, 1.35f, 1.35f, 1f);

    private int? pointer;
    private PointerEventData activeEvent;
    public bool IsPressed => isActiveAndEnabled && pointer.HasValue;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!isActiveAndEnabled || pointer.HasValue || eventData.button != PointerEventData.InputButton.Left) return;
        pointer = eventData.pointerId;
        activeEvent = eventData;
        RefreshVisual();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (pointer == eventData.pointerId) ResetInput();
    }

    public void ResetInput()
    {
        pointer = null;
        activeEvent = null;
        RefreshVisual();
    }

    internal void ValidatePointerOwnership()
    {
        if (pointer.HasValue && DreamMobileControls.PointerWasRemoved(activeEvent, gameObject, pointer.Value)) ResetInput();
    }

    private void RefreshVisual() { if (targetGraphic != null) targetGraphic.canvasRenderer.SetColor(IsPressed ? pressedTint : Color.white); }
    private void OnEnable() => ResetInput();
    private void OnDisable() => ResetInput();
    public void OnCancel(BaseEventData eventData) => ResetInput();
    private void OnApplicationFocus(bool focused) { if (!focused) ResetInput(); }
    private void OnApplicationPause(bool paused) { if (paused) ResetInput(); }
}
