using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 答題結果畫面：結果橫幅（字級自動縮放）、題目圖、Gemini 解析（可捲動，可穿插特性曲線圖）、「繼續」按鈕。
/// </summary>
public class showIsTrue : MonoBehaviour
{
    [Header("答題結果（會自動縮放字級）")]
    public TextMeshProUGUI text;
    public TextMeshProUGUI resultSubText;
    public Image resultIconBackground;
    public Image resultIcon;
    public Sprite iconCorrect, iconWrong, iconUnanswered;
    public float resultMinFontSize = 28f;
    public float resultMaxFontSize = 72f;
    public Color correctColor = new Color32(52, 211, 153, 255);
    public Color wrongColor = new Color32(248, 113, 113, 255);
    public Color unansweredColor = new Color32(251, 191, 36, 255);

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
    public Color chartBackgroundColor = new Color32(15, 23, 42, 255);
    public float chartHeight = 460f;

    [Header("繼續")]
    public Button continueButton;
    public string nextScene = "outDoor";
    [Tooltip("背包超過這個數量時，按繼續會回到主畫面")]
    public int MaxBackpackItems = 6;
    public string homeScene = "home";

    bool leaving;
    readonly List<GameObject> dynamicBlocks = new List<GameObject>();

    void Start()
    {
        bool answered = showImage.ans != 'Z';
        bool isCorrect = answered && showImage.correct == showImage.ans;
        Color accent = isCorrect ? correctColor : answered ? wrongColor : unansweredColor;

        // 記到做題紀錄（主畫面「做題紀錄」按鈕會列出）
        questionHistory.Add(showImage.currentQuestionName, showImage.ans, showImage.correct);

        // 答對：把剛才挑戰的怪獸放進背包
        if (isCorrect && backpack.pendingMonster != null)
        {
            bool isNew = !monsterBook.IsCaught(backpack.pendingMonster);
            backpack.Add(backpack.pendingMonster);
            capturePopup.Show(backpack.pendingMonster, isNew);   // 顯示捕獲到的怪物、名稱和稀有度
        }
        backpack.pendingMonster = null;

        if (text != null)
        {
            text.enableAutoSizing = true;
            text.fontSizeMin = resultMinFontSize;
            text.fontSizeMax = resultMaxFontSize;
            text.enableWordWrapping = true;
            text.color = accent;
            text.text = isCorrect ? "答對了！" : answered ? "答錯了" : "沒有作答";
        }
        if (resultSubText != null)
        {
            resultSubText.enableAutoSizing = true;
            resultSubText.text = answered
                ? "你的答案　<b>" + showImage.ans + "</b>　　·　　正確答案　<b>" + showImage.correct + "</b>"
                : "正確答案　<b>" + showImage.correct + "</b>";
        }
        if (resultIconBackground != null) resultIconBackground.color = accent;
        if (resultIcon != null) resultIcon.sprite = isCorrect ? iconCorrect : answered ? iconWrong : iconUnanswered;

        // 題目圖（讓學生一邊看題目一邊看解析）
        Texture2D tex = null;
        if (!string.IsNullOrEmpty(showImage.currentQuestionName))
            tex = Resources.Load<Texture2D>("electronic/" + showImage.currentQuestionName);
        if (questionImage != null && tex != null)
        {
            questionImage.texture = tex;
            UIFit.FitRawImage(questionImage, tex, 1.4f);
        }
        if (questionInfo != null)
            questionInfo.text = showImage.DescribeQuestion(showImage.currentQuestionName);

        // 點題目卡片放大，點任何地方關閉
        if (zoomImage != null) zoomImage.texture = tex;
        if (questionZoomButton != null) questionZoomButton.onClick.AddListener(() => SetZoom(true));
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

        StartCoroutine(RunExplanation(tex, isCorrect, answered));
    }

    void Update()
    {
        if (studyGuard.IsBlocked) return;
        // 放大中：Esc / Enter / 空白鍵先關掉放大畫面
        if (zoomOverlay != null && zoomOverlay.activeSelf)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                SetZoom(false);
            return;
        }
        // 鍵盤快捷鍵：Enter / 空白鍵 = 繼續
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            Continue();
        // 場景裡還沒放「繼續」按鈕時，沿用舊的「點一下回到戶外」
        if (continueButton == null && Input.GetMouseButtonUp(0))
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

    IEnumerator RunExplanation(Texture2D tex, bool isCorrect, bool answered)
    {
        if (gemini == null)
        {
            ShowStatus("<color=#F87171>場景裡沒有 aiFeedBack 元件，無法產生解析。</color>");
            yield break;
        }

        ShowStatus("<color=#94A3B8>Gemini 解析中…</color>");
        yield return null; // 讓畫面先顯示出來

        byte[] jpg = aiFeedBack.EncodeToJpg(tex, gemini.maxImageSide);
        if (jpg == null)
        {
            ShowStatus("<color=#F87171>找不到題目圖片，無法產生解析。</color>");
            yield break;
        }

        yield return gemini.Explain(
            BuildPrompt(isCorrect, answered),
            jpg,
            status => ShowStatus("<color=#94A3B8>" + aiFeedBack.EscapeRich(status) + "</color>"),
            result => ShowExplanation(result),
            error => ShowStatus("<color=#F87171><b>無法取得解析</b></color>\n" + aiFeedBack.EscapeRich(error)));
    }

    string BuildPrompt(bool isCorrect, bool answered)
    {
        string student = !answered ? "學生沒有作答。"
            : isCorrect ? "學生選了 " + showImage.ans + "，答對了。"
            : "學生選了 " + showImage.ans + "，答錯了。";

        return
            "圖片是一題電子學的四選一選擇題（選項 A～D）。\n" +
            "正確答案是 " + showImage.correct + "。" + student + "\n\n" +
            "請用繁體中文（台灣用語），以高職學生看得懂的方式解析：\n" +
            "1. 這題在考什麼觀念\n" +
            "2. 一步一步的解題過程，說明為什麼答案是 " + showImage.correct + "\n" +
            (answered && !isCorrect
                ? "3. 學生選 " + showImage.ans + " 可能是哪裡想錯了\n"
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

    static readonly Regex ChartBlock = new Regex(@"```[ \t]*(?:chart|json)[ \t]*\r?\n?([\s\S]*?)```", RegexOptions.IgnoreCase);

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

        // 背包超過 6 隻怪獸：回到主畫面（home）
        if (backpack.Items.Count > MaxBackpackItems)
        {
            playerControl.playerPos = new Vector2(0, 23);   // 和 gotoOutDoor 回家時的出生點一致
            SceneManager.LoadScene(homeScene);
            return;
        }

        SceneManager.LoadScene(nextScene);
    }
}
