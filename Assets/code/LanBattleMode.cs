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
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Home 石像入口與區域網路答題賽。</summary>
public sealed class LanBattleMode : MonoBehaviour, IJoyConBackHandler
{
    const string HomeScene = "home";
    const string StatueName = "LanBattleStatue";
    const string AdviceStatueName = "PF Props - Statue 01";
    const int DefaultMatchSeconds = 60;
    const float WrongAnswerPenaltySeconds = 3f;
    const int NetworkPort = 45831;
    enum QuizMode { Timed, Questions }
    const float InteractionDistance = 2.6f;

    static LanBattleMode instance;
    LanPlayerDiscovery discovery;
    RectTransform playerListContent;
    ScrollRect playerListScroll;
    Text playerListStatus;
    float nextPlayerListRefresh;
    string playerListSignature;
    bool lobbySettingsEnabled = true;
    static readonly Color PanelColor = new Color32(56, 37, 25, 250);
    static readonly Color AccentColor = new Color32(224, 166, 84, 255);
    static readonly Color TextColor = new Color32(255, 238, 203, 255);
    static readonly Color ActionButtonColor = new Color32(114, 70, 43, 255);
    static readonly Color DefaultAnswerColor = new Color32(77, 51, 31, 255);
    static readonly Color SelectedAnswerColor = new Color32(168, 82, 46, 255);
    static readonly Color CorrectAnswerColor = new Color32(78, 132, 66, 255);
    static readonly Color WrongAnswerColor = new Color32(168, 56, 48, 255);
    static readonly Color WrongPenaltyButtonColor = new Color32(138, 48, 42, 255);
    static readonly Color WrongPenaltyTextColor = new Color32(255, 148, 126, 255);

    Transform battleStatue;
    Transform countStatue;
    Transform player;
    Camera sceneCamera;
    GameObject canvasObject;
    RectTransform canvasRect;
    GameObject statueButtonObject;
    RectTransform statueButtonRect;
    GameObject statueHintObject;
    RectTransform statueHintRect;
    GameObject countStatueButtonObject;
    RectTransform countStatueButtonRect;
    GameObject countStatueHintObject;
    RectTransform countStatueHintRect;
    GameObject lobbyPanel;
    GameObject battlePanel;
    Text lobbyNickname;
    Text lobbyTitle;
    Text lobbySelection;
    InputField limitInput;
    Text limitLabel, limitHint;
    Button subjectButton;
    Text subjectCaption, subjectArrow;
    CanvasGroup lobbyForm;
    GameObject subjectMenu, lastFocusedChoice;
    Button createRoomButton;
    Button joinRoomButton;
    RectTransform subjectContent;
    ScrollRect subjectScroll;
    readonly List<Toggle> subjectToggles = new List<Toggle>();
    List<homeSubjectSelector.QuestionSubjectOption> subjectOptions;
    List<string> subjectOptionKeys;
    readonly HashSet<string> hostSubjectKeys = new HashSet<string>();
    InputField addressInput;
    Text hostAddressText;
    Text lobbyStatusText;
    Text timerText;
    Text scoreText;
    Text battleStatusText;
    Text resultText;
    Text selectionText;
    Button submitAnswerButton;
    Image submitAnswerBackground;
    Text submitAnswerLabel;
    Image[] answerButtonBackgrounds;
    RawImage questionImage;
    ScrollRect questionScroll;
    TMPro.TextMeshProUGUI questionBody;
    RectTransform questionFigureArea;
    RawImage questionFigure;
    Text[] answerOptionLetters;
    Text[] answerOptionLabels;
    RawImage[] answerOptionImages;
    Button[] answerOptionZoomButtons;
    GameObject battleZoomOverlay;
    RawImage battleZoomImage;
    Texture2D currentZoomTexture;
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
    QuizMode mode;
    bool matchStarted;
    bool roomReady;
    int matchDurationSeconds = DefaultMatchSeconds;
    int questionLimit = 10;
    int answersSubmitted;
    bool IsCountMatch => mode == QuizMode.Questions;
    string ModeCode => IsCountMatch ? "QUESTIONS" : "TIMED";
    string LimitSummary => IsCountMatch ? $"每人作答 {questionLimit} 題" : $"{matchDurationSeconds / 60} 分鐘";
    string currentQuestionName;
    bool currentQuestionRecorded;
    bool wrongPenaltyActive;
    bool finishAfterWrongPenalty;
    float wrongPenaltyEndAt;

    [Serializable]
    sealed class RoomSettings
    {
        public int durationSeconds;
        public int questionLimit;
        public string subjectSummary;
        public QuestionBank.Question[] questions;
    }

    public static bool IsBlockingPlayer => instance != null &&
        ((instance.lobbyPanel != null && instance.lobbyPanel.activeSelf) ||
         (instance.battlePanel != null && instance.battlePanel.activeSelf));

    internal static bool IsBattleVisible => instance != null && instance.battlePanel != null &&
        instance.battlePanel.activeInHierarchy;

    public bool IsJoyConBackAvailable => IsBlockingPlayer;
    public int JoyConBackPriority => canvasObject != null && canvasObject.GetComponent<Canvas>() != null
        ? canvasObject.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsBlockingPlayer) return false;
        if (battleZoomOverlay != null && battleZoomOverlay.activeSelf) CloseBattleZoom();
        else if (subjectMenu.activeInHierarchy) SetSubjectMenu(false);
        else CloseDialog();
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
        discovery = new LanPlayerDiscovery();
        discovery.Start();
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        discovery?.Dispose();
        LanBattleTransport.Stop();
        images.Clear();
        QuestionBank.ClearLanQuestions();
        instance = null;
    }

    void OnApplicationQuit()
    {
        discovery?.Dispose();
        LanBattleTransport.Stop();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        battleStatue = null;
        countStatue = null;
        player = null;
        bool inHome = scene.name == HomeScene;
        if (canvasObject != null) canvasObject.SetActive(inHome || IsBlockingPlayer);
        if (!inHome) return;

        GameObject source = GameObject.Find(AdviceStatueName);
        GameObject playerObject = GameObject.Find("player");
        GameObject countSource = GameObject.Find("Courtyard Statue");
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
        countStatue = countSource != null ? countSource.transform : null;
        sceneCamera = Camera.main;
        if (statueButtonObject != null) statueButtonObject.SetActive(false);
        if (statueHintObject != null) statueHintObject.SetActive(false);
        if (countStatueButtonObject != null) countStatueButtonObject.SetActive(false);
        if (countStatueHintObject != null) countStatueHintObject.SetActive(false);
    }

    void Update()
    {
        if (battleZoomOverlay != null && battleZoomOverlay.activeSelf &&
            (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetKeyDown(KeyCode.Return) ||
             GameInput.GetKeyDown(KeyCode.KeypadEnter) || GameInput.GetKeyDown(KeyCode.Space)))
            CloseBattleZoom();

        if (discovery != null)
        {
            bool waiting = LanBattleTransport.IsWaitingForPeer;
            bool busy = LanBattleTransport.IsRunning || (battlePanel != null && battlePanel.activeSelf);
            discovery.SetPresence(PlayerNickname.Current, waiting ? "HOST" : busy ? "BUSY" : "ONLINE",
                waiting ? ModeCode : "");
            if (lobbyPanel != null && lobbyPanel.activeSelf && Time.unscaledTime >= nextPlayerListRefresh)
            {
                nextPlayerListRefresh = Time.unscaledTime + 1f;
                RefreshPlayerList();
            }
        }
        if (subjectMenu.activeInHierarchy) UpdateSubjectMenu();
        if (SceneManager.GetActiveScene().name == HomeScene) UpdateStatuePrompt();
        ProcessNetworkMessages();
        if (battlePlaying && !IsCountMatch) UpdateBattleClock();
        if (battlePlaying && wrongPenaltyActive) UpdateWrongAnswerPenalty();
    }

    void BuildUI()
    {
        canvasObject = new GameObject("LanBattleCanvas", typeof(RectTransform));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30;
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
        BuildStatuePrompt("LanBattleStatue", "區域網路對戰｜限時", "限時對戰", () => OpenLobby(QuizMode.Timed),
            out statueButtonRect, out statueButtonObject, out statueHintRect, out statueHintObject);
        BuildStatuePrompt("QuestionCountStatue", "區域網路對戰｜限答題數", "限答題數對戰", () => OpenLobby(QuizMode.Questions),
            out countStatueButtonRect, out countStatueButtonObject, out countStatueHintRect, out countStatueHintObject);
    }

    void BuildStatuePrompt(string prefix, string label, string hint, UnityEngine.Events.UnityAction action,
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
        Place(hintRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(152f, 48f));
        Image hintImage = hintRect.gameObject.AddComponent<Image>();
        hintImage.color = PanelColor;
        hintImage.raycastTarget = false;
        Outline hintOutline = hintRect.gameObject.AddComponent<Outline>();
        hintOutline.effectColor = AccentColor;
        hintOutline.effectDistance = new Vector2(3f, -3f);
        Text hintText = NewText(hintRect, hint, 24, TextAnchor.MiddleCenter, AccentColor);
        Stretch(hintText.rectTransform);
        hintObject = hintRect.gameObject;
    }

    void UpdateStatuePrompt()
    {
        UpdateStatuePrompt(battleStatue, statueButtonRect, statueButtonObject, statueHintRect, statueHintObject);
        UpdateStatuePrompt(countStatue, countStatueButtonRect, countStatueButtonObject, countStatueHintRect, countStatueHintObject);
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
        lobbyPanel = BuildDialogBase("LanBattleLobby", new Vector2(1720f, 930f), out RectTransform outerCard);
        RectTransform card = NewRect("LobbyForm", outerCard);
        Place(card, new Vector2(.5f, .5f), new Vector2(-270f, 0f), new Vector2(1160f, 930f));
        BuildPlayerList(outerCard);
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

        limitLabel = NewText(card, "", 28, TextAnchor.MiddleRight, TextColor);
        Place(limitLabel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-129f, 68f), new Vector2(410f, 66f));
        limitInput = NewInput(card, "MatchLimit", "", new Vector2(196f, 68f), new Vector2(178f, 66f));
        limitInput.contentType = InputField.ContentType.IntegerNumber;
        limitInput.onValidateInput = ValidatePositiveIntegerChar;
        limitHint = NewText(card, "", 23, TextAnchor.MiddleCenter, AccentColor);
        Place(limitHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -17f), new Vector2(998f, 54f));

        createRoomButton = MakeButton(card, "建立房間", new Vector2(0f, -119f), new Vector2(430f, 68f), StartHosting);
        hostAddressText = NewText(card, "同一個 Wi-Fi 的玩家可輸入本機 IP 加入", 22, TextAnchor.MiddleCenter, AccentColor);
        hostAddressText.rectTransform.anchoredPosition = new Vector2(0f, -200f);
        hostAddressText.rectTransform.sizeDelta = new Vector2(920f, 54f);

        addressInput = NewInput(card, "AddressInput", "輸入房主 IP，例如 192.168.1.10", new Vector2(-195f, -300f), new Vector2(500f, 64f));
        joinRoomButton = MakeButton(card, "加入房間", new Vector2(310f, -300f), new Vector2(300f, 64f), JoinRoom);

        lobbyStatusText = NewText(card, "", 22, TextAnchor.MiddleCenter, TextColor);
        lobbyStatusText.rectTransform.anchoredPosition = new Vector2(0f, -374f);
        lobbyStatusText.rectTransform.sizeDelta = new Vector2(1000f, 58f);
        MakeButton(card, "關閉", new Vector2(0f, -432f), new Vector2(260f, 56f), CloseDialog);
    }

    void BuildPlayerList(RectTransform card)
    {
        RectTransform area = NewRect("NetworkPlayers", card);
        Place(area, new Vector2(.5f, .5f), new Vector2(570f, 0f), new Vector2(500f, 820f));
        area.gameObject.AddComponent<Image>().color = new Color32(43, 29, 20, 255);
        Text heading = NewText(area, "區網玩家", 32, TextAnchor.MiddleCenter, AccentColor);
        Place(heading.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, 363f), new Vector2(460f, 58f));
        playerListStatus = NewText(area, "搜尋中…", 22, TextAnchor.MiddleCenter, TextColor);
        Place(playerListStatus.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -365f), new Vector2(460f, 70f));
        playerListStatus.horizontalOverflow = HorizontalWrapMode.Wrap;
        RectTransform viewport = NewRect("PlayerViewport", area);
        Place(viewport, new Vector2(.5f, .5f), new Vector2(0f, 0f), new Vector2(466f, 650f));
        viewport.gameObject.AddComponent<Image>().color = new Color32(50, 34, 23, 255);
        viewport.gameObject.AddComponent<RectMask2D>();
        playerListScroll = viewport.gameObject.AddComponent<ScrollRect>();
        playerListScroll.viewport = viewport;
        playerListScroll.horizontal = false;
        playerListScroll.vertical = true;
        playerListScroll.movementType = ScrollRect.MovementType.Clamped;
        playerListScroll.scrollSensitivity = 40f;
        playerListContent = NewRect("Players", viewport);
        playerListContent.anchorMin = new Vector2(0f, 1f);
        playerListContent.anchorMax = new Vector2(1f, 1f);
        playerListContent.pivot = new Vector2(.5f, 1f);
        playerListContent.anchoredPosition = Vector2.zero;
        playerListContent.sizeDelta = Vector2.zero;
        playerListScroll.content = playerListContent;
    }

    void RefreshPlayerList()
    {
        if (discovery == null || playerListContent == null) return;
        LanPlayerDiscovery.Player[] players = discovery.Snapshot();
        string signature = discovery.Available + "|" + lobbySettingsEnabled + "|" +
            string.Join(";", players.Select(p => p.Id + ":" + p.Name + ":" + p.State + ":" + p.Mode + ":" + p.Address));
        if (signature == playerListSignature) return;
        playerListSignature = signature;
        float scroll = playerListScroll.verticalNormalizedPosition;
        for (int i = playerListContent.childCount - 1; i >= 0; i--)
        {
            GameObject child = playerListContent.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
        playerListStatus.text = !discovery.Available ? "無法搜尋，請檢查區網權限。" :
            players.Length == 0 ? "尚未找到其他玩家" : $"找到 {players.Length} 位玩家";
        const float rowHeight = 92f;
        playerListContent.sizeDelta = new Vector2(0f, players.Length * rowHeight + 8f);
        for (int i = 0; i < players.Length; i++)
        {
            LanPlayerDiscovery.Player p = players[i];
            bool canJoin = lobbySettingsEnabled && p.State == "HOST" && p.Mode == ModeCode;
            string status = p.State == "HOST" ? (p.Mode == "TIMED" ? "等待限時對戰" : "等待限答題數對戰") :
                p.State == "BUSY" ? "對戰中" : "在線";
            RectTransform row = NewRect("Player", playerListContent);
            row.anchorMin = row.anchorMax = new Vector2(.5f, 1f);
            row.pivot = new Vector2(.5f, 1f);
            row.anchoredPosition = new Vector2(0f, -6f - i * rowHeight);
            row.sizeDelta = new Vector2(448f, 84f);
            Image bg = row.gameObject.AddComponent<Image>();
            bg.color = canJoin ? new Color32(114, 70, 43, 255) : new Color32(69, 46, 30, 255);
            Text label = NewText(row, p.Name + "\n" + status + (canJoin ? "　點選加入" : ""), 23, TextAnchor.MiddleCenter, TextColor);
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            Stretch(label.rectTransform);
            if (canJoin)
            {
                Button button = row.gameObject.AddComponent<Button>();
                button.targetGraphic = bg;
                button.onClick.AddListener(() =>
                {
                    if (!lobbySettingsEnabled || !lobbyPanel.activeSelf) return;
                    addressInput.SetTextWithoutNotify(p.Address);
                    JoinRoom();
                });
            }
        }
        playerListScroll.verticalNormalizedPosition = players.Length == 0 ? 1f : scroll;
    }

    void BuildSubjectSelector(RectTransform card)
    {
        lobbyForm = card.gameObject.AddComponent<CanvasGroup>();
        subjectButton = MakeButton(card, "QuestionBanks", new Vector2(0f, 189f), new Vector2(948f, 78f), ToggleSubjectMenu);
        subjectCaption = subjectButton.GetComponentInChildren<Text>();
        subjectCaption.supportRichText = false;
        subjectCaption.alignment = TextAnchor.MiddleLeft;
        subjectCaption.rectTransform.offsetMin = new Vector2(28f, 0f);
        subjectCaption.rectTransform.offsetMax = new Vector2(-82f, 0f);
        subjectCaption.resizeTextForBestFit = true;
        subjectCaption.resizeTextMinSize = 17;
        subjectCaption.resizeTextMaxSize = 26;
        subjectArrow = NewText(subjectButton.transform, "▼", 26, TextAnchor.MiddleCenter, AccentColor);
        Place(subjectArrow.rectTransform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(56f, 58f));

        // 選單與房間表單同層，展開時暫停底層輸入與手把焦點。
        RectTransform overlay = NewRect("QuestionBankDropdown", lobbyPanel.transform);
        Stretch(overlay);
        subjectMenu = overlay.gameObject;
        RectTransform dismiss = NewRect("Dismiss", overlay);
        Stretch(dismiss);
        dismiss.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.12f);
        var click = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        click.callback.AddListener(_ => SetSubjectMenu(false));
        dismiss.gameObject.AddComponent<EventTrigger>().triggers.Add(click);

        RectTransform menu = NewRect("Choices", overlay);
        Place(menu, new Vector2(0.5f, 0.5f), new Vector2(0f, -112f), new Vector2(948f, 506f));
        menu.gameObject.AddComponent<Image>().color = new Color32(52, 33, 20, 255);
        Outline border = menu.gameObject.AddComponent<Outline>();
        border.effectColor = AccentColor;
        border.effectDistance = new Vector2(2f, -2f);
        RectTransform viewport = NewRect("SubjectViewport", menu);
        Stretch(viewport);
        viewport.offsetMin = new Vector2(10f, 80f);
        viewport.offsetMax = new Vector2(-10f, -10f);
        viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.01f);
        viewport.gameObject.AddComponent<RectMask2D>();
        subjectScroll = viewport.gameObject.AddComponent<ScrollRect>();
        subjectScroll.viewport = viewport;
        subjectScroll.horizontal = false;
        subjectScroll.vertical = true;
        subjectScroll.movementType = ScrollRect.MovementType.Clamped;
        subjectScroll.scrollSensitivity = 50f;

        subjectContent = NewRect("SubjectChoices", viewport);
        subjectContent.anchorMin = new Vector2(0f, 1f);
        subjectContent.anchorMax = new Vector2(1f, 1f);
        subjectContent.pivot = new Vector2(0.5f, 1f);
        subjectContent.offsetMin = subjectContent.offsetMax = Vector2.zero;
        var list = subjectContent.gameObject.AddComponent<VerticalLayoutGroup>();
        list.spacing = 6f;
        list.childForceExpandHeight = false;
        list.childControlHeight = true;
        list.childControlWidth = list.childForceExpandWidth = true;
        subjectContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        subjectScroll.content = subjectContent;
        var note = NewText(menu, "可複選，取消最後一項會自動全選", 21, TextAnchor.MiddleLeft, AccentColor);
        Place(note.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-150f, -212f), new Vector2(590f, 54f));
        MakeButton(menu, "完成", new Vector2(326f, -212f), new Vector2(262f, 56f), () => SetSubjectMenu(false));
        subjectMenu.SetActive(false);
    }

    void ToggleSubjectMenu() => SetSubjectMenu(!subjectMenu.activeSelf);

    void SetSubjectMenu(bool open)
    {
        if (subjectMenu.activeSelf == open) return;
        subjectMenu.SetActive(open);
        lobbyForm.interactable = !open;
        subjectArrow.text = open ? "▲" : "▼";
        lastFocusedChoice = null;
        if (open)
        {
            Canvas.ForceUpdateCanvases();
            subjectScroll.StopMovement();
            subjectScroll.verticalNormalizedPosition = 1f;
        }
        else if (subjectButton.isActiveAndEnabled && subjectButton.IsInteractable())
            subjectButton.Select();
    }

    void UpdateSubjectMenu()
    {
        if (GameInput.GetKeyDown(KeyCode.Escape))
        {
            SetSubjectMenu(false);
            return;
        }
        // 手把或鍵盤移動焦點時才捲動，觸控拖曳不會被拉回。
        var current = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (current == null || current == lastFocusedChoice || current.transform.parent != subjectContent) return;
        lastFocusedChoice = current;
        var row = (RectTransform)current.transform;
        float top = -row.anchoredPosition.y - row.rect.height * (1f - row.pivot.y);
        float bottom = top + row.rect.height;
        float offset = subjectContent.anchoredPosition.y;
        float height = subjectScroll.viewport.rect.height;
        if (top >= offset && bottom <= offset + height) return;
        subjectScroll.StopMovement();
        subjectContent.anchoredPosition = new Vector2(0f, Mathf.Max(0f, top < offset ? top : bottom - height));
    }

    void RefreshSubjectChoices()
    {
        foreach (Transform child in subjectContent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        subjectToggles.Clear();
        subjectOptions = homeSubjectSelector.GetQuestionSubjectOptions();
        subjectOptionKeys = subjectOptions.Select(option => option.key).ToList();
        homeSubjectSelector.NormalizeSubjectSelection(hostSubjectKeys, subjectOptionKeys);
        foreach (var option in subjectOptions)
        {
            string key = option.key;
            RectTransform row = NewRect("Subject_" + key, subjectContent);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 54f;
            Image background = row.gameObject.AddComponent<Image>();
            background.color = new Color32(104, 65, 41, 255);
            Toggle toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = background;
            RectTransform box = NewRect("Box", row);
            Place(box, new Vector2(0f, 0.5f), new Vector2(21f, 0f), new Vector2(30f, 30f));
            box.gameObject.AddComponent<Image>().color = PanelColor;
            RectTransform mark = NewRect("CheckMark", box);
            mark.sizeDelta = new Vector2(18f, 18f);
            Image check = mark.gameObject.AddComponent<Image>();
            check.color = AccentColor;
            toggle.graphic = check;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            toggle.SetIsOnWithoutNotify(hostSubjectKeys.Contains(key));
            toggle.onValueChanged.AddListener(on => OnHostSubjectToggled(key, on));
            subjectToggles.Add(toggle);
            string caption = key == homeSubjectSelector.AllSubjectsKey
                ? homeSubjectSelector.AllSubjectsLabel : $"{option.label}　（{option.count} 題）";
            var label = NewText(row, caption, 24, TextAnchor.MiddleLeft, TextColor);
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 16;
            label.resizeTextMaxSize = 24;
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(70f, 0f);
            label.rectTransform.offsetMax = new Vector2(-20f, 0f);
        }
        UpdateLobbySelection();
    }

    void OnHostSubjectToggled(string key, bool isOn)
    {
        homeSubjectSelector.ToggleSubject(hostSubjectKeys, subjectOptionKeys, key, isOn);
        for (int i = 0; i < subjectToggles.Count; i++)
            subjectToggles[i].SetIsOnWithoutNotify(hostSubjectKeys.Contains(subjectOptionKeys[i]));
        UpdateLobbySelection();
    }

    string SelectedSubjectSummary()
    {
        if (hostSubjectKeys.Contains(homeSubjectSelector.AllSubjectsKey)) return homeSubjectSelector.AllSubjectsLabel;
        var names = subjectOptions.Where(option => hostSubjectKeys.Contains(option.key)).Select(option => option.label).ToArray();
        return names.Length > 3 ? $"已選 {names.Length} 項" : string.Join("、", names);
    }

    static char ValidatePositiveIntegerChar(string text, int charIndex, char addedChar)
    {
        return addedChar >= '0' && addedChar <= '9' ? addedChar : '\0';
    }

    int SelectedQuestionCount()
    {
        return subjectOptions == null
            ? 0
            : subjectOptions.Where(option => hostSubjectKeys.Contains(option.key)).Sum(option => option.count);
    }

    void UpdateLobbySelection()
    {
        int count = SelectedQuestionCount();
        subjectCaption.text = "題庫　" + SelectedSubjectSummary();
        lobbySelection.text = $"房主選擇題庫（可複選）　共 {count} 題";
        UpdateLimitSettings(count);
    }

    void UpdateLimitSettings(int selectedCount)
    {
        Text placeholder = limitInput.placeholder as Text;
        if (!IsCountMatch)
        {
            limitInput.characterLimit = 2;
            if (placeholder != null) placeholder.text = "1–60";
            limitHint.text = "可設定 1 到 60 分鐘，時間到時答對較多者獲勝；答錯需等待 3 秒懲罰。";
            return;
        }

        if (selectedCount > 0)
        {
            questionLimit = Mathf.Clamp(questionLimit, 1, selectedCount);
            int maxDigits = Mathf.Max(1, selectedCount.ToString().Length);
            if (int.TryParse(limitInput.text, out int current))
            {
                int clamped = Mathf.Clamp(current, 1, selectedCount);
                if (clamped != current)
                {
                    limitInput.characterLimit = maxDigits;
                    limitInput.SetTextWithoutNotify(clamped.ToString());
                }
            }
            limitInput.characterLimit = maxDigits;
            if (placeholder != null) placeholder.text = $"1–{selectedCount}";
            limitHint.text = $"可設定 1 到 {selectedCount} 題，不限時間，雙方答滿後比較答對題數；答錯需等待 3 秒懲罰。";
        }
        else
        {
            limitInput.characterLimit = 1;
            limitInput.SetTextWithoutNotify("");
            if (placeholder != null) placeholder.text = "0";
            limitHint.text = "目前所選題庫沒有題目，請先選擇其他題庫。";
        }
    }

    void SetLobbySettingsInteractable(bool interactable)
    {
        lobbySettingsEnabled = interactable;
        playerListSignature = null;
        SetSubjectMenu(false);
        subjectButton.interactable = interactable;
        limitInput.interactable = interactable;
        addressInput.interactable = interactable;
        createRoomButton.interactable = interactable;
        joinRoomButton.interactable = interactable;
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
        imageBackground.raycastTarget = true;
        RectTransform rawRect = NewRect("QuestionImage", imageArea);
        rawRect.anchorMin = Vector2.zero;
        rawRect.anchorMax = Vector2.one;
        rawRect.offsetMin = new Vector2(24f, 24f);
        rawRect.offsetMax = new Vector2(-24f, -24f);
        questionImage = rawRect.gameObject.AddComponent<RawImage>();
        questionImage.raycastTarget = false;
        Button questionZoomButton = imageArea.gameObject.AddComponent<Button>();
        questionZoomButton.targetGraphic = imageBackground;
        questionZoomButton.transition = Selectable.Transition.None;
        questionZoomButton.onClick.AddListener(OpenQuestionZoom);
        RectTransform content = NewRect("TextQuestion", imageArea);
        content.anchorMin = new Vector2(0.06f, 0.05f);
        content.anchorMax = new Vector2(0.94f, 0.95f);
        content.offsetMin = content.offsetMax = Vector2.zero;

        RectTransform viewport = NewRect("QuestionTextArea", content);
        Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();
        questionScroll = viewport.gameObject.AddComponent<ScrollRect>();
        questionScroll.viewport = viewport;
        questionScroll.horizontal = false;
        questionScroll.movementType = ScrollRect.MovementType.Clamped;
        questionScroll.scrollSensitivity = 36f;
        questionBody = NewRect("QuestionText", viewport).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        questionScroll.content = questionBody.rectTransform;
        questionBody.rectTransform.pivot = new Vector2(0.5f, 1f);
        questionBody.font = retroPixelTypography.LoadTMPFont();
        questionBody.color = new Color32(48, 32, 23, 255);
        questionBody.alignment = TMPro.TextAlignmentOptions.TopLeft;
        questionBody.fontSizeMin = 22f;
        questionBody.fontSizeMax = 34f;
        questionBody.enableWordWrapping = true;
        questionBody.raycastTarget = true;

        questionFigureArea = NewRect("QuestionFigureArea", content);
        Stretch(questionFigureArea);
        questionFigure = NewRect("QuestionFigure", questionFigureArea).gameObject.AddComponent<RawImage>();
        questionFigure.raycastTarget = false;
        questionFigure.gameObject.SetActive(false);

        answerButtons = new Button[4];
        answerButtonBackgrounds = new Image[4];
        answerOptionLetters = new Text[4];
        answerOptionLabels = new Text[4];
        answerOptionImages = new RawImage[4];
        answerOptionZoomButtons = new Button[4];
        float[] yPositions = { 255f, 100f, -55f, -210f };
        for (int i = 0; i < 4; i++)
        {
            char answer = (char)('A' + i);
            answerButtons[i] = MakeAnswerButton(card, answer, i, new Vector2(440f, yPositions[i]), new Vector2(770f, 132f),
                () => SelectAnswer(answer));
        }
        submitAnswerButton = MakeButton(card, "送出答案", new Vector2(440f, -365f), new Vector2(770f, 64f), SubmitSelectedAnswer);
        submitAnswerBackground = submitAnswerButton.GetComponent<Image>();
        submitAnswerLabel = submitAnswerButton.GetComponentInChildren<Text>();
        submitAnswerButton.interactable = false;
        selectionText = NewText(card, "請選擇一個答案", 22, TextAnchor.MiddleCenter, TextColor);
        Place(selectionText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(440f, -305f), new Vector2(770f, 38f));
        resultText = NewText(card, "", 25, TextAnchor.MiddleCenter, AccentColor);
        resultText.supportRichText = false;
        resultText.rectTransform.anchorMin = new Vector2(0.04f, 0.13f);
        resultText.rectTransform.anchorMax = new Vector2(0.96f, 0.23f);
        resultText.rectTransform.offsetMin = resultText.rectTransform.offsetMax = Vector2.zero;
        MakeButton(card, "離開對戰", new Vector2(0f, -465f), new Vector2(250f, 54f), CloseDialog);

        BuildBattleZoomOverlay();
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

        RectTransform imageArea = NewRect("OptionImageArea", rect);
        Stretch(imageArea);
        imageArea.offsetMin = new Vector2(132f, 10f);
        imageArea.offsetMax = new Vector2(-22f, -10f);
        RectTransform imageRect = NewRect("OptionImage", imageArea);
        answerOptionImages[index] = imageRect.gameObject.AddComponent<RawImage>();
        answerOptionImages[index].raycastTarget = true;
        answerOptionImages[index].gameObject.SetActive(false);
        Button zoomButton = imageRect.gameObject.AddComponent<Button>();
        zoomButton.targetGraphic = answerOptionImages[index];
        zoomButton.transition = Selectable.Transition.None;
        zoomButton.onClick.AddListener(() => OnAnswerImageClicked(index));
        zoomButton.interactable = false;
        answerOptionZoomButtons[index] = zoomButton;
        return button;
    }

    void BuildBattleZoomOverlay()
    {
        battleZoomOverlay = new GameObject("BattleImageZoom", typeof(RectTransform), typeof(Image), typeof(Button));
        battleZoomOverlay.transform.SetParent(battlePanel.transform, false);
        RectTransform overlayRect = battleZoomOverlay.GetComponent<RectTransform>();
        Stretch(overlayRect);
        Image backdrop = battleZoomOverlay.GetComponent<Image>();
        backdrop.color = new Color(0.04f, 0.03f, 0.02f, 0.96f);
        Button closeButton = battleZoomOverlay.GetComponent<Button>();
        closeButton.targetGraphic = backdrop;
        closeButton.transition = Selectable.Transition.None;
        closeButton.onClick.AddListener(CloseBattleZoom);

        RectTransform imageArea = NewRect("ZoomImageArea", battleZoomOverlay.transform);
        Stretch(imageArea);
        imageArea.offsetMin = new Vector2(80f, 118f);
        imageArea.offsetMax = new Vector2(-80f, -64f);
        battleZoomImage = NewRect("ZoomImage", imageArea).gameObject.AddComponent<RawImage>();
        battleZoomImage.raycastTarget = false;

        Text hint = NewText(battleZoomOverlay.transform, "點任意處或按 Esc 關閉放大", 24,
            TextAnchor.MiddleCenter, TextColor);
        RectTransform hintRect = hint.rectTransform;
        hintRect.anchorMin = new Vector2(0.5f, 0f);
        hintRect.anchorMax = new Vector2(0.5f, 0f);
        hintRect.pivot = new Vector2(0.5f, 0f);
        hintRect.anchoredPosition = new Vector2(0f, 30f);
        hintRect.sizeDelta = new Vector2(620f, 48f);
        battleZoomOverlay.SetActive(false);
    }

    void OpenQuestionZoom()
    {
        OpenBattleZoom(currentZoomTexture);
    }

    void OnAnswerImageClicked(int index)
    {
        if (index < 0 || index >= answerOptionImages.Length) return;
        Texture2D texture = answerOptionImages[index].texture as Texture2D;
        if (texture == null) return;
        if (!wrongPenaltyActive) SelectAnswer((char)('A' + index));
        OpenBattleZoom(texture);
    }

    void OpenBattleZoom(Texture2D texture)
    {
        if (texture == null || battleZoomImage == null || battlePanel == null || !battlePanel.activeSelf) return;
        battleZoomImage.texture = texture;
        battleZoomOverlay.SetActive(true);
        Canvas.ForceUpdateCanvases();
        UIFit.FitRawImage(battleZoomImage, texture, 2.2f);
    }

    void CloseBattleZoom()
    {
        if (battleZoomOverlay != null) battleZoomOverlay.SetActive(false);
        if (battleZoomImage != null) battleZoomImage.texture = null;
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

    void OpenLobby(QuizMode selectedMode)
    {
        if (LanBattleTransport.IsRunning || IsBlockingPlayer) return;
        mode = selectedMode;
        lobbyTitle.text = IsCountMatch ? "區域網路對戰｜限答題數" : "區域網路對戰｜限時";
        string nickname = PlayerNickname.Current;
        lobbyNickname.text = string.IsNullOrEmpty(nickname) ? "尚未設定暱稱" : "玩家暱稱　" + nickname;
        limitLabel.text = IsCountMatch ? "每人作答題數" : "比賽時間（分鐘）";
        addressInput.text = "";
        hostAddressText.text = "點選右側等待中的房主即可加入，也可手動輸入 IP。";
        lobbyStatusText.text = "選擇右側同模式的房主，或建立房間等待玩家。題庫由房主提供。";
        RefreshSubjectChoices();
        limitInput.SetTextWithoutNotify(IsCountMatch
            ? (SelectedQuestionCount() > 0 ? questionLimit.ToString() : "")
            : (matchDurationSeconds / 60).ToString());
        SetLobbySettingsInteractable(true);
        lobbyPanel.SetActive(true);
        playerListSignature = null;
        RefreshPlayerList();
        uiLayoutFix.BringToFront(canvasObject, true);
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
#if UNITY_WEBGL && !UNITY_EDITOR
        lobbyStatusText.text = "網頁版（WebGL）受瀏覽器限制不支援區網連線，請使用電腦版或手機版進行連機對戰。";
        return;
#else
        string name = RequireNickname();
        if (name == null) return;
        int value = 0;
        if (!IsCountMatch && (!int.TryParse(limitInput.text, out value) || value < 1 || value > 60))
        {
            lobbyStatusText.text = "比賽時間請輸入 1 到 60 分鐘。";
            return;
        }
        try
        {
            var candidates = homeSubjectSelector.QuestionIdsForSubjects(hostSubjectKeys);
            if (IsCountMatch)
            {
                int maxQuestions = candidates.Count;
                if (maxQuestions < 1)
                {
                    lobbyStatusText.text = "目前所選題庫沒有可用題目，請先選擇其他題庫。";
                    return;
                }
                if (!int.TryParse(limitInput.text, out value) || value < 1 || value > maxQuestions)
                {
                    lobbyStatusText.text = $"作答題數請輸入 1 到 {maxQuestions} 題的整數。";
                    return;
                }
                questionLimit = value;
            }
            else matchDurationSeconds = value * 60;

            randomSeed = Environment.TickCount ^ Guid.NewGuid().GetHashCode();
            if (IsCountMatch)
            {
                var sample = new System.Random(randomSeed ^ 0x5A17);
                candidates = candidates.OrderBy(_ => sample.Next()).ToList();
            }

            ResetRoom(true, name);
            SetLobbySettingsInteractable(false);
            lobbyStatusText.text = "正在準備題庫…";
            StartCoroutine(PrepareHost(candidates));
        }
        catch (Exception e)
        {
            ReturnToLobby("建立房間失敗：" + e.Message);
        }
#endif
    }

    // 先確認房主的題目可用。缺圖時從後面的候選題補足，加入者不必連到外部圖床。
    System.Collections.IEnumerator PrepareHost(List<string> candidates)
    {
        var questions = new List<QuestionBank.Question>();
        var missing = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (i % 24 == 0)
            {
                lobbyStatusText.text = $"正在準備題庫　已選 {questions.Count} 題";
                yield return null;
            }
            string id = candidates[i];
            var q = QuestionBank.Get(id);
            char answer = AnswerFor(id, q);
            if (answer < 'A' || answer > 'D') continue;
            if (q == null) q = new QuestionBank.Question { id = id, answer = answer.ToString() };

            bool available = true;
            foreach (string key in LanQuizImages.KeysFor(q))
            {
                if (missing.Contains(key)) { available = false; break; }
                if (LanQuizImages.Local(key) != null) continue;
                if (LanQuizImages.IsRemote(key) && Uri.TryCreate(key, UriKind.Absolute, out _))
                {
                    lobbyStatusText.text = $"正在讀取題庫圖片　已選 {questions.Count} 題";
                    Texture2D loaded = null;
                    yield return QuestionBank.LoadRemoteFigure(key, texture => loaded = texture);
                    if (loaded != null) continue;
                }
                missing.Add(key);
                available = false;
                break;
            }
            if (!available) continue;
            questions.Add(q);
            if (IsCountMatch && questions.Count == questionLimit) break;
        }
        if (questions.Count == 0 || (IsCountMatch && questions.Count < questionLimit))
        {
            string reason = missing.Count == 0 ? "" : "已略過缺圖題。";
            ReturnToLobby($"{reason}目前可出 {questions.Count} 題，請增加科目或調整設定。");
            yield break;
        }

        try
        {
            var settings = new RoomSettings
            {
                durationSeconds = IsCountMatch ? 0 : matchDurationSeconds,
                questionLimit = IsCountMatch ? questionLimit : 0,
                subjectSummary = SelectedSubjectSummary(),
                questions = questions.ToArray()
            };
            questionPool = questions.Select(q => q.id).ToList();
            images.Prepare(questions);
            string payload = LanBattleTransport.Encode(JsonUtility.ToJson(settings));
            LanBattleTransport.StartHost(localNickname, randomSeed, ModeCode, payload);
            hostAddressText.text = "房主 IP　" + LanBattleTransport.LocalAddress() + "　（請告訴同 Wi-Fi 的對手）";
            lobbySelection.text = $"本場題庫　共 {questions.Count} 題" + (missing.Count == 0 ? "" : "（已略過缺圖題）");
            lobbyStatusText.text = $"房間已建立，{LimitSummary}，等待另一位玩家加入…";
        }
        catch (Exception e)
        {
            ReturnToLobby("建立房間失敗：" + e.Message);
        }
    }

    void JoinRoom()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        lobbyStatusText.text = "網頁版（WebGL）受瀏覽器限制不支援區網連線，請使用電腦版或手機版進行連機對戰。";
        return;
#else
        string name = RequireNickname();
        if (name == null) return;
        string address = (addressInput.text ?? "").Trim();
        if (!IPAddress.TryParse(address, out IPAddress parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            lobbyStatusText.text = "請輸入有效的區網 IPv4 位址。";
            return;
        }
        ResetRoom(false, name);
        try
        {
            LanBattleTransport.StartJoin(parsed.ToString(), name, ModeCode);
            lobbyStatusText.text = "連線中，請稍候…";
            SetLobbySettingsInteractable(false);
        }
        catch (Exception e)
        {
            ReturnToLobby("無法連線：" + e.Message);
        }
#endif
    }

    void ResetRoom(bool asHost, string name)
    {
        host = asHost;
        localNickname = name;
        opponentNickname = "等待對手";
        localScore = remoteScore = 0;
        remoteFinished = localFinished = resultShown = matchStarted = roomReady = false;
        pendingImages.Clear();
        requestedImage = -1;
        sendingImage = false;
    }

    bool ValidRoom(RoomSettings settings)
    {
        if (settings?.questions == null || settings.questions.Length == 0) return false;
        if (IsCountMatch)
        {
            if (settings.durationSeconds != 0 || settings.questionLimit != settings.questions.Length) return false;
        }
        else if (settings.questionLimit != 0 || settings.durationSeconds < 60 || settings.durationSeconds > 3600)
            return false;

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in settings.questions)
        {
            if (q == null || string.IsNullOrWhiteSpace(q.id) || !ids.Add(q.id)) return false;
            char answer = AnswerFor(q.id, q);
            if (answer < 'A' || answer > 'D') return false;
        }
        return true;
    }

    void ReceiveRoom(string[] parts)
    {
        if (parts.Length != 5 || parts[3] != ModeCode || !int.TryParse(parts[1], out randomSeed))
        {
            ReturnToLobby("請確認遊戲版本相同，並從同一側的石像加入。", true);
            return;
        }
        RoomSettings settings = null;
        try { settings = JsonUtility.FromJson<RoomSettings>(LanBattleTransport.Decode(parts[4])); }
        catch (Exception e) { Debug.LogWarning("讀取房主設定失敗：" + e.Message); }
        if (!ValidRoom(settings))
        {
            ReturnToLobby("無法讀取房主題庫，請重新連線。", true);
            return;
        }

        opponentNickname = PlayerNickname.Normalize(LanBattleTransport.Decode(parts[2]));
        if (IsCountMatch)
        {
            questionLimit = settings.questionLimit;
            limitInput.characterLimit = Mathf.Max(1, questionLimit.ToString().Length);
        }
        else
        {
            matchDurationSeconds = settings.durationSeconds;
            limitInput.characterLimit = 2;
        }
        limitInput.SetTextWithoutNotify((IsCountMatch ? questionLimit : matchDurationSeconds / 60).ToString());
        string roomSubjectSummary = string.IsNullOrWhiteSpace(settings.subjectSummary) ? "房主題庫" : settings.subjectSummary;
        subjectCaption.text = "題庫　" + roomSubjectSummary;
        // 使用房主提供的題序與內容，本機沒有該題庫也能加入。
        questionPool = settings.questions.Select(q => q.id).ToList();
        QuestionBank.SetLanQuestions(settings.questions);
        images.Prepare(settings.questions);
        lobbySelection.text = $"房主題庫　共 {questionPool.Count} 題　·　{LimitSummary}";
        StartCoroutine(CheckRoomImages());
    }

    readonly LanQuizImages images = new LanQuizImages();
    readonly Queue<int> pendingImages = new Queue<int>();
    int requestedImage, totalMissing;
    bool sendingImage;

    System.Collections.IEnumerator CheckRoomImages()
    {
        for (int i = 0; i < images.Count; i++)
        {
            if (i % 16 == 0)
            {
                lobbyStatusText.text = $"正在核對題庫圖片　{i} / {images.Count}";
                yield return null;
            }
            if (!images.HasLocal(i)) pendingImages.Enqueue(i);
        }
        totalMissing = pendingImages.Count;
        RequestNextImage();
    }

    void RequestNextImage()
    {
        if (pendingImages.Count == 0)
        {
            requestedImage = -1;
            roomReady = true;
            lobbyStatusText.text = "題庫已同步，等待房主開始…";
            LanBattleTransport.SendReady();
            return;
        }
        requestedImage = pendingImages.Dequeue();
        lobbyStatusText.text = $"正在接收題庫圖片　{totalMissing - pendingImages.Count} / {totalMissing}";
        LanBattleTransport.RequestImage(requestedImage);
    }

    System.Collections.IEnumerator SendRoomImage(int index)
    {
        requestedImage = index;
        sendingImage = true;
        lobbyStatusText.text = $"正在同步題庫圖片　{index + 1} / {images.Count}";
        yield return null;
        string data = images.Export(index);
        sendingImage = false;
        if (string.IsNullOrEmpty(data))
        {
            ReturnToLobby("無法取得必要的題目圖片，請確認原始圖片可以開啟。", true);
            yield break;
        }
        LanBattleTransport.SendImage(index, data);
    }

    void ProcessNetworkMessages()
    {
        while (LanBattleTransport.TryDequeue(out string message))
        {
            string[] parts = message.Split('|');
            switch (parts[0])
            {
                case "CONNECTED" when host && !matchStarted:
                    opponentNickname = PlayerNickname.Normalize(LanBattleTransport.Decode(parts[1]));
                    roomReady = true;
                    lobbyStatusText.text = "對手已加入，正在同步題庫…";
                    break;
                case "START" when !host && !matchStarted:
                    ReceiveRoom(parts);
                    break;
                case "NEED" when host && roomReady && !matchStarted:
                    if (sendingImage || parts.Length != 2 || !int.TryParse(parts[1], out int index) ||
                        index <= requestedImage || index >= images.Count)
                        ReturnToLobby("題庫圖片索引不符，請重新加入。", true);
                    else StartCoroutine(SendRoomImage(index));
                    break;
                case "IMAGE" when !host && !roomReady && !matchStarted:
                    if (parts.Length != 3 || !int.TryParse(parts[1], out int received) ||
                        received != requestedImage || !images.Store(received, parts[2]))
                        ReturnToLobby("圖片同步失敗，請重新加入房間。", true);
                    else RequestNextImage();
                    break;
                case "READY" when host && roomReady && !sendingImage && !matchStarted:
                    LanBattleTransport.SendMatch();
                    BeginBattle(randomSeed);
                    break;
                case "MATCH" when !host && roomReady && !matchStarted:
                    BeginBattle(randomSeed);
                    break;
                case "CANCEL":
                    ReturnToLobby("對方取消連線，請重新加入。");
                    break;
                case "SCORE" when matchStarted && !resultShown:
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int score))
                    {
                        remoteScore = Mathf.Max(0, score);
                        RefreshScoreText();
                    }
                    break;
                case "REMOTE_DONE" when matchStarted && !resultShown:
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int finalRemote)) remoteScore = Mathf.Max(0, finalRemote);
                    remoteFinished = true;
                    battleStatusText.text = "對手已完成";
                    TryPublishHostResult();
                    break;
                case "RESULT" when !host && matchStarted && !resultShown:
                    if (parts.Length >= 3 && int.TryParse(parts[1], out int hostScore) && int.TryParse(parts[2], out int guestScore))
                    {
                        localScore = guestScore;
                        remoteScore = hostScore;
                        ShowResult();
                    }
                    break;
                case "ERROR":
                case "DISCONNECTED":
                    if (lobbyPanel.activeSelf)
                    {
                        string reason = parts.Length > 1 ? LanBattleTransport.Decode(parts[1]) : "對手已離線，請重新連線。";
                        ReturnToLobby(reason);
                    }
                    else if (battlePanel.activeSelf && !resultShown)
                    {
                        battlePlaying = false;
                        localFinished = true;
                        ClearWrongPenaltyState();
                        submitAnswerButton.interactable = false;
                        selectionText.text = "";
                        foreach (Button button in answerButtons) button.interactable = false;
                        battleStatusText.text = "連線中斷";
                        resultText.text = "本場已中止，請按「離開對戰」後重新連線。";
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
        uiLayoutFix.BringToFront(canvasObject, true);
        battlePlaying = true;
        answersSubmitted = 0;
        timerText.fontSize = IsCountMatch ? 28 : 42;
        if (IsCountMatch) ShowAnswerProgress();
        else endAt = Time.unscaledTime + matchDurationSeconds;
        resultText.text = "";
        battleStatusText.text = IsCountMatch ? "答滿後比較答對題數" : "限時內答對較多者獲勝";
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
        if (questionPool.Count > 0)
        {
            int index = questionRandom.Next(questionPool.Count);
            string id = questionPool[index];
            QuestionBank.Question data = QuestionBank.Get(id);
            char answer = AnswerFor(id, data);
            bool hasText = !string.IsNullOrWhiteSpace(data?.stem);
            Texture2D texture = hasText ? null : images.Resolve(LanQuizImages.Page(id));
            if (answer < 'A' || answer > 'D' || (!hasText && texture == null))
            {
                ReturnToLobby("題目資料不完整，請重新連線同步題庫。", true);
                return;
            }
            currentAnswer = answer;
            currentQuestionName = id;
            currentQuestionRecorded = false;
            if (hasText) ShowTextQuestion(data);
            else
            {
                questionImage.gameObject.SetActive(true);
                questionImage.texture = texture;
                currentZoomTexture = texture;
                Canvas.ForceUpdateCanvases();
                UIFit.FitRawImage(questionImage, texture, 1.4f);
            }
            resultText.text = "";
            return;
        }
        ReturnToLobby("無法顯示題目，請重新選擇題庫。", true);
    }

    void ClearQuestion()
    {
        currentAnswer = '\0';
        selectedAnswer = '\0';
        currentZoomTexture = null;
        currentQuestionName = null;
        currentQuestionRecorded = false;
        ClearWrongPenaltyState();
        CloseBattleZoom();
        questionImage.texture = null;
        questionImage.gameObject.SetActive(false);
        questionBody.text = "";
        questionBody.gameObject.SetActive(false);
        questionFigure.texture = null;
        questionFigure.gameObject.SetActive(false);
        StopAllCoroutines();
        images.ReleaseDisplayed();
        for (int i = 0; i < answerOptionLabels.Length; i++)
        {
            answerButtons[i].interactable = true;
            answerButtonBackgrounds[i].color = new Color32(77, 51, 31, 255);
            answerOptionLabels[i].text = "";
            answerOptionLabels[i].gameObject.SetActive(true);
            answerOptionImages[i].texture = null;
            answerOptionImages[i].gameObject.SetActive(false);
            answerOptionZoomButtons[i].interactable = false;
        }
        submitAnswerButton.interactable = false;
        if (selectionText != null) selectionText.text = "請選擇一個答案";
    }

    static string OptionAt(string[] values, int index)
    {
        return values != null && index < values.Length ? values[index] : null;
    }

    void ShowTextQuestion(QuestionBank.Question data)
    {
        Texture2D figure = images.Resolve(LanQuizImages.Figure(data.figure, data.figureUrl)) ?? QuestionBank.LoadFigure(data);
        LayoutQuestionText(data.stem, figure != null);
        if (figure != null) ShowFigure(questionFigure, figure);

        for (int i = 0; i < answerOptionLabels.Length; i++)
        {
            string option = OptionAt(data.options, i) ?? "";
            string optionFigure = OptionAt(data.optionFigures, i);
            string optionFigureUrl = OptionAt(data.optionFigureUrls, i);
            Texture2D optionTexture = images.Resolve(LanQuizImages.Figure(optionFigure, optionFigureUrl));
            answerOptionLabels[i].text = option;
            answerOptionLabels[i].gameObject.SetActive(optionTexture == null);
            if (optionTexture != null) ShowFigure(answerOptionImages[i], optionTexture);
        }
    }

    void LayoutQuestionText(string stem, bool hasFigure)
    {
        questionScroll.StopMovement();
        RectTransform viewport = questionScroll.viewport;
        Stretch(viewport);
        Stretch(questionBody.rectTransform);
        questionBody.gameObject.SetActive(true);
        questionBody.enableAutoSizing = true;
        questionBody.text = stem ?? "";

        if (hasFigure)
        {
            const float gap = 20f;
            float height = viewport.rect.height;
            float textHeight = Mathf.Min(Mathf.Ceil(questionBody.preferredHeight) + 4f, height * 0.6f);
            viewport.offsetMin = new Vector2(0f, height - textHeight);
            questionFigureArea.offsetMax = new Vector2(0f, -textHeight - gap);
        }

        questionBody.ForceMeshUpdate();
        questionScroll.enabled = questionBody.isTextOverflowing;
        if (questionScroll.enabled)
        {
            questionBody.enableAutoSizing = false;
            questionBody.fontSize = questionBody.fontSizeMin;
            float contentHeight = Mathf.Ceil(questionBody.preferredHeight) + 4f;
            questionBody.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, contentHeight);
        }
    }

    void ShowFigure(RawImage image, Texture2D texture)
    {
        image.texture = texture;
        image.gameObject.SetActive(true);
        if (image == questionFigure) currentZoomTexture = texture;
        else
        {
            int index = System.Array.IndexOf(answerOptionImages, image);
            if (index >= 0) answerOptionZoomButtons[index].interactable = texture != null;
        }
        UIFit.FitRawImage(image, texture, 1.5f);
    }

    void SelectAnswer(char answer)
    {
        if (!battlePlaying || localFinished || wrongPenaltyActive || answer < 'A' || answer > 'D') return;
        selectedAnswer = answer;
        for (int i = 0; i < answerButtons.Length; i++)
            answerButtonBackgrounds[i].color = answer == (char)('A' + i)
                ? SelectedAnswerColor
                : DefaultAnswerColor;
        selectionText.text = "你的答案：" + answer;
        submitAnswerButton.interactable = true;
    }

    void SubmitSelectedAnswer()
    {
        if (wrongPenaltyActive || selectedAnswer < 'A' || selectedAnswer > 'D') return;
        SubmitAnswer(selectedAnswer);
    }

    void SubmitAnswer(char answer)
    {
        if (!battlePlaying || localFinished || wrongPenaltyActive || questionPool == null || questionPool.Count == 0) return;
        if (!IsCountMatch && Time.unscaledTime >= endAt)
        {
            FinishBattle();
            return;
        }
        bool correct = currentAnswer == answer;
        RecordCurrentQuestion(answer);
        if (correct) localScore++;
        RefreshScoreText();
        LanBattleTransport.SendScore(localScore);
        bool reachedQuestionLimit = false;
        if (IsCountMatch)
        {
            // 每次送出都算一題，最後一題送出後不再載入新題。
            answersSubmitted++;
            ShowAnswerProgress();
            reachedQuestionLimit = answersSubmitted >= questionLimit;
            // 兩端使用相同亂數種子和排序，每次都排除已答題目。
            questionPool.Remove(currentQuestionName);
        }
        if (!correct)
        {
            StartWrongAnswerPenalty(answer, reachedQuestionLimit);
            return;
        }
        if (reachedQuestionLimit)
        {
            FinishBattle();
            return;
        }
        LoadNextQuestion();
    }

    void StartWrongAnswerPenalty(char chosenAnswer, bool finishAfter)
    {
        wrongPenaltyActive = true;
        finishAfterWrongPenalty = finishAfter;
        wrongPenaltyEndAt = Time.unscaledTime + WrongAnswerPenaltySeconds;
        selectedAnswer = '\0';

        for (int i = 0; i < answerButtons.Length; i++)
        {
            char option = (char)('A' + i);
            answerButtons[i].interactable = false;
            if (option == currentAnswer) answerButtonBackgrounds[i].color = CorrectAnswerColor;
            else if (option == chosenAnswer) answerButtonBackgrounds[i].color = WrongAnswerColor;
            else answerButtonBackgrounds[i].color = DefaultAnswerColor;
        }
        submitAnswerButton.interactable = false;
        if (submitAnswerBackground != null) submitAnswerBackground.color = WrongPenaltyButtonColor;
        if (selectionText != null)
        {
            selectionText.color = WrongPenaltyTextColor;
            selectionText.text = $"答錯！正確答案：{currentAnswer}　懲罰等待中，不得跳過";
        }
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        UpdateWrongPenaltyButtonLabel(WrongAnswerPenaltySeconds);
    }

    void UpdateWrongAnswerPenalty()
    {
        float remain = wrongPenaltyEndAt - Time.unscaledTime;
        if (remain > 0f)
        {
            UpdateWrongPenaltyButtonLabel(remain);
            return;
        }

        bool shouldFinish = finishAfterWrongPenalty;
        ClearWrongPenaltyState();
        if (!battlePlaying || localFinished) return;
        if (shouldFinish) FinishBattle();
        else LoadNextQuestion();
    }

    void UpdateWrongPenaltyButtonLabel(float remain)
    {
        if (submitAnswerLabel != null)
            submitAnswerLabel.text = $"答錯懲罰　等待 {Mathf.Max(0.1f, remain):0.0} 秒";
    }

    void ClearWrongPenaltyState()
    {
        wrongPenaltyActive = false;
        finishAfterWrongPenalty = false;
        wrongPenaltyEndAt = 0f;
        if (submitAnswerLabel != null) submitAnswerLabel.text = "送出答案";
        if (submitAnswerBackground != null) submitAnswerBackground.color = ActionButtonColor;
        if (selectionText != null) selectionText.color = TextColor;
    }

    void ShowAnswerProgress()
    {
        timerText.text = $"已答 {answersSubmitted} / {questionLimit} 題";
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
        ClearWrongPenaltyState();
        submitAnswerButton.interactable = false;
        selectionText.text = "";
        foreach (Button button in answerButtons) button.interactable = false;
        foreach (Button button in answerOptionZoomButtons) button.interactable = false;
        LanBattleTransport.SendDone(localScore);
        if (host)
        {
            battleStatusText.text = "等待對手完成…";
            TryPublishHostResult();
        }
        else
        {
            battleStatusText.text = "等待雙方完成…";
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
        ClearWrongPenaltyState();
        submitAnswerButton.interactable = false;
        selectionText.text = "";
        foreach (Button button in answerButtons) button.interactable = false;
        foreach (Button button in answerOptionZoomButtons) button.interactable = false;
        string outcome = localScore > remoteScore ? "你獲勝！"
            : localScore < remoteScore ? "對手獲勝。" : "平手。";
        resultText.text = outcome + "　" + localNickname + " " + localScore + " 題　／　" + opponentNickname + " " + remoteScore + " 題";
        battleStatusText.text = "對戰結束";
        if (!IsCountMatch) timerText.text = "00:00";
        RefreshScoreText();
    }

    void RefreshScoreText()
    {
        if (scoreText == null) return;
        scoreText.text = localNickname + "　" + localScore + " 題　　—　　" + opponentNickname + "　" + remoteScore + " 題";
    }

    void EndRoom()
    {
        LanBattleTransport.Stop();
        battlePlaying = matchStarted = roomReady = false;
        CloseBattleZoom();
        ClearQuestion();
        pendingImages.Clear();
        images.Clear();
        questionPool.Clear();
        QuestionBank.ClearLanQuestions();
        SetLobbySettingsInteractable(true);
        battlePanel.SetActive(false);
    }

    void CloseDialog()
    {
        if (LanBattleTransport.IsRunning) LanBattleTransport.SendQuit();
        EndRoom();
        lobbyPanel.SetActive(false);
        uiLayoutFix.BringToFront(canvasObject, false);
    }

    void ReturnToLobby(string message, bool notifyPeer = false)
    {
        if (notifyPeer) LanBattleTransport.SendCancel();
        EndRoom();
        lobbyPanel.SetActive(true);
        playerListSignature = null;
        RefreshPlayerList();
        uiLayoutFix.BringToFront(canvasObject, true);
        UpdateLobbySelection();
        hostAddressText.text = "點選右側等待中的房主即可加入，也可手動輸入 IP。";
        lobbyStatusText.text = message;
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
        static int session;
        const string DifferentMode = "請兩人選擇同一側的石像，左側限時，右側限答題數。";
        const string DifferentVersion = "對戰版本不相容，請兩部裝置使用相同版本。";

        public static bool IsRunning { get { lock (sync) return running; } }
        public static bool IsWaitingForPeer { get { lock (sync) return running && listener != null && writer == null; } }

        public static void StartHost(string nickname, int seed, string mode, string settings)
        {
            Stop();
            TcpListener newListener = new TcpListener(IPAddress.Any, NetworkPort);
            newListener.Start(1);
            lock (sync)
            {
                int token = ++session;
                listener = newListener;
                running = true;
                worker = new Thread(() => HostLoop(newListener, token, nickname, seed, mode, settings));
                worker.IsBackground = true;
                worker.Start();
            }
        }

        public static void StartJoin(string address, string nickname, string mode)
        {
            Stop();
            TcpClient newClient = new TcpClient();
            lock (sync)
            {
                int token = ++session;
                client = newClient;
                running = true;
                worker = new Thread(() => JoinLoop(newClient, token, address, nickname, mode));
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

        static void HostLoop(TcpListener activeListener, int token, string nickname, int seed, string mode, string settings)
        {
            TcpClient accepted = null;
            try
            {
                accepted = activeListener.AcceptTcpClient();
                if (!IsCurrent(token)) return;
                SetupStreams(accepted);
                string[] join = (reader.ReadLine() ?? "").Split('|');
                if (join.Length != 3 || join[0] != "JOIN" || join[2] != mode)
                {
                    string error = join.Length == 3 && (join[2] == "TIMED" || join[2] == "QUESTIONS")
                        ? DifferentMode : DifferentVersion;
                    SendLine("ERROR|" + Encode(error));
                    throw new IOException(error);
                }
                SendLine("START|" + seed + "|" + Encode(nickname) + "|" + mode + "|" + settings);
                Enqueue("CONNECTED|" + join[1]);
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

        static void JoinLoop(TcpClient newClient, int token, string address, string nickname, string mode)
        {
            try
            {
                newClient.Connect(address, NetworkPort);
                if (!IsCurrent(token)) return;
                SetupStreams(newClient);
                SendLine("JOIN|" + Encode(nickname) + "|" + mode);
                string start = reader.ReadLine() ?? "";
                if (start.StartsWith("ERROR|", StringComparison.Ordinal)) { Enqueue(start); return; }
                if (!start.StartsWith("START|", StringComparison.Ordinal)) throw new IOException(DifferentVersion);
                Enqueue(start);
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
                if (line == "QUIT") break;
                if (line.StartsWith("DONE|", StringComparison.Ordinal)) Enqueue("REMOTE_" + line);
                else if (line == "READY" || line == "MATCH" || line == "CANCEL" ||
                    line.StartsWith("SCORE|", StringComparison.Ordinal) || line.StartsWith("RESULT|", StringComparison.Ordinal) ||
                    line.StartsWith("NEED|", StringComparison.Ordinal) || line.StartsWith("IMAGE|", StringComparison.Ordinal))
                    Enqueue(line);
            }
        }

        public static void SendScore(int value) => SendLine("SCORE|" + Mathf.Max(0, value));
        public static void SendDone(int value) => SendLine("DONE|" + Mathf.Max(0, value));
        public static void SendResult(int hostScore, int guestScore) => SendLine("RESULT|" + hostScore + "|" + guestScore);
        public static void RequestImage(int index) => SendLine("NEED|" + index);
        public static void SendImage(int index, string encoded) => SendLine("IMAGE|" + index + "|" + encoded);
        public static void SendReady() => SendLine("READY");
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
            }
            lock (queueSync) messages.Clear();
        }
    }
}
