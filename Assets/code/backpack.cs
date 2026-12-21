using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 背包系統：答對題目時把怪獸放進背包，點場景裡的 bapackButton（或按 B）打開背包，點格子可預覽。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class backpack : MonoBehaviour, IJoyConBackHandler
{
    const string SaveKey = "backpack_monsters";
    internal const string PendingStampsKey = "backpack_pending_stamps";

    // 這些場景不顯示背包按鈕
    static readonly string[] hiddenScenes = { "start", "question", "showIsTrue" };

    // 正在挑戰的怪獸（由 gotoQuestion.hunt() 設定，showIsTrue 判斷答對後放入背包）
    public static string pendingMonster = null;

    // ───────────── 資料 ─────────────
    // 容量依捕獲總數計算，同種怪獸在畫面上合併成一格仍各算一隻。
    public const int Capacity = 6;
    public static bool IsFull => Items.Count >= Capacity;

    static List<string> items;
    public static List<string> Items
    {
        get
        {
            if (items == null)
            {
                string s = PlayerPrefs.GetString(SaveKey, "");
                items = s.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            return items;
        }
    }

    /// <summary>重新從 PlayerPrefs 讀取（還原存檔代碼後呼叫）</summary>
    public static void ReloadFromPrefs() { items = null; }

    /// <summary>每次捕獲都放進背包，只有首次登錄圖鑑才回傳 true 並安排返家蓋章。</summary>
    public static bool Add(string spriteName)
    {
        if (string.IsNullOrEmpty(spriteName)) return false;
        bool firstCapture = monsterBook.RegisterCapture(spriteName);
        if (firstCapture)
        {
            string pending = PlayerPrefs.GetString(PendingStampsKey, "");
            PlayerPrefs.SetString(PendingStampsKey, pending.Length == 0 ? spriteName : pending + "|" + spriteName);
        }
        Items.Add(spriteName);
        Save();
        return firstCapture;
    }

    public static void Clear()
    {
        Items.Clear();
        PlayerPrefs.DeleteKey(PendingStampsKey);
        Save();
    }

    static void Save()
    {
        PlayerPrefs.SetString(SaveKey, string.Join("|", items));
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
    }

    static Dictionary<string, Sprite> spriteCache;
    public static Sprite GetSprite(string spriteName)
    {
        if (spriteCache == null)
        {
            spriteCache = new Dictionary<string, Sprite>();
            foreach (var s in Resources.LoadAll<Sprite>("monsterImage"))
                if (!spriteCache.ContainsKey(s.name)) spriteCache[s.name] = s;
        }
        spriteCache.TryGetValue(spriteName, out Sprite sp);
        return sp;
    }

    // "01_綠史萊姆" → "綠史萊姆"
    public static string DisplayName(string spriteName)
    {
        int i = spriteName.IndexOf('_');
        return i >= 0 && i < spriteName.Length - 1 ? spriteName.Substring(i + 1) : spriteName;
    }

    // ───────────── 自動建立 ─────────────
    static backpack instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[Backpack]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<backpack>();
    }

    // ───────────── UI ─────────────
    // bapackBack.png 原圖尺寸與 6 個格子的位置（像素，左上為原點）
    const float BagW = 1536f, BagH = 837f;
    static readonly float[] SlotCenterX = { 505f, 772f, 1036f };
    static readonly float[] SlotCenterY = { 322f, 597f };
    const float SlotSize = 190f;
    const int SlotsPerPage = 6;

    Font font;
    GameObject canvasGO, panelGO, previewGO;
    RectTransform bagRect;
    Text pageText, previewName, previewCount;
    Image previewImage;
    Text previewRarity;
    Outline previewBorder;
    RawImage previewHalo;
    Button prevBtn, nextBtn;
    readonly List<GameObject> slotObjects = new List<GameObject>();
    int page = 0;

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
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    // 返家時照常清空背包，依捕獲順序只播放本趟首次登錄的怪獸。
    public static string[] DepositInBook()
    {
        if (Items.Count == 0) return Array.Empty<string>();
        var pending = new HashSet<string>(PlayerPrefs.GetString(PendingStampsKey, "")
            .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
        var stamps = new List<string>();
        foreach (string name in Items)
        {
            // IsCaught 同時補齊舊存檔的圖鑑。Remove 確保同一種只蓋一次。
            if (monsterBook.IsCaught(name) && pending.Remove(name)) stamps.Add(name);
        }
        Clear();
        // 晚到的同步可能在玩家查看背包時才觸發入冊，關掉仍顯示舊怪獸的預覽。
        if (instance != null && instance.panelGO.activeSelf) instance.ClosePanel();
        return stamps.ToArray();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ClosePanel();
        bool visible = !hiddenScenes.Contains(scene.name);
        canvasGO.SetActive(visible);

        // 綁定場景裡的 bapackButton
        GameObject sceneBtn = GameObject.Find("bapackButton");
        if (sceneBtn != null)
        {
            Button b = sceneBtn.GetComponent<Button>();
            if (b != null)
            {
                b.onClick.RemoveListener(TogglePanel);
                b.onClick.AddListener(TogglePanel);
            }
        }

        // UI 按鈕需要 EventSystem，場景裡沒有就補一個
        if (visible) GameInput.EnsureEventSystem();
    }

    void Update()
    {
        if (studyGuard.IsBlocked || !canvasGO.activeSelf || homeSubjectSelector.IsNameDialogOpen || monsterBook.IsStamping || petSystem.IsPanelOpen) return;
        if (GameInput.GetKeyDown(KeyCode.B)) TogglePanel();
        if (GameInput.GetKeyDown(KeyCode.Escape))
        {
            if (previewGO.activeSelf) previewGO.SetActive(false);
            else ClosePanel();
        }
    }

    public void TogglePanel()
    {
        if (panelGO.activeSelf) ClosePanel();
        else OpenPanel();
    }

    void OpenPanel()
    {
        uiLayoutFix.BringToFront(canvasGO, true);   // 開著的視窗蓋在其他按鈕上面
        panelGO.SetActive(true);
        previewGO.SetActive(false);
        page = 0;
        RebuildSlots();
    }

    void ClosePanel()
    {
        uiLayoutFix.BringToFront(canvasGO, false);   // 開著的視窗蓋在其他按鈕上面
        if (panelGO != null) panelGO.SetActive(false);
        if (previewGO != null) previewGO.SetActive(false);
    }

    void ChangePage(int delta)
    {
        page += delta;
        RebuildSlots();
    }

    void RebuildSlots()
    {
        foreach (var o in slotObjects) Destroy(o);
        slotObjects.Clear();

        // 同種怪獸合併成一格，依編號排序
        var groups = Items.GroupBy(n => n).OrderBy(g => g.Key).ToList();
        int pageCount = Mathf.Max(1, Mathf.CeilToInt(groups.Count / (float)SlotsPerPage));
        page = Mathf.Clamp(page, 0, pageCount - 1);

        pageText.text = pageCount > 1 ? $"{page + 1} / {pageCount}" : "";
        prevBtn.gameObject.SetActive(page > 0);
        nextBtn.gameObject.SetActive(page < pageCount - 1);

        for (int i = 0; i < SlotsPerPage; i++)
        {
            int gi = page * SlotsPerPage + i;
            if (gi >= groups.Count) break;
            string monsterName = groups[gi].Key;
            int count = groups[gi].Count();

            float cx = SlotCenterX[i % 3], cy = SlotCenterY[i / 3];
            var slot = NewUI("slot_" + monsterName, bagRect);
            SetPixelRect(slot, cx - SlotSize / 2, cy - SlotSize / 2, SlotSize, SlotSize);
            var hit = slot.gameObject.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0f);   // 透明，只用來接收點擊
            var btn = slot.gameObject.AddComponent<Button>();
            btn.targetGraphic = hit;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => ShowPreview(monsterName));

            // 稀有度：背後光暈 + 左上角星星
            var tier = monsterRarity.Get(monsterName);
            var halo = NewUI("halo", slot);
            Stretch(halo, -6f);
            var haloImg = halo.gameObject.AddComponent<RawImage>();
            haloImg.texture = monsterRarity.Halo(tier);
            haloImg.raycastTarget = false;

            var icon = NewUI("icon", slot);
            Stretch(icon, 14f);
            var img = icon.gameObject.AddComponent<Image>();
            img.sprite = GetSprite(monsterName);
            img.preserveAspect = true;
            img.raycastTarget = false;

            var stars = NewText(slot, monsterRarity.Stars(tier), 32, TextAnchor.UpperLeft);
            stars.color = monsterRarity.Color(tier);
            var so = stars.gameObject.AddComponent<Outline>();
            so.effectColor = new Color(0f, 0f, 0f, 0.9f);
            so.effectDistance = new Vector2(2f, -2f);
            Stretch(stars.rectTransform, 10f);

            if (count > 1)
            {
                var badge = NewText(slot, "x" + count, 30, TextAnchor.LowerRight);
                badge.color = new Color(1f, 0.9f, 0.5f);
                badge.gameObject.AddComponent<Outline>().effectColor = Color.black;
                Stretch(badge.rectTransform, 12f);
            }
            slotObjects.Add(slot.gameObject);
        }
    }

    void ShowPreview(string monsterName)
    {
        previewImage.sprite = GetSprite(monsterName);
        previewName.text = DisplayName(monsterName);
        var tier = monsterRarity.Get(monsterName);
        previewRarity.text = monsterRarity.Tag(tier);
        previewRarity.color = monsterRarity.Color(tier);
        previewBorder.effectColor = monsterRarity.Color(tier);
        previewHalo.texture = monsterRarity.Halo(tier);
        previewCount.text = "已收集 " + Items.Count(n => n == monsterName) + " 隻";
        previewGO.SetActive(true);
    }

    static Sprite LoadBagSprite()
    {
        Sprite s = Resources.Load<Sprite>("bapackBack");
        if (s == null)
            Debug.LogWarning("找不到 Resources/bapackBack.png，背包將使用純色底框。");
        return s;
    }

    // 以 bapackBack.png 的像素座標（左上原點）放置子物件，不管背包縮放多少都對得準
    static void SetPixelRect(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = new Vector2(x / BagW, 1f - (y + h) / BagH);
        r.anchorMax = new Vector2((x + w) / BagW, 1f - y / BagH);
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    void BuildUI()
    {
        // Canvas
        canvasGO = new GameObject("BackpackCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 100;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // 任何螢幕比例都完整顯示
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 半透明遮罩：點背包外面就關閉
        var dim = NewUI("BackpackPanel", root);
        Stretch(dim);
        var dimImg = dim.gameObject.AddComponent<Image>();
        dimImg.color = new Color(0f, 0f, 0f, 0.55f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 背包底圖 bapackBack.png
        bagRect = NewUI("bag", dim);
        bagRect.anchorMin = bagRect.anchorMax = bagRect.pivot = new Vector2(0.5f, 0.5f);
        bagRect.sizeDelta = new Vector2(BagW, BagH) * 1.15f;
        var bagImg = bagRect.gameObject.AddComponent<Image>();
        bagImg.sprite = LoadBagSprite();
        bagImg.preserveAspect = true;
        if (bagImg.sprite == null)
            bagImg.color = new Color(0.38f, 0.22f, 0.12f, 0.96f);

        // 關閉鈕（背包右上角）
        var close = NewButton(bagRect, "X", new Color(0.45f, 0.15f, 0.1f, 1f), ClosePanel, 34);
        SetPixelRect((RectTransform)close.transform, 1170f, 15f, 60f, 60f);

        // 換頁（超過 6 種怪獸時出現）
        prevBtn = NewButton(bagRect, "<", new Color(0.45f, 0.28f, 0.15f, 1f), () => ChangePage(-1), 40);
        SetPixelRect((RectTransform)prevBtn.transform, 225f, 420f, 60f, 80f);
        nextBtn = NewButton(bagRect, ">", new Color(0.45f, 0.28f, 0.15f, 1f), () => ChangePage(1), 40);
        SetPixelRect((RectTransform)nextBtn.transform, 1250f, 420f, 60f, 80f);

        pageText = NewText(bagRect, "", 28, TextAnchor.MiddleCenter);
        SetPixelRect(pageText.rectTransform, 668f, 728f, 200f, 40f);
        pageText.color = new Color(1f, 0.9f, 0.7f);

        // 預覽視窗（點格子後出現，點任意處關閉）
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
        boxImg.color = new Color(0.47f, 0.28f, 0.15f, 1f);
        boxImg.raycastTarget = false;
        var border = box.gameObject.AddComponent<Outline>();
        border.effectColor = new Color(0.85f, 0.6f, 0.35f, 1f);
        border.effectDistance = new Vector2(6f, -6f);
        previewBorder = border;

        var phalo = NewUI("halo", box);
        phalo.anchorMin = new Vector2(0.08f, 0.34f); phalo.anchorMax = new Vector2(0.92f, 0.95f);
        phalo.offsetMin = phalo.offsetMax = Vector2.zero;
        previewHalo = phalo.gameObject.AddComponent<RawImage>();
        previewHalo.raycastTarget = false;

        var pimg = NewUI("image", box);
        pimg.anchorMin = new Vector2(0.08f, 0.34f); pimg.anchorMax = new Vector2(0.92f, 0.95f);
        pimg.offsetMin = pimg.offsetMax = Vector2.zero;
        previewImage = pimg.gameObject.AddComponent<Image>();
        previewImage.preserveAspect = true;
        previewImage.raycastTarget = false;

        previewName = NewText(box, "", 48, TextAnchor.MiddleCenter);
        previewName.rectTransform.anchorMin = new Vector2(0f, 0.14f);
        previewName.rectTransform.anchorMax = new Vector2(1f, 0.28f);
        previewName.rectTransform.offsetMin = previewName.rectTransform.offsetMax = Vector2.zero;
        previewName.gameObject.AddComponent<Outline>().effectColor = Color.black;

        previewRarity = NewText(box, "", 34, TextAnchor.MiddleCenter);
        previewRarity.rectTransform.anchorMin = new Vector2(0f, 0.27f);
        previewRarity.rectTransform.anchorMax = new Vector2(1f, 0.34f);
        previewRarity.rectTransform.offsetMin = previewRarity.rectTransform.offsetMax = Vector2.zero;
        var pro = previewRarity.gameObject.AddComponent<Outline>();
        pro.effectColor = new Color(0f, 0f, 0f, 0.9f);
        pro.effectDistance = new Vector2(2f, -2f);

        previewCount = NewText(box, "", 30, TextAnchor.MiddleCenter);
        previewCount.color = new Color(1f, 0.9f, 0.5f);
        previewCount.rectTransform.anchorMin = new Vector2(0f, 0.03f);
        previewCount.rectTransform.anchorMax = new Vector2(1f, 0.14f);
        previewCount.rectTransform.offsetMin = previewCount.rectTransform.offsetMax = Vector2.zero;

        previewGO.SetActive(false);
        panelGO.SetActive(false);
    }
    // ───────────── UI 小工具 ─────────────
    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform r, float inset = 0f)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(inset, inset);
        r.offsetMax = new Vector2(-inset, -inset);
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
        Stretch(t.rectTransform);
        return b;
    }
}
