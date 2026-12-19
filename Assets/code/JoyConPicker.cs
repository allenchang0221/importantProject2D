using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class JoyConPicker : MonoBehaviour, IJoyConBackHandler
{
    const string StartScene = "start";
    const bool ShowPickerButton = false;
    static readonly Color PanelColor = new Color(0.30f, 0.19f, 0.11f, 1f);
    static readonly Color Accent = new Color(0.66f, 0.32f, 0.18f, 1f);
    static readonly Color AccentSub = new Color(0.43f, 0.28f, 0.16f, 1f);
    static readonly Color TextMain = new Color(0.98f, 0.92f, 0.79f, 1f);
    static readonly Color TextDim = new Color(0.78f, 0.68f, 0.52f, 1f);

    static JoyConPicker instance;
    Font font;
    GameObject canvasGO;
    GameObject dialogGO;
    Transform deviceList;
    Text statusText;

    public bool IsJoyConBackAvailable => canvasGO != null && canvasGO.activeInHierarchy && dialogGO != null && dialogGO.activeSelf;
    public int JoyConBackPriority => canvasGO != null && canvasGO.GetComponent<Canvas>() != null ? canvasGO.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        dialogGO.SetActive(false);
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        var root = new GameObject("[JoyConPicker]");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<JoyConPicker>();
    }

    void Awake()
    {
        font = retroPixelTypography.LoadFont();
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        InputSystem.onDeviceChange += OnInputDeviceChange;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        InputSystem.onDeviceChange -= OnInputDeviceChange;
    }

    void Update()
    {
        JoyConSupport.UpdateButtonMappings();
    }

    void OnInputDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (dialogGO == null || !dialogGO.activeSelf) return;
        if (change == InputDeviceChange.Added || change == InputDeviceChange.Removed ||
            change == InputDeviceChange.Disconnected || change == InputDeviceChange.Reconnected)
            RefreshDevices();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool isStartScene = scene.name == StartScene;
        bool visible = ShowPickerButton && isStartScene;
        if (canvasGO != null) canvasGO.SetActive(visible);
        if (dialogGO != null && !visible) dialogGO.SetActive(false);
        if (isStartScene) GameInput.EnsureEventSystem();
    }

    void BuildUI()
    {
        canvasGO = new GameObject("JoyConPickerCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGO.AddComponent<GraphicRaycaster>();

        var openButton = NewUI("JoyConButton", canvasGO.transform);
        openButton.anchorMin = openButton.anchorMax = openButton.pivot = new Vector2(0.5f, 0.5f);
        openButton.anchoredPosition = new Vector2(470f, -55f);
        openButton.sizeDelta = new Vector2(104f, 104f);
        var buttonImage = openButton.gameObject.AddComponent<Image>();
        buttonImage.color = AccentSub;
        var button = openButton.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonImage;
        button.onClick.AddListener(OpenDialog);
        var outline = openButton.gameObject.AddComponent<Outline>();
        outline.effectColor = Accent;
        outline.effectDistance = new Vector2(2f, -2f);

        var iconRect = NewUI("GamepadIcon", openButton);
        iconRect.anchorMin = new Vector2(0.12f, 0.28f);
        iconRect.anchorMax = new Vector2(0.88f, 0.92f);
        iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
        var icon = iconRect.gameObject.AddComponent<RawImage>();
        icon.texture = MakeGamepadIcon(64);
        icon.raycastTarget = false;
        var buttonLabel = NewText(openButton, "Joy-Con", 17, TextAnchor.MiddleCenter, TextMain);
        buttonLabel.rectTransform.anchorMin = new Vector2(0f, 0.02f);
        buttonLabel.rectTransform.anchorMax = new Vector2(1f, 0.30f);
        buttonLabel.rectTransform.offsetMin = buttonLabel.rectTransform.offsetMax = Vector2.zero;

        BuildDialog();
        canvasGO.SetActive(false);
    }

    void BuildDialog()
    {
        dialogGO = new GameObject("JoyConDialog", typeof(RectTransform));
        dialogGO.transform.SetParent(canvasGO.transform, false);
        var shade = dialogGO.AddComponent<Image>();
        shade.color = new Color(0f, 0f, 0f, 0.72f);
        Stretch((RectTransform)dialogGO.transform);

        var panel = NewUI("Panel", dialogGO.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(840f, 580f);
        panel.gameObject.AddComponent<Image>().color = PanelColor;

        var title = NewText(panel, "附近的 Joy-Con", 40, TextAnchor.MiddleCenter, TextMain);
        Place(title.rectTransform, 0.06f, 0.94f, 0.82f, 0.96f);
        var hint = NewText(panel, "手機、平板或電腦先在系統藍牙設定配對。偵測到的 Joy-Con 會自動啟用；點選裝置可停用或重新啟用。", 23, TextAnchor.MiddleCenter, TextDim);
        Place(hint.rectTransform, 0.06f, 0.94f, 0.70f, 0.81f);

        statusText = NewText(panel, "", 22, TextAnchor.MiddleCenter, TextMain);
        Place(statusText.rectTransform, 0.08f, 0.92f, 0.57f, 0.68f);

        var listRect = NewUI("DeviceList", panel);
        listRect.anchorMin = new Vector2(0.08f, 0.32f);
        listRect.anchorMax = new Vector2(0.92f, 0.55f);
        listRect.offsetMin = listRect.offsetMax = Vector2.zero;
        deviceList = listRect;

        var refresh = NewButton(panel, "重新整理", AccentSub, RefreshDevices, 24);
        PositionButton(refresh, new Vector2(-180f, -225f), new Vector2(260f, 68f));
        var close = NewButton(panel, "關閉", Accent, () => dialogGO.SetActive(false), 24);
        PositionButton(close, new Vector2(180f, -225f), new Vector2(220f, 68f));
        dialogGO.SetActive(false);
    }

    void OpenDialog()
    {
        dialogGO.SetActive(true);
        RefreshDevices();
    }

    void RefreshDevices()
    {
        for (int i = deviceList.childCount - 1; i >= 0; i--)
            Destroy(deviceList.GetChild(i).gameObject);

        List<InputDevice> devices = JoyConSupport.GetConnectedDevices();
        if (devices.Count == 0)
        {
            statusText.text = "尚未找到已連線的 Joy-Con。\n請先在作業系統藍牙設定配對，再重新整理。";
            return;
        }

        int leftCount = 0;
        int rightCount = 0;
        int selectedCount = 0;
        InputDevice singleSelected = null;
        foreach (InputDevice device in devices)
        {
            if (JoyConSupport.GetSide(device) == JoyConSupport.Side.Left) leftCount++;
            else if (JoyConSupport.GetSide(device) == JoyConSupport.Side.Right) rightCount++;
            if (JoyConSupport.IsSelected(device))
            {
                selectedCount++;
                singleSelected = device;
            }
        }
        string configuration = devices.Count == 1
            ? "單側（" + JoyConSupport.GetSideLabel(devices[0]) + "）"
            : leftCount > 0 && rightCount > 0
                ? "雙側（左＋右）"
                : devices.Count == 2
                    ? "兩個單側手把（左右辨識不完整）"
                    : "多個手把";
        string controlHint;
        if (selectedCount == 0)
        {
            controlHint = "目前已停用所有 Joy-Con，點選下方裝置可重新啟用。";
        }
        else if (selectedCount == 1)
        {
            controlHint = "單側橫握（" + JoyConSupport.GetSideLabel(singleSelected) +
                "，SL/SR 朝上）：搖桿控制方向；右／左／下／上鍵＝下一個／上一個／返回／確認。";
        }
        else
        {
            controlHint = "左側手把控制方向；右側手把：A 下一個、Y 上一個、B 返回、X 確認（選取顯示金框）。";
        }
        statusText.text = "已偵測 " + devices.Count + " 個 Joy-Con：" + configuration + "\n" + controlHint;
        for (int i = 0; i < devices.Count; i++)
        {
            InputDevice device = devices[i];
            bool selected = JoyConSupport.IsSelected(device);
            string label = (selected ? "✓  使用中    " : "選取    ") + JoyConSupport.GetSideLabel(device) +
                " Joy-Con　" + JoyConSupport.GetDisplayName(device);
            var row = NewButton(deviceList, label, selected ? Accent : AccentSub, () =>
            {
                JoyConSupport.SetSelected(device, !JoyConSupport.IsSelected(device));
                RefreshDevices();
            }, 22);
            var rect = (RectTransform)row.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -i * 64f);
            rect.sizeDelta = new Vector2(620f, 56f);
        }
    }

    static void PositionButton(Button button, Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    Button NewButton(Transform parent, string label, Color background, UnityAction onClick, int fontSize)
    {
        var rect = NewUI("Button", parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = background;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);
        var text = NewText(rect, label, fontSize, TextAnchor.MiddleCenter, TextMain);
        Stretch(text.rectTransform);
        return button;
    }

    Text NewText(Transform parent, string value, int size, TextAnchor alignment, Color color)
    {
        var text = NewUI("Text", parent).gameObject.AddComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.supportRichText = true;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform rect, float xMin, float xMax, float yMin, float yMax)
    {
        rect.anchorMin = new Vector2(xMin, yMin);
        rect.anchorMax = new Vector2(xMax, yMax);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    static Texture2D MakeGamepadIcon(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        Color clear = new Color(0f, 0f, 0f, 0f);
        Color shell = new Color(0.98f, 0.91f, 0.76f, 1f);
        Color detail = new Color(0.43f, 0.28f, 0.16f, 1f);
        Color accent = new Color(0.95f, 0.61f, 0.30f, 1f);
        var pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            bool body = x >= 12 && x <= 52 && y >= 27 && y <= 46;
            float lx = (x - 17f) / 9f, ly = (y - 28f) / 13f;
            float rx = (x - 47f) / 9f, ry = (y - 28f) / 13f;
            bool grip = lx * lx + ly * ly <= 1f || rx * rx + ry * ry <= 1f;
            Color pixel = body || grip ? shell : clear;

            bool dpad = (x >= 19 && x <= 27 && y >= 32 && y <= 40) ||
                        (x >= 16 && x <= 30 && y >= 35 && y <= 37);
            if (dpad) pixel = detail;

            float b1x = x - 42f, b1y = y - 36f;
            float b2x = x - 49f, b2y = y - 40f;
            if (b1x * b1x + b1y * b1y <= 5f || b2x * b2x + b2y * b2y <= 5f)
                pixel = accent;

            pixels[y * size + x] = pixel;
        }

        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }
}
