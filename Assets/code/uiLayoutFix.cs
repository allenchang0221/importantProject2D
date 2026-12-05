using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 讓 UI 在不同解析度 / 螢幕比例（16:9、16:10、4:3、21:9 超寬螢幕、筆電小螢幕…）都正常顯示。
/// 遊戲啟動時自動建立，每次載入場景就整理一次該場景的 Canvas：
///
/// 1. 所有 Canvas 改成「依螢幕大小縮放」，基準 1920×1080，模式 Expand：
///    保證 1920×1080 的設計範圍一定完整顯示在畫面內，多出來的空間留在兩側或上下。
/// 2. 答題（question）、結果（showIsTrue）這種整頁版面：把內容包進一個 1920×1080 的置中框，
///    在任何比例下都維持原本的相對位置並置中；全螢幕背景、放大遮罩仍然鋪滿整個畫面。
/// 3. 主畫面 / 戶外的按鈕（背包、狩獵…）：原本錨點在畫面中心、用像素位移擺到角落，
///    換比例就會跑掉或超出畫面；改成錨定到最近的角落 / 邊緣。
/// </summary>
public class uiLayoutFix : MonoBehaviour
{
    public static readonly Vector2 Reference = new Vector2(1920f, 1080f);

    // 整頁版面的場景：內容包進置中框
    static readonly HashSet<string> framedScenes = new HashSet<string> { "question", "showIsTrue" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
            {
                if (!canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
                bool wasPixelSized = SetupScaler(canvas);
                if (framedScenes.Contains(scene.name)) WrapInFrame(canvas);
                else if (wasPixelSized) AnchorToNearestEdge(canvas);
            }
    }

    // ───────────── 視窗疊放順序 ─────────────
    static readonly Dictionary<Canvas, int> baseOrder = new Dictionary<Canvas, int>();

    /// <summary>視窗打開時把它的 Canvas 提到最上層（蓋住主畫面其他按鈕），關閉時還原。</summary>
    public static void BringToFront(GameObject canvasGO, bool front)
    {
        if (canvasGO == null) return;
        var c = canvasGO.GetComponent<Canvas>();
        if (c == null) return;
        if (!baseOrder.ContainsKey(c)) baseOrder[c] = c.sortingOrder;
        c.sortingOrder = front ? 250 : baseOrder[c];
    }

    /// <summary>設定 CanvasScaler；回傳原本是不是「固定像素大小」。</summary>
    public static bool SetupScaler(Canvas canvas)
    {
        var scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        bool wasPixel = scaler.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = Reference;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        return wasPixel;
    }

    static bool IsFullStretch(RectTransform r) =>
        r.anchorMin == Vector2.zero && r.anchorMax == Vector2.one;

    // 背景光暈之類只錨在單一角落、純裝飾的物件，留在 Canvas 上貼著螢幕角落
    static bool IsCornerDecoration(RectTransform r) =>
        r.name.StartsWith("Glow") || r.name == "Background";

    static void WrapInFrame(Canvas canvas)
    {
        Transform ct = canvas.transform;
        if (ct.Find("Frame1080") != null) return;

        var move = new List<RectTransform>();
        int firstIndex = -1;
        for (int i = 0; i < ct.childCount; i++)
        {
            var r = ct.GetChild(i) as RectTransform;
            if (r == null || IsFullStretch(r) || IsCornerDecoration(r)) continue;
            move.Add(r);
            if (firstIndex < 0) firstIndex = i;
        }
        if (move.Count == 0) return;

        var frame = new GameObject("Frame1080", typeof(RectTransform)).GetComponent<RectTransform>();
        frame.SetParent(ct, false);
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
        frame.sizeDelta = Reference;
        frame.anchoredPosition = Vector2.zero;
        frame.SetSiblingIndex(firstIndex);   // 維持繪製順序（放大遮罩仍在最上層）

        foreach (var r in move) r.SetParent(frame, false);   // 錨點數值不變 → 位置和原本 1920×1080 時一樣
    }

    static void AnchorToNearestEdge(Canvas canvas)
    {
        Transform ct = canvas.transform;
        for (int i = 0; i < ct.childCount; i++)
        {
            var r = ct.GetChild(i) as RectTransform;
            if (r == null || IsFullStretch(r) || r.anchorMin != r.anchorMax) continue;

            // 以 1920×1080 時的位置（相對畫面中心）判斷靠哪一邊
            Vector2 fromCenter = (r.anchorMin - new Vector2(0.5f, 0.5f)) * Reference * 1f + r.anchoredPosition;
            float ax = fromCenter.x > Reference.x / 6f ? 1f : fromCenter.x < -Reference.x / 6f ? 0f : 0.5f;
            float ay = fromCenter.y > Reference.y / 6f ? 1f : fromCenter.y < -Reference.y / 6f ? 0f : 0.5f;
            var a = new Vector2(ax, ay);
            r.anchorMin = r.anchorMax = a;
            r.anchoredPosition = fromCenter - (a - new Vector2(0.5f, 0.5f)) * Reference;
        }
    }
}
