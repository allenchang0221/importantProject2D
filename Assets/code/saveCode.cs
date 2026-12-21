using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 起始畫面的上傳及下載視窗，使用 SaveCodeCodec 產生壓縮還原碼，並相容舊版代碼。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class saveCode : MonoBehaviour, IJoyConBackHandler
{
    static readonly string[] visibleScenes = Array.Empty<string>();

    // 要打包的 PlayerPrefs 鍵（和 monsterBook / questionHistory / backpack 用的一樣）
    const string KeyDex = "monster_dex";
    const string KeyHistory = "question_history";
    const string KeyBackpack = "backpack_monsters";
    const string KeyPet = petSystem.SaveKey;
    const string KeySubjectSelection = "question_subjects";
    const string LegacyKeySubjectSelection = "question_subject";
    const string KeyBackup = "save_code_backup";   // 還原前自動備份的舊紀錄

    [Serializable]
    public class SaveData
    {
        public int version = 5;
        public string created;     // 產生代碼的時間
        public string nickname;    // 舊代碼無此欄位，還原時保留本機暱稱
        public string dex;         // 圖鑑：怪物名稱以 | 分隔
        public string history;     // 做題紀錄：每行 題目\t作答\t正解\tticks
        public string backpack;    // 背包：怪物名稱以 | 分隔
        public string pet;         // 跟隨寵物：怪物圖檔名
        public int coins;          // 無限刷題金幣
        public int totalCorrect;   // 累計答對題數（排行榜與統計用）
        public int totalAnswered;  // 累計已作答題數
        public long accountCreatedUtcTicks; // 遊戲帳號建立時間（UTC ticks）
        public string customQuestions; // 裝置匯入的自訂題庫 JSON
        public string subjectSelection; // 科目／自訂題庫篩選
        public string legacySubjectSelection;
    }

    // ───────────── 代碼 產生 / 解析 ─────────────
    public static SaveData Collect()
    {
        string customQuestions = CustomQuestionBankStore.ReadPersistentDataJson();
        if (!CustomQuestionBankStore.IsValidPersistentDataJson(customQuestions))
            throw new InvalidDataException("裝置上的自訂題庫 JSON 格式不正確，為避免漏掉題庫，沒有產生存檔代碼。");

        return new SaveData
        {
            created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            nickname = PlayerNickname.Current,
            dex = PlayerPrefs.GetString(KeyDex, ""),
            history = PlayerPrefs.GetString(KeyHistory, ""),
            backpack = PlayerPrefs.GetString(KeyBackpack, ""),
            pet = PlayerPrefs.GetString(KeyPet, ""),
            coins = InfinitePracticeMode.Coins,
            totalCorrect = questionHistory.TotalCorrectCount,
            totalAnswered = questionHistory.TotalAnsweredCount,
            accountCreatedUtcTicks = PlayerNickname.AccountCreatedUtcTicks,
            customQuestions = customQuestions,
            subjectSelection = PlayerPrefs.HasKey(KeySubjectSelection)
                ? PlayerPrefs.GetString(KeySubjectSelection, "")
                : PlayerPrefs.GetString(LegacyKeySubjectSelection, "全部科目"),
            legacySubjectSelection = PlayerPrefs.GetString(LegacyKeySubjectSelection, "全部科目"),
        };
    }

    public static string Encode(SaveData d) => SaveCodeCodec.Encode(d);

    /// <summary>把代碼解回資料；代碼格式不對時回傳 null。</summary>
    public static SaveData Decode(string code)
    {
        try
        {
            SaveData data = SaveCodeCodec.Decode(code);
            if (data == null) return null;
            if (data.version >= 2 &&
                (data.customQuestions == null || !CustomQuestionBankStore.IsValidPersistentDataJson(data.customQuestions))) return null;
            return data;
        }
        catch { return null; }
    }

    /// <summary>把資料寫回 PlayerPrefs 和裝置題庫，並讓各資料系統重新讀取。</summary>
    public static void Apply(SaveData d)
    {
        if (d == null) throw new ArgumentNullException(nameof(d));
        // 還原前先把目前的紀錄做成代碼備份起來，萬一貼錯還找得回來
        PlayerPrefs.SetString(KeyBackup, Encode(Collect()));
        if (d.version >= 2)
        {
            CustomQuestionBankStore.RestorePersistentDataJson(d.customQuestions ?? "");
            PlayerPrefs.SetInt(InfinitePracticeMode.CoinSaveKey, Mathf.Max(0, d.coins));
            PlayerPrefs.SetString(KeySubjectSelection, d.subjectSelection ?? "全部科目");
            PlayerPrefs.SetString(LegacyKeySubjectSelection, d.legacySubjectSelection ?? d.subjectSelection ?? "全部科目");
        }
        PlayerPrefs.SetString(KeyDex, d.dex ?? "");
        PlayerPrefs.SetString(KeyHistory, d.history ?? "");
        PlayerPrefs.DeleteKey(questionHistory.CorrectCountsSaveKey);
        questionHistory.CountFromHistoryString(d.history ?? "", out int historyCorrect, out int historyAnswered);
        int restoredCorrect = Mathf.Max(Mathf.Max(0, d.totalCorrect), historyCorrect);
        int restoredAnswered = Mathf.Max(Mathf.Max(0, d.totalAnswered), Mathf.Max(historyAnswered, restoredCorrect));
        PlayerPrefs.SetInt(questionHistory.TotalCorrectSaveKey, restoredCorrect);
        PlayerPrefs.SetInt(questionHistory.TotalAnsweredSaveKey, restoredAnswered);
        PlayerPrefs.SetString(KeyBackpack, d.backpack ?? "");
        PlayerPrefs.DeleteKey(backpack.PendingStampsKey);
        PlayerPrefs.SetString(KeyPet, d.pet ?? "");
        if (!string.IsNullOrWhiteSpace(d.nickname)) PlayerNickname.TrySave(d.nickname, out _);
        PlayerNickname.RestoreAccountCreatedUtcTicks(d.version >= 5 ? d.accountCreatedUtcTicks : 0, d.history);
        PlayerPrefs.Save();
        backpack.ReloadFromPrefs();
        questionHistory.ReloadFromPrefs();
        monsterBook.ReloadFromPrefs();
        petSystem.ReloadFromPrefs();
        GoogleAccountManager.NotifyLocalDataChanged(immediate: true);
    }

    /// <summary>清除所有本機玩家資料與純文字金鑰；保留 gemini_key.enc 加密檔。</summary>
    public static bool ClearRecords()
    {
        // 題庫存在獨立檔案，需在清除玩家設定檔識別碼之前處理。
        CustomQuestionBankStore.ClearForPlayerReset();
        PlayerPrefs.DeleteAll();
        PlayerPrefs.Save();
        homeSubjectSelector.ResetForPlayerDataClear();
        backpack.ReloadFromPrefs();
        questionHistory.ReloadFromPrefs();
        monsterBook.ReloadFromPrefs();
        petSystem.ReloadFromPrefs();
        createMonster.monstersPos.Clear();
        studyGuard.ClearForPlayerReset();
        GoogleAccountManager.OnLocalRecordsClearedBySaveCode();
        startScreen.ClearPlayerInputs();
        return ClearPlaintextKey();
    }

    static bool ClearPlaintextKey()
    {
        bool plaintextKeyCleared = true;
        try
        {
            string plainKeyPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", aiFeedBack.LocalKeyFileName));
            if (File.Exists(plainKeyPath)) File.Delete(plainKeyPath);
        }
        catch (Exception ex)
        {
            plaintextKeyCleared = false;
            Debug.LogWarning($"Could not clear the plaintext Gemini key file: {ex.Message}");
        }
        return plaintextKeyCleared;
    }

    /// <summary>手動存檔代碼介面已停用（改用 Google 雲端同步）。</summary>
    public static void ShowUpload() { }

    /// <summary>手動存檔代碼介面已停用（改用 Google 雲端同步）。</summary>
    public static void ShowRestore() { }

    static int CountItems(string s, char sep) =>
        string.IsNullOrEmpty(s) ? 0 : s.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries).Length;

    static string SubjectSelectionSummary(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "全部科目") return "全部科目";
        return "已選 " + CountItems(value, '|') + " 個題庫";
    }

    static string DataSummary(SaveData data, string indent = "")
    {
        string summary = $"圖鑑 {CountItems(data.dex, '|')} 隻　·　做題紀錄 {CountItems(data.history, '\n')} 筆　·　背包 {CountItems(data.backpack, '|')} 隻";
        if (data.version >= 2)
            summary += $"\n{indent}金幣 {Mathf.Max(0, data.coins)}　·　自訂題庫 {CustomQuestionBankStore.CountPersistentBanks(data.customQuestions)} 庫／{CustomQuestionBankStore.CountPersistentQuestions(data.customQuestions)} 題　·　篩選 {SubjectSelectionSummary(data.subjectSelection)}";
        return summary;
    }

    // ───────────── 自動建立 ─────────────
    static saveCode instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[SaveCode]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<saveCode>();
    }

    // ───────────── 外觀（和做題紀錄一致） ─────────────
    static readonly Vector2 WindowSize = new Vector2(1360f, 880f);
    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color Good = new Color(0.48f, 0.66f, 0.39f, 1f);
    static readonly Color Bad = new Color(0.76f, 0.31f, 0.22f, 1f);
    static readonly Color Warn = new Color(0.86f, 0.61f, 0.22f, 1f);

    Font font;
    GameObject canvasGO, openButtonGO, panelGO;
    GameObject restoreButtonGO, restorePanelGO;
    InputField pasteField;
    Text restoreStatus, restoreWarning, restoreLabel;
    SaveData pending;          // 目前貼上、解析成功的資料
    bool confirming;           // 已按過一次「還原」，等待確認
    float reloadAt;
    InputField codeField;
    Text summaryText, copyLabel;
    string currentCode = "";
    string customQuestionsAtPreview;
    float copiedUntil;
    bool clearedThisOpen;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy &&
        ((restorePanelGO != null && restorePanelGO.activeSelf) || (panelGO != null && panelGO.activeSelf));
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        if (restorePanelGO != null && restorePanelGO.activeSelf) CloseRestore();
        else ClosePanel();
        return true;
    }

    void Awake()
    {
        font = retroPixelTypography.LoadFont();
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ClosePanel();
        CloseRestore();
        bool visible = visibleScenes.Contains(scene.name);
        canvasGO.SetActive(visible);
        if (openButtonGO != null) openButtonGO.SetActive(false);
        if (restoreButtonGO != null) restoreButtonGO.SetActive(false);
        if (visible) GameInput.EnsureEventSystem();
    }

    void Update()
    {
        if (reloadAt > 0f && Time.unscaledTime > reloadAt)
        {
            reloadAt = 0f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);   // 重新載入，讓所有畫面顯示還原後的紀錄
            return;
        }
        if (canvasGO.activeSelf && restorePanelGO.activeSelf && GameInput.GetKeyDown(KeyCode.Escape)) CloseRestore();
        if (!canvasGO.activeSelf || !panelGO.activeSelf) return;
        if (GameInput.GetKeyDown(KeyCode.Escape)) ClosePanel();
        if (copiedUntil > 0f && Time.unscaledTime > copiedUntil)
        {
            copiedUntil = 0f;
            copyLabel.text = "複製代碼並清除紀錄";
        }
    }

    public void OpenPanel()
    {
        if (restorePanelGO.activeSelf) CloseRestore();
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        canvasGO.SetActive(true);
        clearedThisOpen = false;
        copiedUntil = 0f;
        try
        {
            var d = Collect();
            currentCode = Encode(d);
            customQuestionsAtPreview = d.customQuestions;
            codeField.text = currentCode;
            SetMessage(summaryText, DataSummary(d) +
                $"\n<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>代碼長度 {currentCode.Length} 字　·　產生時間 {d.created}</color>");
            copyLabel.text = "複製代碼並清除紀錄";
            copyLabel.transform.parent.GetComponent<Button>().interactable = true;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            currentCode = "";
            codeField.text = "";
            SetMessage(summaryText, $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>無法讀取完整玩家資料，因此沒有產生可搬移代碼。\n{e.Message}</color>");
            copyLabel.text = "無法複製";
            copyLabel.transform.parent.GetComponent<Button>().interactable = false;
        }
        panelGO.SetActive(true);
    }

    void ClosePanel()
    {
        customQuestionsAtPreview = null;
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        if (panelGO != null) panelGO.SetActive(false);
    }

    // ───────────── 還原 ─────────────
    public void OpenRestore()
    {
        if (panelGO.activeSelf) ClosePanel();
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        canvasGO.SetActive(true);
        pasteField.text = "";
        pending = null;
        confirming = false;
        UpdateRestoreState();
        restorePanelGO.SetActive(true);
        pasteField.ActivateInputField();
    }

    void CloseRestore()
    {
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        if (restorePanelGO != null) restorePanelGO.SetActive(false);
    }

    void PasteFromClipboard()
    {
        pasteField.text = GUIUtility.systemCopyBuffer ?? "";
    }

    void OnPasteChanged(string _)
    {
        confirming = false;
        string t = pasteField.text.Trim();
        pending = t.Length == 0 ? null : Decode(t);
        UpdateRestoreState();
    }

    void UpdateRestoreState(string error = null)
    {
        string t = pasteField.text.Trim();
        string dim = ColorUtility.ToHtmlStringRGB(TextDim);
        string status;
        if (t.Length == 0)
            status = $"<color=#{dim}>貼上後可比對存檔與目前的玩家資料。</color>";
        else if (pending == null)
            status = $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>代碼不完整或有誤，請重新複製整段代碼，保留原字和開頭。</color>";
        else
        {
            const string indent = "　　　　　";
            string currentSummary;
            try { currentSummary = DataSummary(Collect(), indent); }
            catch { currentSummary = "自訂題庫目前無法讀取，不能建立完整備份"; }
            status =
                $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 代碼正確</color>　產生時間 {pending.created}\n" +
                $"代碼內容：{DataSummary(pending, indent)}\n" +
                (pending.version < 2 ? $"<color=#{dim}>舊版代碼會保留本機的金幣、自訂題庫與科目篩選。</color>\n" : "") +
                $"<color=#{dim}>目前資料：{currentSummary}</color>";
        }
        if (!string.IsNullOrEmpty(error))
            status = $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>還原失敗：{error}</color>\n" + status;
        SetMessage(restoreStatus, status);
        restoreLabel.text = confirming ? "確定覆蓋並還原" : "還原紀錄";
        restoreLabel.transform.parent.GetComponent<Image>().color = confirming ? Bad : (pending != null ? Accent : new Color(0.38f, 0.25f, 0.15f, 1f));
        restoreLabel.transform.parent.GetComponent<Button>().interactable = pending != null;
        restoreWarning.text = "";
        if (confirming && pending != null)
        {
            string replacedData = pending.version >= 2 ? "圖鑑、做題紀錄、背包、金幣與科目篩選" : "圖鑑、做題紀錄與背包";
            if (!string.IsNullOrWhiteSpace(pending.nickname)) replacedData = "暱稱、" + replacedData;
            restoreWarning.text = $"將覆蓋本機的{replacedData}。\n" +
                (pending.version >= 2 ? "自訂題庫會合併，保留既有題目。" : "") + "請再按一次「確定覆蓋並還原」。";
        }
    }

    void DoRestore()
    {
        if (pending == null) return;
        if (!confirming) { confirming = true; UpdateRestoreState(); return; }
        try
        {
            Apply(pending);
            confirming = false;
            restoreWarning.text = "";
            SetMessage(restoreStatus, $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 已還原！畫面即將重新載入…</color>");
            restoreLabel.transform.parent.GetComponent<Button>().interactable = false;
            reloadAt = Time.unscaledTime + 1.2f;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            confirming = false;
            UpdateRestoreState(e.Message);
        }
    }

    string ClearRecordsSucceededMessage()
    {
        if (!clearedThisOpen)
            return $"<color=#{ColorUtility.ToHtmlStringRGB(Warn)}>已複製代碼，但純文字金鑰檔未能清除；請檢查檔案權限後再按一次。</color>\n" +
                   $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>本機玩家資料已清除，加密金鑰檔 gemini_key.enc 已保留。</color>";
        return $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 已複製代碼並清除本機玩家資料。</color>\n" +
               $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>請妥善保存代碼，下次可在起始畫面點「下載遊戲資料」還原。</color>";
    }

    void CopyCode()
    {
        if (string.IsNullOrEmpty(currentCode)) return;
        try
        {
            // 編輯器可在預覽開啟時匯入題庫，複製前同步更新代碼。
            if (customQuestionsAtPreview != null &&
                customQuestionsAtPreview != CustomQuestionBankStore.ReadPersistentDataJson())
            {
                OpenPanel();
                if (string.IsNullOrEmpty(currentCode)) return;
            }
            GUIUtility.systemCopyBuffer = currentCode;
            if (GUIUtility.systemCopyBuffer != currentCode)
            {
                SetMessage(summaryText, "無法完整複製存檔代碼，請重新複製。");
                return;
            }
            if (!clearedThisOpen)
            {
                clearedThisOpen = customQuestionsAtPreview != null ? ClearRecords() : ClearPlaintextKey();
                customQuestionsAtPreview = null;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetMessage(summaryText, "未能完成複製與清除。請先保存下方的存檔代碼，再重試。");
            return;
        }
        SetMessage(summaryText, ClearRecordsSucceededMessage());
        copyLabel.text = clearedThisOpen ? "✓ 已複製並清除紀錄！" : "已複製，重試清除金鑰";
        copiedUntil = Time.unscaledTime + 2.5f;
        codeField.ActivateInputField();
        codeField.selectionAnchorPosition = 0;
        codeField.selectionFocusPosition = currentCode.Length;
    }

    // ───────────── 建立 UI ─────────────
    void BuildUI()
    {
        canvasGO = new GameObject("SaveCodeCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 125;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 右上角小按鈕（「做題紀錄」下方），只有上傳圖示
        var open = NewUI("SaveCodeButton", root);
        open.anchorMin = open.anchorMax = open.pivot = new Vector2(1f, 1f);
        open.anchoredPosition = new Vector2(-30f, -230f);
        open.sizeDelta = new Vector2(80f, 80f);
        var oImg = open.gameObject.AddComponent<Image>();
        oImg.color = new Color(0.43f, 0.28f, 0.16f, 1f);
        var oBtn = open.gameObject.AddComponent<Button>();
        oBtn.targetGraphic = oImg;
        oBtn.onClick.AddListener(OpenPanel);
        var ol = open.gameObject.AddComponent<Outline>();
        ol.effectColor = Accent;
        ol.effectDistance = new Vector2(3f, -3f);
        var icon = NewUI("icon", open);
        Stretch(icon);
        icon.offsetMin = new Vector2(14f, 14f); icon.offsetMax = new Vector2(-14f, -14f);
        var iconImg = icon.gameObject.AddComponent<RawImage>();
        iconImg.texture = MakeIcon(64, TextMain, true);
        iconImg.raycastTarget = false;
        openButtonGO = open.gameObject;

        // 遮罩（點外面關閉）
        var dim = NewUI("SaveCodePanel", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 視窗
        var win = NewUI("window", dim);
        win.anchorMin = win.anchorMax = win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = WindowSize;
        win.gameObject.AddComponent<Image>().color = PanelBg;
        var winEdge = win.gameObject.AddComponent<Outline>();
        winEdge.effectColor = Accent;
        winEdge.effectDistance = new Vector2(3f, -3f);

        var title = NewText(win, "我的存檔代碼", 46, TextAnchor.MiddleLeft, TextMain);
        Place(title.rectTransform, 0f, 0.7f, 1f, 1f, 50f, 0f, -90f, -20f);

        var close = NewButton(win, "X", new Color(0.58f, 0.22f, 0.13f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        var desc = NewText(win, "複製後會清除本機玩家資料，包含自訂題庫。請完整保存代碼，勿轉換繁簡體。", 25, TextAnchor.MiddleLeft, Warn);
        Place(desc.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -144f, -96f);

        var summaryArea = NewUI("SaveSummary", win);
        Place(summaryArea, 0f, 1f, 1f, 1f, 50f, -50f, -304f, -160f);
        summaryText = NewMessageArea(summaryArea);

        // 代碼框：唯讀的 InputField，可以框選、Ctrl+C
        var box = NewUI("CodeBox", win);
        Place(box, 0f, 1f, 0f, 1f, 50f, -50f, 150f, -322f);
        box.gameObject.AddComponent<RectMask2D>();
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = new Color(0.08f, 0.05f, 0.03f, 0.35f);
        var text = NewText(box, "", 22, TextAnchor.UpperLeft, new Color(0.95f, 0.88f, 0.74f, 1f));
        text.supportRichText = false;
        text.raycastTarget = true;
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(20f, 16f); text.rectTransform.offsetMax = new Vector2(-20f, -16f);
        codeField = box.gameObject.AddComponent<InputField>();
        codeField.textComponent = text;
        codeField.targetGraphic = boxImg;
        codeField.lineType = InputField.LineType.MultiLineSubmit;
        codeField.readOnly = true;
        codeField.caretWidth = 2;
        codeField.selectionColor = new Color(0.78f, 0.48f, 0.23f, 0.45f);

        // 複製按鈕
        var copy = NewButton(win, "複製代碼", Accent, CopyCode, 36);
        var cpr = (RectTransform)copy.transform;
        cpr.anchorMin = cpr.anchorMax = cpr.pivot = new Vector2(0.5f, 0f);
        cpr.anchoredPosition = new Vector2(0f, 45f);
        cpr.sizeDelta = new Vector2(560f, 84f);
        copyLabel = copy.GetComponentInChildren<Text>();

        panelGO.SetActive(false);
        BuildRestoreUI(root);
    }

    void BuildRestoreUI(Transform root)
    {
        // 「上傳」按鈕下方：下載圖示 = 貼上代碼還原
        var open = NewUI("RestoreCodeButton", root);
        open.anchorMin = open.anchorMax = open.pivot = new Vector2(1f, 1f);
        open.anchoredPosition = new Vector2(-30f, -330f);
        open.sizeDelta = new Vector2(80f, 80f);
        var oImg = open.gameObject.AddComponent<Image>();
        oImg.color = new Color(0.43f, 0.28f, 0.16f, 1f);
        var oBtn = open.gameObject.AddComponent<Button>();
        oBtn.targetGraphic = oImg;
        oBtn.onClick.AddListener(OpenRestore);
        var ol = open.gameObject.AddComponent<Outline>();
        ol.effectColor = Accent;
        ol.effectDistance = new Vector2(3f, -3f);
        var icon = NewUI("icon", open);
        Stretch(icon);
        icon.offsetMin = new Vector2(14f, 14f); icon.offsetMax = new Vector2(-14f, -14f);
        var iconImg = icon.gameObject.AddComponent<RawImage>();
        iconImg.texture = MakeIcon(64, TextMain, false);
        iconImg.raycastTarget = false;
        restoreButtonGO = open.gameObject;

        var dim = NewUI("RestoreCodePanel", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(CloseRestore);
        restorePanelGO = dim.gameObject;

        var win = NewUI("window", dim);
        win.anchorMin = win.anchorMax = win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = WindowSize;
        win.gameObject.AddComponent<Image>().color = PanelBg;
        var winEdge = win.gameObject.AddComponent<Outline>();
        winEdge.effectColor = Accent;
        winEdge.effectDistance = new Vector2(3f, -3f);

        var title = NewText(win, "貼上代碼還原紀錄", 46, TextAnchor.MiddleLeft, TextMain);
        Place(title.rectTransform, 0f, 0.7f, 1f, 1f, 50f, 0f, -90f, -20f);

        var close = NewButton(win, "X", new Color(0.58f, 0.22f, 0.13f, 1f), CloseRestore, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        var desc = NewText(win, "貼上存檔代碼（Ctrl+V 或「從剪貼簿貼上」），核對下方資料後按「還原紀錄」。", 25, TextAnchor.MiddleLeft, TextDim);
        Place(desc.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -144f, -96f);

        // 可輸入的代碼框
        var box = NewUI("PasteBox", win);
        Place(box, 0f, 1f, 1f, 1f, 50f, -50f, -378f, -160f);
        box.gameObject.AddComponent<RectMask2D>();
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = new Color(0.08f, 0.05f, 0.03f, 0.35f);
        var text = NewText(box, "", 22, TextAnchor.UpperLeft, new Color(0.95f, 0.88f, 0.74f, 1f));
        text.supportRichText = false;
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(20f, 16f); text.rectTransform.offsetMax = new Vector2(-20f, -16f);
        var ph = NewText(box, $"貼上 {SaveCodeCodec.Prefix} 或舊版 {SaveCodeCodec.LegacyPrefix} 開頭的代碼…", 26, TextAnchor.UpperLeft, new Color(0.76f, 0.65f, 0.48f, 1f));
        ph.fontStyle = FontStyle.Italic;
        Stretch(ph.rectTransform);
        ph.rectTransform.offsetMin = new Vector2(20f, 16f); ph.rectTransform.offsetMax = new Vector2(-20f, -16f);
        pasteField = box.gameObject.AddComponent<RestoreCodeInputField>();
        pasteField.textComponent = text;
        pasteField.placeholder = ph;
        pasteField.targetGraphic = boxImg;
        pasteField.lineType = InputField.LineType.MultiLineSubmit;
        pasteField.characterLimit = 0;
        pasteField.caretWidth = 2;
        pasteField.selectionColor = new Color(0.78f, 0.48f, 0.23f, 0.45f);
        pasteField.onValueChanged.AddListener(OnPasteChanged);

        var statusArea = NewUI("RestoreSummary", win);
        Place(statusArea, 0f, 1f, 0f, 1f, 50f, -50f, 244f, -398f);
        restoreStatus = NewMessageArea(statusArea);

        // 即使存檔摘要需要捲動，確認覆蓋的警告仍固定在按鈕上方。
        restoreWarning = NewText(win, "", 24, TextAnchor.MiddleLeft, Warn);
        Place(restoreWarning.rectTransform, 0f, 1f, 0f, 0f, 50f, -50f, 146f, 228f);
        restoreWarning.resizeTextForBestFit = true;
        restoreWarning.resizeTextMinSize = 20;
        restoreWarning.resizeTextMaxSize = 24;

        var paste = NewButton(win, "從剪貼簿貼上", new Color(0.40f, 0.26f, 0.15f, 1f), PasteFromClipboard, 32);
        var prt = (RectTransform)paste.transform;
        prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0f);
        prt.anchoredPosition = new Vector2(-200f, 45f);
        prt.sizeDelta = new Vector2(340f, 84f);

        var restore = NewButton(win, "還原紀錄", Accent, DoRestore, 36);
        var rrt = (RectTransform)restore.transform;
        rrt.anchorMin = rrt.anchorMax = rrt.pivot = new Vector2(0.5f, 0f);
        rrt.anchoredPosition = new Vector2(200f, 45f);
        rrt.sizeDelta = new Vector2(340f, 84f);
        restoreLabel = restore.GetComponentInChildren<Text>();

        restorePanelGO.SetActive(false);
    }

    // 用程式畫圖示：up=true「上傳」（箭頭朝上）、up=false「下載」（箭頭朝下），底部都有托盤
    public static Texture2D MakeIcon(int n, Color c, bool up)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[n * n];
        Color32 on = c, off = new Color32(0, 0, 0, 0);
        float s = n / 64f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float fx = x / s, fy = y / s;   // 0..64，y 往上
                bool hit = false;
                if (up)
                {
                    if (fx >= 28f && fx <= 36f && fy >= 22f && fy <= 50f) hit = true;                               // 箭身
                    if (fy >= 36f && fy <= 60f && Mathf.Abs(fx - 32f) <= (60f - fy) * 0.75f) hit = true;          // 箭頭朝上
                }
                else
                {
                    if (fx >= 28f && fx <= 36f && fy >= 34f && fy <= 62f) hit = true;                               // 箭身
                    if (fy >= 16f && fy <= 40f && Mathf.Abs(fx - 32f) <= (fy - 16f) * 0.75f) hit = true;          // 箭頭朝下
                }
                // 托盤：底線 + 兩側
                if (fy >= 4f && fy <= 11f && fx >= 6f && fx <= 58f) hit = true;
                if (fy >= 4f && fy <= 26f && ((fx >= 6f && fx <= 13f) || (fx >= 51f && fx <= 58f))) hit = true;
                px[y * n + x] = hit ? on : off;
            }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // ───────────── UI 小工具 ─────────────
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
                      float left, float right, float bottom = 0f, float top = 0f)
    {
        r.anchorMin = new Vector2(xMin, yMin);
        r.anchorMax = new Vector2(xMax, yMax);
        r.offsetMin = new Vector2(left, bottom);
        r.offsetMax = new Vector2(right, top);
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
        t.verticalOverflow = VerticalWrapMode.Truncate;
        return t;
    }

    Text NewMessageArea(RectTransform area)
    {
        area.gameObject.AddComponent<Image>().color = Color.clear;
        area.gameObject.AddComponent<RectMask2D>();
        var scroll = area.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = area;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36f;
        scroll.inertia = false;

        var label = NewText(area, "", 25, TextAnchor.UpperLeft, TextMain);
        label.lineSpacing = 1.08f;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        var rect = label.rectTransform;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
        label.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = rect;
        return label;
    }

    static void SetMessage(Text label, string message)
    {
        label.text = message;
        label.rectTransform.anchoredPosition = Vector2.zero;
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
        t.rectTransform.offsetMin = new Vector2(10f, 4f);
        t.rectTransform.offsetMax = new Vector2(-10f, -4f);
        t.resizeTextForBestFit = true;
        t.resizeTextMinSize = 24;
        t.resizeTextMaxSize = fontSize;
        return b;
    }

    /// <summary>整段貼入還原碼，避免逐字貼上觸發重複解碼或字元上限。</summary>
    sealed class RestoreCodeInputField : InputField
    {
        protected override void Append(string input)
        {
            if (readOnly || string.IsNullOrEmpty(input)) return;
            int start = Mathf.Min(selectionAnchorPosition, selectionFocusPosition);
            int end = Mathf.Max(selectionAnchorPosition, selectionFocusPosition);
            text = text.Remove(start, end - start).Insert(start, input);
            caretPosition = Mathf.Min(start + input.Length, text.Length);
        }
    }
}
