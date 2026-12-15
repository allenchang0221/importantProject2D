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
    const int DefaultMatchSeconds = 60;
    const int NetworkPort = 45831;
    const int MinimumStakeAmount = 100;
    const int MaximumStakeAmount = 500;
    const float InteractionDistance = 2.6f;

    static LanBattleMode instance;
    static readonly Color PanelColor = new Color32(56, 37, 25, 250);
    static readonly Color AccentColor = new Color32(224, 166, 84, 255);
    static readonly Color TextColor = new Color32(255, 238, 203, 255);

    Transform battleStatue;
    Transform wagerStatue;
    Transform player;
    Camera sceneCamera;
    GameObject canvasObject;
    RectTransform canvasRect;
    GameObject statueButtonObject;
    RectTransform statueButtonRect;
    GameObject statueHintObject;
    RectTransform statueHintRect;
    GameObject wagerStatueButtonObject;
    RectTransform wagerStatueButtonRect;
    GameObject wagerStatueHintObject;
    RectTransform wagerStatueHintRect;
    GameObject lobbyPanel;
    GameObject battlePanel;
    Text lobbyNickname;
    Text lobbyTitle;
    Text lobbySelection;
    InputField matchMinutesInput;
    Text wagerAmountLabel;
    InputField wagerAmountInput;
    Button createRoomButton;
    Button joinRoomButton;
    RectTransform subjectContent;
    ScrollRect subjectScroll;
    readonly List<Toggle> subjectToggles = new List<Toggle>();
    readonly List<string> subjectToggleKeys = new List<string>();
    readonly List<string> subjectOptionKeys = new List<string>();
    readonly HashSet<string> hostSubjectKeys = new HashSet<string>();
    bool updatingSubjectToggles;
    InputField addressInput;
    Text hostAddressText;
    Text lobbyStatusText;
    Text timerText;
    Text scoreText;
    Text battleStatusText;
    Text resultText;
    Button submitAnswerButton;
    Image[] answerButtonBackgrounds;
    RawImage questionImage;
    TMPro.TextMeshProUGUI questionBody;
    RawImage questionFigure;
    Text questionFigureStatus;
    Text[] answerOptionLetters;
    Text[] answerOptionLabels;
    RawImage[] answerOptionImages;
    char currentAnswer;
    char selectedAnswer;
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
    bool localStakePaid;
    bool localStakeReady;
    bool remoteStakeReady;
    bool matchStarted;
    bool wagerSettled;
    bool wageredMatch;
    int stakeAmount = MaximumStakeAmount;
    int matchDurationSeconds = DefaultMatchSeconds;
    string roomSubjectSummary = "全部科目";
    string currentQuestionName;
    bool currentQuestionRecorded;

    [Serializable]
    sealed class RoomSettings
    {
        public int durationSeconds;
        public int stakeAmount;
        public string subjectSummary;
        public string[] questionIds;
        public QuestionBank.Question[] customQuestions;
    }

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
        wagerStatue = null;
        player = null;
        bool inHome = scene.name == HomeScene;
        if (canvasObject != null) canvasObject.SetActive(inHome || IsBlockingPlayer);
        if (!inHome) return;

        GameObject source = GameObject.Find(AdviceStatueName);
        GameObject playerObject = GameObject.Find("player");
        GameObject wagerSource = GameObject.Find("Courtyard Statue");
        if (source == null || playerObject == null) return;
        // 左上石像與左下石像的底座對齊。
        Vector3 statueBase = source.transform.position;
        statueBase.y = 3.85f;
        battleStatue = Instantiate(source, statueBase, source.transform.rotation).transform;
        battleStatue.name = StatueName;
        // 讓石像顯示在後方的岩石與灌木前面。
        SpriteRenderer statueSprite = battleStatue.GetComponent<SpriteRenderer>();
        if (statueSprite != null) statueSprite.sortingOrder++;
        player = playerObject.transform;
        wagerStatue = wagerSource != null ? wagerSource.transform : null;
        sceneCamera = Camera.main;
        if (statueButtonObject != null) statueButtonObject.SetActive(false);
        if (statueHintObject != null) statueHintObject.SetActive(false);
        if (wagerStatueButtonObject != null) wagerStatueButtonObject.SetActive(false);
        if (wagerStatueHintObject != null) wagerStatueHintObject.SetActive(false);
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
        BuildStatuePrompt("LanBattleStatue", "區域網路對戰", OpenLobby,
            out statueButtonRect, out statueButtonObject, out statueHintRect, out statueHintObject);
        BuildStatuePrompt("WagerStatue", "區域網路下注對戰｜100–500", OpenWagerLobby,
            out wagerStatueButtonRect, out wagerStatueButtonObject, out wagerStatueHintRect, out wagerStatueHintObject);
    }

    void BuildStatuePrompt(string prefix, string label, UnityEngine.Events.UnityAction action,
        out RectTransform buttonRect, out GameObject buttonObject,
        out RectTransform hintRect, out GameObject hintObject)
    {
        buttonRect = NewRect(prefix + "Button", canvasObject.transform);
        Place(buttonRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420f, 78f));
        Image buttonImage = buttonRect.gameObject.AddComponent<Image>();
        buttonImage.color = PanelColor;
        Button button = buttonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        button.onClick.AddListener(action);
        Outline buttonOutline = buttonRect.gameObject.AddComponent<Outline>();
        buttonOutline.effectColor = AccentColor;
        buttonOutline.effectDistance = new Vector2(3f, -3f);
        Text buttonText = NewText(buttonRect, label, 27, TextAnchor.MiddleCenter, TextColor);
        Stretch(buttonText.rectTransform);
        buttonObject = buttonRect.gameObject;

        hintRect = NewRect(prefix + "Hint", canvasObject.transform);
        Place(hintRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(110f, 42f));
        Image hintImage = hintRect.gameObject.AddComponent<Image>();
        hintImage.color = PanelColor;
        hintImage.raycastTarget = false;
        Outline hintOutline = hintRect.gameObject.AddComponent<Outline>();
        hintOutline.effectColor = AccentColor;
        hintOutline.effectDistance = new Vector2(3f, -3f);
        Text hintText = NewText(hintRect, "...", 24, TextAnchor.MiddleCenter, AccentColor);
        Stretch(hintText.rectTransform);
        hintObject = hintRect.gameObject;
    }

    void UpdateStatuePrompt()
    {
        UpdateStatuePrompt(battleStatue, statueButtonRect, statueButtonObject, statueHintRect, statueHintObject);
        UpdateStatuePrompt(wagerStatue, wagerStatueButtonRect, wagerStatueButtonObject, wagerStatueHintRect, wagerStatueHintObject);
    }

    void UpdateStatuePrompt(Transform statue, RectTransform buttonRect, GameObject buttonObject,
        RectTransform hintRect, GameObject hintObject)
    {
        if (buttonObject == null || hintObject == null) return;
        if (statue == null || player == null || lobbyPanel.activeSelf || battlePanel.activeSelf)
        {
            buttonObject.SetActive(false);
            hintObject.SetActive(false);
            return;
        }
        if (sceneCamera == null) sceneCamera = Camera.main;
        if (sceneCamera == null)
        {
            buttonObject.SetActive(false);
            hintObject.SetActive(false);
            return;
        }

        bool near = Vector2.Distance(player.position, statue.position) <= InteractionDistance;
        Renderer statueRenderer = statue.GetComponentInChildren<Renderer>();
        Vector3 worldPoint = statueRenderer != null
            ? new Vector3(statueRenderer.bounds.center.x, statueRenderer.bounds.max.y + 0.4f, statue.position.z)
            : statue.position + Vector3.up * 1.8f;
        Vector3 screenPoint = sceneCamera.WorldToScreenPoint(worldPoint);
        Vector3 viewport = sceneCamera.WorldToViewportPoint(worldPoint);
        bool onScreen = screenPoint.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        bool showButton = onScreen && near;
        bool showHint = onScreen && !near;
        buttonObject.SetActive(showButton);
        hintObject.SetActive(showHint);
        if (!onScreen) return;

        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPoint, null, out local)) return;
        Rect bounds = canvasRect.rect;
        RectTransform prompt = showButton ? buttonRect : hintRect;
        float halfWidth = prompt.rect.width * 0.5f;
        float halfHeight = prompt.rect.height * 0.5f;
        local.y += halfHeight + 14f;
        local.x = Mathf.Clamp(local.x, bounds.xMin + halfWidth + 8f, bounds.xMax - halfWidth - 8f);
        local.y = Mathf.Clamp(local.y, bounds.yMin + halfHeight + 8f, bounds.yMax - halfHeight - 8f);
        prompt.anchoredPosition = local;
    }

    void BuildLobbyPanel()
    {
        lobbyPanel = BuildDialogBase("LanBattleLobby", new Vector2(1160f, 930f), out RectTransform card);
        lobbyTitle = NewText(card, "區域網路對戰", 42, TextAnchor.MiddleCenter, TextColor);
        lobbyTitle.rectTransform.anchoredPosition = new Vector2(0f, 400f);

        lobbyNickname = NewText(card, "", 30, TextAnchor.MiddleCenter, AccentColor);
        lobbyNickname.supportRichText = false;
        lobbyNickname.rectTransform.anchoredPosition = new Vector2(0f, 340f);
        lobbyNickname.rectTransform.sizeDelta = new Vector2(900f, 68f);
        lobbySelection = NewText(card, "", 25, TextAnchor.MiddleCenter, TextColor);
        lobbySelection.supportRichText = false;
        lobbySelection.horizontalOverflow = HorizontalWrapMode.Wrap;
        lobbySelection.verticalOverflow = VerticalWrapMode.Truncate;
        lobbySelection.resizeTextForBestFit = true;
        lobbySelection.resizeTextMinSize = 17;
        lobbySelection.resizeTextMaxSize = 25;
        lobbySelection.rectTransform.anchoredPosition = new Vector2(0f, 278f);
        lobbySelection.rectTransform.sizeDelta = new Vector2(1000f, 52f);

        BuildSubjectSelector(card);

        wagerAmountLabel = NewText(card, "每人下注金額（100–500）", 20, TextAnchor.MiddleRight, TextColor);
        wagerAmountLabel.rectTransform.anchoredPosition = new Vector2(-420f, -82f);
        wagerAmountLabel.rectTransform.sizeDelta = new Vector2(240f, 60f);
        wagerAmountInput = NewInput(card, "WagerAmount", "100–500", new Vector2(-250f, -82f), new Vector2(100f, 60f));
        wagerAmountInput.contentType = InputField.ContentType.IntegerNumber;
        wagerAmountInput.characterLimit = 3;
        wagerAmountInput.text = MaximumStakeAmount.ToString();

        Text matchTimeLabel = NewText(card, "房主設定比賽時間（分鐘，1–60）", 24, TextAnchor.MiddleRight, TextColor);
        matchTimeLabel.rectTransform.anchoredPosition = new Vector2(75f, -82f);
        matchTimeLabel.rectTransform.sizeDelta = new Vector2(540f, 60f);
        matchMinutesInput = NewInput(card, "MatchMinutes", "1", new Vector2(395f, -82f), new Vector2(120f, 60f));
        matchMinutesInput.contentType = InputField.ContentType.IntegerNumber;
        matchMinutesInput.characterLimit = 2;
        matchMinutesInput.text = "1";

        createRoomButton = MakeButton(card, "建立房間", new Vector2(0f, -165f), new Vector2(430f, 68f), StartHosting);
        hostAddressText = NewText(card, "同一個 Wi-Fi 的玩家可輸入本機 IP 加入", 22, TextAnchor.MiddleCenter, AccentColor);
        hostAddressText.rectTransform.anchoredPosition = new Vector2(0f, -222f);
        hostAddressText.rectTransform.sizeDelta = new Vector2(920f, 54f);

        addressInput = NewInput(card, "AddressInput", "輸入房主 IP，例如 192.168.1.10", new Vector2(-195f, -300f), new Vector2(500f, 64f));
        joinRoomButton = MakeButton(card, "加入房間", new Vector2(310f, -300f), new Vector2(300f, 64f), JoinRoom);

        lobbyStatusText = NewText(card, "", 22, TextAnchor.MiddleCenter, TextColor);
        lobbyStatusText.rectTransform.anchoredPosition = new Vector2(0f, -374f);
        lobbyStatusText.rectTransform.sizeDelta = new Vector2(1000f, 58f);
        MakeButton(card, "關閉", new Vector2(0f, -432f), new Vector2(260f, 56f), CloseDialog);
    }

    void BuildSubjectSelector(Transform card)
    {
        Text hint = NewText(card, "房主選擇科目；加入者會使用相同題庫", 22, TextAnchor.MiddleLeft, AccentColor);
        hint.rectTransform.anchoredPosition = new Vector2(-440f, 240f);
        hint.rectTransform.sizeDelta = new Vector2(900f, 42f);

        RectTransform viewport = NewRect("SubjectViewport", card);
        Place(viewport, new Vector2(0.5f, 0.5f), new Vector2(0f, 98f), new Vector2(1040f, 250f));
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = new Color(0f, 0f, 0f, 0.01f);
        viewport.gameObject.AddComponent<RectMask2D>();
        subjectScroll = viewport.gameObject.AddComponent<ScrollRect>();
        subjectScroll.viewport = viewport;
        subjectScroll.horizontal = false;
        subjectScroll.vertical = true;
        subjectScroll.movementType = ScrollRect.MovementType.Clamped;
        subjectScroll.scrollSensitivity = 40f;

        subjectContent = NewRect("SubjectChoices", viewport);
        subjectContent.anchorMin = new Vector2(0f, 1f);
        subjectContent.anchorMax = new Vector2(1f, 1f);
        subjectContent.pivot = new Vector2(0.5f, 1f);
        subjectContent.offsetMin = subjectContent.offsetMax = Vector2.zero;
        GridLayoutGroup grid = subjectContent.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(330f, 52f);
        grid.spacing = new Vector2(12f, 8f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 3;
        grid.padding = new RectOffset(6, 6, 6, 6);
        ContentSizeFitter fitter = subjectContent.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        subjectScroll.content = subjectContent;
        RefreshSubjectChoices();
    }

    void RefreshSubjectChoices()
    {
        if (subjectContent == null) return;
        foreach (Transform child in subjectContent) Destroy(child.gameObject);
        subjectToggles.Clear();
        subjectToggleKeys.Clear();
        subjectOptionKeys.Clear();

        List<homeSubjectSelector.QuestionSubjectOption> options = homeSubjectSelector.GetQuestionSubjectOptions();
        if (options.All(option => option.key != homeSubjectSelector.AllSubjectsKey))
            options.Insert(0, new homeSubjectSelector.QuestionSubjectOption
            {
                key = homeSubjectSelector.AllSubjectsKey,
                label = homeSubjectSelector.AllSubjectsKey,
                count = 0
            });
        subjectOptionKeys.AddRange(options.Select(option => option.key));
        if (hostSubjectKeys.Count == 0 || hostSubjectKeys.All(key => !subjectOptionKeys.Contains(key)))
        {
            hostSubjectKeys.Clear();
            hostSubjectKeys.Add(homeSubjectSelector.AllSubjectsKey);
        }

        foreach (homeSubjectSelector.QuestionSubjectOption option in options)
        {
            RectTransform row = NewRect("Subject_" + option.key, subjectContent);
            Image rowImage = row.gameObject.AddComponent<Image>();
            rowImage.color = new Color32(114, 70, 43, 255);
            Toggle toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = rowImage;

            RectTransform mark = NewRect("CheckMark", row);
            mark.anchorMin = mark.anchorMax = mark.pivot = new Vector2(0f, 0.5f);
            mark.anchoredPosition = new Vector2(24f, 0f);
            mark.sizeDelta = new Vector2(22f, 22f);
            Image markImage = mark.gameObject.AddComponent<Image>();
            markImage.color = AccentColor;
            toggle.graphic = markImage;

            Text label = NewText(row, option.label + "　(" + option.count + ")", 20, TextAnchor.MiddleLeft, TextColor);
            label.supportRichText = false;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 14;
            label.resizeTextMaxSize = 20;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(48f, 2f);
            label.rectTransform.offsetMax = new Vector2(-8f, -2f);

            string key = option.key;
            toggle.isOn = hostSubjectKeys.Contains(homeSubjectSelector.AllSubjectsKey) || hostSubjectKeys.Contains(key);
            toggle.onValueChanged.AddListener(value => OnHostSubjectToggled(key, value));
            subjectToggles.Add(toggle);
            subjectToggleKeys.Add(key);
        }
        UpdateLobbySelection();
        Canvas.ForceUpdateCanvases();
        if (subjectScroll != null) subjectScroll.verticalNormalizedPosition = 1f;
    }

    void OnHostSubjectToggled(string key, bool isOn)
    {
        if (updatingSubjectToggles) return;
        string allKey = homeSubjectSelector.AllSubjectsKey;
        if (key == allKey)
        {
            hostSubjectKeys.Clear();
            if (isOn) hostSubjectKeys.Add(allKey);
            else foreach (string option in subjectOptionKeys) if (option != allKey) hostSubjectKeys.Add(option);
        }
        else
        {
            if (hostSubjectKeys.Contains(allKey))
            {
                hostSubjectKeys.Clear();
                foreach (string option in subjectOptionKeys) if (option != allKey) hostSubjectKeys.Add(option);
            }
            if (key == homeSubjectSelector.AllCustomBanksKey)
            {
                foreach (string option in subjectOptionKeys)
                    if (homeSubjectSelector.IsCustomQuestionBankKey(option)) hostSubjectKeys.Remove(option);
            }
            else if (homeSubjectSelector.IsCustomQuestionBankKey(key))
            {
                hostSubjectKeys.Remove(homeSubjectSelector.AllCustomBanksKey);
            }
            if (isOn) hostSubjectKeys.Add(key);
            else hostSubjectKeys.Remove(key);
            List<string> customBankKeys = subjectOptionKeys.Where(homeSubjectSelector.IsCustomQuestionBankKey).ToList();
            if (customBankKeys.Count > 0 && customBankKeys.All(hostSubjectKeys.Contains))
            {
                foreach (string option in customBankKeys) hostSubjectKeys.Remove(option);
                hostSubjectKeys.Add(homeSubjectSelector.AllCustomBanksKey);
            }
            if (hostSubjectKeys.Count == 0) hostSubjectKeys.Add(allKey);
            else if (subjectOptionKeys.Where(option => option != allKey).All(hostSubjectKeys.Contains))
            {
                hostSubjectKeys.Clear();
                hostSubjectKeys.Add(allKey);
            }
        }
        updatingSubjectToggles = true;
        for (int i = 0; i < subjectToggles.Count; i++)
        {
            string option = subjectToggleKeys[i];
            bool selected = hostSubjectKeys.Contains(allKey) || hostSubjectKeys.Contains(option);
            if (subjectToggles[i].isOn != selected) subjectToggles[i].isOn = selected;
        }
        updatingSubjectToggles = false;
        UpdateLobbySelection();
    }

    void UpdateLobbySelection()
    {
        if (lobbySelection == null) return;
        string summary = hostSubjectKeys.Contains(homeSubjectSelector.AllSubjectsKey)
            ? "全部科目"
            : string.Join("、", hostSubjectKeys.Select(homeSubjectSelector.QuestionSubjectLabel).ToArray());
        int count = 0;
        try { count = homeSubjectSelector.QuestionIdsForSubjects(hostSubjectKeys).Count; }
        catch (Exception e) { Debug.LogWarning("讀取房間題庫失敗：" + e.Message); }
        lobbySelection.text = $"房主題目範圍　{summary}（{count} 題）";
    }

    string SelectedSubjectSummary()
    {
        if (hostSubjectKeys.Contains(homeSubjectSelector.AllSubjectsKey)) return "全部科目";
        return string.Join("、", hostSubjectKeys.Select(homeSubjectSelector.QuestionSubjectLabel).ToArray());
    }

    void SetLobbySettingsInteractable(bool interactable)
    {
        if (matchMinutesInput != null) matchMinutesInput.interactable = interactable;
        if (wagerAmountInput != null) wagerAmountInput.interactable = interactable;
        foreach (Toggle toggle in subjectToggles) if (toggle != null) toggle.interactable = interactable;
        if (addressInput != null) addressInput.interactable = interactable;
        if (createRoomButton != null) createRoomButton.interactable = interactable;
        if (joinRoomButton != null) joinRoomButton.interactable = interactable;
    }

    static bool IsPlayableQuestion(string id)
    {
        QuestionBank.Question data = QuestionBank.Get(id);
        char answer = AnswerFor(id, data);
        if (answer < 'A' || answer > 'D') return false;
        if (!string.IsNullOrWhiteSpace(data?.stem)) return true;
        return Resources.Load<Texture2D>("electronic/" + id) != null;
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
        imageArea.anchorMin = new Vector2(0.04f, 0.20f);
        imageArea.anchorMax = new Vector2(0.50f, 0.85f);
        imageArea.offsetMin = Vector2.zero;
        imageArea.offsetMax = Vector2.zero;
        Image imageBackground = imageArea.gameObject.AddComponent<Image>();
        imageBackground.color = new Color32(248, 246, 239, 255);
        imageBackground.raycastTarget = false;
        RectTransform rawRect = NewRect("QuestionImage", imageArea);
        rawRect.anchorMin = Vector2.zero;
        rawRect.anchorMax = Vector2.one;
        rawRect.offsetMin = new Vector2(24f, 24f);
        rawRect.offsetMax = new Vector2(-24f, -24f);
        questionImage = rawRect.gameObject.AddComponent<RawImage>();
        questionImage.raycastTarget = false;
        questionBody = NewRect("QuestionText", imageArea).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        questionBody.color = new Color32(48, 32, 23, 255);
        questionBody.alignment = TMPro.TextAlignmentOptions.TopLeft;
        questionBody.enableAutoSizing = true;
        questionBody.fontSizeMin = 22f;
        questionBody.fontSizeMax = 34f;
        questionBody.enableWordWrapping = true;
        questionBody.raycastTarget = false;

        RectTransform figureRect = NewRect("QuestionFigure", imageArea);
        figureRect.anchorMin = new Vector2(0.05f, 0.04f);
        figureRect.anchorMax = new Vector2(0.95f, 0.47f);
        figureRect.offsetMin = figureRect.offsetMax = Vector2.zero;
        questionFigure = figureRect.gameObject.AddComponent<RawImage>();
        questionFigure.raycastTarget = false;
        questionFigure.gameObject.SetActive(false);
        questionFigureStatus = NewText(figureRect, "", 20, TextAnchor.MiddleCenter, new Color32(48, 32, 23, 255));
        Stretch(questionFigureStatus.rectTransform);
        questionFigureStatus.gameObject.SetActive(false);

        answerButtons = new Button[4];
        answerButtonBackgrounds = new Image[4];
        answerOptionLetters = new Text[4];
        answerOptionLabels = new Text[4];
        answerOptionImages = new RawImage[4];
        float[] yPositions = { 255f, 100f, -55f, -210f };
        for (int i = 0; i < 4; i++)
        {
            char answer = (char)('A' + i);
            answerButtons[i] = MakeAnswerButton(card, answer, i, new Vector2(440f, yPositions[i]), new Vector2(770f, 132f),
                () => SelectAnswer(answer));
        }
        submitAnswerButton = MakeButton(card, "送出答案", new Vector2(440f, -365f), new Vector2(770f, 64f), SubmitSelectedAnswer);
        submitAnswerButton.interactable = false;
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

    Button MakeAnswerButton(Transform parent, char answer, int index, Vector2 position, Vector2 size,
        UnityEngine.Events.UnityAction action)
    {
        RectTransform rect = NewRect("Answer" + answer, parent);
        Place(rect, new Vector2(0.5f, 0.5f), position, size);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = new Color32(77, 51, 31, 255);
        answerButtonBackgrounds[index] = background;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(action);
        Outline outline = rect.gameObject.AddComponent<Outline>();
        outline.effectColor = AccentColor;
        outline.effectDistance = new Vector2(3f, -3f);

        answerOptionLetters[index] = NewText(rect, answer.ToString(), 34, TextAnchor.MiddleCenter, TextColor);
        Place(answerOptionLetters[index].rectTransform, new Vector2(0f, 0.5f), new Vector2(54f, 0f), new Vector2(72f, 92f));

        answerOptionLabels[index] = NewText(rect, "", 26, TextAnchor.MiddleLeft, TextColor);
        answerOptionLabels[index].supportRichText = true;
        answerOptionLabels[index].horizontalOverflow = HorizontalWrapMode.Wrap;
        answerOptionLabels[index].verticalOverflow = VerticalWrapMode.Truncate;
        answerOptionLabels[index].resizeTextForBestFit = true;
        answerOptionLabels[index].resizeTextMinSize = 17;
        answerOptionLabels[index].resizeTextMaxSize = 26;
        answerOptionLabels[index].rectTransform.anchorMin = Vector2.zero;
        answerOptionLabels[index].rectTransform.anchorMax = Vector2.one;
        answerOptionLabels[index].rectTransform.offsetMin = new Vector2(132f, 8f);
        answerOptionLabels[index].rectTransform.offsetMax = new Vector2(-22f, -8f);

        RectTransform imageRect = NewRect("OptionImage", rect);
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = new Vector2(132f, 10f);
        imageRect.offsetMax = new Vector2(-22f, -10f);
        answerOptionImages[index] = imageRect.gameObject.AddComponent<RawImage>();
        answerOptionImages[index].raycastTarget = false;
        answerOptionImages[index].gameObject.SetActive(false);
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

    void OpenLobby() => OpenLobby(false);

    void OpenWagerLobby() => OpenLobby(true);

    void OpenLobby(bool useWager)
    {
        wageredMatch = useWager;
        ResetWager();
        wagerAmountLabel.gameObject.SetActive(wageredMatch);
        wagerAmountInput.gameObject.SetActive(wageredMatch);
        lobbyTitle.text = wageredMatch ? "區域網路下注對戰" : "區域網路對戰";
        string nickname = PlayerNickname.Current;
        lobbyNickname.text = string.IsNullOrEmpty(nickname) ? "尚未設定暱稱" : "玩家暱稱　" + nickname;
        if (LanBattleTransport.IsRunning)
        {
            lobbyPanel.SetActive(true);
            lobbyStatusText.text = "目前已有房間連線，請關閉後再建立新房間。";
            return;
        }
        RefreshSubjectChoices();
        addressInput.text = "";
        hostAddressText.text = "同一個 Wi-Fi 的玩家可輸入本機 IP 加入";
        if (!wageredMatch)
            lobbyStatusText.text = "房主會設定科目與時間，加入者依房主題庫作答。";
        else if (!TryReadStakeAmount(out stakeAmount))
            lobbyStatusText.text = "下注金額請輸入 100 到 500 的整數。";
        else
            lobbyStatusText.text = CoinsCanEnter()
                ? $"雙方各押注 {stakeAmount:N0} 金幣，勝者取得全部 {stakeAmount * 2:N0} 金幣，平手退還押金。"
                : $"金幣不足。下注對戰需先準備 {stakeAmount:N0} 金幣。";
        matchMinutesInput.text = Mathf.Clamp(Mathf.CeilToInt(matchDurationSeconds / 60f), 1, 60).ToString();
        SetLobbySettingsInteractable(true);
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
        if (wageredMatch && !TryReadStakeAmount(out stakeAmount))
        {
            lobbyStatusText.text = "下注金額請輸入 100 到 500 的整數。";
            return;
        }
        if (!int.TryParse(matchMinutesInput.text, out int matchMinutes) || matchMinutes < 1 || matchMinutes > 60)
        {
            lobbyStatusText.text = "比賽時間請輸入 1 到 60 分鐘。";
            return;
        }
        matchDurationSeconds = matchMinutes * 60;
        try
        {
            questionPool = homeSubjectSelector.QuestionIdsForSubjects(hostSubjectKeys)
                .Where(IsPlayableQuestion).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
        }
        catch (Exception e)
        {
            lobbyStatusText.text = "讀取科目題庫失敗：" + e.Message;
            return;
        }
        if (questionPool.Count == 0)
        {
            lobbyStatusText.text = "這個科目目前沒有可作答題目，請重新選擇。";
            return;
        }
        if (!CoinsCanEnter())
        {
            lobbyStatusText.text = $"金幣不足，下注對戰需要 {stakeAmount:N0} 金幣。";
            return;
        }
        string name = RequireNickname();
        if (name == null) return;
        ResetWager();
        randomSeed = Environment.TickCount ^ Guid.NewGuid().GetHashCode();
        host = true;
        localNickname = name;
        opponentNickname = "等待對手";
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        var settings = new RoomSettings
        {
            durationSeconds = matchDurationSeconds,
            stakeAmount = wageredMatch ? stakeAmount : 0,
            subjectSummary = SelectedSubjectSummary(),
            questionIds = questionPool.ToArray(),
            customQuestions = questionPool
                .Where(id => id.StartsWith("custom_", StringComparison.OrdinalIgnoreCase))
                .Select(QuestionBank.Get).Where(question => question != null).ToArray()
        };
        roomSubjectSummary = settings.subjectSummary;
        string encodedSettings = LanBattleTransport.Encode(JsonUtility.ToJson(settings));
        try
        {
            LanBattleTransport.StartHost(name, randomSeed, NetworkPort, wageredMatch, encodedSettings);
            string address = LanBattleTransport.LocalAddress();
            hostAddressText.text = wageredMatch
                ? $"房主 IP：{address}　（每人押注 {stakeAmount:N0} 金幣；加入者請選相同金額）"
                : "房主 IP：" + address + "　（請告訴同 Wi-Fi 的對手）";
            lobbyStatusText.text = $"房間已建立：{matchMinutes} 分鐘、{roomSubjectSummary}，正在等待另一位玩家加入…";
            SetLobbySettingsInteractable(false);
        }
        catch (Exception e)
        {
            lobbyStatusText.text = "建立房間失敗：" + e.Message;
        }
    }

    void JoinRoom()
    {
        if (wageredMatch && !TryReadStakeAmount(out stakeAmount))
        {
            lobbyStatusText.text = "下注金額請輸入 100 到 500 的整數。";
            return;
        }
        if (!CoinsCanEnter())
        {
            lobbyStatusText.text = $"金幣不足，下注對戰需要 {stakeAmount:N0} 金幣。";
            return;
        }
        string name = RequireNickname();
        if (name == null) return;
        string address = (addressInput.text ?? "").Trim();
        IPAddress parsed;
        if (!IPAddress.TryParse(address, out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            lobbyStatusText.text = "請輸入有效的區網 IPv4 位址。";
            return;
        }
        ResetWager();
        host = false;
        localNickname = name;
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        try
        {
            LanBattleTransport.StartJoin(parsed.ToString(), name, NetworkPort, wageredMatch, wageredMatch ? stakeAmount : 0);
            lobbyStatusText.text = "連線中，請稍候…";
            SetLobbySettingsInteractable(false);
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
                        randomSeed = seed;
                        if (parts.Length < 4 || (parts[3] == "1") != wageredMatch)
                        {
                            AbortWager("雙方選擇的對戰模式不同，請重新連線。", true);
                            break;
                        }
                        if (wageredMatch &&
                            (parts.Length < 5 || !int.TryParse(parts[4], out int opponentStake) || opponentStake != stakeAmount))
                        {
                            AbortWager($"下注金額不一致：你選擇 {stakeAmount:N0} 金幣，對手選擇不同金額。請雙方設定相同金額後重新連線。", true);
                            break;
                        }
                        PrepareWageredBattle();
                    }
                    break;
                case "START":
                    if (parts.Length >= 5)
                    {
                        int seed;
                        if (!int.TryParse(parts[1], out seed)) seed = Environment.TickCount;
                        randomSeed = seed;
                        opponentNickname = PlayerNickname.Normalize(LanBattleTransport.Decode(parts[2]));
                        if (parts.Length < 4 || (parts[3] == "1") != wageredMatch)
                        {
                            AbortWager("雙方選擇的對戰模式不同，請重新連線。", true);
                            break;
                        }
                        RoomSettings settings = null;
                        try { settings = JsonUtility.FromJson<RoomSettings>(LanBattleTransport.Decode(parts[4])); }
                        catch (Exception e) { Debug.LogWarning("讀取房主對戰設定失敗：" + e.Message); }
                        if (settings == null || settings.durationSeconds < 60 || settings.durationSeconds > 3600 ||
                            settings.questionIds == null || settings.questionIds.Length == 0)
                        {
                            AbortWager("房主傳來的比賽設定無效，請重新連線。", true);
                            break;
                        }
                        if (wageredMatch)
                        {
                            if (settings.stakeAmount < MinimumStakeAmount || settings.stakeAmount > MaximumStakeAmount)
                            {
                                AbortWager("房主設定的下注金額無效，請確認雙方遊戲版本。", true);
                                break;
                            }
                            if (settings.stakeAmount != stakeAmount)
                            {
                                AbortWager($"下注金額不一致：你選擇 {stakeAmount:N0} 金幣，房主選擇 {settings.stakeAmount:N0} 金幣。請雙方設定相同金額後重新連線。", true);
                                break;
                            }
                            stakeAmount = settings.stakeAmount;
                        }
                        QuestionBank.SetLanQuestions(settings.customQuestions);
                        matchDurationSeconds = settings.durationSeconds;
                        roomSubjectSummary = string.IsNullOrWhiteSpace(settings.subjectSummary) ? "房主題庫" : settings.subjectSummary;
                        if (settings.questionIds.Any(id => string.IsNullOrWhiteSpace(id) || !IsPlayableQuestion(id)))
                        {
                            AbortWager("房主選的題庫在此版本沒有可作答題目，請確認雙方遊戲版本。", true);
                            break;
                        }
                        questionPool = settings.questionIds.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
                        lobbySelection.text = $"房主設定　{roomSubjectSummary}（{questionPool.Count} 題）　·　{matchDurationSeconds / 60} 分鐘";
                        matchMinutesInput.text = (matchDurationSeconds / 60).ToString();
                        PrepareWageredBattle();
                    }
                    break;
                case "SCORE":
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int score))
                    {
                        remoteScore = Mathf.Max(0, score);
                        RefreshScoreText();
                    }
                    break;
                case "READY":
                    if (parts.Length >= 2 && parts[1] == "1")
                    {
                        remoteStakeReady = true;
                        if (host && localStakeReady && !matchStarted)
                        {
                            LanBattleTransport.SendMatch();
                            BeginBattle(randomSeed);
                        }
                    }
                    else
                    {
                        AbortWager(wageredMatch
                            ? $"對戰取消，有玩家金幣不足，押注需 {stakeAmount:N0} 金幣。"
                            : "對戰取消，請重新連線。", true);
                    }
                    break;
                case "MATCH":
                    if (!host && localStakeReady && remoteStakeReady && !matchStarted)
                        BeginBattle(randomSeed);
                    break;
                case "CANCEL":
                    AbortWager(wageredMatch ? "對戰取消，已退還已扣押金。" : "對戰取消。", false);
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
                    if (lobbyPanel.activeSelf)
                    {
                        lobbyStatusText.text = "連線失敗：" + error;
                        SetLobbySettingsInteractable(true);
                        CancelUnfinishedWager("連線失敗，押金已退還。", false);
                    }
                    if (battlePanel.activeSelf)
                    {
                        if (!resultShown) battleStatusText.text = "連線中斷";
                        CancelUnfinishedWager("連線中斷，本次押金已退還。", false);
                    }
                    break;
                case "DISCONNECTED":
                    if (lobbyPanel.activeSelf && localStakePaid)
                    {
                        CancelUnfinishedWager("對手離線，押金已退還。", false);
                        lobbyStatusText.text = "對手離線，押金已退還。";
                    }
                    if (lobbyPanel.activeSelf && !matchStarted) SetLobbySettingsInteractable(true);
                    if (battlePanel.activeSelf)
                    {
                        if (localStakePaid && !wagerSettled)
                            CancelUnfinishedWager("對手離線，本次押金已退還。", false);
                        else if (!resultShown)
                            battleStatusText.text = "對手已離線";
                    }
                    break;
            }
        }
    }

    void BeginBattle(int seed)
    {
        matchStarted = true;
        randomSeed = seed;
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = false;
        if (questionPool.Count == 0)
        {
            lobbyStatusText.text = "沒有可用題目，請回首頁重新勾選科目或題庫。";
            return;
        }
        questionRandom = new System.Random(seed);
        lobbyPanel.SetActive(false);
        battlePanel.SetActive(true);
        battlePlaying = true;
        endAt = Time.unscaledTime + matchDurationSeconds;
        resultText.text = "";
        battleStatusText.text = wageredMatch
            ? $"押 {stakeAmount:N0}，勝者得 {stakeAmount * 2:N0}"
            : "答對題數多者獲勝";
        RefreshScoreText();
        LanBattleTransport.SendScore(0);
        LoadNextQuestion();
    }

    static char AnswerFor(string id, QuestionBank.Question question)
    {
        if (!string.IsNullOrWhiteSpace(question?.answer))
            return char.ToUpperInvariant(question.answer.Trim()[0]);
        // 自訂題目的編號不包含答案。只有內建題可從檔名取得正解。
        if (string.IsNullOrEmpty(id) || id.StartsWith("custom_", StringComparison.OrdinalIgnoreCase)) return '\0';
        return char.ToUpperInvariant(id[id.Length - 1]);
    }

    void LoadNextQuestion()
    {
        ClearQuestion();
        while (questionPool.Count > 0)
        {
            int index = questionRandom.Next(questionPool.Count);
            string id = questionPool[index];
            QuestionBank.Question data = QuestionBank.Get(id);
            char answer = AnswerFor(id, data);
            bool hasText = !string.IsNullOrWhiteSpace(data?.stem);
            Texture2D texture = hasText ? null : Resources.Load<Texture2D>("electronic/" + id);
            if (answer < 'A' || answer > 'D' || (!hasText && texture == null))
            {
                questionPool.RemoveAt(index);
                continue;
            }
            currentAnswer = answer;
            currentQuestionName = id;
            currentQuestionRecorded = false;
            if (hasText) ShowTextQuestion(data);
            else
            {
                questionImage.gameObject.SetActive(true);
                questionImage.texture = texture;
                Canvas.ForceUpdateCanvases();
                UIFit.FitRawImage(questionImage, texture, 1.4f);
            }
            resultText.text = "";
            return;
        }
        resultText.text = "所選題庫沒有可顯示的題目，請離開對戰並重新勾選。";
    }

    void ClearQuestion()
    {
        currentAnswer = '\0';
        selectedAnswer = '\0';
        currentQuestionName = null;
        currentQuestionRecorded = false;
        questionImage.texture = null;
        questionImage.gameObject.SetActive(false);
        questionBody.text = "";
        questionBody.gameObject.SetActive(false);
        questionFigure.texture = null;
        questionFigure.gameObject.SetActive(false);
        questionFigureStatus.text = "";
        questionFigureStatus.gameObject.SetActive(false);
        // 切題時停止上一題的圖片下載，避免舊圖出現在下一題。
        StopAllCoroutines();
        for (int i = 0; i < answerOptionLabels.Length; i++)
        {
            answerButtons[i].interactable = true;
            answerButtonBackgrounds[i].color = new Color32(77, 51, 31, 255);
            answerOptionLabels[i].text = "";
            answerOptionLabels[i].gameObject.SetActive(true);
            answerOptionImages[i].texture = null;
            answerOptionImages[i].gameObject.SetActive(false);
        }
        submitAnswerButton.interactable = false;
    }

    static string OptionAt(string[] values, int index)
    {
        return values != null && index < values.Length ? values[index] : null;
    }

    void ShowTextQuestion(QuestionBank.Question data)
    {
        Texture2D figure = QuestionBank.LoadFigure(data);
        bool hasMainFigure = figure != null || !string.IsNullOrEmpty(data.figureUrl);
        questionBody.text = data.stem ?? "";
        questionBody.gameObject.SetActive(true);
        RectTransform body = questionBody.rectTransform;
        body.anchorMin = hasMainFigure ? new Vector2(0.06f, 0.49f) : new Vector2(0.06f, 0.05f);
        body.anchorMax = new Vector2(0.94f, 0.95f);
        body.offsetMin = body.offsetMax = Vector2.zero;
        if (hasMainFigure) ShowQuestionFigure(figure, data.figureUrl);

        for (int i = 0; i < answerOptionLabels.Length; i++)
        {
            string option = OptionAt(data.options, i) ?? "";
            string optionFigure = OptionAt(data.optionFigures, i);
            string optionFigureUrl = OptionAt(data.optionFigureUrls, i);
            Texture2D optionTexture = QuestionBank.LoadFigure(optionFigure);
            answerOptionLabels[i].text = option;
            bool hasOptionFigure = optionTexture != null || !string.IsNullOrEmpty(optionFigureUrl);
            answerOptionLabels[i].gameObject.SetActive(!hasOptionFigure);
            if (hasOptionFigure) ShowAnswerFigure(i, optionTexture, optionFigureUrl);
        }
    }

    void ShowQuestionFigure(Texture2D texture, string url)
    {
        questionFigure.gameObject.SetActive(true);
        if (texture != null)
        {
            questionFigure.texture = texture;
            StartCoroutine(FitImageAfterLayout(questionFigure, texture, 1.5f));
            return;
        }

        questionFigureStatus.text = "圖片載入中…";
        questionFigureStatus.gameObject.SetActive(true);
        StartCoroutine(QuestionBank.LoadRemoteFigure(url, loaded =>
        {
            if (loaded == null)
            {
                questionFigureStatus.text = "圖片載入失敗";
                return;
            }
            questionFigureStatus.gameObject.SetActive(false);
            questionFigure.texture = loaded;
            StartCoroutine(FitImageAfterLayout(questionFigure, loaded, 1.5f));
        }));
    }

    void ShowAnswerFigure(int index, Texture2D texture, string url)
    {
        RawImage image = answerOptionImages[index];
        answerOptionLabels[index].gameObject.SetActive(false);
        if (texture != null)
        {
            image.texture = texture;
            image.gameObject.SetActive(true);
            StartCoroutine(FitImageAfterLayout(image, texture, 1.5f));
            return;
        }

        image.gameObject.SetActive(false);
        StartCoroutine(QuestionBank.LoadRemoteFigure(url, loaded =>
        {
            if (loaded == null || currentQuestionName == null) return;
            image.texture = loaded;
            image.gameObject.SetActive(true);
            StartCoroutine(FitImageAfterLayout(image, loaded, 1.5f));
        }));
    }

    System.Collections.IEnumerator FitImageAfterLayout(RawImage image, Texture2D texture, float maxUpscale)
    {
        yield return null;
        if (image == null || texture == null || !image.gameObject.activeInHierarchy) yield break;
        Canvas.ForceUpdateCanvases();
        UIFit.FitRawImage(image, texture, maxUpscale);
    }

    void SelectAnswer(char answer)
    {
        if (!battlePlaying || localFinished || answer < 'A' || answer > 'D') return;
        selectedAnswer = answer;
        for (int i = 0; i < answerButtons.Length; i++)
            answerButtonBackgrounds[i].color = answer == (char)('A' + i)
                ? new Color32(168, 82, 46, 255)
                : new Color32(77, 51, 31, 255);
        submitAnswerButton.interactable = true;
    }

    void SubmitSelectedAnswer()
    {
        if (selectedAnswer < 'A' || selectedAnswer > 'D') return;
        SubmitAnswer(selectedAnswer);
    }

    void SubmitAnswer(char answer)
    {
        if (!battlePlaying || localFinished || questionPool == null || questionPool.Count == 0) return;
        if (Time.unscaledTime >= endAt)
        {
            FinishBattle();
            return;
        }
        bool correct = currentAnswer == answer;
        RecordCurrentQuestion(answer);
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
        RecordCurrentQuestion('Z');
        battlePlaying = false;
        localFinished = true;
        submitAnswerButton.interactable = false;
        foreach (Button button in answerButtons) button.interactable = false;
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

    void RecordCurrentQuestion(char answer)
    {
        if (currentQuestionRecorded || string.IsNullOrEmpty(currentQuestionName) || currentAnswer < 'A' || currentAnswer > 'D') return;
        QuestionBank.Question data = QuestionBank.Get(currentQuestionName);
        string savedQuestionText = currentQuestionName.StartsWith("custom_", StringComparison.OrdinalIgnoreCase) && data != null
            ? QuestionBank.FormatForDisplay(data)
            : null;
        string figureUrl = currentQuestionName.StartsWith("custom_", StringComparison.OrdinalIgnoreCase) && data != null
            ? data.figureUrl
            : null;
        questionHistory.Add(currentQuestionName, answer, currentAnswer, savedQuestionText, figureUrl);
        currentQuestionRecorded = true;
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
        string outcome;
        if (!wageredMatch)
        {
            outcome = localScore > remoteScore ? "你獲勝！"
                : localScore < remoteScore ? "對手獲勝。" : "平手。";
        }
        else if (localScore > remoteScore)
        {
            SettleWager(stakeAmount * 2);
            outcome = $"你獲勝，拿回全部 {stakeAmount * 2:N0} 金幣！";
        }
        else if (localScore < remoteScore)
        {
            SettleWager(0);
            outcome = "對手獲勝，你的押注由對手取得。";
        }
        else
        {
            SettleWager(stakeAmount);
            outcome = $"平手，退還各自的 {stakeAmount:N0} 金幣。";
        }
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
        CancelUnfinishedWager("對戰已離開，押金已退還。", false);
        if (LanBattleTransport.IsRunning) LanBattleTransport.SendQuit();
        LanBattleTransport.Stop();
        battlePlaying = false;
        ClearQuestion();
        QuestionBank.ClearLanQuestions();
        SetLobbySettingsInteractable(true);
        lobbyPanel.SetActive(false);
        battlePanel.SetActive(false);
        if (SceneManager.GetActiveScene().name == HomeScene)
        {
            if (statueButtonObject != null) statueButtonObject.SetActive(false);
            if (statueHintObject != null) statueHintObject.SetActive(false);
            if (wagerStatueButtonObject != null) wagerStatueButtonObject.SetActive(false);
            if (wagerStatueHintObject != null) wagerStatueHintObject.SetActive(false);
        }
    }

    bool CoinsCanEnter() => !wageredMatch || InfinitePracticeMode.Coins >= stakeAmount;

    bool TryReadStakeAmount(out int amount)
    {
        amount = 0;
        return wagerAmountInput != null && int.TryParse(wagerAmountInput.text, out amount) &&
               amount >= MinimumStakeAmount && amount <= MaximumStakeAmount;
    }

    void ResetWager()
    {
        localStakePaid = false;
        localStakeReady = false;
        remoteStakeReady = false;
        matchStarted = false;
        wagerSettled = false;
    }

    void PrepareWageredBattle()
    {
        if (localStakeReady || wagerSettled) return;
        if (!wageredMatch)
        {
            localStakeReady = true;
            lobbyStatusText.text = "連線完成，準備開始對戰…";
            LanBattleTransport.SendReady(true);
            return;
        }
        localStakeReady = InfinitePracticeMode.TrySpendCoins(stakeAmount);
        if (localStakeReady)
        {
            localStakePaid = true;
            lobbyStatusText.text = $"已扣除 {stakeAmount:N0} 金幣，等待對手確認押注…";
            LanBattleTransport.SendReady(true);
        }
        else
        {
            lobbyStatusText.text = $"金幣不足，無法支付 {stakeAmount:N0} 金幣押注。";
            LanBattleTransport.SendReady(false);
        }
    }

    void AbortWager(string message, bool notifyPeer)
    {
        CancelUnfinishedWager(message, notifyPeer);
        if (LanBattleTransport.IsRunning) LanBattleTransport.Stop();
        battlePlaying = false;
        ClearQuestion();
        QuestionBank.ClearLanQuestions();
        if (battlePanel != null) battlePanel.SetActive(false);
        if (lobbyPanel != null)
        {
            lobbyPanel.SetActive(true);
            SetLobbySettingsInteractable(true);
            if (lobbyStatusText != null) lobbyStatusText.text = message;
        }
    }

    void CancelUnfinishedWager(string message, bool notifyPeer)
    {
        if (notifyPeer && LanBattleTransport.IsRunning) LanBattleTransport.SendCancel();
        bool refunded = false;
        if (localStakePaid && !wagerSettled)
        {
            InfinitePracticeMode.CreditCoins(stakeAmount);
            localStakePaid = false;
            refunded = true;
        }
        if (refunded)
        {
            if (resultText != null && battlePanel != null && battlePanel.activeSelf)
                resultText.text = message;
            if (battleStatusText != null && battlePanel != null && battlePanel.activeSelf)
                battleStatusText.text = message;
        }
        battlePlaying = false;
    }

    void SettleWager(int payout)
    {
        if (wagerSettled || !localStakePaid) return;
        wagerSettled = true;
        localStakePaid = false;
        if (payout > 0) InfinitePracticeMode.CreditCoins(payout);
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
        static string roomSettingsPayload;
        static int seed;
        static int port;
        static bool hostWagered;

        public static bool IsRunning { get { lock (sync) return running; } }

        public static void StartHost(string nickname, int matchSeed, int listenPort, bool useWager, string settingsPayload)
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
                roomSettingsPayload = settingsPayload ?? "";
                seed = matchSeed;
                port = listenPort;
                hostWagered = useWager;
                running = true;
                worker = new Thread(() => HostLoop(newListener, token));
                worker.IsBackground = true;
                worker.Start();
            }
        }

        public static void StartJoin(string address, string nickname, int listenPort, bool useWager, int requestedStakeAmount)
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
                worker = new Thread(() => JoinLoop(newClient, token, address, nickname, useWager, requestedStakeAmount));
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
                bool opponentWagered = join.Length >= 3 && join[2] == "1";
                int opponentStakeAmount = join.Length >= 4 && int.TryParse(join[3], out int parsedStake) ? parsedStake : 0;
                SendLine("START|" + seed + "|" + Encode(hostName) + "|" + (hostWagered ? "1" : "0") + "|" + roomSettingsPayload);
                Enqueue("CONNECTED|" + PlayerNickname.Normalize(opponent) + "|" + seed + "|" + (opponentWagered ? "1" : "0") + "|" + opponentStakeAmount);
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

        static void JoinLoop(TcpClient newClient, int token, string address, string nickname, bool useWager, int requestedStakeAmount)
        {
            try
            {
                newClient.Connect(address, port);
                if (!IsCurrent(token)) { newClient.Close(); return; }
                SetupStreams(newClient);
                SendLine("JOIN|" + Encode(nickname) + "|" + (useWager ? "1" : "0") + "|" + (useWager ? requestedStakeAmount : 0));
                string startLine = reader.ReadLine();
                string[] start = (startLine ?? "").Split('|');
                if (start.Length < 3 || start[0] != "START") throw new IOException("房主沒有回覆對戰資料");
                Enqueue("START|" + start[1] + "|" + start[2] + "|" + (start.Length >= 4 ? start[3] : "0") +
                    "|" + (start.Length >= 5 ? start[4] : ""));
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
                else if (parts[0] == "READY" && parts.Length >= 2) Enqueue(line);
                else if (parts[0] == "MATCH") Enqueue(line);
                else if (parts[0] == "CANCEL") Enqueue(line);
                else if (parts[0] == "QUIT") break;
            }
        }

        public static void SendScore(int value) => SendLine("SCORE|" + Mathf.Max(0, value));
        public static void SendDone(int value) => SendLine("DONE|" + Mathf.Max(0, value));
        public static void SendResult(int hostScore, int guestScore) => SendLine("RESULT|" + hostScore + "|" + guestScore);
        public static void SendReady(bool ready) => SendLine("READY|" + (ready ? "1" : "0"));
        public static void SendMatch() => SendLine("MATCH");
        public static void SendCancel() => SendLine("CANCEL");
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
