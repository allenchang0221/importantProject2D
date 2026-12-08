using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// outDoor 無邊界模式 + 螢幕邊緣中心傳送門指引箭頭：
/// - 將原本 64×36 的草地地磚分組為 8×6 區塊，隨攝影機位置無縫循環平移，實現往任意方向無限延伸。
/// - 隱藏原本南側邊界牆磚，讓四面八方都能自由探索。
/// - 當中心傳送門不在畫面內時，在螢幕邊緣顯示指向傳送門的箭頭與距離（m）。
/// 遊戲啟動時自動建立，不需手動掛到場景物件上。
/// </summary>
public class outDoorInfinite : MonoBehaviour
{
    const string TargetScene = "outDoor";
    const float ChunkW = 8f;
    const float ChunkH = 6f;

    static outDoorInfinite instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[OutDoorInfinite]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<outDoorInfinite>();
    }

    struct Chunk
    {
        public Transform tf;
        public Vector2 center;
    }

    readonly List<Chunk> chunks = new List<Chunk>();
    float gridWidth = 64f;
    float gridHeight = 36f;
    bool worldReady;

    Transform portalTf;
    Vector3 portalCenter;
    Camera mainCam;

    GameObject canvasGO;
    RectTransform arrowRoot;
    RectTransform arrowIconRT;
    RectTransform labelRT;
    Text distanceText;
    Font font;

    void Awake()
    {
        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 24);
        BuildArrowUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        chunks.Clear();
        worldReady = false;
        portalTf = null;
        mainCam = null;

        bool active = scene.name == TargetScene;
        if (canvasGO != null) canvasGO.SetActive(active);
        if (arrowRoot != null) arrowRoot.gameObject.SetActive(false);
        if (!active) return;

        SetupInfiniteTiles(scene);
        FindPortal();
        mainCam = Camera.main;
    }

    // ───────────── 無邊界地面循環 ─────────────

    void SetupInfiniteTiles(Scene scene)
    {
        var grassTiles = new List<Transform>();
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            string n = root.name;
            if (n.StartsWith("TX Tileset Wall") || n.StartsWith("set Wall"))
            {
                root.SetActive(false);
                continue;
            }
            if (!n.StartsWith("TX Tileset Grass")) continue;

            Transform t = root.transform;
            Vector3 p = t.position;
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
            grassTiles.Add(t);
        }

        if (grassTiles.Count == 0) return;

        // 原本每格 1×1，總寬 = (maxX - minX) + 1，總高 = (maxY - minY) + 1
        gridWidth = Mathf.Max(16f, Mathf.Round((maxX - minX) + 1f));
        gridHeight = Mathf.Max(16f, Mathf.Round((maxY - minY) + 1f));

        var container = new GameObject("[InfiniteGround]");
        var buckets = new Dictionary<Vector2Int, Transform>();

        foreach (Transform tile in grassTiles)
        {
            Vector3 p = tile.position;
            int cx = Mathf.FloorToInt((p.x - minX + 0.01f) / ChunkW);
            int cy = Mathf.FloorToInt((p.y - minY + 0.01f) / ChunkH);
            var key = new Vector2Int(cx, cy);

            if (!buckets.TryGetValue(key, out Transform chunkTf))
            {
                var cgo = new GameObject($"Chunk_{cx}_{cy}");
                chunkTf = cgo.transform;
                chunkTf.SetParent(container.transform, false);
                chunkTf.position = new Vector3(minX + (cx + 0.5f) * ChunkW, minY + (cy + 0.5f) * ChunkH, 0f);
                buckets[key] = chunkTf;
                chunks.Add(new Chunk { tf = chunkTf, center = chunkTf.position });
            }
            tile.SetParent(chunkTf, true);
        }

        worldReady = chunks.Count > 0;
    }

    void FindPortal()
    {
        var portal = FindObjectOfType<gotoOutDoor>();
        if (portal == null) return;
        portalTf = portal.transform;
        var sr = portal.GetComponent<SpriteRenderer>();
        portalCenter = sr != null ? sr.bounds.center : portalTf.position;
    }

    void LateUpdate()
    {
        if (canvasGO == null || !canvasGO.activeSelf) return;

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        if (worldReady)
            WrapGroundChunks(mainCam.transform.position);

        UpdatePortalArrow();
    }

    void WrapGroundChunks(Vector3 camPos)
    {
        float halfW = gridWidth * 0.5f;
        float halfH = gridHeight * 0.5f;

        for (int i = 0; i < chunks.Count; i++)
        {
            Chunk c = chunks[i];
            if (c.tf == null) continue;

            float dx = c.center.x - camPos.x;
            float dy = c.center.y - camPos.y;
            bool moved = false;

            if (dx > halfW || dx < -halfW)
            {
                float shift = Mathf.Round(dx / gridWidth) * gridWidth;
                if (shift != 0f)
                {
                    c.center.x -= shift;
                    moved = true;
                }
            }
            if (dy > halfH || dy < -halfH)
            {
                float shift = Mathf.Round(dy / gridHeight) * gridHeight;
                if (shift != 0f)
                {
                    c.center.y -= shift;
                    moved = true;
                }
            }

            if (moved)
            {
                c.tf.position = new Vector3(c.center.x, c.center.y, c.tf.position.z);
                chunks[i] = c;
            }
        }
    }

    // ───────────── 螢幕邊緣傳送門指引箭頭 ─────────────

    void UpdatePortalArrow()
    {
        if (arrowRoot == null) return;
        if (portalTf == null)
        {
            FindPortal();
            if (portalTf == null)
            {
                arrowRoot.gameObject.SetActive(false);
                return;
            }
        }

        Vector3 vp = mainCam.WorldToViewportPoint(portalCenter);
        bool onScreen = vp.z > 0f && vp.x >= 0.04f && vp.x <= 0.96f && vp.y >= 0.04f && vp.y <= 0.96f;
        if (onScreen)
        {
            if (arrowRoot.gameObject.activeSelf) arrowRoot.gameObject.SetActive(false);
            return;
        }

        if (!arrowRoot.gameObject.activeSelf) arrowRoot.gameObject.SetActive(true);

        Vector3 screenPt = mainCam.WorldToScreenPoint(portalCenter);
        if (screenPt.z < 0f) screenPt *= -1f;

        Vector2 screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        Vector2 dir = new Vector2(screenPt.x - screenCenter.x, screenPt.y - screenCenter.y);
        if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
        Vector2 dirNorm = dir.normalized;

        float margin = Mathf.Clamp(Mathf.Min(Screen.width, Screen.height) * 0.08f, 48f, 110f);
        float halfW = Mathf.Max(10f, screenCenter.x - margin);
        float halfH = Mathf.Max(10f, screenCenter.y - margin);
        float t = 1f / Mathf.Max(Mathf.Abs(dir.x) / halfW, Mathf.Abs(dir.y) / halfH);

        arrowRoot.position = new Vector3(screenCenter.x + dir.x * t, screenCenter.y + dir.y * t, 0f);

        float angle = Mathf.Atan2(dirNorm.y, dirNorm.x) * Mathf.Rad2Deg;
        arrowIconRT.localRotation = Quaternion.Euler(0f, 0f, angle);

        float pulse = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 4f);
        arrowIconRT.localScale = Vector3.one * pulse;

        // 距離文字放在箭頭往螢幕內側一點的位置，永遠保持正立、不遮擋箭頭且不被邊緣裁切
        if (labelRT != null)
            labelRT.anchoredPosition = new Vector2(-dirNorm.x * 125f, -dirNorm.y * 68f);

        if (distanceText != null)
        {
            Vector2 cam2D = mainCam.transform.position;
            int meters = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(cam2D, portalCenter)));
            distanceText.text = $"傳送門 {meters}m";
        }
    }

    void BuildArrowUI()
    {
        canvasGO = new GameObject("PortalArrowCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        arrowRoot = NewUI("PortalArrow", canvasGO.transform);
        arrowRoot.anchorMin = arrowRoot.anchorMax = new Vector2(0.5f, 0.5f);
        arrowRoot.pivot = new Vector2(0.5f, 0.5f);
        arrowRoot.sizeDelta = new Vector2(96f, 96f);

        // 箭頭圖示（預設朝右 +X，方便依 angle 旋轉）
        arrowIconRT = NewUI("Icon", arrowRoot);
        arrowIconRT.anchorMin = arrowIconRT.anchorMax = arrowIconRT.pivot = new Vector2(0.5f, 0.5f);
        arrowIconRT.sizeDelta = new Vector2(84f, 84f);
        var img = arrowIconRT.gameObject.AddComponent<RawImage>();
        img.texture = MakeArrowTexture(128, new Color(0.45f, 0.92f, 1f, 1f), new Color(0.42f, 0.32f, 0.95f, 1f));
        img.raycastTarget = false;

        // 距離標籤（小膠囊底）
        labelRT = NewUI("DistanceBadge", arrowRoot);
        labelRT.anchorMin = labelRT.anchorMax = labelRT.pivot = new Vector2(0.5f, 0.5f);
        labelRT.sizeDelta = new Vector2(150f, 36f);
        var bg = labelRT.gameObject.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.11f, 0.22f, 0.85f);
        bg.raycastTarget = false;
        var ol = labelRT.gameObject.AddComponent<Outline>();
        ol.effectColor = new Color(0.45f, 0.92f, 1f, 0.85f);
        ol.effectDistance = new Vector2(2f, -2f);

        var tgo = NewUI("Text", labelRT);
        tgo.anchorMin = Vector2.zero; tgo.anchorMax = Vector2.one;
        tgo.offsetMin = tgo.offsetMax = Vector2.zero;
        distanceText = tgo.gameObject.AddComponent<Text>();
        distanceText.font = font;
        distanceText.fontSize = 20;
        distanceText.fontStyle = FontStyle.Bold;
        distanceText.alignment = TextAnchor.MiddleCenter;
        distanceText.color = new Color(0.92f, 0.97f, 1f, 1f);
        distanceText.raycastTarget = false;

        arrowRoot.gameObject.SetActive(false);
        canvasGO.SetActive(false);
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    // 程式產生高對比箭頭貼圖（朝右 +X）：深色描邊 + 亮青紫漸層箭頭
    static Texture2D MakeArrowTexture(int n, Color tipColor, Color tailColor)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[n * n];

        Color borderCol = new Color(0.06f, 0.09f, 0.18f, 0.95f);
        float inv = 2f / n;

        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                // 正規化座標 -1..1，箭頭朝右 (+X)
                float fx = x * inv - 1f;
                float fy = y * inv - 1f;
                float d = ArrowSDF(fx, fy);

                Color c = Color.clear;
                if (d <= 0.08f)
                {
                    if (d <= 0f)
                    {
                        float t = Mathf.Clamp01((fx + 0.7f) / 1.5f);
                        c = Color.Lerp(tailColor, tipColor, t);
                    }
                    else
                    {
                        float aa = Mathf.Clamp01(1f - (d - 0.04f) / 0.04f);
                        c = new Color(borderCol.r, borderCol.g, borderCol.b, borderCol.a * aa);
                    }
                }
                px[y * n + x] = c;
            }

        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // 簡易右指箭頭有向距離場（負值 = 箭頭內部）
    static float ArrowSDF(float x, float y)
    {
        float ay = Mathf.Abs(y);
        // 箭身矩形：x in [-0.72, 0.08], |y| <= 0.22
        float bodyX = Mathf.Max(-0.72f - x, x - 0.08f);
        float bodyY = ay - 0.22f;
        float dBody = Mathf.Max(bodyX, bodyY);

        // 箭頭三角形：頂點 (0.80, 0)、底邊 x = -0.02, |y| <= 0.62
        float dLeft = -0.02f - x;
        // 邊線法向量：從 (-0.02, 0.62) 到 (0.80, 0) -> (0.62, 0.82)
        float nx = 0.62f, ny = 0.82f;
        float len = Mathf.Sqrt(nx * nx + ny * ny);
        float dEdge = ((x - 0.80f) * nx + ay * ny) / len;
        float dHead = Mathf.Max(dLeft, dEdge);

        return Mathf.Min(dBody, dHead);
    }
}
