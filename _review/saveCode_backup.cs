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
/// 存檔代碼：在 home 場景右上角（「做題紀錄」下方）放一個小的「上傳」圖示按鈕，
/// 點下後跳出視窗，顯示一串代表玩家所有紀錄（圖鑑、做題紀錄、背包）的代碼，可以一鍵複製。
/// 代碼格式：EQ1- + Base64( GZip( JSON ) )。之後要做「輸入代碼還原」時，用 Decode() 解回 JSON 即可。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class saveCode : MonoBehaviour
{
    const string Prefix = "EQ1-";
    static readonly string[] visibleScenes = { "home" };

    // 要打包的 PlayerPrefs 鍵（和 monsterBook / questionHistory / backpack 用的一樣）
    const string KeyDex = "monster_dex";
    const string KeyHistory = "question_history";
    const string KeyBackpack = "backpack_monsters";

    [Serializable]
    public class SaveData
    {
        public int version = 1;
        public string created;     // 產生代碼的時間
        public string dex;         // 圖鑑：怪物名稱以 | 分隔
        public string history;     // 做題紀錄：每行 題目\t作答\t正解\tticks
        public string backpack;    // 背包：怪物名稱以 | 分隔
    }

    // ───────────── 代碼 產生 / 解析 ─────────────
    public static SaveData Collect()
    {
        return new SaveData
        {
            created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            dex = PlayerPrefs.GetString(KeyDex, ""),
            history = PlayerPrefs.GetString(KeyHistory, ""),
            backpack = PlayerPrefs.GetString(KeyBackpack, ""),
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
                return JsonUtility.FromJson<SaveData>(Encoding.UTF8.GetString(outMs.ToArray()));
            }
        }
        catch { return null; }
    }

    static int CountItems(string s, char sep) =>
        string.IsNullOrEmpty(s) ? 0 : s.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries).Length;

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
    static readonly Color PanelBg = new Color(0.07f, 0.09f, 0.16f, 0.98f);
    static readonly Color Accent = new Color(0.39f, 0.40f, 0.95f, 1f);
    static readonly Color TextMain = new Color(0.90f, 0.92f, 0.96f, 1f);
    static readonly Color TextDim = new Color(0.60f, 0.65f, 0.75f, 1f);
    static readonly Color Good = new Color(0.20f, 0.83f, 0.60f, 1f);

    Font font;
    GameObject canvasGO, openButtonGO, panelGO;
    InputField codeField;
    Text summaryText, copyLabel;
    string currentCode = "";
    float copiedUntil;

    void Awake()
    {
        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 32);
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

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
        if (Input.GetKeyDown(KeyCode.Escape)) ClosePanel();
        if (copiedUntil > 0f && Time.unscaledTime > copiedUntil)
        {
            copiedUntil = 0f;
            copyLabel.text = "複製代碼";
        }
    }

    public void OpenPanel()
    {
        var d = Collect();
        currentCode = Encode(d);
        codeField.text = currentCode;
        summaryText.text =
            $"圖鑑 {CountItems(d.dex, '|')} 隻　·　做題紀錄 {CountItems(d.history, '\n')} 筆　·　背包 {CountItems(d.backpack, '|')} 隻" +
            $"　·　代碼長度 {currentCode.Length} 字\n<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>產生時間 {d.created}</color>";
        copyLabel.text = "複製代碼";
        copiedUntil = 0f;
        panelGO.SetActive(true);
        openButtonGO.SetActive(false);
    }

    void ClosePanel()
    {
        if (panelGO != null) panelGO.SetActive(false);
        if (openButtonGO != null) openButtonGO.SetActive(true);
    }

    void CopyCode()
    {
        GUIUtility.systemCopyBuffer = currentCode;
        copyLabel.text = "✓ 已複製！";
        copiedUntil = Time.unscaledTime + 2f;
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
        canvas.sortingOrder = 125;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 右上角小按鈕（「做題紀錄」下方），只有上傳圖示
        var open = NewUI("SaveCodeButton", root);
        open.anchorMin = open.anchorMax = open.pivot = new Vector2(1f, 1f);
        open.anchoredPosition = new Vector2(-30f, -230f);
        open.sizeDelta = new Vector2(80f, 80f);
        var oImg = open.gameObject.AddComponent<Image>();
        oImg.color = new Color(0.18f, 0.22f, 0.45f, 1f);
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
        iconImg.texture = MakeUploadIcon(64, TextMain);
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
        title.fontStyle = FontStyle.Bold;
        Place(title.rectTransform, 0f, 0.7f, 1f, 1f, 50f, 0f, -90f, -20f);

        var close = NewButton(win, "X", new Color(0.55f, 0.15f, 0.15f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        var desc = NewText(win, "這串代碼包含你的怪物圖鑑、做題紀錄和背包內容。複製下來保存或傳給老師即可。", 26, TextAnchor.UpperLeft, TextDim);
        Place(desc.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -140f, -95f);

        summaryText = NewText(win, "", 26, TextAnchor.UpperLeft, TextMain);
        Place(summaryText.rectTransform, 0f, 1f, 1f, 1f, 50f, -50f, -225f, -145f);

        // 代碼框：唯讀的 InputField，可以框選、Ctrl+C
        var box = NewUI("CodeBox", win);
        Place(box, 0f, 1f, 0f, 1f, 50f, -50f, 150f, -235f);
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = new Color(0f, 0f, 0f, 0.35f);
        var text = NewText(box, "", 22, TextAnchor.UpperLeft, new Color(0.75f, 0.85f, 1f, 1f));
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
        codeField.selectionColor = new Color(0.39f, 0.40f, 0.95f, 0.45f);

        // 複製按鈕
        var copy = NewButton(win, "複製代碼", Accent, CopyCode, 36);
        var cpr = (RectTransform)copy.transform;
        cpr.anchorMin = cpr.anchorMax = cpr.pivot = new Vector2(0.5f, 0f);
        cpr.anchoredPosition = new Vector2(0f, 45f);
        cpr.sizeDelta = new Vector2(360f, 84f);
        copyLabel = copy.GetComponentInChildren<Text>();
        copyLabel.fontStyle = FontStyle.Bold;

        panelGO.SetActive(false);
    }

    // 用程式畫一個「上傳」圖示：向上箭頭 + 底部托盤
    static Texture2D MakeUploadIcon(int n, Color c)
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
                // 箭身
                if (fx >= 28f && fx <= 36f && fy >= 22f && fy <= 50f) hit = true;
                // 箭頭（三角形，頂點在 y=60）
                if (fy >= 36f && fy <= 60f && Mathf.Abs(fx - 32f) <= (60f - fy) * 0.75f) hit = true;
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
