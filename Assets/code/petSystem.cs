using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 寵物系統：在主畫面右上角顯示「寵物」按鈕，可挑選已捕獲的怪獸設為跟隨寵物。
/// 設置或更換寵物依稀有度花費金幣（普通 250／稀有 500／史詩 1,000／傳說 1,500），設好後寵物會在 home 與 outDoor 場景跟隨主角移動。
/// 這支腳本會在遊戲啟動時自動建立，不需要拖到任何場景上。
/// </summary>
public class petSystem : MonoBehaviour, IJoyConBackHandler
{
    public const string SaveKey = "selected_pet";
    public const int CommonPetCost = 250;
    public const int RarePetCost = 500;
    public const int EpicPetCost = 1000;
    public const int LegendaryPetCost = 1500;

    public static int GetPetCost(monsterRarity.Tier tier)
    {
        switch (tier)
        {
            case monsterRarity.Tier.Rare: return RarePetCost;
            case monsterRarity.Tier.Epic: return EpicPetCost;
            case monsterRarity.Tier.Legendary: return LegendaryPetCost;
            default: return CommonPetCost;
        }
    }

    public static int GetPetCost(string spriteName) => GetPetCost(monsterRarity.Get(spriteName));

    static readonly string[] buttonScenes = { "home" };
    static readonly string[] followerScenes = { "home", "outDoor" };

    // ───────────── 寵物資料 ─────────────
    static bool loaded;
    static string currentPet = "";

    public static string CurrentPet
    {
        get
        {
            if (!loaded)
            {
                currentPet = PlayerPrefs.GetString(SaveKey, "") ?? "";
                loaded = true;
            }
            return currentPet;
        }
    }

    public static bool IsPanelOpen => instance != null && instance.panelGO != null && instance.panelGO.activeInHierarchy;

    /// <summary>重新從 PlayerPrefs 讀取（還原存檔、雲端同步或清除資料後呼叫）</summary>
    public static void ReloadFromPrefs()
    {
        loaded = false;
        currentPet = "";
        if (instance != null)
        {
            instance.SyncFollowerInCurrentScene(snapToPlayer: true);
            if (instance.panelGO != null && instance.panelGO.activeSelf)
                instance.RebuildUIState();
        }
    }

    static void SaveCurrentPet(string spriteName)
    {
        currentPet = spriteName ?? "";
        loaded = true;
        PlayerPrefs.SetString(SaveKey, currentPet);
        PlayerPrefs.Save();
        GoogleAccountManager.NotifyLocalDataChanged();
    }

    // ───────────── 自動建立 ─────────────
    static petSystem instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (instance != null) return;
        var go = new GameObject("[PetSystem]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<petSystem>();
    }

    // ───────────── 外觀配色（與圖鑑／做題紀錄一致） ─────────────
    static readonly Color PanelBg = new Color(0.18f, 0.11f, 0.065f, 0.98f);
    static readonly Color CardBg = new Color(0.26f, 0.17f, 0.10f, 1f);
    static readonly Color SubCardBg = new Color(0.22f, 0.14f, 0.085f, 0.98f);
    static readonly Color CellBg = new Color(0.96f, 0.91f, 0.78f, 1f);
    static readonly Color CellSelectedBg = new Color(1f, 0.97f, 0.86f, 1f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color Gold = new Color(0.95f, 0.78f, 0.35f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);
    static readonly Color Ink = new Color(0.30f, 0.18f, 0.08f, 1f);
    static readonly Color Good = new Color(0.42f, 0.67f, 0.36f, 1f);
    static readonly Color Warn = new Color(0.86f, 0.42f, 0.28f, 1f);
    static readonly Color DisabledBg = new Color(0.32f, 0.24f, 0.18f, 0.95f);

    Font font;
    GameObject canvasGO, openButtonGO, panelGO;
    RectTransform gridContent;
    ScrollRect gridScroll;
    Text summaryText, emptyText;
    Text currentPetLabel, previewName, previewRarity, previewHint, feedbackText, actionButtonLabel;
    Image currentPetIcon, previewImage, actionButtonImage;
    RawImage previewHalo;
    Outline previewBorder;
    Button actionButton, unequipButton;
    GameObject currentPetIconGO, previewContentGO, previewEmptyGO;

    List<Sprite> allMonsters = new List<Sprite>();
    readonly List<GameObject> cellObjects = new List<GameObject>();
    string selectedMonster;
    string feedbackMessage;
    Color feedbackColor = TextDim;

    // ───────────── 場景跟隨寵物 ─────────────
    const float PetBaseScale = 0.38f;
    const float FollowStopDistance = 1.15f;
    const float FollowStartDistance = 1.28f;
    const float FollowSnapDistance = 10f;

    static Sprite shadowSprite;
    Transform playerTransform;
    SpriteRenderer playerRenderer;
    GameObject followerRoot;
    Transform followerVisualTransform;
    SpriteRenderer followerVisualRenderer;
    SpriteRenderer followerShadowRenderer;
    Vector2 followerPos;
    float bobPhase;
    string spawnedPetName;
    bool needsInitialSnap;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy &&
        panelGO != null && panelGO.activeSelf;
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null
        ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        ClosePanel();
        return true;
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
        allMonsters = Resources.LoadAll<Sprite>("monsterImage")
            .GroupBy(s => s.name).Select(g => g.First())
            .OrderBy(s => s.name, StringComparer.Ordinal).ToList();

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
        ClosePanel();
        bool showButton = buttonScenes.Contains(scene.name);
        canvasGO.SetActive(showButton);
        if (showButton && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        ClearFollowerReferences();
        needsInitialSnap = true;
        SyncFollowerInCurrentScene(snapToPlayer: true);
    }

    void Update()
    {
        if (canvasGO != null && canvasGO.activeSelf && panelGO != null && panelGO.activeSelf)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                ClosePanel();
        }
    }

    void LateUpdate()
    {
        UpdateFollower();
    }

    // ───────────── 視窗開關 ─────────────
    public void OpenPanel()
    {
        if (studyGuard.IsBlocked || monsterBook.IsStamping) return;
        uiLayoutFix.BringToFront(canvasGO, true);
        panelGO.SetActive(true);
        openButtonGO.SetActive(false);
        feedbackMessage = "";

        List<Sprite> caught = GetCaughtMonsters();
        if (!string.IsNullOrEmpty(CurrentPet) && caught.Any(s => s.name == CurrentPet))
            selectedMonster = CurrentPet;
        else
            selectedMonster = caught.Count > 0 ? caught[0].name : null;

        RebuildUIState();
        Canvas.ForceUpdateCanvases();
        if (gridScroll != null) gridScroll.verticalNormalizedPosition = 1f;
    }

    void ClosePanel()
    {
        uiLayoutFix.BringToFront(canvasGO, false);
        if (panelGO != null) panelGO.SetActive(false);
        if (openButtonGO != null) openButtonGO.SetActive(true);
    }

    List<Sprite> GetCaughtMonsters()
    {
        return allMonsters.Where(s => monsterBook.IsCaught(s.name)).ToList();
    }

    // ───────────── 刷新 UI ─────────────
    void RebuildUIState()
    {
        float savedScroll = gridScroll != null ? gridScroll.verticalNormalizedPosition : 1f;
        foreach (GameObject cell in cellObjects)
            if (cell != null) Destroy(cell);
        cellObjects.Clear();

        List<Sprite> caught = GetCaughtMonsters();
        if (selectedMonster != null && !caught.Any(s => s.name == selectedMonster))
            selectedMonster = caught.Count > 0 ? caught[0].name : null;

        int coins = InfinitePracticeMode.Coins;
        summaryText.text = $"目前金幣：{coins:N0}　·　費用：普通 {CommonPetCost}／稀有 {RarePetCost}／史詩 {EpicPetCost:N0}／傳說 {LegendaryPetCost:N0} 金幣　·　已捕獲 {caught.Count} 隻";
        emptyText.gameObject.SetActive(caught.Count == 0);

        for (int i = 0; i < caught.Count; i++)
            cellObjects.Add(BuildMonsterCell(caught[i]));

        RefreshPreviewPanel();
        Canvas.ForceUpdateCanvases();
        if (gridScroll != null) gridScroll.verticalNormalizedPosition = Mathf.Clamp01(savedScroll);
    }

    GameObject BuildMonsterCell(Sprite sprite)
    {
        bool isCurrent = !string.IsNullOrEmpty(CurrentPet) && sprite.name == CurrentPet;
        bool isSelected = sprite.name == selectedMonster;
        var tier = monsterRarity.Get(sprite.name);
        Color tierColor = monsterRarity.Color(tier);

        var cell = NewUI("pet_" + sprite.name, gridContent);
        var bg = cell.gameObject.AddComponent<Image>();
        bg.color = isSelected ? CellSelectedBg : CellBg;

        var outline = cell.gameObject.AddComponent<Outline>();
        outline.effectColor = isSelected ? Gold : tierColor;
        outline.effectDistance = isSelected ? new Vector2(5f, -5f) : new Vector2(3f, -3f);

        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = bg;
        var cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1f, 0.99f, 0.94f, 1f);
        cb.pressedColor = new Color(0.92f, 0.89f, 0.82f, 1f);
        btn.colors = cb;
        string spriteName = sprite.name;
        btn.onClick.AddListener(() =>
        {
            selectedMonster = spriteName;
            feedbackMessage = "";
            RebuildUIState();
        });

        // 稀有度星星（左上）
        var stars = NewText(cell, monsterRarity.Stars(tier), 21, TextAnchor.UpperLeft, monsterRarity.DarkColor(tier));
        Place(stars.rectTransform, 0f, 0.62f, 0.82f, 1f, 8f, 0f, 0f, -4f);

        // 目前跟隨中標籤／費用（右上）
        if (isCurrent)
        {
            var tag = NewUI("equippedTag", cell);
            tag.anchorMin = tag.anchorMax = tag.pivot = new Vector2(1f, 1f);
            tag.anchoredPosition = new Vector2(-6f, -6f);
            tag.sizeDelta = new Vector2(78f, 28f);
            var tagBg = tag.gameObject.AddComponent<Image>();
            tagBg.color = Good;
            tagBg.raycastTarget = false;
            var tagText = NewText(tag, "跟隨中", 18, TextAnchor.MiddleCenter, Color.white);
            Stretch(tagText.rectTransform);
        }
        else
        {
            int cost = GetPetCost(tier);
            var costText = NewText(cell, $"{cost:N0}金", 18, TextAnchor.UpperRight, new Color(0.56f, 0.36f, 0.08f, 1f));
            Place(costText.rectTransform, 0.52f, 1f, 0.82f, 1f, 0f, -8f, 0f, -5f);
        }

        // 光暈與怪獸圖
        var halo = NewUI("halo", cell);
        halo.anchorMin = new Vector2(0.08f, 0.22f);
        halo.anchorMax = new Vector2(0.92f, 0.86f);
        halo.offsetMin = halo.offsetMax = Vector2.zero;
        var haloImg = halo.gameObject.AddComponent<RawImage>();
        haloImg.texture = monsterRarity.Halo(tier);
        haloImg.raycastTarget = false;

        var icon = NewUI("icon", cell);
        icon.anchorMin = new Vector2(0.12f, 0.24f);
        icon.anchorMax = new Vector2(0.88f, 0.84f);
        icon.offsetMin = icon.offsetMax = Vector2.zero;
        var img = icon.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.preserveAspect = true;
        img.raycastTarget = false;

        // 名稱
        var nameText = NewText(cell, backpack.DisplayName(sprite.name), 22, TextAnchor.MiddleCenter, Ink);
        Place(nameText.rectTransform, 0f, 1f, 0.02f, 0.22f, 6f, -6f);

        return cell.gameObject;
    }

    void RefreshPreviewPanel()
    {
        bool hasCurrentPet = !string.IsNullOrEmpty(CurrentPet);
        Sprite currentSprite = hasCurrentPet ? backpack.GetSprite(CurrentPet) : null;
        currentPetIconGO.SetActive(currentSprite != null);
        if (currentSprite != null) currentPetIcon.sprite = currentSprite;
        currentPetLabel.text = hasCurrentPet
            ? "目前寵物：" + backpack.DisplayName(CurrentPet)
            : "目前寵物：尚未設置";
        currentPetLabel.rectTransform.offsetMin = new Vector2(currentSprite != null ? 80f : 20f, 0f);
        currentPetLabel.rectTransform.offsetMax = new Vector2(hasCurrentPet ? -110f : -20f, 0f);
        unequipButton.gameObject.SetActive(hasCurrentPet);

        Sprite selectedSprite = !string.IsNullOrEmpty(selectedMonster) ? backpack.GetSprite(selectedMonster) : null;
        bool hasSelection = selectedSprite != null;
        previewContentGO.SetActive(hasSelection);
        previewEmptyGO.SetActive(!hasSelection);

        int coins = InfinitePracticeMode.Coins;
        if (!hasSelection)
        {
            actionButton.interactable = false;
            actionButtonImage.color = DisabledBg;
            actionButtonLabel.text = "請先捕獲並選擇怪獸";
            actionButtonLabel.color = TextDim;
        }
        else
        {
            var tier = monsterRarity.Get(selectedMonster);
            int cost = GetPetCost(tier);
            previewImage.sprite = selectedSprite;
            previewHalo.texture = monsterRarity.Halo(tier);
            previewBorder.effectColor = monsterRarity.Color(tier);
            previewName.text = backpack.DisplayName(selectedMonster);
            previewRarity.text = monsterRarity.Tag(tier);
            previewRarity.color = monsterRarity.Color(tier);

            bool isSame = hasCurrentPet && selectedMonster == CurrentPet;
            bool canAfford = coins >= cost;

            if (isSame)
            {
                previewHint.text = "這隻怪獸目前正跟隨在你身旁";
                actionButton.interactable = false;
                actionButtonImage.color = new Color(0.28f, 0.42f, 0.25f, 0.9f);
                actionButtonLabel.text = "目前跟隨中";
                actionButtonLabel.color = TextMain;
            }
            else if (!canAfford)
            {
                int shortage = cost - coins;
                previewHint.text = $"金幣不足，還差 {shortage:N0} 金幣";
                actionButton.interactable = false;
                actionButtonImage.color = DisabledBg;
                actionButtonLabel.text = $"金幣不足（需 {cost:N0}）";
                actionButtonLabel.color = TextDim;
            }
            else
            {
                previewHint.text = hasCurrentPet
                    ? $"更換成 {backpack.DisplayName(selectedMonster)} 將花費 {cost:N0} 金幣"
                    : $"將 {backpack.DisplayName(selectedMonster)} 設為寵物，需花費 {cost:N0} 金幣";
                actionButton.interactable = true;
                actionButtonImage.color = Accent;
                actionButtonLabel.text = hasCurrentPet
                    ? $"更換寵物（-{cost:N0} 金幣）"
                    : $"設為寵物（-{cost:N0} 金幣）";
                actionButtonLabel.color = TextMain;
            }
        }

        feedbackText.text = feedbackMessage ?? "";
        feedbackText.color = feedbackColor;
    }

    void OnClickConfirmPet()
    {
        if (string.IsNullOrEmpty(selectedMonster)) return;
        if (selectedMonster == CurrentPet) return;
        if (!monsterBook.IsCaught(selectedMonster) || backpack.GetSprite(selectedMonster) == null) return;

        bool wasEquipped = !string.IsNullOrEmpty(CurrentPet);
        int cost = GetPetCost(selectedMonster);
        if (!InfinitePracticeMode.TrySpendCoins(cost))
        {
            feedbackMessage = $"金幣不足，設置或更換此寵物需要 {cost:N0} 金幣";
            feedbackColor = Warn;
            RebuildUIState();
            return;
        }

        SaveCurrentPet(selectedMonster);
        SyncFollowerInCurrentScene(snapToPlayer: !wasEquipped);

        string petName = backpack.DisplayName(selectedMonster);
        feedbackMessage = wasEquipped
            ? $"已更換寵物為 {petName}！（-{cost:N0} 金幣）"
            : $"已將 {petName} 設為寵物！（-{cost:N0} 金幣）";
        feedbackColor = Good;
        RebuildUIState();
    }

    void OnClickUnequipPet()
    {
        if (string.IsNullOrEmpty(CurrentPet)) return;
        SaveCurrentPet("");
        DestroyFollower();
        feedbackMessage = "已收回寵物（再次設置需依稀有度重新花費金幣）";
        feedbackColor = TextDim;
        RebuildUIState();
    }

    // ───────────── 場景跟隨寵物邏輯 ─────────────
    void ClearFollowerReferences()
    {
        playerTransform = null;
        playerRenderer = null;
        followerRoot = null;
        followerVisualTransform = null;
        followerVisualRenderer = null;
        followerShadowRenderer = null;
        spawnedPetName = null;
    }

    void DestroyFollower()
    {
        if (followerRoot != null) Destroy(followerRoot);
        followerRoot = null;
        followerVisualTransform = null;
        followerVisualRenderer = null;
        followerShadowRenderer = null;
        spawnedPetName = null;
    }

    void SyncFollowerInCurrentScene(bool snapToPlayer)
    {
        string sceneName = SceneManager.GetActiveScene().name;
        if (!followerScenes.Contains(sceneName) || string.IsNullOrEmpty(CurrentPet))
        {
            DestroyFollower();
            return;
        }

        Sprite petSprite = backpack.GetSprite(CurrentPet);
        if (petSprite == null)
        {
            DestroyFollower();
            return;
        }

        if (playerTransform == null)
        {
            GameObject playerGO = GameObject.Find("player");
            if (playerGO == null) return;
            playerTransform = playerGO.transform;
            playerRenderer = playerGO.GetComponent<SpriteRenderer>();
        }

        if (followerRoot == null)
        {
            followerRoot = new GameObject("PlayerPet");

            var shadowGO = new GameObject("Shadow");
            shadowGO.transform.SetParent(followerRoot.transform, false);
            shadowGO.transform.localPosition = new Vector3(0f, -0.34f, 0f);
            shadowGO.transform.localScale = new Vector3(0.72f, 0.26f, 1f);
            followerShadowRenderer = shadowGO.AddComponent<SpriteRenderer>();
            followerShadowRenderer.sprite = GetShadowSprite();
            followerShadowRenderer.color = new Color(0f, 0f, 0f, 0.32f);

            var visualGO = new GameObject("Visual");
            visualGO.transform.SetParent(followerRoot.transform, false);
            visualGO.transform.localScale = new Vector3(PetBaseScale, PetBaseScale, 1f);
            followerVisualTransform = visualGO.transform;
            followerVisualRenderer = visualGO.AddComponent<SpriteRenderer>();

            snapToPlayer = true;
        }

        if (spawnedPetName != CurrentPet && followerVisualRenderer != null)
        {
            followerVisualRenderer.sprite = petSprite;
            spawnedPetName = CurrentPet;
        }

        if (snapToPlayer && playerTransform != null)
        {
            followerPos = (Vector2)playerTransform.position + new Vector2(-1.15f, -0.2f);
            followerRoot.transform.position = new Vector3(followerPos.x, followerPos.y, 0f);
            UpdateFollowerSorting();
        }
    }

    void UpdateFollower()
    {
        if (string.IsNullOrEmpty(CurrentPet))
        {
            if (followerRoot != null) DestroyFollower();
            return;
        }

        string sceneName = SceneManager.GetActiveScene().name;
        if (!followerScenes.Contains(sceneName)) return;

        if (followerRoot == null || playerTransform == null || spawnedPetName != CurrentPet)
        {
            SyncFollowerInCurrentScene(snapToPlayer: followerRoot == null);
            if (followerRoot == null || playerTransform == null) return;
        }

        Vector2 playerPos = playerTransform.position;
        if (needsInitialSnap)
        {
            needsInitialSnap = false;
            followerPos = playerPos + new Vector2(-1.15f, -0.2f);
            followerRoot.transform.position = new Vector3(followerPos.x, followerPos.y, 0f);
            UpdateFollowerSorting();
            return;
        }

        Vector2 toPlayer = playerPos - followerPos;
        float dist = toPlayer.magnitude;
        bool moving = false;

        if (dist > FollowSnapDistance)
        {
            followerPos = playerPos + new Vector2(-1.15f, -0.2f);
        }
        else if (dist > FollowStartDistance)
        {
            Vector2 desired = playerPos - toPlayer.normalized * FollowStopDistance;
            float t = 1f - Mathf.Exp(-7.5f * Time.deltaTime);
            followerPos = Vector2.Lerp(followerPos, desired, t);
            moving = true;
        }

        if (Mathf.Abs(toPlayer.x) > 0.22f && followerVisualRenderer != null)
            followerVisualRenderer.flipX = toPlayer.x < 0f;

        followerRoot.transform.position = new Vector3(followerPos.x, followerPos.y, 0f);

        if (followerVisualTransform != null)
        {
            float hopY;
            if (moving)
            {
                bobPhase += Time.deltaTime * 11f;
                hopY = Mathf.Abs(Mathf.Sin(bobPhase)) * 0.14f;
                followerVisualTransform.localScale = new Vector3(
                    PetBaseScale * (1f - hopY * 0.35f),
                    PetBaseScale * (1f + hopY * 0.45f),
                    1f);
            }
            else
            {
                bobPhase += Time.deltaTime * 3.2f;
                hopY = Mathf.Sin(bobPhase) * 0.04f;
                followerVisualTransform.localScale = new Vector3(PetBaseScale, PetBaseScale, 1f);
            }
            followerVisualTransform.localPosition = new Vector3(0f, hopY, 0f);
        }

        UpdateFollowerSorting();
    }

    void UpdateFollowerSorting()
    {
        if (followerVisualRenderer == null || playerTransform == null) return;
        int playerLayer = playerRenderer != null ? playerRenderer.sortingLayerID : 0;
        int playerOrder = playerRenderer != null ? playerRenderer.sortingOrder : 100;
        int petOrder = followerPos.y < playerTransform.position.y ? playerOrder + 1 : playerOrder - 1;
        followerVisualRenderer.sortingLayerID = playerLayer;
        followerVisualRenderer.sortingOrder = petOrder;
        if (followerShadowRenderer != null)
        {
            followerShadowRenderer.sortingLayerID = playerLayer;
            followerShadowRenderer.sortingOrder = petOrder - 1;
        }
    }

    static Sprite GetShadowSprite()
    {
        if (shadowSprite != null) return shadowSprite;
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - r, y + 0.5f - r).magnitude / r;
                float a = Mathf.Clamp01(1f - d * d);
                px[y * size + x] = new Color(1f, 1f, 1f, a * a);
            }
        tex.SetPixels(px);
        tex.Apply();
        tex.hideFlags = HideFlags.DontSave;
        shadowSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return shadowSprite;
    }

    // ───────────── 建立 UI ─────────────
    void BuildUI()
    {
        canvasGO = new GameObject("PetSystemCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 125;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // 右上角「寵物」按鈕（在「做題紀錄」下方）
        var open = NewButton(root, "寵物", new Color(0.38f, 0.24f, 0.14f, 1f), OpenPanel, 34);
        var ort = (RectTransform)open.transform;
        ort.anchorMin = ort.anchorMax = ort.pivot = new Vector2(1f, 1f);
        ort.anchoredPosition = new Vector2(-30f, -230f);
        ort.sizeDelta = new Vector2(170f, 80f);
        var ol = open.gameObject.AddComponent<Outline>();
        ol.effectColor = Gold;
        ol.effectDistance = new Vector2(3f, -3f);
        openButtonGO = open.gameObject;

        // 半透明遮罩（點外面關閉）
        var dim = NewUI("PetSetupPanel", root);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);
        var dimBtn = dim.gameObject.AddComponent<Button>();
        dimBtn.transition = Selectable.Transition.None;
        dimBtn.onClick.AddListener(ClosePanel);
        panelGO = dim.gameObject;

        // 主視窗
        var win = NewUI("window", dim);
        win.anchorMin = win.anchorMax = win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(1500f, 900f);
        win.gameObject.AddComponent<Image>().color = PanelBg;
        var winEdge = win.gameObject.AddComponent<Outline>();
        winEdge.effectColor = Accent;
        winEdge.effectDistance = new Vector2(3f, -3f);

        var title = NewText(win, "寵物設定", 46, TextAnchor.MiddleLeft, Gold);
        Place(title.rectTransform, 0f, 0.5f, 1f, 1f, 48f, 0f, -88f, -18f);

        summaryText = NewText(win, "", 26, TextAnchor.MiddleLeft, TextDim);
        summaryText.resizeTextForBestFit = true;
        summaryText.resizeTextMinSize = 18;
        summaryText.resizeTextMaxSize = 26;
        Place(summaryText.rectTransform, 0f, 1f, 1f, 1f, 48f, -120f, -142f, -88f);

        var close = NewButton(win, "X", new Color(0.55f, 0.15f, 0.15f, 1f), ClosePanel, 34);
        var crt = (RectTransform)close.transform;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
        crt.anchoredPosition = new Vector2(-24f, -24f);
        crt.sizeDelta = new Vector2(64f, 64f);

        BuildMonsterGridPanel(win);
        BuildPreviewPanel(win);

        panelGO.SetActive(false);
    }

    void BuildMonsterGridPanel(Transform win)
    {
        var sv = NewUI("MonsterGridScroll", win);
        sv.anchorMin = new Vector2(0f, 0f);
        sv.anchorMax = new Vector2(0.62f, 1f);
        sv.offsetMin = new Vector2(40f, 40f);
        sv.offsetMax = new Vector2(-12f, -155f);
        sv.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.18f);
        gridScroll = sv.gameObject.AddComponent<ScrollRect>();
        gridScroll.horizontal = false;
        gridScroll.vertical = true;
        gridScroll.movementType = ScrollRect.MovementType.Clamped;
        gridScroll.scrollSensitivity = 40f;

        var viewport = NewUI("Viewport", sv);
        Stretch(viewport);
        viewport.offsetMax = new Vector2(-18f, 0f);
        viewport.gameObject.AddComponent<RectMask2D>();
        viewport.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
        gridScroll.viewport = viewport;

        gridContent = NewUI("Content", viewport);
        gridContent.anchorMin = new Vector2(0f, 1f);
        gridContent.anchorMax = new Vector2(1f, 1f);
        gridContent.pivot = new Vector2(0.5f, 1f);
        gridContent.offsetMin = gridContent.offsetMax = Vector2.zero;

        var grid = gridContent.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(194f, 224f);
        grid.spacing = new Vector2(14f, 14f);
        grid.padding = new RectOffset(14, 14, 14, 14);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 4;
        grid.childAlignment = TextAnchor.UpperLeft;

        var fitter = gridContent.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        gridScroll.content = gridContent;

        // 捲軸
        var sb = NewUI("Scrollbar", sv);
        sb.anchorMin = new Vector2(1f, 0f);
        sb.anchorMax = new Vector2(1f, 1f);
        sb.pivot = new Vector2(1f, 0.5f);
        sb.sizeDelta = new Vector2(12f, 0f);
        sb.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
        var bar = sb.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        var handleArea = NewUI("Sliding Area", sb);
        Stretch(handleArea);
        var handle = NewUI("Handle", handleArea);
        Stretch(handle);
        var hImg = handle.gameObject.AddComponent<Image>();
        hImg.color = new Color(1f, 1f, 1f, 0.35f);
        bar.handleRect = handle;
        bar.targetGraphic = hImg;
        gridScroll.verticalScrollbar = bar;
        gridScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

        emptyText = NewText(sv, "還沒有捕獲任何怪獸\n先到戶外答題抓捕怪獸後，就能在這裡設為寵物！", 30, TextAnchor.MiddleCenter, TextDim);
        Place(emptyText.rectTransform, 0f, 1f, 0f, 1f, 36f, -36f, 24f, -24f);
    }

    void BuildPreviewPanel(Transform win)
    {
        var right = NewUI("PreviewPanel", win);
        right.anchorMin = new Vector2(0.62f, 0f);
        right.anchorMax = new Vector2(1f, 1f);
        right.offsetMin = new Vector2(12f, 40f);
        right.offsetMax = new Vector2(-40f, -155f);
        right.gameObject.AddComponent<Image>().color = CardBg;
        var rightEdge = right.gameObject.AddComponent<Outline>();
        rightEdge.effectColor = new Color(Accent.r, Accent.g, Accent.b, 0.75f);
        rightEdge.effectDistance = new Vector2(2f, -2f);

        // 上方：目前寵物狀態列
        var currentBar = NewUI("CurrentPetBar", right);
        Place(currentBar, 0f, 1f, 1f, 1f, 20f, -20f, -94f, -18f);
        currentBar.gameObject.AddComponent<Image>().color = SubCardBg;

        var iconRect = NewUI("CurrentPetIcon", currentBar);
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(14f, 0f);
        iconRect.sizeDelta = new Vector2(56f, 56f);
        currentPetIcon = iconRect.gameObject.AddComponent<Image>();
        currentPetIcon.preserveAspect = true;
        currentPetIcon.raycastTarget = false;
        currentPetIconGO = iconRect.gameObject;

        currentPetLabel = NewText(currentBar, "目前寵物：尚未設置", 24, TextAnchor.MiddleLeft, TextMain);
        Place(currentPetLabel.rectTransform, 0f, 1f, 0f, 1f, 80f, -110f);

        unequipButton = NewButton(currentBar, "收回", new Color(0.45f, 0.22f, 0.16f, 1f), OnClickUnequipPet, 22);
        var urt = (RectTransform)unequipButton.transform;
        urt.anchorMin = urt.anchorMax = urt.pivot = new Vector2(1f, 0.5f);
        urt.anchoredPosition = new Vector2(-12f, 0f);
        urt.sizeDelta = new Vector2(88f, 48f);

        // 中間：選中怪獸預覽框
        var previewBox = NewUI("PreviewBox", right);
        Place(previewBox, 0f, 1f, 0f, 1f, 24f, -24f, 150f, -114f);
        previewBox.gameObject.AddComponent<Image>().color = SubCardBg;
        previewBorder = previewBox.gameObject.AddComponent<Outline>();
        previewBorder.effectColor = Accent;
        previewBorder.effectDistance = new Vector2(3f, -3f);

        var content = NewUI("PreviewContent", previewBox);
        Stretch(content);
        previewContentGO = content.gameObject;

        var haloRect = NewUI("Halo", content);
        haloRect.anchorMin = new Vector2(0.12f, 0.34f);
        haloRect.anchorMax = new Vector2(0.88f, 0.94f);
        haloRect.offsetMin = haloRect.offsetMax = Vector2.zero;
        previewHalo = haloRect.gameObject.AddComponent<RawImage>();
        previewHalo.raycastTarget = false;

        var imgRect = NewUI("Sprite", content);
        imgRect.anchorMin = new Vector2(0.14f, 0.36f);
        imgRect.anchorMax = new Vector2(0.86f, 0.92f);
        imgRect.offsetMin = imgRect.offsetMax = Vector2.zero;
        previewImage = imgRect.gameObject.AddComponent<Image>();
        previewImage.preserveAspect = true;
        previewImage.raycastTarget = false;

        previewRarity = NewText(content, "", 26, TextAnchor.MiddleCenter, Gold);
        Place(previewRarity.rectTransform, 0f, 1f, 0.24f, 0.34f, 16f, -16f);

        previewName = NewText(content, "", 38, TextAnchor.MiddleCenter, TextMain);
        Place(previewName.rectTransform, 0f, 1f, 0.12f, 0.25f, 16f, -16f);

        previewHint = NewText(content, "", 21, TextAnchor.MiddleCenter, TextDim);
        Place(previewHint.rectTransform, 0f, 1f, 0.02f, 0.12f, 16f, -16f);

        var emptyPreview = NewText(previewBox, "請從左側挑選一隻已捕獲的怪獸", 26, TextAnchor.MiddleCenter, TextDim);
        Place(emptyPreview.rectTransform, 0f, 1f, 0f, 1f, 24f, -24f);
        previewEmptyGO = emptyPreview.gameObject;

        // 底部：操作回饋與確認按鈕
        feedbackText = NewText(right, "", 22, TextAnchor.MiddleCenter, TextDim);
        Place(feedbackText.rectTransform, 0f, 1f, 0f, 0f, 20f, -20f, 102f, 144f);

        var actionRect = NewUI("ConfirmPetButton", right);
        actionRect.anchorMin = new Vector2(0f, 0f);
        actionRect.anchorMax = new Vector2(1f, 0f);
        actionRect.pivot = new Vector2(0.5f, 0f);
        actionRect.offsetMin = new Vector2(24f, 22f);
        actionRect.offsetMax = new Vector2(-24f, 96f);
        actionButtonImage = actionRect.gameObject.AddComponent<Image>();
        actionButtonImage.color = Accent;
        actionButton = actionRect.gameObject.AddComponent<Button>();
        actionButton.targetGraphic = actionButtonImage;
        actionButton.onClick.AddListener(OnClickConfirmPet);
        var actOutline = actionRect.gameObject.AddComponent<Outline>();
        actOutline.effectColor = Gold;
        actOutline.effectDistance = new Vector2(2f, -2f);
        actionButtonLabel = NewText(actionRect, "", 30, TextAnchor.MiddleCenter, TextMain);
        actionButtonLabel.resizeTextForBestFit = true;
        actionButtonLabel.resizeTextMinSize = 20;
        actionButtonLabel.resizeTextMaxSize = 30;
        Stretch(actionButtonLabel.rectTransform);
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
