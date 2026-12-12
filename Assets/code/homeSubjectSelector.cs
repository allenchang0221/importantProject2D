using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Home 畫面的科目下拉選單，並提供題目清單依科目篩選。
/// </summary>
public sealed class homeSubjectSelector : MonoBehaviour
{
    const string SaveKey = "question_subject";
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
    Text buttonLabel;
    Font font;
    readonly List<Button> optionButtons = new List<Button>();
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
            string selected = PlayerPrefs.GetString(SaveKey, AllSubjects);
            return selected == AllSubjects || SubjectNames.Contains(selected) ? selected : AllSubjects;
        }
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

    /// <summary>依 Home 上記住的選擇篩選題目。</summary>
    public static List<string> FilterForSelectedSubject(IEnumerable<string> questions)
    {
        string selected = SelectedSubject;
        if (selected == AllSubjects) return questions.ToList();
        return questions.Where(q => GetQuestionSubject(q) == selected).ToList();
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
            if (count > 0) choices.Add(new SubjectChoice(subject, count));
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
        openRect.sizeDelta = new Vector2(380f, 72f);
        Outline openOutline = openButton.gameObject.AddComponent<Outline>();
        openOutline.effectColor = Accent;
        openOutline.effectDistance = new Vector2(2f, -2f);
        buttonLabel = openButton.GetComponentInChildren<Text>();
        UpdateButtonLabel();
        RefreshOptionColors();

        RectTransform dismiss = NewRect("DismissSubjectDropdown", root);
        Stretch(dismiss);
        Image dismissImage = dismiss.gameObject.AddComponent<Image>();
        dismissImage.color = new Color(0f, 0f, 0f, 0.01f);
        Button dismissButton = dismiss.gameObject.AddComponent<Button>();
        dismissButton.transition = Selectable.Transition.None;
        dismissButton.onClick.AddListener(CloseDropdown);
        dismissGO = dismiss.gameObject;

        List<SubjectChoice> choices = BuildChoices();
        RectTransform menu = NewRect("SubjectDropdown", root);
        menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0f, 1f);
        menu.anchoredPosition = new Vector2(30f, -112f);
        const float rowHeight = 56f;
        menu.sizeDelta = new Vector2(380f, 20f + rowHeight * choices.Count);
        Image panel = menu.gameObject.AddComponent<Image>();
        panel.color = PanelBg;
        Outline edge = menu.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(2f, -2f);

        for (int i = 0; i < choices.Count; i++)
        {
            SubjectChoice choice = choices[i];
            string subject = choice.name;
            string label = choice.name + "　(" + choice.count + ")";
            Color bg = subject == SelectedSubject ? SelectedBg : RowBg;
            Button option = NewButton(menu, label, bg, () => SelectSubject(subject), 27);
            RectTransform optionRect = (RectTransform)option.transform;
            optionRect.anchorMin = new Vector2(0f, 1f);
            optionRect.anchorMax = new Vector2(1f, 1f);
            optionRect.pivot = new Vector2(0.5f, 1f);
            optionRect.anchoredPosition = new Vector2(0f, -10f - rowHeight * i);
            optionRect.sizeDelta = new Vector2(-20f, 50f);
            optionButtons.Add(option);
            optionSubjects.Add(subject);
        }

        menuGO = menu.gameObject;
        menuGO.SetActive(false);
        dismissGO.SetActive(false);
    }

    void ToggleDropdown()
    {
        if (menuGO.activeSelf) CloseDropdown();
        else
        {
            dismissGO.SetActive(true);
            menuGO.SetActive(true);
            dismissGO.transform.SetAsLastSibling();
            menuGO.transform.SetAsLastSibling();
        }
    }

    void SelectSubject(string subject)
    {
        PlayerPrefs.SetString(SaveKey, subject);
        PlayerPrefs.Save();
        UpdateButtonLabel();
        RefreshOptionColors();
        CloseDropdown();
    }

    void RefreshOptionColors()
    {
        for (int i = 0; i < optionButtons.Count; i++)
        {
            if (optionButtons[i] == null) continue;
            Image image = optionButtons[i].targetGraphic as Image;
            if (image != null)
                image.color = optionSubjects[i] == SelectedSubject ? SelectedBg : RowBg;
        }
    }
    public static void ResetForPlayerDataClear()
    {
        if (instance == null) return;
        instance.CloseDropdown();
        instance.UpdateButtonLabel();
        instance.RefreshOptionColors();
    }

    void UpdateButtonLabel()
    {
        if (buttonLabel != null) buttonLabel.text = "科目：" + SelectedSubject + "　▼";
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
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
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
