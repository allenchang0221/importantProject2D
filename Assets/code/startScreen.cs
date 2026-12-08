using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 起始畫面（start 場景，非 home）：
/// - 顯示遊戲標題、目前本機存檔摘要、開始遊戲按鈕。
/// - 提供「上傳遊戲資料（複製代碼）」與「下載遊戲資料（還原代碼）」按鈕（已從 home 移到此畫面）。
/// </summary>
public class startScreen : MonoBehaviour
{
    const string StartScene = "start";
    const string HomeScene = "home";

    static readonly Color BgTop = new Color(0.06f, 0.09f, 0.17f, 1f);
    static readonly Color CardBg = new Color(0.10f, 0.14f, 0.25f, 0.96f);
    static readonly Color Accent = new Color(0.39f, 0.40f, 0.95f, 1f);
    static readonly Color AccentSub = new Color(0.18f, 0.23f, 0.44f, 1f);
    static readonly Color TextMain = new Color(0.94f, 0.96f, 1f, 1f);
    static readonly Color TextDim = new Color(0.64f, 0.70f, 0.82f, 1f);
    static readonly Color Good = new Color(0.20f, 0.83f, 0.60f, 1f);

    static startScreen instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[StartScreen]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<startScreen>();
    }

    public static void RefreshSummary()
    {
        if (instance != null) instance.UpdateSummary();
    }

    Font font;
    GameObject canvasGO;
    Text summaryText;

    void Awake()
    {
        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 32);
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
        bool active = scene.name == StartScene;
        if (canvasGO != null) canvasGO.SetActive(active);
        if (!active) return;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        UpdateSummary();
    }

    void UpdateSummary()
    {
        if (summaryText == null) return;
        var d = saveCode.Collect();
        int dex = CountItems(d.dex, '|');
        int hist = CountItems(d.history, '\n');
        int bag = CountItems(d.backpack, '|');

        if (dex == 0 && hist == 0 && bag == 0)
        {
            summaryText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(TextDim)}>目前沒有本機玩家紀錄，可直接開始或匯入存檔代碼</color>";
        }
        else
        {
            summaryText.text =
                $"<color=#{ColorUtility.ToHtmlStringRGB(Good)}>● 目前本機紀錄</color>　　" +
                $"圖鑑 <b>{dex}</b> 隻　·　做題紀錄 <b>{hist}</b> 筆　·　背包 <b>{bag}</b> 隻";
        }
    }

    static int CountItems(string s, char sep) =>
        string.IsNullOrEmpty(s) ? 0 : s.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries).Length;

    void StartGame()
    {
        if (studyGuard.IsBlocked) return;
        playerControl.playerPos = new Vector2(0f, 0f);
        SceneManager.LoadScene(HomeScene);
    }

    void BuildUI()
    {
        canvasGO = new GameObject("StartScreenCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        // 全螢幕背景
        var bg = NewUI("Background", canvasGO.transform);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = BgTop;

        // 置中卡片
        var card = NewUI("TitleCard", canvasGO.transform);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(1140f, 760f);
        card.gameObject.AddComponent<Image>().color = CardBg;
        var cardOl = card.gameObject.AddComponent<Outline>();
        cardOl.effectColor = Accent;
        cardOl.effectDistance = new Vector2(3f, -3f);

        var title = NewText(card, "互動學習冒險", 76, TextAnchor.MiddleCenter, TextMain);
        title.fontStyle = FontStyle.Bold;
        Place(title.rectTransform, 0.06f, 0.94f, 0.72f, 0.92f);

        var sub = NewText(card, "答對題目收服怪獸，打造你的學習圖鑑", 30, TextAnchor.MiddleCenter, TextDim);
        Place(sub.rectTransform, 0.08f, 0.92f, 0.62f, 0.73f);

        // 本機紀錄摘要框
        var statusBox = NewUI("StatusBox", card);
        Place(statusBox, 0.10f, 0.90f, 0.47f, 0.59f);
        statusBox.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.30f);
        summaryText = NewText(statusBox, "", 28, TextAnchor.MiddleCenter, TextMain);
        Stretch(summaryText.rectTransform);

        // 開始遊戲主按鈕
        var startBtn = NewButton(card, "開始遊戲", Accent, StartGame, 42);
        startBtn.GetComponentInChildren<Text>().fontStyle = FontStyle.Bold;
        var srt = (RectTransform)startBtn.transform;
        srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(0.5f, 0.5f);
        srt.anchoredPosition = new Vector2(0f, -55f);
        srt.sizeDelta = new Vector2(560f, 108f);
        var sol = startBtn.gameObject.AddComponent<Outline>();
        sol.effectColor = new Color(0.62f, 0.65f, 1f, 0.9f);
        sol.effectDistance = new Vector2(3f, -3f);

        // 上傳 / 下載遊戲資料按鈕（從 home 移到此處）
        var uploadBtn = NewIconButton(card, "上傳遊戲資料", "複製代碼並清除紀錄", AccentSub,
            saveCode.MakeIcon(64, TextMain, true), saveCode.ShowUpload);
        var urt = (RectTransform)uploadBtn.transform;
        urt.anchorMin = urt.anchorMax = urt.pivot = new Vector2(0.5f, 0.5f);
        urt.anchoredPosition = new Vector2(-220f, -210f);
        urt.sizeDelta = new Vector2(410f, 112f);

        var downloadBtn = NewIconButton(card, "下載遊戲資料", "貼上存檔代碼還原", AccentSub,
            saveCode.MakeIcon(64, TextMain, false), saveCode.ShowRestore);
        var drt = (RectTransform)downloadBtn.transform;
        drt.anchorMin = drt.anchorMax = drt.pivot = new Vector2(0.5f, 0.5f);
        drt.anchoredPosition = new Vector2(220f, -210f);
        drt.sizeDelta = new Vector2(410f, 112f);

        var note = NewText(card, "提示：複製存檔代碼（上傳）後，會自動清除目前的本機玩家紀錄", 22, TextAnchor.MiddleCenter, TextDim);
        Place(note.rectTransform, 0.06f, 0.94f, 0.04f, 0.13f);

        canvasGO.SetActive(false);
    }

    Button NewIconButton(Transform parent, string title, string subtitle, Color bg, Texture2D iconTex, UnityAction onClick)
    {
        var r = NewUI("DataButton", parent);
        var img = r.gameObject.AddComponent<Image>();
        img.color = bg;
        var b = r.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(onClick);
        var ol = r.gameObject.AddComponent<Outline>();
        ol.effectColor = Accent;
        ol.effectDistance = new Vector2(2f, -2f);

        var icon = NewUI("Icon", r);
        icon.anchorMin = icon.anchorMax = icon.pivot = new Vector2(0f, 0.5f);
        icon.anchoredPosition = new Vector2(22f, 0f);
        icon.sizeDelta = new Vector2(54f, 54f);
        var ri = icon.gameObject.AddComponent<RawImage>();
        ri.texture = iconTex;
        ri.raycastTarget = false;

        var t1 = NewText(r, title, 28, TextAnchor.LowerLeft, TextMain);
        t1.fontStyle = FontStyle.Bold;
        t1.rectTransform.anchorMin = new Vector2(0f, 0.48f);
        t1.rectTransform.anchorMax = new Vector2(1f, 0.92f);
        t1.rectTransform.offsetMin = new Vector2(92f, 0f);
        t1.rectTransform.offsetMax = new Vector2(-14f, 0f);

        var t2 = NewText(r, subtitle, 20, TextAnchor.UpperLeft, TextDim);
        t2.rectTransform.anchorMin = new Vector2(0f, 0.08f);
        t2.rectTransform.anchorMax = new Vector2(1f, 0.48f);
        t2.rectTransform.offsetMin = new Vector2(92f, 0f);
        t2.rectTransform.offsetMax = new Vector2(-14f, 0f);

        return b;
    }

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

    static void Place(RectTransform r, float xMin, float xMax, float yMin, float yMax)
    {
        r.anchorMin = new Vector2(xMin, yMin);
        r.anchorMax = new Vector2(xMax, yMax);
        r.offsetMin = r.offsetMax = Vector2.zero;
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
