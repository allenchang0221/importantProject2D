using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Home 畫面的科目複選選單，並提供自訂題庫 HTML 匯入。</summary>
public sealed class homeSubjectSelector : MonoBehaviour
{
    const string SaveKey = "question_subjects";
    const string LegacySaveKey = "question_subject";
    const string AllSubjects = "全部科目";
    const string DefaultSubject = "電子學";
    static readonly string[] SubjectNames = { "電子學", "電學", "數位邏輯", "程式設計", "微處理機", "自訂題庫" };

    static homeSubjectSelector instance;

    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);
    static readonly Color RowBg = new Color(0.29f, 0.19f, 0.11f, 1f);
    static readonly Color SelectedBg = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color Accent = new Color(0.95f, 0.68f, 0.34f, 1f);

    GameObject canvasGO;
    GameObject dismissGO;
    GameObject menuGO;
    GameObject feedbackGO;
    Text buttonLabel;
    Text feedbackLabel;
    Font font;
    readonly List<Toggle> subjectToggles = new List<Toggle>();
    readonly List<Text> choiceLabels = new List<Text>();
    readonly List<string> optionSubjects = new List<string>();

    struct SubjectChoice
    {
        public string name;
        public int count;

        public SubjectChoice(string name, int count)
        {
            this.name = name;
            this.count = count;
        }
    }

    public static string SelectedSubject
    {
        get
        {
            HashSet<string> selected = ReadSelectedSubjects();
            return selected.Count == 1 && !selected.Contains(AllSubjects) ? selected.First() : AllSubjects;
        }
    }

    static HashSet<string> ReadSelectedSubjects()
    {
        var selected = new HashSet<string>();
        if (PlayerPrefs.HasKey(SaveKey))
        {
            string saved = PlayerPrefs.GetString(SaveKey, "");
            if (saved == AllSubjects) selected.Add(AllSubjects);
            else
                foreach (string item in saved.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                    if (item == AllSubjects || SubjectNames.Contains(item)) selected.Add(item);
            if (selected.Count == 0) selected.Add(AllSubjects);
        }
        else
        {
            string legacy = PlayerPrefs.GetString(LegacySaveKey, AllSubjects);
            selected.Add(legacy == AllSubjects || SubjectNames.Contains(legacy) ? legacy : AllSubjects);
        }
        return selected;
    }

    static void SaveSelectedSubjects(HashSet<string> selected)
    {
        string saved = selected.Contains(AllSubjects)
            ? AllSubjects
            : string.Join("|", SubjectNames.Where(selected.Contains).ToArray());
        PlayerPrefs.SetString(SaveKey, saved);
        PlayerPrefs.Save();
    }

    /// <summary>讀取題目名稱中的科目標籤；未標記的舊題歸入電子學。</summary>
    public static string GetQuestionSubject(string questionName)
    {
        if (string.IsNullOrEmpty(questionName)) return DefaultSubject;

        string id = Path.GetFileNameWithoutExtension(questionName);
        if (id.StartsWith("custom_", StringComparison.OrdinalIgnoreCase)) return "自訂題庫";
        string[] tokens = id.Split(new[] { '_', '+' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string token in tokens)
            foreach (string subject in SubjectNames)
                if (token == subject) return subject;

        return DefaultSubject;
    }

    /// <summary>依 Home 上記住的科目複選條件篩選題目。</summary>
    public static List<string> FilterForSelectedSubject(IEnumerable<string> questions)
    {
        HashSet<string> selected = ReadSelectedSubjects();
        if (selected.Contains(AllSubjects)) return questions.ToList();
        return questions.Where(q => selected.Contains(GetQuestionSubject(q))).ToList();
    }

    static List<string> LoadQuestionNames()
    {
        TextAsset listAsset = Resources.Load<TextAsset>("electronic");
        string listText = listAsset != null
            ? listAsset.text
            : File.ReadAllText(Path.Combine(Application.dataPath, "Resources/electronic.txt"));

        return listText
            .Split(new[] { '{' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .ToList();
    }

    static List<SubjectChoice> BuildChoices()
    {
        List<string> questions;
        try
        {
            questions = LoadQuestionNames();
            questions.AddRange(QuestionBank.CustomIds);
        }
        catch (Exception e)
        {
            Debug.LogWarning("讀取科目題數失敗：" + e.Message);
            questions = new List<string>();
        }

        var choices = new List<SubjectChoice>
        {
            new SubjectChoice(AllSubjects, questions.Count)
        };

        foreach (string subject in SubjectNames)
        {
            int count = questions.Count(q => GetQuestionSubject(q) == subject);
            if (count > 0 || subject == "自訂題庫") choices.Add(new SubjectChoice(subject, count));
        }

        return choices;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        var go = new GameObject("[HomeSubjectSelector]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<homeSubjectSelector>();
    }

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);
        font = retroPixelTypography.LoadFont();
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        CloseDropdown();
        bool visible = scene.name == "home";
        canvasGO.SetActive(visible);
        if (visible && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void Update()
    {
        if (canvasGO != null && canvasGO.activeSelf && menuGO.activeSelf && Input.GetKeyDown(KeyCode.Escape))
            CloseDropdown();
    }

    void BuildUI()
    {
        canvasGO = new GameObject("HomeSubjectCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);

        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 126;

        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        Transform root = canvasGO.transform;
        Button openButton = NewButton(root, "科目：全部科目　▼", RowBg, ToggleDropdown, 30);
        RectTransform openRect = (RectTransform)openButton.transform;
        openRect.anchorMin = openRect.anchorMax = openRect.pivot = new Vector2(0f, 1f);
        openRect.anchoredPosition = new Vector2(30f, -30f);
        openRect.sizeDelta = new Vector2(420f, 72f);
        Outline openOutline = openButton.gameObject.AddComponent<Outline>();
        openOutline.effectColor = Accent;
        openOutline.effectDistance = new Vector2(2f, -2f);
        buttonLabel = openButton.GetComponentInChildren<Text>();
        UpdateButtonLabel();

        RectTransform dismiss = NewRect("DismissSubjectDropdown", root);
        Stretch(dismiss);
        Image dismissImage = dismiss.gameObject.AddComponent<Image>();
        dismissImage.color = new Color(0f, 0f, 0f, 0.01f);
        Button dismissButton = dismiss.gameObject.AddComponent<Button>();
        dismissButton.transition = Selectable.Transition.None;
        dismissButton.onClick.AddListener(CloseDropdown);
        dismissGO = dismiss.gameObject;

        BuildMenu(root);
        BuildFeedback(root);
    }

    void BuildMenu(Transform root)
    {
        List<SubjectChoice> choices = BuildChoices();
        RectTransform menu = NewRect("SubjectDropdown", root);
        menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0f, 1f);
        menu.anchoredPosition = new Vector2(30f, -112f);
        const float rowHeight = 58f;
        menu.sizeDelta = new Vector2(440f, 20f + rowHeight * choices.Count);
        Image panel = menu.gameObject.AddComponent<Image>();
        panel.color = PanelBg;
        Outline edge = menu.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(2f, -2f);

        HashSet<string> selected = ReadSelectedSubjects();
        for (int i = 0; i < choices.Count; i++)
        {
            SubjectChoice choice = choices[i];
            string subject = choice.name;
            var row = NewRect("SubjectRow_" + subject, menu);
            row.anchorMin = new Vector2(0f, 1f);
            row.anchorMax = new Vector2(1f, 1f);
            row.pivot = new Vector2(0.5f, 1f);
            row.anchoredPosition = new Vector2(0f, -10f - rowHeight * i);
            row.sizeDelta = new Vector2(-20f, 52f);
            Image rowImage = row.gameObject.AddComponent<Image>();
            rowImage.color = RowBg;
            rowImage.raycastTarget = true;

            RectTransform box = NewRect("CheckBox", row);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0f, 0.5f);
            box.anchoredPosition = new Vector2(14f, 0f);
            box.sizeDelta = new Vector2(30f, 30f);
            Image boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = PanelBg;
            boxImage.raycastTarget = false;
            Outline boxOutline = box.gameObject.AddComponent<Outline>();
            boxOutline.effectColor = Accent;
            boxOutline.effectDistance = new Vector2(1f, -1f);

            RectTransform mark = NewRect("CheckMark", box);
            mark.anchorMin = Vector2.zero;
            mark.anchorMax = Vector2.one;
            mark.offsetMin = new Vector2(7f, 7f);
            mark.offsetMax = new Vector2(-7f, -7f);
            Image markImage = mark.gameObject.AddComponent<Image>();
            markImage.color = Accent;
            markImage.raycastTarget = false;

            Toggle toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = rowImage;
            toggle.graphic = markImage;
            bool isOn = selected.Contains(AllSubjects) || selected.Contains(subject);
            toggle.isOn = isOn;
            toggle.interactable = subject != "自訂題庫" || choice.count > 0;
            toggle.onValueChanged.AddListener(value => OnSubjectToggled(subject, value));
            subjectToggles.Add(toggle);
            optionSubjects.Add(subject);

            string label = subject + "　(" + choice.count + ")";
            Text choiceLabel;
            if (subject == "自訂題庫")
            {
                Button importButton = NewButton(row, label + "　選檔匯入", SelectedBg, OpenQuestionFilePicker, 24);
                RectTransform importRect = (RectTransform)importButton.transform;
                importRect.anchorMin = new Vector2(0f, 0f);
                importRect.anchorMax = new Vector2(1f, 1f);
                importRect.pivot = new Vector2(0.5f, 0.5f);
                importRect.offsetMin = new Vector2(52f, 2f);
                importRect.offsetMax = new Vector2(-6f, -2f);
                choiceLabel = importButton.GetComponentInChildren<Text>();
                choiceLabel.alignment = TextAnchor.MiddleLeft;
            }
            else
            {
                choiceLabel = NewText(row, label, 26, TextAnchor.MiddleLeft, TextMain);
                choiceLabel.rectTransform.anchorMin = Vector2.zero;
                choiceLabel.rectTransform.anchorMax = Vector2.one;
                choiceLabel.rectTransform.offsetMin = new Vector2(58f, 2f);
                choiceLabel.rectTransform.offsetMax = new Vector2(-8f, -2f);
            }
            choiceLabels.Add(choiceLabel);
        }

        menuGO = menu.gameObject;
        menuGO.SetActive(false);
        dismissGO.SetActive(false);
        RefreshOptionStates();
    }

    void BuildFeedback(Transform root)
    {
        RectTransform rect = NewRect("QuestionImportFeedback", root);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(30f, -112f);
        rect.sizeDelta = new Vector2(480f, 72f);
        Image bg = rect.gameObject.AddComponent<Image>();
        bg.color = PanelBg;
        Outline edge = rect.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(2f, -2f);
        feedbackLabel = NewText(rect, "", 24, TextAnchor.MiddleCenter, TextMain);
        Stretch(feedbackLabel.rectTransform);
        feedbackLabel.rectTransform.offsetMin = new Vector2(12f, 4f);
        feedbackLabel.rectTransform.offsetMax = new Vector2(-12f, -4f);
        feedbackGO = rect.gameObject;
        feedbackGO.SetActive(false);
    }

    void ToggleDropdown()
    {
        if (menuGO.activeSelf) CloseDropdown();
        else
        {
            feedbackGO.SetActive(false);
            dismissGO.SetActive(true);
            menuGO.SetActive(true);
            dismissGO.transform.SetAsLastSibling();
            menuGO.transform.SetAsLastSibling();
        }
    }

    void OnSubjectToggled(string subject, bool isOn)
    {
        HashSet<string> selected = ReadSelectedSubjects();
        if (subject == AllSubjects)
        {
            selected.Clear();
            selected.Add(AllSubjects);
        }
        else
        {
            if (selected.Contains(AllSubjects))
            {
                selected.Clear();
                foreach (string item in SubjectNames) selected.Add(item);
            }
            if (isOn) selected.Add(subject);
            else selected.Remove(subject);

            if (selected.Count == SubjectNames.Length)
            {
                selected.Clear();
                selected.Add(AllSubjects);
            }
            else if (selected.Count == 0) selected.Add(AllSubjects);
        }

        SaveSelectedSubjects(selected);
        UpdateButtonLabel();
        RefreshOptionStates();
    }

    void RefreshOptionStates()
    {
        HashSet<string> selected = ReadSelectedSubjects();
        for (int i = 0; i < subjectToggles.Count; i++)
        {
            Toggle toggle = subjectToggles[i];
            if (toggle == null) continue;
            string subject = optionSubjects[i];
            toggle.SetIsOnWithoutNotify(selected.Contains(AllSubjects) || selected.Contains(subject));
        }
    }

    void RefreshChoiceCounts()
    {
        Dictionary<string, int> counts = BuildChoices().ToDictionary(choice => choice.name, choice => choice.count);
        for (int i = 0; i < choiceLabels.Count; i++)
        {
            int count;
            if (counts.TryGetValue(optionSubjects[i], out count))
                choiceLabels[i].text = optionSubjects[i] + "　(" + count + ")" + (optionSubjects[i] == "自訂題庫" ? "　選檔匯入" : "");
        }
        for (int i = 0; i < subjectToggles.Count; i++)
            if (subjectToggles[i] != null && optionSubjects[i] == "自訂題庫")
                subjectToggles[i].interactable = counts.ContainsKey("自訂題庫") && counts["自訂題庫"] > 0;
        RefreshOptionStates();
    }

    void OpenQuestionFilePicker()
    {
        CloseDropdown();
        CustomQuestionFilePicker.Open(gameObject.name);
    }

    public void OnQuestionHtmlSelected(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".html" && extension != ".htm")
            {
                ShowFeedback("請選擇 .html 或 .htm 檔案。", true);
                return;
            }
            string html = File.ReadAllText(path, Encoding.UTF8);
            ImportQuestionHtml(html, Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception e) { ShowFeedback("讀取題庫失敗：" + e.Message, true); }
    }

    public void OnQuestionHtmlContentSelected(string payload)
    {
        if (string.IsNullOrEmpty(payload)) return;
        int split = payload.IndexOf('\n');
        if (split < 0) { ShowFeedback("無法讀取所選 HTML 檔案。", true); return; }
        try
        {
            string fileName = payload.Substring(0, split);
            string html = Encoding.UTF8.GetString(Convert.FromBase64String(payload.Substring(split + 1)));
            ImportQuestionHtml(html, Path.GetFileNameWithoutExtension(fileName));
        }
        catch (Exception e) { ShowFeedback("匯入題庫失敗：" + e.Message, true); }
    }

    public void OnQuestionPickerError(string message)
    {
        if (!string.IsNullOrEmpty(message)) ShowFeedback("開啟檔案選擇器失敗：" + message, true);
    }

    void ImportQuestionHtml(string html, string fileName)
    {
        int added, updated;
        string error;
        if (!CustomQuestionBankStore.ImportHtml(html, fileName, out added, out updated, out error))
        {
            ShowFeedback(error, true);
            return;
        }

        SaveSelectedSubjects(new HashSet<string> { "自訂題庫" });
        RefreshChoiceCounts();
        UpdateButtonLabel();
        ShowFeedback("題庫匯入完成：新增 " + added + " 題、更新 " + updated + " 題。", false);
    }

    void ShowFeedback(string message, bool isError)
    {
        Debug.Log("自訂題庫：" + message);
        if (feedbackLabel == null || feedbackGO == null) return;
        feedbackLabel.color = isError ? new Color32(255, 180, 155, 255) : TextMain;
        feedbackLabel.text = message;
        feedbackGO.SetActive(true);
        feedbackGO.transform.SetAsLastSibling();
        StopCoroutine("HideFeedback");
        StartCoroutine(HideFeedback());
    }

    IEnumerator HideFeedback()
    {
        yield return new WaitForSeconds(4f);
        if (feedbackGO != null) feedbackGO.SetActive(false);
    }

    public static void ResetForPlayerDataClear()
    {
        if (instance == null) return;
        SaveSelectedSubjects(new HashSet<string> { AllSubjects });
        instance.CloseDropdown();
        instance.UpdateButtonLabel();
        instance.RefreshOptionStates();
    }

    void UpdateButtonLabel()
    {
        if (buttonLabel == null) return;
        HashSet<string> selected = ReadSelectedSubjects();
        string label;
        if (selected.Contains(AllSubjects)) label = AllSubjects;
        else
        {
            string[] names = SubjectNames.Where(selected.Contains).ToArray();
            label = names.Length == 0 ? "未選科目" : names.Length <= 2 ? string.Join("、", names) : names.Length + " 個科目";
        }
        buttonLabel.text = "科目：" + label + "　▼";
    }

    void CloseDropdown()
    {
        if (menuGO != null) menuGO.SetActive(false);
        if (dismissGO != null) dismissGO.SetActive(false);
    }

    Button NewButton(Transform parent, string label, Color background, UnityEngine.Events.UnityAction onClick, int fontSize)
    {
        RectTransform rect = NewRect("Button_" + label, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = background;

        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        Text text = NewText(rect, label, fontSize, TextAnchor.MiddleCenter, TextMain);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(10f, 2f);
        text.rectTransform.offsetMax = new Vector2(-10f, -2f);
        return button;
    }

    Text NewText(Transform parent, string value, int size, TextAnchor anchor, Color color)
    {
        Text text = NewRect("Label", parent).gameObject.AddComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.alignment = anchor;
        text.color = color;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
