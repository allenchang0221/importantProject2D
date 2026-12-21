using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Home 課堂入口、無限刷題流程與持久化金幣。</summary>
public sealed class InfinitePracticeMode : MonoBehaviour, IJoyConBackHandler
{
    public const string CoinSaveKey = "infinite_practice_coins";
    public static readonly Vector2 HomeSpawnPosition = new Vector2(0f, 23f);
    const string HomeScene = "home";
    const string OutdoorScene = "outDoor";
    const string QuestionScene = "question";
    const string ResultScene = "showIsTrue";
    const string AdviceStatueName = "PF Props - Statue 01";
    const string OutdoorHuntActiveKey = "outdoor_hunt_resume_active";
    const string OutdoorHuntQuestionKey = "outdoor_hunt_resume_question";
    const string OutdoorHuntAnswerKey = "outdoor_hunt_resume_answer";
    const string OutdoorHuntMonsterKey = "outdoor_hunt_resume_monster";
    const string OutdoorHuntXKey = "outdoor_hunt_resume_x";
    const string OutdoorHuntYKey = "outdoor_hunt_resume_y";
    const float StatueInteractionDistance = 2.6f;
    public const int MinimumCoinsToCaptureMonster = 200;
    public static readonly Vector2 ClassroomStatueFallbackPosition = new Vector2(4.25f, -4f);

    static InfinitePracticeMode instance;
    static bool active;
    static bool outdoorHuntSubmitted;
    static bool returningWithFullBackpack;
    static Vector2 practiceReturnPosition;
    static bool hasPracticeReturnPosition;
    static Vector2 classroomStatuePosition = ClassroomStatueFallbackPosition;

    GameObject canvasGO;
    GameObject statueCanvasGO;
    GameObject coinHudGO;
    GameObject practiceExitGO;
    GameObject statueEllipsisGO;
    RectTransform coinHudRect;
    RectTransform practiceExitRect;
    RectTransform statueEllipsisRect;
    Text coinLabel;
    Image coinIcon;
    CanvasGroup fundsToast;
    float fundsToastUntil;
    bool returningForInsufficientFunds;
    Transform classroomStatue;
    Transform playerTransform;
    RectTransform statueCanvasRect;
    RectTransform statueButtonRect;
    GameObject statueButtonGO;
    Font font;

    public static bool IsActive => active;
    public static bool HasPendingOutdoorHunt => PlayerPrefs.GetInt(OutdoorHuntActiveKey, 0) == 1;
    public static char PendingOutdoorHuntAnswer
    {
        get
        {
            if (!HasPendingOutdoorHunt) return 'Z';
            string saved = PlayerPrefs.GetString(OutdoorHuntAnswerKey, "Z");
            return string.IsNullOrEmpty(saved) ? 'Z' : saved[0];
        }
    }
    public static int Coins
    {
        get
        {
            if (!PlayerPrefs.HasKey(CoinSaveKey))
            {
                PlayerPrefs.SetInt(CoinSaveKey, 1000);
                PlayerPrefs.Save();
            }
            return Mathf.Max(0, PlayerPrefs.GetInt(CoinSaveKey, 1000));
        }
    }
    public static Vector2 ClassroomStatuePosition => classroomStatuePosition;
    public bool IsJoyConBackAvailable => active &&
        (SceneManager.GetActiveScene().name == QuestionScene || SceneManager.GetActiveScene().name == ResultScene);
    public int JoyConBackPriority => -1; // Down returns home when no popup is open.
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        ExitToHome();
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        var go = new GameObject("[InfinitePracticeMode]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<InfinitePracticeMode>();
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
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    void Update()
    {
        string sceneName = SceneManager.GetActiveScene().name;
        // 同步或讀檔可能在場景載入後才讓背包滿載。已送出的答案先交給結果頁結算。
        if ((sceneName == OutdoorScene || sceneName == ResultScene ||
             (sceneName == QuestionScene && !outdoorHuntSubmitted)) && ReturnHomeIfBackpackFull()) return;

        // 等圖鑑蓋章結束後再顯示返家提示，避免被圖鑑遮住。
        if (returningForInsufficientFunds && sceneName == HomeScene && !monsterBook.IsStamping)
        {
            returningForInsufficientFunds = false;
            ShowFundsToast();
        }
        if (fundsToast.gameObject.activeSelf)
        {
            float remaining = fundsToastUntil - Time.unscaledTime;
            fundsToast.alpha = Mathf.Clamp01(remaining / 0.3f);
            if (remaining <= 0f) fundsToast.gameObject.SetActive(false);
        }

        if (active && sceneName == QuestionScene &&
            (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetKeyDown(KeyCode.JoystickButton7)))
            ExitToHome();

        if (sceneName == HomeScene)
            UpdateStatueInteraction();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        returningWithFullBackpack = false;
        // Start 的登入與授權完成後，由 startScreen.StartGame 接續狩獵。
        if (scene.name != "start" && HasPendingOutdoorHunt && !outdoorHuntSubmitted)
        {
            ResumeOutdoorHunt();
            if (scene.name != QuestionScene) return;
        }

        bool isHome = scene.name == HomeScene;
        bool isPracticeScene = active && (scene.name == QuestionScene || scene.name == ResultScene);
        statueButtonGO.SetActive(false);
        if (statueEllipsisGO != null) statueEllipsisGO.SetActive(false);
        classroomStatue = null;
        playerTransform = null;
        // 由進入 home 的流程指定落點，避免低金幣存檔覆蓋開局的 (0, 0)。
        if (isHome) SetupClassroomStatue();
        coinHudGO.SetActive(scene.name != "start");
        practiceExitGO.SetActive(isPracticeScene);
        PositionCoinHud(scene.name);
        fundsToast.gameObject.SetActive(false);
        // 只在因金幣不足被送回來時延續提示，低餘額開局或離開無限刷題都不提示。
        if (!isHome) returningForInsufficientFunds = false;
        RefreshCoinLabels();
    }

    public static void Begin()
    {
        GameObject player = GameObject.Find("player");
        if (player != null)
        {
            practiceReturnPosition = player.transform.position;
            hasPracticeReturnPosition = true;
        }
        else
        {
            practiceReturnPosition = HomeSpawnPosition;
            hasPracticeReturnPosition = false;
        }
        active = true;
        backpack.pendingMonster = null;
        showImage.forceQuestion = null;
        SceneManager.LoadScene(QuestionScene);
    }

    public static void BeginOutdoorHunt(string monster, Vector2 returnPosition)
    {
        outdoorHuntSubmitted = false;
        PlayerPrefs.SetInt(OutdoorHuntActiveKey, 1);
        PlayerPrefs.SetString(OutdoorHuntMonsterKey, monster ?? "");
        PlayerPrefs.DeleteKey(OutdoorHuntQuestionKey);
        PlayerPrefs.DeleteKey(OutdoorHuntAnswerKey);
        PlayerPrefs.SetFloat(OutdoorHuntXKey, returnPosition.x);
        PlayerPrefs.SetFloat(OutdoorHuntYKey, returnPosition.y);
        PlayerPrefs.Save();
    }

    public static void SaveOutdoorHuntQuestion(string questionId)
    {
        if (!HasPendingOutdoorHunt || string.IsNullOrEmpty(questionId)) return;
        PlayerPrefs.SetString(OutdoorHuntQuestionKey, questionId);
        PlayerPrefs.Save();
    }

    public static void SaveOutdoorHuntAnswer(char answer)
    {
        if (!HasPendingOutdoorHunt || answer < 'A' || answer > 'D') return;
        PlayerPrefs.SetString(OutdoorHuntAnswerKey, answer.ToString());
        PlayerPrefs.Save();
    }

    public static bool ResumeOutdoorHunt()
    {
        if (!HasPendingOutdoorHunt) return false;
        outdoorHuntSubmitted = false;
        active = false;
        if (ReturnHomeIfBackpackFull()) return true;
        backpack.pendingMonster = PlayerPrefs.GetString(OutdoorHuntMonsterKey, "");
        showImage.forceQuestion = PlayerPrefs.GetString(OutdoorHuntQuestionKey, "");
        playerControl.playerPos = new Vector2(
            PlayerPrefs.GetFloat(OutdoorHuntXKey, HomeSpawnPosition.x),
            PlayerPrefs.GetFloat(OutdoorHuntYKey, HomeSpawnPosition.y));
        if (SceneManager.GetActiveScene().name != QuestionScene)
            SceneManager.LoadScene(QuestionScene);
        return true;
    }

    public static void MarkOutdoorHuntSubmitted()
    {
        if (HasPendingOutdoorHunt) outdoorHuntSubmitted = true;
    }

    public static void ClearOutdoorHunt()
    {
        outdoorHuntSubmitted = false;
        if (!HasPendingOutdoorHunt) return;
        PlayerPrefs.DeleteKey(OutdoorHuntActiveKey);
        PlayerPrefs.DeleteKey(OutdoorHuntQuestionKey);
        PlayerPrefs.DeleteKey(OutdoorHuntAnswerKey);
        PlayerPrefs.DeleteKey(OutdoorHuntMonsterKey);
        PlayerPrefs.DeleteKey(OutdoorHuntXKey);
        PlayerPrefs.DeleteKey(OutdoorHuntYKey);
        PlayerPrefs.Save();
    }

    internal static bool ReturnHomeIfBackpackFull()
    {
        // LoadScene 到下一幀才完成，避免同一幀的按鈕與更新重複要求切場景。
        if (returningWithFullBackpack) return true;
        if (active || !backpack.IsFull) return false;

        ClearOutdoorHunt();
        hasPracticeReturnPosition = false;
        returningWithFullBackpack = true;
        ExitToHome();
        return true;
    }

    public static void ExitToHome()
    {
        active = false;
        backpack.pendingMonster = null;
        showImage.forceQuestion = null;
        playerControl.playerPos = hasPracticeReturnPosition ? practiceReturnPosition : HomeSpawnPosition;
        hasPracticeReturnPosition = false;
        SceneManager.LoadScene(HomeScene);
    }

    public static void ReturnToClassroomForInsufficientFunds()
    {
        if (instance != null) instance.returningForInsufficientFunds = true;
        active = false;
        hasPracticeReturnPosition = false;
        backpack.pendingMonster = null;
        showImage.forceQuestion = null;
        playerControl.playerPos = classroomStatuePosition;
        SceneManager.LoadScene(HomeScene);
    }

    public static bool TrySpendCoins(int amount)
    {
        if (amount < 0 || Coins < amount) return false;
        PlayerPrefs.SetInt(CoinSaveKey, Coins - amount);
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
        if (instance != null) instance.RefreshCoinLabels();
        return true;
    }

    public static void CreditCoins(int amount)
    {
        if (amount <= 0) return;
        long total = (long)Coins + amount;
        PlayerPrefs.SetInt(CoinSaveKey, total > int.MaxValue ? int.MaxValue : (int)total);
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
        if (instance != null) instance.RefreshCoinLabels();
    }

    // 回傳結算後的實際增減，避免餘額觸底或達上限時顯示錯誤的金額。
    public static int AwardAnswer(bool isCorrect)
    {
        int balance = Coins;
        int change = isCorrect ? 100 : active ? 0 : -200;
        long adjusted = (long)balance + change;
        int nextBalance = adjusted < 0 ? 0 : adjusted > int.MaxValue ? int.MaxValue : (int)adjusted;
        PlayerPrefs.SetInt(CoinSaveKey, nextBalance);
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
        if (instance != null)
        {
            instance.RefreshCoinLabels();
            if (!active && nextBalance < MinimumCoinsToCaptureMonster)
                instance.ShowFundsToast(3.5f);
        }
        return nextBalance - balance;
    }

    void BuildUI()
    {
        canvasGO = new GameObject("InfinitePracticeCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 110;
        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        statueCanvasGO = new GameObject("InfinitePracticeStatueCanvas", typeof(RectTransform));
        statueCanvasGO.transform.SetParent(transform, false);
        Canvas statueCanvas = statueCanvasGO.AddComponent<Canvas>();
        statueCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        statueCanvas.sortingOrder = 30;
        CanvasScaler statueScaler = statueCanvasGO.AddComponent<CanvasScaler>();
        statueScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        statueScaler.referenceResolution = new Vector2(1920f, 1080f);
        statueScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        statueCanvasGO.AddComponent<GraphicRaycaster>();
        statueCanvasRect = statueCanvasGO.GetComponent<RectTransform>();

        BuildStatueInteractionButton(statueCanvasGO.transform);
        BuildStatueEllipsis(statueCanvasGO.transform);
        BuildCoinHud(canvasGO.transform);
        BuildPracticeExitButton(canvasGO.transform);
        BuildFundsToast(canvasGO.transform);
    }

    void SetupClassroomStatue()
    {
        GameObject adviceObject = GameObject.Find(AdviceStatueName);
        GameObject playerObject = GameObject.Find("player");
        if (adviceObject == null || playerObject == null)
        {
            Debug.LogWarning("無法建立課堂石像互動：找不到原石像或玩家。");
            return;
        }

        classroomStatue = Instantiate(adviceObject).transform;
        classroomStatue.name = "InfinitePracticeStatue";
        Vector3 advicePosition = adviceObject.transform.position;
        classroomStatue.position = new Vector3(-advicePosition.x, advicePosition.y, advicePosition.z);
        classroomStatuePosition = classroomStatue.position;
        playerTransform = playerObject.transform;
    }

    void BuildStatueInteractionButton(Transform root)
    {
        statueButtonRect = NewRect("InfinitePracticeStatueButton", root);
        statueButtonRect.anchorMin = statueButtonRect.anchorMax = statueButtonRect.pivot = new Vector2(0.5f, 0.5f);
        statueButtonRect.sizeDelta = new Vector2(390f, 76f);
        Image image = statueButtonRect.gameObject.AddComponent<Image>();
        image.color = new Color32(73, 48, 29, 248);
        Button button = statueButtonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(Begin);
        Outline outline = statueButtonRect.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(222, 166, 91, 255);
        outline.effectDistance = new Vector2(3f, -3f);

        Text label = NewText(statueButtonRect, "進入無限刷題", 28, TextAnchor.MiddleCenter,
            new Color32(255, 233, 190, 255));
        Stretch(label.rectTransform);
        statueButtonGO = statueButtonRect.gameObject;
        statueButtonGO.SetActive(false);
    }

    void UpdateStatueInteraction()
    {
        if (classroomStatue == null || playerTransform == null || statueButtonRect == null) return;

        bool near = Vector2.Distance(playerTransform.position, classroomStatue.position) <= StatueInteractionDistance;
        Camera sceneCamera = Camera.main;
        if (sceneCamera == null)
        {
            statueButtonGO.SetActive(false);
            if (statueEllipsisGO != null) statueEllipsisGO.SetActive(false);
            return;
        }

        Renderer statueRenderer = classroomStatue.GetComponentInChildren<Renderer>();
        Vector3 worldPoint = statueRenderer != null
            ? new Vector3(statueRenderer.bounds.center.x, statueRenderer.bounds.max.y + 0.45f, classroomStatue.position.z)
            : classroomStatue.position + Vector3.up * 1.8f;
        Vector3 screenPoint = sceneCamera.WorldToScreenPoint(worldPoint);
        Vector3 viewport = sceneCamera.WorldToViewportPoint(worldPoint);
        bool onScreen = screenPoint.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        bool showButton = onScreen && near;
        bool showEllipsis = onScreen && !near;
        if (statueButtonGO.activeSelf != showButton) statueButtonGO.SetActive(showButton);
        if (statueEllipsisGO != null && statueEllipsisGO.activeSelf != showEllipsis) statueEllipsisGO.SetActive(showEllipsis);
        if (!onScreen) return;

        Vector2 localPoint;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(statueCanvasRect, screenPoint, null, out localPoint))
        {
            Rect bounds = statueCanvasRect.rect;
            RectTransform prompt = showButton ? statueButtonRect : statueEllipsisRect;
            if (prompt == null) return;
            float halfWidth = prompt.rect.width * 0.5f;
            float halfHeight = prompt.rect.height * 0.5f;
            localPoint.y += halfHeight + 16f;
            localPoint.x = Mathf.Clamp(localPoint.x, bounds.xMin + halfWidth + 8f, bounds.xMax - halfWidth - 8f);
            localPoint.y = Mathf.Clamp(localPoint.y, bounds.yMin + halfHeight + 8f, bounds.yMax - halfHeight - 8f);
            prompt.anchoredPosition = localPoint;
        }
    }

    void BuildStatueEllipsis(Transform root)
    {
        statueEllipsisRect = NewRect("StatueEllipsis", root);
        statueEllipsisRect.anchorMin = statueEllipsisRect.anchorMax = statueEllipsisRect.pivot = new Vector2(0.5f, 0.5f);
        statueEllipsisRect.sizeDelta = new Vector2(156f, 48f);
        Image image = statueEllipsisRect.gameObject.AddComponent<Image>();
        image.color = new Color32(54, 36, 24, 250);
        image.raycastTarget = false;
        Outline outline = statueEllipsisRect.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(199, 139, 62, 255);
        outline.effectDistance = new Vector2(3f, -3f);
        Text label = NewText(statueEllipsisRect, "無限刷題", 24, TextAnchor.MiddleCenter, new Color32(221, 175, 109, 255));
        Stretch(label.rectTransform);
        statueEllipsisGO = statueEllipsisRect.gameObject;
        statueEllipsisGO.SetActive(false);
    }

    void BuildCoinHud(Transform root)
    {
        coinHudRect = NewRect("CoinHud", root);
        coinHudRect.anchorMin = coinHudRect.anchorMax = coinHudRect.pivot = new Vector2(1f, 1f);
        coinHudRect.anchoredPosition = new Vector2(-22f, -22f);
        coinHudRect.sizeDelta = new Vector2(120f, 58f);
        Image coinCardImage = coinHudRect.gameObject.AddComponent<Image>();
        coinCardImage.color = new Color32(61, 41, 26, 238);
        coinCardImage.raycastTarget = false;
        RectTransform iconRect = NewRect("CoinIcon", coinHudRect);
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(8f, 0f);
        iconRect.sizeDelta = new Vector2(46f, 46f);
        coinIcon = iconRect.gameObject.AddComponent<Image>();
        coinIcon.sprite = Resources.Load<Sprite>("coinIcon");
        coinIcon.preserveAspect = true;
        coinIcon.raycastTarget = false;
        coinLabel = NewText(coinHudRect, "0", 28, TextAnchor.MiddleLeft, new Color32(244, 203, 128, 255));
        Stretch(coinLabel.rectTransform);
        coinLabel.rectTransform.offsetMin = new Vector2(62f, 0f);
        coinLabel.rectTransform.offsetMax = new Vector2(-14f, 0f);
        coinHudGO = coinHudRect.gameObject;
    }

    void BuildPracticeExitButton(Transform root)
    {
        practiceExitRect = NewRect("ExitPractice", root);
        practiceExitRect.anchorMin = practiceExitRect.anchorMax = practiceExitRect.pivot = new Vector2(1f, 1f);
        practiceExitRect.anchoredPosition = new Vector2(-22f, -92f);
        practiceExitRect.sizeDelta = new Vector2(220f, 54f);
        Image exitImage = practiceExitRect.gameObject.AddComponent<Image>();
        exitImage.color = new Color32(100, 56, 35, 245);
        Button exit = practiceExitRect.gameObject.AddComponent<Button>();
        exit.targetGraphic = exitImage;
        exit.onClick.AddListener(ExitToHome);
        Text exitLabel = NewText(practiceExitRect, "離開無限刷題模式", 22, TextAnchor.MiddleCenter, new Color32(255, 232, 195, 255));
        Stretch(exitLabel.rectTransform);
        practiceExitGO = practiceExitRect.gameObject;
    }

    void BuildFundsToast(Transform root)
    {
        RectTransform rect = NewRect("InsufficientFundsToast", root);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 72f);
        rect.sizeDelta = new Vector2(660f, 78f);
        fundsToast = rect.gameObject.AddComponent<CanvasGroup>();
        fundsToast.blocksRaycasts = false;
        fundsToast.interactable = false;
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = new Color32(54, 33, 19, 242);
        background.raycastTarget = false;
        Text message = NewText(rect, $"金幣不足，至少需要 {MinimumCoinsToCaptureMonster} 枚才能抓捕怪物",
            30, TextAnchor.MiddleCenter, new Color32(255, 218, 138, 255));
        Stretch(message.rectTransform);
        rect.gameObject.SetActive(false);
    }

    void ShowFundsToast(float seconds = 2.5f)
    {
        fundsToastUntil = Time.unscaledTime + seconds;
        fundsToast.alpha = 1f;
        fundsToast.gameObject.SetActive(true);
    }

    public static void ReloadFromPrefs()
    {
        if (instance != null) instance.RefreshCoinLabels();
    }

    void RefreshCoinLabels()
    {
        int balance = Coins;
        if (coinLabel != null)
        {
            coinLabel.text = balance.ToString("N0");
            RectTransform label = coinLabel.rectTransform;
            float width = label.offsetMin.x + Mathf.Ceil(coinLabel.preferredWidth) - label.offsetMax.x;
            coinHudRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(120f, width));
        }
        if (SceneManager.GetActiveScene().name == OutdoorScene && balance < MinimumCoinsToCaptureMonster)
            ShowFundsToast();
    }

    void PositionCoinHud(string sceneName)
    {
        if (coinHudRect == null) return;
        if (sceneName == HomeScene)
        {
            coinHudRect.anchorMin = coinHudRect.anchorMax = coinHudRect.pivot = new Vector2(0.5f, 1f);
            coinHudRect.anchoredPosition = new Vector2(0f, -22f);
        }
        else
        {
            coinHudRect.anchorMin = coinHudRect.anchorMax = coinHudRect.pivot = new Vector2(1f, 1f);
            coinHudRect.anchoredPosition = new Vector2(-22f, -22f);
        }
    }

    Text NewText(Transform parent, string value, int size, TextAnchor alignment, Color color)
    {
        Text text = NewRect("Label", parent).gameObject.AddComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static RectTransform PlaceRect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent);
        PlaceRect(rect, position, size);
        return rect;
    }

    static void PlaceRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
