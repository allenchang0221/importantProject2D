using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 專心練習與休息保護：
/// 1. 掛機偵測：超過指定時間沒有任何操作（鍵盤、滑鼠、觸控、搖桿），顯示大「！」與「請專心練習」。
/// 2. 半小時休息五分鐘：累計專心練習滿 30 分鐘後，強制休息 5 分鐘並顯示倒數計時。
///    （使用 UTC 時間與 PlayerPrefs 紀錄，重開遊戲或切背景也不會繞過休息時間。）
/// 遊戲啟動時自動建立，不需手動掛到場景上。
/// </summary>
public class studyGuard : MonoBehaviour
{
    public const float DefaultIdleSeconds = 60f;            // 60 秒無操作判定為掛機
    public const float MaxContinuousPlaySeconds = 1800f;    // 30 分鐘 = 1800 秒
    public const float RestDurationSeconds = 300f;          // 5 分鐘 = 300 秒

    const string PrefElapsed = "sg_play_elapsed";
    const string PrefLastUtc = "sg_last_utc";
    const string PrefRestUntilUtc = "sg_rest_until_utc";

    static studyGuard instance;

    /// <summary>目前是否因掛機提醒或強制休息而鎖定遊戲操作。</summary>
    public static bool IsBlocked =>
        instance != null && (instance.isIdle || instance.isResting || instance.blockUntilFrame >= Time.frameCount);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[StudyGuard]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<studyGuard>();
    }

    Font font;
    GameObject canvasGO;
    GameObject idlePanelGO;
    RectTransform idleBangRT;
    GameObject restPanelGO;
    Text restTimerText;
    Text restSubText;
    RectTransform restBarFill;

    float idleThreshold = DefaultIdleSeconds;
    float idleTimer;
    bool isIdle;

    float playElapsed;
    bool isResting;
    long restUntilTicks;
    int blockUntilFrame = -1;

    Vector3 lastMousePos;
    bool hasMousePos;
    float nextSaveTime;

    void Awake()
    {
        font = retroPixelTypography.LoadFont();
        BuildUI();
        LoadState();
        SyncPanels();
    }

    void OnApplicationPause(bool pause)
    {
        if (pause) SaveState();
        else ReconcileElapsedAfterBackground();
    }

    void OnApplicationFocus(bool focus)
    {
        if (!focus) SaveState();
        else ReconcileElapsedAfterBackground();
    }

    void OnDestroy()
    {
        SaveState();
        if (Time.timeScale == 0f) Time.timeScale = 1f;
    }

    void Update()
    {
        long nowTicks = DateTime.UtcNow.Ticks;

        // 1. 強制休息中：只更新倒數，不計掛機也不計遊玩時間
        if (isResting)
        {
            double remainSec = TimeSpan.FromTicks(restUntilTicks - nowTicks).TotalSeconds;
            if (remainSec <= 0d)
            {
                EndRest();
            }
            else
            {
                UpdateRestUI(remainSec);
                return;
            }
        }

        // 2. 在起始畫面還未進入練習時，暫停掛機與練習時間累計（強制休息中仍鎖定）
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "start")
        {
            idleTimer = 0f;
            if (isIdle) { isIdle = false; SyncPanels(); }
            return;
        }

        // 3. 偵測玩家操作
        bool active = DetectActivity();
        if (active)
        {
            if (isIdle)
            {
                isIdle = false;
                blockUntilFrame = Time.frameCount;   // 當幀攔截輸入，避免解除提示那一下誤觸底下按鈕
                SyncPanels();
            }
            idleTimer = 0f;
        }
        else
        {
            idleTimer += Time.unscaledDeltaTime;
            if (!isIdle && idleTimer >= idleThreshold)
            {
                isIdle = true;
                SyncPanels();
            }
        }

        // 3. 掛機警示動畫
        if (isIdle && idleBangRT != null)
        {
            float pulse = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 5f);
            idleBangRT.localScale = Vector3.one * pulse;
        }

        // 4. 累計有效練習時間（掛機超過門檻後暫停累計；若連續掛機滿 5 分鐘則視為已休息）
        if (!isIdle)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 1f);
            playElapsed += dt;
            if (playElapsed >= MaxContinuousPlaySeconds)
            {
                StartRest(RestDurationSeconds);
                return;
            }
        }
        else if (idleTimer >= RestDurationSeconds)
        {
            playElapsed = 0f;
        }

        if (Time.unscaledTime >= nextSaveTime)
        {
            nextSaveTime = Time.unscaledTime + 5f;
            SaveState();
        }
    }

    bool DetectActivity()
    {
        if (Input.anyKeyDown || Input.anyKey) return true;
        if (Input.touchCount > 0) return true;
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButton(0) ||
            Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) return true;
        if (Input.mouseScrollDelta.sqrMagnitude > 0.001f) return true;
        if (touchJoystick.Direction.sqrMagnitude > 0.001f) return true;

        Vector3 mp = Input.mousePosition;
        if (!hasMousePos)
        {
            lastMousePos = mp;
            hasMousePos = true;
        }
        else if ((mp - lastMousePos).sqrMagnitude > 9f)
        {
            lastMousePos = mp;
            return true;
        }
        return false;
    }

    // ───────────── 狀態存檔與跨背景對時 ─────────────

    void LoadState()
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        restUntilTicks = ParseTicks(PlayerPrefs.GetString(PrefRestUntilUtc, ""));
        if (restUntilTicks > nowTicks)
        {
            isResting = true;
            playElapsed = 0f;
            return;
        }

        restUntilTicks = 0;
        isResting = false;
        playElapsed = Mathf.Max(0f, PlayerPrefs.GetFloat(PrefElapsed, 0f));

        long lastTicks = ParseTicks(PlayerPrefs.GetString(PrefLastUtc, ""));
        if (lastTicks > 0)
        {
            double awaySec = TimeSpan.FromTicks(nowTicks - lastTicks).TotalSeconds;
            if (awaySec >= RestDurationSeconds)
                playElapsed = 0f;
        }
    }

    void ReconcileElapsedAfterBackground()
    {
        if (isResting) return;
        long nowTicks = DateTime.UtcNow.Ticks;
        long lastTicks = ParseTicks(PlayerPrefs.GetString(PrefLastUtc, ""));
        if (lastTicks > 0)
        {
            double awaySec = TimeSpan.FromTicks(nowTicks - lastTicks).TotalSeconds;
            if (awaySec >= RestDurationSeconds)
            {
                playElapsed = 0f;
                idleTimer = 0f;
                if (isIdle) { isIdle = false; SyncPanels(); }
            }
        }
    }

    void SaveState()
    {
        PlayerPrefs.SetFloat(PrefElapsed, playElapsed);
        PlayerPrefs.SetString(PrefLastUtc, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        PlayerPrefs.SetString(PrefRestUntilUtc, isResting ? restUntilTicks.ToString(CultureInfo.InvariantCulture) : "");
        PlayerPrefs.Save();
    }

    static long ParseTicks(string s)
    {
        return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
    }

    void StartRest(float seconds)
    {
        isIdle = false;
        idleTimer = 0f;
        playElapsed = 0f;
        isResting = true;
        restUntilTicks = DateTime.UtcNow.AddSeconds(seconds).Ticks;
        SaveState();
        SyncPanels();
        UpdateRestUI(seconds);
    }

    void EndRest()
    {
        isResting = false;
        restUntilTicks = 0;
        playElapsed = 0f;
        idleTimer = 0f;
        blockUntilFrame = Time.frameCount;
        SaveState();
        SyncPanels();
    }

    void SyncPanels()
    {
        bool showRest = isResting;
        bool showIdle = !isResting && isIdle;

        if (restPanelGO != null) restPanelGO.SetActive(showRest);
        if (idlePanelGO != null) idlePanelGO.SetActive(showIdle);
        if (canvasGO != null) canvasGO.SetActive(showRest || showIdle);

        Time.timeScale = showRest ? 0f : 1f;
    }

    void UpdateRestUI(double remainSec)
    {
        int total = Mathf.Max(0, Mathf.CeilToInt((float)remainSec));
        int min = total / 60;
        int sec = total % 60;
        if (restTimerText != null)
            restTimerText.text = $"{min:00}:{sec:00}";

        if (restBarFill != null)
        {
            float ratio = Mathf.Clamp01((float)(remainSec / RestDurationSeconds));
            restBarFill.anchorMax = new Vector2(1f - ratio, 1f);
        }
    }

    // ───────────── 測試輔助（供 Editor 選單使用） ─────────────

    public static void ClearForPlayerReset()
    {
        if (instance == null) Init();
        if (instance == null) return;

        instance.isIdle = false;
        instance.idleTimer = 0f;
        instance.playElapsed = 0f;
        instance.isResting = false;
        instance.restUntilTicks = 0;
        instance.blockUntilFrame = -1;
        instance.lastMousePos = Input.mousePosition;
        instance.hasMousePos = true;
        instance.nextSaveTime = Time.unscaledTime + 10f;
        instance.SyncPanels();
    }

    public static void DebugTriggerIdle()
    {
        if (instance == null) Init();
        if (instance.isResting) return;
        instance.idleTimer = instance.idleThreshold;
        instance.isIdle = true;
        instance.SyncPanels();
    }

    public static void DebugTriggerRest(float seconds = RestDurationSeconds)
    {
        if (instance == null) Init();
        instance.StartRest(seconds);
    }

    public static void DebugResetAll()
    {
        if (instance == null) Init();
        instance.isIdle = false;
        instance.idleTimer = 0f;
        instance.playElapsed = 0f;
        instance.isResting = false;
        instance.restUntilTicks = 0;
        instance.SaveState();
        instance.SyncPanels();
    }

    // ───────────── UI ─────────────

    void BuildUI()
    {
        canvasGO = new GameObject("StudyGuardCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 500;   // 蓋在所有遊戲畫面、背包、彈窗之上
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        BuildIdlePanel(canvasGO.transform);
        BuildRestPanel(canvasGO.transform);
        canvasGO.SetActive(false);
    }

    void BuildIdlePanel(Transform root)
    {
        var dim = NewUI("IdleWarningPanel", root);
        Stretch(dim);
        var bg = dim.gameObject.AddComponent<Image>();
        bg.color = new Color(0.07f, 0.045f, 0.025f, 0.78f);
        bg.raycastTarget = true;   // 擋住底下按鈕，避免喚醒時誤觸
        idlePanelGO = dim.gameObject;

        var card = NewUI("Card", dim);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(860f, 540f);
        var cardImg = card.gameObject.AddComponent<Image>();
        cardImg.color = new Color(0.25f, 0.16f, 0.09f, 0.96f);
        cardImg.raycastTarget = false;
        var cardOl = card.gameObject.AddComponent<Outline>();
        cardOl.effectColor = new Color(0.84f, 0.57f, 0.22f, 1f);
        cardOl.effectDistance = new Vector2(4f, -4f);

        // 大「！」驚嘆號
        idleBangRT = NewUI("Bang", card);
        idleBangRT.anchorMin = idleBangRT.anchorMax = idleBangRT.pivot = new Vector2(0.5f, 0.68f);
        idleBangRT.sizeDelta = new Vector2(220f, 220f);
        AddBangPixel("BangStem", new Vector2(0f, 32f), new Vector2(34f, 112f));
        AddBangPixel("BangDot", new Vector2(0f, -62f), new Vector2(34f, 34f));

        // 「請專心練習」
        var msg = NewText(card, "請專心練習", 74, TextAnchor.MiddleCenter, Color.white);
        msg.rectTransform.anchorMin = new Vector2(0.05f, 0.24f);
        msg.rectTransform.anchorMax = new Vector2(0.95f, 0.48f);
        msg.rectTransform.offsetMin = msg.rectTransform.offsetMax = Vector2.zero;

        var hint = NewText(card, "點擊螢幕或按任意鍵繼續", 28, TextAnchor.MiddleCenter, new Color(0.78f, 0.68f, 0.52f, 1f));
        hint.rectTransform.anchorMin = new Vector2(0.05f, 0.06f);
        hint.rectTransform.anchorMax = new Vector2(0.95f, 0.20f);
        hint.rectTransform.offsetMin = hint.rectTransform.offsetMax = Vector2.zero;

        idlePanelGO.SetActive(false);
    }

    void AddBangPixel(string objectName, Vector2 position, Vector2 size)
    {
        var pixel = NewUI(objectName, idleBangRT);
        pixel.anchorMin = pixel.anchorMax = pixel.pivot = new Vector2(0.5f, 0.5f);
        pixel.anchoredPosition = position;
        pixel.sizeDelta = size;
        var image = pixel.gameObject.AddComponent<Image>();
        image.color = new Color(0.91f, 0.66f, 0.29f, 1f);
        image.raycastTarget = false;
        var outline = pixel.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.55f, 0.18f, 0.05f, 1f);
        outline.effectDistance = new Vector2(4f, -4f);
    }

    void BuildRestPanel(Transform root)
    {
        var dim = NewUI("RestLimitPanel", root);
        Stretch(dim);
        var bg = dim.gameObject.AddComponent<Image>();
        bg.color = new Color(0.07f, 0.045f, 0.025f, 0.94f);
        bg.raycastTarget = true;   // 強制鎖定操作直到休息結束
        restPanelGO = dim.gameObject;

        var card = NewUI("Card", dim);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(980f, 580f);
        var cardImg = card.gameObject.AddComponent<Image>();
        cardImg.color = new Color(0.23f, 0.145f, 0.08f, 0.98f);
        cardImg.raycastTarget = false;
        var cardOl = card.gameObject.AddComponent<Outline>();
        cardOl.effectColor = new Color(0.48f, 0.66f, 0.39f, 1f);
        cardOl.effectDistance = new Vector2(4f, -4f);

        var title = NewText(card, "休息時間", 58, TextAnchor.MiddleCenter, new Color(0.48f, 0.66f, 0.39f, 1f));
        title.rectTransform.anchorMin = new Vector2(0.05f, 0.76f);
        title.rectTransform.anchorMax = new Vector2(0.95f, 0.93f);
        title.rectTransform.offsetMin = title.rectTransform.offsetMax = Vector2.zero;

        restSubText = NewText(card, "已經練習滿 30 分鐘了，請先休息 5 分鐘保護眼睛！", 32, TextAnchor.MiddleCenter, new Color(0.95f, 0.88f, 0.74f, 1f));
        restSubText.rectTransform.anchorMin = new Vector2(0.06f, 0.58f);
        restSubText.rectTransform.anchorMax = new Vector2(0.94f, 0.74f);
        restSubText.rectTransform.offsetMin = restSubText.rectTransform.offsetMax = Vector2.zero;

        restTimerText = NewText(card, "05:00", 128, TextAnchor.MiddleCenter, Color.white);
        restTimerText.rectTransform.anchorMin = new Vector2(0.10f, 0.24f);
        restTimerText.rectTransform.anchorMax = new Vector2(0.90f, 0.56f);
        restTimerText.rectTransform.offsetMin = restTimerText.rectTransform.offsetMax = Vector2.zero;

        // 進度條
        var barBg = NewUI("ProgressBg", card);
        barBg.anchorMin = new Vector2(0.12f, 0.13f);
        barBg.anchorMax = new Vector2(0.88f, 0.18f);
        barBg.offsetMin = barBg.offsetMax = Vector2.zero;
        var barBgImg = barBg.gameObject.AddComponent<Image>();
        barBgImg.color = new Color(0.35f, 0.23f, 0.14f, 1f);
        barBgImg.raycastTarget = false;

        restBarFill = NewUI("Fill", barBg);
        restBarFill.anchorMin = Vector2.zero;
        restBarFill.anchorMax = new Vector2(0f, 1f);
        restBarFill.offsetMin = restBarFill.offsetMax = Vector2.zero;
        var fillImg = restBarFill.gameObject.AddComponent<Image>();
        fillImg.color = new Color(0.48f, 0.66f, 0.39f, 1f);
        fillImg.raycastTarget = false;

        restPanelGO.SetActive(false);
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    Text NewText(Transform parent, string s, int size, TextAnchor anchor, Color color)
    {
        var t = NewUI("text", parent).gameObject.AddComponent<Text>();
        t.font = font;
        t.text = s;
        t.fontSize = size;
        t.alignment = anchor;
        t.color = color;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }
}
