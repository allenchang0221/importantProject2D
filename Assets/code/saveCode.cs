using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 存檔代碼：在 home 場景右上角（「做題紀錄」下方）放「上傳」圖示按鈕（顯示/複製代碼）和「下載」圖示按鈕（貼上代碼還原），
/// 點下後跳出視窗，顯示一串代表玩家遊戲資料（圖鑑、做題紀錄、背包、金幣、自訂題庫與科目選擇）的代碼，可以一鍵複製。
/// 代碼格式：EQ1- + Base64( GZip( JSON ) )。之後要做「輸入代碼還原」時，用 Decode() 解回 JSON 即可。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class saveCode : MonoBehaviour, IJoyConBackHandler
{
    const string Prefix = "EQ1-";
    static readonly string[] visibleScenes = { "start" };

    // 要打包的 PlayerPrefs 鍵（和 monsterBook / questionHistory / backpack 用的一樣）
    const string KeyDex = "monster_dex";
    const string KeyHistory = "question_history";
    const string KeyBackpack = "backpack_monsters";
    const string KeySubjectSelection = "question_subjects";
    const string LegacyKeySubjectSelection = "question_subject";
    const string KeyBackup = "save_code_backup";   // 還原前自動備份的舊紀錄

    [Serializable]
    public class SaveData
    {
        public int version = 2;
        public string created;     // 產生代碼的時間
        public string nickname;    // 舊代碼無此欄位，還原時保留本機暱稱
        public string dex;         // 圖鑑：怪物名稱以 | 分隔
        public string history;     // 做題紀錄：每行 題目\t作答\t正解\tticks
        public string backpack;    // 背包：怪物名稱以 | 分隔
        public int coins;          // 無限刷題金幣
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
            coins = InfinitePracticeMode.Coins,
            customQuestions = customQuestions,
            subjectSelection = PlayerPrefs.HasKey(KeySubjectSelection)
                ? PlayerPrefs.GetString(KeySubjectSelection, "")
                : PlayerPrefs.GetString(LegacyKeySubjectSelection, "全部科目"),
            legacySubjectSelection = PlayerPrefs.GetString(LegacyKeySubjectSelection, "全部科目"),
        };
    }

    public static string Encode(SaveData d)
    {
        byte[] raw = Encoding.UTF8.GetBytes(JsonUtility.ToJson(d));
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionMode.Compress))
                gz.Write(raw, 0, raw.Length);
            return Prefix + Convert.ToBase64String(ms.ToArray());
        }
    }

    /// <summary>把代碼解回資料；代碼格式不對時回傳 null。</summary>
    public static SaveData Decode(string code)
    {
        try
        {
            code = (code ?? "").Trim();
            if (!code.StartsWith(Prefix)) return null;
            byte[] zipped = Convert.FromBase64String(new string(code.Substring(Prefix.Length).Where(c => !char.IsWhiteSpace(c)).ToArray()));
            using (var gz = new GZipStream(new MemoryStream(zipped), CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                gz.CopyTo(outMs);
                SaveData data = JsonUtility.FromJson<SaveData>(Encoding.UTF8.GetString(outMs.ToArray()));
                if (data == null) return null;
                if (data.version >= 2 &&
                    (data.customQuestions == null || !CustomQuestionBankStore.IsValidPersistentDataJson(data.customQuestions))) return null;
                return data;
            }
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
        PlayerPrefs.SetString(KeyBackpack, d.backpack ?? "");
        if (!string.IsNullOrWhiteSpace(d.nickname)) PlayerNickname.TrySave(d.nickname, out _);
        PlayerPrefs.Save();
        backpack.ReloadFromPrefs();
        questionHistory.ReloadFromPrefs();
        monsterBook.ReloadFromPrefs();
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
        createMonster.monstersPos.Clear();
        studyGuard.ClearForPlayerReset();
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

    /// <summary>開啟上傳（複製存檔代碼）視窗。</summary>
    public static void ShowUpload()
    {
        if (instance == null) Init();
        instance.OpenPanel();
    }

    /// <summary>開啟下載（貼上代碼還原）視窗。</summary>
    public static void ShowRestore()
    {
        if (instance == null) Init();
        instance.OpenRestore();
    }

    static int CountItems(string s, char sep) =>
        string.IsNullOrEmpty(s) ? 0 : s.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries).Length;

    static string SubjectSelectionSummary(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "全部科目") return "全部科目";
        return "已選 " + CountItems(value, '|') + " 個題庫";
    }

    static string DataSummary(SaveData data)
    {
        string summary = $"圖鑑 {CountItems(data.dex, '|')} 隻　·　做題紀錄 {CountItems(data.history, '\n')} 筆　·　背包 {CountItems(data.backpack, '|')} 隻";
        if (data.version >= 2)
            summary += $"　·　金幣 {Mathf.Max(0, data.coins)}　·　自訂題庫 {CustomQuestionBankStore.CountPersistentBanks(data.customQuestions)} 庫／{CustomQuestionBankStore.CountPersistentQuestions(data.customQuestions)} 題　·　篩選 {SubjectSelectionSummary(data.subjectSelection)}";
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
    Text restoreStatus, restoreLabel;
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
        if (visible && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void Update()
    {
        if (reloadAt > 0f && Time.unscaledTime > reloadAt)
        {
            reloadAt = 0f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);   // 重新載入，讓所有畫面顯示還原後的紀錄
            return;
        }
        if (canvasGO.activeSelf && restorePanelGO.activeSelf && Input.GetKeyDown(KeyCode.Escape)) CloseRestore();
        if (!canvasGO.activeSelf || !panelGO.activeSelf) return;
        if (Input.GetKeyDown(KeyCode.Escape)) ClosePanel();
        if (copiedUntil > 0f && Time.unscaledTime > copiedUntil)
        {
            copiedUntil = 0f;
            copyLabel.text = "複製代碼並清除紀錄";
        }
    }

    public void OpenPanel()
    {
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
            summaryText.text = DataSummary(d) +
                $"\n代碼長度 {currentCode.Length} 字\n<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>產生時間 {d.created}</color>";
            copyLabel.text = "複製代碼並清除紀錄";
            copyLabel.transform.parent.GetComponent<Button>().interactable = true;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            currentCode = "";
            codeField.text = "";
            summaryText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>無法讀取完整玩家資料，因此沒有產生可搬移代碼。\n{e.Message}</color>";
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

    void UpdateRestoreState()
    {
        string t = pasteField.text.Trim();
        string dim = ColorUtility.ToHtmlStringRGB(TextDim);
        if (t.Length == 0)
            restoreStatus.text = $"<color=#{dim}>貼上代碼後，這裡會顯示代碼裡的內容。</color>";
        else if (pending == null)
            restoreStatus.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>✗ 代碼不正確，請確認有完整複製（以 {Prefix} 開頭）。</color>";
        else
        {
            string currentSummary;
            try { currentSummary = DataSummary(Collect()); }
            catch { currentSummary = "自訂題庫目前無法讀取，不能建立完整備份"; }
            restoreStatus.text =
                $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 代碼正確</color>　產生時間 {pending.created}\n" +
                $"代碼內容：{DataSummary(pending)}\n" +
                (pending.version < 2 ? $"<color=#{dim}>舊版代碼不含金幣、自訂題庫與科目篩選；還原時會保留此裝置上的資料。</color>\n" : "") +
                $"<color=#{dim}>目前資料：{currentSummary}</color>";
        }
        restoreLabel.text = confirming ? "確定覆蓋並還原" : "還原紀錄";
        restoreLabel.transform.parent.GetComponent<Image>().color = confirming ? Bad : (pending != null ? Accent : new Color(0.38f, 0.25f, 0.15f, 1f));
        restoreLabel.transform.parent.GetComponent<Button>().interactable = pending != null;
        if (confirming)
        {
            string replacedData = "圖鑑、做題紀錄與背包" + (pending != null && pending.version >= 2 ? "、金幣與科目篩選" : "");
            if (pending != null && !string.IsNullOrWhiteSpace(pending.nickname)) replacedData = "暱稱、" + replacedData;
            restoreStatus.text += $"\n<color=#{ColorUtility.ToHtmlStringRGB(Warn)}>！ {replacedData}將套用代碼內容；自訂題庫會合併，既有題目不刪除。確定請再按一次。</color>";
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
            restoreStatus.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 已還原！畫面即將重新載入…</color>";
            restoreLabel.transform.parent.GetComponent<Button>().interactable = false;
            reloadAt = Time.unscaledTime + 1.2f;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            confirming = false;
            UpdateRestoreState();
            restoreStatus.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>還原失敗：{e.Message}</color>\n" + restoreStatus.text;
        }
    }

    string ClearRecordsSucceededMessage()
    {
        if (!clearedThisOpen)
            return $"<color=#{ColorUtility.ToHtmlStringRGB(Warn)}>已複製代碼，但純文字金鑰檔未能清除；請檢查檔案權限後再按一次。</color>\n" +
                   $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>玩家資料與輸入狀態已重置；加密金鑰檔 gemini_key.enc 保留。</color>";
        return $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>✓ 已複製代碼，並清除所有本機玩家資料與金鑰輸入狀態！</color>\n" +
               $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>加密金鑰檔 gemini_key.enc 已保留。請妥善保存代碼，下次可在起始畫面點「下載遊戲資料」還原。</color>";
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
                summaryText.text = "無法完整複製存檔代碼，請重新複製。";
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
            summaryText.text = "未能完成複製與清除。請先保存下方的存檔代碼，再重試。";
            return;
        }
        summaryText.text = ClearRecordsSucceededMessage();
        copyLabel.text = clearedThisOpen ? "✓ 已複製並清除紀錄！" : "✓ 已複製；純文字金鑰檔未能清除";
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
        win.sizeDelta = new Vector2(1300f, 760f);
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

        var desc = NewText(win, "代碼包含圖鑑、做題紀錄、背包、金幣、科目和自訂題庫。複製後會清除本機玩家資料，請妥善保存代碼。", 24, TextAnchor.UpperLeft, TextDim);
        Place(desc.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -140f, -95f);

        summaryText = NewText(win, "", 26, TextAnchor.UpperLeft, TextMain);
        Place(summaryText.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -225f, -145f);

        // 代碼框：唯讀的 InputField，可以框選、Ctrl+C
        var box = NewUI("CodeBox", win);
        Place(box, 0f, 1f, 0f, 1f, 50f, -50f, 150f, -235f);
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = new Color(0.08f, 0.05f, 0.03f, 0.35f);
        var text = NewText(box, "", 22, TextAnchor.UpperLeft, new Color(0.95f, 0.88f, 0.74f, 1f));
        text.supportRichText = false;
        text.raycastTarget = true;
        text.verticalOverflow = VerticalWrapMode.Truncate;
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
        cpr.sizeDelta = new Vector2(360f, 84f);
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
        win.sizeDelta = new Vector2(1300f, 800f);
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

        var desc = NewText(win, "把之前複製的存檔代碼貼到下面（Ctrl+V 或按「從剪貼簿貼上」），確認內容後按「還原紀錄」。", 26, TextAnchor.UpperLeft, TextDim);
        Place(desc.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -140f, -95f);

        // 可輸入的代碼框
        var box = NewUI("PasteBox", win);
        Place(box, 0f, 1f, 0.5f, 1f, 50f, -50f, 20f, -150f);
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = new Color(0.08f, 0.05f, 0.03f, 0.35f);
        var text = NewText(box, "", 22, TextAnchor.UpperLeft, new Color(0.95f, 0.88f, 0.74f, 1f));
        text.supportRichText = false;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(20f, 16f); text.rectTransform.offsetMax = new Vector2(-20f, -16f);
        var ph = NewText(box, "在這裡貼上 " + Prefix + " 開頭的代碼…", 26, TextAnchor.UpperLeft, new Color(0.76f, 0.65f, 0.48f, 1f));
        ph.fontStyle = FontStyle.Italic;
        Stretch(ph.rectTransform);
        ph.rectTransform.offsetMin = new Vector2(20f, 16f); ph.rectTransform.offsetMax = new Vector2(-20f, -16f);
        pasteField = box.gameObject.AddComponent<InputField>();
        pasteField.textComponent = text;
        pasteField.placeholder = ph;
        pasteField.targetGraphic = boxImg;
        pasteField.lineType = InputField.LineType.MultiLineSubmit;
        pasteField.characterLimit = 0;
        pasteField.caretWidth = 2;
        pasteField.selectionColor = new Color(0.78f, 0.48f, 0.23f, 0.45f);
        pasteField.onValueChanged.AddListener(OnPasteChanged);

        restoreStatus = NewText(win, "", 26, TextAnchor.UpperLeft, TextMain);
        Place(restoreStatus.rectTransform, 0f, 1f, 0f, 0.5f, 50f, -50f, 150f, 0f);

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
