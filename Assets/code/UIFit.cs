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
        if (img == null || tex == null || tex.width <= 0 || tex.height <= 0) return;
        RectTransform rt = img.rectTransform;
        RectTransform parent = rt.parent as RectTransform;
        if (parent == null) return;

        // RawImage 會保留既有 UV 範圍；載入下一張題目時先還原完整貼圖，避免沿用裁切。
        img.uvRect = new Rect(0f, 0f, 1f, 1f);
        rt.localScale = Vector3.one;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;

        Vector2 area = parent.rect.size;
        if (area.x <= 0f || area.y <= 0f) return;
        float upscaleLimit = maxUpscale > 0f ? maxUpscale : 1f;
        float s = Mathf.Min(area.x / tex.width, area.y / tex.height, upscaleLimit);
        if (s <= 0f) return;
        rt.sizeDelta = new Vector2(tex.width * s, tex.height * s);
    }
}
