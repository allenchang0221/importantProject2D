using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 傳送門（前往戶外 / 回家）。
/// 玩家靠近傳送門時，傳送門上方會出現「傳送」按鈕（傳送圖示），按下按鈕（或按 E）就傳送到目的地。
/// 目的地 = 這個物件的名稱（"home" 或 "outDoor"）。
/// </summary>
public class gotoOutDoor : MonoBehaviour
{
    [Tooltip("玩家距離傳送門多近時出現按鈕")]
    public float showDistance = 2f;
    [Tooltip("按鈕在傳送門上方多高（世界座標）")]
    public float buttonHeight = 1.6f;
    public KeyCode hotkey = KeyCode.E;

    GameObject player;
    public ParticleSystem particle;

    GameObject canvasGO;
    RectTransform buttonRT;
    bool near;

    void Start()
    {
        player = GameObject.Find("player");
        BuildButton();
        SetNear(false);
    }

    void Update()
    {
        if (player == null) return;
        bool isNear = (player.transform.position - transform.position).magnitude < showDistance;
        if (isNear != near) SetNear(isNear);
        if (!near) return;

        // 按鈕跟著傳送門在畫面上的位置
        Camera cam = Camera.main;
        if (cam != null)
        {
            // 跟著傳送門，但不超出螢幕邊緣（窄螢幕時傳送門靠邊也看得到整顆按鈕）
            Vector3 p = cam.WorldToScreenPoint(transform.position + Vector3.up * buttonHeight);
            float s = buttonRT.lossyScale.x;
            float hw = buttonRT.rect.width * 0.5f * s, h = buttonRT.rect.height * s;
            p.x = Mathf.Clamp(p.x, hw + 8f, Screen.width - hw - 8f);
            p.y = Mathf.Clamp(p.y, 8f, Screen.height - h - 8f);
            buttonRT.position = p;
        }

        if (Input.GetKeyDown(hotkey)) Teleport();
    }

    void SetNear(bool v)
    {
        near = v;
        if (canvasGO != null) canvasGO.SetActive(v);
        if (particle == null) return;
        if (v)
        {
            particle.transform.position = transform.position;
            if (!particle.isPlaying) particle.Play();
        }
        else
        {
            particle.transform.position = new Vector3(1000f, 1000f, 1000f);
            particle.Stop();
        }
    }

    public void Teleport()
    {
        playerControl.playerPos = new Vector2(0, 0);
        if (gameObject.name == "home")
            playerControl.playerPos = new Vector2(0, 23);
        SceneManager.LoadScene(gameObject.name);
    }

    public void gotoBapabapack()
    {
        SceneManager.LoadScene("bapabapack");
    }

    string DestinationLabel()
    {
        switch (gameObject.name)
        {
            case "home": return "Back to the Homepage";
            case "outDoor": return "Go to Hunting Ground";
            default: return "Teleport";
        }
    }

    // ───────────── 按鈕 ─────────────
    void BuildButton()
    {
        canvasGO = new GameObject("TeleportCanvas", typeof(RectTransform));
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;   // 在圖鑑、背包等視窗之下
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        Color bg = new Color(0.18f, 0.22f, 0.45f, 0.95f);
        Color accent = new Color(0.55f, 0.45f, 1f, 1f);
        Color text = new Color(0.92f, 0.94f, 1f, 1f);

        buttonRT = NewUI("TeleportButton", canvasGO.transform);
        buttonRT.anchorMin = buttonRT.anchorMax = Vector2.zero;
        buttonRT.pivot = new Vector2(0.5f, 0f);
        buttonRT.sizeDelta = new Vector2(450f, 84f);
        var img = buttonRT.gameObject.AddComponent<Image>();
        img.color = bg;
        var btn = buttonRT.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(Teleport);
        var ol = buttonRT.gameObject.AddComponent<Outline>();
        ol.effectColor = accent;
        ol.effectDistance = new Vector2(3f, -3f);

        var icon = NewUI("icon", buttonRT);
        icon.anchorMin = icon.anchorMax = new Vector2(0f, 0.5f);
        icon.pivot = new Vector2(0f, 0.5f);
        icon.anchoredPosition = new Vector2(14f, 0f);
        icon.sizeDelta = new Vector2(60f, 60f);
        var ri = icon.gameObject.AddComponent<RawImage>();
        ri.texture = MakeTeleportIcon(64, accent, text);
        ri.raycastTarget = false;

        var label = NewUI("label", buttonRT);
        label.anchorMin = Vector2.zero; label.anchorMax = Vector2.one;
        label.offsetMin = new Vector2(84f, 0f); label.offsetMax = new Vector2(-18f, 0f);
        var t = label.gameObject.AddComponent<Text>();
        t.font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 32);
        // 手機沒有鍵盤，不顯示按鍵提示
        t.text = Application.isMobilePlatform ? DestinationLabel()
               : DestinationLabel() + "\n<size=20><color=#A8B0D0>(Press " + hotkey + ")</color></size>";
        t.fontSize = 30;
        t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = text;
        t.supportRichText = true;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
    }

    void OnDestroy()
    {
        if (canvasGO != null) Destroy(canvasGO);
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    // 用程式畫「傳送」圖示：外圈漩渦光環 + 中間向上箭頭
    static Texture2D MakeTeleportIcon(int n, Color ring, Color arrow)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[n * n];
        float s = n / 64f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float fx = x / s - 32f, fy = y / s - 32f;
                Color c = Color.clear;
                // 橢圓光環（傳送門），兩圈
                float e = Mathf.Sqrt(fx * fx / (28f * 28f) + fy * fy / (14f * 14f)) ;
                float shifted = Mathf.Sqrt(fx * fx / (28f * 28f) + (fy + 16f) * (fy + 16f) / (12f * 12f));
                if (Mathf.Abs(shifted - 1f) < 0.12f) c = ring;
                if (Mathf.Abs(shifted - 0.62f) < 0.12f) c = new Color(ring.r, ring.g, ring.b, 0.7f);
                // 向上箭頭
                if (fx >= -4f && fx <= 4f && fy >= -14f && fy <= 14f) c = arrow;
                if (fy >= 6f && fy <= 28f && Mathf.Abs(fx) <= (28f - fy) * 0.7f) c = arrow;
                px[y * n + x] = c;
            }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}
