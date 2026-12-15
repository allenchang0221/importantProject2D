using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// outDoor 無邊界模式 + 右上角傳送門指北針：
/// - 將原本 64×36 的草地地磚分組為 8×6 區塊，隨攝影機位置無縫循環平移，實現往任意方向無限延伸。
/// - 隱藏原本南側邊界牆磚，讓四面八方都能自由探索。
/// - 戶外固定顯示傳送門方向與距離（m），只有指針會隨玩家位置轉動。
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

    gotoOutDoor portal;
    playerControl player;
    Camera mainCam;

    Canvas compassCanvas;
    RectTransform dial, needle;
    Texture2D dialTexture, needleTexture;
    Text distanceText;
    int lastMeters = -1;

    void Awake()
    {
        BuildCompassUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (dialTexture != null) Destroy(dialTexture);
        if (needleTexture != null) Destroy(needleTexture);
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        chunks.Clear();
        worldReady = false;
        portal = null;
        player = null;
        mainCam = null;
        lastMeters = -1;

        bool active = scene.name == TargetScene;
        compassCanvas.gameObject.SetActive(active);
        dial.gameObject.SetActive(false);
        if (!active) return;

        SetupInfiniteTiles(scene);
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

    void LateUpdate()
    {
        if (compassCanvas == null || !compassCanvas.gameObject.activeSelf) return;

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        if (worldReady)
            WrapGroundChunks(mainCam.transform.position);

        UpdatePortalCompass();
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

    // ───────────── 戶外傳送門指北針 ─────────────

    void UpdatePortalCompass()
    {
        if (portal == null) portal = FindObjectOfType<gotoOutDoor>();
        if (player == null) player = FindObjectOfType<playerControl>();
        bool visible = portal != null && player != null;
        if (dial.gameObject.activeSelf != visible) dial.gameObject.SetActive(visible);
        if (!visible) return;

        // 對齊右上角金幣欄的中心，橫向手機另留瀏海與圓角的安全範圍。
        Rect safe = Screen.safeArea;
        float rightInset = (Screen.width - safe.xMax) / compassCanvas.scaleFactor;
        float topInset = (Screen.height - safe.yMax) / compassCanvas.scaleFactor;
        dial.anchoredPosition = new Vector2(-Mathf.Max(152f, rightInset + 118f), -Mathf.Max(96f, topInset + 16f));

        // 與傳送按鈕使用相同的目標位置。地圖上方是北，紅色針尖原本朝上。
        Vector2 delta = portal.transform.position - player.transform.position;
        int meters = Mathf.RoundToInt(delta.magnitude);
        if (meters != lastMeters)
        {
            lastMeters = meters;
            distanceText.text = meters == 0 ? "已抵達" : $"{meters} m";
            needle.gameObject.SetActive(meters != 0);
        }
        if (meters != 0)
            needle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg - 90f);
    }

    void BuildCompassUI()
    {
        var root = new GameObject("PortalCompassCanvas", typeof(RectTransform), typeof(Canvas));
        root.transform.SetParent(transform, false);
        compassCanvas = root.GetComponent<Canvas>();
        compassCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        compassCanvas.sortingOrder = 55;
        uiLayoutFix.SetupScaler(compassCanvas);

        dial = NewUI("PortalCompass", root.transform, new Vector2(192f, 192f));
        dial.anchorMin = dial.anchorMax = Vector2.one;
        dial.pivot = new Vector2(0.5f, 1f);
        dialTexture = DrawCompassPart(dial, 256, DialPixel);

        Color32 ivory = new Color32(255, 237, 194, 255);
        Color32 gold = new Color32(255, 202, 104, 255);
        AddLabel(dial, "N", Vector2.up * 66f, 25, gold);
        AddLabel(dial, "E", Vector2.right * 66f, 25, ivory);
        AddLabel(dial, "S", Vector2.down * 66f, 25, ivory);
        AddLabel(dial, "W", Vector2.left * 66f, 25, ivory);

        needle = NewUI("PortalNeedle", dial, new Vector2(108f, 108f));
        needle.anchoredPosition = Vector2.zero;
        needleTexture = DrawCompassPart(needle, 128, NeedlePixel);

        var badge = NewUI("PortalCaption", dial, new Vector2(204f, 76f));
        badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 0f);
        badge.pivot = new Vector2(0.5f, 1f);
        badge.anchoredPosition = new Vector2(0f, -8f);
        var bg = badge.gameObject.AddComponent<Image>();
        bg.color = new Color32(53, 33, 20, 242);
        bg.raycastTarget = false;
        var outline = badge.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(211, 152, 77, 255);
        outline.effectDistance = new Vector2(2f, -2f);
        AddLabel(badge, "傳送門方向", Vector2.up * 16f, 28, ivory);
        distanceText = AddLabel(badge, "", Vector2.down * 17f, 26, gold);
        distanceText.resizeTextForBestFit = true;
        distanceText.resizeTextMinSize = 16;
        distanceText.resizeTextMaxSize = 26;
    }

    static RectTransform NewUI(string name, Transform parent, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        return rect;
    }

    static Text AddLabel(RectTransform parent, string value, Vector2 position, int size, Color color)
    {
        var rect = NewUI("Label", parent, new Vector2(parent.rect.width, size + 8f));
        rect.anchoredPosition = position;
        var label = rect.gameObject.AddComponent<Text>();
        label.font = retroPixelTypography.LoadFont();
        label.fontSize = size;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = color;
        label.raycastTarget = false;
        label.text = value;
        return label;
    }

    // 只在建立 UI 時繪製兩張貼圖，移動時直接旋轉指針。
    static Texture2D DrawCompassPart(RectTransform parent, int size, System.Func<float, float, Color32> pixel)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = pixel((x + 0.5f) * 2f / size - 1f, (y + 0.5f) * 2f / size - 1f);
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        var image = parent.gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        return texture;
    }

    static Color32 DialPixel(float x, float y)
    {
        float r = Mathf.Sqrt(x * x + y * y);
        if (r > 1f) return Color.clear;
        Color32 rim = new Color32(55, 31, 17, 255);
        Color32 brass = new Color32(226, 167, 85, 255);
        if (r > 0.974f) return rim;
        if (r > 0.92f)
            return Color32.Lerp(new Color32(166, 94, 41, 255), new Color32(255, 223, 149, 255),
                0.5f + (y - x) * 0.35f);
        if (r > 0.90f) return rim;
        if (r > 0.78f)
        {
            // 每圈 32 格，四個正向的粗刻度縮短，留空間給方位字母。
            float tick = Mathf.Atan2(y, x) * 16f / Mathf.PI;
            int index = Mathf.RoundToInt(tick);
            bool major = index % 4 == 0;
            float innerRadius = major && index % 8 != 0 ? 0.78f : 0.84f;
            if (r > innerRadius && Mathf.Abs(tick - index) < (major ? 0.13f : 0.065f))
                return brass;
        }
        if (r < 0.075f) return brass;
        if (r > 0.52f && r < 0.54f) return new Color32(116, 79, 49, 255);
        return Color32.Lerp(new Color32(79, 53, 36, 255), new Color32(37, 23, 16, 245), r);
    }

    static Color32 NeedlePixel(float x, float y)
    {
        float r = Mathf.Sqrt(x * x + y * y);
        if (r < 0.09f) return new Color32(255, 232, 153, 255);
        if (r < 0.16f) return new Color32(188, 123, 54, 255);
        if (r < 0.19f) return new Color32(56, 30, 17, 255);

        // 長紅針尖指向傳送門，較短的灰色尾針指向反方向。
        float length = y > 0f ? 0.98f : 0.62f;
        float width = 0.235f * (1f - Mathf.Abs(y) / length);
        if (Mathf.Abs(x) > width) return Color.clear;
        if (y < 0f) return x < 0f ? new Color32(185, 179, 165, 255) : new Color32(120, 115, 107, 255);
        if (Mathf.Abs(x) > width - 0.025f) return new Color32(255, 203, 132, 255);
        return x < 0f ? new Color32(255, 109, 74, 255) : new Color32(210, 52, 38, 255);
    }
}
