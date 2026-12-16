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
    [Tooltip("按鈕在傳送門圖片上緣再往上多高（世界座標）")]
    public float buttonHeight = 0.3f;
    public KeyCode hotkey = KeyCode.E;
    [Tooltip("Leave empty to use this portal object's name as the destination scene.")]
    public string destinationScene = "";
    [Tooltip("Leave empty to use the default label for the destination.")]
    public string buttonText = "";

    GameObject player;
    public ParticleSystem particle;

    GameObject canvasGO;
    Vector3 portalTop;   // 傳送門圖片的上緣（按鈕放在這上面）
    RectTransform buttonRT;
    Button teleportButton;
    Text teleportLabel;
    SpriteRenderer fundsBarrier;
    // home 兩段樓梯在 y = 13 接合，左右扶手中心分別為 x = -1.1 和 2.1。
    static readonly Vector3 StairCenter = new Vector3(0.5f, 13f, 0f);
    const float StairWidth = 3.2f;
    bool near;
    static Sprite fundsBarrierSprite;

    void Start()
    {
        player = GameObject.Find("player");
        var psr = GetComponent<SpriteRenderer>();
        portalTop = psr != null ? new Vector3(psr.bounds.center.x, psr.bounds.max.y, 0f) : transform.position + Vector3.up * 1.2f;
        ConfigureParticle();
        BuildButton();
        SetNear(false);

        // Home keeps its original central portal and adds a matching sign-out
        // portal at the player's start position.
        if (SceneManager.GetActiveScene().name == "home" && gameObject.name == "outDoor")
            CreateHomeSpawnPortal();
    }

    void CreateHomeSpawnPortal()
    {
        if (GameObject.Find("signOutPortal") != null) return;

        GameObject portalObject = Instantiate(gameObject, Vector3.zero, transform.rotation);
        portalObject.name = "signOutPortal";
        portalObject.transform.position = Vector3.zero;

        gotoOutDoor portal = portalObject.GetComponent<gotoOutDoor>();
        portal.destinationScene = "start";
        portal.buttonText = "sign out";

        if (particle != null)
        {
            GameObject particleObject = Instantiate(particle.gameObject, Vector3.zero, particle.transform.rotation);
            particleObject.name = "signOutPortalParticles";
            portal.particle = particleObject.GetComponent<ParticleSystem>();
        }
    }

    void Update()
    {
        bool blocked = IsHuntingBlocked();
        UpdateFundsBarrier(blocked);
        if (studyGuard.IsBlocked || player == null || homeSubjectSelector.IsNameDialogOpen || monsterBook.IsStamping || petSystem.IsPanelOpen) return;
        Vector3 nearest = blocked ? fundsBarrier.bounds.ClosestPoint(player.transform.position) : transform.position;
        bool isNear = Vector3.Distance(player.transform.position, nearest) < showDistance;
        if (isNear != near) SetNear(isNear, blocked);
        if (!near) return;

        // 封鎖時，提示跟著樓梯上的封鎖線。
        Camera cam = Camera.main;
        if (cam != null)
        {
            // 跟著傳送門，但不超出螢幕邊緣（窄螢幕時傳送門靠邊也看得到整顆按鈕）
            Vector3 top = blocked ? StairCenter + Vector3.up * fundsBarrier.bounds.extents.y : portalTop;
            Vector3 p = cam.WorldToScreenPoint(top + Vector3.up * buttonHeight);
            float s = buttonRT.lossyScale.x;
            float hw = buttonRT.rect.width * 0.5f * s, h = buttonRT.rect.height * s;
            p.x = Mathf.Clamp(p.x, hw + 8f, Screen.width - hw - 8f);
            p.y = Mathf.Clamp(p.y, 8f, Screen.height - h - 8f);
            buttonRT.position = p;
        }

        if (Input.GetKeyDown(hotkey)) Teleport();

        if (teleportLabel != null)
        {
            teleportLabel.text = blocked
                ? "資金不足\n無法抓捕怪物"
                : Application.isMobilePlatform ? DestinationLabel()
                : DestinationLabel() + "\n<size=20><color=#A8B0D0>(Press " + hotkey + ")</color></size>";
            teleportLabel.color = blocked ? new Color32(255, 211, 121, 255) : new Color(0.98f, 0.91f, 0.76f, 1f);
        }
    }

    void SetNear(bool v, bool blocked = false)
    {
        near = v;
        if (canvasGO != null) canvasGO.SetActive(v);
        if (particle == null) return;
        if (v && !blocked)
        {
            if (!particle.isEmitting) particle.Play(true);
        }
        else
        {
            // 只停止產生新粒子，已經飄起來的讓它自然淡出，不會突然消失或跑到別的地方
            particle.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    // ───────────── 粒子特效 ─────────────
    // 原本的設定：粒子很大（5）、速度 5、壽命 5 秒，會變成一長串白色大圓球衝出畫面。
    // 改成：沿著傳送門圓盤邊緣冒出小小的藍紫色光點，慢慢往上飄並淡出。
    void ConfigureParticle()
    {
        if (particle == null) return;
        particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        // 傳送門圓盤的中心和大小（有 SpriteRenderer 就用圖片範圍）
        var sr = GetComponent<SpriteRenderer>();
        Vector3 center = sr != null ? sr.bounds.center : transform.position;
        Vector2 size = sr != null ? (Vector2)sr.bounds.size : new Vector2(2.5f, 2f);
        var t = particle.transform;
        t.SetParent(transform, true);
        t.position = new Vector3(center.x, center.y, transform.position.z);
        t.rotation = Quaternion.identity;
        t.localScale = Vector3.one;

        var main = particle.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.36f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.55f, 0.95f, 1f), new Color(0.80f, 0.60f, 1f));
        main.gravityModifier = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = 150;

        var em = particle.emission;
        em.enabled = true;
        em.rateOverTime = 40f;
        em.SetBursts(new ParticleSystem.Burst[0]);

        // 圓盤邊緣：橢圓（2D 俯視角的圓）
        var sh = particle.shape;
        sh.enabled = true;
        sh.shapeType = ParticleSystemShapeType.Circle;
        sh.radius = 1f;
        sh.radiusThickness = 0.15f;
        sh.arc = 360f;
        sh.rotation = Vector3.zero;
        sh.position = Vector3.zero;
        sh.scale = new Vector3(size.x * 0.36f, size.y * 0.22f, 1f);

        // 慢慢往上飄，左右輕微飄動
        var vel = particle.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        vel.y = new ParticleSystem.MinMaxCurve(0.4f, 0.8f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        // 淡入→淡出
        var col = particle.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        // 越飄越小
        var sol = particle.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));

        var noise = particle.noise;
        noise.enabled = false;

        var r = particle.GetComponent<ParticleSystemRenderer>();
        if (r != null)
        {
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sortingOrder = 61;   // 在傳送門和玩家前面一點
        }
    }

    public void Teleport()
    {
        string targetScene = string.IsNullOrWhiteSpace(destinationScene) ? gameObject.name : destinationScene.Trim();
        if (IsHuntingBlocked())
        {
            playerControl.playerPos = InfinitePracticeMode.ClassroomStatuePosition;
            if (player != null) player.transform.position = InfinitePracticeMode.ClassroomStatuePosition;
            return;
        }

        playerControl.playerPos = new Vector2(0, 0);
        if (targetScene == "home")
            playerControl.playerPos = new Vector2(0, 23);
        SceneManager.LoadScene(targetScene);
    }

    public void gotoBapabapack()
    {
        SceneManager.LoadScene("bapabapack");
    }

    string DestinationLabel()
    {
        if (!string.IsNullOrWhiteSpace(buttonText)) return buttonText;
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
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 60;   // 在圖鑑、背包等視窗之下
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        Color bg = new Color(0.28f, 0.17f, 0.095f, 0.96f);
        Color accent = new Color(0.82f, 0.51f, 0.24f, 1f);
        Color text = new Color(0.98f, 0.91f, 0.76f, 1f);

        buttonRT = NewUI("TeleportButton", canvasGO.transform);
        buttonRT.anchorMin = buttonRT.anchorMax = Vector2.zero;
        buttonRT.pivot = new Vector2(0.5f, 0f);
        buttonRT.sizeDelta = new Vector2(450f, 84f);
        var img = buttonRT.gameObject.AddComponent<Image>();
        img.color = bg;
        teleportButton = buttonRT.gameObject.AddComponent<Button>();
        teleportButton.targetGraphic = img;
        teleportButton.onClick.AddListener(Teleport);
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
        teleportLabel = label.gameObject.AddComponent<Text>();
        Text t = teleportLabel;
        t.font = retroPixelTypography.LoadFont();
        // 手機沒有鍵盤，不顯示按鍵提示
        t.text = Application.isMobilePlatform ? DestinationLabel()
               : DestinationLabel() + "\n<size=20><color=#A8B0D0>(Press " + hotkey + ")</color></size>";
        t.fontSize = 30;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = text;
        t.supportRichText = true;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
    }

    bool IsHuntingBlocked()
    {
        string target = string.IsNullOrWhiteSpace(destinationScene) ? gameObject.name : destinationScene.Trim();
        return SceneManager.GetActiveScene().name == "home" && target == "outDoor" &&
            InfinitePracticeMode.Coins < InfinitePracticeMode.MinimumCoinsToCaptureMonster;
    }

    void UpdateFundsBarrier(bool blocked)
    {
        if (blocked && fundsBarrier == null) BuildFundsBarrier();
        if (fundsBarrier != null && fundsBarrier.gameObject.activeSelf != blocked)
            fundsBarrier.gameObject.SetActive(blocked);
    }

    void BuildFundsBarrier()
    {
        var go = new GameObject("InsufficientFundsSafetyTape", typeof(SpriteRenderer), typeof(BoxCollider2D));
        go.transform.position = StairCenter;
        if (fundsBarrierSprite == null) fundsBarrierSprite = MakeFundsBarrierSprite();
        Vector2 tapeSize = fundsBarrierSprite.bounds.size;
        go.transform.localScale = new Vector3(StairWidth / tapeSize.x, 1f, 1f);
        fundsBarrier = go.GetComponent<SpriteRenderer>();
        fundsBarrier.sprite = fundsBarrierSprite;
        fundsBarrier.sortingOrder = 80;
        BoxCollider2D blocker = go.GetComponent<BoxCollider2D>();
        blocker.size = tapeSize;
        blocker.isTrigger = false;
    }

    static Sprite MakeFundsBarrierSprite()
    {
        const int width = 128, height = 24;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;
        Color32 yellow = new Color32(245, 190, 45, 255);
        Color32 black = new Color32(45, 35, 25, 255);
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = (((x + y * 2) / 14) % 2 == 0) ? yellow : black;
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 64f);
    }

    void OnDestroy()
    {
        if (canvasGO != null) Destroy(canvasGO);
        if (fundsBarrier != null) Destroy(fundsBarrier.gameObject);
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
