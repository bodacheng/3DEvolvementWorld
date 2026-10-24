using UnityEngine;

/// <summary>Optional size constraint for authored panels; anchors, position and styling remain designer-owned.</summary>
[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
public sealed class DreamRoomUIFit : MonoBehaviour
{
    [Tooltip("Maximum panel dimensions in Canvas units. Edit these values to resize a responsive panel, or disable this component for a fully manual RectTransform.")]
    public Vector2 maximumSize = new Vector2(680f, 700f);
    [Tooltip("Total space reserved around the panel. Does not change its authored anchor, pivot or position.")]
    public Vector2 minimumMargin = new Vector2(24f, 24f);
    public bool fitWidth = true;
    public bool fitHeight = true;

    private DrivenRectTransformTracker tracker;
    private bool refreshPending = true;
    private bool trackingPending = true;
    private void OnEnable() { trackingPending = true; refreshPending = true; }
    private void OnDisable() => tracker.Clear();
    // Unity can invoke these while deserializing a prefab. Defer mutations until
    // an ordinary update so validation never sends layout messages mid-load.
    private void OnRectTransformDimensionsChange() => refreshPending = true;
    private void OnValidate() { trackingPending = true; refreshPending = true; }
    private void Update()
    {
        if (!gameObject.scene.IsValid()) return;
        if (trackingPending) ConfigureTracking();
        if (refreshPending) RefreshSize();
    }

    public void ConfigureTracking()
    {
        trackingPending = false;
        tracker.Clear();
        if (!enabled) return;
        DrivenTransformProperties properties = DrivenTransformProperties.None;
        if (fitWidth) properties |= DrivenTransformProperties.SizeDeltaX;
        if (fitHeight) properties |= DrivenTransformProperties.SizeDeltaY;
        tracker.Add(this, transform as RectTransform, properties);
    }

    public void RefreshSize()
    {
        refreshPending = false;
        if (!enabled) return;
        if (trackingPending) ConfigureTracking();
        var rect = transform as RectTransform;
        var parent = transform.parent as RectTransform;
        if (rect == null || parent == null || parent.rect.width <= 0f || parent.rect.height <= 0f) return;
        float width = Mathf.Max(1f, Mathf.Min(maximumSize.x, parent.rect.width - minimumMargin.x));
        float height = Mathf.Max(1f, Mathf.Min(maximumSize.y, parent.rect.height - minimumMargin.y));
        if (fitWidth && !Mathf.Approximately(rect.rect.width, width)) rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        if (fitHeight && !Mathf.Approximately(rect.rect.height, height)) rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
    }
}
