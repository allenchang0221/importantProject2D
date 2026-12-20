using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 起始畫面（start 場景，非 home）：
/// - 支援使用 Google 帳號登入並透過 Google Drive AppData 自動雲端同步遊戲進度，或以訪客身分僅在本機遊玩。
/// - 進入後允許玩家自訂遊戲暱稱，不強制套用 Google 帳號名稱。
/// </summary>
public class startScreen : MonoBehaviour
{
    const string StartScene = "start";
    const string HomeScene = "home";

    static readonly Color BgTop = new Color(0.14f, 0.085f, 0.05f, 1f);
    static readonly Color CardBg = new Color(0.30f, 0.19f, 0.11f, 0.96f);
    static readonly Color AccountBg = new Color(0.22f, 0.14f, 0.085f, 0.96f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color AccentSub = new Color(0.43f, 0.28f, 0.16f, 1f);
    static readonly Color GoogleBtnBg = new Color(0.97f, 0.95f, 0.91f, 1f);
    static readonly Color GoogleBtnText = new Color(0.18f, 0.14f, 0.11f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color StatusGood = new Color(0.56f, 0.78f, 0.45f, 1f);
    static readonly Color StatusWarn = new Color(0.96f, 0.76f, 0.40f, 1f);
    static readonly Color StatusErr = new Color(1.0f, 0.66f, 0.55f, 1f);

    static startScreen instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[StartScreen]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<startScreen>();
    }

    Font font;
    GameObject canvasGO;

    // 未登入區塊
    GameObject signInSection;
    Button googleSignInButton;
    Text googleSignInLabel;
    Button guestSignInButton;
    GameObject cancelSignInButtonGO;

    // 已登入區塊
    GameObject signedInSection;
    GameObject googleBadgeGO;
    Text accountEmailLabel;
    Text syncBadgeLabel;
    Button syncNowButton;
    Button switchAccountButton;
    Text switchAccountLabel;
    RectTransform switchAccountRect;
    Button signOutButton;
    GameObject nicknameRow;
    InputField nicknameInput;
    Text nicknameError;
    Text currentNicknameLabel;
    Button startButton;
    Text startButtonLabel;
    RectTransform startButtonRect;

    // 共用文字
    Text subtitleLabel;
    Text authFeedbackLabel;

    void Awake()
    {
        GoogleAccountManager.EnsureInstance();
        font = retroPixelTypography.LoadFont();
        BuildUI();
        PlayerNickname.Changed += OnNicknameChanged;
        GoogleAccountManager.StateChanged += RefreshUI;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        PlayerNickname.Changed -= OnNicknameChanged;
        GoogleAccountManager.StateChanged -= RefreshUI;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool active = scene.name == StartScene;
        if (canvasGO != null) canvasGO.SetActive(active);
        if (!active) return;

        GameInput.EnsureEventSystem();

        GameInput.SetImeEnabled(true);
        if (nicknameInput != null) nicknameInput.text = "";
        if (nicknameError != null) nicknameError.text = "";
        RefreshUI();
    }

    void OnNicknameChanged(string _)
    {
        if (nicknameInput != null && !string.IsNullOrEmpty(PlayerNickname.Current))
            nicknameInput.text = "";
        RefreshUI();
    }

    void RefreshUI()
    {
        if (canvasGO == null) return;

        bool signedIn = GoogleAccountManager.IsSignedIn;
        bool isGuest = GoogleAccountManager.IsGuest;
        bool accountReady = GoogleAccountManager.IsAccountReady;
        bool signingIn = GoogleAccountManager.IsSigningIn;
        bool busy = GoogleAccountManager.IsBusy || GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing;
        bool resumeHunt = InfinitePracticeMode.HasPendingOutdoorHunt;

        if (subtitleLabel != null)
        {
            if (!accountReady)
                subtitleLabel.text = "使用 Google 帳號可跨裝置雲端同步，或以訪客身分僅在本機遊玩。";
            else if (resumeHunt)
                subtitleLabel.text = "偵測到未完成狩獵，開始後會接續同一題";
            else if (isGuest)
                subtitleLabel.text = "訪客模式：進度僅儲存在本機，答對題目收服怪獸吧";
            else
                subtitleLabel.text = "答對題目收服怪獸，打造你的學習圖鑑";
        }

        if (signInSection != null) signInSection.SetActive(!accountReady);
        if (signedInSection != null) signedInSection.SetActive(accountReady);

        if (!accountReady)
        {
            if (googleSignInButton != null) googleSignInButton.interactable = !busy;
            if (googleSignInLabel != null)
                googleSignInLabel.text = signingIn ? "等待 Google 授權…" :
                    GoogleAccountManager.NeedsWebSignIn ? "重新登入 Google" : "使用 Google 帳號登入";
            if (guestSignInButton != null) guestSignInButton.interactable = !busy;
            if (cancelSignInButtonGO != null) cancelSignInButtonGO.SetActive(signingIn);
        }
        else
        {
            if (googleBadgeGO != null) googleBadgeGO.SetActive(signedIn);

            float textLeft = signedIn ? 82f : 26f;
            float textRight = signedIn ? -380f : -272f;
            if (accountEmailLabel != null)
            {
                accountEmailLabel.rectTransform.offsetMin = new Vector2(textLeft, 0f);
                accountEmailLabel.rectTransform.offsetMax = new Vector2(textRight, 0f);
                string email = GoogleAccountManager.CurrentEmail;
                accountEmailLabel.text = isGuest
                    ? "訪客模式"
                    : string.IsNullOrEmpty(email) ? "Google 帳號已登入" : email;
            }

            if (syncBadgeLabel != null)
            {
                syncBadgeLabel.rectTransform.offsetMin = new Vector2(textLeft, 0f);
                syncBadgeLabel.rectTransform.offsetMax = new Vector2(textRight, 0f);
                syncBadgeLabel.text = GoogleAccountManager.GetSyncBadgeText();
                if (isGuest)
                {
                    syncBadgeLabel.color = StatusWarn;
                }
                else
                {
                    switch (GoogleAccountManager.CurrentSyncState)
                    {
                        case GoogleAccountManager.SyncState.Synced:
                            syncBadgeLabel.color = StatusGood;
                            break;
                        case GoogleAccountManager.SyncState.Error:
                            syncBadgeLabel.color = StatusErr;
                            break;
                        default:
                            syncBadgeLabel.color = StatusWarn;
                            break;
                    }
                }
            }

            if (syncNowButton != null)
            {
                syncNowButton.gameObject.SetActive(signedIn);
                syncNowButton.interactable = signedIn && !busy && GoogleAccountManager.CurrentSyncState != GoogleAccountManager.SyncState.Syncing;
            }
            if (switchAccountButton != null)
                switchAccountButton.interactable = !busy;
            if (switchAccountLabel != null)
                switchAccountLabel.text = isGuest ? "登入 Google" : "切換帳號";
            if (switchAccountRect != null)
                switchAccountRect.sizeDelta = new Vector2(isGuest ? 136f : 116f, 54f);
            if (signOutButton != null)
                signOutButton.interactable = !busy;

            string nickname = PlayerNickname.Current;
            bool needsNickname = string.IsNullOrEmpty(nickname);

            if (nicknameRow != null) nicknameRow.SetActive(needsNickname);
            if (currentNicknameLabel != null)
            {
                currentNicknameLabel.gameObject.SetActive(!needsNickname);
                currentNicknameLabel.text = $"目前玩家暱稱：{nickname}";
            }

            if (startButtonRect != null)
                startButtonRect.anchoredPosition = new Vector2(0f, needsNickname ? -112f : -62f);
            if (startButton != null)
                startButton.interactable = !busy;
            if (startButtonLabel != null)
                startButtonLabel.text = resumeHunt
                    ? (needsNickname ? "設定暱稱並繼續狩獵" : "繼續狩獵")
                    : (needsNickname ? "設定暱稱並開始遊戲" : "開始遊戲");
        }

        if (authFeedbackLabel != null)
        {
            string err = GoogleAccountManager.LastErrorMessage;
            string status = GoogleAccountManager.LastStatusMessage;
            if (!string.IsNullOrWhiteSpace(err))
            {
                authFeedbackLabel.color = StatusErr;
                authFeedbackLabel.text = err;
            }
            else if (!string.IsNullOrWhiteSpace(status))
            {
                authFeedbackLabel.color = TextDim;
                authFeedbackLabel.text = status;
            }
            else
            {
                authFeedbackLabel.text = "";
            }
        }
    }

    public static void ClearPlayerInputs()
    {
        if (instance == null) return;
        if (instance.nicknameInput != null) instance.nicknameInput.text = "";
        if (instance.nicknameError != null) instance.nicknameError.text = "";
        instance.RefreshUI();
    }

    void OnGuestSignInClicked()
    {
        if (studyGuard.IsBlocked || GoogleAccountManager.IsBusy || GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing) return;
        GoogleAccountManager.SignInAsGuest();
    }

    void StartGame()
    {
        if (studyGuard.IsBlocked || GoogleAccountManager.IsBusy || GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing) return;
        if (!GoogleAccountManager.IsAccountReady)
        {
            GoogleAccountManager.SignIn();
            return;
        }

        if (string.IsNullOrEmpty(PlayerNickname.Current) && !PlayerNickname.TrySave(nicknameInput.text, out _))
        {
            nicknameError.text = "請先輸入自訂玩家暱稱";
            nicknameInput.Select();
            nicknameInput.ActivateInputField();
            return;
        }

        if (InfinitePracticeMode.ResumeOutdoorHunt()) return;
        playerControl.playerPos = new Vector2(0f, 0f);
        SceneManager.LoadScene(HomeScene);
    }

    CanvasGroup canvasGroup;

    void Update()
    {
        if (canvasGroup == null) return;
        bool blocked = GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing;
        if (canvasGroup.interactable == !blocked) return;
        canvasGroup.interactable = !blocked;
        canvasGroup.blocksRaycasts = !blocked;
        if (blocked && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    void BuildUI()
    {
        canvasGO = new GameObject("StartScreenCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 10;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();
        canvasGroup = canvasGO.AddComponent<CanvasGroup>();

        // 全螢幕背景
        var bg = NewUI("Background", canvasGO.transform);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = BgTop;

        // 置中卡片
        var card = NewUI("TitleCard", canvasGO.transform);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(1180f, 700f);
        card.gameObject.AddComponent<Image>().color = CardBg;
        var cardOl = card.gameObject.AddComponent<Outline>();
        cardOl.effectColor = Accent;
        cardOl.effectDistance = new Vector2(3f, -3f);

        var title = NewText(card, Application.productName, 74, TextAnchor.MiddleCenter, TextMain);
        Place(title.rectTransform, 0.06f, 0.94f, 0.78f, 0.95f);

        subtitleLabel = NewText(card, "", 27, TextAnchor.MiddleCenter, TextDim);
        Place(subtitleLabel.rectTransform, 0.06f, 0.94f, 0.69f, 0.78f);

        BuildSignInSection(card);
        BuildSignedInSection(card);

        authFeedbackLabel = NewText(card, "", 22, TextAnchor.MiddleCenter, TextDim);
        Place(authFeedbackLabel.rectTransform, 0.06f, 0.94f, 0.06f, 0.17f);

        canvasGO.SetActive(false);
    }

    void BuildSignInSection(Transform card)
    {
        var section = NewUI("SignInSection", card);
        Stretch(section);
        signInSection = section.gameObject;

        // Google 登入主按鈕
        var btnRect = NewUI("GoogleSignInButton", section);
        btnRect.anchorMin = btnRect.anchorMax = btnRect.pivot = new Vector2(0.5f, 0.5f);
        btnRect.anchoredPosition = new Vector2(0f, 34f);
        btnRect.sizeDelta = new Vector2(600f, 106f);
        var btnImg = btnRect.gameObject.AddComponent<Image>();
        btnImg.color = GoogleBtnBg;
        googleSignInButton = btnRect.gameObject.AddComponent<Button>();
        googleSignInButton.targetGraphic = btnImg;
        googleSignInButton.onClick.AddListener(GoogleAccountManager.SignIn);
        var btnOl = btnRect.gameObject.AddComponent<Outline>();
        btnOl.effectColor = new Color(0.89f, 0.62f, 0.31f, 0.9f);
        btnOl.effectDistance = new Vector2(3f, -3f);

        var iconRect = NewUI("GoogleIcon", btnRect);
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(34f, 0f);
        iconRect.sizeDelta = new Vector2(56f, 56f);
        var iconRaw = iconRect.gameObject.AddComponent<RawImage>();
        iconRaw.texture = MakeGoogleIcon(64);
        iconRaw.raycastTarget = false;

        googleSignInLabel = NewText(btnRect, "使用 Google 帳號登入", 34, TextAnchor.MiddleCenter, GoogleBtnText);
        googleSignInLabel.rectTransform.anchorMin = Vector2.zero;
        googleSignInLabel.rectTransform.anchorMax = Vector2.one;
        googleSignInLabel.rectTransform.offsetMin = new Vector2(92f, 4f);
        googleSignInLabel.rectTransform.offsetMax = new Vector2(-24f, -4f);

        // 訪客登入按鈕（位於 Google 登入按鈕下方，僅於本機儲存進度）
        guestSignInButton = NewButton(section, "訪客登入（僅本機存檔）", AccentSub, OnGuestSignInClicked, 30);
        guestSignInButton.gameObject.name = "GuestSignInButton";
        var guestRect = (RectTransform)guestSignInButton.transform;
        guestRect.anchorMin = guestRect.anchorMax = guestRect.pivot = new Vector2(0.5f, 0.5f);
        guestRect.anchoredPosition = new Vector2(0f, -78f);
        guestRect.sizeDelta = new Vector2(600f, 82f);
        var guestOl = guestSignInButton.gameObject.AddComponent<Outline>();
        guestOl.effectColor = Accent;
        guestOl.effectDistance = new Vector2(2f, -2f);

        // 取消登入按鈕（僅等待瀏覽器回呼時顯示）
        var cancelBtn = NewButton(section, "取消登入", AccentSub, GoogleAccountManager.CancelSignIn, 26);
        var cancelRect = (RectTransform)cancelBtn.transform;
        cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = new Vector2(0.5f, 0.5f);
        cancelRect.anchoredPosition = new Vector2(0f, -168f);
        cancelRect.sizeDelta = new Vector2(220f, 54f);
        var cancelOl = cancelBtn.gameObject.AddComponent<Outline>();
        cancelOl.effectColor = Accent;
        cancelOl.effectDistance = new Vector2(2f, -2f);
        cancelSignInButtonGO = cancelBtn.gameObject;
        cancelSignInButtonGO.SetActive(false);
    }

    void BuildSignedInSection(Transform card)
    {
        var section = NewUI("SignedInSection", card);
        Stretch(section);
        signedInSection = section.gameObject;

        // Google 帳號資訊列
        var bar = NewUI("GoogleAccountBar", section);
        bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0.5f, 0.5f);
        bar.anchoredPosition = new Vector2(0f, 82f);
        bar.sizeDelta = new Vector2(960f, 84f);
        bar.gameObject.AddComponent<Image>().color = AccountBg;
        var barOl = bar.gameObject.AddComponent<Outline>();
        barOl.effectColor = Accent;
        barOl.effectDistance = new Vector2(2f, -2f);

        var badgeIcon = NewUI("GoogleBadge", bar);
        badgeIcon.anchorMin = badgeIcon.anchorMax = badgeIcon.pivot = new Vector2(0f, 0.5f);
        badgeIcon.anchoredPosition = new Vector2(22f, 0f);
        badgeIcon.sizeDelta = new Vector2(44f, 44f);
        var badgeRaw = badgeIcon.gameObject.AddComponent<RawImage>();
        badgeRaw.texture = MakeGoogleIcon(64);
        badgeRaw.raycastTarget = false;
        googleBadgeGO = badgeIcon.gameObject;

        accountEmailLabel = NewText(bar, "", 25, TextAnchor.MiddleLeft, TextMain);
        accountEmailLabel.verticalOverflow = VerticalWrapMode.Truncate;
        accountEmailLabel.resizeTextForBestFit = true;
        accountEmailLabel.resizeTextMinSize = 18;
        accountEmailLabel.resizeTextMaxSize = 25;
        accountEmailLabel.rectTransform.anchorMin = new Vector2(0f, 0.46f);
        accountEmailLabel.rectTransform.anchorMax = new Vector2(1f, 0.94f);
        accountEmailLabel.rectTransform.offsetMin = new Vector2(82f, 0f);
        accountEmailLabel.rectTransform.offsetMax = new Vector2(-380f, 0f);

        syncBadgeLabel = NewText(bar, "", 20, TextAnchor.MiddleLeft, StatusGood);
        syncBadgeLabel.verticalOverflow = VerticalWrapMode.Truncate;
        syncBadgeLabel.rectTransform.anchorMin = new Vector2(0f, 0.06f);
        syncBadgeLabel.rectTransform.anchorMax = new Vector2(1f, 0.48f);
        syncBadgeLabel.rectTransform.offsetMin = new Vector2(82f, 0f);
        syncBadgeLabel.rectTransform.offsetMax = new Vector2(-380f, 0f);

        syncNowButton = NewButton(bar, "立即同步", AccentSub, GoogleAccountManager.SyncNow, 21);
        var syncRect = (RectTransform)syncNowButton.transform;
        syncRect.anchorMin = syncRect.anchorMax = syncRect.pivot = new Vector2(1f, 0.5f);
        syncRect.anchoredPosition = new Vector2(-248f, 0f);
        syncRect.sizeDelta = new Vector2(116f, 54f);

        switchAccountButton = NewButton(bar, "切換帳號", AccentSub, GoogleAccountManager.SwitchAccount, 21);
        switchAccountLabel = switchAccountButton.GetComponentInChildren<Text>();
        if (switchAccountLabel != null)
        {
            switchAccountLabel.resizeTextForBestFit = true;
            switchAccountLabel.resizeTextMinSize = 16;
            switchAccountLabel.resizeTextMaxSize = 21;
        }
        var switchRect = (RectTransform)switchAccountButton.transform;
        switchRect.anchorMin = switchRect.anchorMax = switchRect.pivot = new Vector2(1f, 0.5f);
        switchRect.anchoredPosition = new Vector2(-120f, 0f);
        switchRect.sizeDelta = new Vector2(116f, 54f);
        switchAccountRect = switchRect;

        signOutButton = NewButton(bar, "登出", new Color(0.50f, 0.23f, 0.15f, 1f), GoogleAccountManager.SignOut, 21);
        var signOutRect = (RectTransform)signOutButton.transform;
        signOutRect.anchorMin = signOutRect.anchorMax = signOutRect.pivot = new Vector2(1f, 0.5f);
        signOutRect.anchoredPosition = new Vector2(-20f, 0f);
        signOutRect.sizeDelta = new Vector2(88f, 54f);

        // 首次登入此帳號時顯示自訂玩家暱稱輸入列
        var nameRow = NewUI("NicknameRow", section);
        Stretch(nameRow);
        nicknameRow = nameRow.gameObject;
        var nameLabel = NewText(nameRow, "玩家暱稱", 28, TextAnchor.MiddleLeft, TextMain);
        var nameRect = nameLabel.rectTransform;
        nameRect.anchorMin = nameRect.anchorMax = nameRect.pivot = new Vector2(0.5f, 0.5f);
        nameRect.anchoredPosition = new Vector2(-225f, 2f);
        nameRect.sizeDelta = new Vector2(140f, 60f);

        nicknameInput = NewInput(nameRow, "NicknameInput", $"請輸入自訂暱稱（最多 {PlayerNickname.MaxLength} 字）",
            new Vector2(68f, 2f), new Vector2(450f, 60f));
        nicknameInput.characterLimit = PlayerNickname.MaxLength;

        nicknameError = NewText(nameRow, "", 22, TextAnchor.MiddleCenter, StatusErr);
        var errRect = nicknameError.rectTransform;
        errRect.anchorMin = errRect.anchorMax = errRect.pivot = new Vector2(0.5f, 0.5f);
        errRect.anchoredPosition = new Vector2(0f, -44f);
        errRect.sizeDelta = new Vector2(760f, 34f);
        nicknameInput.onValueChanged.AddListener(_ => nicknameError.text = "");

        // 已有自訂暱稱時顯示目前暱稱提示
        currentNicknameLabel = NewText(section, "", 26, TextAnchor.MiddleCenter, TextMain);
        currentNicknameLabel.resizeTextForBestFit = true;
        currentNicknameLabel.resizeTextMinSize = 18;
        currentNicknameLabel.resizeTextMaxSize = 26;
        var curNickRect = currentNicknameLabel.rectTransform;
        curNickRect.anchorMin = curNickRect.anchorMax = curNickRect.pivot = new Vector2(0.5f, 0.5f);
        curNickRect.anchoredPosition = new Vector2(0f, 14f);
        curNickRect.sizeDelta = new Vector2(920f, 52f);

        // 開始遊戲主按鈕
        startButton = NewButton(section, "開始遊戲", Accent, StartGame, 40);
        startButtonLabel = startButton.GetComponentInChildren<Text>();
        startButtonRect = (RectTransform)startButton.transform;
        startButtonRect.anchorMin = startButtonRect.anchorMax = startButtonRect.pivot = new Vector2(0.5f, 0.5f);
        startButtonRect.anchoredPosition = new Vector2(0f, -62f);
        startButtonRect.sizeDelta = new Vector2(560f, 102f);
        var sol = startButton.gameObject.AddComponent<Outline>();
        sol.effectColor = new Color(0.89f, 0.62f, 0.31f, 0.9f);
        sol.effectDistance = new Vector2(3f, -3f);
    }

    static Texture2D MakeGoogleIcon(int n)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[n * n];

        Color32 blue = new Color32(66, 133, 244, 255);
        Color32 red = new Color32(234, 67, 53, 255);
        Color32 yellow = new Color32(251, 188, 5, 255);
        Color32 green = new Color32(52, 168, 83, 255);
        Color32 clear = new Color32(0, 0, 0, 0);

        float cx = (n - 1) * 0.5f;
        float cy = (n - 1) * 0.5f;
        float outerR = n * 0.45f;
        float innerR = n * 0.25f;
        float barHalf = n * 0.095f;

        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dx = x - cx;
                float dy = y - cy;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float deg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; // -180..180, 0=+x, 90=+y

                Color32 c = clear;
                bool inBar = dx >= 0f && dx <= outerR && Mathf.Abs(dy) <= barHalf;
                if (inBar)
                {
                    c = blue;
                }
                else if (dist >= innerR && dist <= outerR)
                {
                    // 右上角留出 G 的缺口（12°..45°）
                    if (deg > 12f && deg < 46f)
                        c = clear;
                    else if (deg >= 46f && deg < 145f)
                        c = red;
                    else if (deg >= 145f || deg < -145f)
                        c = yellow;
                    else if (deg >= -145f && deg < -42f)
                        c = green;
                    else
                        c = blue;
                }
                px[y * n + x] = c;
            }
        }

        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    InputField NewInput(Transform parent, string name, string hint, Vector2 position, Vector2 size)
    {
        var rect = NewUI(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        var background = rect.gameObject.AddComponent<Image>();
        background.color = new Color(0.96f, 0.91f, 0.79f, 1f);
        var input = rect.gameObject.AddComponent<InputField>();
        input.lineType = InputField.LineType.SingleLine;
        input.targetGraphic = background;
        var value = NewText(rect, "", 27, TextAnchor.MiddleLeft, new Color(0.18f, 0.12f, 0.08f));
        var placeholder = NewText(rect, hint, 24, TextAnchor.MiddleLeft, new Color(0.42f, 0.34f, 0.26f));
        foreach (Text label in new[] { value, placeholder })
        {
            label.supportRichText = false;
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(18f, 8f);
            label.rectTransform.offsetMax = new Vector2(-18f, -8f);
        }
        input.textComponent = value;
        input.placeholder = placeholder;
        return input;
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

    static void Place(RectTransform r, float xMin, float xMax, float yMin, float yMax)
    {
        r.anchorMin = new Vector2(xMin, yMin);
        r.anchorMax = new Vector2(xMax, yMax);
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
        t.supportRichText = true;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    Button NewButton(Transform parent, string label, Color bg, UnityAction onClick, int fontSize)
    {
        var r = NewUI("button", parent);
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
