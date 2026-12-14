using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 起始畫面（start 場景，非 home）：
/// - 首次遊玩時要求設定暱稱，已有暱稱時直接顯示開始遊戲按鈕。
/// - 提供「上傳遊戲資料（複製代碼）」與「下載遊戲資料（還原代碼）」按鈕（已從 home 移到此畫面）。
/// </summary>
public class startScreen : MonoBehaviour, IJoyConBackHandler
{
    const string StartScene = "start";
    const string HomeScene = "home";

    static readonly Color BgTop = new Color(0.14f, 0.085f, 0.05f, 1f);
    static readonly Color CardBg = new Color(0.30f, 0.19f, 0.11f, 0.96f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color AccentSub = new Color(0.43f, 0.28f, 0.16f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);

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
    GameObject nicknameRow;
    InputField nicknameInput;
    Text nicknameError;
    Text startButtonLabel;
    Text subtitleLabel;
    RectTransform startButtonRect;
    GameObject keyDialog;
    InputField passphraseInput;
    Text keyErrorText;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy && keyDialog != null && keyDialog.activeSelf;
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        keyDialog.SetActive(false);
        return true;
    }

    void Awake()
    {
        font = retroPixelTypography.LoadFont();
        BuildUI();
        PlayerNickname.Changed += RefreshNicknamePrompt;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        PlayerNickname.Changed -= RefreshNicknamePrompt;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool active = scene.name == StartScene;
        if (canvasGO != null) canvasGO.SetActive(active);
        if (!active) return;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        Input.imeCompositionMode = IMECompositionMode.Auto;
        RefreshNicknamePrompt(PlayerNickname.Current);
        keyDialog.SetActive(false);
    }

    void RefreshNicknamePrompt(string nickname)
    {
        bool needsNickname = string.IsNullOrEmpty(nickname);
        bool resumeHunt = InfinitePracticeMode.HasPendingOutdoorHunt;
        nicknameInput.text = "";
        nicknameError.text = "";
        nicknameRow.SetActive(needsNickname);
        startButtonRect.anchoredPosition = new Vector2(0f, needsNickname ? -78f : -30f);
        if (startButtonLabel != null)
            startButtonLabel.text = resumeHunt ? needsNickname ? "設定並繼續狩獵" : "繼續狩獵" : "開始遊戲";
        if (subtitleLabel != null)
            subtitleLabel.text = resumeHunt ? "偵測到未完成狩獵，開始後會接續同一題" : "答對題目收服怪獸，打造你的學習圖鑑";
    }

    public static void ClearPlayerInputs()
    {
        GeminiKeyEncryption.SetPassphrase(null);
        if (instance == null) return;
        instance.RefreshNicknamePrompt(PlayerNickname.Current);
        if (instance.passphraseInput != null) instance.passphraseInput.text = "";
        if (instance.keyErrorText != null) instance.keyErrorText.text = "";
        if (instance.keyDialog != null) instance.keyDialog.SetActive(false);
    }

    void StartGame()
    {
        if (studyGuard.IsBlocked) return;
        if (string.IsNullOrEmpty(PlayerNickname.Current) && !PlayerNickname.TrySave(nicknameInput.text, out _))
        {
            nicknameError.text = "請先輸入玩家暱稱";
            nicknameInput.Select();
            nicknameInput.ActivateInputField();
            return;
        }
        keyDialog.SetActive(true);
        passphraseInput.text = "";
        keyErrorText.text = "";
        passphraseInput.ActivateInputField();
    }

    void ConfirmPassphrase()
    {
        string passphrase = passphraseInput.text;
        try
        {
            if (!string.Equals(passphrase, GeminiKeyEncryption.ProductPassphrase, System.StringComparison.Ordinal))
                throw new System.Security.Cryptography.CryptographicException();
            GeminiKeyEncryption.SetPassphrase(passphrase);
            if (GeminiKeyEncryption.HasEncryptedKeyFile())
            {
                string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "gemini_key.enc"));
                string key = GeminiKeyEncryption.Decrypt(System.IO.File.ReadAllText(path));
                if (string.IsNullOrEmpty(key)) throw new System.Security.Cryptography.CryptographicException();
            }
            keyDialog.SetActive(false);
            EnterHome();
        }
        catch
        {
            GeminiKeyEncryption.SetPassphrase(null);
            keyErrorText.text = "產品金鑰錯誤，請重新輸入。";
            passphraseInput.Select();
            passphraseInput.ActivateInputField();
        }
    }

    void EnterHome()
    {
        if (InfinitePracticeMode.ResumeOutdoorHunt()) return;
        playerControl.playerPos = new Vector2(0f, 0f);
        SceneManager.LoadScene(HomeScene);
    }

    void ContinueWithoutProductKey()
    {
        GeminiKeyEncryption.SetPassphrase(null);
        keyDialog.SetActive(false);
        EnterHome();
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

        // 全螢幕背景
        var bg = NewUI("Background", canvasGO.transform);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = BgTop;

        // 置中卡片
        var card = NewUI("TitleCard", canvasGO.transform);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(1140f, 760f);
        card.gameObject.AddComponent<Image>().color = CardBg;
        var cardOl = card.gameObject.AddComponent<Outline>();
        cardOl.effectColor = Accent;
        cardOl.effectDistance = new Vector2(3f, -3f);

        var title = NewText(card, Application.productName, 76, TextAnchor.MiddleCenter, TextMain);
        Place(title.rectTransform, 0.06f, 0.94f, 0.72f, 0.92f);

        subtitleLabel = NewText(card, "答對題目收服怪獸，打造你的學習圖鑑", 30, TextAnchor.MiddleCenter, TextDim);
        Place(subtitleLabel.rectTransform, 0.08f, 0.92f, 0.62f, 0.73f);

        var nameRow = NewUI("NicknameRow", card);
        Stretch(nameRow);
        nicknameRow = nameRow.gameObject;
        var nameLabel = NewText(nameRow, "玩家暱稱", 28, TextAnchor.MiddleLeft, TextMain);
        var nameRect = nameLabel.rectTransform;
        nameRect.anchorMin = nameRect.anchorMax = nameRect.pivot = new Vector2(0.5f, 0.5f);
        nameRect.anchoredPosition = new Vector2(-210f, 58f);
        nameRect.sizeDelta = new Vector2(140f, 68f);
        nicknameInput = NewInput(nameRow, "NicknameInput", $"請輸入暱稱（最多 {PlayerNickname.MaxLength} 字）",
            new Vector2(70f, 58f), new Vector2(420f, 68f));
        nicknameInput.characterLimit = PlayerNickname.MaxLength;
        nicknameError = NewText(nameRow, "", 23, TextAnchor.MiddleCenter, new Color32(255, 179, 141, 255));
        Place(nicknameError.rectTransform, 0.15f, 0.85f, 0.475f, 0.525f);
        nicknameInput.onValueChanged.AddListener(_ => nicknameError.text = "");

        // 開始遊戲主按鈕
        var startBtn = NewButton(card, "開始遊戲", Accent, StartGame, 42);
        startButtonLabel = startBtn.GetComponentInChildren<Text>();
        startButtonRect = (RectTransform)startBtn.transform;
        startButtonRect.anchorMin = startButtonRect.anchorMax = startButtonRect.pivot = new Vector2(0.5f, 0.5f);
        startButtonRect.sizeDelta = new Vector2(560f, 108f);
        var sol = startBtn.gameObject.AddComponent<Outline>();
        sol.effectColor = new Color(0.89f, 0.62f, 0.31f, 0.9f);
        sol.effectDistance = new Vector2(3f, -3f);

        // 上傳 / 下載遊戲資料按鈕（從 home 移到此處）
        var uploadBtn = NewIconButton(card, "上傳遊戲資料", "複製代碼並清除紀錄", AccentSub,
            saveCode.MakeIcon(64, TextMain, true), saveCode.ShowUpload);
        var urt = (RectTransform)uploadBtn.transform;
        urt.anchorMin = urt.anchorMax = urt.pivot = new Vector2(0.5f, 0.5f);
        urt.anchoredPosition = new Vector2(-220f, -210f);
        urt.sizeDelta = new Vector2(410f, 112f);

        var downloadBtn = NewIconButton(card, "下載遊戲資料", "貼上存檔代碼還原", AccentSub,
            saveCode.MakeIcon(64, TextMain, false), saveCode.ShowRestore);
        var drt = (RectTransform)downloadBtn.transform;
        drt.anchorMin = drt.anchorMax = drt.pivot = new Vector2(0.5f, 0.5f);
        drt.anchoredPosition = new Vector2(220f, -210f);
        drt.sizeDelta = new Vector2(410f, 112f);

        var note = NewText(card, "提示：複製存檔代碼（上傳）後，會自動清除目前的本機玩家紀錄", 22, TextAnchor.MiddleCenter, TextDim);
        Place(note.rectTransform, 0.06f, 0.94f, 0.04f, 0.13f);

        BuildKeyDialog();
        canvasGO.SetActive(false);
    }

    void BuildKeyDialog()
    {
        keyDialog = new GameObject("ProductKeyDialog", typeof(RectTransform));
        keyDialog.transform.SetParent(canvasGO.transform, false);
        var shade = keyDialog.AddComponent<Image>();
        shade.color = new Color(0f, 0f, 0f, 0.72f);
        Stretch((RectTransform)keyDialog.transform);

        var panel = NewUI("Panel", keyDialog.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(760f, 560f);
        panel.gameObject.AddComponent<Image>().color = new Color(CardBg.r, CardBg.g, CardBg.b, 1f);
        var heading = NewText(panel, "產品金鑰", 42, TextAnchor.MiddleCenter, TextMain);
        Place(heading.rectTransform, 0.06f, 0.94f, 0.80f, 0.95f);
        var hint = NewText(panel, "輸入可享有完整功能", 24, TextAnchor.MiddleCenter, TextDim);
        Place(hint.rectTransform, 0.06f, 0.94f, 0.65f, 0.78f);

        passphraseInput = NewInput(panel, "PassphraseInput", "請輸入產品金鑰",
            new Vector2(0f, 20f), new Vector2(600f, 74f));
        passphraseInput.onValueChanged.AddListener(_ => passphraseInput.ForceLabelUpdate());

        keyErrorText = NewText(panel, "", 22, TextAnchor.MiddleCenter, new Color(1f, 0.48f, 0.34f));
        Place(keyErrorText.rectTransform, 0.08f, 0.92f, 0.22f, 0.29f);
        var skip = NewButton(panel, "不輸入繼續", AccentSub, ContinueWithoutProductKey, 24);
        var skipRect = (RectTransform)skip.transform;
        skipRect.anchorMin = skipRect.anchorMax = skipRect.pivot = new Vector2(0.5f, 0.5f);
        skipRect.anchoredPosition = new Vector2(0f, -70f);
        skipRect.sizeDelta = new Vector2(560f, 58f);
        var confirm = NewButton(panel, "確認並進入", Accent, ConfirmPassphrase, 28);
        var confirmRect = (RectTransform)confirm.transform;
        confirmRect.anchorMin = confirmRect.anchorMax = confirmRect.pivot = new Vector2(0.5f, 0.5f);
        confirmRect.anchoredPosition = new Vector2(150f, -220f);
        confirmRect.sizeDelta = new Vector2(270f, 72f);
        var cancel = NewButton(panel, "取消", AccentSub, () => keyDialog.SetActive(false), 28);
        var cancelRect = (RectTransform)cancel.transform;
        cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = new Vector2(0.5f, 0.5f);
        cancelRect.anchoredPosition = new Vector2(-150f, -220f);
        cancelRect.sizeDelta = new Vector2(230f, 72f);
        keyDialog.SetActive(false);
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
        var value = NewText(rect, "", 28, TextAnchor.MiddleLeft, new Color(0.18f, 0.12f, 0.08f));
        var placeholder = NewText(rect, hint, 26, TextAnchor.MiddleLeft, new Color(0.42f, 0.34f, 0.26f));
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

    Button NewIconButton(Transform parent, string title, string subtitle, Color bg, Texture2D iconTex, UnityAction onClick)
    {
        var r = NewUI("DataButton", parent);
        var img = r.gameObject.AddComponent<Image>();
        img.color = bg;
        var b = r.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(onClick);
        var ol = r.gameObject.AddComponent<Outline>();
        ol.effectColor = Accent;
        ol.effectDistance = new Vector2(2f, -2f);

        var icon = NewUI("Icon", r);
        icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0f, 0.5f);
        icon.anchoredPosition = new Vector2(22f, 0f);
        icon.sizeDelta = new Vector2(54f, 54f);
        var ri = icon.gameObject.AddComponent<RawImage>();
        ri.texture = iconTex;
        ri.raycastTarget = false;

        var t1 = NewText(r, title, 28, TextAnchor.LowerLeft, TextMain);
        t1.rectTransform.anchorMin = new Vector2(0f, 0.48f);
        t1.rectTransform.anchorMax = new Vector2(1f, 0.92f);
        t1.rectTransform.offsetMin = new Vector2(92f, 0f);
        t1.rectTransform.offsetMax = new Vector2(-14f, 0f);

        var t2 = NewText(r, subtitle, 20, TextAnchor.UpperLeft, TextDim);
        t2.rectTransform.anchorMin = new Vector2(0f, 0.08f);
        t2.rectTransform.anchorMax = new Vector2(1f, 0.48f);
        t2.rectTransform.offsetMin = new Vector2(92f, 0f);
        t2.rectTransform.offsetMax = new Vector2(-14f, 0f);

        return b;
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
