using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shows "複習建議" from afar and a study-history-based AI suggestion near the home statue.
/// </summary>
public sealed class statueAdvisor : MonoBehaviour
{
    const string StatueName = "PF Props - Statue 01";
    const float AdviceDistance = 3.5f;
    const int HistoryLimit = 16;
    const string FarLabel = "複習建議";
    const string NoHistoryMessage = "先完成幾題挑戰，石像就能依照你的作答給你學習建議。";
    const string LoadingMessage = "石像正在翻閱你的做題紀錄...";
    const float ButtonHeight = 64f;
    const float MinAdviceWidth = 360f;
    const float MaxAdviceWidth = 700f;
    const float MinAdviceHeight = 112f;
    const float MaxAdviceHeight = 300f;
    const float TextPaddingX = 28f;
    const float TextPaddingY = 24f;

    static readonly Color PanelColor = new Color(0.16f, 0.095f, 0.055f, 0.96f);
    static readonly Color BorderColor = new Color(0.78f, 0.49f, 0.23f, 1f);
    static readonly Color TextColor = new Color(0.96f, 0.87f, 0.69f, 1f);
    static readonly Color MutedColor = new Color(0.82f, 0.69f, 0.49f, 1f);

    Transform statue;
    Canvas canvas;
    RectTransform canvasRect;
    RectTransform panelRect;
    Text message;
    Button explanationButton;
    aiFeedBack ai;
    Camera sceneCamera;
    bool nearStatue;
    bool requestRunning;
    string lastHistoryKey;
    string cachedAdvice;

    void Start()
    {
        GameObject statueObject = GameObject.Find(StatueName);
        if (statueObject == null)
        {
            Debug.LogWarning("Statue advisor could not find the home statue: " + StatueName);
            enabled = false;
            return;
        }

        statue = statueObject.transform;
        sceneCamera = Camera.main;
        ai = gameObject.AddComponent<aiFeedBack>();
        BuildDialogueBox();
    }

    void OnDestroy()
    {
        if (canvas != null) Destroy(canvas.gameObject);
    }

    void Update()
    {
        if (statue == null || message == null) return;

        bool nowNear = Vector2.Distance(transform.position, statue.position) <= AdviceDistance;
        if (nowNear != nearStatue)
        {
            nearStatue = nowNear;
            message.fontSize = nearStatue ? 27 : 24;
            message.color = nearStatue ? TextColor : MutedColor;
            message.alignment = nearStatue ? TextAnchor.UpperLeft : TextAnchor.MiddleCenter;

            if (!nearStatue) SetMessage(FarLabel);
            else if (requestRunning) SetMessage(LoadingMessage);
            else if (questionHistory.GetRecentRecords(1).Count == 0) SetMessage(NoHistoryMessage);
            else SetMessage("依最近的作答紀錄提供學習建議", showButton: true);
        }

        bool shouldShow = IsStatueOnScreen();
        if (canvas.gameObject.activeSelf != shouldShow)
            canvas.gameObject.SetActive(shouldShow);

        if (shouldShow) PositionDialogueBox();
    }

    bool IsStatueOnScreen()
    {
        if (sceneCamera == null) sceneCamera = Camera.main;
        if (sceneCamera == null || statue == null) return false;

        Vector3 viewportPoint = sceneCamera.WorldToViewportPoint(statue.position);
        return viewportPoint.z > 0f && viewportPoint.x >= 0f && viewportPoint.x <= 1f &&
            viewportPoint.y >= 0f && viewportPoint.y <= 1f;
    }

    void ShowAdvice()
    {
        if (!nearStatue || requestRunning) return;
        List<questionHistory.Record> records = questionHistory.GetRecentRecords(HistoryLimit);
        if (records.Count == 0)
        {
            SetMessage(NoHistoryMessage);
            return;
        }

        string historyKey = BuildHistoryKey(records);

        if (historyKey == lastHistoryKey && !string.IsNullOrWhiteSpace(cachedAdvice))
        {
            SetMessage(cachedAdvice);
            return;
        }

        lastHistoryKey = historyKey;
        requestRunning = true;
        cachedAdvice = null;
        SetMessage(LoadingMessage);

        StartCoroutine(ai.Explain(BuildPrompt(records), null,
            status => { },
            result =>
            {
                requestRunning = false;
                cachedAdvice = FormatAdvice(result);
                if (nearStatue && message != null) SetMessage(cachedAdvice);
            },
            error =>
            {
                requestRunning = false;
                lastHistoryKey = null;
                if (nearStatue && message != null)
                    SetMessage("暫時無法取得建議，請稍後再試。", showButton: true);
                Debug.LogWarning("Statue advisor request failed: " + error);
            }));
    }

    static string BuildHistoryKey(List<questionHistory.Record> records)
    {
        var sb = new StringBuilder();
        foreach (var record in records)
            sb.Append(record.question).Append('|').Append(record.answer).Append('|')
              .Append(record.correct).Append('|').Append(record.time.Ticks).Append(';');
        return sb.ToString();
    }

    static string BuildPrompt(List<questionHistory.Record> records)
    {
        int correct = 0, incorrect = 0, unanswered = 0;
        var sb = new StringBuilder();
        sb.AppendLine("你是繁體中文的親切學習導師。請根據以下最近的作答紀錄，給學生具體、可執行的學習建議。")
          .AppendLine("請只輸出 1 到 2 句精簡建議，最多 55 個中文字。不要評斷或臆測。")
          .AppendLine("優先指出最需要複習的一個概念，並給一個可執行的下一步。")
          .AppendLine("作答紀錄（新到舊）：");

        for (int i = 0; i < records.Count; i++)
        {
            questionHistory.Record record = records[i];
            if (!record.Answered) unanswered++;
            else if (record.IsCorrect) correct++;
            else incorrect++;

            QuestionBank.Question question = QuestionBank.Get(record.question);
            string stem = !string.IsNullOrWhiteSpace(record.questionText)
                ? record.questionText
                : question != null ? question.stem : record.question;
            stem = Regex.Replace(stem ?? "", "<[^>]+>", " ").Trim();
            if (stem.Length > 180) stem = stem.Substring(0, 180) + "…";

            sb.Append(i + 1).Append(". 題目：").Append(string.IsNullOrEmpty(stem) ? "（題目文字未保存）" : stem)
              .Append("；學生作答：").Append(record.Answered ? record.answer.ToString() : "未作答")
              .Append("；正確答案：").Append(record.correct).AppendLine();
        }

        sb.Append("統計：答對 ").Append(correct).Append(" 題、答錯 ").Append(incorrect)
          .Append(" 題、未作答 ").Append(unanswered).Append(" 題。");
        return sb.ToString();
    }

    static string FormatAdvice(string result)
    {
        if (string.IsNullOrWhiteSpace(result))
            return "石像暫時沒有給出建議，等一下再來看看吧。";

        string clean = Regex.Replace(result.Trim(), @"\*\*|__|`", "");
        clean = Regex.Replace(clean, @"(?m)^\s*[-*]\s+", "• ");
        clean = Regex.Replace(clean, @"\s+", " ").Trim();
        return clean.Length > 72 ? clean.Substring(0, 69).TrimEnd() + "…" : clean;
    }

    void BuildDialogueBox()
    {
        var root = new GameObject("StatueAdviceCanvas", typeof(RectTransform));
        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30;
        canvas.pixelPerfect = false;
        canvasRect = root.GetComponent<RectTransform>();

        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        root.AddComponent<GraphicRaycaster>();

        var panel = new GameObject("StatueAdvicePanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(root.transform, false);
        panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.sizeDelta = new Vector2(210f, 84f);
        Image panelImage = panel.GetComponent<Image>();
        panelImage.color = PanelColor;
        panelImage.raycastTarget = false;
        var outline = panel.AddComponent<Outline>();
        outline.effectColor = BorderColor;
        outline.effectDistance = new Vector2(3f, -3f);
        outline.useGraphicAlpha = true;

        var textObject = new GameObject("AdviceText", typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(panel.transform, false);
        var rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        message = textObject.GetComponent<Text>();
        message.font = retroPixelTypography.LoadFont();
        message.fontSize = 24;
        message.color = MutedColor;
        message.alignment = TextAnchor.MiddleCenter;
        message.horizontalOverflow = HorizontalWrapMode.Wrap;
        message.verticalOverflow = VerticalWrapMode.Truncate;
        message.raycastTarget = false;

        explanationButton = ExplanationButton.Create(panelRect, new Vector2(224f, ButtonHeight), 29, ShowAdvice, "顯示建議");
        var buttonRect = (RectTransform)explanationButton.transform;
        buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = new Vector2(0.5f, 0f);
        buttonRect.anchoredPosition = new Vector2(0f, TextPaddingY);
        SetMessage(FarLabel);
        PositionDialogueBox();
        canvas.gameObject.SetActive(false);
    }

    void SetMessage(string value, bool showButton = false)
    {
        if (message == null || panelRect == null) return;
        explanationButton.gameObject.SetActive(showButton && nearStatue);
        float actionHeight = explanationButton.gameObject.activeSelf ? ButtonHeight + 12f : 0f;
        message.rectTransform.anchoredPosition = new Vector2(0f, actionHeight * 0.5f);
        message.text = value ?? "";

        if (!nearStatue)
        {
            panelRect.sizeDelta = new Vector2(156f, 48f);
            message.rectTransform.sizeDelta = new Vector2(140f, 36f);
            return;
        }

        float maxWidth = Mathf.Min(MaxAdviceWidth, canvasRect.rect.width - 36f);
        float textWidth = Mathf.Clamp(message.preferredWidth, MinAdviceWidth - TextPaddingX * 2f,
            maxWidth - TextPaddingX * 2f);
        float width = textWidth + TextPaddingX * 2f;
        float maxHeight = Mathf.Min(MaxAdviceHeight, canvasRect.rect.height - 36f) - actionHeight;
        message.rectTransform.sizeDelta = new Vector2(textWidth, maxHeight - TextPaddingY * 2f);

        // Keep unusually long responses within the visible dialog area.
        string fullText = message.text;
        float availableTextHeight = maxHeight - TextPaddingY * 2f;
        if (message.preferredHeight > availableTextHeight)
        {
            int low = 0, high = fullText.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                message.text = fullText.Substring(0, mid).TrimEnd() + "…";
                if (message.preferredHeight <= availableTextHeight) low = mid;
                else high = mid - 1;
            }
            message.text = fullText.Substring(0, low).TrimEnd() + "…";
        }

        float height = Mathf.Clamp(message.preferredHeight + TextPaddingY * 2f,
            MinAdviceHeight, maxHeight);
        panelRect.sizeDelta = new Vector2(width, height + actionHeight);
        message.rectTransform.sizeDelta = new Vector2(textWidth, height - TextPaddingY * 2f);
    }

    void PositionDialogueBox()
    {
        if (panelRect == null || canvasRect == null || statue == null) return;
        if (sceneCamera == null) sceneCamera = Camera.main;
        if (sceneCamera == null) return;

        Renderer statueRenderer = statue.GetComponentInChildren<Renderer>();
        Vector3 worldTop = statueRenderer != null
            ? new Vector3(statueRenderer.bounds.center.x, statueRenderer.bounds.max.y + 0.18f, statueRenderer.bounds.center.z)
            : statue.position + Vector3.up * 1.8f;
        Vector3 screenPoint = sceneCamera.WorldToScreenPoint(worldTop);
        if (screenPoint.z <= 0f) return;

        Vector2 localPoint;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPoint, null, out localPoint)) return;

        Rect bounds = canvasRect.rect;
        float halfWidth = panelRect.rect.width * 0.5f;
        float height = panelRect.rect.height;
        float panelX = Mathf.Clamp(localPoint.x,
            bounds.xMin + halfWidth + 14f, bounds.xMax - halfWidth - 14f);
        float panelBottom = Mathf.Clamp(localPoint.y + 18f,
            bounds.yMin + 14f, bounds.yMax - height - 14f);
        panelRect.anchoredPosition = new Vector2(panelX, panelBottom);
    }
}
