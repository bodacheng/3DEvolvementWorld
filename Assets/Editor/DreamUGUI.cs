using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Shared construction helpers. Widgets are created once; the game only refreshes
// their values and visibility. Layout components handle wrapping and scrolling.
public static class DreamUGUI
{
    private static readonly Color Ink = new Color(.91f, .95f, .97f);
    private static readonly Color Surface = new Color(.035f, .055f, .075f, .96f);
    private static readonly Color Control = new Color(.12f, .22f, .27f, 1f);

    // Asset references must survive serialization. Runtime CJK fallback is view-owned.
    public static Font Font => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    public static RectTransform Rect(Transform parent, string name)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    public static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * inset; rect.offsetMax = Vector2.one * -inset;
    }

    public static LayoutElement Size(GameObject target, float height = -1f)
    {
        var layout = target.GetComponent<LayoutElement>() ?? target.AddComponent<LayoutElement>();
        layout.minWidth = 0f; layout.flexibleWidth = 1f;
        if (height >= 0f) { layout.minHeight = height; layout.preferredHeight = height; layout.flexibleHeight = 0f; }
        return layout;
    }

    public static RectTransform Column(Transform parent, string name)
    {
        var rect = Rect(parent, name);
        var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
        return rect;
    }

    public static RectTransform Row(Transform parent, string name, float height = 44f)
    {
        var rect = Rect(parent, name);
        var layout = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
        Size(rect.gameObject, height);
        return rect;
    }

    public static void Space(Transform parent, float height) => Size(Rect(parent, "Spacing").gameObject, height);

    public static Text Text(Transform parent, string name, string value, int size = 16)
    {
        var label = Rect(parent, name).gameObject.AddComponent<Text>();
        label.font = Font; label.fontSize = size; label.color = Ink;
        label.text = value; label.supportRichText = false; label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.alignment = TextAnchor.UpperLeft;
        Size(label.gameObject);
        return label;
    }

    public static Image Image(Transform parent, string name, Color color, float height = 56f)
    {
        var image = Rect(parent, name).gameObject.AddComponent<Image>();
        image.color = color; image.raycastTarget = false;
        Size(image.gameObject, height);
        return image;
    }

    public static Button Button(Transform parent, string name, string label, UnityAction callback, float height = 44f)
    {
        var image = Image(parent, name, Control, height);
        image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(1.22f, 1.3f, 1.35f);
        colors.pressedColor = new Color(.65f, .85f, .9f);
        colors.selectedColor = new Color(1.15f, 1.3f, 1.35f);
        colors.disabledColor = new Color(.5f, .5f, .5f, .55f);
        button.colors = colors;
        var text = Text(image.transform, "Label", label);
        text.alignment = TextAnchor.MiddleCenter;
        Stretch(text.rectTransform, 7f);
        if (callback != null) button.onClick.AddListener(callback);
        return button;
    }

    public static InputField Input(Transform parent, string name, string value, UnityAction<string> callback)
    {
        var background = Image(parent, name, new Color(.07f, .12f, .15f), 46f);
        background.raycastTarget = true;
        var field = background.gameObject.AddComponent<InputField>();
        field.targetGraphic = background;
        var text = Text(field.transform, "Text", string.Empty, 18);
        Stretch(text.rectTransform, 10f); text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        var placeholder = Text(field.transform, "Placeholder", "输入世界关键词", 18);
        Stretch(placeholder.rectTransform, 10f); placeholder.alignment = TextAnchor.MiddleLeft;
        placeholder.color = new Color(.6f, .7f, .73f, .8f);
        field.textComponent = text; field.placeholder = placeholder;
        field.lineType = InputField.LineType.SingleLine;
        field.characterLimit = 120;
        field.SetTextWithoutNotify(value);
        if (callback != null) field.onValueChanged.AddListener(callback);
        return field;
    }

    public static Slider Slider(Transform parent, string name, float value, UnityAction<float> callback)
    {
        var rect = Rect(parent, name); Size(rect.gameObject, 44f);
        // The whole control is touchable, including the space around the thin track.
        var touchTarget = rect.gameObject.AddComponent<Image>(); touchTarget.color = Color.clear;
        var slider = rect.gameObject.AddComponent<Slider>();
        var background = Image(rect, "Track", Control, 8f);
        Stretch(background.rectTransform);
        background.rectTransform.anchorMin = new Vector2(0f, .5f);
        background.rectTransform.anchorMax = new Vector2(1f, .5f);
        background.rectTransform.sizeDelta = new Vector2(-20f, 8f);
        background.raycastTarget = true;
        var fillArea = Rect(rect, "FillArea"); Stretch(fillArea, 10f);
        fillArea.anchorMin = new Vector2(0f, .5f); fillArea.anchorMax = new Vector2(1f, .5f);
        fillArea.sizeDelta = new Vector2(-20f, 8f); fillArea.anchoredPosition = Vector2.zero;
        var fill = Image(fillArea, "Fill", new Color(.3f, .78f, .76f), 8f);
        Stretch(fill.rectTransform);
        var handleArea = Rect(rect, "HandleArea"); Stretch(handleArea, 10f);
        handleArea.anchorMin = new Vector2(0f, .5f); handleArea.anchorMax = new Vector2(1f, .5f);
        handleArea.sizeDelta = new Vector2(-20f, 28f); handleArea.anchoredPosition = Vector2.zero;
        var handle = Image(handleArea, "Handle", Ink, 28f);
        handle.rectTransform.sizeDelta = new Vector2(24f, 0f); handle.raycastTarget = true;
        slider.fillRect = fill.rectTransform; slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle; slider.minValue = 0f; slider.maxValue = 1f;
        slider.SetValueWithoutNotify(value);
        if (callback != null) slider.onValueChanged.AddListener(callback);
        return slider;
    }

    public static RectTransform ScrollPanel(Transform parent, string name, out RectTransform content)
    {
        var root = Rect(parent, name);
        var background = root.gameObject.AddComponent<Image>(); background.color = Surface;
        var scroll = root.gameObject.AddComponent<ScrollRect>();
        var viewport = Rect(root, "Viewport"); Stretch(viewport);
        viewport.offsetMax = new Vector2(-12f, 0f);
        viewport.gameObject.AddComponent<RectMask2D>();
        content = Column(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1f); content.sizeDelta = Vector2.zero;
        content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(20, 20, 20, 20);
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport; scroll.content = content;
        scroll.horizontal = false; scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 32f;
        var bar = Rect(root, "Scrollbar");
        bar.anchorMin = new Vector2(1f, 0f); bar.anchorMax = Vector2.one;
        bar.offsetMin = new Vector2(-10f, 8f); bar.offsetMax = new Vector2(-3f, -8f);
        var track = bar.gameObject.AddComponent<Image>(); track.color = Control;
        var thumb = Image(bar, "Handle", new Color(.4f, .58f, .61f, .85f), 0f);
        Stretch(thumb.rectTransform); thumb.raycastTarget = true;
        var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
        scrollbar.handleRect = thumb.rectTransform; scrollbar.targetGraphic = thumb;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = scrollbar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return root;
    }
}
