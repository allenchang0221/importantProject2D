using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class showImage : MonoBehaviour, IJoyConBackHandler
{
    public RawImage myRawImage;
    public TextMeshProUGUI showYourAns;
    Texture2D texture;
    public static char correct = 'A';
    public static char ans = 'Z';
    // 每次抽題只解析一次，題目、標題與結果頁共用這一筆資料。
    internal readonly struct PracticeQuestion
    {
        public readonly string Id;
        public readonly QuestionBank.Question Data;
        public readonly string Title;
        public readonly string Description;

        public PracticeQuestion(string id)
        {
            Data = QuestionBank.GetLocal(id);
            Id = Data?.id ?? id;
            string subject = homeSubjectSelector.GetQuestionSubject(Id, Data);
            string label = subject == homeSubjectSelector.AllCustomBanksKey && !string.IsNullOrWhiteSpace(Data?.bankName)
                ? Data.bankName.Trim() : subject;
            Title = label + "練習";
            Description = DescribeQuestion(Id, Data, subject);
        }
    }

    internal static PracticeQuestion Current { get; private set; }
    public static string forceQuestion;       // 測試用：指定下一題要出哪一張（用完自動清除）

    [Header("介面")]
    [SerializeField] TextMeshProUGUI practiceTitle;
    public TextMeshProUGUI questionInfo;
    public Button[] optionButtons;
    public Button submitButton;
    [Tooltip("題目圖最多放大幾倍（太大會糊）")]
    public float maxImageUpscale = 1.6f;
    public Color optionNormal = new Color32(77, 51, 31, 255);
    public Color optionSelected = new Color32(168, 82, 46, 255);
    public Color optionTextNormal = new Color32(239, 220, 183, 255);
    public Color optionTextSelected = Color.white;

    [Header("點題目放大（和 showIsTrue 一樣）")]
    public Button questionZoomButton;   // 點題目卡片可以放大
    public GameObject zoomOverlay;
    public RawImage zoomImage;

    RectTransform questionImageArea;
    Vector2 lastQuestionImageAreaSize;
    bool noQuestionsAvailable;

    [Header("文字題目（Resources/questionText.json 有資料的題目）")]
    [Tooltip("勾選後只抽有文字資料的題目，方便預覽文字版介面")]
    public bool onlyTextQuestions = false;
    public Color stemColor = new Color32(77, 51, 31, 255);
    public float stemFontSize = 34f;
    public float optionFontMax = 28f;
    public float optionFontMin = 18f;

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
        if (InfinitePracticeMode.HasPendingOutdoorHunt)
            InfinitePracticeMode.ResumeOutdoorHunt();
        ans = 'Z'; // 每題重新開始，避免沿用上一題的答案
        noQuestionsAvailable = false;
        List<string> allFilesName = homeSubjectSelector.SelectedQuestionIds();
        if (onlyTextQuestions)
        {
            var textOnly = allFilesName.Where(id => QuestionBank.GetLocal(id) != null).ToList();
            if (textOnly.Count > 0) allFilesName = textOnly;
        }
        bool hadSelectedQuestions = allFilesName.Count > 0;
        // 同一題目答對兩次後不再出現（測試指定題目或接續先前未提交的狩獵題目例外）
        if (string.IsNullOrEmpty(forceQuestion))
        {
            allFilesName = allFilesName.Where(id => !questionHistory.IsMastered(id)).ToList();
        }
        // 依正在挑戰的怪物稀有度決定題目難度：越稀有的怪物，題目越難
        if (!string.IsNullOrEmpty(backpack.pendingMonster))
        {
            string diff = monsterRarity.PickDifficulty(monsterRarity.Get(backpack.pendingMonster));
            var pool = allFilesName.Where(n => n.StartsWith(diff)).ToList();
            if (pool.Count > 0) allFilesName = pool;
        }
        if (!string.IsNullOrEmpty(forceQuestion) && !allFilesName.Contains(forceQuestion))
            allFilesName.Add(forceQuestion);
        if (allFilesName.Count == 0)
        {
            noQuestionsAvailable = true;
            Current = default;
            InfinitePracticeMode.ClearOutdoorHunt();
            backpack.pendingMonster = null;
            if (practiceTitle != null) practiceTitle.text = "題目練習";
            if (myRawImage != null) myRawImage.gameObject.SetActive(false);
            if (questionInfo != null)
                questionInfo.text = hadSelectedQuestions
                    ? "目前勾選題庫的題目皆已答對兩次以上，不會再重複出題。請返回主畫面調整題庫篩選。"
                    : "目前沒有勾選科目的題目，請返回主畫面調整題庫篩選。";
            if (showYourAns != null)
                showYourAns.text = hadSelectedQuestions
                    ? "所選題庫已全部完成（每題答對兩次）"
                    : "請返回主畫面調整題庫篩選";
            if (optionButtons != null) foreach (Button button in optionButtons) if (button != null) button.interactable = false;
            if (submitButton != null)
            {
                submitButton.interactable = true;
                TMP_Text submitTmp = submitButton.GetComponentInChildren<TMP_Text>();
                if (submitTmp != null) submitTmp.text = "返回主畫面";
                else
                {
                    Text submitLegacy = submitButton.GetComponentInChildren<Text>();
                    if (submitLegacy != null) submitLegacy.text = "返回主畫面";
                }
            }
            return;
        }
        // 載入 Resources/electronic 資料夾裡隨機一張題目圖
        string pick = !string.IsNullOrEmpty(forceQuestion) ? forceQuestion : allFilesName[Random.Range(0, allFilesName.Count)];
        forceQuestion = null;
        var question = new PracticeQuestion(pick);
        Current = question;
        QuestionBank.Question data = question.Data;
        if (practiceTitle != null) practiceTitle.text = question.Title;
        if (questionInfo != null) questionInfo.text = question.Description;
        InfinitePracticeMode.SaveOutdoorHuntQuestion(question.Id);
        texture = Resources.Load<Texture2D>($"electronic/{question.Id}");
        correct = !string.IsNullOrEmpty(data?.answer) ? data.answer[0] : question.Id.Last();
        if (texture != null)
        {
            myRawImage.texture = texture;
            FitQuestionImage();
            StartCoroutine(RefitQuestionImageAfterLayout());
        }
        else if (myRawImage != null)
        {
            myRawImage.texture = null;
            myRawImage.gameObject.SetActive(true);
        }

        // 有文字資料：題幹、選項改成文字，圖表另外顯示
        Texture2D zoomTexture = texture;
        bool hasTextQuestion = data != null && !string.IsNullOrWhiteSpace(data.stem);
        if (texture == null && !hasTextQuestion)
        {
            if (myRawImage != null) myRawImage.gameObject.SetActive(false);
            if (questionInfo != null) questionInfo.text = "題目圖片無法載入，這題已暫停作答。請更新題庫後再試。";
            if (showYourAns != null) showYourAns.text = "題目圖片無法載入";
            if (optionButtons != null)
                foreach (Button button in optionButtons) if (button != null) button.interactable = false;
            if (submitButton != null) submitButton.interactable = false;
            return;
        }
        if (data != null)
        {
            Texture2D fig = ApplyTextLayout(data);
            if (fig != null) zoomTexture = fig;
        }

        // 點題目卡片放大，點任何地方關閉（文字題放大的是圖表）
        if (zoomImage != null) zoomImage.texture = zoomTexture;
        if (questionZoomButton != null)
        {
            bool hasRemoteFigure = data != null && !string.IsNullOrEmpty(data.figureUrl);
            questionZoomButton.interactable = zoomTexture != null || hasRemoteFigure;
            if (zoomTexture != null || hasRemoteFigure) questionZoomButton.onClick.AddListener(() => SetZoom(true));
        }
        if (zoomOverlay != null)
        {
            Button close = zoomOverlay.GetComponent<Button>();
            if (close != null) close.onClick.AddListener(() => SetZoom(false));
            zoomOverlay.SetActive(false);
        }

        char savedHuntAnswer = InfinitePracticeMode.PendingOutdoorHuntAnswer;
        if (savedHuntAnswer >= 'A' && savedHuntAnswer <= 'D') ans = savedHuntAnswer;
        RefreshSelection();
    }

    System.Collections.IEnumerator RefitQuestionImageAfterLayout()
    {
        // Start 時父容器尺寸可能尚未完成 Canvas/Layout 重算。
        yield return null;
        FitQuestionImage();
    }

    void FitQuestionImage()
    {
        if (myRawImage == null || texture == null) return;
        Canvas.ForceUpdateCanvases();
        questionImageArea = myRawImage.rectTransform.parent as RectTransform;
        if (questionImageArea == null) return;
        UIFit.FitRawImage(myRawImage, texture, maxImageUpscale);
        lastQuestionImageAreaSize = questionImageArea.rect.size;
    }

    void LateUpdate()
    {
        // 視窗尺寸、方向或 UI 版面改變後，以新尺寸再次完整容納題目圖。
        if (texture == null || myRawImage == null || !myRawImage.gameObject.activeInHierarchy) return;
        RectTransform area = myRawImage.rectTransform.parent as RectTransform;
        if (area == null || area.rect.size == lastQuestionImageAreaSize) return;
        FitQuestionImage();
    }

    void Update()
    {
        if (noQuestionsAvailable && GameInput.GetKeyDown(KeyCode.Escape))
        {
            InfinitePracticeMode.ExitToHome();
            return;
        }
        // 放大中：Esc / Enter / 空白鍵關掉放大畫面
        if (zoomOverlay != null && zoomOverlay.activeSelf &&
            (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetKeyDown(KeyCode.Return) || GameInput.GetKeyDown(KeyCode.KeypadEnter) || GameInput.GetKeyDown(KeyCode.Space)))
            SetZoom(false);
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

    public void chooseAnswer(GameObject gameObject)
    {
        ans = gameObject.name[0];
        InfinitePracticeMode.SaveOutdoorHuntAnswer(ans);
        RefreshSelection();
    }

    public void submit()
    {
        if (noQuestionsAvailable)
        {
            InfinitePracticeMode.ExitToHome();
            return;
        }
        InfinitePracticeMode.MarkOutdoorHuntSubmitted();
        SceneManager.LoadScene("showIsTrue");
    }

    void RefreshSelection()
    {
        if (showYourAns != null)
            showYourAns.text = ans == 'Z' ? "請選擇一個答案" : "你的答案：" + ans + "";

        if (optionButtons != null)
        {
            foreach (Button b in optionButtons)
            {
                if (b == null) continue;
                bool selected = b.name.Length > 0 && b.name[0] == ans;
                if (b.image != null) b.image.color = selected ? optionSelected : optionNormal;
                foreach (TMP_Text t in b.GetComponentsInChildren<TMP_Text>())
                    t.color = selected ? optionTextSelected : optionTextNormal;
            }
        }

        if (submitButton != null)
            submitButton.interactable = ans != 'Z';
    }

    // ───────────── 文字題目版面 ─────────────
    // 卡片縮窄、選項按鈕加寬，讓選項文字放得下
    const float CardX = 80f, CardW = 1000f, OptionX = 1120f, OptionW = 720f;

    Texture2D ApplyTextLayout(QuestionBank.Question q)
    {
        RectTransform card = myRawImage != null ? myRawImage.GetComponentInParent<Button>()?.transform as RectTransform : null;
        if (card == null && questionZoomButton != null) card = questionZoomButton.transform as RectTransform;
        if (card == null) return null;
        Transform canvas = card.parent;

        // 1. 版面：卡片 / 陰影 / 右側欄
        SetX(card, CardX, CardW);
        SetX(canvas.Find("QuestionCard Shadow") as RectTransform, CardX - 30f, CardW + 60f);
        foreach (string n in new[] { "PickLabel", "YourAnswer", "submit" })
            SetX(canvas.Find(n) as RectTransform, OptionX, OptionW);
        if (optionButtons != null)
            foreach (Button b in optionButtons)
                if (b != null) SetX((RectTransform)b.transform, OptionX, OptionW);

        // 2. 題目卡片：隱藏整張題目圖，改放題幹文字＋圖表
        myRawImage.gameObject.SetActive(false);
        TMP_FontAsset font = showYourAns != null ? showYourAns.font : null;

        var content = NewRect("TextQuestion", card);
        content.anchorMin = Vector2.zero; content.anchorMax = Vector2.one;
        content.offsetMin = new Vector2(44f, 44f); content.offsetMax = new Vector2(-44f, -44f);
        Canvas.ForceUpdateCanvases();
        float areaW = CardW - 88f, areaH = card.rect.height - 88f;

        var stem = NewRect("Stem", content).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) stem.font = font;
        stem.text = q.stem;
        stem.color = stemColor;
        stem.fontSize = stemFontSize;
        stem.enableWordWrapping = true;
        stem.alignment = TextAlignmentOptions.TopLeft;
        stem.lineSpacing = 8f;
        stem.raycastTarget = false;

        Texture2D fig = QuestionBank.LoadFigure(q);
        bool hasFigure = fig != null || !string.IsNullOrEmpty(q.figureUrl);
        float maxStemH = hasFigure ? areaH * 0.42f : areaH;
        float prefH = stem.GetPreferredValues(q.stem, areaW, 0f).y;
        if (prefH > maxStemH)
        {
            stem.enableAutoSizing = true;
            stem.fontSizeMin = 20f;
            stem.fontSizeMax = stemFontSize;
            prefH = maxStemH;
        }
        var srt = stem.rectTransform;
        srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(1f, 1f); srt.pivot = new Vector2(0.5f, 1f);
        srt.sizeDelta = new Vector2(0f, Mathf.Ceil(prefH) + 4f);
        srt.anchoredPosition = Vector2.zero;

        if (!hasFigure && HasOptionFigures(q))
        {
            // 沒有題目圖、但選項是圖：卡片空白處放大顯示 A~D 四張圖，方便看清楚
            var grid = NewRect("OptionPreview", content);
            grid.anchorMin = Vector2.zero; grid.anchorMax = Vector2.one;
            grid.offsetMin = Vector2.zero; grid.offsetMax = new Vector2(0f, -(prefH + 28f));
            Canvas.ForceUpdateCanvases();
            Vector2 gs = grid.rect.size; const float g = 16f;
            float cw = (gs.x - g) / 2f, ch = (gs.y - g) / 2f;
            int previewCount = Mathf.Min(4, Mathf.Max(q.optionFigures != null ? q.optionFigures.Length : 0, q.optionFigureUrls != null ? q.optionFigureUrls.Length : 0));
            for (int i = 0; i < previewCount; i++)
            {
                Texture2D t = q.optionFigures != null && i < q.optionFigures.Length
                    ? QuestionBank.LoadFigure(q.optionFigures[i]) : null;
                string optionUrl = q.optionFigureUrls != null && i < q.optionFigureUrls.Length
                    ? q.optionFigureUrls[i] : null;
                if (t == null && string.IsNullOrEmpty(optionUrl)) continue;
                var cell = NewRect("Preview" + (char)('A' + i), grid);
                cell.anchorMin = cell.anchorMax = cell.pivot = new Vector2(0f, 1f);
                cell.sizeDelta = new Vector2(cw, ch);
                cell.anchoredPosition = new Vector2((i % 2) * (cw + g), -(i / 2) * (ch + g));
                var lab = NewRect("Letter", cell).gameObject.AddComponent<TextMeshProUGUI>();
                if (font != null) lab.font = font;
                lab.text = "(" + (char)('A' + i) + ")"; lab.color = stemColor; lab.fontSize = 28f;
                lab.alignment = TextAlignmentOptions.TopLeft; lab.raycastTarget = false;
                var lr = lab.rectTransform; lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(0f, 1f);
                lr.pivot = new Vector2(0f, 0.5f); lr.sizeDelta = new Vector2(52f, 0f); lr.anchoredPosition = Vector2.zero;
                var pa = NewRect("Area", cell); pa.anchorMin = Vector2.zero; pa.anchorMax = Vector2.one;
                pa.offsetMin = new Vector2(52f, 0f); pa.offsetMax = Vector2.zero;
                var pr = NewRect("Img", pa).gameObject.AddComponent<RawImage>();
                pr.texture = t; pr.raycastTarget = false;
                if (t != null)
                {
                    Canvas.ForceUpdateCanvases();
                    UIFit.FitRawImage(pr, t, 1.8f);
                }
                else StartCoroutine(QuestionBank.LoadRemoteFigure(optionUrl, loaded =>
                {
                    if (pr == null || loaded == null) return;
                    pr.texture = loaded;
                    UIFit.FitRawImage(pr, loaded, 1.8f);
                }));
            }
        }
        else if (!hasFigure)
        {
            // 沒有圖表：卡片高度縮到剛好放下題幹，不留一大片空白
            float h = Mathf.Max(300f, prefH + 88f + 16f);
            card.sizeDelta = new Vector2(card.sizeDelta.x, h);
            var shadow = canvas.Find("QuestionCard Shadow") as RectTransform;
            if (shadow != null) shadow.sizeDelta = new Vector2(shadow.sizeDelta.x, h + 60f);
        }
        else
        {
            var figArea = NewRect("FigureArea", content);
            figArea.anchorMin = Vector2.zero; figArea.anchorMax = Vector2.one;
            figArea.offsetMin = Vector2.zero; figArea.offsetMax = new Vector2(0f, -(prefH + 28f));
            var raw = NewRect("Figure", figArea).gameObject.AddComponent<RawImage>();
            raw.texture = fig;
            raw.raycastTarget = false;
            if (fig != null)
            {
                Canvas.ForceUpdateCanvases();
                UIFit.FitRawImage(raw, fig, 1.8f);
            }
            else StartCoroutine(QuestionBank.LoadRemoteFigure(q.figureUrl, loaded =>
            {
                if (loaded == null)
                {
                    if (questionZoomButton != null) questionZoomButton.interactable = false;
                    return;
                }
                if (raw == null) return;
                raw.texture = loaded;
                UIFit.FitRawImage(raw, loaded, 1.8f);
                if (zoomImage != null) zoomImage.texture = loaded;
                if (questionZoomButton != null) questionZoomButton.interactable = loaded != null;
                if (zoomOverlay != null && zoomOverlay.activeSelf) SetZoom(true);
            }));
        }

        // 3. 選項按鈕：左邊字母，右邊選項文字（選項是圖就放小圖）
        bool gridOpts = HasOptionFigures(q) && optionButtons != null;
        if (gridOpts) LayoutOptionGrid();
        if (optionButtons != null)
        {
            foreach (Button b in optionButtons)
            {
                if (b == null || b.name.Length == 0) continue;
                int i = b.name[0] - 'A';
                if (i < 0 || i >= 4) continue;

                TMP_Text letter = b.GetComponentInChildren<TMP_Text>();
                if (letter != null)
                {
                    var lrt = letter.rectTransform;
                    lrt.anchorMin = new Vector2(0f, 0f); lrt.anchorMax = new Vector2(0f, 1f); lrt.pivot = new Vector2(0f, 0.5f);
                    lrt.sizeDelta = new Vector2(gridOpts ? 44f : 80f, 0f); lrt.anchoredPosition = new Vector2(gridOpts ? 4f : 8f, 0f);
                    letter.fontSize = gridOpts ? 36f : 46f;
                }

                Texture2D optFig = q.optionFigures != null && i < q.optionFigures.Length ? QuestionBank.LoadFigure(q.optionFigures[i]) : null;
                string optFigUrl = q.optionFigureUrls != null && i < q.optionFigureUrls.Length ? q.optionFigureUrls[i] : null;
                if (optFig != null || !string.IsNullOrEmpty(optFigUrl))
                {
                    var area = NewRect("OptionFigureArea", b.transform);
                    area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one;
                    area.offsetMin = gridOpts ? new Vector2(48f, 8f) : new Vector2(96f, 8f);
                    area.offsetMax = gridOpts ? new Vector2(-8f, -8f) : new Vector2(-14f, -8f);
                    var bg = area.gameObject.AddComponent<Image>();
                    bg.color = Color.white; bg.raycastTarget = false;
                    var raw = NewRect("OptionFigure", area).gameObject.AddComponent<RawImage>();
                    raw.texture = optFig; raw.raycastTarget = false;
                    if (optFig != null)
                    {
                        Canvas.ForceUpdateCanvases();
                        UIFit.FitRawImage(raw, optFig, 1.5f);
                    }
                    else StartCoroutine(QuestionBank.LoadRemoteFigure(optFigUrl, loaded =>
                    {
                        if (raw == null || loaded == null) return;
                        raw.texture = loaded;
                        UIFit.FitRawImage(raw, loaded, 1.5f);
                    }));
                }
                else if (q.options != null && i < q.options.Length)
                {
                    var t = NewRect("OptionText", b.transform).gameObject.AddComponent<TextMeshProUGUI>();
                    if (font != null) t.font = font;
                    t.text = q.options[i];
                    t.enableWordWrapping = true;
                    t.enableAutoSizing = true;
                    t.fontSizeMin = optionFontMin;
                    t.fontSizeMax = optionFontMax;
                    t.alignment = TextAlignmentOptions.MidlineLeft;
                    t.raycastTarget = false;
                    var trt = t.rectTransform;
                    trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                    trt.offsetMin = new Vector2(96f, 6f); trt.offsetMax = new Vector2(-18f, -6f);
                }
            }
        }
        return fig;
    }

    static bool HasOptionFigures(QuestionBank.Question q)
    {
        if (q.optionFigures != null)
            foreach (string n in q.optionFigures) if (!string.IsNullOrEmpty(n)) return true;
        if (q.optionFigureUrls != null)
            foreach (string url in q.optionFigureUrls) if (!string.IsNullOrEmpty(url)) return true;
        return false;
    }

    // 選項是圖時：四個按鈕改成 2×2 方格，讓小圖大一點、看得清楚
    void LayoutOptionGrid()
    {
        RectTransform[] rts = new RectTransform[4];
        foreach (Button b in optionButtons)
        {
            if (b == null || b.name.Length == 0) continue;
            int i = b.name[0] - 'A';
            if (i >= 0 && i < 4) rts[i] = (RectTransform)b.transform;
        }
        float top = float.MinValue, bottom = float.MaxValue;
        foreach (var r in rts)
        {
            if (r == null) return;
            top = Mathf.Max(top, r.anchoredPosition.y + (1f - r.pivot.y) * r.sizeDelta.y);
            bottom = Mathf.Min(bottom, r.anchoredPosition.y - r.pivot.y * r.sizeDelta.y);
        }
        const float gap = 14f;
        float w = (OptionW - gap) / 2f, h = (top - bottom - gap) / 2f;
        for (int i = 0; i < 4; i++)
        {
            var r = rts[i];
            float left = OptionX - r.pivot.x * OptionW + (i % 2) * (w + gap);   // 跟 SetX 一樣以原按鈕左緣為基準
            float tileTop = top - (i / 2) * (h + gap);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(left + r.pivot.x * w, tileTop - (1f - r.pivot.y) * h);
        }
    }

    static void SetX(RectTransform r, float x, float w)
    {
        if (r == null) return;
        r.anchoredPosition = new Vector2(x, r.anchoredPosition.y);
        r.sizeDelta = new Vector2(w, r.sizeDelta.y);
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    /// <summary>從檔名（例如「易_ch6+實習+1+A」「中_ch1_07_B」）整理出難度與章節。</summary>
    public static string DescribeQuestion(string name)
    {
        QuestionBank.Question data = QuestionBank.GetLocal(name);
        return DescribeQuestion(name, data, homeSubjectSelector.GetQuestionSubject(name, data));
    }

    static string DescribeQuestion(string name, QuestionBank.Question bankQuestion, string subject)
    {
        if (string.IsNullOrEmpty(name)) return "";
        string diff = "", color = "#94A3B8";
        switch (name[0])
        {
            case '易': diff = "簡單"; color = "#34D399"; break;
            case '中': diff = "中等"; color = "#FBBF24"; break;
            case '難': diff = "困難"; color = "#F87171"; break;
        }

        var parts = new List<string>();
        Match m = Regex.Match(name, @"ch(\d+)");
        if (m.Success) parts.Add("第 " + int.Parse(m.Groups[1].Value) + " 章");
        if (subject == homeSubjectSelector.AllCustomBanksKey)
        {
            if (bankQuestion != null)
            {
                string bankLabel = !string.IsNullOrWhiteSpace(bankQuestion.bankName)
                    ? bankQuestion.bankName.Trim()
                    : QuestionBank.ResolveCustomBankId(bankQuestion);
                parts.Add(string.IsNullOrEmpty(bankLabel) ? subject : subject + " · " + bankLabel);
            }
            else
            {
                parts.Add(subject + " · <color=#94A3B8>已刪除</color>");
            }
        }
        else if (subject != "電子學")
        {
            parts.Add(subject);
        }

        string[] tokens = name.Split(new[] { '+', '_' }, System.StringSplitOptions.RemoveEmptyEntries);
        string[] sourceLabels = { "實習", "最新", "歷屆", "模擬實習", "模擬電子", "素養" };
        string source = tokens.FirstOrDefault(token => sourceLabels.Contains(token));
        if (!string.IsNullOrEmpty(source)) parts.Add(source);


        if (bankQuestion != null && !string.IsNullOrEmpty(bankQuestion.topic)) parts.Add(bankQuestion.topic);
        string s = diff.Length > 0 ? "<color=" + color + ">● " + diff + "</color>" : "";
        if (parts.Count > 0) s += (s.Length > 0 ? "　　" : "") + string.Join(" · ", parts);
        return s;
    }
}
