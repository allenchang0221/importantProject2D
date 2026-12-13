using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Home 石像入口與一分鐘區域網路答題賽。</summary>
public sealed class LanBattleMode : MonoBehaviour, IJoyConBackHandler
{
    const string HomeScene = "home";
    const string StatueName = "LanBattleStatue";
    const string AdviceStatueName = "PF Props - Statue 01";
    const int MatchSeconds = 60;
    const int NetworkPort = 45831;
    const float InteractionDistance = 2.6f;

    static LanBattleMode instance;
    static readonly Color PanelColor = new Color32(56, 37, 25, 250);
    static readonly Color AccentColor = new Color32(224, 166, 84, 255);
    static readonly Color TextColor = new Color32(255, 238, 203, 255);

    Transform battleStatue;
    Transform player;
    Camera sceneCamera;
    GameObject canvasObject;
    RectTransform canvasRect;
    GameObject statueButtonObject;
    RectTransform statueButtonRect;
    GameObject statueHintObject;
    RectTransform statueHintRect;
    GameObject lobbyPanel;
    GameObject battlePanel;
    Text lobbyNickname;
    InputField addressInput;
    Text hostAddressText;
    Text lobbyStatusText;
    Text timerText;
    Text scoreText;
    Text battleStatusText;
    Text resultText;
    RawImage questionImage;
    Button[] answerButtons;

    string localNickname;
    string opponentNickname;
    List<string> questionPool = new List<string>();
    System.Random questionRandom;
    float endAt;
    int randomSeed;
    int localScore;
    int remoteScore;
    bool host;
    bool battlePlaying;
    bool localFinished;
    bool remoteFinished;
    bool resultShown;

    public static bool IsBlockingPlayer => instance != null &&
        ((instance.lobbyPanel != null && instance.lobbyPanel.activeSelf) ||
         (instance.battlePanel != null && instance.battlePanel.activeSelf));

    public bool IsJoyConBackAvailable => IsBlockingPlayer;
    public int JoyConBackPriority => 150;
    public bool HandleJoyConBack()
    {
        if (!IsBlockingPlayer) return false;
        CloseDialog();
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        GameObject root = new GameObject("[LanBattleMode]");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<LanBattleMode>();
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
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        LanBattleTransport.Stop();
        instance = null;
    }

    void OnApplicationQuit() => LanBattleTransport.Stop();

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        battleStatue = null;
        player = null;
        bool inHome = scene.name == HomeScene;
        if (canvasObject != null) canvasObject.SetActive(inHome || IsBlockingPlayer);
        if (!inHome) return;

        GameObject source = GameObject.Find(AdviceStatueName);
        GameObject playerObject = GameObject.Find("player");
        if (source == null || playerObject == null) return;
        // 石像的錨點在底座，對準登出傳送門左上方草地的站位。
        Vector3 statueBase = new Vector3(-4.4f, 3.85f, source.transform.position.z);
        battleStatue = Instantiate(source, statueBase, source.transform.rotation).transform;
        battleStatue.name = StatueName;
        // 讓石像顯示在後方的岩石與灌木前面。
        SpriteRenderer statueSprite = battleStatue.GetComponent<SpriteRenderer>();
        if (statueSprite != null) statueSprite.sortingOrder++;
        player = playerObject.transform;
        sceneCamera = Camera.main;
        if (statueButtonObject != null) statueButtonObject.SetActive(false);
        if (statueHintObject != null) statueHintObject.SetActive(false);
    }

    void Update()
    {
        if (SceneManager.GetActiveScene().name == HomeScene) UpdateStatuePrompt();
        ProcessNetworkMessages();
        if (battlePlaying) UpdateBattleClock();
    }

    void BuildUI()
    {
        canvasObject = new GameObject("LanBattleCanvas", typeof(RectTransform));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasObject.AddComponent<GraphicRaycaster>();
        canvasRect = canvasObject.GetComponent<RectTransform>();

        BuildStatuePrompt();
        BuildLobbyPanel();
        BuildBattlePanel();
        lobbyPanel.SetActive(false);
        battlePanel.SetActive(false);
    }

    void BuildStatuePrompt()
    {
        statueButtonRect = NewRect("LanBattleStatueButton", canvasObject.transform);
        Place(statueButtonRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420f, 78f));
        Image buttonImage = statueButtonRect.gameObject.AddComponent<Image>();
        buttonImage.color = PanelColor;
        Button button = statueButtonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        button.onClick.AddListener(OpenLobby);
        Outline buttonOutline = statueButtonRect.gameObject.AddComponent<Outline>();
        buttonOutline.effectColor = AccentColor;
        buttonOutline.effectDistance = new Vector2(3f, -3f);
        Text buttonText = NewText(statueButtonRect, "區域網路對戰", 28, TextAnchor.MiddleCenter, TextColor);
        Stretch(buttonText.rectTransform);
        statueButtonObject = statueButtonRect.gameObject;

        statueHintRect = NewRect("LanBattleStatueHint", canvasObject.transform);
        Place(statueHintRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(110f, 42f));
        Image hintImage = statueHintRect.gameObject.AddComponent<Image>();
        hintImage.color = PanelColor;
        hintImage.raycastTarget = false;
        Outline hintOutline = statueHintRect.gameObject.AddComponent<Outline>();
        hintOutline.effectColor = AccentColor;
        hintOutline.effectDistance = new Vector2(3f, -3f);
        Text hintText = NewText(statueHintRect, "...", 24, TextAnchor.MiddleCenter, AccentColor);
        Stretch(hintText.rectTransform);
        statueHintObject = statueHintRect.gameObject;
    }

    void UpdateStatuePrompt()
    {
        if (battleStatue == null || player == null || lobbyPanel.activeSelf || battlePanel.activeSelf) return;
        if (sceneCamera == null) sceneCamera = Camera.main;
        if (sceneCamera == null) return;

        bool near = Vector2.Distance(player.position, battleStatue.position) <= InteractionDistance;
        Renderer statueRenderer = battleStatue.GetComponentInChildren<Renderer>();
        Vector3 worldPoint = statueRenderer != null
            ? new Vector3(statueRenderer.bounds.center.x, statueRenderer.bounds.max.y + 0.4f, battleStatue.position.z)
            : battleStatue.position + Vector3.up * 1.8f;
        Vector3 screenPoint = sceneCamera.WorldToScreenPoint(worldPoint);
        Vector3 viewport = sceneCamera.WorldToViewportPoint(worldPoint);
        bool onScreen = screenPoint.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        bool showButton = onScreen && near;
        bool showHint = onScreen && !near;
        statueButtonObject.SetActive(showButton);
        statueHintObject.SetActive(showHint);
        if (!onScreen) return;

        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPoint, null, out local)) return;
        Rect bounds = canvasRect.rect;
        RectTransform prompt = showButton ? statueButtonRect : statueHintRect;
        float halfWidth = prompt.rect.width * 0.5f;
        float halfHeight = prompt.rect.height * 0.5f;
        local.y += halfHeight + 14f;
        local.x = Mathf.Clamp(local.x, bounds.xMin + halfWidth + 8f, bounds.xMax - halfWidth - 8f);
        local.y = Mathf.Clamp(local.y, bounds.yMin + halfHeight + 8f, bounds.yMax - halfHeight - 8f);
        prompt.anchoredPosition = local;
    }

    void BuildLobbyPanel()
    {
        lobbyPanel = BuildDialogBase("LanBattleLobby", new Vector2(1080f, 740f), out RectTransform card);
        NewText(card, "區域網路對戰", 42, TextAnchor.MiddleCenter, TextColor).rectTransform.anchoredPosition = new Vector2(0f, 300f);

        lobbyNickname = NewText(card, "", 30, TextAnchor.MiddleCenter, AccentColor);
        lobbyNickname.supportRichText = false;
        lobbyNickname.rectTransform.anchoredPosition = new Vector2(0f, 185f);
        lobbyNickname.rectTransform.sizeDelta = new Vector2(900f, 68f);

        MakeButton(card, "建立房間", new Vector2(0f, 65f), new Vector2(430f, 72f), StartHosting);
        hostAddressText = NewText(card, "同一個 Wi-Fi 的玩家可輸入本機 IP 加入", 22, TextAnchor.MiddleCenter, AccentColor);
        hostAddressText.rectTransform.anchoredPosition = new Vector2(0f, 0f);
        hostAddressText.rectTransform.sizeDelta = new Vector2(920f, 54f);

        addressInput = NewInput(card, "AddressInput", "輸入房主 IP，例如 192.168.1.10", new Vector2(-195f, -93f), new Vector2(500f, 68f));
        MakeButton(card, "加入房間", new Vector2(310f, -93f), new Vector2(300f, 72f), JoinRoom);

        lobbyStatusText = NewText(card, "", 22, TextAnchor.MiddleCenter, TextColor);
        lobbyStatusText.rectTransform.anchoredPosition = new Vector2(0f, -190f);
        lobbyStatusText.rectTransform.sizeDelta = new Vector2(900f, 80f);
        MakeButton(card, "關閉", new Vector2(0f, -300f), new Vector2(260f, 62f), CloseDialog);
    }

    void BuildBattlePanel()
    {
        battlePanel = BuildDialogBase("LanBattleMatch", new Vector2(1740f, 980f), out RectTransform card);
        timerText = NewText(card, "01:00", 42, TextAnchor.MiddleLeft, AccentColor);
        timerText.rectTransform.anchorMin = new Vector2(0f, 1f);
        timerText.rectTransform.anchorMax = new Vector2(0.25f, 1f);
        timerText.rectTransform.pivot = new Vector2(0f, 1f);
        timerText.rectTransform.anchoredPosition = new Vector2(60f, -28f);
        timerText.rectTransform.sizeDelta = new Vector2(340f, 70f);

        scoreText = NewText(card, "", 27, TextAnchor.MiddleCenter, TextColor);
        scoreText.supportRichText = false;
        scoreText.rectTransform.anchorMin = new Vector2(0.25f, 1f);
        scoreText.rectTransform.anchorMax = new Vector2(0.75f, 1f);
        scoreText.rectTransform.pivot = new Vector2(0.5f, 1f);
        scoreText.rectTransform.anchoredPosition = new Vector2(0f, -28f);
        scoreText.rectTransform.sizeDelta = new Vector2(700f, 70f);

        battleStatusText = NewText(card, "", 22, TextAnchor.MiddleRight, AccentColor);
        battleStatusText.rectTransform.anchorMin = new Vector2(0.75f, 1f);
        battleStatusText.rectTransform.anchorMax = new Vector2(1f, 1f);
        battleStatusText.rectTransform.pivot = new Vector2(1f, 1f);
        battleStatusText.rectTransform.anchoredPosition = new Vector2(-60f, -28f);
        battleStatusText.rectTransform.sizeDelta = new Vector2(360f, 70f);

        RectTransform imageArea = NewRect("QuestionArea", card);
        imageArea.anchorMin = new Vector2(0.06f, 0.24f);
        imageArea.anchorMax = new Vector2(0.94f, 0.85f);
        imageArea.offsetMin = Vector2.zero;
        imageArea.offsetMax = Vector2.zero;
        Image imageBackground = imageArea.gameObject.AddComponent<Image>();
        imageBackground.color = new Color32(248, 246, 239, 255);
        imageBackground.raycastTarget = false;
        RectTransform rawRect = NewRect("QuestionImage", imageArea);
        rawRect.anchorMin = rawRect.anchorMax = rawRect.pivot = new Vector2(0.5f, 0.5f);
        questionImage = rawRect.gameObject.AddComponent<RawImage>();
        questionImage.raycastTarget = false;

        answerButtons = new Button[4];
        string[] answers = { "A", "B", "C", "D" };
        float[] xPositions = { -660f, -220f, 220f, 660f };
        for (int i = 0; i < answers.Length; i++)
        {
            char answer = answers[i][0];
            answerButtons[i] = MakeButton(card, "選擇 " + answer, new Vector2(xPositions[i], -390f), new Vector2(360f, 78f),
                () => SubmitAnswer(answer));
        }
        resultText = NewText(card, "", 25, TextAnchor.MiddleCenter, AccentColor);
        resultText.supportRichText = false;
        resultText.rectTransform.anchorMin = new Vector2(0.04f, 0.13f);
        resultText.rectTransform.anchorMax = new Vector2(0.96f, 0.23f);
        resultText.rectTransform.offsetMin = resultText.rectTransform.offsetMax = Vector2.zero;
        MakeButton(card, "離開對戰", new Vector2(0f, -465f), new Vector2(250f, 54f), CloseDialog);
    }

    GameObject BuildDialogBase(string name, Vector2 size, out RectTransform card)
    {
        GameObject overlay = new GameObject(name, typeof(RectTransform), typeof(Image));
        overlay.transform.SetParent(canvasObject.transform, false);
        RectTransform overlayRect = overlay.GetComponent<RectTransform>();
        Stretch(overlayRect);
        overlay.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.72f);
        var cardRect = NewRect(name + "Card", overlay.transform);
        Place(cardRect, new Vector2(0.5f, 0.5f), Vector2.zero, size);
        Image cardImage = cardRect.gameObject.AddComponent<Image>();
        cardImage.color = PanelColor;
        Outline outline = cardRect.gameObject.AddComponent<Outline>();
        outline.effectColor = AccentColor;
        outline.effectDistance = new Vector2(4f, -4f);
        card = cardRect;
        return overlay;
    }

    InputField NewInput(Transform parent, string name, string placeholderText, Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent);
        Place(rect, new Vector2(0.5f, 0.5f), position, size);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = new Color32(241, 231, 211, 255);
        InputField input = rect.gameObject.AddComponent<InputField>();
        Text text = NewText(rect, "", 26, TextAnchor.MiddleLeft, new Color32(57, 40, 29, 255));
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(16f, 4f);
        text.rectTransform.offsetMax = new Vector2(-16f, -4f);
        text.supportRichText = false;
        Text placeholder = NewText(rect, placeholderText, 23, TextAnchor.MiddleLeft, new Color32(128, 111, 91, 255));
        Stretch(placeholder.rectTransform);
        placeholder.rectTransform.offsetMin = new Vector2(16f, 4f);
        placeholder.rectTransform.offsetMax = new Vector2(-16f, -4f);
        placeholder.supportRichText = false;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.targetGraphic = background;
        input.lineType = InputField.LineType.SingleLine;
        input.characterLimit = 40;
        return input;
    }

    Button MakeButton(Transform parent, string label, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        RectTransform rect = NewRect(label, parent);
        Place(rect, new Vector2(0.5f, 0.5f), position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = new Color32(114, 70, 43, 255);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        Outline outline = rect.gameObject.AddComponent<Outline>();
        outline.effectColor = AccentColor;
        outline.effectDistance = new Vector2(2f, -2f);
        Text text = NewText(rect, label, 24, TextAnchor.MiddleCenter, TextColor);
        Stretch(text.rectTransform);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        return button;
    }

    Text NewText(Transform parent, string value, int size, TextAnchor alignment, Color color)
    {
        Text text = NewRect("Text", parent).gameObject.AddComponent<Text>();
        text.font = retroPixelTypography.LoadFont();
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    void OpenLobby()
    {
        string nickname = PlayerNickname.Current;
        lobbyNickname.text = string.IsNullOrEmpty(nickname) ? "尚未設定暱稱" : "玩家暱稱　" + nickname;
        if (LanBattleTransport.IsRunning)
        {
            lobbyPanel.SetActive(true);
            lobbyStatusText.text = "目前已有房間連線，請關閉後再建立新房間。";
            return;
        }
        addressInput.text = "";
        hostAddressText.text = "同一個 Wi-Fi 的玩家可輸入本機 IP 加入";
        lobbyStatusText.text = "建立房間，或輸入房主 IP 加入。";
        lobbyPanel.SetActive(true);
        battlePanel.SetActive(false);
    }

    string RequireNickname()
    {
        string name = PlayerNickname.Current;
        if (!string.IsNullOrEmpty(name)) return name;
        lobbyStatusText.text = "請先回到開始畫面設定玩家暱稱。";
        return null;
    }

    void StartHosting()
    {
        string name = RequireNickname();
        if (name == null) return;
        randomSeed = Environment.TickCount ^ Guid.NewGuid().GetHashCode();
        host = true;
        localNickname = name;
        opponentNickname = "等待對手";
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        try
        {
            LanBattleTransport.StartHost(name, randomSeed, NetworkPort);
            hostAddressText.text = "房主 IP：" + LanBattleTransport.LocalAddress() + "　（請告訴同 Wi-Fi 的對手）";
            lobbyStatusText.text = "房間已建立，正在等待另一位玩家加入…";
        }
        catch (Exception e)
        {
            lobbyStatusText.text = "建立房間失敗：" + e.Message;
        }
    }

    void JoinRoom()
    {
        string name = RequireNickname();
        if (name == null) return;
        string address = (addressInput.text ?? "").Trim();
        IPAddress parsed;
        if (!IPAddress.TryParse(address, out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            lobbyStatusText.text = "請輸入有效的區網 IPv4 位址。";
            return;
        }
        host = false;
        localNickname = name;
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        try
        {
            LanBattleTransport.StartJoin(parsed.ToString(), name, NetworkPort);
            lobbyStatusText.text = "連線中，請稍候…";
        }
        catch (Exception e)
        {
            lobbyStatusText.text = "無法連線：" + e.Message;
        }
    }

    void ProcessNetworkMessages()
    {
        string message;
        while (LanBattleTransport.TryDequeue(out message))
        {
            string[] parts = message.Split('|');
            if (parts.Length == 0) continue;
            switch (parts[0])
            {
                case "CONNECTED":
                    if (parts.Length >= 2)
                    {
                        opponentNickname = parts[1];
                        int seed = parts.Length >= 3 && int.TryParse(parts[2], out int parsedSeed) ? parsedSeed : randomSeed;
                        BeginBattle(seed);
                    }
                    break;
                case "START":
                    if (parts.Length >= 3)
                    {
                        int seed;
                        if (!int.TryParse(parts[1], out seed)) seed = Environment.TickCount;
                        opponentNickname = PlayerNickname.Normalize(LanBattleTransport.Decode(parts[2]));
                        BeginBattle(seed);
                    }
                    break;
                case "SCORE":
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int score))
                    {
                        remoteScore = Mathf.Max(0, score);
                        RefreshScoreText();
                    }
                    break;
                case "REMOTE_DONE":
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int finalRemote)) remoteScore = Mathf.Max(0, finalRemote);
                    remoteFinished = true;
                    if (battleStatusText != null) battleStatusText.text = "對手已完成";
                    TryPublishHostResult();
                    break;
                case "RESULT":
                    if (parts.Length >= 3 && int.TryParse(parts[1], out int hostScore) && int.TryParse(parts[2], out int guestScore))
                    {
                        localScore = host ? hostScore : guestScore;
                        remoteScore = host ? guestScore : hostScore;
                        ShowResult();
                    }
                    break;
                case "ERROR":
                    string error = parts.Length > 1 ? LanBattleTransport.Decode(parts[1]) : "連線錯誤";
                    if (lobbyPanel.activeSelf) lobbyStatusText.text = "連線失敗：" + error;
                    if (battlePanel.activeSelf) battleStatusText.text = "連線中斷";
                    break;
                case "DISCONNECTED":
                    if (battleStatusText != null) battleStatusText.text = "對手已離線";
                    break;
            }
        }
    }

    void BeginBattle(int seed)
    {
        randomSeed = seed;
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        questionPool = LoadQuestionPool();
        if (questionPool.Count == 0)
        {
            battleStatusText.text = "題庫目前無法載入。";
            return;
        }
        questionRandom = new System.Random(seed);
        lobbyPanel.SetActive(false);
        battlePanel.SetActive(true);
        battlePlaying = true;
        endAt = Time.unscaledTime + MatchSeconds;
        resultText.text = "";
        battleStatusText.text = "答對題數多者獲勝";
        RefreshScoreText();
        LanBattleTransport.SendScore(0);
        LoadNextQuestion();
    }

    List<string> LoadQuestionPool()
    {
        TextAsset list = Resources.Load<TextAsset>("electronic");
        if (list == null) return new List<string>();
        var result = list.text.Split(new[] { '{' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        return result;
    }

    void LoadNextQuestion()
    {
        if (questionPool == null || questionPool.Count == 0) return;
        for (int i = 0; i < questionPool.Count; i++)
        {
            string id = questionPool[questionRandom.Next(questionPool.Count)];
            Texture2D texture = Resources.Load<Texture2D>("electronic/" + id);
            if (texture == null) continue;
            questionImage.texture = texture;
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(questionImage, texture, 1.4f);
            resultText.text = "";
            return;
        }
        resultText.text = "找不到可用題目圖片。";
    }

    void SubmitAnswer(char answer)
    {
        if (!battlePlaying || localFinished || questionPool == null || questionPool.Count == 0) return;
        if (Time.unscaledTime >= endAt)
        {
            FinishBattle();
            return;
        }
        string current = questionImage.texture != null ? questionImage.texture.name : "";
        bool correct = current.Length > 0 && char.ToUpperInvariant(current[current.Length - 1]) == answer;
        if (correct) localScore++;
        resultText.text = correct ? "答對！" : "答錯";
        RefreshScoreText();
        LanBattleTransport.SendScore(localScore);
        LoadNextQuestion();
    }

    void UpdateBattleClock()
    {
        float remain = Mathf.Max(0f, endAt - Time.unscaledTime);
        int seconds = Mathf.CeilToInt(remain);
        timerText.text = (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        if (remain <= 0f) FinishBattle();
    }

    void FinishBattle()
    {
        if (localFinished) return;
        battlePlaying = false;
        localFinished = true;
        LanBattleTransport.SendDone(localScore);
        if (host)
        {
            battleStatusText.text = "等待對手完成…";
            TryPublishHostResult();
        }
        else
        {
            battleStatusText.text = "等待房主結算…";
        }
    }

    void TryPublishHostResult()
    {
        if (!host || !localFinished || !remoteFinished || resultShown) return;
        resultShown = true;
        LanBattleTransport.SendResult(localScore, remoteScore);
        ShowResult();
    }

    void ShowResult()
    {
        battlePlaying = false;
        localFinished = true;
        resultShown = true;
        string outcome = localScore > remoteScore ? "你獲勝！"
            : localScore < remoteScore ? "對手獲勝。" : "平手。";
        resultText.text = outcome + "　" + localNickname + " " + localScore + " 題　／　" + opponentNickname + " " + remoteScore + " 題";
        battleStatusText.text = "對戰結束";
        timerText.text = "00:00";
        RefreshScoreText();
    }

    void RefreshScoreText()
    {
        if (scoreText == null) return;
        scoreText.text = localNickname + "　" + localScore + " 題　　—　　" + opponentNickname + "　" + remoteScore + " 題";
    }

    void CloseDialog()
    {
        if (LanBattleTransport.IsRunning) LanBattleTransport.SendQuit();
        LanBattleTransport.Stop();
        battlePlaying = false;
        lobbyPanel.SetActive(false);
        battlePanel.SetActive(false);
        if (SceneManager.GetActiveScene().name == HomeScene)
        {
            if (statueButtonObject != null) statueButtonObject.SetActive(false);
            if (statueHintObject != null) statueHintObject.SetActive(false);
        }
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    static class LanBattleTransport
    {
        static readonly object sync = new object();
        static readonly object queueSync = new object();
        static readonly Queue<string> messages = new Queue<string>();
        static TcpListener listener;
        static TcpClient client;
        static StreamReader reader;
        static StreamWriter writer;
        static Thread worker;
        static bool running;
        static bool hosting;
        static int session;
        static string hostName;
        static int seed;
        static int port;

        public static bool IsRunning { get { lock (sync) return running; } }

        public static void StartHost(string nickname, int matchSeed, int listenPort)
        {
            Stop();
            TcpListener newListener = new TcpListener(IPAddress.Any, listenPort);
            newListener.Start(1);
            int token;
            lock (sync)
            {
                session++;
                token = session;
                listener = newListener;
                hosting = true;
                hostName = nickname;
                seed = matchSeed;
                port = listenPort;
                running = true;
                worker = new Thread(() => HostLoop(newListener, token));
                worker.IsBackground = true;
                worker.Start();
            }
        }

        public static void StartJoin(string address, string nickname, int listenPort)
        {
            Stop();
            TcpClient newClient = new TcpClient();
            int token;
            lock (sync)
            {
                session++;
                token = session;
                client = newClient;
                hosting = false;
                port = listenPort;
                running = true;
                worker = new Thread(() => JoinLoop(newClient, token, address, nickname));
                worker.IsBackground = true;
                worker.Start();
            }
        }

        public static bool TryDequeue(out string message)
        {
            lock (queueSync)
            {
                if (messages.Count > 0)
                {
                    message = messages.Dequeue();
                    return true;
                }
            }
            message = null;
            return false;
        }

        static void HostLoop(TcpListener activeListener, int token)
        {
            TcpClient accepted = null;
            try
            {
                accepted = activeListener.AcceptTcpClient();
                if (!IsCurrent(token)) { accepted.Close(); return; }
                SetupStreams(accepted);
                string joinLine = reader.ReadLine();
                string[] join = (joinLine ?? "").Split('|');
                if (join.Length < 2 || join[0] != "JOIN") throw new IOException("對手暱稱無法讀取");
                string opponent = Decode(join[1]);
                SendLine("START|" + seed + "|" + Encode(hostName));
                Enqueue("CONNECTED|" + PlayerNickname.Normalize(opponent) + "|" + seed);
                ReadLoop(token);
            }
            catch (Exception e)
            {
                if (IsCurrent(token)) Enqueue("ERROR|" + Encode(e.Message));
            }
            finally
            {
                if (accepted != null) accepted.Close();
                if (IsCurrent(token)) Enqueue("DISCONNECTED");
            }
        }

        static void JoinLoop(TcpClient newClient, int token, string address, string nickname)
        {
            try
            {
                newClient.Connect(address, port);
                if (!IsCurrent(token)) { newClient.Close(); return; }
                SetupStreams(newClient);
                SendLine("JOIN|" + Encode(nickname));
                string startLine = reader.ReadLine();
                string[] start = (startLine ?? "").Split('|');
                if (start.Length < 3 || start[0] != "START") throw new IOException("房主沒有回覆對戰資料");
                Enqueue("START|" + start[1] + "|" + start[2]);
                ReadLoop(token);
            }
            catch (Exception e)
            {
                if (IsCurrent(token)) Enqueue("ERROR|" + Encode(e.Message));
            }
            finally
            {
                newClient.Close();
                if (IsCurrent(token)) Enqueue("DISCONNECTED");
            }
        }

        static void SetupStreams(TcpClient connected)
        {
            NetworkStream stream = connected.GetStream();
            stream.ReadTimeout = Timeout.Infinite;
            StreamReader newReader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
            StreamWriter newWriter = new StreamWriter(stream, new UTF8Encoding(false), 1024, true);
            newWriter.AutoFlush = true;
            lock (sync)
            {
                client = connected;
                reader = newReader;
                writer = newWriter;
            }
        }

        static void ReadLoop(int token)
        {
            while (IsCurrent(token))
            {
                string line = reader.ReadLine();
                if (line == null) break;
                string[] parts = line.Split('|');
                if (parts.Length == 0) continue;
                if (parts[0] == "SCORE" && parts.Length >= 2) Enqueue(line);
                else if (parts[0] == "DONE" && parts.Length >= 2) Enqueue("REMOTE_DONE|" + parts[1]);
                else if (parts[0] == "RESULT" && parts.Length >= 3) Enqueue(line);
                else if (parts[0] == "QUIT") break;
            }
        }

        public static void SendScore(int value) => SendLine("SCORE|" + Mathf.Max(0, value));
        public static void SendDone(int value) => SendLine("DONE|" + Mathf.Max(0, value));
        public static void SendResult(int hostScore, int guestScore) => SendLine("RESULT|" + hostScore + "|" + guestScore);
        public static void SendQuit() => SendLine("QUIT");

        static void SendLine(string line)
        {
            try
            {
                lock (sync)
                {
                    if (!running || writer == null) return;
                    writer.WriteLine(line);
                    writer.Flush();
                }
            }
            catch (Exception e)
            {
                Enqueue("ERROR|" + Encode(e.Message));
            }
        }

        public static string LocalAddress()
        {
            try
            {
                NetworkInterface[] networks = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(network => network.OperationalStatus == OperationalStatus.Up)
                    .OrderByDescending(network => network.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                                   network.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                    .ToArray();
                foreach (NetworkInterface network in networks)
                {
                    foreach (UnicastIPAddressInformation address in network.GetIPProperties().UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.IsLoopback(address.Address) &&
                            !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                            return address.Address.ToString();
                }
            }
            catch { }
            try
            {
                foreach (IPAddress address in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address)) return address.ToString();
            }
            catch { }
            return "無法取得 IP";
        }

        static void Enqueue(string message)
        {
            lock (queueSync) messages.Enqueue(message);
        }

        static bool IsCurrent(int token)
        {
            lock (sync) return running && token == session;
        }

        public static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));

        public static string Decode(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value ?? "")); }
            catch { return ""; }
        }

        public static void Stop()
        {
            lock (sync)
            {
                session++;
                running = false;
                if (listener != null)
                {
                    try { listener.Stop(); } catch { }
                    listener = null;
                }
                if (writer != null)
                {
                    try { writer.Dispose(); } catch { }
                    writer = null;
                }
                if (client != null)
                {
                    try { client.Close(); } catch { }
                    client = null;
                }
                reader = null;
                worker = null;
                hosting = false;
            }
            lock (queueSync) messages.Clear();
        }
    }
}
