using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Home 場景下方兩座石像中間的符文柱（PF Props - Rune Pillar X2）排行榜互動與排行視窗。
/// - 遠離符文柱時顯示「排行榜」標籤，靠近時顯示「查看排行榜」按鈕（也支援按 E / Enter 開啟）。
/// - 開啟時自動同步自己的最新累計答對數並向 Firebase 擷取全體玩家排行。
/// - 這支腳本會在遊戲啟動時自動建立，不需要手動拖到場景上。
/// </summary>
public sealed class LeaderboardUI : MonoBehaviour, IJoyConBackHandler
{
    const string HomeScene = "home";
    const string PillarName = "LeaderboardPillar";
    const string FallbackPillarName = "PF Props - Rune Pillar X2";
    const float InteractionDistance = 2.6f;

    static readonly Color PromptBg = new Color32(54, 36, 24, 250);
    static readonly Color PromptButtonBg = new Color32(73, 48, 29, 248);
    static readonly Color PromptBorder = new Color32(222, 166, 91, 255);
    static readonly Color PromptHintText = new Color32(224, 178, 108, 255);
    static readonly Color PromptBtnText = new Color32(255, 236, 198, 255);

    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);
    static readonly Color HeaderCardBg = new Color(0.24f, 0.15f, 0.088f, 1f);
    static readonly Color ColumnHeaderBg = new Color(0.13f, 0.08f, 0.048f, 0.95f);
    static readonly Color RowBg = new Color(0.29f, 0.19f, 0.11f, 1f);
    static readonly Color RowAltBg = new Color(0.26f, 0.17f, 0.098f, 1f);
    static readonly Color RowSelfBg = new Color(0.41f, 0.25f, 0.12f, 1f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color AccentSub = new Color(0.43f, 0.28f, 0.16f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color Good = new Color(0.54f, 0.78f, 0.44f, 1f);
    static readonly Color Warn = new Color(0.95f, 0.74f, 0.34f, 1f);
    static readonly Color Bad = new Color(0.92f, 0.48f, 0.38f, 1f);
    static readonly Color Gold = new Color(0.98f, 0.82f, 0.32f, 1f);
    static readonly Color Silver = new Color(0.84f, 0.87f, 0.92f, 1f);
    static readonly Color Bronze = new Color(0.86f, 0.56f, 0.34f, 1f);

    static LeaderboardUI instance;

    public static bool IsPanelOpen => instance != null && instance.panelGO != null && instance.panelGO.activeInHierarchy;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        LeaderboardManager.EnsureInstance();
        var go = new GameObject("[LeaderboardUI]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LeaderboardUI>();
    }

    Font font;
    Transform pillar;
    Transform player;
    Camera sceneCamera;

    // 場景符文柱提示 Canvas（sortingOrder 30，與其他石像一致）
    GameObject pillarCanvasGO;
    RectTransform pillarCanvasRect;
    GameObject pillarButtonGO;
    RectTransform pillarButtonRect;
    GameObject pillarHintGO;
    RectTransform pillarHintRect;

    // 排行榜主視窗 Canvas（sortingOrder 122）
    GameObject panelCanvasGO;
    GameObject panelGO;
    Text statusText;
    Text errorBannerText;
    GameObject errorBannerGO;
    Text myRankText;
    Text myNameText;
    Text myCorrectText;
    Text myAccuracyText;
    Button refreshButton;
    Text refreshButtonLabel;
    Text emptyOrLoadingText;
    RectTransform columnHeaderRect;
    RectTransform listScrollRect;
    RectTransform listContent;
    ScrollRect listScroll;
    readonly List<GameObject> rows = new List<GameObject>();

    public bool IsJoyConBackAvailable => panelCanvasGO != null && panelCanvasGO.activeInHierarchy && panelGO != null && panelGO.activeSelf;
    public int JoyConBackPriority => panelCanvasGO != null && panelCanvasGO.GetComponent<Canvas>() != null ? panelCanvasGO.GetComponent<Canvas>().sortingOrder : 0;

    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        ClosePanel();
        return true;
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);

        font = retroPixelTypography.LoadFont();
        BuildPillarPromptUI();
        BuildModalUI();

        LeaderboardManager.Updated += OnLeaderboardUpdated;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        LeaderboardManager.Updated -= OnLeaderboardUpdated;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ClosePanel();
        pillar = null;
        player = null;
        sceneCamera = null;

        bool inHome = scene.name == HomeScene;
        if (pillarCanvasGO != null) pillarCanvasGO.SetActive(inHome);
        if (panelCanvasGO != null) panelCanvasGO.SetActive(inHome);

        if (!inHome) return;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        GameObject pillarObj = GameObject.Find(PillarName) ?? GameObject.Find(FallbackPillarName);
        GameObject playerObj = GameObject.Find("player");
        pillar = pillarObj != null ? pillarObj.transform : null;
        player = playerObj != null ? playerObj.transform : null;
        sceneCamera = Camera.main;

        if (pillarButtonGO != null) pillarButtonGO.SetActive(false);
        if (pillarHintGO != null) pillarHintGO.SetActive(false);
    }

    void Update()
    {
        if (SceneManager.GetActiveScene().name != HomeScene) return;

        if (panelGO != null && panelGO.activeSelf)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                ClosePanel();
            return;
        }

        UpdatePillarPrompt();
    }

    void UpdatePillarPrompt()
    {
        if (pillarButtonGO == null || pillarHintGO == null) return;

        bool blocked = studyGuard.IsBlocked || LanBattleMode.IsBlockingPlayer ||
                       homeSubjectSelector.IsNameDialogOpen || monsterBook.IsStamping || petSystem.IsPanelOpen;
        if (blocked || pillar == null || player == null)
        {
            if (pillarButtonGO.activeSelf) pillarButtonGO.SetActive(false);
            if (pillarHintGO.activeSelf) pillarHintGO.SetActive(false);
            return;
        }

        if (sceneCamera == null) sceneCamera = Camera.main;
        if (sceneCamera == null)
        {
            pillarButtonGO.SetActive(false);
            pillarHintGO.SetActive(false);
            return;
        }

        bool near = Vector2.Distance(player.position, pillar.position) <= InteractionDistance;
        Renderer pillarRenderer = pillar.GetComponentInChildren<Renderer>();
        Vector3 worldPoint = pillarRenderer != null
            ? new Vector3(pillarRenderer.bounds.center.x, pillarRenderer.bounds.max.y + 0.35f, pillar.position.z)
            : pillar.position + Vector3.up * 1.8f;

        Vector3 screenPoint = sceneCamera.WorldToScreenPoint(worldPoint);
        Vector3 viewport = sceneCamera.WorldToViewportPoint(worldPoint);
        bool onScreen = screenPoint.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;

        bool showButton = onScreen && near;
        bool showHint = onScreen && !near;
        if (pillarButtonGO.activeSelf != showButton) pillarButtonGO.SetActive(showButton);
        if (pillarHintGO.activeSelf != showHint) pillarHintGO.SetActive(showHint);

        if (showButton && (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return)))
        {
            OpenPanel();
            return;
        }

        if (!onScreen) return;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(pillarCanvasRect, screenPoint, null, out Vector2 local))
        {
            Rect bounds = pillarCanvasRect.rect;
            RectTransform prompt = showButton ? pillarButtonRect : pillarHintRect;
            float halfW = prompt.rect.width * 0.5f;
            float halfH = prompt.rect.height * 0.5f;
            local.y += halfH + 14f;
            local.x = Mathf.Clamp(local.x, bounds.xMin + halfW + 8f, bounds.xMax - halfW - 8f);
            local.y = Mathf.Clamp(local.y, bounds.yMin + halfH + 8f, bounds.yMax - halfH - 8f);
            prompt.anchoredPosition = local;
        }
    }

    public static void Show()
    {
        if (instance != null) instance.OpenPanel();
    }

    public void OpenPanel()
    {
        if (panelGO == null || studyGuard.IsBlocked) return;
        uiLayoutFix.BringToFront(panelCanvasGO, true);
        panelGO.SetActive(true);
        if (pillarButtonGO != null) pillarButtonGO.SetActive(false);
        if (pillarHintGO != null) pillarHintGO.SetActive(false);

        RenderLeaderboard();
        LeaderboardManager.RefreshLeaderboard(pushLocalFirst: true);
    }

    public void ClosePanel()
    {
        if (panelCanvasGO != null) uiLayoutFix.BringToFront(panelCanvasGO, false);
        if (panelGO != null) panelGO.SetActive(false);
    }

    void OnRefreshClicked()
    {
        LeaderboardManager.RefreshLeaderboard(pushLocalFirst: true);
    }

    void OnLeaderboardUpdated()
    {
        if (panelGO != null && panelGO.activeInHierarchy)
            RenderLeaderboard();
    }

    // ───────────── 渲染列表 ─────────────

    void RenderLeaderboard()
    {
        bool loading = LeaderboardManager.IsLoading;
        IReadOnlyList<LeaderboardManager.LeaderboardEntry> entries = LeaderboardManager.Entries;
        LeaderboardManager.LeaderboardEntry me = LeaderboardManager.LocalPlayerEntry ?? LeaderboardManager.BuildCurrentPlayerEntry();

        if (refreshButton != null) refreshButton.interactable = !loading;
        if (refreshButtonLabel != null) refreshButtonLabel.text = loading ? "更新中…" : "重新整理";

        if (statusText != null)
        {
            if (loading)
            {
                statusText.color = Warn;
                statusText.text = "正在同步並載入排行榜…";
            }
            else
            {
                switch (LeaderboardManager.CurrentSource)
                {
                    case LeaderboardManager.SourceMode.CloudSynced:
                        statusText.color = Good;
                        break;
                    case LeaderboardManager.SourceMode.OfflineFallback:
                    case LeaderboardManager.SourceMode.LocalOnly:
                        statusText.color = Warn;
                        break;
                    default:
                        statusText.color = TextDim;
                        break;
                }
                statusText.text = string.IsNullOrWhiteSpace(LeaderboardManager.LastStatusMessage)
                    ? $"共 {entries.Count} 位玩家"
                    : LeaderboardManager.LastStatusMessage;
            }
        }

        string err = LeaderboardManager.LastErrorMessage;
        bool hasError = !loading && !string.IsNullOrWhiteSpace(err);
        if (errorBannerGO != null) errorBannerGO.SetActive(hasError);
        if (hasError && errorBannerText != null) errorBannerText.text = err;
        if (columnHeaderRect != null)
        {
            float top = hasError ? -304f : -254f;
            columnHeaderRect.offsetMin = new Vector2(40f, top - 46f);
            columnHeaderRect.offsetMax = new Vector2(-40f, top);
        }
        if (listScrollRect != null)
        {
            float top = hasError ? -356f : -306f;
            listScrollRect.offsetMin = new Vector2(40f, 48f);
            listScrollRect.offsetMax = new Vector2(-40f, top);
        }

        // 更新我的排名卡片
        if (me != null)
        {
            if (myRankText != null)
            {
                myRankText.text = me.rank > 0 ? $"第 {me.rank} 名" : "尚未上榜";
                myRankText.color = GetRankColor(me.rank, TextMain);
            }
            if (myNameText != null)
                myNameText.text = $"{me.nickname}（你）";
            if (myCorrectText != null)
                myCorrectText.text = $"答對 {me.correctCount:N0} 題";
            if (myAccuracyText != null)
                myAccuracyText.text = me.answeredCount > 0
                    ? $"共作答 {me.answeredCount:N0} 題 · 答對率 {me.AccuracyPercent}%"
                    : "尚無作答紀錄";
        }

        // 重建排行榜列
        foreach (GameObject r in rows)
            if (r != null) Destroy(r);
        rows.Clear();

        if (entries.Count == 0)
        {
            if (emptyOrLoadingText != null)
            {
                emptyOrLoadingText.gameObject.SetActive(true);
                emptyOrLoadingText.text = loading ? "正在向雲端擷取排行榜…" : "目前還沒有任何玩家作答紀錄，快去答題搶下第一名吧！";
            }
        }
        else
        {
            if (emptyOrLoadingText != null) emptyOrLoadingText.gameObject.SetActive(false);
            for (int i = 0; i < entries.Count; i++)
                rows.Add(BuildEntryRow(entries[i], i));
        }

        Canvas.ForceUpdateCanvases();
        if (listContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(listContent);
        if (listScroll != null) listScroll.verticalNormalizedPosition = 1f;
    }

    GameObject BuildEntryRow(LeaderboardManager.LeaderboardEntry entry, int index)
    {
        var row = NewUI("RankRow_" + entry.rank, listContent);
        var le = row.gameObject.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = 76f;

        var bg = row.gameObject.AddComponent<Image>();
        bg.color = entry.isLocalPlayer ? RowSelfBg : (index % 2 == 0 ? RowBg : RowAltBg);

        if (entry.isLocalPlayer)
        {
            var outline = row.gameObject.AddComponent<Outline>();
            outline.effectColor = Gold;
            outline.effectDistance = new Vector2(2f, -2f);
        }

        Color rankColor = GetRankColor(entry.rank, entry.isLocalPlayer ? Gold : TextDim);

        // 左側名次色條
        var bar = NewUI("Bar", row);
        bar.anchorMin = new Vector2(0f, 0f);
        bar.anchorMax = new Vector2(0f, 1f);
        bar.pivot = new Vector2(0f, 0.5f);
        bar.sizeDelta = new Vector2(10f, 0f);
        bar.anchoredPosition = Vector2.zero;
        var barImg = bar.gameObject.AddComponent<Image>();
        barImg.color = rankColor;
        barImg.raycastTarget = false;

        // 名次
        string rankStr = entry.rank <= 3 ? $"★ #{entry.rank}" : $"#{entry.rank}";
        var rankLabel = NewText(row, rankStr, entry.rank <= 3 ? 32 : 28, TextAnchor.MiddleLeft, rankColor);
        Place(rankLabel.rectTransform, 0f, 0.16f, 0f, 1f, 28f, 0f);

        // 玩家暱稱
        string displayName = entry.isLocalPlayer
            ? $"{entry.nickname}　<color=#{ColorUtility.ToHtmlStringRGB(Gold)}>（你）</color>"
            : entry.nickname;
        var nameLabel = NewText(row, displayName, 29, TextAnchor.MiddleLeft, TextMain);
        nameLabel.resizeTextForBestFit = true;
        nameLabel.resizeTextMinSize = 20;
        nameLabel.resizeTextMaxSize = 29;
        Place(nameLabel.rectTransform, 0.16f, 0.56f, 0f, 1f, 12f, -12f);

        // 答對題數（主要排行依據）
        string correctColor = ColorUtility.ToHtmlStringRGB(entry.rank == 1 ? Gold : Good);
        var correctLabel = NewText(row, $"<color=#{correctColor}>{entry.correctCount:N0}</color> 題", 32, TextAnchor.MiddleRight, TextMain);
        Place(correctLabel.rectTransform, 0.56f, 0.78f, 0f, 1f, 0f, -12f);

        // 作答數與答對率
        string accuracyStr = entry.answeredCount > 0
            ? $"{entry.AccuracyPercent}%　<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>({entry.answeredCount:N0} 題)</color>"
            : $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>--</color>";
        var accLabel = NewText(row, accuracyStr, 24, TextAnchor.MiddleRight, TextMain);
        Place(accLabel.rectTransform, 0.78f, 1f, 0f, 1f, 0f, -28f);

        return row.gameObject;
    }

    static Color GetRankColor(int rank, Color fallback)
    {
        switch (rank)
        {
            case 1: return Gold;
            case 2: return Silver;
            case 3: return Bronze;
            default: return fallback;
        }
    }

    // ───────────── 建立 UI ─────────────

    void BuildPillarPromptUI()
    {
        pillarCanvasGO = new GameObject("LeaderboardPillarCanvas", typeof(RectTransform));
        pillarCanvasGO.transform.SetParent(transform, false);
        var canvas = pillarCanvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30;
        var scaler = pillarCanvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        pillarCanvasGO.AddComponent<GraphicRaycaster>();
        pillarCanvasRect = pillarCanvasGO.GetComponent<RectTransform>();

        // 靠近符文柱時的互動按鈕
        pillarButtonRect = NewUI("LeaderboardPillarButton", pillarCanvasGO.transform);
        pillarButtonRect.anchorMin = pillarButtonRect.anchorMax = pillarButtonRect.pivot = new Vector2(0.5f, 0.5f);
        pillarButtonRect.sizeDelta = new Vector2(360f, 76f);
        var btnImg = pillarButtonRect.gameObject.AddComponent<Image>();
        btnImg.color = PromptButtonBg;
        var btn = pillarButtonRect.gameObject.AddComponent<Button>();
        btn.targetGraphic = btnImg;
        btn.onClick.AddListener(OpenPanel);
        var btnOl = pillarButtonRect.gameObject.AddComponent<Outline>();
        btnOl.effectColor = PromptBorder;
        btnOl.effectDistance = new Vector2(3f, -3f);
        var btnLabel = NewText(pillarButtonRect, "查看排行榜", 28, TextAnchor.MiddleCenter, PromptBtnText);
        Stretch(btnLabel.rectTransform);
        pillarButtonGO = pillarButtonRect.gameObject;
        pillarButtonGO.SetActive(false);

        // 遠離符文柱時的浮動名稱標籤
        pillarHintRect = NewUI("LeaderboardPillarHint", pillarCanvasGO.transform);
        pillarHintRect.anchorMin = pillarHintRect.anchorMax = pillarHintRect.pivot = new Vector2(0.5f, 0.5f);
        pillarHintRect.sizeDelta = new Vector2(156f, 48f);
        var hintImg = pillarHintRect.gameObject.AddComponent<Image>();
        hintImg.color = PromptBg;
        hintImg.raycastTarget = false;
        var hintOl = pillarHintRect.gameObject.AddComponent<Outline>();
        hintOl.effectColor = PromptBorder;
        hintOl.effectDistance = new Vector2(3f, -3f);
        var hintLabel = NewText(pillarHintRect, "排行榜", 24, TextAnchor.MiddleCenter, PromptHintText);
        Stretch(hintLabel.rectTransform);
        pillarHintGO = pillarHintRect.gameObject;
        pillarHintGO.SetActive(false);
    }

    void BuildModalUI()
    {
        panelCanvasGO = new GameObject("LeaderboardPanelCanvas", typeof(RectTransform));
        panelCanvasGO.transform.SetParent(transform, false);
        var canvas = panelCanvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 122;
        var scaler = panelCanvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        panelCanvasGO.AddComponent<GraphicRaycaster>();
        Transform root = panelCanvasGO.transform;

        // 半透明遮罩（點外面關閉）
        var dim = NewUI("LeaderboardBackdrop", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 主視窗卡片
        var win = NewUI("Window", dim);
        win.anchorMin = win.anchorMax = win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(1460f, 900f);
        win.gameObject.AddComponent<Image>().color = PanelBg;
        var winOl = win.gameObject.AddComponent<Outline>();
        winOl.effectColor = Accent;
        winOl.effectDistance = new Vector2(3f, -3f);

        // 標題與狀態列
        var title = NewText(win, "答題排行榜", 46, TextAnchor.MiddleLeft, TextMain);
        Place(title.rectTransform, 0f, 0.55f, 1f, 1f, 48f, 0f, -88f, -20f);

        statusText = NewText(win, "", 24, TextAnchor.MiddleLeft, TextDim);
        Place(statusText.rectTransform, 0f, 0.72f, 1f, 1f, 48f, 0f, -132f, -88f);

        // 重新整理按鈕
        refreshButton = NewButton(win, "重新整理", AccentSub, OnRefreshClicked, 26);
        refreshButtonLabel = refreshButton.GetComponentInChildren<Text>();
        var refRt = (RectTransform)refreshButton.transform;
        refRt.anchorMin = refRt.anchorMax = refRt.pivot = new Vector2(1f, 1f);
        refRt.anchoredPosition = new Vector2(-106f, -24f);
        refRt.sizeDelta = new Vector2(168f, 64f);
        var refOl = refreshButton.gameObject.AddComponent<Outline>();
        refOl.effectColor = Accent;
        refOl.effectDistance = new Vector2(2f, -2f);

        // 關閉按鈕
        var close = NewButton(win, "X", new Color(0.55f, 0.15f, 0.15f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        // 我的排名摘要卡片
        var myCard = NewUI("MyRankCard", win);
        myCard.anchorMin = new Vector2(0f, 1f);
        myCard.anchorMax = new Vector2(1f, 1f);
        myCard.offsetMin = new Vector2(40f, -242f);
        myCard.offsetMax = new Vector2(-40f, -144f);
        myCard.gameObject.AddComponent<Image>().color = HeaderCardBg;
        var myOl = myCard.gameObject.AddComponent<Outline>();
        myOl.effectColor = Gold;
        myOl.effectDistance = new Vector2(2f, -2f);

        var myTag = NewText(myCard, "我的成績", 22, TextAnchor.MiddleLeft, TextDim);
        Place(myTag.rectTransform, 0f, 0.16f, 0.54f, 1f, 24f, 0f, 0f, -8f);

        myRankText = NewText(myCard, "--", 34, TextAnchor.MiddleLeft, Gold);
        Place(myRankText.rectTransform, 0f, 0.20f, 0f, 0.62f, 24f, 0f, 8f, 0f);

        myNameText = NewText(myCard, "", 32, TextAnchor.MiddleLeft, TextMain);
        myNameText.resizeTextForBestFit = true;
        myNameText.resizeTextMinSize = 20;
        myNameText.resizeTextMaxSize = 32;
        Place(myNameText.rectTransform, 0.20f, 0.56f, 0f, 1f, 8f, -8f);

        myCorrectText = NewText(myCard, "", 34, TextAnchor.MiddleRight, Good);
        Place(myCorrectText.rectTransform, 0.56f, 0.78f, 0f, 1f, 0f, -12f);

        myAccuracyText = NewText(myCard, "", 24, TextAnchor.MiddleRight, TextDim);
        Place(myAccuracyText.rectTransform, 0.78f, 1f, 0f, 1f, 0f, -26f);

        // 錯誤或設定提示列（有內容時才顯示）
        var errBar = NewUI("ErrorBanner", win);
        errBar.anchorMin = new Vector2(0f, 1f);
        errBar.anchorMax = new Vector2(1f, 1f);
        errBar.offsetMin = new Vector2(40f, -296f);
        errBar.offsetMax = new Vector2(-40f, -252f);
        errBar.gameObject.AddComponent<Image>().color = new Color(0.32f, 0.14f, 0.09f, 0.92f);
        errorBannerText = NewText(errBar, "", 21, TextAnchor.MiddleLeft, Bad);
        errorBannerText.resizeTextForBestFit = true;
        errorBannerText.resizeTextMinSize = 15;
        errorBannerText.resizeTextMaxSize = 21;
        Place(errorBannerText.rectTransform, 0f, 1f, 0f, 1f, 18f, -18f, 4f, -4f);
        errorBannerGO = errBar.gameObject;
        errorBannerGO.SetActive(false);

        // 欄位標題列
        columnHeaderRect = NewUI("ColumnHeader", win);
        var colHeader = columnHeaderRect;
        colHeader.anchorMin = new Vector2(0f, 1f);
        colHeader.anchorMax = new Vector2(1f, 1f);
        colHeader.offsetMin = new Vector2(40f, -300f);
        colHeader.offsetMax = new Vector2(-40f, -254f);
        colHeader.gameObject.AddComponent<Image>().color = ColumnHeaderBg;

        var hRank = NewText(colHeader, "排名", 24, TextAnchor.MiddleLeft, TextDim);
        Place(hRank.rectTransform, 0f, 0.16f, 0f, 1f, 28f, 0f);
        var hName = NewText(colHeader, "玩家暱稱", 24, TextAnchor.MiddleLeft, TextDim);
        Place(hName.rectTransform, 0.16f, 0.56f, 0f, 1f, 12f, 0f);
        var hCorrect = NewText(colHeader, "答對題數", 24, TextAnchor.MiddleRight, TextDim);
        Place(hCorrect.rectTransform, 0.56f, 0.78f, 0f, 1f, 0f, -12f);
        var hAcc = NewText(colHeader, "答對率（作答數）", 24, TextAnchor.MiddleRight, TextDim);
        Place(hAcc.rectTransform, 0.78f, 1f, 0f, 1f, 0f, -28f);

        // 捲動列表區域
        listScrollRect = NewUI("ListScroll", win);
        var scrollGO = listScrollRect;
        scrollGO.anchorMin = new Vector2(0f, 0f);
        scrollGO.anchorMax = new Vector2(1f, 1f);
        scrollGO.offsetMin = new Vector2(40f, 48f);
        scrollGO.offsetMax = new Vector2(-40f, -306f);
        scrollGO.gameObject.AddComponent<Image>().color = new Color(0.11f, 0.068f, 0.04f, 0.75f);

        var viewport = NewUI("Viewport", scrollGO);
        Stretch(viewport);
        viewport.offsetMax = new Vector2(-18f, 0f);
        viewport.gameObject.AddComponent<Image>().color = Color.clear;
        viewport.gameObject.AddComponent<RectMask2D>();

        listContent = NewUI("Content", viewport);
        listContent.anchorMin = new Vector2(0f, 1f);
        listContent.anchorMax = new Vector2(1f, 1f);
        listContent.pivot = new Vector2(0.5f, 1f);
        listContent.anchoredPosition = Vector2.zero;
        listContent.sizeDelta = Vector2.zero;
        var vlg = listContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8f;
        vlg.padding = new RectOffset(8, 8, 8, 8);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        listContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 捲軸
        var sbRect = NewUI("Scrollbar", scrollGO);
        sbRect.anchorMin = new Vector2(1f, 0f);
        sbRect.anchorMax = new Vector2(1f, 1f);
        sbRect.pivot = new Vector2(1f, 0.5f);
        sbRect.sizeDelta = new Vector2(12f, 0f);
        sbRect.anchoredPosition = Vector2.zero;
        sbRect.gameObject.AddComponent<Image>().color = new Color(0.24f, 0.16f, 0.10f, 0.7f);
        var handle = NewUI("Handle", sbRect);
        Stretch(handle);
        var handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.color = Accent;
        var scrollbar = sbRect.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImg;

        listScroll = scrollGO.gameObject.AddComponent<ScrollRect>();
        listScroll.viewport = viewport;
        listScroll.content = listContent;
        listScroll.vertical = true;
        listScroll.horizontal = false;
        listScroll.movementType = ScrollRect.MovementType.Clamped;
        listScroll.scrollSensitivity = 48f;
        listScroll.verticalScrollbar = scrollbar;
        listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        emptyOrLoadingText = NewText(viewport, "", 30, TextAnchor.MiddleCenter, TextDim);
        Stretch(emptyOrLoadingText.rectTransform);
        emptyOrLoadingText.gameObject.SetActive(false);

        // 底部提示
        var footer = NewText(win, "依「累計答對題數」排序（同分時比較答對率） · 點視窗外部或按 Esc 關閉", 21, TextAnchor.MiddleCenter, TextDim);
        Place(footer.rectTransform, 0f, 1f, 0f, 0f, 40f, -40f, 10f, 42f);

        panelGO.SetActive(false);
    }

    // ───────────── UI 工具 ─────────────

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

    static void Place(RectTransform r, float xMin, float xMax, float yMin, float yMax,
        float left = 0f, float right = 0f, float bottom = 0f, float top = 0f)
    {
        r.anchorMin = new Vector2(xMin, yMin);
        r.anchorMax = new Vector2(xMax, yMax);
        r.offsetMin = new Vector2(left, bottom);
        r.offsetMax = new Vector2(right, top);
    }

    Text NewText(Transform parent, string s, int size, TextAnchor anchor, Color color)
    {
        var t = NewUI("Text", parent).gameObject.AddComponent<Text>();
        t.font = font;
        t.text = s;
        t.fontSize = size;
        t.alignment = anchor;
        t.color = color;
        t.supportRichText = true;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        return t;
    }

    Button NewButton(Transform parent, string label, Color bg, UnityAction onClick, int fontSize)
    {
        var r = NewUI("Button", parent);
        var img = r.gameObject.AddComponent<Image>();
        img.color = bg;
        var b = r.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(onClick);
        var t = NewText(r, label, fontSize, TextAnchor.MiddleCenter, TextMain);
        Stretch(t.rectTransform);
        return b;
    }
}
