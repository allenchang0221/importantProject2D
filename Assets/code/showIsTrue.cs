using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 答題結果畫面：結果橫幅（字級自動縮放）、題目圖、Gemini 解析（可捲動，可穿插特性曲線圖）、「繼續」按鈕。
/// </summary>
public class showIsTrue : MonoBehaviour, IJoyConBackHandler
{
    [Header("答題結果（會自動縮放字級）")]
    public TextMeshProUGUI text;
    public TextMeshProUGUI resultSubText;
    public Image resultIconBackground;
    public Image resultIcon;
    public Sprite iconCorrect, iconWrong, iconUnanswered;
    public float resultMinFontSize = 28f;
    public float resultMaxFontSize = 72f;
    public Color correctColor = new Color32(123, 157, 88, 255);
    public Color wrongColor = new Color32(190, 81, 56, 255);
    public Color unansweredColor = new Color32(202, 145, 49, 255);

    [Header("題目")]
    public RawImage questionImage;
    public TextMeshProUGUI questionInfo;
    public Button questionZoomButton;   // 點題目卡片可以放大
    public GameObject zoomOverlay;
    public RawImage zoomImage;

    [Header("Gemini 解析")]
    public aiFeedBack gemini;
    public TextMeshProUGUI explanationText;   // 第一段文字，也用來顯示「解析中…」
    public ScrollRect explanationScroll;
    public RectTransform explanationContent;

    [Header("特性曲線圖")]
    public TMP_FontAsset chartFont;
    public Sprite chartBackground;
    public Color chartBackgroundColor = new Color32(58, 38, 23, 255);
    public float chartHeight = 460f;

    [Header("繼續")]
    public Button continueButton;
    public string nextScene = "outDoor";
    [Tooltip("背包達到這個數量時立即回家")]
    public int MaxBackpackItems = 6;
    public string homeScene = "home";

    showImage.PracticeQuestion question;
    bool leaving;
    Button explanationButton;
    LayoutElement explanationAction;
    int explanationRequestFrame = -1;
    readonly List<GameObject> dynamicBlocks = new List<GameObject>();

    public bool IsJoyConBackAvailable => zoomOverlay != null && zoomOverlay.activeInHierarchy;
    public int JoyConBackPriority
    {
        get
        {
            Canvas canvas = zoomOverlay != null ? zoomOverlay.GetComponentInParent<Canvas>() : null;
            return canvas != null ? canvas.sortingOrder : 0;
        }
    }
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        SetZoom(false);
        return true;
    }

    void Start()
    {
        question = showImage.Current;
        bool answered = showImage.ans != 'Z';
        bool isCorrect = answered && showImage.correct == showImage.ans;
        Color accent = isCorrect ? correctColor : answered ? wrongColor : unansweredColor;

        int coinChange = InfinitePracticeMode.AwardAnswer(isCorrect);

        // 記到做題紀錄（自訂題同步保存題目文字與圖片網址快照，避免日後刪除或修改題庫影響歷史紀錄）
        bool isCustomQuestion = !string.IsNullOrEmpty(question.Id) &&
            question.Id.StartsWith("custom_", System.StringComparison.OrdinalIgnoreCase);
        string savedQuestionText = isCustomQuestion && question.Data != null
            ? QuestionBank.FormatForDisplay(question.Data)
            : null;
        string savedFigureUrl = isCustomQuestion && question.Data != null
            ? question.Data.figureUrl
            : null;
        bool isCorrected = questionHistory.Add(question.Id, showImage.ans, showImage.correct, savedQuestionText, savedFigureUrl);
        InfinitePracticeMode.ClearOutdoorHunt();

        // 答對：把剛才挑戰的怪獸放進背包
        string monster = backpack.pendingMonster;
        backpack.pendingMonster = null;
        if (monster != null && ReturnHomeIfFull()) return;
        if (isCorrect && monster != null)
        {
            bool isNew = !monsterBook.IsCaught(monster);
            backpack.Add(monster);
            if (ReturnHomeIfFull()) return;
            capturePopup.Show(monster, isNew);
        }

        if (text != null)
        {
            text.enableAutoSizing = true;
            text.fontSizeMin = resultMinFontSize;
            text.fontSizeMax = resultMaxFontSize;
            text.enableWordWrapping = false;
            text.richText = true;
            text.color = accent;
            string result = isCorrect ? "答對了！" : answered ? "答錯了" : "沒有作答";
            string reward = coinChange == 0
                ? (isCorrect ? "金幣已滿" : "不扣金幣")
                : $"{coinChange:+0;-0} 金幣";
            text.text = $"{result} <size=75%><color=#F4CB80>{reward}</color></size>";
        }
        if (resultSubText != null)
        {
            resultSubText.enableAutoSizing = true;
            resultSubText.text = answered
                ? "你的答案　" + showImage.ans + "　　·　　正確答案　" + showImage.correct + (isCorrected ? "　　·　　已訂正" : "")
                : "正確答案　" + showImage.correct + "";
        }
        if (resultIconBackground != null) resultIconBackground.color = accent;
        if (resultIcon != null) resultIcon.sprite = isCorrect ? iconCorrect : answered ? iconWrong : iconUnanswered;

        // 題目圖（讓學生一邊看題目一邊看解析）
        Texture2D tex = null;
        if (!string.IsNullOrEmpty(question.Id))
            tex = Resources.Load<Texture2D>("electronic/" + question.Id);
        QuestionBank.Question textQuestion = question.Data;
        Texture2D textFigure = textQuestion == null ? null :
            (QuestionBank.LoadFigure(textQuestion) ?? QuestionBank.LoadCachedRemoteFigure(textQuestion.figureUrl));
        if (questionImage != null && tex != null)
        {
            questionImage.texture = tex;
            questionImage.gameObject.SetActive(true);
            UIFit.FitRawImage(questionImage, tex, 1.4f);
        }
        else if (questionImage != null && textQuestion != null)
        {
            questionImage.gameObject.SetActive(false);
            ShowTextQuestion(textQuestion);
        }
        else if (questionImage != null)
        {
            questionImage.texture = null;
            questionImage.gameObject.SetActive(false);
        }
        if (questionInfo != null)
            questionInfo.text = tex == null && textQuestion == null
                ? "題目圖片無法載入，請更新題庫後再試。"
                : question.Description;

        // 點題目卡片放大，點任何地方關閉
        if (zoomImage != null) zoomImage.texture = tex != null ? tex : textFigure;
        if (questionZoomButton != null)
        {
            questionZoomButton.interactable = tex != null || textFigure != null;
            if (tex != null || textFigure != null) questionZoomButton.onClick.AddListener(() => SetZoom(true));
        }
        if (zoomOverlay != null)
        {
            Button close = zoomOverlay.GetComponent<Button>();
            if (close != null) close.onClick.AddListener(() => SetZoom(false));
            zoomOverlay.SetActive(false);
        }

        if (continueButton != null)
            continueButton.onClick.AddListener(Continue);

        if (gemini == null)
            gemini = GetComponent<aiFeedBack>();

        BuildExplanationButton(tex != null ? tex : textFigure, isCorrect, answered);
        if (!InfinitePracticeMode.IsActive && InfinitePracticeMode.Coins < InfinitePracticeMode.MinimumCoinsToCaptureMonster)
            StartCoroutine(ReturnHomeForInsufficientFunds());
    }

    IEnumerator ReturnHomeForInsufficientFunds()
    {
        yield return new WaitForSecondsRealtime(3f);
        // 已選擇看解析時，讓玩家讀完再按「繼續」回家。
        if (!leaving && explanationRequestFrame < 0 && SceneManager.GetActiveScene().name == "showIsTrue" &&
            !InfinitePracticeMode.IsActive && InfinitePracticeMode.Coins < InfinitePracticeMode.MinimumCoinsToCaptureMonster)
            InfinitePracticeMode.ReturnToClassroomForInsufficientFunds();
    }

    void ShowTextQuestion(QuestionBank.Question q)
    {
        if (questionImage == null || q == null) return;
        RectTransform original = questionImage.rectTransform;
        var panelObject = new GameObject("TextQuestionPanel", typeof(RectTransform), typeof(Image));
        RectTransform panel = (RectTransform)panelObject.transform;
        panel.SetParent(original.parent, false);
        panel.anchorMin = original.anchorMin;
        panel.anchorMax = original.anchorMax;
        panel.pivot = original.pivot;
        panel.anchoredPosition = original.anchoredPosition;
        panel.sizeDelta = original.sizeDelta;
        panel.offsetMin = original.offsetMin;
        panel.offsetMax = original.offsetMax;
        panel.SetAsLastSibling();

        Image background = panelObject.GetComponent<Image>();
        background.color = new Color32(248, 244, 232, 255);
        background.raycastTarget = false;

        var textObject = new GameObject("QuestionText", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.SetParent(panel, false);
        Texture2D figure = QuestionBank.LoadFigure(q) ?? QuestionBank.LoadCachedRemoteFigure(q.figureUrl);
        bool hasFigure = figure != null || !string.IsNullOrEmpty(q.figureUrl);
        textRect.anchorMin = hasFigure ? new Vector2(0f, 0.42f) : Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(28f, hasFigure ? 12f : 24f);
        textRect.offsetMax = new Vector2(-28f, -24f);
        TextMeshProUGUI body = textObject.GetComponent<TextMeshProUGUI>();
        if (questionInfo != null) body.font = questionInfo.font;
        else if (explanationText != null) body.font = explanationText.font;
        body.text = QuestionBank.FormatForDisplay(q);
        body.color = new Color32(77, 51, 31, 255);
        body.fontSize = 28f;
        body.enableAutoSizing = true;
        body.fontSizeMin = 16f;
        body.fontSizeMax = 30f;
        body.enableWordWrapping = true;
        body.alignment = TextAlignmentOptions.TopLeft;
        body.lineSpacing = 6f;
        body.raycastTarget = false;

        if (hasFigure)
        {
            var areaObject = new GameObject("QuestionFigureArea", typeof(RectTransform));
            areaObject.layer = panel.gameObject.layer;
            RectTransform figureArea = (RectTransform)areaObject.transform;
            figureArea.SetParent(panel, false);
            figureArea.anchorMin = new Vector2(0.06f, 0.03f);
            figureArea.anchorMax = new Vector2(0.94f, 0.40f);
            figureArea.offsetMin = Vector2.zero;
            figureArea.offsetMax = Vector2.zero;
            var figureObject = new GameObject("QuestionFigure", typeof(RectTransform), typeof(RawImage));
            figureObject.layer = panel.gameObject.layer;
            RectTransform figureRect = (RectTransform)figureObject.transform;
            figureRect.SetParent(figureArea, false);
            figureRect.anchorMin = Vector2.zero;
            figureRect.anchorMax = Vector2.one;
            figureRect.offsetMin = figureRect.offsetMax = Vector2.zero;
            RawImage raw = figureObject.GetComponent<RawImage>();
            raw.texture = figure;
            raw.raycastTarget = false;
            if (figure != null)
            {
                Canvas.ForceUpdateCanvases();
                UIFit.FitRawImage(raw, figure, 1.5f);
            }
            else StartCoroutine(QuestionBank.LoadRemoteFigure(q.figureUrl, loaded =>
            {
                if (raw == null || loaded == null) return;
                raw.texture = loaded;
                UIFit.FitRawImage(raw, loaded, 1.5f);
            }));
        }
    }

    void Update()
    {
        if (studyGuard.IsBlocked) return;
        // 放大中：Esc / Enter / 空白鍵先關掉放大畫面
        if (zoomOverlay != null && zoomOverlay.activeSelf)
        {
            if (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetKeyDown(KeyCode.Return) || GameInput.GetKeyDown(KeyCode.KeypadEnter) || GameInput.GetKeyDown(KeyCode.Space))
                SetZoom(false);
            return;
        }
        // 送出「顯示解析」時，同一次按鍵不能同時觸發「繼續」。
        if (explanationRequestFrame == Time.frameCount) return;
        if (explanationButton != null && explanationButton.isActiveAndEnabled && EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == explanationButton.gameObject) return;

        // 鍵盤快捷鍵：Enter / 空白鍵 = 繼續
        if (GameInput.GetKeyDown(KeyCode.Return) || GameInput.GetKeyDown(KeyCode.KeypadEnter) || GameInput.GetKeyDown(KeyCode.Space))
            Continue();
        // 場景裡還沒放「繼續」按鈕時，沿用舊的「點一下回到戶外」
        if (continueButton == null && GameInput.PrimaryPointerReleasedThisFrame)
            Continue();
    }

    public void SetZoom(bool on)
    {
        if (zoomOverlay == null) return;
        zoomOverlay.SetActive(on);
        if (on && zoomImage != null && zoomImage.texture != null)
        {
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(zoomImage, zoomImage.texture, 2.2f);
        }
    }

    void BuildExplanationButton(Texture2D tex, bool isCorrect, bool answered)
    {
        if (explanationText == null) return;
        explanationText.gameObject.SetActive(false);

        // 在捲動內容中保留一列，重試時縮短這一列，讓錯誤訊息排在按鈕下方。
        Transform parent = explanationContent != null ? explanationContent : explanationText.transform.parent;
        var row = new GameObject("ExplanationAction", typeof(RectTransform), typeof(LayoutElement));
        row.transform.SetParent(parent, false);
        row.transform.SetAsFirstSibling();
        row.layer = parent.gameObject.layer;
        explanationAction = row.GetComponent<LayoutElement>();
        RectTransform viewport = explanationScroll != null ? explanationScroll.viewport : null;
        explanationAction.preferredHeight = viewport != null ? Mathf.Max(104f, viewport.rect.height - 40f) : 104f;
        explanationButton = ExplanationButton.Create(row.transform, new Vector2(320f, 88f), 38, () =>
        {
            if (leaving || IsJoyConBackAvailable || explanationRequestFrame == Time.frameCount) return;
            explanationRequestFrame = Time.frameCount;
            row.SetActive(false);
            StartCoroutine(RunExplanation(tex, isCorrect, answered));
        });
        ScrollToTop();
    }

    void ShowExplanationError(string error)
    {
        explanationAction.preferredHeight = 104f;
        explanationAction.gameObject.SetActive(true);
        ShowStatus("<color=#F87171>無法取得解析</color>\n" + aiFeedBack.EscapeRich(error));
    }

    IEnumerator RunExplanation(Texture2D tex, bool isCorrect, bool answered)
    {
        if (gemini == null)
        {
            ShowExplanationError("場景裡沒有 aiFeedBack 元件，無法產生解析。");
            yield break;
        }

        ShowStatus("<color=#94A3B8>Gemini 解析中…</color>");
        yield return null; // 讓畫面先顯示出來

        QuestionBank.Question textQuestion = question.Data;
        Texture2D promptFigure = tex;
        if (promptFigure == null && textQuestion != null)
            promptFigure = QuestionBank.LoadFigure(textQuestion) ?? QuestionBank.LoadCachedRemoteFigure(textQuestion.figureUrl);
        if (promptFigure == null && textQuestion != null && !string.IsNullOrEmpty(textQuestion.figureUrl))
            yield return QuestionBank.LoadRemoteFigure(textQuestion.figureUrl, loaded => promptFigure = loaded);
        byte[] jpg = promptFigure != null ? aiFeedBack.EncodeToJpg(promptFigure, gemini.maxImageSide) : null;
        if (jpg == null && textQuestion == null)
        {
            ShowExplanationError("找不到題目圖片，無法產生解析。");
            yield break;
        }

        yield return gemini.Explain(
            BuildPrompt(isCorrect, answered),
            jpg,
            status => ShowStatus("<color=#94A3B8>" + aiFeedBack.EscapeRich(status) + "</color>"),
            ShowExplanation,
            ShowExplanationError);
    }

    string BuildPrompt(bool isCorrect, bool answered)
    {
        QuestionBank.Question textQuestion = question.Data;
        return BuildExplanationPrompt(
            textQuestion != null ? QuestionBank.FormatForDisplay(textQuestion) : "",
            answered ? showImage.ans : 'Z',
            showImage.correct);
    }

    public static string BuildExplanationPrompt(string questionText, char answer, char correct)
    {
        bool answered = answer != 'Z';
        bool isCorrect = answered && answer == correct;
        string student = !answered ? "學生沒有作答。"
            : isCorrect ? "學生選了 " + answer + "，答對了。"
            : "學生選了 " + answer + "，答錯了。";

        return
            (!string.IsNullOrWhiteSpace(questionText)
                ? "Question text and options:\n" + questionText + "\n"
                : "The attached image contains the question and options.\n") +
            "正確答案是 " + correct + "。" + student + "\n\n" +
            "請用繁體中文（台灣用語），以高職學生看得懂的方式解析：\n" +
            "1. 這題在考什麼觀念\n" +
            "2. 一步一步的解題過程，說明為什麼答案是 " + correct + "\n" +
            (answered && !isCorrect
                ? "3. 學生選 " + answer + " 可能是哪裡想錯了\n"
                : "3. 一個容易搞錯的地方\n") +
            "\n格式要求：除了下面的圖表區塊以外，不要用 LaTeX、表格或程式碼區塊；公式用純文字寫（例如 V = I × R、10 kΩ）；" +
            "可以用 **粗體** 和條列；文字整體約 250～400 字。\n\n" +
            ChartInstructions;
    }

    const string ChartInstructions =
        "圖表規則：題目只要和下列主題有關，就一定要在解析中最適合的位置插入一個圖表區塊（只放一個）：" +
        "二極體或稽納二極體的特性、整流（半波、全波、橋式）與濾波、截波或箝位等波形、BJT 輸出特性或負載線與工作點、" +
        "JFET 或 MOSFET 的轉移特性、RC 充放電。其他題目（例如半導體材料、單純的定義或公式計算）不要加圖。格式：\n" +
        "```chart\n{\"type\":\"...\",\"title\":\"...\",\"params\":{...},\"lines\":[...],\"points\":[...]}\n```\n" +
        "可用的 type 與 params（數值要和題目一致，電壓單位 V、電流 mA）：\n" +
        "- diode：vf、i_max_ma、vbr（可省略）\n" +
        "- zener：vz、vf\n" +
        "- bjt_output：ib_ua（陣列）、beta、vce_max、vcc、rc_kohm（給 vcc 與 rc_kohm 會自動畫負載線）\n" +
        "- jfet_transfer：idss_ma、vp\n" +
        "- emosfet_transfer：vt、k（mA/V²）、vgs_max\n" +
        "- dmosfet_transfer：idss_ma、vp、vgs_max\n" +
        "- rc_charge 或 rc_discharge：tau_ms、v\n" +
        "- waveform：shape（sine/halfwave/fullwave/square/triangle）、vp、cycles\n" +
        "- custom：series:[{\"name\":\"...\",\"points\":[[x,y],...]}]、x_label、y_label（其他圖用這個，最多 40 點）\n" +
        "lines（虛線，可省略）：[{\"name\":\"...\",\"from\":[x,y],\"to\":[x,y]}]；" +
        "points（標記點，可省略）：[{\"label\":\"Q點\",\"x\":0,\"y\":0}]。";

    // ---------------- 解析內容 ----------------

    public static readonly Regex ChartBlock = new Regex(@"```[ \t]*(?:chart|json)[ \t]*\r?\n?([\s\S]*?)```", RegexOptions.IgnoreCase);

    void ShowStatus(string richText)
    {
        ClearBlocks();
        if (explanationText == null) return;
        explanationText.gameObject.SetActive(true);
        explanationText.text = richText;
        ScrollToTop();
    }

    void ShowExplanation(string markdown)
    {
        questionHistory.CacheExplanation(question.Id, showImage.ans, showImage.correct, markdown);
        ClearBlocks();
        if (explanationText == null) return;

        bool mainFree = true;   // explanationText 是第一個子物件，只能拿來放「最前面」的文字
        bool mainUsed = false;
        int last = 0;
        foreach (Match m in ChartBlock.Matches(markdown))
        {
            AddText(markdown.Substring(last, m.Index - last), ref mainFree, ref mainUsed);
            ChartSpec spec = ChartSpec.Parse(m.Groups[1].Value);
            if (spec != null)
            {
                dynamicBlocks.Add(CreateChart(spec));
                mainFree = false;
            }
            last = m.Index + m.Length;
        }
        string tail = markdown.Substring(last);
        int open = tail.IndexOf("```");      // 被截斷、沒有結束的區塊就丟掉
        if (open >= 0) tail = tail.Substring(0, open);
        AddText(tail, ref mainFree, ref mainUsed);

        explanationText.gameObject.SetActive(mainUsed);
        ScrollToTop();
    }

    void AddText(string md, ref bool mainFree, ref bool mainUsed)
    {
        if (string.IsNullOrWhiteSpace(md)) return;
        string rich = aiFeedBack.ToRichText(md);
        if (string.IsNullOrWhiteSpace(rich)) return;
        if (mainFree)
        {
            explanationText.text = rich;
            mainFree = false;
            mainUsed = true;
            return;
        }
        TextMeshProUGUI t = Instantiate(explanationText, explanationContent != null ? explanationContent : explanationText.transform.parent);
        t.gameObject.SetActive(true);
        t.text = rich;
        dynamicBlocks.Add(t.gameObject);
    }

    GameObject CreateChart(ChartSpec spec)
    {
        Transform parent = explanationContent != null ? explanationContent : explanationText.transform.parent;
        var go = new GameObject("Chart", typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);

        var bg = go.AddComponent<Image>();
        bg.sprite = chartBackground;
        bg.type = Image.Type.Sliced;
        bg.color = chartBackgroundColor;
        bg.raycastTarget = false;

        var le = go.AddComponent<LayoutElement>();
        le.minHeight = chartHeight;
        le.preferredHeight = chartHeight;

        var plot = new GameObject("Plot", typeof(RectTransform));
        plot.layer = go.layer;
        var prt = (RectTransform)plot.transform;
        prt.SetParent(go.transform, false);
        prt.anchorMin = Vector2.zero;
        prt.anchorMax = Vector2.one;
        prt.offsetMin = new Vector2(6f, 6f);
        prt.offsetMax = new Vector2(-6f, -6f);

        var chart = plot.AddComponent<UIChart>();
        chart.font = chartFont;
        chart.raycastTarget = false;
        chart.SetSpec(spec);
        return go;
    }

    void ClearBlocks()
    {
        foreach (GameObject g in dynamicBlocks) if (g != null) Destroy(g);
        dynamicBlocks.Clear();
    }

    void ScrollToTop()
    {
        if (explanationScroll == null) return;
        Canvas.ForceUpdateCanvases();
        if (explanationContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(explanationContent);
        explanationScroll.verticalNormalizedPosition = 1f;
    }

    public void Continue()
    {
        if (leaving) return;
        leaving = true;

        if (!InfinitePracticeMode.IsActive && InfinitePracticeMode.Coins < InfinitePracticeMode.MinimumCoinsToCaptureMonster)
        {
            InfinitePracticeMode.ReturnToClassroomForInsufficientFunds();
            return;
        }

        if (InfinitePracticeMode.IsActive)
        {
            SceneManager.LoadScene("question");
            return;
        }

        if (!ReturnHomeIfFull()) SceneManager.LoadScene(nextScene);
    }

    bool ReturnHomeIfFull()
    {
        if (backpack.Items.Count < MaxBackpackItems) return false;
        leaving = true;
        playerControl.playerPos = new Vector2(0, 23);
        SceneManager.LoadScene(homeScene);
        return true;
    }
}
