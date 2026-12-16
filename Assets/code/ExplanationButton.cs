using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

internal static class ExplanationButton
{
    public static Button Create(Transform parent, Vector2 size, int fontSize, UnityAction onClick, string buttonLabel = "顯示解析")
    {
        var root = new GameObject("ShowExplanationButton", typeof(RectTransform), typeof(Image), typeof(Button));
        root.layer = parent.gameObject.layer;
        var rect = (RectTransform)root.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;

        var background = root.GetComponent<Image>();
        background.color = new Color32(158, 74, 41, 255);
        var button = root.GetComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(() =>
        {
            if (button.isActiveAndEnabled && !studyGuard.IsBlocked) onClick();
        });

        var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        label.gameObject.layer = root.layer;
        label.rectTransform.SetParent(rect, false);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        label.font = retroPixelTypography.LoadFont();
        label.fontSize = fontSize;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = new Color32(255, 239, 206, 255);
        label.raycastTarget = false;
        label.text = buttonLabel;
        return button;
    }
}
