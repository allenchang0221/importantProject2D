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

/// <summary>Home 左上角的暱稱、科目複選選單與自訂題庫 HTML 匯入。</summary>
public sealed class homeSubjectSelector : MonoBehaviour, IJoyConBackHandler
{
    const string SaveKey = "question_subjects";
    const string LegacySaveKey = "question_subject";
    const string AllSubjects = "全部科目";
    const string BankKeyPrefix = "custombank:";
    const string DefaultSubject = "電子學";
    const float CornerMargin = 30f;
    const float HeaderWidth = 420f;
    const float NicknameHeight = 60f;
    const float SubjectHeight = 72f;
    const float SubjectTop = CornerMargin + NicknameHeight + 10f;
    const float DropdownTop = SubjectTop + SubjectHeight + 10f;
    static readonly string[] SubjectNames = { "電子學", "電學", "數位邏輯", "程式設計", "微處理機", "自訂題庫" };

    static homeSubjectSelector instance;

    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);
    static readonly Color RowBg = new Color(0.29f, 0.19f, 0.11f, 1f);
    static readonly Color SelectedBg = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color Accent = new Color(0.95f, 0.68f, 0.34f, 1f);

    GameObject canvasGO;
    GameObject dismissGO;
    GameObject menuGO;
    GameObject feedbackGO;
    CanvasGroup header;
    GameObject nameDialogGO;
    Text nicknameLabel;
    Text buttonLabel;
    Text feedbackLabel;
    Text nameTitle, nameHint, namePlaceholder, nameError, confirmLabel;
    InputField nameInput;
    enum NameTarget { Nickname, QuestionBank }
    NameTarget nameTarget;
    IMECompositionMode previousImeMode;
    string pendingHtml;
    string pendingFileName;
    Font font;
    readonly List<Toggle> subjectToggles = new List<Toggle>();
    readonly List<Text> choiceLabels = new List<Text>();
    readonly List<string> optionSubjects = new List<string>();

    public static bool IsNameDialogOpen => instance != null && instance.nameDialogGO != null &&
        instance.nameDialogGO.activeInHierarchy;
    public bool IsJoyConBackAvailable => IsNameDialogOpen || (menuGO != null && menuGO.activeInHierarchy);
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        if (IsNameDialogOpen) CloseNameDialog();
        else CloseDropdown();
        return true;
    }

    struct SubjectChoice
    {
        public string key;
        public string name;
        public int count;

        public SubjectChoice(string key, string name, int count)
        {
            this.key = key;
            this.name = name;
            this.count = count;
        }
    }

    public sealed class QuestionSubjectOption
    {
        public string key;
        public string label;
        public int count;
    }

    public static string AllSubjectsKey => AllSubjects;
    public static string AllCustomBanksKey => "自訂題庫";
    public static bool IsCustomQuestionBankKey(string key) => !string.IsNullOrEmpty(key) && key.StartsWith(BankKeyPrefix, StringComparison.Ordinal);

    /// <summary>取得連機房間可用的科目與自訂題庫選項。</summary>
    public static List<QuestionSubjectOption> GetQuestionSubjectOptions()
    {
        return BuildChoices().Select(choice => new QuestionSubjectOption
        {
            key = choice.key,
            label = choice.name,
            count = choice.count
        }).ToList();
    }

    /// <summary>依指定科目取得固定排序的題目清單，不讀取玩家首頁的個人篩選。</summary>
    public static List<string> QuestionIdsForSubjects(IEnumerable<string> subjectKeys)
    {
        List<string> allQuestions = LoadQuestionNames();
        HashSet<string> selected = new HashSet<string>(subjectKeys ?? Enumerable.Empty<string>());
        if (selected.Count == 0 || selected.Contains(AllSubjects))
            return allQuestions.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();

        return allQuestions.Where(id =>
        {
            string subject = GetQuestionSubject(id);
            if (subject == "自訂題庫")
                return selected.Contains(subject) ||
                    selected.Contains(BankKeyPrefix + QuestionBank.GetCustomBankIdForQuestion(id));
            return selected.Contains(subject);
        }).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
    }

    public static string QuestionSubjectLabel(string key)
    {
        SubjectChoice choice = BuildChoices().FirstOrDefault(item => item.key == key);
        return string.IsNullOrEmpty(choice.key) ? key : choice.name;
    }

    public static string SelectedSubject
    {
        get
        {
            HashSet<string> selected = ReadSelectedSubjects();
            if (selected.Count != 1 || selected.Contains(AllSubjects)) return AllSubjects;
            string only = selected.First();
            if (!only.StartsWith(BankKeyPrefix, StringComparison.Ordinal)) return only;
            string id = only.Substring(BankKeyPrefix.Length);
            QuestionBank.CustomBankInfo bank = QuestionBank.CustomBanks.FirstOrDefault(item => item.id == id);
            return bank != null ? bank.name : AllSubjects;
        }
    }

    static List<string> SelectableKeys()
    {
        var keys = new List<string>(SubjectNames);
        var banks = QuestionBank.CustomBanks;
        if (banks.Count == 0) keys.Remove(AllCustomBanksKey);
        keys.AddRange(banks.Select(bank => BankKeyPrefix + bank.id));
        return keys;
    }

    static HashSet<string> ReadSelectedSubjects()
    {
        var selected = new HashSet<string>();
        if (PlayerPrefs.HasKey(SaveKey))
        {
            string saved = PlayerPrefs.GetString(SaveKey, "");
            if (saved == AllSubjects) selected.Add(AllSubjects);
            else
            {
                var available = SelectableKeys();
                foreach (string item in saved.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                    if (item == AllSubjects || available.Contains(item)) selected.Add(item);
            }
            if (selected.Count == 0) selected.Add(AllSubjects);
        }
        else
        {
            string legacy = PlayerPrefs.GetString(LegacySaveKey, AllSubjects);
            selected.Add(legacy == AllSubjects || SelectableKeys().Contains(legacy) ? legacy : AllSubjects);
        }
        return selected;
    }

    static void SaveSelectedSubjects(HashSet<string> selected)
    {
        string saved = selected.Contains(AllSubjects)
            ? AllSubjects
            : string.Join("|", SelectableKeys().Where(selected.Contains).ToArray());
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
        return questions.Where(q =>
        {
            string subject = GetQuestionSubject(q);
            if (selected.Contains(subject)) return true;
            if (subject != "自訂題庫") return false;
            return selected.Contains(BankKeyPrefix + QuestionBank.GetCustomBankIdForQuestion(q));
        }).ToList();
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
            .Concat(QuestionBank.CustomIds)
            .ToList();
    }

    public static List<string> SelectedQuestionIds()
    {
        return FilterForSelectedSubject(LoadQuestionNames());
    }

    static List<SubjectChoice> BuildChoices()
    {
        List<string> questions;
        try
        {
            questions = LoadQuestionNames();
        }
        catch (Exception e)
        {
            Debug.LogWarning("讀取科目題數失敗：" + e.Message);
            questions = new List<string>();
        }

        var choices = new List<SubjectChoice>
        {
            new SubjectChoice(AllSubjects, AllSubjects, questions.Count)
        };

        foreach (string subject in SubjectNames)
        {
            int count = questions.Count(q => GetQuestionSubject(q) == subject);
            if (count > 0) choices.Add(new SubjectChoice(subject, subject == AllCustomBanksKey ? "全部自訂題庫" : subject, count));
        }

        foreach (QuestionBank.CustomBankInfo bank in QuestionBank.CustomBanks)
            choices.Add(new SubjectChoice(BankKeyPrefix + bank.id, bank.name, bank.count));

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
        PlayerNickname.Changed += ShowNickname;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        PlayerNickname.Changed -= ShowNickname;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        CloseNameDialog();
        CloseDropdown();
        bool visible = scene.name == "home";
        canvasGO.SetActive(visible);
        if (visible)
        {
            ShowNickname(PlayerNickname.Current);
            UpdateButtonLabel();
        }
        if (visible && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void Update()
    {
        if (IsJoyConBackAvailable && Input.GetKeyDown(KeyCode.Escape))
            HandleJoyConBack();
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
        RectTransform headerRect = NewRect("PlayerHeader", root);
        Stretch(headerRect);
        header = headerRect.gameObject.AddComponent<CanvasGroup>();
        RectTransform nameBar = NewRect("PlayerNickname", headerRect);
        nameBar.anchorMin = nameBar.anchorMax = nameBar.pivot = new Vector2(0f, 1f);
        nameBar.anchoredPosition = new Vector2(CornerMargin, -CornerMargin);
        nameBar.sizeDelta = new Vector2(HeaderWidth, NicknameHeight);
        Image nameBg = nameBar.gameObject.AddComponent<Image>();
        nameBg.color = PanelBg;
        Button editName = nameBar.gameObject.AddComponent<Button>();
        editName.targetGraphic = nameBg;
        editName.onClick.AddListener(() => OpenNameDialog(NameTarget.Nickname, PlayerNickname.Current));
        Text caption = NewText(nameBar, "玩家", 24, TextAnchor.MiddleLeft, Accent);
        Place(caption.rectTransform, 0f, 0f, 0f, 1f, 18f, 80f);
        nicknameLabel = NewText(nameBar, "", 30, TextAnchor.MiddleLeft, TextMain);
        Place(nicknameLabel.rectTransform, 0f, 1f, 0f, 1f, 80f, -76f, 8f, -8f);
        FitHeaderText(nicknameLabel);
        Text editLabel = NewText(nameBar, "修改", 22, TextAnchor.MiddleRight, Accent);
        Place(editLabel.rectTransform, 1f, 1f, 0f, 1f, -72f, -16f);

        Button openButton = NewButton(headerRect, "科目：全部科目　▼", RowBg, ToggleDropdown, 30);
        RectTransform openRect = (RectTransform)openButton.transform;
        openRect.anchorMin = openRect.anchorMax = openRect.pivot = new Vector2(0f, 1f);
        openRect.anchoredPosition = new Vector2(CornerMargin, -SubjectTop);
        openRect.sizeDelta = new Vector2(HeaderWidth, SubjectHeight);
        Outline openOutline = openButton.gameObject.AddComponent<Outline>();
        openOutline.effectColor = Accent;
        openOutline.effectDistance = new Vector2(2f, -2f);
        buttonLabel = openButton.GetComponentInChildren<Text>();
        FitHeaderText(buttonLabel);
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
        BuildNameDialog(root);
    }

    static void FitHeaderText(Text label)
    {
        label.supportRichText = false;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 18;
        label.resizeTextMaxSize = label.fontSize;
        label.verticalOverflow = VerticalWrapMode.Truncate;
    }

    void ShowNickname(string nickname)
    {
        nicknameLabel.text = string.IsNullOrEmpty(nickname) ? "尚未設定" : nickname;
    }

    void BuildMenu(Transform root)
    {
        List<SubjectChoice> choices = BuildChoices();
        RectTransform menu = NewRect("SubjectDropdown", root);
        menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0f, 1f);
        menu.anchoredPosition = new Vector2(CornerMargin, -DropdownTop);
        const float rowHeight = 58f;
        // 下方留給虛擬搖桿，超過八列的題庫可捲動。
        menu.sizeDelta = new Vector2(440f, Mathf.Clamp(72f + rowHeight * choices.Count, 180f, 72f + rowHeight * 8));
        Image panel = menu.gameObject.AddComponent<Image>();
        panel.color = PanelBg;
        Outline edge = menu.gameObject.AddComponent<Outline>();
        edge.effectColor = Accent;
        edge.effectDistance = new Vector2(2f, -2f);

        RectTransform viewport = NewRect("ChoiceViewport", menu);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(8f, 64f);
        viewport.offsetMax = new Vector2(-20f, -8f);
        viewport.gameObject.AddComponent<RectMask2D>();
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = new Color(0f, 0f, 0f, 0.01f);

        ScrollRect choiceScroll = menu.gameObject.AddComponent<ScrollRect>();
        choiceScroll.viewport = viewport;
        choiceScroll.horizontal = false;
        choiceScroll.vertical = true;
        choiceScroll.movementType = ScrollRect.MovementType.Clamped;
        choiceScroll.scrollSensitivity = 48f;

        RectTransform content = NewRect("ChoiceContent", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 6f;
        layout.padding = new RectOffset(2, 2, 2, 2);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        choiceScroll.content = content;

        HashSet<string> selected = ReadSelectedSubjects();
        for (int i = 0; i < choices.Count; i++)
        {
            SubjectChoice choice = choices[i];
            string key = choice.key;
            var row = NewRect("SubjectRow_" + key, content);
            LayoutElement rowLayout = row.gameObject.AddComponent<LayoutElement>();
            rowLayout.minHeight = rowLayout.preferredHeight = 52f;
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
            bool isOn = IsSelected(selected, key);
            toggle.isOn = isOn;
            toggle.onValueChanged.AddListener(value => OnSubjectToggled(key, value));
            subjectToggles.Add(toggle);
            optionSubjects.Add(key);

            Text choiceLabel = NewText(row, choice.name + "　(" + choice.count + ")", 26, TextAnchor.MiddleLeft, TextMain);
            choiceLabel.rectTransform.anchorMin = Vector2.zero;
            choiceLabel.rectTransform.anchorMax = Vector2.one;
            choiceLabel.rectTransform.offsetMin = new Vector2(58f, 2f);
            choiceLabel.rectTransform.offsetMax = new Vector2(-8f, -2f);
            choiceLabels.Add(choiceLabel);
        }

        Button addBank = NewButton(menu, "＋ 新增自訂題庫", SelectedBg, OpenQuestionFilePicker, 25);
        RectTransform addRect = (RectTransform)addBank.transform;
        addRect.anchorMin = new Vector2(0f, 0f);
        addRect.anchorMax = new Vector2(1f, 0f);
        addRect.pivot = new Vector2(0.5f, 0f);
        addRect.anchoredPosition = new Vector2(0f, 8f);
        addRect.sizeDelta = new Vector2(-16f, 48f);

        menuGO = menu.gameObject;
        menuGO.SetActive(false);
        dismissGO.SetActive(false);
        RefreshOptionStates();
    }

    void RebuildChoiceMenu()
    {
        if (menuGO != null)
        {
            menuGO.SetActive(false);
            Destroy(menuGO);
        }
        subjectToggles.Clear();
        choiceLabels.Clear();
        optionSubjects.Clear();
        BuildMenu(canvasGO.transform);
    }

    void BuildNameDialog(Transform root)
    {
        RectTransform overlay = NewRect("NameDialog", root);
        Stretch(overlay);
        RectTransform backdrop = NewRect("Backdrop", overlay);
        Stretch(backdrop);
        Image shade = backdrop.gameObject.AddComponent<Image>();
        shade.color = new Color(0f, 0f, 0f, 0.72f);
        // 點背景取消，但不讓手把把整片背景當成按鈕。
        var dismiss = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        dismiss.callback.AddListener(_ => CloseNameDialog());
        backdrop.gameObject.AddComponent<EventTrigger>().triggers.Add(dismiss);

        RectTransform card = NewRect("DialogCard", overlay);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(760f, 430f);
        Image cardImage = card.gameObject.AddComponent<Image>();
        cardImage.color = PanelBg;
        nameTitle = NewText(card, "", 38, TextAnchor.MiddleLeft, TextMain);
        Place(nameTitle.rectTransform, 0f, 1f, 1f, 1f, 42f, -42f, -92f, -30f);
        nameHint = NewText(card, "", 23, TextAnchor.MiddleLeft, TextDim);
        Place(nameHint.rectTransform, 0f, 1f, 1f, 1f, 42f, -42f, -145f, -95f);

        RectTransform inputRect = NewRect("NameInput", card);
        inputRect.anchorMin = new Vector2(0f, 1f);
        inputRect.anchorMax = new Vector2(1f, 1f);
        inputRect.pivot = new Vector2(0.5f, 1f);
        inputRect.offsetMin = new Vector2(42f, -225f);
        inputRect.offsetMax = new Vector2(-42f, -165f);
        Image inputImage = inputRect.gameObject.AddComponent<Image>();
        inputImage.color = new Color(0.98f, 0.94f, 0.84f, 1f);
        nameInput = inputRect.gameObject.AddComponent<InputField>();
        nameInput.targetGraphic = inputImage;
        nameInput.lineType = InputField.LineType.SingleLine;
        Text inputText = NewText(inputRect, "", 26, TextAnchor.MiddleLeft, new Color(0.18f, 0.13f, 0.09f, 1f));
        inputText.supportRichText = false;
        Stretch(inputText.rectTransform);
        inputText.rectTransform.offsetMin = new Vector2(14f, 4f);
        inputText.rectTransform.offsetMax = new Vector2(-14f, -4f);
        namePlaceholder = NewText(inputRect, "", 25, TextAnchor.MiddleLeft, new Color(0.48f, 0.42f, 0.34f, 1f));
        Stretch(namePlaceholder.rectTransform);
        namePlaceholder.rectTransform.offsetMin = new Vector2(14f, 4f);
        namePlaceholder.rectTransform.offsetMax = new Vector2(-14f, -4f);
        nameInput.textComponent = inputText;
        nameInput.placeholder = namePlaceholder;

        nameError = NewText(card, "", 21, TextAnchor.MiddleLeft, new Color32(255, 175, 150, 255));
        Place(nameError.rectTransform, 0f, 1f, 0f, 0f, 42f, -42f, 94f, 132f);
        nameInput.onValueChanged.AddListener(_ => nameError.text = "");

        Button cancel = NewButton(card, "取消", RowBg, CloseNameDialog, 25);
        RectTransform cancelRect = (RectTransform)cancel.transform;
        cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = new Vector2(1f, 0f);
        cancelRect.anchoredPosition = new Vector2(-210f, 28f);
        cancelRect.sizeDelta = new Vector2(150f, 58f);
        Button confirm = NewButton(card, "儲存", SelectedBg, ConfirmName, 25);
        confirmLabel = confirm.GetComponentInChildren<Text>();
        RectTransform confirmRect = (RectTransform)confirm.transform;
        confirmRect.anchorMin = confirmRect.anchorMax = confirmRect.pivot = new Vector2(1f, 0f);
        confirmRect.anchoredPosition = new Vector2(-42f, 28f);
        confirmRect.sizeDelta = new Vector2(150f, 58f);

        nameDialogGO = overlay.gameObject;
        nameDialogGO.SetActive(false);
    }

    void BuildFeedback(Transform root)
    {
        RectTransform rect = NewRect("QuestionImportFeedback", root);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(CornerMargin, -DropdownTop);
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
            RebuildChoiceMenu();
            feedbackGO.SetActive(false);
            dismissGO.SetActive(true);
            menuGO.SetActive(true);
            dismissGO.transform.SetAsLastSibling();
            header.transform.SetAsLastSibling();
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
                foreach (string item in SelectableKeys()) selected.Add(item);
            }
            // 展開「全部自訂題庫」後，取消單一題庫才能確實把它排除。
            if (subject == "自訂題庫" || (subject.StartsWith(BankKeyPrefix, StringComparison.Ordinal) &&
                selected.Remove("自訂題庫")))
            {
                foreach (var bank in QuestionBank.CustomBanks)
                {
                    string key = BankKeyPrefix + bank.id;
                    if (subject == "自訂題庫" && !isOn) selected.Remove(key);
                    else selected.Add(key);
                }
            }
            if (isOn) selected.Add(subject);
            else selected.Remove(subject);

            if (selected.Count == SelectableKeys().Count)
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

    static bool IsSelected(HashSet<string> selected, string key)
    {
        return selected.Contains(AllSubjects) || selected.Contains(key) ||
            (key.StartsWith(BankKeyPrefix, StringComparison.Ordinal) && selected.Contains("自訂題庫"));
    }

    void RefreshOptionStates()
    {
        HashSet<string> selected = ReadSelectedSubjects();
        for (int i = 0; i < subjectToggles.Count; i++)
        {
            Toggle toggle = subjectToggles[i];
            if (toggle == null) continue;
            string subject = optionSubjects[i];
            toggle.SetIsOnWithoutNotify(IsSelected(selected, subject));
        }
    }

    void RefreshChoiceCounts()
    {
        RebuildChoiceMenu();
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
            BeginBankName(html, Path.GetFileNameWithoutExtension(path));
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
            BeginBankName(html, Path.GetFileNameWithoutExtension(fileName));
        }
        catch (Exception e) { ShowFeedback("匯入題庫失敗：" + e.Message, true); }
    }

    public void OnQuestionPickerError(string message)
    {
        if (!string.IsNullOrEmpty(message)) ShowFeedback("開啟檔案選擇器失敗：" + message, true);
    }

    void BeginBankName(string html, string fileName)
    {
        List<QuestionBank.Question> parsed = CustomQuestionHtmlParser.Parse(html, fileName);
        if (parsed.Count == 0)
        {
            ShowFeedback("找不到可匯入的題目，請確認每題有四個選項和答案標記。", true);
            return;
        }

        pendingHtml = html;
        pendingFileName = fileName;
        OpenNameDialog(NameTarget.QuestionBank, fileName);
    }

    void OpenNameDialog(NameTarget target, string currentName)
    {
        if (IsNameDialogOpen) return;
        CloseDropdown();
        feedbackGO.SetActive(false);
        nameTarget = target;
        bool nickname = target == NameTarget.Nickname;
        nameTitle.text = nickname ? "修改暱稱" : "新增自訂題庫";
        nameHint.text = nickname
            ? $"最多 {PlayerNickname.MaxLength} 字，會顯示在首頁和區域網路對戰中。"
            : "請為這份題庫命名，名稱會顯示在科目勾選清單。";
        namePlaceholder.text = nickname ? "請輸入玩家暱稱" : "輸入題庫名稱";
        confirmLabel.text = nickname ? "儲存" : "新增題庫";
        nameInput.characterLimit = nickname ? PlayerNickname.MaxLength : 40;
        nameInput.text = currentName;
        nameError.text = "";
        previousImeMode = Input.imeCompositionMode;
        Input.imeCompositionMode = IMECompositionMode.Auto;
        header.interactable = false;
        nameDialogGO.transform.SetAsLastSibling();
        nameDialogGO.SetActive(true);
        nameInput.Select();
        nameInput.ActivateInputField();
    }

    void ConfirmName()
    {
        if (nameTarget == NameTarget.QuestionBank)
        {
            ConfirmBankName();
            return;
        }

        if (!PlayerNickname.TrySave(nameInput.text, out _))
        {
            nameError.text = "請輸入玩家暱稱。";
            nameInput.Select();
            nameInput.ActivateInputField();
            return;
        }
        CloseNameDialog();
    }

    void ConfirmBankName()
    {
        string name = nameInput.text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            nameError.text = "請輸入題庫名稱。";
            return;
        }

        string bankId = CustomQuestionBankStore.GetBankId(name);
        QuestionBank.CustomBankInfo sameId = QuestionBank.CustomBanks.FirstOrDefault(bank => bank.id == bankId);
        if (sameId != null && !string.Equals(sameId.name, name, StringComparison.CurrentCultureIgnoreCase))
        {
            nameError.text = "這個名稱與現有題庫太相似，請換個名稱。";
            return;
        }
        if (CustomQuestionBankStore.HasBankName(name, bankId))
        {
            nameError.text = "已有同名題庫，請換個名稱。";
            return;
        }

        int added, updated;
        string error;
        if (!CustomQuestionBankStore.ImportHtml(pendingHtml, pendingFileName, name, out bankId, out added, out updated, out error))
        {
            nameError.text = error;
            return;
        }

        CloseNameDialog();
        SaveSelectedSubjects(new HashSet<string> { BankKeyPrefix + bankId });
        RefreshChoiceCounts();
        UpdateButtonLabel();
        ShowFeedback("題庫匯入完成：新增 " + added + " 題、更新 " + updated + " 題。", false);
    }

    void CloseNameDialog()
    {
        if (!nameDialogGO.activeSelf) return;
        nameDialogGO.SetActive(false);
        header.interactable = true;
        Input.imeCompositionMode = previousImeMode;
        pendingHtml = null;
        pendingFileName = null;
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
        instance.CloseNameDialog();
        instance.CloseDropdown();
        instance.UpdateButtonLabel();
        instance.RebuildChoiceMenu();
    }

    public static string SelectionLabel()
    {
        HashSet<string> selected = ReadSelectedSubjects();
        if (selected.Contains(AllSubjects)) return AllSubjects;
        string[] names = BuildChoices()
            .Where(choice => choice.key != AllSubjects && selected.Contains(choice.key))
            .Where(choice => !selected.Contains("自訂題庫") || !choice.key.StartsWith(BankKeyPrefix, StringComparison.Ordinal))
            .Select(choice => choice.name).ToArray();
        return names.Length == 0 ? "未選科目" : names.Length <= 2 ? string.Join("、", names) : names.Length + " 個科目";
    }

    void UpdateButtonLabel()
    {
        if (buttonLabel != null) buttonLabel.text = "科目：" + SelectionLabel() + "　▼";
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

    static void Place(RectTransform rect, float xMin, float xMax, float yMin, float yMax,
                      float left, float right, float bottom = 0f, float top = 0f)
    {
        rect.anchorMin = new Vector2(xMin, yMin);
        rect.anchorMax = new Vector2(xMax, yMax);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(right, top);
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
