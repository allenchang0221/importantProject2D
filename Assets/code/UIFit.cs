using UnityEngine;
using UnityEngine.UI;

public static class UIFit
{
    /// <summary>
    /// 讓 RawImage 等比例縮放、置中放進它的父物件（不變形、不超出）。
    /// maxUpscale 限制小圖最多放大幾倍，避免糊掉。
    /// </summary>
    public static void FitRawImage(RawImage img, Texture tex, float maxUpscale = 1.6f)
    {
        if (img == null || tex == null) return;
        RectTransform rt = img.rectTransform;
        RectTransform parent = rt.parent as RectTransform;
        if (parent == null) return;

        rt.localScale = Vector3.one;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;

        Vector2 area = parent.rect.size;
        float s = Mathf.Min(area.x / tex.width, area.y / tex.height, maxUpscale);
        rt.sizeDelta = new Vector2(tex.width * s, tex.height * s);
    }
}
