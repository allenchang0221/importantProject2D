using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 怪獸圖鑑：在 home 場景右上角顯示「圖鑑」按鈕，點下打開書冊，列出所有怪獸。
/// 捕獲過的怪獸顯示圖片和名字，還沒捕獲的只顯示黑色剪影和 ???。
/// 捕獲紀錄和背包分開保存，背包清空也不會影響圖鑑。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class monsterBook : MonoBehaviour, IJoyConBackHandler
{
    const string SaveKey = "monster_dex";

    // 只在這些場景顯示圖鑑按鈕
    static readonly string[] visibleScenes = { "home" };

    // ───────────── 捕獲紀錄 ─────────────
    static HashSet<string> caught;
    static HashSet<string> Caught
    {
        get
        {
            if (caught == null)
            {
                string s = PlayerPrefs.GetString(SaveKey, "");
                caught = new HashSet<string>(s.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                // 第一次使用圖鑑時，把背包裡已經有的怪獸補登記進來
                int before = caught.Count;
                foreach (var n in backpack.Items) caught.Add(n);
                if (caught.Count != before) Save();
            }
            return caught;
        }
    }

    /// <summary>登記捕獲（backpack.Add 會呼叫）</summary>
    public static void Register(string spriteName)
    {
        if (string.IsNullOrEmpty(spriteName)) return;
        if (Caught.Add(spriteName)) Save();
    }

    /// <summary>重新從 PlayerPrefs 讀取（還原存檔代碼後呼叫）</summary>
    public static void ReloadFromPrefs() { caught = null; }

    public static bool IsCaught(string spriteName) => Caught.Contains(spriteName);

    static void Save()
    {
        PlayerPrefs.SetString(SaveKey, string.Join("|", caught));
        PlayerPrefs.Save();
    }

    // ───────────── 自動建立 ─────────────
    static monsterBook instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[MonsterBook]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<monsterBook>();
    }

    // ───────────── 版面設定 ─────────────
    const float BookW = 1500f, BookH = 900f;
    const int Cols = 3, Rows = 2;
    const int PerPage = Cols * Rows;       // 一頁 6 隻
    const int PerSpread = PerPage * 2;     // 左右兩頁共 12 隻

    static readonly Color Leather = new Color(0.40f, 0.20f, 0.10f, 1f);
    static readonly Color LeatherDark = new Color(0.26f, 0.12f, 0.06f, 1f);
    static readonly Color Paper = new Color(0.96f, 0.91f, 0.78f, 1f);
    static readonly Color Ink = new Color(0.30f, 0.18f, 0.08f, 1f);
    static readonly Color Gold = new Color(0.95f, 0.78f, 0.35f, 1f);

    Font font;
    GameObject canvasGO, openButtonGO, panelGO, previewGO;
    RectTransform leftPage, rightPage;
    Text titleText, countText, pageText, previewName, previewNo, previewRarity, rarityText;
    Outline previewBorder;
    RawImage previewHalo;
    Image previewImage;
    Button prevBtn, nextBtn;
    readonly List<GameObject> entryObjects = new List<GameObject>();
    List<Sprite> allMonsters = new List<Sprite>();
    int spread = 0;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy &&
        ((panelGO != null && panelGO.activeSelf) || (previewGO != null && previewGO.activeSelf));
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        if (previewGO != null && previewGO.activeSelf) previewGO.SetActive(false);
        else ClosePanel();
        return true;
    }

    void Awake()
    {
        font = retroPixelTypography.LoadFont();

        // 依檔名編號排序（01_綠史萊姆、02_…）
        allMonsters = Resources.LoadAll<Sprite>("monsterImage")
            .GroupBy(s => s.name).Select(g => g.First())
            .OrderBy(s => s.name, StringComparer.Ordinal).ToList();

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
            if (previewGO.activeSelf) previewGO.SetActive(false);
            else ClosePanel();
        }
        if (Input.GetKeyDown(KeyCode.LeftArrow) && prevBtn.gameObject.activeSelf) ChangeSpread(-1);
        if (Input.GetKeyDown(KeyCode.RightArrow) && nextBtn.gameObject.activeSelf) ChangeSpread(1);
    }

    public void OpenPanel()
    {
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        panelGO.SetActive(true);
        previewGO.SetActive(false);
        openButtonGO.SetActive(false);
        spread = 0;
        Rebuild();
    }

    void ClosePanel()
    {
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        if (panelGO != null) panelGO.SetActive(false);
        if (previewGO != null) previewGO.SetActive(false);
        if (openButtonGO != null) openButtonGO.SetActive(true);
    }

    void ChangeSpread(int delta)
    {
        spread += delta;
        Rebuild();
    }

    void Rebuild()
    {
        foreach (var o in entryObjects) Destroy(o);
        entryObjects.Clear();

        int total = allMonsters.Count;
        int spreadCount = Mathf.Max(1, Mathf.CeilToInt(total / (float)PerSpread));
        spread = Mathf.Clamp(spread, 0, spreadCount - 1);

        int caughtCount = allMonsters.Count(s => IsCaught(s.name));
        countText.text = $"已收集 {caughtCount} / {total}";
        // 各稀有度收集進度
        var parts = new List<string>();
        foreach (monsterRarity.Tier t in new[] { monsterRarity.Tier.Common, monsterRarity.Tier.Rare, monsterRarity.Tier.Epic, monsterRarity.Tier.Legendary })
        {
            int all = allMonsters.Count(s => monsterRarity.Get(s.name) == t);
            int have = allMonsters.Count(s => monsterRarity.Get(s.name) == t && IsCaught(s.name));
            parts.Add($"<color=#{ColorUtility.ToHtmlStringRGB(monsterRarity.Color(t))}>{monsterRarity.Label(t)} {have}/{all}</color>");
        }
        rarityText.text = string.Join("　", parts);
        pageText.text = $"{spread + 1} / {spreadCount}";
        prevBtn.gameObject.SetActive(spread > 0);
        nextBtn.gameObject.SetActive(spread < spreadCount - 1);

        for (int i = 0; i < PerSpread; i++)
        {
            int idx = spread * PerSpread + i;
            if (idx >= total) break;
            RectTransform page = i < PerPage ? leftPage : rightPage;
            int local = i % PerPage;
            entryObjects.Add(BuildEntry(page, local % Cols, local / Cols, allMonsters[idx], idx + 1));
        }
    }

    GameObject BuildEntry(RectTransform page, int col, int row, Sprite sprite, int number)
    {
        bool got = IsCaught(sprite.name);

        // 格子：頁面內留邊，3 欄 x 2 列
        const float padX = 0.06f, padTop = 0.05f, padBottom = 0.10f, gap = 0.035f;
        float cellW = (1f - padX * 2 - gap * (Cols - 1)) / Cols;
        float cellH = (1f - padTop - padBottom - gap * (Rows - 1)) / Rows;
        float x0 = padX + col * (cellW + gap);
        float yTop = 1f - padTop - row * (cellH + gap);

        var cell = NewUI("entry_" + number, page);
        cell.anchorMin = new Vector2(x0, yTop - cellH);
        cell.anchorMax = new Vector2(x0 + cellW, yTop);
        cell.offsetMin = cell.offsetMax = Vector2.zero;
        var bg = cell.gameObject.AddComponent<Image>();
        bg.color = got ? new Color(1f, 0.97f, 0.88f, 1f) : new Color(0.88f, 0.82f, 0.68f, 1f);
        // 稀有度：外框顏色＋右上角星星（沒抓到的也顯示，外框淡一點）
        var tier = monsterRarity.Get(sprite.name);
        Color tc = monsterRarity.Color(tier);
        var frame = cell.gameObject.AddComponent<Outline>();
        frame.effectColor = got ? tc : new Color(tc.r, tc.g, tc.b, 0.55f);
        frame.effectDistance = new Vector2(4f, -4f);

        var stars = NewText(cell, monsterRarity.Stars(tier), 26, TextAnchor.UpperRight);
        stars.color = monsterRarity.DarkColor(tier);
        stars.rectTransform.anchorMin = new Vector2(0f, 0.82f);
        stars.rectTransform.anchorMax = new Vector2(1f, 1f);
        stars.rectTransform.offsetMin = new Vector2(10f, 0f);
        stars.rectTransform.offsetMax = new Vector2(-8f, -4f);

        // 編號
        var no = NewText(cell, "No." + number.ToString("00"), 22, TextAnchor.UpperLeft);
        no.color = Ink;
        no.rectTransform.anchorMin = new Vector2(0f, 0.82f);
        no.rectTransform.anchorMax = new Vector2(1f, 1f);
        no.rectTransform.offsetMin = new Vector2(10f, 0f);
        no.rectTransform.offsetMax = new Vector2(-6f, -4f);

        // 圖片：沒捕獲過的只顯示黑色剪影
        if (got)
        {
            var halo = NewUI("halo", cell);
            halo.anchorMin = new Vector2(0.06f, 0.18f);
            halo.anchorMax = new Vector2(0.94f, 0.88f);
            halo.offsetMin = halo.offsetMax = Vector2.zero;
            var hi = halo.gameObject.AddComponent<RawImage>();
            hi.texture = monsterRarity.Halo(tier);
            hi.raycastTarget = false;
        }

        var icon = NewUI("icon", cell);
        icon.anchorMin = new Vector2(0.1f, 0.22f);
        icon.anchorMax = new Vector2(0.9f, 0.84f);
        icon.offsetMin = icon.offsetMax = Vector2.zero;
        var img = icon.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.preserveAspect = true;
        img.raycastTarget = false;
        img.color = got ? Color.white : new Color(0.12f, 0.08f, 0.05f, 0.85f);

        // 名字
        var nameText = NewText(cell, got ? backpack.DisplayName(sprite.name) : "???", 26, TextAnchor.MiddleCenter);
        nameText.color = Ink;
        nameText.rectTransform.anchorMin = new Vector2(0f, 0.02f);
        nameText.rectTransform.anchorMax = new Vector2(1f, 0.22f);
        nameText.rectTransform.offsetMin = nameText.rectTransform.offsetMax = Vector2.zero;

        if (got)
        {
            var btn = cell.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => ShowPreview(sprite, number));
        }
        return cell.gameObject;
    }

    void ShowPreview(Sprite sprite, int number)
    {
        previewImage.sprite = sprite;
        previewName.text = backpack.DisplayName(sprite.name);
        var tier = monsterRarity.Get(sprite.name);
        previewRarity.text = monsterRarity.Tag(tier);
        previewRarity.color = monsterRarity.DarkColor(tier);
        previewBorder.effectColor = monsterRarity.Color(tier);
        previewHalo.texture = monsterRarity.Halo(tier);
        int have = backpack.Items.Count(n => n == sprite.name);
        previewNo.text = "No." + number.ToString("00") + (have > 0 ? "　·　背包裡有 " + have + " 隻" : "");
        previewGO.SetActive(true);
    }

    // ───────────── 建立 UI ─────────────
    void BuildUI()
    {
        canvasGO = new GameObject("MonsterBookCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 110;   // 比背包（100）高一層
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 右上角「圖鑑」按鈕
        var open = NewButton(root, "圖鑑", Leather, OpenPanel, 36);
        var ort = (RectTransform)open.transform;
        ort.anchorMin = ort.anchorMax = ort.pivot = new Vector2(1f, 1f);
        ort.anchoredPosition = new Vector2(-30f, -30f);
        ort.sizeDelta = new Vector2(170f, 80f);
        var ol = open.gameObject.AddComponent<Outline>();
        ol.effectColor = Gold;
        ol.effectDistance = new Vector2(3f, -3f);
        openButtonGO = open.gameObject;

        // 半透明遮罩：點書外面關閉
        var dim = NewUI("MonsterBookPanel", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 書本封皮（本身的 Image 會擋住點擊，點書本不會關掉）
        var book = NewUI("book", dim);
        book.anchorMin = book.anchorMax = book.pivot = new Vector2(0.5f, 0.5f);
        book.sizeDelta = new Vector2(BookW, BookH);
        var cover = book.gameObject.AddComponent<Image>();
        cover.color = Leather;
        var coverEdge = book.gameObject.AddComponent<Outline>();
        coverEdge.effectColor = LeatherDark;
        coverEdge.effectDistance = new Vector2(8f, -8f);

        // 標題列
        titleText = NewText(book, "怪 獸 圖 鑑", 44, TextAnchor.MiddleLeft);
        titleText.color = Gold;
        SetRect(titleText.rectTransform, 60f, 18f, 600f, 70f);
        titleText.gameObject.AddComponent<Outline>().effectColor = LeatherDark;

        countText = NewText(book, "", 32, TextAnchor.MiddleRight);
        countText.color = Gold;
        SetRect(countText.rectTransform, BookW - 560f, 18f, 400f, 70f);

        rarityText = NewText(book, "", 26, TextAnchor.MiddleCenter);
        rarityText.supportRichText = true;
        SetRect(rarityText.rectTransform, 400f, 18f, 600f, 70f);
        rarityText.gameObject.AddComponent<Outline>().effectColor = LeatherDark;

        var close = NewButton(book, "X", new Color(0.55f, 0.15f, 0.1f, 1f), ClosePanel, 34);
        SetRect((RectTransform)close.transform, BookW - 110f, 22f, 64f, 64f);

        // 左右兩頁
        const float pageTop = 100f, pageBottom = 40f, outer = 40f, spine = 26f;
        float pageW = (BookW - outer * 2 - spine) / 2f;
        float pageH = BookH - pageTop - pageBottom;
        leftPage = NewPage(book, "leftPage", outer, pageTop, pageW, pageH);
        rightPage = NewPage(book, "rightPage", outer + pageW + spine, pageTop, pageW, pageH);

        // 書脊
        var spineRt = NewUI("spine", book);
        SetRect(spineRt, outer + pageW, pageTop, spine, pageH);
        spineRt.gameObject.AddComponent<Image>().color = LeatherDark;

        // 換頁
        prevBtn = NewButton(book, "<", LeatherDark, () => ChangeSpread(-1), 44);
        SetRect((RectTransform)prevBtn.transform, outer + 10f, BookH - pageBottom - 70f, 70f, 60f);
        nextBtn = NewButton(book, ">", LeatherDark, () => ChangeSpread(1), 44);
        SetRect((RectTransform)nextBtn.transform, BookW - outer - 80f, BookH - pageBottom - 70f, 70f, 60f);

        pageText = NewText(book, "", 28, TextAnchor.MiddleCenter);
        pageText.color = Ink;
        SetRect(pageText.rectTransform, BookW / 2f - 260f, BookH - pageBottom - 66f, 200f, 50f);

        // 大圖預覽（點捕獲過的格子）
        var pv = NewUI("preview", root);
        Stretch(pv);
        pv.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
        var pvBtn = pv.gameObject.AddComponent<Button>();
        pvBtn.transition = Selectable.Transition.None;
        pvBtn.onClick.AddListener(() => previewGO.SetActive(false));
        previewGO = pv.gameObject;

        var box = NewUI("box", pv);
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
        box.sizeDelta = new Vector2(640f, 760f);
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.color = Paper;
        boxImg.raycastTarget = false;
        var border = box.gameObject.AddComponent<Outline>();
        border.effectColor = Gold;
        border.effectDistance = new Vector2(6f, -6f);
        previewBorder = border;

        var phalo = NewUI("halo", box);
        phalo.anchorMin = new Vector2(0.08f, 0.32f); phalo.anchorMax = new Vector2(0.92f, 0.95f);
        phalo.offsetMin = phalo.offsetMax = Vector2.zero;
        previewHalo = phalo.gameObject.AddComponent<RawImage>();
        previewHalo.raycastTarget = false;

        var pimg = NewUI("image", box);
        pimg.anchorMin = new Vector2(0.08f, 0.32f); pimg.anchorMax = new Vector2(0.92f, 0.95f);
        pimg.offsetMin = pimg.offsetMax = Vector2.zero;
        previewImage = pimg.gameObject.AddComponent<Image>();
        previewImage.preserveAspect = true;
        previewImage.raycastTarget = false;

        previewName = NewText(box, "", 48, TextAnchor.MiddleCenter);
        previewName.color = Ink;
        previewName.rectTransform.anchorMin = new Vector2(0f, 0.12f);
        previewName.rectTransform.anchorMax = new Vector2(1f, 0.25f);
        previewName.rectTransform.offsetMin = previewName.rectTransform.offsetMax = Vector2.zero;

        previewRarity = NewText(box, "", 32, TextAnchor.MiddleCenter);
        previewRarity.rectTransform.anchorMin = new Vector2(0f, 0.25f);
        previewRarity.rectTransform.anchorMax = new Vector2(1f, 0.32f);
        previewRarity.rectTransform.offsetMin = previewRarity.rectTransform.offsetMax = Vector2.zero;

        previewNo = NewText(box, "", 28, TextAnchor.MiddleCenter);
        previewNo.color = Ink;
        previewNo.rectTransform.anchorMin = new Vector2(0f, 0.03f);
        previewNo.rectTransform.anchorMax = new Vector2(1f, 0.12f);
        previewNo.rectTransform.offsetMin = previewNo.rectTransform.offsetMax = Vector2.zero;

        previewGO.SetActive(false);
        panelGO.SetActive(false);
    }

    RectTransform NewPage(RectTransform book, string name, float x, float y, float w, float h)
    {
        var p = NewUI(name, book);
        SetRect(p, x, y, w, h);
        var img = p.gameObject.AddComponent<Image>();
        img.color = Paper;
        img.raycastTarget = false;
        return p;
    }

    // ───────────── UI 小工具 ─────────────
    // 以書本左上角為原點、像素為單位放置
    static void SetRect(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = new Vector2(x / BookW, 1f - (y + h) / BookH);
        r.anchorMax = new Vector2((x + w) / BookW, 1f - y / BookH);
        r.offsetMin = r.offsetMax = Vector2.zero;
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

    Text NewText(Transform parent, string s, int size, TextAnchor anchor)
    {
        var t = NewUI("text", parent).gameObject.AddComponent<Text>();
        t.font = font;
        t.text = s;
        t.fontSize = size;
        t.alignment = anchor;
        t.color = Color.white;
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
        var t = NewText(r, label, fontSize, TextAnchor.MiddleCenter);
        t.color = Gold;
        Stretch(t.rectTransform);
        return b;
    }
}
