using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 觸控搖桿：在有玩家可以走動的場景（有 playerControl 的場景，例如 home、outDoor）左下角顯示一個虛擬搖桿，
/// 手機用手指拖曳就能移動角色（電腦上也可以用滑鼠拖）。playerControl 會讀 touchJoystick.Direction。
/// 遊戲啟動時自動建立，不需要拖到場景上。
/// </summary>
public class touchJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    /// <summary>目前搖桿方向（-1~1），沒在按時為 (0,0)</summary>
    public static Vector2 Direction { get; private set; }

    /// <summary>電腦版（沒有觸控螢幕）是否也顯示搖桿</summary>
    public static bool showOnDesktop = true;

    const float BaseSize = 280f;     // 搖桿底座直徑（以 1920×1080 為基準）
    const float KnobSize = 120f;
    const float IdleOpacity = 0.5f;  // 待機時，底座與搖桿頭都降到操作時的一半不透明度
    const float DeadZone = 0.08f;    // 較小的死區，輕推就有反應
    const float FullSpeedRatio = 0.70f; // 拖到 70% 半徑即達滿速，手機操作更靈敏

    static touchJoystick instance;
    GameObject canvasGO;
    RectTransform touchArea, baseRT, knobRT;
    Image baseImg, knobImg;
    int pointerId = int.MinValue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[TouchJoystick]");
        DontDestroyOnLoad(go);
        go.AddComponent<touchJoystick>();
    }

    void Awake()
    {
        instance = this;
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Release();
        bool hasPlayer = FindObjectOfType<playerControl>() != null;
        bool wanted = showOnDesktop || Application.isMobilePlatform || Input.touchSupported;
        canvasGO.SetActive(hasPlayer && wanted);
        if (canvasGO.activeSelf && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void OnApplicationFocus(bool focus) { if (!focus) Release(); }
    void OnApplicationPause(bool paused) { if (paused) Release(); }

    // ───────────── 觸控 ─────────────
    public void OnPointerDown(PointerEventData e)
    {
        if (pointerId != int.MinValue) return;   // 已經有一根手指在控制
        // 只在按下時決定中心。觸控區保持不動，拖曳時以底座的局部原點計算方向。
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
            touchArea, e.position, e.pressEventCamera, out Vector2 origin)) return;

        pointerId = e.pointerId;
        baseRT.anchoredPosition = origin;
        knobRT.anchoredPosition = Vector2.zero;
        Direction = Vector2.zero;
        knobImg.CrossFadeAlpha(1f, 0f, true);
        baseImg.CrossFadeAlpha(1f, 0f, true);
    }

    public void OnDrag(PointerEventData e)
    {
        if (e.pointerId == pointerId) UpdateKnob(e);
    }

    public void OnPointerUp(PointerEventData e)
    {
        if (e.pointerId == pointerId) Release();
    }

    void UpdateKnob(PointerEventData e)
    {
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(baseRT, e.position, e.pressEventCamera, out local)) return;
        float radius = BaseSize * 0.5f;
        Vector2 raw = local / radius;
        Vector2 clamped = Vector2.ClampMagnitude(raw, 1f);
        knobRT.anchoredPosition = clamped * (radius - KnobSize * 0.35f);

        float mag = clamped.magnitude;
        if (mag < DeadZone)
        {
            Direction = Vector2.zero;
        }
        else
        {
            // 扣除死區並縮放到 FullSpeedRatio，讓所有角度都能線性、靈敏地達到滿速
            float scaled = Mathf.Clamp01((mag - DeadZone) / (FullSpeedRatio - DeadZone));
            Direction = clamped.normalized * scaled;
        }
    }

    void Release()
    {
        float fadeDuration = pointerId == int.MinValue ? 0f : 0.15f;
        pointerId = int.MinValue;
        Direction = Vector2.zero;
        if (baseRT != null) baseRT.anchoredPosition = Vector2.zero;
        if (knobRT != null) knobRT.anchoredPosition = Vector2.zero;
        if (knobImg != null) knobImg.CrossFadeAlpha(IdleOpacity, fadeDuration, true);
        if (baseImg != null) baseImg.CrossFadeAlpha(IdleOpacity, fadeDuration, true);
    }

    // ───────────── 建立 UI ─────────────
    void BuildUI()
    {
        canvasGO = new GameObject("JoystickCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;   // 在背包、圖鑑等視窗之下
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        // 只有從左下角觸控區開始的手勢會控制搖桿。
        touchArea = new GameObject("JoystickArea", typeof(RectTransform)).GetComponent<RectTransform>();
        touchArea.SetParent(canvasGO.transform, false);
        touchArea.anchorMin = touchArea.anchorMax = Vector2.zero;
        touchArea.pivot = new Vector2(0.5f, 0.5f);
        touchArea.anchoredPosition = new Vector2(70f + BaseSize * 0.5f, 70f + BaseSize * 0.5f);
        touchArea.sizeDelta = new Vector2(BaseSize * 1.5f, BaseSize * 1.5f);
        var hit = touchArea.gameObject.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);   // 透明，只接收觸控

        // 這個元件要放在接收觸控的物件上
        var relay = touchArea.gameObject.AddComponent<joystickRelay>();
        relay.owner = this;

        baseRT = new GameObject("Base", typeof(RectTransform)).GetComponent<RectTransform>();
        baseRT.SetParent(touchArea, false);
        baseRT.anchorMin = baseRT.anchorMax = baseRT.pivot = touchArea.pivot;
        baseRT.sizeDelta = new Vector2(BaseSize, BaseSize);
        baseImg = baseRT.gameObject.AddComponent<Image>();
        baseImg.sprite = MakeCircleSprite(128, true);
        baseImg.color = new Color(0.90f, 0.74f, 0.49f, 0.55f);
        baseImg.raycastTarget = false;

        knobRT = new GameObject("Knob", typeof(RectTransform)).GetComponent<RectTransform>();
        knobRT.SetParent(baseRT, false);
        knobRT.sizeDelta = new Vector2(KnobSize, KnobSize);
        knobImg = knobRT.gameObject.AddComponent<Image>();
        knobImg.sprite = MakeCircleSprite(96, false);
        knobImg.color = new Color(0.94f, 0.80f, 0.57f, 0.95f);
        knobImg.raycastTarget = false;

        Release();
    }

    // 底座：半透明深色圓＋白色外圈與四個方向小箭頭；搖桿頭：白色實心圓
    static Sprite MakeCircleSprite(int n, bool ring)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color[n * n];
        float r = n * 0.5f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = x + 0.5f - r, dy = y + 0.5f - r;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / r;   // 0 中心 ~ 1 邊緣
                float edge = Mathf.Clamp01((1f - d) * r);      // 邊緣反鋸齒
                Color c;
                if (ring)
                {
                    c = new Color(0.34f, 0.22f, 0.13f, 0.55f);
                    if (d > 0.90f) c = new Color(1f, 1f, 1f, 0.9f);
                    // 上下左右的小三角形
                    float ax = Mathf.Abs(dx) / r, ay = Mathf.Abs(dy) / r;
                    bool vert = ay > 0.62f && ay < 0.80f && ax < (0.80f - ay) * 0.9f;
                    bool hori = ax > 0.62f && ax < 0.80f && ay < (0.80f - ax) * 0.9f;
                    if (vert || hori) c = new Color(1f, 1f, 1f, 0.85f);
                }
                else
                {
                    c = d > 0.86f ? new Color(0.91f, 0.73f, 0.47f, 1f) : new Color(1f, 1f, 1f, 1f);
                }
                c.a *= edge;
                px[y * n + x] = c;
            }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
    }
}

/// <summary>把觸控事件轉給 touchJoystick（因為 touchJoystick 掛在沒有 RectTransform 的根物件上）。</summary>
public class joystickRelay : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    public touchJoystick owner;
    public void OnPointerDown(PointerEventData e) { if (owner != null) owner.OnPointerDown(e); }
    public void OnDrag(PointerEventData e) { if (owner != null) owner.OnDrag(e); }
    public void OnPointerUp(PointerEventData e) { if (owner != null) owner.OnPointerUp(e); }
}
