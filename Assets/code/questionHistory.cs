using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 做題紀錄：一般答題結果與連機對戰作答都會記一筆。
/// 在 home 場景右上角（「圖鑑」下方）顯示「做題紀錄」按鈕，點下列出做過的題目，
/// 點任一筆可看題目圖片、正確答案和當時的作答。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class questionHistory : MonoBehaviour, IJoyConBackHandler
{
    const string SaveKey = "question_history";
    public const string TotalCorrectSaveKey = "question_total_correct";
    public const string TotalAnsweredSaveKey = "question_total_answered";
    public const string CorrectCountsSaveKey = "question_correct_counts";
    public const int MasteryCorrectCount = 2;
    const int MaxRecords = 500;
    const float RowHeight = 92f;
    const float RowSpacing = 10f;

    public static event Action StatsChanged;

    static readonly string[] visibleScenes = { "home" };

    // ───────────── 紀錄資料 ─────────────
    public class Record
    {
        public string question;   // 題目圖檔名（不含副檔名）
        public char answer;       // 學生的答案，'Z' = 沒作答
        public char correct;      // 正確答案
        public DateTime time;
        public string questionText; // 連機自訂題目在離開房間後仍可查看
        public string figureUrl;
        public bool corrected;    // 此次答對是否訂正了先前的錯題
        public bool IsCorrect => answer == correct;
        public bool Answered => answer != 'Z';
    }

    static List<Record> records;
    static Dictionary<string, int> cachedCorrectCounts;
    static int cachedTotalCorrect = -1;
    static int cachedTotalAnswered = -1;
    static List<Record> Records
    {
        get
        {
            if (records == null)
            {
                records = new List<Record>();
                string s = PlayerPrefs.GetString(SaveKey, "");
                foreach (var line in s.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = line.Split('\t');
                    if (f.Length < 4 || f[1].Length == 0 || f[2].Length == 0) continue;
                    long ticks;
                    long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks);
                    records.Add(new Record
                    {
                        question = f[0], answer = f[1][0], correct = f[2][0], time = new DateTime(ticks),
                        questionText = f.Length > 4 ? DecodeOptionalField(f[4]) : "",
                        figureUrl = f.Length > 5 ? DecodeOptionalField(f[5]) : "",
                        corrected = f.Length > 6 && f[6] == "1"
                    });
                }
            }
            return records;
        }
    }

    static void EnsureCorrectCountsLoaded()
    {
        if (cachedCorrectCounts != null) return;
        cachedCorrectCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        string saved = PlayerPrefs.GetString(CorrectCountsSaveKey, "");
        if (!string.IsNullOrEmpty(saved))
        {
            foreach (string line in saved.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int tab = line.LastIndexOf('\t');
                if (tab <= 0 || tab + 1 >= line.Length) continue;
                string id = line.Substring(0, tab);
                if (int.TryParse(line.Substring(tab + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count > 0)
                    cachedCorrectCounts[id] = count;
            }
        }

        var fromHistory = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Record r in Records)
        {
            if (r == null || string.IsNullOrEmpty(r.question) || !r.IsCorrect) continue;
            fromHistory.TryGetValue(r.question, out int cur);
            fromHistory[r.question] = cur + 1;
        }
        foreach (KeyValuePair<string, int> kv in fromHistory)
        {
            cachedCorrectCounts.TryGetValue(kv.Key, out int existing);
            if (kv.Value > existing) cachedCorrectCounts[kv.Key] = kv.Value;
        }
    }

    /// <summary>該題累計答對次數（不受最近 500 筆紀錄上限影響）。</summary>
    public static int GetCorrectCount(string questionId)
    {
        if (string.IsNullOrEmpty(questionId)) return 0;
        EnsureCorrectCountsLoaded();
        return cachedCorrectCounts.TryGetValue(questionId, out int count) ? count : 0;
    }

    /// <summary>是否已答對達指定次數（預設兩次），出題時不再出現。</summary>
    public static bool IsMastered(string questionId)
    {
        return GetCorrectCount(questionId) >= MasteryCorrectCount;
    }

    /// <summary>該題最近一次作答是否尚未訂正（曾答錯／未作答且之後尚未答對）。</summary>
    public static bool HasUncorrectedWrong(string questionId)
    {
        if (string.IsNullOrEmpty(questionId)) return false;
        List<Record> list = Records;
        for (int i = 0; i < list.Count; i++)
        {
            Record r = list[i];
            if (r == null || !string.Equals(r.question, questionId, StringComparison.Ordinal)) continue;
            return !r.IsCorrect;
        }
        return false;
    }

    static bool[] ComputeCorrectedFlags(List<Record> list)
    {
        var flags = new bool[list.Count];
        var pendingWrong = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Record r = list[i];
            if (r == null || string.IsNullOrEmpty(r.question)) continue;
            if (!r.IsCorrect)
            {
                if (!pendingWrong.TryGetValue(r.question, out List<int> indices))
                {
                    indices = new List<int>();
                    pendingWrong[r.question] = indices;
                }
                indices.Add(i);
            }
            else
            {
                if (pendingWrong.TryGetValue(r.question, out List<int> indices) && indices.Count > 0)
                {
                    flags[i] = true;
                    for (int j = 0; j < indices.Count; j++)
                        flags[indices[j]] = true;
                    indices.Clear();
                }
                else if (r.corrected)
                {
                    flags[i] = true;
                }
            }
        }
        return flags;
    }

    static void EnsureLifetimeTotalsLoaded()
    {
        if (cachedTotalCorrect >= 0 && cachedTotalAnswered >= 0) return;
        List<Record> list = Records;
        int historyCorrect = list.Count(r => r.IsCorrect);
        int historyAnswered = list.Count(r => r.Answered);
        int savedCorrect = Mathf.Max(0, PlayerPrefs.GetInt(TotalCorrectSaveKey, 0));
        int savedAnswered = Mathf.Max(0, PlayerPrefs.GetInt(TotalAnsweredSaveKey, 0));
        cachedTotalCorrect = Mathf.Max(savedCorrect, historyCorrect);
        cachedTotalAnswered = Mathf.Max(Mathf.Max(savedAnswered, historyAnswered), cachedTotalCorrect);
    }

    /// <summary>累計答對題數（不受最近 500 筆紀錄上限裁切影響）。</summary>
    public static int TotalCorrectCount
    {
        get
        {
            EnsureLifetimeTotalsLoaded();
            return cachedTotalCorrect;
        }
    }

    /// <summary>累計已作答題數（不含未作答，不受 500 筆上限影響）。</summary>
    public static int TotalAnsweredCount
    {
        get
        {
            EnsureLifetimeTotalsLoaded();
            return cachedTotalAnswered;
        }
    }

    public static long GetEarliestRecordUtcTicks(string historyText)
    {
        if (string.IsNullOrWhiteSpace(historyText)) return 0;
        long earliest = long.MaxValue;
        long minSupported = new DateTime(2000, 1, 1).Ticks;
        foreach (string line in historyText.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split('\t');
            if (fields.Length < 4 ||
                !long.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ||
                ticks < minSupported || ticks > DateTime.MaxValue.Ticks)
                continue;

            long utcTicks = new DateTime(ticks, DateTimeKind.Local).ToUniversalTime().Ticks;
            if (utcTicks < earliest) earliest = utcTicks;
        }
        return earliest == long.MaxValue ? 0 : earliest;
    }

    static string FormatAccountActiveTime(long createdUtcTicks)
    {
        DateTime now = DateTime.UtcNow;
        DateTime created = createdUtcTicks > 0 && createdUtcTicks <= now.Ticks
            ? new DateTime(createdUtcTicks, DateTimeKind.Utc)
            : now;
        TimeSpan elapsed = now - created;
        int totalDays = Mathf.Max(0, (int)elapsed.TotalDays);
        int years = totalDays / 365;
        int days = totalDays % 365;
        int hours = elapsed.Hours;
        int minutes = elapsed.Minutes;

        if (years > 0) return $"{years} 年 {days} 天 {hours} 小時";
        if (totalDays > 0) return $"{totalDays} 天 {hours} 小時";
        if (elapsed.TotalHours >= 1) return $"{Mathf.Max(1, (int)elapsed.TotalHours)} 小時 {minutes} 分鐘";
        if (elapsed.TotalMinutes >= 1) return $"{Mathf.Max(1, (int)elapsed.TotalMinutes)} 分鐘";
        return "未滿 1 分鐘";
    }

    /// <summary>從做題紀錄原始字串統計答對與已作答題數（相容舊存檔）。</summary>
    public static void CountFromHistoryString(string historyText, out int correctCount, out int answeredCount)
    {
        correctCount = 0;
        answeredCount = 0;
        if (string.IsNullOrEmpty(historyText)) return;
        foreach (string line in historyText.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = line.Split('\t');
            if (f.Length < 4 || f[1].Length == 0 || f[2].Length == 0) continue;
            char ans = f[1][0];
            char cor = f[2][0];
            if (ans != 'Z') answeredCount++;
            if (ans == cor) correctCount++;
        }
    }

    static readonly Dictionary<string, string> explanationCache = new Dictionary<string, string>();

    /// <summary>重新從 PlayerPrefs 讀取（還原存檔代碼後呼叫）</summary>
    public static void ReloadFromPrefs()
    {
        records = null;
        cachedCorrectCounts = null;
        cachedTotalCorrect = -1;
        cachedTotalAnswered = -1;
        explanationCache.Clear();
        StatsChanged?.Invoke();
        RefreshIfOpen();
    }

    /// <summary>題庫改名或刪除時，若做題紀錄視窗正開啟則同步更新顯示名稱。</summary>
    internal static void RefreshIfOpen()
    {
        if (instance != null && instance.panelGO != null && instance.panelGO.activeSelf)
            instance.RebuildList();
    }

    /// <summary>快取同一題的 AI 解析，讓做題紀錄重複檢視時不必再次請求。</summary>
    public static void CacheExplanation(string question, char answer, char correct, string markdown, string questionText = "")
    {
        if (string.IsNullOrEmpty(question) || string.IsNullOrWhiteSpace(markdown)) return;
        explanationCache[ExplanationCacheKey(question, answer, correct, questionText)] = markdown;
    }

    static string ExplanationCacheKey(Record record) =>
        record == null ? "" : ExplanationCacheKey(record.question, record.answer, record.correct, record.questionText);

    static string ExplanationCacheKey(string question, char answer, char correct, string questionText) =>
        (question ?? "") + "\t" + answer + "\t" + correct + "\t" + (questionText ?? "");

    public static List<Record> GetRecentRecords(int count)
    {
        return Records.Take(Mathf.Max(0, count)).ToList();
    }

    /// <summary>收集做題紀錄中已出現過的自訂題庫 ID，避免新增題庫時重複使用舊 ID 造成紀錄混淆。</summary>
    internal static HashSet<string> GetReferencedCustomBankIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Record r in Records)
        {
            if (r == null || string.IsNullOrEmpty(r.question)) continue;
            string bankId = QuestionBank.InferCustomBankId(r.question);
            if (!string.IsNullOrEmpty(bankId)) ids.Add(bankId);
        }
        return ids;
    }

    /// <summary>刪除自訂題庫前，將既有紀錄尚未保存文字／圖片網址快照的題目補齊，確保紀錄不受題庫刪除影響。</summary>
    internal static void SnapshotQuestionsBeforeRemoval(IEnumerable<QuestionBank.Question> removedQuestions)
    {
        if (removedQuestions == null) return;
        var byId = new Dictionary<string, QuestionBank.Question>(StringComparer.Ordinal);
        foreach (QuestionBank.Question q in removedQuestions)
        {
            if (q != null && !string.IsNullOrEmpty(q.id))
                byId[q.id] = q;
        }
        if (byId.Count == 0) return;

        bool changed = false;
        foreach (Record r in Records)
        {
            if (r == null || string.IsNullOrEmpty(r.question)) continue;
            if (!byId.TryGetValue(r.question, out QuestionBank.Question q)) continue;

            if (string.IsNullOrWhiteSpace(r.questionText))
            {
                string formatted = LimitSnapshot(QuestionBank.FormatForDisplay(q), 1600);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    r.questionText = formatted;
                    changed = true;
                }
            }
            if (string.IsNullOrWhiteSpace(r.figureUrl) && !string.IsNullOrWhiteSpace(q.figureUrl))
            {
                r.figureUrl = LimitSnapshot(q.figureUrl, 512);
                changed = true;
            }
        }

        if (changed) Save();
    }

    /// <summary>記錄一次作答。最新的放最前面；自訂題與連機題可附上保留的文字與圖片網址。回傳此題是否訂正了先前的錯題。</summary>
    public static bool Add(string question, char answer, char correct, string questionText = null, string figureUrl = null)
    {
        if (string.IsNullOrEmpty(question)) return false;
        EnsureLifetimeTotalsLoaded();
        EnsureCorrectCountsLoaded();
        bool isCorrected = answer == correct && HasUncorrectedWrong(question);
        var record = new Record
        {
            question = question, answer = answer, correct = correct, time = DateTime.Now,
            questionText = LimitSnapshot(questionText, 1600), figureUrl = LimitSnapshot(figureUrl, 512),
            corrected = isCorrected
        };
        Records.Insert(0, record);
        if (Records.Count > MaxRecords) Records.RemoveRange(MaxRecords, Records.Count - MaxRecords);
        if (record.Answered) cachedTotalAnswered++;
        if (record.IsCorrect)
        {
            cachedTotalCorrect++;
            cachedCorrectCounts.TryGetValue(question, out int cur);
            cachedCorrectCounts[question] = cur + 1;
        }
        Save();
        StatsChanged?.Invoke();
        return isCorrected;
    }

    static void Save()
    {
        EnsureLifetimeTotalsLoaded();
        EnsureCorrectCountsLoaded();
        var lines = records.Select(r =>
            r.question.Replace("\t", " ").Replace("\n", " ") + "\t" + r.answer + "\t" + r.correct + "\t" +
            r.time.Ticks.ToString(CultureInfo.InvariantCulture) + "\t" + EncodeOptionalField(r.questionText) + "\t" +
            EncodeOptionalField(r.figureUrl) + (r.corrected ? "\t1" : ""));
        PlayerPrefs.SetString(SaveKey, string.Join("\n", lines));
        var countLines = cachedCorrectCounts
            .Where(kv => !string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
            .Select(kv => kv.Key.Replace("\t", " ").Replace("\n", " ") + "\t" + kv.Value.ToString(CultureInfo.InvariantCulture));
        PlayerPrefs.SetString(CorrectCountsSaveKey, string.Join("\n", countLines));
        PlayerPrefs.SetInt(TotalCorrectSaveKey, cachedTotalCorrect);
        PlayerPrefs.SetInt(TotalAnsweredSaveKey, cachedTotalAnswered);
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
    }

    static string EncodeOptionalField(string value)
    {
        return string.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }

    static string DecodeOptionalField(string value)
    {
        try { return string.IsNullOrEmpty(value) ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        catch { return ""; }
    }

    static string LimitSnapshot(string value, int maxLength)
    {
        return string.IsNullOrEmpty(value) ? "" : value.Length <= maxLength ? value : value.Substring(0, maxLength);
    }

    // ───────────── 自動建立 ─────────────
    static questionHistory instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[QuestionHistory]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<questionHistory>();
    }

    // ───────────── 外觀 ─────────────
    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);   // 深藍，和答題畫面一致
    static readonly Color RowBg = new Color(0.29f, 0.19f, 0.11f, 1f);
    static readonly Color RowHover = new Color(0.42f, 0.28f, 0.16f, 1f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color Good = new Color(0.48f, 0.66f, 0.39f, 1f);
    static readonly Color Corrected = new Color(0.35f, 0.78f, 0.72f, 1f);
    static readonly Color Bad = new Color(0.76f, 0.31f, 0.22f, 1f);
    static readonly Color Warn = new Color(0.86f, 0.61f, 0.22f, 1f);

    static readonly Color ExplanationCardBg = new Color(0.24f, 0.15f, 0.09f, 0.98f);
    static readonly Color ExplanationChartBg = new Color32(58, 38, 23, 255);

    Font font;
    aiFeedBack gemini;
    GameObject canvasGO, openButtonGO, panelGO, detailGO, detailZoomGO;
    RectTransform listContent;
    ScrollRect scroll, detailExplanationScroll;
    Text summaryText, emptyText, detailTitle, detailInfo, detailAnswer, detailHint;
    Text accuracyValue, activityValue, accuracyCaption, activityCaption, accuracyEmpty, activityEmpty;
    Text detailFigureStatus;
    TextMeshProUGUI detailMissing, detailExplanationText;
    RawImage detailImage, detailFigure, detailZoomImage;
    Button detailZoomButton;
    LayoutElement detailExplanationAction;
    UIChart accuracyChart, activityChart;
    static readonly Color AccuracyColor = new Color32(255, 194, 86, 255);
    static readonly Color ActivityColor = new Color32(100, 221, 197, 255);
    RectTransform detailImageArea, detailExplanationContent;
    Texture2D detailZoomTexture;
    Record showingDetailRecord;
    Coroutine figureCoroutine, explanationCoroutine;
    int detailRequestId;
    readonly List<GameObject> rows = new List<GameObject>();
    readonly List<GameObject> detailExplanationBlocks = new List<GameObject>();

    internal static bool IsDetailVisible => instance != null && instance.detailGO != null &&
        instance.detailGO.activeInHierarchy;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy &&
        ((panelGO != null && panelGO.activeSelf) || (detailGO != null && detailGO.activeSelf) || (detailZoomGO != null && detailZoomGO.activeSelf));
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        if (detailZoomGO != null && detailZoomGO.activeSelf) CloseDetailZoom();
        else if (detailGO != null && detailGO.activeSelf) CloseDetail();
        else ClosePanel();
        return true;
    }

    void Awake()
    {
        font = retroPixelTypography.LoadFont();
        gemini = gameObject.AddComponent<aiFeedBack>();
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ClosePanel();
        bool visible = visibleScenes.Contains(scene.name);
        canvasGO.SetActive(visible);
        if (visible) GameInput.EnsureEventSystem();
    }

    void Update()
    {
        if (!canvasGO.activeSelf || !panelGO.activeSelf) return;
        if (GameInput.GetKeyDown(KeyCode.Escape))
        {
            if (detailZoomGO != null && detailZoomGO.activeSelf) CloseDetailZoom();
            else if (detailGO.activeSelf) CloseDetail();
            else ClosePanel();
        }
    }

    public void OpenPanel()
    {
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        panelGO.SetActive(true);
        CloseDetail();
        openButtonGO.SetActive(false);
        RebuildList();
    }

    void ClosePanel()
    {
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        CloseDetail();
        if (panelGO != null) panelGO.SetActive(false);
        if (openButtonGO != null) openButtonGO.SetActive(true);
    }

    void CloseDetail()
    {
        detailRequestId++;
        if (figureCoroutine != null) { StopCoroutine(figureCoroutine); figureCoroutine = null; }
        if (explanationCoroutine != null) { StopCoroutine(explanationCoroutine); explanationCoroutine = null; }
        showingDetailRecord = null;
        detailZoomTexture = null;
        CloseDetailZoom();
        if (detailGO != null) detailGO.SetActive(false);
    }

    void OpenDetailZoom()
    {
        if (detailZoomGO == null || detailZoomImage == null || detailZoomTexture == null) return;
        detailZoomImage.texture = detailZoomTexture;
        detailZoomGO.SetActive(true);
        Canvas.ForceUpdateCanvases();
        UIFit.FitRawImage(detailZoomImage, detailZoomTexture, 2.2f);
    }

    void CloseDetailZoom()
    {
        if (detailZoomGO != null) detailZoomGO.SetActive(false);
    }

    // ───────────── 列表 ─────────────
    void RebuildList()
    {
        foreach (var r in rows) Destroy(r);
        rows.Clear();

        var list = Records;
        bool[] correctedFlags = ComputeCorrectedFlags(list);
        int answered = list.Count(r => r.Answered);
        int right = list.Count(r => r.IsCorrect);
        int correctedCount = 0;
        for (int i = 0; i < list.Count; i++)
            if (list[i].IsCorrect && correctedFlags[i]) correctedCount++;
        summaryText.text = list.Count == 0 ? "" :
            $"共 {list.Count} 題　·　答對 {right}　·　答錯 {answered - right}" +
            (correctedCount > 0 ? $"　·　已訂正 {correctedCount}" : "") +
            (list.Count - answered > 0 ? $"　·　未作答 {list.Count - answered}" : "");
        emptyText.gameObject.SetActive(list.Count == 0);
        RefreshTrends(list);

        for (int i = 0; i < list.Count; i++)
            rows.Add(BuildRow(list[i], list.Count - i, correctedFlags[i]));

        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 1f;
    }

    void RefreshTrends(List<Record> list)
    {
        // 明細由新到舊。未作答也佔一筆明細，但不計入兩張圖的作答數。
        var recent = list.Count <= MaxRecords ? list : list.GetRange(0, MaxRecords);
        var answered = recent.Where(r => r.Answered).Reverse().ToList();
        var rates = AccuracyPoints(answered);
        accuracyCaption.text = rates.Count == 0 ? "依作答順序" : $"最近 {rates.Count} 次作答";
        accuracyValue.text = rates.Count == 0 ? "" : $"{Mathf.RoundToInt(rates[rates.Count - 1].y)}%";
        accuracyEmpty.gameObject.SetActive(rates.Count == 0);
        accuracyChart.gameObject.SetActive(rates.Count > 0);
        if (rates.Count > 0)
            accuracyChart.SetTrend(rates, AccuracyColor, true, attempt => attempt.ToString());

        long created = PlayerNickname.AccountCreatedUtcTicks;
        DateTime today = DateTime.Today;
        DateTime start = new DateTime(created, DateTimeKind.Utc).ToLocalTime().Date;
        // 滿 500 筆以前的活動未知，不能把已淘汰的日期顯示為零。
        if (recent.Count == MaxRecords)
            start = recent.Where(r => r.time.Year >= 2000 && r.time.Date <= today)
                          .Select(r => r.time.Date).DefaultIfEmpty(start).Min();
        string range = recent.Count == MaxRecords ? $"最近 {MaxRecords} 筆" :
            $"創帳至今 {FormatAccountActiveTime(created)}";
        activityCaption.text = $"每日作答題數　·　{range}";
        var activity = ActivityPoints(answered, start, today);
        activityEmpty.gameObject.SetActive(activity.Count == 0);
        activityChart.gameObject.SetActive(activity.Count > 0);
        activityValue.text = activity.Count == 0 ? "" : $"今日 {activity[activity.Count - 1].y:0} 題";
        if (activity.Count > 0)
        {
            string format = start.Year == today.Year ? "MM/dd" : "yy/MM/dd";
            activityChart.SetTrend(activity, ActivityColor, false,
                day => start.AddDays(day).ToString(format, CultureInfo.InvariantCulture));
        }
    }

    // 前面的作答仍計入累積比例，圖上只畫最後 30 次。第一題前沒有答對率。
    static List<Vector2> AccuracyPoints(List<Record> answered)
    {
        var points = new List<Vector2>();
        int correct = 0;
        for (int i = 0; i < answered.Count; i++)
        {
            if (answered[i].IsCorrect) correct++;
            if (i >= answered.Count - 30)
                points.Add(new Vector2(points.Count + 1, 100f * correct / (i + 1)));
        }
        return points;
    }

    static List<Vector2> ActivityPoints(List<Record> answered, DateTime start, DateTime today)
    {
        var daily = new SortedDictionary<int, int>();
        int last = (today - start).Days;
        foreach (Record record in answered)
        {
            int day = (record.time.Date - start).Days;
            if (day < 0 || day > last) continue;
            daily.TryGetValue(day, out int count);
            daily[day] = count + 1;
        }

        var points = new List<Vector2>();
        if (daily.Count == 0) return points;
        // 連續空白日只畫零線兩端，長期帳號也不必為每一天建立頂點。
        int next = 0;
        foreach (var pair in daily)
        {
            if (next < pair.Key) points.Add(new Vector2(next, 0));
            if (next < pair.Key - 1) points.Add(new Vector2(pair.Key - 1, 0));
            points.Add(new Vector2(pair.Key, pair.Value));
            next = pair.Key + 1;
        }
        if (next <= last) points.Add(new Vector2(next, 0));
        if (next < last) points.Add(new Vector2(last, 0));
        return points;
    }

    GameObject BuildRow(Record r, int number, bool isCorrected)
    {
        var row = NewUI("row_" + number, listContent);
        var le = row.gameObject.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = RowHeight;
        var bg = row.gameObject.AddComponent<Image>();
        bg.color = RowBg;
        var btn = row.gameObject.AddComponent<Button>();
        btn.targetGraphic = bg;
        var cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(RowHover.r / RowBg.r, RowHover.g / RowBg.g, RowHover.b / RowBg.b, 1f);
        cb.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
        btn.colors = cb;
        btn.onClick.AddListener(() => ShowDetail(r, number, isCorrected));

        // 左側色條：答對綠（已訂正青綠）、答錯紅、沒作答黃
        Color state = !r.Answered ? Warn : r.IsCorrect ? (isCorrected ? Corrected : Good) : Bad;
        var bar = NewUI("bar", row);
        bar.anchorMin = new Vector2(0f, 0f); bar.anchorMax = new Vector2(0f, 1f);
        bar.pivot = new Vector2(0f, 0.5f);
        bar.sizeDelta = new Vector2(10f, 0f);
        bar.anchoredPosition = Vector2.zero;
        var barImg = bar.gameObject.AddComponent<Image>();
        barImg.color = state;
        barImg.raycastTarget = false;

        // 編號
        var no = NewText(row, "#" + number, 30, TextAnchor.MiddleLeft, TextDim);
        Place(no.rectTransform, 0f, 0.13f, 0f, 1f, 30f, 0f);

        // 題目資訊（難度、章節、自訂題庫名稱）＋時間
        var info = NewText(row, showImage.DescribeQuestion(r.question), 28, TextAnchor.UpperLeft, TextMain);
        info.resizeTextForBestFit = true;
        info.resizeTextMinSize = 18;
        info.resizeTextMaxSize = 28;
        info.verticalOverflow = VerticalWrapMode.Truncate;
        Place(info.rectTransform, 0.13f, 0.58f, 0.45f, 1f, 0f, 0f, 0f, -10f);
        var when = NewText(row, r.time.ToString("yyyy/MM/dd HH:mm"), 22, TextAnchor.LowerLeft, TextDim);
        Place(when.rectTransform, 0.13f, 0.58f, 0f, 0.5f, 0f, 0f, 10f, 0f);

        // 作答結果
        string correctedTag = isCorrected ? $"　<color=#{ColorUtility.ToHtmlStringRGB(Corrected)}>已訂正</color>" : "";
        string result = !r.Answered
            ? $"<color=#{ColorUtility.ToHtmlStringRGB(Warn)}>未作答</color>{correctedTag}　正確 {r.correct}"
            : r.IsCorrect
                ? $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>○ 答對</color>{correctedTag}　{r.answer}"
                : $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>× 答錯</color>{correctedTag}　你選 {r.answer}　正確 {r.correct}";
        var res = NewText(row, result, 30, TextAnchor.MiddleRight, TextMain);
        res.resizeTextForBestFit = true;
        res.resizeTextMinSize = 20;
        res.resizeTextMaxSize = 30;
        Place(res.rectTransform, 0.58f, 1f, 0f, 1f, 0f, -28f);
        return row.gameObject;
    }

    // ───────────── 詳細 ─────────────
    void ShowDetail(Record r, int number, bool isCorrected)
    {
        detailRequestId++;
        if (figureCoroutine != null) { StopCoroutine(figureCoroutine); figureCoroutine = null; }
        if (explanationCoroutine != null) { StopCoroutine(explanationCoroutine); explanationCoroutine = null; }
        CloseDetailZoom();

        detailTitle.text = "第 " + number + " 題紀錄";
        detailInfo.text = showImage.DescribeQuestion(r.question) + "　　<color=#" + ColorUtility.ToHtmlStringRGB(TextDim) + ">" +
                          r.time.ToString("yyyy/MM/dd HH:mm") + "</color>";

        string good = ColorUtility.ToHtmlStringRGB(Good), bad = ColorUtility.ToHtmlStringRGB(Bad),
               warn = ColorUtility.ToHtmlStringRGB(Warn), corrected = ColorUtility.ToHtmlStringRGB(Corrected);
        string correctedBadge = isCorrected ? $"　<color=#{corrected}>已訂正</color>" : "";
        detailAnswer.text = $"正確答案　<color=#{good}><size=64>{r.correct}</size></color>　　　" +
            (!r.Answered ? $"<color=#{warn}>你沒有作答</color>"
             : r.IsCorrect ? $"你的答案　<color=#{good}>{r.answer}　○ 答對</color>"
             : $"你的答案　<color=#{bad}>{r.answer}　× 答錯</color>") + correctedBadge;

        Texture2D tex = Resources.Load<Texture2D>("electronic/" + r.question);
        QuestionBank.Question textQuestion = QuestionBank.Get(r.question);
        string questionBody = !string.IsNullOrWhiteSpace(r.questionText)
            ? r.questionText
            : textQuestion != null ? QuestionBank.FormatForDisplay(textQuestion) : "";
        string figureUrl = !string.IsNullOrWhiteSpace(r.figureUrl)
            ? r.figureUrl
            : textQuestion != null ? textQuestion.figureUrl : "";
        Texture2D figure = !string.IsNullOrWhiteSpace(r.figureUrl)
            ? QuestionBank.LoadCachedRemoteFigure(figureUrl)
            : textQuestion != null ? QuestionBank.LoadFigure(textQuestion) ?? QuestionBank.LoadCachedRemoteFigure(figureUrl) : null;
        bool hasFigure = tex == null && (figure != null || !string.IsNullOrEmpty(figureUrl));
        showingDetailRecord = r;
        detailImage.texture = tex;
        detailImage.gameObject.SetActive(tex != null);
        detailMissing.gameObject.SetActive(tex == null);
        detailFigure.texture = figure;
        detailFigure.gameObject.SetActive(hasFigure && figure != null);
        detailFigureStatus.gameObject.SetActive(hasFigure && figure == null);
        if (hasFigure)
        {
            detailMissing.rectTransform.anchorMin = new Vector2(0f, 0.42f);
            detailMissing.rectTransform.anchorMax = Vector2.one;
            detailMissing.rectTransform.offsetMin = new Vector2(28f, 12f);
            detailMissing.rectTransform.offsetMax = new Vector2(-28f, -24f);
            detailFigureStatus.text = "圖片載入中…";
        }
        else
        {
            detailMissing.rectTransform.anchorMin = Vector2.zero;
            detailMissing.rectTransform.anchorMax = Vector2.one;
            detailMissing.rectTransform.offsetMin = new Vector2(28f, 24f);
            detailMissing.rectTransform.offsetMax = new Vector2(-28f, -24f);
        }
        if (tex == null && !string.IsNullOrWhiteSpace(questionBody))
        {
            detailMissing.text = questionBody;
            detailMissing.enableAutoSizing = true;
            detailMissing.fontSizeMin = 16f;
            detailMissing.fontSizeMax = 28f;
            detailMissing.fontSize = 28f;
            detailMissing.alignment = TextAlignmentOptions.TopLeft;
            detailMissing.color = new Color32(67, 48, 34, 255);
        }
        else if (tex == null)
        {
            detailMissing.text = "這題的圖片已經從題庫移除";
            detailMissing.enableAutoSizing = false;
            detailMissing.fontSize = 32f;
            detailMissing.alignment = TextAlignmentOptions.Center;
            detailMissing.color = new Color(0.4f, 0.4f, 0.45f, 1f);
            detailMissing.rectTransform.offsetMin = new Vector2(24f, 24f);
            detailMissing.rectTransform.offsetMax = new Vector2(-24f, -24f);
        }

        UpdateDetailZoomTarget(tex != null ? tex : figure);

        detailGO.SetActive(true);
        Canvas.ForceUpdateCanvases();

        string cachedExplanation;
        if (explanationCache.TryGetValue(ExplanationCacheKey(r), out cachedExplanation) &&
            !string.IsNullOrWhiteSpace(cachedExplanation))
        {
            if (detailExplanationAction != null) detailExplanationAction.gameObject.SetActive(false);
            ShowDetailExplanation(cachedExplanation);
        }
        else
        {
            ResetDetailExplanationPrompt();
        }

        if (tex != null)
        {
            UIFit.FitRawImage(detailImage, tex, 1.6f);
        }
        else if (figure != null)
        {
            UIFit.FitRawImage(detailFigure, figure, 1.6f);
        }
        else if (hasFigure)
        {
            figureCoroutine = StartCoroutine(LoadHistoryFigure(figureUrl, r, detailRequestId));
        }
    }

    void UpdateDetailZoomTarget(Texture2D texture)
    {
        detailZoomTexture = texture;
        bool canZoom = texture != null;
        if (detailZoomButton != null) detailZoomButton.interactable = canZoom;
        if (detailHint != null)
            detailHint.text = canZoom
                ? "點左側題目可放大　·　點視窗外部或按 Esc 關閉"
                : "點視窗外部或按 Esc 關閉";
    }

    IEnumerator LoadHistoryFigure(string url, Record record, int requestId)
    {
        yield return QuestionBank.LoadRemoteFigure(url, loaded =>
        {
            if (loaded == null || requestId != detailRequestId || showingDetailRecord != record || detailGO == null || !detailGO.activeSelf) return;
            detailFigure.texture = loaded;
            detailFigure.gameObject.SetActive(true);
            detailFigureStatus.gameObject.SetActive(false);
            UpdateDetailZoomTarget(loaded);
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(detailFigure, loaded, 1.6f);
        });
        if (requestId == detailRequestId && showingDetailRecord == record && detailFigureStatus != null && detailFigureStatus.gameObject.activeSelf)
            detailFigureStatus.text = "圖片無法載入";
        if (requestId == detailRequestId) figureCoroutine = null;
    }

    // ───────────── 右側 AI 解析 ─────────────
    void ResetDetailExplanationPrompt()
    {
        ClearDetailExplanationBlocks();
        if (detailExplanationText != null)
        {
            detailExplanationText.text = "";
            detailExplanationText.gameObject.SetActive(false);
        }
        if (detailExplanationAction != null)
        {
            float viewportHeight = detailExplanationScroll != null && detailExplanationScroll.viewport != null
                ? detailExplanationScroll.viewport.rect.height
                : 0f;
            detailExplanationAction.preferredHeight = viewportHeight > 140f ? Mathf.Max(104f, viewportHeight - 40f) : 520f;
            detailExplanationAction.gameObject.SetActive(true);
        }
        ScrollDetailExplanationToTop();
    }

    void RequestDetailExplanation()
    {
        if (showingDetailRecord == null || detailGO == null || !detailGO.activeSelf) return;
        if (explanationCoroutine != null) return;

        if (detailExplanationAction != null) detailExplanationAction.gameObject.SetActive(false);
        Record record = showingDetailRecord;
        int requestId = detailRequestId;
        explanationCoroutine = StartCoroutine(RunDetailExplanation(record, requestId));
    }

    IEnumerator RunDetailExplanation(Record record, int requestId)
    {
        if (gemini == null) gemini = gameObject.AddComponent<aiFeedBack>();

        ShowDetailExplanationStatus("<color=#94A3B8>Gemini 解析中…</color>");
        yield return null;
        if (requestId != detailRequestId || showingDetailRecord != record || detailGO == null || !detailGO.activeSelf)
        {
            if (requestId == detailRequestId) explanationCoroutine = null;
            yield break;
        }

        Texture2D tex = Resources.Load<Texture2D>("electronic/" + record.question);
        QuestionBank.Question textQuestion = QuestionBank.Get(record.question);
        string questionBody = !string.IsNullOrWhiteSpace(record.questionText)
            ? record.questionText
            : textQuestion != null ? QuestionBank.FormatForDisplay(textQuestion) : "";
        string figureUrl = !string.IsNullOrWhiteSpace(record.figureUrl)
            ? record.figureUrl
            : textQuestion != null ? textQuestion.figureUrl : "";

        Texture2D promptFigure = tex;
        if (promptFigure == null)
        {
            promptFigure = !string.IsNullOrWhiteSpace(record.figureUrl)
                ? QuestionBank.LoadCachedRemoteFigure(figureUrl)
                : textQuestion != null ? QuestionBank.LoadFigure(textQuestion) ?? QuestionBank.LoadCachedRemoteFigure(figureUrl) : null;
        }
        if (promptFigure == null && !string.IsNullOrEmpty(figureUrl))
        {
            yield return QuestionBank.LoadRemoteFigure(figureUrl, loaded => promptFigure = loaded);
            if (requestId != detailRequestId || showingDetailRecord != record || detailGO == null || !detailGO.activeSelf)
            {
                if (requestId == detailRequestId) explanationCoroutine = null;
                yield break;
            }
        }

        byte[] jpg = promptFigure != null ? aiFeedBack.EncodeToJpg(promptFigure, gemini.maxImageSide) : null;
        if (jpg == null && string.IsNullOrWhiteSpace(questionBody))
        {
            explanationCoroutine = null;
            ShowDetailExplanationError("找不到題目圖片或文字，無法產生解析。");
            yield break;
        }

        string prompt = showIsTrue.BuildExplanationPrompt(questionBody, record.answer, record.correct);
        yield return gemini.Explain(
            prompt,
            jpg,
            status =>
            {
                if (requestId != detailRequestId || detailGO == null || !detailGO.activeSelf) return;
                ShowDetailExplanationStatus("<color=#94A3B8>" + aiFeedBack.EscapeRich(status) + "</color>");
            },
            result =>
            {
                CacheExplanation(record.question, record.answer, record.correct, result, record.questionText);
                if (requestId != detailRequestId || detailGO == null || !detailGO.activeSelf) return;
                ShowDetailExplanation(result);
            },
            error =>
            {
                if (requestId != detailRequestId || detailGO == null || !detailGO.activeSelf) return;
                ShowDetailExplanationError(error);
            });

        if (requestId == detailRequestId) explanationCoroutine = null;
    }

    void ShowDetailExplanationStatus(string richText)
    {
        ClearDetailExplanationBlocks();
        if (detailExplanationText == null) return;
        detailExplanationText.gameObject.SetActive(true);
        detailExplanationText.text = richText;
        ScrollDetailExplanationToTop();
    }

    void ShowDetailExplanationError(string error)
    {
        if (detailExplanationAction != null)
        {
            detailExplanationAction.preferredHeight = 104f;
            detailExplanationAction.gameObject.SetActive(true);
        }
        ShowDetailExplanationStatus("<color=#F87171>無法取得解析</color>\n" + aiFeedBack.EscapeRich(error));
    }

    void ShowDetailExplanation(string markdown)
    {
        ClearDetailExplanationBlocks();
        if (detailExplanationText == null) return;

        bool mainFree = true;
        bool mainUsed = false;
        int last = 0;
        foreach (Match m in showIsTrue.ChartBlock.Matches(markdown))
        {
            AddDetailExplanationText(markdown.Substring(last, m.Index - last), ref mainFree, ref mainUsed);
            ChartSpec spec = ChartSpec.Parse(m.Groups[1].Value);
            if (spec != null)
            {
                detailExplanationBlocks.Add(CreateDetailExplanationChart(spec));
                mainFree = false;
            }
            last = m.Index + m.Length;
        }
        string tail = markdown.Substring(last);
        int open = tail.IndexOf("```");
        if (open >= 0) tail = tail.Substring(0, open);
        AddDetailExplanationText(tail, ref mainFree, ref mainUsed);

        detailExplanationText.gameObject.SetActive(mainUsed);
        ScrollDetailExplanationToTop();
    }

    void AddDetailExplanationText(string md, ref bool mainFree, ref bool mainUsed)
    {
        if (string.IsNullOrWhiteSpace(md)) return;
        string rich = aiFeedBack.ToRichText(md);
        if (string.IsNullOrWhiteSpace(rich)) return;
        if (mainFree)
        {
            detailExplanationText.text = rich;
            mainFree = false;
            mainUsed = true;
            return;
        }
        TextMeshProUGUI block = Instantiate(detailExplanationText, detailExplanationContent);
        block.gameObject.SetActive(true);
        block.text = rich;
        detailExplanationBlocks.Add(block.gameObject);
    }

    GameObject CreateDetailExplanationChart(ChartSpec spec)
    {
        var go = new GameObject("Chart", typeof(RectTransform));
        go.layer = detailExplanationContent.gameObject.layer;
        go.transform.SetParent(detailExplanationContent, false);

        var bg = go.AddComponent<Image>();
        bg.color = ExplanationChartBg;
        bg.raycastTarget = false;

        var le = go.AddComponent<LayoutElement>();
        le.minHeight = 400f;
        le.preferredHeight = 400f;

        var plot = new GameObject("Plot", typeof(RectTransform));
        plot.layer = go.layer;
        var prt = (RectTransform)plot.transform;
        prt.SetParent(go.transform, false);
        prt.anchorMin = Vector2.zero;
        prt.anchorMax = Vector2.one;
        prt.offsetMin = new Vector2(6f, 6f);
        prt.offsetMax = new Vector2(-6f, -6f);

        var chart = plot.AddComponent<UIChart>();
        chart.font = retroPixelTypography.LoadTMPFont();
        chart.raycastTarget = false;
        chart.SetSpec(spec);
        return go;
    }

    void ClearDetailExplanationBlocks()
    {
        foreach (GameObject block in detailExplanationBlocks)
            if (block != null) Destroy(block);
        detailExplanationBlocks.Clear();
    }

    void ScrollDetailExplanationToTop()
    {
        if (detailExplanationScroll == null) return;
        Canvas.ForceUpdateCanvases();
        if (detailExplanationContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(detailExplanationContent);
        detailExplanationScroll.verticalNormalizedPosition = 1f;
    }

    // ───────────── 建立 UI ─────────────
    UIChart BuildTrendCard(RectTransform parent, string name, string heading, Color accent,
        out Text value, out Text caption, out Text empty)
    {
        var card = NewUI(name + "Card", parent);
        card.gameObject.AddComponent<Image>().color = new Color32(36, 23, 14, 255);
        card.gameObject.AddComponent<LayoutElement>().preferredWidth = 700f;
        var stripe = NewUI("Accent", card);
        Place(stripe, 0f, 0f, 1f, 1f, 0f, 7f, -56f, -14f);
        stripe.gameObject.AddComponent<Image>().color = accent;

        var title = NewText(card, heading, 32, TextAnchor.MiddleLeft, TextMain);
        Place(title.rectTransform, 0f, 0.55f, 1f, 1f, 24f, 0f, -56f, -10f);
        value = NewText(card, "", 32, TextAnchor.MiddleRight, accent);
        Place(value.rectTransform, 0.55f, 1f, 1f, 1f, 0f, -24f, -56f, -10f);
        caption = NewText(card, "", 23, TextAnchor.MiddleLeft, TextDim);
        Place(caption.rectTransform, 0f, 1f, 1f, 1f, 24f, -16f, -90f, -56f);

        var chart = NewUI(name, card).gameObject.AddComponent<UIChart>();
        chart.font = retroPixelTypography.LoadTMPFont();
        chart.compactLayout = true;
        chart.tickColor = TextDim;
        chart.gridColor = new Color(1f, 0.92f, 0.8f, 0.13f);
        chart.lineWidth = 5f;
        chart.raycastTarget = false;
        Place(chart.rectTransform, 0f, 1f, 0f, 1f, 8f, -12f, 8f, -92f);
        empty = NewText(card, "尚無已作答紀錄", 26, TextAnchor.MiddleCenter, TextDim);
        Place(empty.rectTransform, 0f, 1f, 0f, 1f, 8f, -8f, 8f, -92f);
        return chart;
    }

    void BuildUI()
    {
        canvasGO = new GameObject("QuestionHistoryCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 120;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 右上角按鈕（在「圖鑑」下方）
        var open = NewButton(root, "做題紀錄", new Color(0.43f, 0.28f, 0.16f, 1f), OpenPanel, 32);
        var ort = (RectTransform)open.transform;
        ort.anchorMin = ort.anchorMax = ort.pivot = new Vector2(1f, 1f);
        ort.anchoredPosition = new Vector2(-30f, -130f);
        ort.sizeDelta = new Vector2(170f, 80f);
        var ol = open.gameObject.AddComponent<Outline>();
        ol.effectColor = Accent;
        ol.effectDistance = new Vector2(3f, -3f);
        openButtonGO = open.gameObject;

        // 遮罩（點外面關閉）
        var dim = NewUI("QuestionHistoryPanel", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 視窗
        var win = NewUI("window", dim);
        win.anchorMin = win.anchorMax = win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(1500f, 900f);
        win.gameObject.AddComponent<Image>().color = PanelBg;   // 擋住點擊，點視窗內不會關掉
        var winEdge = win.gameObject.AddComponent<Outline>();
        winEdge.effectColor = Accent;
        winEdge.effectDistance = new Vector2(3f, -3f);

        var title = NewText(win, "做題紀錄", 46, TextAnchor.MiddleLeft, TextMain);
        Place(title.rectTransform, 0f, 0.5f, 1f, 1f, 50f, 0f, -90f, -20f);

        var close = NewButton(win, "X", new Color(0.55f, 0.15f, 0.15f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        summaryText = NewText(win, "", 25, TextAnchor.MiddleRight, TextMain);
        Place(summaryText.rectTransform, 0f, 1f, 1f, 1f, 300f, -128f, -90f, -20f);
        summaryText.resizeTextForBestFit = true;
        summaryText.resizeTextMinSize = 20;
        summaryText.resizeTextMaxSize = 25;

        // 左右兩張等寬圖共用一列，摘要和下方明細不占用圖表寬度。
        var statsRow = NewUI("StatsLazyRow", win);
        Place(statsRow, 0f, 1f, 1f, 1f, 40f, -40f, -434f, -100f);
        var statsScroll = statsRow.gameObject.AddComponent<ScrollRect>();
        statsScroll.horizontal = true;
        statsScroll.vertical = false;
        statsScroll.movementType = ScrollRect.MovementType.Clamped;
        statsScroll.scrollSensitivity = 40f;

        var statsViewport = NewUI("StatsLazyRowViewport", statsRow);
        Stretch(statsViewport);
        statsViewport.gameObject.AddComponent<RectMask2D>();
        statsViewport.gameObject.AddComponent<Image>().color = Color.clear;
        var statsContent = NewUI("StatsLazyRowContent", statsViewport);
        statsContent.anchorMin = Vector2.zero;
        statsContent.anchorMax = Vector2.up;
        statsContent.pivot = new Vector2(0f, 0.5f);
        statsContent.anchoredPosition = Vector2.zero;
        statsContent.sizeDelta = Vector2.zero;
        var statsLayout = statsContent.gameObject.AddComponent<HorizontalLayoutGroup>();
        statsLayout.spacing = 20f;
        statsLayout.childControlWidth = true;
        statsLayout.childControlHeight = true;
        statsLayout.childForceExpandWidth = false;
        statsLayout.childForceExpandHeight = true;
        var statsFitter = statsContent.gameObject.AddComponent<ContentSizeFitter>();
        statsFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        statsScroll.viewport = statsViewport;
        statsScroll.content = statsContent;

        accuracyChart = BuildTrendCard(statsContent, "AccuracyChart", "累積答對率", AccuracyColor,
            out accuracyValue, out accuracyCaption, out accuracyEmpty);
        activityChart = BuildTrendCard(statsContent, "ActivityChart", "活躍度", ActivityColor,
            out activityValue, out activityCaption, out activityEmpty);

        // 可捲動的列表
        var sv = NewUI("Scroll", win);
        sv.anchorMin = new Vector2(0f, 0f); sv.anchorMax = new Vector2(1f, 1f);
        sv.offsetMin = new Vector2(40f, 40f); sv.offsetMax = new Vector2(-40f, -455f);
        var svImg = sv.gameObject.AddComponent<Image>();
        svImg.color = new Color(0f, 0f, 0f, 0.15f);
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        var windowsScroll = sv.gameObject.AddComponent<QuestionHistoryScrollRect>();
        windowsScroll.wheelStep = 3f * (RowHeight + RowSpacing);
        scroll = windowsScroll;
#else
        scroll = sv.gameObject.AddComponent<ScrollRect>();
        scroll.scrollSensitivity = 40f;
#endif
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        var viewport = NewUI("Viewport", sv);
        Stretch(viewport);
        viewport.offsetMax = new Vector2(-18f, 0f);
        viewport.gameObject.AddComponent<RectMask2D>();
        var vpImg = viewport.gameObject.AddComponent<Image>();
        vpImg.color = new Color(0f, 0f, 0f, 0f);   // 透明，讓空白處也能用滾輪/拖曳
        scroll.viewport = viewport;

        listContent = NewUI("Content", viewport);
        listContent.anchorMin = new Vector2(0f, 1f); listContent.anchorMax = new Vector2(1f, 1f);
        listContent.pivot = new Vector2(0.5f, 1f);
        listContent.offsetMin = listContent.offsetMax = Vector2.zero;
        var vlg = listContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = RowSpacing;
        vlg.padding = new RectOffset(10, 10, 10, 10);
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        var fitter = listContent.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = listContent;

        // 捲軸
        var sb = NewUI("Scrollbar", sv);
        sb.anchorMin = new Vector2(1f, 0f); sb.anchorMax = new Vector2(1f, 1f);
        sb.pivot = new Vector2(1f, 0.5f);
        sb.sizeDelta = new Vector2(12f, 0f);
        sb.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
        var bar = sb.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        var handleArea = NewUI("Sliding Area", sb);
        Stretch(handleArea);
        var handle = NewUI("Handle", handleArea);
        Stretch(handle);
        var hImg = handle.gameObject.AddComponent<Image>();
        hImg.color = new Color(1f, 1f, 1f, 0.35f);
        bar.handleRect = handle;
        bar.targetGraphic = hImg;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

        emptyText = NewText(sv, "還沒有做題紀錄，到戶外挑戰怪獸答題吧！", 34, TextAnchor.MiddleCenter, TextDim);
        Stretch(emptyText.rectTransform);

        BuildDetail(root);
        detailGO.SetActive(false);
        panelGO.SetActive(false);
    }

    void BuildDetail(Transform root)
    {
        var dim = NewUI("detail", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.7f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(CloseDetail);
        detailGO = dim.gameObject;

        var card = NewUI("card", dim);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(1760f, 960f);
        var cardImg = card.gameObject.AddComponent<Image>();
        cardImg.color = PanelBg;
        cardImg.raycastTarget = true;   // 擋住點擊，讓右側解析可捲動與點擊按鈕
        var edge = card.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(3f, -3f);

        detailTitle = NewText(card, "", 40, TextAnchor.MiddleLeft, TextMain);
        Place(detailTitle.rectTransform, 0f, 0.42f, 1f, 1f, 44f, 0f, -84f, -18f);

        detailInfo = NewText(card, "", 26, TextAnchor.MiddleRight, TextMain);
        detailInfo.resizeTextForBestFit = true;
        detailInfo.resizeTextMinSize = 16;
        detailInfo.resizeTextMaxSize = 26;
        detailInfo.verticalOverflow = VerticalWrapMode.Truncate;
        Place(detailInfo.rectTransform, 0.36f, 1f, 1f, 1f, 0f, -108f, -84f, -18f);

        var detailClose = NewButton(card, "X", new Color(0.55f, 0.15f, 0.15f, 1f), CloseDetail, 32);
        var dcrt = (RectTransform)detailClose.transform;
        dcrt.anchorMin = dcrt.anchorMax = dcrt.pivot = new Vector2(1f, 1f);
        dcrt.anchoredPosition = new Vector2(-24f, -20f);
        dcrt.sizeDelta = new Vector2(60f, 60f);

        // 左側：題目卡片（淺色底，點圖片可放大）
        var area = NewUI("imageCard", card);
        area.anchorMin = new Vector2(0f, 0f); area.anchorMax = new Vector2(0.46f, 1f);
        area.offsetMin = new Vector2(40f, 168f); area.offsetMax = new Vector2(-12f, -100f);
        var areaImg = area.gameObject.AddComponent<Image>();
        areaImg.color = new Color32(248, 244, 232, 255);
        detailZoomButton = area.gameObject.AddComponent<Button>();
        detailZoomButton.targetGraphic = areaImg;
        detailZoomButton.transition = Selectable.Transition.None;
        detailZoomButton.onClick.AddListener(OpenDetailZoom);

        detailImageArea = NewUI("ImageArea", area);
        Stretch(detailImageArea);
        detailImageArea.offsetMin = new Vector2(20f, 20f); detailImageArea.offsetMax = new Vector2(-20f, -20f);
        detailImage = NewUI("image", detailImageArea).gameObject.AddComponent<RawImage>();
        detailImage.raycastTarget = false;

        RectTransform figureFrame = NewUI("SavedFigureArea", detailImageArea);
        figureFrame.anchorMin = new Vector2(0.04f, 0.03f);
        figureFrame.anchorMax = new Vector2(0.96f, 0.40f);
        figureFrame.offsetMin = figureFrame.offsetMax = Vector2.zero;
        RectTransform figureRect = NewUI("SavedFigure", figureFrame);
        Stretch(figureRect);
        detailFigure = figureRect.gameObject.AddComponent<RawImage>();
        detailFigure.raycastTarget = false;
        detailFigureStatus = NewText(figureFrame, "", 22, TextAnchor.MiddleCenter, TextDim);
        Stretch(detailFigureStatus.rectTransform);
        detailFigureStatus.gameObject.SetActive(false);

        detailMissing = NewTMPText(area, "這題的圖片已經從題庫移除", 32f, TextAlignmentOptions.Center, new Color(0.4f, 0.4f, 0.45f, 1f));
        detailMissing.lineSpacing = 6f;
        Place(detailMissing.rectTransform, 0f, 1f, 0f, 1f, 24f, -24f, 24f, -24f);

        // 右側：AI 解析卡片（可捲動，支援特性曲線圖）
        BuildDetailExplanationPanel(card);

        detailAnswer = NewText(card, "", 40, TextAnchor.MiddleCenter, TextMain);
        Place(detailAnswer.rectTransform, 0f, 1f, 0f, 0f, 40f, -40f, 52f, 162f);

        detailHint = NewText(card, "點視窗外部或按 Esc 關閉", 24, TextAnchor.MiddleCenter, TextDim);
        Place(detailHint.rectTransform, 0f, 1f, 0f, 0f, 40f, -40f, 10f, 48f);

        BuildDetailZoom(root);
    }

    void BuildDetailExplanationPanel(Transform card)
    {
        var expCard = NewUI("explanationCard", card);
        expCard.anchorMin = new Vector2(0.46f, 0f);
        expCard.anchorMax = new Vector2(1f, 1f);
        expCard.offsetMin = new Vector2(12f, 168f);
        expCard.offsetMax = new Vector2(-40f, -100f);
        var expBg = expCard.gameObject.AddComponent<Image>();
        expBg.color = ExplanationCardBg;
        var expEdge = expCard.gameObject.AddComponent<Outline>();
        expEdge.effectColor = new Color(Accent.r, Accent.g, Accent.b, 0.75f);
        expEdge.effectDistance = new Vector2(2f, -2f);

        var header = NewText(expCard, "AI 解析", 30, TextAnchor.MiddleLeft, TextMain);
        Place(header.rectTransform, 0f, 1f, 1f, 1f, 24f, -24f, -56f, -8f);

        var divider = NewUI("divider", expCard);
        Place(divider, 0f, 1f, 1f, 1f, 20f, -20f, -60f, -58f);
        var dividerImg = divider.gameObject.AddComponent<Image>();
        dividerImg.color = new Color(Accent.r, Accent.g, Accent.b, 0.45f);
        dividerImg.raycastTarget = false;

        var sv = NewUI("ExplanationScroll", expCard);
        sv.anchorMin = Vector2.zero;
        sv.anchorMax = Vector2.one;
        sv.offsetMin = new Vector2(12f, 12f);
        sv.offsetMax = new Vector2(-12f, -66f);
        detailExplanationScroll = sv.gameObject.AddComponent<ScrollRect>();
        detailExplanationScroll.horizontal = false;
        detailExplanationScroll.vertical = true;
        detailExplanationScroll.movementType = ScrollRect.MovementType.Clamped;
        detailExplanationScroll.scrollSensitivity = 40f;

        var viewport = NewUI("Viewport", sv);
        Stretch(viewport);
        viewport.offsetMax = new Vector2(-18f, 0f);
        viewport.gameObject.AddComponent<RectMask2D>();
        var vpImg = viewport.gameObject.AddComponent<Image>();
        vpImg.color = new Color(0f, 0f, 0f, 0f);
        detailExplanationScroll.viewport = viewport;

        detailExplanationContent = NewUI("Content", viewport);
        detailExplanationContent.anchorMin = new Vector2(0f, 1f);
        detailExplanationContent.anchorMax = new Vector2(1f, 1f);
        detailExplanationContent.pivot = new Vector2(0.5f, 1f);
        detailExplanationContent.offsetMin = detailExplanationContent.offsetMax = Vector2.zero;
        var vlg = detailExplanationContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 16f;
        vlg.padding = new RectOffset(16, 16, 12, 20);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        var fitter = detailExplanationContent.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        detailExplanationScroll.content = detailExplanationContent;

        var sb = NewUI("Scrollbar", sv);
        sb.anchorMin = new Vector2(1f, 0f);
        sb.anchorMax = new Vector2(1f, 1f);
        sb.pivot = new Vector2(1f, 0.5f);
        sb.sizeDelta = new Vector2(12f, 0f);
        sb.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
        var bar = sb.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        var handleArea = NewUI("Sliding Area", sb);
        Stretch(handleArea);
        var handle = NewUI("Handle", handleArea);
        Stretch(handle);
        var hImg = handle.gameObject.AddComponent<Image>();
        hImg.color = new Color(1f, 1f, 1f, 0.35f);
        bar.handleRect = handle;
        bar.targetGraphic = hImg;
        detailExplanationScroll.verticalScrollbar = bar;
        detailExplanationScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

        var actionRow = new GameObject("ExplanationAction", typeof(RectTransform), typeof(LayoutElement));
        actionRow.layer = detailExplanationContent.gameObject.layer;
        actionRow.transform.SetParent(detailExplanationContent, false);
        detailExplanationAction = actionRow.GetComponent<LayoutElement>();
        detailExplanationAction.preferredHeight = 520f;
        ExplanationButton.Create(actionRow.transform, new Vector2(300f, 84f), 36, RequestDetailExplanation);

        detailExplanationText = NewTMPText(detailExplanationContent, "", 28f, TextAlignmentOptions.TopLeft, TextMain);
        detailExplanationText.lineSpacing = 8f;
        detailExplanationText.gameObject.SetActive(false);
    }

    void BuildDetailZoom(Transform root)
    {
        var zoom = NewUI("detailZoom", root);
        Stretch(zoom);
        zoom.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.86f);
        var zoomBtn = zoom.gameObject.AddComponent<Button>();
        zoomBtn.transition = Selectable.Transition.None;
        zoomBtn.onClick.AddListener(CloseDetailZoom);

        var imageArea = NewUI("ZoomImageArea", zoom);
        Stretch(imageArea);
        imageArea.offsetMin = new Vector2(60f, 80f);
        imageArea.offsetMax = new Vector2(-60f, -60f);
        detailZoomImage = NewUI("ZoomImage", imageArea).gameObject.AddComponent<RawImage>();
        detailZoomImage.raycastTarget = false;

        var hint = NewText(zoom, "點任何地方或按 Esc 關閉放大", 26, TextAnchor.MiddleCenter, TextDim);
        Place(hint.rectTransform, 0f, 1f, 0f, 0f, 40f, -40f, 18f, 64f);

        detailZoomGO = zoom.gameObject;
        detailZoomGO.SetActive(false);
    }

    TextMeshProUGUI NewTMPText(Transform parent, string s, float size, TextAlignmentOptions alignment, Color color)
    {
        var t = NewUI("tmpText", parent).gameObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset tmpFont = retroPixelTypography.LoadTMPFont();
        if (tmpFont != null) t.font = tmpFont;
        t.text = s;
        t.fontSize = size;
        t.alignment = alignment;
        t.color = color;
        t.richText = true;
        t.enableWordWrapping = true;
        t.raycastTarget = false;
        return t;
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

    // 錨點 (xMin,xMax,yMin,yMax) 加上左/右邊距；若給 top/bottom 則為該方向的絕對位移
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
