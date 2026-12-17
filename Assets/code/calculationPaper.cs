using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using Mouse = UnityEngine.InputSystem.Mouse;
using Touchscreen = UnityEngine.InputSystem.Touchscreen;
#endif

/// <summary>A shared calculation sheet for the question and explanation scenes.</summary>
public sealed class calculationPaper : MonoBehaviour, IJoyConBackHandler
{
    const int CanvasOrder = 180;
    const int TextureWidth = 1024;
    const int TextureHeight = 600;
    const int HistoryLimit = 50;

    static readonly Color PaperColor = new Color32(250, 247, 238, 255);
    static readonly Color PencilColor = new Color32(42, 35, 29, 255);
    static readonly Color PanelColor = new Color32(54, 36, 24, 250);
    static readonly Color ButtonColor = new Color32(100, 67, 43, 255);
    static readonly Color SelectedColor = new Color32(176, 83, 45, 255);
    static readonly Color LabelColor = new Color32(245, 229, 198, 255);
    static readonly Color32 ClearPixel = new Color32(0, 0, 0, 0);
    static readonly Color32 PencilPixel = new Color32(42, 35, 29, 255);

    static calculationPaper instance;

    GameObject canvasObject;
    GameObject panelObject;
    Button pencilButton;
    Button eraserButton;
    Button undoButton;
    Button redoButton;
    RectTransform paperRect;
    Texture2D paperTexture;
    RawImage inkLayer;
    Color32[] pixels;
    // 每步只記錄有變動的像素。紙上只有墨色與透明兩種狀態，復原和重做都只需反轉這些點。
    readonly List<BitArray> history = new List<BitArray>(HistoryLimit);
    int historyCursor;
    BitArray currentStep;
    bool eraserSelected;
    bool mouseStrokeActive;
    bool touchStrokeActive;
    int activeFingerId = -1;
    Vector2 lastPoint;
    float activeBrushWidth;
    bool activeEraser;

    public bool IsJoyConBackAvailable => canvasObject != null && canvasObject.activeInHierarchy && panelObject != null && panelObject.activeSelf;
    public int JoyConBackPriority => canvasObject != null && canvasObject.GetComponent<Canvas>() != null ? canvasObject.GetComponent<Canvas>().sortingOrder : 0;
    public bool HandleJoyConBack()
    {
        if (!IsJoyConBackAvailable) return false;
        ClosePaper();
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        new GameObject("[CalculationPaper]").AddComponent<calculationPaper>();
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
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (paperTexture != null) Destroy(paperTexture);
        instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool visible = scene.name == "question" || scene.name == "showIsTrue";
        if (canvasObject != null) canvasObject.SetActive(visible);
        if (visible && FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    void BuildUI()
    {
        canvasObject = new GameObject("CalculationPaperCanvas", typeof(RectTransform));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = CanvasOrder;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasObject.AddComponent<GraphicRaycaster>();

        Font font = retroPixelTypography.LoadFont();
        BuildPanel(canvasObject.transform, canvas, font);
        Button toggle = NewButton(canvasObject.transform, "\u8a08\u7b97\u7d19", TogglePaper, font);
        RectTransform toggleRect = (RectTransform)toggle.transform;
        toggleRect.anchorMin = toggleRect.anchorMax = toggleRect.pivot = Vector2.zero;
        toggleRect.anchoredPosition = new Vector2(28f, 28f);
        toggleRect.sizeDelta = new Vector2(190f, 66f);
    }

    void BuildPanel(Transform root, Canvas canvas, Font font)
    {
        RectTransform panel = NewRect("PaperPanel", root);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(1040f, 700f);
        Image panelImage = panel.gameObject.AddComponent<Image>();
        panelImage.color = PanelColor;
        Outline outline = panel.gameObject.AddComponent<Outline>();
        outline.effectColor = SelectedColor;
        outline.effectDistance = new Vector2(3f, -3f);
        panelObject = panel.gameObject;

        paperRect = NewRect("PaperSurface", panel);
        paperRect.anchorMin = Vector2.zero;
        paperRect.anchorMax = Vector2.one;
        paperRect.offsetMin = new Vector2(22f, 22f);
        paperRect.offsetMax = new Vector2(-22f, -96f);
        paperRect.gameObject.AddComponent<Image>().color = PaperColor;

        paperTexture = new Texture2D(TextureWidth, TextureHeight, TextureFormat.RGBA32, false);
        paperTexture.name = "CalculationPaperInk";
        paperTexture.hideFlags = HideFlags.DontSave;
        paperTexture.filterMode = FilterMode.Bilinear;
        paperTexture.wrapMode = TextureWrapMode.Clamp;
        pixels = new Color32[TextureWidth * TextureHeight];
        ApplyInk();

        RectTransform inkRect = NewRect("Ink", paperRect);
        Stretch(inkRect);
        inkLayer = inkRect.gameObject.AddComponent<RawImage>();
        inkLayer.texture = paperTexture;
        inkLayer.color = Color.white;
        inkLayer.raycastTarget = false;

        RectTransform dragArea = NewRect("DragHandle", panel);
        dragArea.anchorMin = dragArea.anchorMax = new Vector2(0f, 1f);
        dragArea.pivot = new Vector2(0f, 1f);
        dragArea.anchoredPosition = new Vector2(18f, -8f);
        dragArea.sizeDelta = new Vector2(208f, 72f);
        dragArea.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
        dragArea.gameObject.AddComponent<calculationPaperDragHandle>().Initialize(panel, canvas);

        Text title = NewText(dragArea, "\u8a08\u7b97\u7d19", 38, TextAnchor.MiddleLeft, LabelColor, font);
        Stretch(title.rectTransform);
        title.rectTransform.offsetMin = new Vector2(12f, 0f);
        title.rectTransform.offsetMax = new Vector2(-12f, 0f);

        Vector2 toolSize = new Vector2(132f, 54f);
        pencilButton = NewButton(panel, "\u925b\u7b46", ChoosePencil, font);
        PlaceTopRight(pencilButton, -666f, 18f, toolSize);
        eraserButton = NewButton(panel, "\u6a61\u76ae\u64e6", ChooseEraser, font);
        PlaceTopRight(eraserButton, -522f, 18f, toolSize);
        undoButton = NewButton(panel, "上一步", Undo, font);
        PlaceTopRight(undoButton, -378f, 18f, toolSize);
        redoButton = NewButton(panel, "下一步", Redo, font);
        PlaceTopRight(redoButton, -234f, 18f, toolSize);
        Button clear = NewButton(panel, "\u6e05\u9664", ClearPaper, font);
        PlaceTopRight(clear, -90f, 18f, toolSize);
        Button close = NewButton(panel, "X", ClosePaper, font);
        PlaceTopRight(close, -26f, 18f, new Vector2(52f, 54f));

        RefreshTools();
        RefreshHistoryButtons();
        panelObject.SetActive(false);
    }

    void Update()
    {
        if (canvasObject == null || !canvasObject.activeInHierarchy ||
            panelObject == null || !panelObject.activeSelf)
        {
            StopDrawing();
            return;
        }

#if ENABLE_INPUT_SYSTEM
        Touchscreen touchscreen = Touchscreen.current;
        if (touchscreen != null)
        {
            var touch = touchscreen.primaryTouch;
            if (touch.press.wasPressedThisFrame)
            {
                Vector2 point;
                if (TryGetPaperPoint(touch.position.ReadValue(), true, out point))
                {
                    touchStrokeActive = true;
                    BeginStroke(point);
                }
            }
            else if (touch.press.isPressed && touchStrokeActive)
            {
                Vector2 point;
                if (TryGetPaperPoint(touch.position.ReadValue(), false, out point)) ExtendStroke(point);
            }
            else if (touch.press.wasReleasedThisFrame)
            {
                touchStrokeActive = false;
            }
            if (touch.press.isPressed || touch.press.wasPressedThisFrame || touch.press.wasReleasedThisFrame)
                return;
        }

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            Vector2 position = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame)
            {
                mouseStrokeActive = TryGetPaperPoint(position, true, out Vector2 point);
                if (mouseStrokeActive) BeginStroke(point);
            }
            else if (mouse.leftButton.isPressed && mouseStrokeActive)
            {
                if (TryGetPaperPoint(position, false, out Vector2 point)) ExtendStroke(point);
            }
            else if (mouse.leftButton.wasReleasedThisFrame)
            {
                mouseStrokeActive = false;
            }
            return;
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount > 0)
        {
            HandleTouches();
            return;
        }

        touchStrokeActive = false;
        activeFingerId = -1;
        if (Input.GetMouseButtonDown(0))
        {
            Vector2 point;
            mouseStrokeActive = TryGetPaperPoint(Input.mousePosition, true, out point);
            if (mouseStrokeActive) BeginStroke(point);
        }
        else if (Input.GetMouseButton(0) && mouseStrokeActive)
        {
            Vector2 point;
            if (TryGetPaperPoint(Input.mousePosition, false, out point)) ExtendStroke(point);
        }
        else if (Input.GetMouseButtonUp(0))
        {
            mouseStrokeActive = false;
        }
#endif
    }
    void HandleTouches()
    {
        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch touch = Input.GetTouch(i);
            if (!touchStrokeActive && touch.phase == TouchPhase.Began)
            {
                Vector2 point;
                if (TryGetPaperPoint(touch.position, true, out point))
                {
                    activeFingerId = touch.fingerId;
                    touchStrokeActive = true;
                    BeginStroke(point);
                }
            }
            else if (touchStrokeActive && touch.fingerId == activeFingerId)
            {
                if (touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary)
                {
                    Vector2 point;
                    if (TryGetPaperPoint(touch.position, false, out point)) ExtendStroke(point);
                }
                else if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                {
                    touchStrokeActive = false;
                    activeFingerId = -1;
                }
            }
        }
    }

    bool TryGetPaperPoint(Vector2 screenPoint, bool mustStartInside, out Vector2 normalized)
    {
        normalized = Vector2.zero;
        if (mustStartInside && !RectTransformUtility.RectangleContainsScreenPoint(paperRect, screenPoint, null))
            return false;
        Vector2 localPoint;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(paperRect, screenPoint, null, out localPoint))
            return false;
        Rect rect = paperRect.rect;
        if (rect.width <= 0f || rect.height <= 0f) return false;
        normalized = new Vector2(
            Mathf.Clamp01((localPoint.x - rect.xMin) / rect.width),
            Mathf.Clamp01((localPoint.y - rect.yMin) / rect.height));
        return true;
    }

    void BeginStroke(Vector2 point)
    {
        currentStep = null;
        activeEraser = eraserSelected;
        activeBrushWidth = eraserSelected ? 32f : 12f;
        lastPoint = point;
        DrawSegment(point, point);
    }

    void ExtendStroke(Vector2 point)
    {
        if (Vector2.Distance(lastPoint, point) < 0.001f) return;
        DrawSegment(lastPoint, point);
        lastPoint = point;
    }

    void DrawSegment(Vector2 from, Vector2 to)
    {
        Rect rect = paperRect.rect;
        int x0 = Mathf.RoundToInt(from.x * (TextureWidth - 1));
        int y0 = Mathf.RoundToInt(from.y * (TextureHeight - 1));
        int x1 = Mathf.RoundToInt(to.x * (TextureWidth - 1));
        int y1 = Mathf.RoundToInt(to.y * (TextureHeight - 1));
        int radiusX = Mathf.Max(1, Mathf.CeilToInt(activeBrushWidth * TextureWidth / rect.width * 0.5f));
        int radiusY = Mathf.Max(1, Mathf.CeilToInt(activeBrushWidth * TextureHeight / rect.height * 0.5f));
        int steps = Mathf.Max(1, Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)));
        Color32 color = activeEraser ? ClearPixel : PencilPixel;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            int cx = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
            int cy = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
            DrawBrush(cx, cy, radiusX, radiusY, color);
        }
        ApplyInk();
    }

    void ApplyInk()
    {
        paperTexture.SetPixels32(pixels);
        paperTexture.Apply(false, false);
    }

    void DrawBrush(int centerX, int centerY, int radiusX, int radiusY, Color32 color)
    {
        float rx2 = radiusX * radiusX;
        float ry2 = radiusY * radiusY;
        for (int y = -radiusY; y <= radiusY; y++)
        {
            int py = centerY + y;
            if (py < 0 || py >= TextureHeight) continue;
            for (int x = -radiusX; x <= radiusX; x++)
            {
                int px = centerX + x;
                if (px < 0 || px >= TextureWidth) continue;
                float ellipse = x * x / rx2 + y * y / ry2;
                if (ellipse <= 1f) SetInk(py * TextureWidth + px, color);
            }
        }
    }

    void StopDrawing()
    {
        mouseStrokeActive = false;
        touchStrokeActive = false;
        activeFingerId = -1;
        currentStep = null;
    }

    void ClearPaper()
    {
        StopDrawing();
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i].a != 0) SetInk(i, ClearPixel);
        if (currentStep != null) ApplyInk();
    }

    void SetInk(int index, Color32 color)
    {
        if (pixels[index].a == color.a) return;
        // 第一次真的修改到筆跡才建立新步驟，避免擦到空白處就失去重做紀錄。
        if (currentStep == null) BeginStep();
        currentStep[index] = true;
        pixels[index] = color;
    }

    void BeginStep()
    {
        if (historyCursor < history.Count)
            history.RemoveRange(historyCursor, history.Count - historyCursor);

        if (history.Count == HistoryLimit)
        {
            currentStep = history[0];
            history.RemoveAt(0);
            currentStep.SetAll(false);
        }
        else
        {
            currentStep = new BitArray(pixels.Length);
        }
        history.Add(currentStep);
        historyCursor = history.Count;
        RefreshHistoryButtons();
    }

    void Undo()
    {
        if (historyCursor > 0) ToggleStep(history[--historyCursor]);
    }

    void Redo()
    {
        if (historyCursor < history.Count) ToggleStep(history[historyCursor++]);
    }

    void ToggleStep(BitArray step)
    {
        StopDrawing();
        for (int i = 0; i < pixels.Length; i++)
            if (step[i]) pixels[i] = pixels[i].a == 0 ? PencilPixel : ClearPixel;
        ApplyInk();
        RefreshHistoryButtons();
    }

    void RefreshHistoryButtons()
    {
        undoButton.interactable = historyCursor > 0;
        redoButton.interactable = historyCursor < history.Count;
    }

    void TogglePaper() { panelObject.SetActive(!panelObject.activeSelf); }
    void ClosePaper() { panelObject.SetActive(false); }
    void ChoosePencil() { eraserSelected = false; RefreshTools(); }
    void ChooseEraser() { eraserSelected = true; RefreshTools(); }

    void RefreshTools()
    {
        SetToolButton(pencilButton, !eraserSelected);
        SetToolButton(eraserButton, eraserSelected);
    }

    static void SetToolButton(Button button, bool selected)
    {
        if (button == null) return;
        Image image = button.targetGraphic as Image;
        if (image != null) image.color = selected ? SelectedColor : ButtonColor;
    }

    Button NewButton(Transform parent, string label, UnityEngine.Events.UnityAction action, Font font)
    {
        RectTransform rect = NewRect("Button_" + label, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        Text text = NewText(rect, label, 28, TextAnchor.MiddleCenter, LabelColor, font);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(8f, 2f);
        text.rectTransform.offsetMax = new Vector2(-8f, -2f);
        return button;
    }

    static Text NewText(Transform parent, string value, int size, TextAnchor anchor, Color color, Font font)
    {
        Text text = NewRect("Label", parent).gameObject.AddComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.alignment = anchor;
        text.color = color;
        text.supportRichText = false;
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
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    static void PlaceTopRight(Button button, float x, float y, Vector2 size)
    {
        RectTransform rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = size;
    }
}

public sealed class calculationPaperDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler
{
    RectTransform target;
    RectTransform canvasRect;
    Vector2 offset;

    public void Initialize(RectTransform window, Canvas canvas)
    {
        target = window;
        canvasRect = canvas.transform as RectTransform;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (target == null || canvasRect == null) return;
        Vector2 pointer;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, eventData.position, eventData.pressEventCamera, out pointer))
            offset = target.anchoredPosition - pointer;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (target == null || canvasRect == null) return;
        Vector2 pointer;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, eventData.position, eventData.pressEventCamera, out pointer))
            target.anchoredPosition = pointer + offset;
    }
}
