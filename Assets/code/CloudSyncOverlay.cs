using System;
using UnityEngine;
using UnityEngine.UI;

public sealed class CloudSyncOverlay : MonoBehaviour
{
    Text title, detail;
    Text retryLabel, cancelLabel;
    GameObject actions;
    Action onRetry, onCancel;

    public static CloudSyncOverlay Create(Transform parent)
    {
        var root = new GameObject("CloudSyncOverlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(parent, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var overlay = root.AddComponent<CloudSyncOverlay>();
        overlay.Build();
        return overlay;
    }

    static RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max)
    {
        var obj = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)obj.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    static Text Label(string name, Transform parent, Vector2 min, Vector2 max, int size)
    {
        var text = Rect(name, parent, min, max).gameObject.AddComponent<Text>();
        text.font = retroPixelTypography.LoadFont();
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, .93f, .80f);
        text.raycastTarget = false;
        return text;
    }

    static Button MakeButton(string name, Transform parent, Vector2 min, Vector2 max, string caption, out Text label)
    {
        var obj = Rect(name, parent, min, max).gameObject;
        var image = obj.AddComponent<Image>();
        image.color = new Color(.56f, .27f, .15f);
        var button = obj.AddComponent<Button>();
        button.targetGraphic = image;
        label = Label("Label", obj.transform, Vector2.zero, Vector2.one, 27);
        label.text = caption;
        return button;
    }

    void Build()
    {
        var shade = Rect("Shade", transform, Vector2.zero, Vector2.one).gameObject.AddComponent<Image>();
        shade.color = new Color(.06f, .035f, .02f, .82f);
        var panel = Rect("Panel", shade.transform, new Vector2(.25f, .32f), new Vector2(.75f, .68f));
        panel.gameObject.AddComponent<Image>().color = new Color(.27f, .17f, .10f);
        title = Label("Title", panel, new Vector2(.04f, .65f), new Vector2(.96f, .94f), 42);
        detail = Label("Detail", panel, new Vector2(.04f, .36f), new Vector2(.96f, .65f), 28);
        actions = Rect("Actions", panel, new Vector2(.12f, .06f), new Vector2(.88f, .34f)).gameObject;
        var retry = MakeButton("Retry", actions.transform, new Vector2(0, .08f), new Vector2(.47f, .92f), "重試", out retryLabel);
        var cancel = MakeButton("Cancel", actions.transform, new Vector2(.53f, .08f), new Vector2(1, .92f), "返回遊戲", out cancelLabel);
        retry.onClick.AddListener(() => onRetry?.Invoke());
        cancel.onClick.AddListener(() => onCancel?.Invoke());
    }

    public void Show(string heading, string message, Action retryAction = null, Action cancelAction = null,
        string primaryCaption = "重試", string secondaryCaption = "返回遊戲")
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        title.text = heading;
        detail.text = message;
        if (retryLabel != null) retryLabel.text = primaryCaption;
        if (cancelLabel != null) cancelLabel.text = secondaryCaption;
        onRetry = retryAction;
        onCancel = cancelAction;
        actions.SetActive(retryAction != null && cancelAction != null);
    }

    public void Hide()
    {
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }
}
