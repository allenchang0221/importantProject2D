using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 捕獲成功視窗：顯示怪物圖、名稱、稀有度（顏色＋星星）。
/// showIsTrue 答對並把怪物放進背包時呼叫 capturePopup.Show(spriteName, isNew)。
/// 點任何地方或按任意鍵關閉。
/// </summary>
public class capturePopup : MonoBehaviour, IJoyConBackHandler
{
    static readonly Color PanelBg = new Color(0.20f, 0.12f, 0.07f, 0.98f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);

    RectTransform card, glow, rays;
    Image glowImg;
    Color tierColor;
    monsterRarity.Tier tier;
    float t0;
    bool closing;

    public bool IsJoyConBackAvailable => isActiveAndEnabled && !closing && Time.unscaledTime - t0 >= 0.4f;
    public int JoyConBackPriority => GetComponent<Canvas>() != null ? GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        Close();
        return true;
    }

    public static void Show(string spriteName, bool isNew)
    {
        if (string.IsNullOrEmpty(spriteName)) return;
        var go = new GameObject("[CapturePopup]");
        go.AddComponent<capturePopup>().Build(spriteName, isNew);
    }

    void Build(string spriteName, bool isNew)
    {
        tier = monsterRarity.Get(spriteName);
        tierColor = monsterRarity.Color(tier);
        Font font = retroPixelTypography.LoadFont();

        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 300;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        gameObject.AddComponent<GraphicRaycaster>();
        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        // 遮罩（點任何地方關閉）
        var dim = NewUI("dim", transform);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.72f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(Close);

        // 背後旋轉光芒（史詩、傳說才有）
        rays = NewUI("rays", dim);
        rays.sizeDelta = new Vector2(1100f, 1100f);
        var raysImg = rays.gameObject.AddComponent<RawImage>();
        raysImg.texture = MakeRays(256, tierColor);
        raysImg.raycastTarget = false;
        rays.gameObject.SetActive(tier >= monsterRarity.Tier.Epic);

        card = NewUI("card", dim);
        card.sizeDelta = new Vector2(620f, 760f);

        // 外框光暈
        glow = NewUI("glow", card);
        Stretch(glow);
        glow.offsetMin = new Vector2(-10f, -10f); glow.offsetMax = new Vector2(10f, 10f);
        glowImg = glow.gameObject.AddComponent<Image>();
        glowImg.color = tierColor;
        glowImg.raycastTarget = false;

        var bg = NewUI("bg", card);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = PanelBg;   // 擋住點擊：點卡片也會關（透過下面的按鈕）
        var bgBtn = bg.gameObject.AddComponent<Button>();
        bgBtn.transition = Selectable.Transition.None;
        bgBtn.onClick.AddListener(Close);

        var title = NewText(bg, font, "捕獲成功！", 50, TextAnchor.MiddleCenter, TextMain);
        Place(title.rectTransform, 0f, 1f, 1f, 1f, 0f, 0f, -100f, -24f);

        // 稀有度標籤
        var badge = NewUI("badge", bg);
        badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 1f);
        badge.pivot = new Vector2(0.5f, 1f);
        badge.anchoredPosition = new Vector2(0f, -110f);
        badge.sizeDelta = new Vector2(300f, 56f);
        badge.gameObject.AddComponent<Image>().color = new Color(tierColor.r, tierColor.g, tierColor.b, 0.22f);
        var bo = badge.gameObject.AddComponent<Outline>();
        bo.effectColor = tierColor; bo.effectDistance = new Vector2(2f, -2f);
        var badgeText = NewText(badge, font, monsterRarity.Stars(tier) + "  " + monsterRarity.Label(tier), 32, TextAnchor.MiddleCenter, tierColor);
        Stretch(badgeText.rectTransform);

        // 怪物圖（底下一圈稀有度色的光）
        var halo = NewUI("halo", bg);
        halo.anchorMin = halo.anchorMax = new Vector2(0.5f, 0.5f);
        halo.anchoredPosition = new Vector2(0f, 10f);
        halo.sizeDelta = new Vector2(400f, 400f);
        var haloImg = halo.gameObject.AddComponent<RawImage>();
        haloImg.texture = MakeHalo(128, tierColor);
        haloImg.raycastTarget = false;

        var mon = NewUI("monster", bg);
        mon.anchorMin = mon.anchorMax = new Vector2(0.5f, 0.5f);
        mon.anchoredPosition = new Vector2(0f, 10f);
        mon.sizeDelta = new Vector2(330f, 330f);
        var monImg = mon.gameObject.AddComponent<Image>();
        monImg.sprite = backpack.GetSprite(spriteName);
        monImg.preserveAspect = true;
        monImg.raycastTarget = false;

        // 名稱
        var name = NewText(bg, font, backpack.DisplayName(spriteName), 54, TextAnchor.MiddleCenter, TextMain);
        Place(name.rectTransform, 0f, 1f, 0f, 0f, 20f, -20f, 150f, 230f);

        var sub = NewText(bg, font,
            (isNew ? "<color=#" + ColorUtility.ToHtmlStringRGB(tierColor) + ">✦ 新怪物！已登錄到圖鑑</color>\n" : "") +
            "已放進背包", 28, TextAnchor.MiddleCenter, TextDim);
        Place(sub.rectTransform, 0f, 1f, 0f, 0f, 20f, -20f, 60f, 150f);

        var hint = NewText(bg, font, "點任何地方繼續", 22, TextAnchor.MiddleCenter, new Color(0.76f, 0.65f, 0.48f));
        Place(hint.rectTransform, 0f, 1f, 0f, 0f, 0f, 0f, 14f, 50f);

        card.localScale = Vector3.one * 0.3f;
        t0 = Time.unscaledTime;
    }

    void Update()
    {
        float t = Time.unscaledTime - t0;
        if (!closing)
        {
            // 彈出動畫（帶一點回彈）
            float p = Mathf.Clamp01(t / 0.35f);
            float s = p < 1f ? Mathf.LerpUnclamped(0.3f, 1f, 1f - Mathf.Pow(1f - p, 3f) * Mathf.Cos(p * 6f)) : 1f;
            card.localScale = Vector3.one * s;
            if (t > 0.4f && (Input.anyKeyDown && !Input.GetMouseButtonDown(0))) Close();
        }
        // 外框呼吸光
        float a = 0.55f + 0.45f * Mathf.Sin(t * 4f);
        glowImg.color = new Color(tierColor.r, tierColor.g, tierColor.b, a);
        if (rays.gameObject.activeSelf) rays.localRotation = Quaternion.Euler(0f, 0f, -t * 20f);
    }

    void Close()
    {
        if (closing || Time.unscaledTime - t0 < 0.4f) return;
        closing = true;
        StartCoroutine(FadeOut());
    }

    IEnumerator FadeOut()
    {
        var cg = gameObject.AddComponent<CanvasGroup>();
        float t = 0f;
        while (t < 0.2f)
        {
            t += Time.unscaledDeltaTime;
            cg.alpha = 1f - t / 0.2f;
            card.localScale = Vector3.one * (1f - 0.1f * t / 0.2f);
            yield return null;
        }
        Destroy(gameObject);
    }

    // ───────────── 圖形 ─────────────
    static Texture2D MakeHalo(int n, Color c)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                px[y * n + x] = new Color(c.r, c.g, c.b, a * a * 0.55f);
            }
        tex.SetPixels32(px); tex.Apply();
        return tex;
    }

    static Texture2D MakeRays(int n, Color c)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx);
                float ray = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(ang * 12f)), 6f);
                float a = ray * Mathf.Clamp01(1f - d) * 0.45f;
                px[y * n + x] = new Color(c.r, c.g, c.b, a);
            }
        tex.SetPixels32(px); tex.Apply();
        return tex;
    }

    // ───────────── UI 小工具 ─────────────
    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform r, float xMin, float xMax, float yMin, float yMax,
                      float left, float right, float bottom = 0f, float top = 0f)
    {
        r.anchorMin = new Vector2(xMin, yMin); r.anchorMax = new Vector2(xMax, yMax);
        r.offsetMin = new Vector2(left, bottom); r.offsetMax = new Vector2(right, top);
    }

    static Text NewText(Transform parent, Font font, string s, int size, TextAnchor anchor, Color color)
    {
        var t = NewUI("text", parent).gameObject.AddComponent<Text>();
        t.font = font; t.text = s; t.fontSize = size; t.alignment = anchor; t.color = color;
        t.supportRichText = true; t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }
}
