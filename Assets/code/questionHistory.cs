using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
    const int MaxRecords = 500;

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
        public bool IsCorrect => answer == correct;
        public bool Answered => answer != 'Z';
    }

    static List<Record> records;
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
                        figureUrl = f.Length > 5 ? DecodeOptionalField(f[5]) : ""
                    });
                }
            }
            return records;
        }
    }

    /// <summary>重新從 PlayerPrefs 讀取（還原存檔代碼後呼叫）</summary>
    public static void ReloadFromPrefs() { records = null; }

    public static List<Record> GetRecentRecords(int count)
    {
        return Records.Take(Mathf.Max(0, count)).ToList();
    }

    /// <summary>記錄一次作答。最新的放最前面；連機自訂題可附上離房後保留的文字與圖片網址。</summary>
    public static void Add(string question, char answer, char correct, string questionText = null, string figureUrl = null)
    {
        if (string.IsNullOrEmpty(question)) return;
        Records.Insert(0, new Record
        {
            question = question, answer = answer, correct = correct, time = DateTime.Now,
            questionText = LimitSnapshot(questionText, 800), figureUrl = LimitSnapshot(figureUrl, 512)
        });
        if (Records.Count > MaxRecords) Records.RemoveRange(MaxRecords, Records.Count - MaxRecords);
        Save();
    }

    static void Save()
    {
        var lines = records.Select(r => r.question.Replace("\t", " ").Replace("\n", " ") + "\t" + r.answer + "\t" + r.correct + "\t" +
                                        r.time.Ticks.ToString(CultureInfo.InvariantCulture) + "\t" + EncodeOptionalField(r.questionText) + "\t" + EncodeOptionalField(r.figureUrl));
        PlayerPrefs.SetString(SaveKey, string.Join("\n", lines));
        PlayerPrefs.Save();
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
    static readonly Color Bad = new Color(0.76f, 0.31f, 0.22f, 1f);
    static readonly Color Warn = new Color(0.86f, 0.61f, 0.22f, 1f);

    Font font;
    GameObject canvasGO, openButtonGO, panelGO, detailGO;
    GameObject accuracyChartGO, accuracyEmptyGO;
    RectTransform listContent;
    ScrollRect scroll;
    Text summaryText, emptyText, detailTitle, detailInfo, detailAnswer, detailMissing, accuracyEmpty, accuracyTitle, accuracyUnit;
    Text detailFigureStatus;
    RawImage detailImage, detailFigure;
    UIChart accuracyChart;
    RectTransform detailImageArea;
    Record showingDetailRecord;
    readonly List<GameObject> rows = new List<GameObject>();

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy &&
        ((panelGO != null && panelGO.activeSelf) || (detailGO != null && detailGO.activeSelf));
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        if (detailGO != null && detailGO.activeSelf) detailGO.SetActive(false);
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

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ClosePanel();
        bool visible = visibleScenes.Contains(scene.name);
        canvasGO.SetActive(visible);
        if (visible && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void Update()
    {
        if (!canvasGO.activeSelf || !panelGO.activeSelf) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (detailGO.activeSelf) detailGO.SetActive(false);
            else ClosePanel();
        }
    }

    public void OpenPanel()
    {
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        panelGO.SetActive(true);
        detailGO.SetActive(false);
        openButtonGO.SetActive(false);
        RebuildList();
    }

    void ClosePanel()
    {
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        if (panelGO != null) panelGO.SetActive(false);
        if (detailGO != null) detailGO.SetActive(false);
        if (openButtonGO != null) openButtonGO.SetActive(true);
    }

    // ───────────── 列表 ─────────────
    void RebuildList()
    {
        foreach (var r in rows) Destroy(r);
        rows.Clear();

        var list = Records;
        int answered = list.Count(r => r.Answered);
        int right = list.Count(r => r.IsCorrect);
        summaryText.text = list.Count == 0 ? "" :
            $"共 {list.Count} 題　·　答對 {right}　·　答錯 {answered - right}" +
            (list.Count - answered > 0 ? $"　·　未作答 {list.Count - answered}" : "") +
            (answered > 0 ? $"　·　正確率 {Mathf.RoundToInt(right * 100f / answered)}%" : "");
        emptyText.gameObject.SetActive(list.Count == 0);
        RefreshAccuracyChart(list);

        for (int i = 0; i < list.Count; i++)
            rows.Add(BuildRow(list[i], list.Count - i));

        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 1f;
    }

    void RefreshAccuracyChart(List<Record> records)
    {
        List<Record> answered = records.Where(record => record.Answered).Reverse().ToList();
        if (answered.Count == 0)
        {
            accuracyChartGO.SetActive(false);
            accuracyEmpty.text = "尚無已作答紀錄";
            accuracyEmptyGO.SetActive(true);
            return;
        }

        const int visibleAttempts = 30;
        int firstVisible = Mathf.Max(0, answered.Count - visibleAttempts);
        int correctBeforeWindow = answered.Take(firstVisible).Count(record => record.IsCorrect);
        int completedBeforeWindow = firstVisible;
        int correct = correctBeforeWindow;
        int completed = completedBeforeWindow;
        var points = new List<Vector2>();
        float startingRate = completed == 0 ? 0f : correct * 100f / completed;
        points.Add(new Vector2(0f, startingRate));

        for (int i = firstVisible; i < answered.Count; i++)
        {
            completed++;
            if (answered[i].IsCorrect) correct++;
            points.Add(new Vector2(i - firstVisible + 1, correct * 100f / completed));
        }

        var spec = new ChartSpec
        {
            title = "",
            xLabel = "最近作答次數",
            yLabel = "",
            series = new List<ChartSpec.Series>
            {
                new ChartSpec.Series { name = "累積答對率", points = points }
            }
        };
        accuracyChart.SetSpec(spec);
        accuracyChartGO.SetActive(true);
        accuracyEmptyGO.SetActive(false);
    }

    GameObject BuildRow(Record r, int number)
    {
        var row = NewUI("row_" + number, listContent);
        var le = row.gameObject.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = 92f;
        var bg = row.gameObject.AddComponent<Image>();
        bg.color = RowBg;
        var btn = row.gameObject.AddComponent<Button>();
        btn.targetGraphic = bg;
        var cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(RowHover.r / RowBg.r, RowHover.g / RowBg.g, RowHover.b / RowBg.b, 1f);
        cb.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
        btn.colors = cb;
        btn.onClick.AddListener(() => ShowDetail(r, number));

        // 左側色條：答對綠、答錯紅、沒作答黃
        Color state = !r.Answered ? Warn : r.IsCorrect ? Good : Bad;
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

        // 題目資訊（難度、章節）＋時間
        var info = NewText(row, showImage.DescribeQuestion(r.question), 28, TextAnchor.UpperLeft, TextMain);
        Place(info.rectTransform, 0.13f, 0.66f, 0.45f, 1f, 0f, 0f, 0f, -10f);
        var when = NewText(row, r.time.ToString("yyyy/MM/dd HH:mm"), 22, TextAnchor.LowerLeft, TextDim);
        Place(when.rectTransform, 0.13f, 0.66f, 0f, 0.5f, 0f, 0f, 10f, 0f);

        // 作答結果
        string result = !r.Answered
            ? $"<color=#{ColorUtility.ToHtmlStringRGB(Warn)}>未作答</color>　正確 {r.correct}"
            : r.IsCorrect
                ? $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>○ 答對</color>　{r.answer}"
                : $"<color=#{ColorUtility.ToHtmlStringRGB(Bad)}>× 答錯</color>　你選 {r.answer}　正確 {r.correct}";
        var res = NewText(row, result, 30, TextAnchor.MiddleRight, TextMain);
        Place(res.rectTransform, 0.62f, 1f, 0f, 1f, 0f, -28f);
        return row.gameObject;
    }

    // ───────────── 詳細 ─────────────
    void ShowDetail(Record r, int number)
    {
        detailTitle.text = "第 " + number + " 題紀錄";
        detailInfo.text = showImage.DescribeQuestion(r.question) + "　　<color=#" + ColorUtility.ToHtmlStringRGB(TextDim) + ">" +
                          r.time.ToString("yyyy/MM/dd HH:mm") + "</color>";

        string good = ColorUtility.ToHtmlStringRGB(Good), bad = ColorUtility.ToHtmlStringRGB(Bad), warn = ColorUtility.ToHtmlStringRGB(Warn);
        detailAnswer.text = $"正確答案　<color=#{good}><size=64>{r.correct}</size></color>　　　" +
            (!r.Answered ? $"<color=#{warn}>你沒有作答</color>"
             : r.IsCorrect ? $"你的答案　<color=#{good}>{r.answer}　○ 答對</color>"
             : $"你的答案　<color=#{bad}>{r.answer}　× 答錯</color>");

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
            detailMissing.rectTransform.anchorMin = new Vector2(0f, 0f);
            detailMissing.rectTransform.anchorMax = new Vector2(0.60f, 1f);
            detailMissing.rectTransform.offsetMin = new Vector2(36f, 28f);
            detailMissing.rectTransform.offsetMax = new Vector2(-10f, -28f);
            detailFigureStatus.text = "圖片載入中…";
        }
        else
        {
            detailMissing.rectTransform.anchorMin = Vector2.zero;
            detailMissing.rectTransform.anchorMax = Vector2.one;
            detailMissing.rectTransform.offsetMin = Vector2.zero;
            detailMissing.rectTransform.offsetMax = Vector2.zero;
        }
        if (tex == null && !string.IsNullOrWhiteSpace(questionBody))
        {
            detailMissing.text = questionBody;
            detailMissing.fontSize = 30;
            detailMissing.alignment = TextAnchor.UpperLeft;
            detailMissing.color = new Color32(67, 48, 34, 255);
        }
        else if (tex == null)
        {
            detailMissing.text = "這題的圖片已經從題庫移除";
            detailMissing.fontSize = 34;
            detailMissing.alignment = TextAnchor.MiddleCenter;
            detailMissing.color = new Color(0.4f, 0.4f, 0.45f, 1f);
            detailMissing.rectTransform.offsetMin = Vector2.zero;
            detailMissing.rectTransform.offsetMax = Vector2.zero;
        }

        detailGO.SetActive(true);
        if (tex != null)
        {
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(detailImage, tex, 2.2f);
        }
        else if (figure != null)
        {
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(detailFigure, figure, 2.2f);
        }
        else if (hasFigure)
        {
            StartCoroutine(LoadHistoryFigure(figureUrl, r));
        }
    }

    System.Collections.IEnumerator LoadHistoryFigure(string url, Record record)
    {
        yield return QuestionBank.LoadRemoteFigure(url, loaded =>
        {
            if (loaded == null || showingDetailRecord != record || detailGO == null || !detailGO.activeSelf) return;
            detailFigure.texture = loaded;
            detailFigure.gameObject.SetActive(true);
            detailFigureStatus.gameObject.SetActive(false);
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(detailFigure, loaded, 2.2f);
        });
        if (showingDetailRecord == record && detailFigureStatus != null && detailFigureStatus.gameObject.activeSelf)
            detailFigureStatus.text = "圖片無法載入";
    }

    // ───────────── 建立 UI ─────────────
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

        summaryText = NewText(win, "", 26, TextAnchor.MiddleLeft, TextDim);
        Place(summaryText.rectTransform, 0f, 1f, 1f, 1f, 50f, -130f, -150f, -90f);

        var close = NewButton(win, "X", new Color(0.55f, 0.15f, 0.15f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        // 答對率折線圖
        var chartCard = NewUI("AccuracyChartCard", win);
        chartCard.anchorMin = new Vector2(0f, 1f);
        chartCard.anchorMax = new Vector2(1f, 1f);
        chartCard.offsetMin = new Vector2(40f, -385f);
        chartCard.offsetMax = new Vector2(-40f, -165f);
        chartCard.gameObject.AddComponent<Image>().color = new Color(0.12f, 0.075f, 0.045f, 0.9f);
        accuracyChart = NewUI("AccuracyChart", chartCard).gameObject.AddComponent<UIChart>();
        accuracyChart.compactLayout = true;
        accuracyChart.rectTransform.anchorMin = Vector2.zero;
        accuracyChart.rectTransform.anchorMax = Vector2.one;
        accuracyChart.rectTransform.offsetMin = new Vector2(8f, 4f);
        accuracyChart.rectTransform.offsetMax = new Vector2(-8f, -4f);
        accuracyChart.raycastTarget = false;
        accuracyChartGO = accuracyChart.gameObject;
        accuracyTitle = NewText(chartCard, "累積答對率趨勢（最近 30 題）", 25, TextAnchor.MiddleLeft, TextMain);
        Place(accuracyTitle.rectTransform, 0f, 0.68f, 1f, 1f, 18f, -6f, -4f, -40f);
        accuracyUnit = NewText(chartCard, "答對率 (%)", 21, TextAnchor.MiddleRight, TextDim);
        Place(accuracyUnit.rectTransform, 0.68f, 1f, 1f, 1f, 0f, -18f, -4f, -40f);
        accuracyEmpty = NewText(chartCard, "尚無已作答紀錄", 27, TextAnchor.MiddleCenter, TextDim);
        Stretch(accuracyEmpty.rectTransform);
        accuracyEmptyGO = accuracyEmpty.gameObject;

        // 可捲動的列表
        var sv = NewUI("Scroll", win);
        sv.anchorMin = new Vector2(0f, 0f); sv.anchorMax = new Vector2(1f, 1f);
        sv.offsetMin = new Vector2(40f, 40f); sv.offsetMax = new Vector2(-40f, -405f);
        var svImg = sv.gameObject.AddComponent<Image>();
        svImg.color = new Color(0f, 0f, 0f, 0.15f);
        scroll = sv.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;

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
        vlg.spacing = 10f;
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

        emptyText = NewText(win, "還沒有做題紀錄，到戶外挑戰怪獸答題吧！", 34, TextAnchor.MiddleCenter, TextDim);
        Place(emptyText.rectTransform, 0f, 1f, 0f, 1f, 40f, -40f, 40f, -405f);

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
        dimBtn.onClick.AddListener(() => detailGO.SetActive(false));
        detailGO = dim.gameObject;

        var card = NewUI("card", dim);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(1760f, 960f);
        var cardImg = card.gameObject.AddComponent<Image>();
        cardImg.color = PanelBg;
        cardImg.raycastTarget = false;   // 點卡片任何地方也會關閉，和放大題目的操作一致
        var edge = card.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(3f, -3f);

        detailTitle = NewText(card, "", 40, TextAnchor.MiddleLeft, TextMain);
        Place(detailTitle.rectTransform, 0f, 0.4f, 1f, 1f, 50f, 0f, -80f, -20f);

        detailInfo = NewText(card, "", 28, TextAnchor.MiddleRight, TextMain);
        Place(detailInfo.rectTransform, 0.35f, 1f, 1f, 1f, 0f, -50f, -80f, -20f);

        // 題目卡片用淺色底，讓匯入題庫的文字清楚易讀。
        var area = NewUI("imageCard", card);
        area.anchorMin = new Vector2(0f, 0f); area.anchorMax = new Vector2(1f, 1f);
        area.offsetMin = new Vector2(40f, 170f); area.offsetMax = new Vector2(-40f, -100f);
        var areaImg = area.gameObject.AddComponent<Image>();
        areaImg.color = new Color32(248, 244, 232, 255);
        areaImg.raycastTarget = false;
        detailImageArea = NewUI("ImageArea", area);
        Stretch(detailImageArea);
        detailImageArea.offsetMin = new Vector2(24f, 24f); detailImageArea.offsetMax = new Vector2(-24f, -24f);
        detailImage = NewUI("image", detailImageArea).gameObject.AddComponent<RawImage>();
        detailImage.raycastTarget = false;

        RectTransform figureFrame = NewUI("SavedFigureArea", detailImageArea);
        figureFrame.anchorMin = new Vector2(0.62f, 0.04f);
        figureFrame.anchorMax = new Vector2(0.98f, 0.96f);
        figureFrame.offsetMin = figureFrame.offsetMax = Vector2.zero;
        RectTransform figureRect = NewUI("SavedFigure", figureFrame);
        Stretch(figureRect);
        detailFigure = figureRect.gameObject.AddComponent<RawImage>();
        detailFigure.raycastTarget = false;
        detailFigureStatus = NewText(figureFrame, "", 22, TextAnchor.MiddleCenter, TextDim);
        Stretch(detailFigureStatus.rectTransform);
        detailFigureStatus.gameObject.SetActive(false);

        detailMissing = NewText(area, "這題的圖片已經從題庫移除", 34, TextAnchor.MiddleCenter, new Color(0.4f, 0.4f, 0.45f, 1f));
        Place(detailMissing.rectTransform, 0f, 1f, 0f, 1f, 0f, 0f);

        detailAnswer = NewText(card, "", 40, TextAnchor.MiddleCenter, TextMain);
        Place(detailAnswer.rectTransform, 0f, 1f, 0f, 0f, 40f, -40f, 50f, 165f);

        var hint = NewText(card, "點任何地方或按 Esc 關閉", 24, TextAnchor.MiddleCenter, TextDim);
        Place(hint.rectTransform, 0f, 1f, 0f, 0f, 0f, 0f, 8f, 48f);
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
