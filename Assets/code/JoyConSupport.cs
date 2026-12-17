using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public interface IJoyConBackHandler
{
    bool IsJoyConBackAvailable { get; }
    int JoyConBackPriority { get; }
    bool HandleJoyConBack();
}

public static class JoyConSupport
{
    public enum Side { Unknown, Left, Right }

    static readonly HashSet<int> selectedDeviceIds = new HashSet<int>();
    static readonly HashSet<int> deselectedDeviceIds = new HashSet<int>();
    static readonly List<InputDevice> selectedDevicesBuffer = new List<InputDevice>();
    static bool nextButtonHeld, prevButtonHeld, confirmButtonHeld, backButtonHeld;
    static GameObject focusFrame;
    static Selectable framedSelectable;
    static readonly Color FocusGold = new Color32(255, 198, 55, 255);

    [Serializable]
    sealed class HidCapabilities
    {
        public int productId;
    }

    /// <summary>Edge-triggered Joy-Con UI button actions.</summary>
    public static bool TabPressedThisFrame { get; private set; }
    public static bool PreviousTabPressedThisFrame { get; private set; }
    public static bool ConfirmPressedThisFrame { get; private set; }
    public static bool BackPressedThisFrame { get; private set; }

    // Keep direction action aliases for any existing scripts.
    public static bool RightPressedThisFrame => TabPressedThisFrame;
    public static bool LeftPressedThisFrame => PreviousTabPressedThisFrame;
    public static bool UpPressedThisFrame => ConfirmPressedThisFrame;
    public static bool DownPressedThisFrame => BackPressedThisFrame;
    static JoyConSupport()
    {
        InputSystem.onDeviceChange += OnDeviceChange;
        SelectConnectedJoyCons();
    }
    static void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected)
        {
            if (IsJoyConDevice(device) && !deselectedDeviceIds.Contains(device.deviceId))
                selectedDeviceIds.Add(device.deviceId);
        }
        else if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
        {
            selectedDeviceIds.Remove(device.deviceId);
            deselectedDeviceIds.Remove(device.deviceId);
        }
    }

    static void SelectConnectedJoyCons()
    {
        foreach (InputDevice device in InputSystem.devices)
            if (IsJoyConDevice(device) && !deselectedDeviceIds.Contains(device.deviceId))
                selectedDeviceIds.Add(device.deviceId);
    }

    static bool IsJoyConDevice(InputDevice device)
    {
        if (device == null) return false;

        string product = device.description.product ?? "";
        if (string.IsNullOrEmpty(product)) product = device.displayName ?? "";
        string layout = device.layout ?? "";
        string manufacturer = device.description.manufacturer ?? "";
        if (product.IndexOf("Joy-Con", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            product.IndexOf("Joycon", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            layout.IndexOf("JoyCon", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        // Nintendo Joy-Con (L/R) USB product IDs: 0x2006 / 0x2007.
        string capabilities = device.description.capabilities ?? "";
        bool nintendo = manufacturer.IndexOf("Nintendo", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            capabilities.Contains("1406") || capabilities.IndexOf("0x057e", System.StringComparison.OrdinalIgnoreCase) >= 0;
        return nintendo && (capabilities.Contains("8198") || capabilities.Contains("8199") ||
            capabilities.IndexOf("0x2006", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            capabilities.IndexOf("0x2007", System.StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public static Side GetSide(InputDevice device)
    {
        if (device == null) return Side.Unknown;
        string text = (device.description.product ?? "") + " " + (device.displayName ?? "") + " " + (device.layout ?? "");
        if (text.IndexOf("(L)", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0)
            return Side.Left;
        if (text.IndexOf("(R)", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0)
            return Side.Right;

        string capabilities = device.description.capabilities ?? "";
        try
        {
            HidCapabilities parsed = JsonUtility.FromJson<HidCapabilities>(capabilities);
            if (parsed != null)
            {
                if (parsed.productId == 8198) return Side.Left;  // Nintendo USB HID product 0x2006
                if (parsed.productId == 8199) return Side.Right; // Nintendo USB HID product 0x2007
            }
        }
        catch { }
        if (capabilities.IndexOf("0x2006", StringComparison.OrdinalIgnoreCase) >= 0) return Side.Left;
        if (capabilities.IndexOf("0x2007", StringComparison.OrdinalIgnoreCase) >= 0) return Side.Right;
        return Side.Unknown;
    }

    public static string GetSideLabel(InputDevice device)
    {
        switch (GetSide(device))
        {
            case Side.Left: return "左側";
            case Side.Right: return "右側";
            default: return "未辨識左右";
        }
    }

    /// <summary>
    /// 讀取 Joy-Con 選單控制：
    /// 雙側：右側手把 A 下一個、Y 上一個、B 返回、X 確認。
    /// 單側（SL/SR 朝上橫握）：四顆按鈕依橫握方位當作右側手把（右：下一個、左：上一個、下：返回、上：確認）。
    /// </summary>
    public static void UpdateButtonMappings()
    {
        CollectSelectedJoyCons(selectedDevicesBuffer);
        bool nextPressed = false;
        bool prevPressed = false;
        bool confirmPressed = false;
        bool backPressed = false;

        if (selectedDevicesBuffer.Count == 1)
        {
            ReadSingleHorizontalButtons(selectedDevicesBuffer[0],
                ref nextPressed, ref prevPressed, ref confirmPressed, ref backPressed);
        }
        else if (selectedDevicesBuffer.Count > 1)
        {
            bool hasRight = HasSide(selectedDevicesBuffer, Side.Right);
            for (int i = 0; i < selectedDevicesBuffer.Count; i++)
            {
                InputDevice device = selectedDevicesBuffer[i];
                if (hasRight && GetSide(device) != Side.Right) continue;
                ReadVerticalRightButtons(device,
                    ref nextPressed, ref prevPressed, ref confirmPressed, ref backPressed);
            }
        }

        TabPressedThisFrame = nextPressed && !nextButtonHeld;
        PreviousTabPressedThisFrame = prevPressed && !prevButtonHeld;
        ConfirmPressedThisFrame = confirmPressed && !confirmButtonHeld;
        BackPressedThisFrame = backPressed && !backButtonHeld;

        if (PreviousTabPressedThisFrame) MoveUISelection(-1);
        else if (TabPressedThisFrame) MoveUISelection(1);
        if (ConfirmPressedThisFrame) SubmitUISelection();
        if (BackPressedThisFrame) CloseTopPopup();

        nextButtonHeld = nextPressed;
        prevButtonHeld = prevPressed;
        confirmButtonHeld = confirmPressed;
        backButtonHeld = backPressed;
        RefreshFocusFrame();
    }

    static void CollectSelectedJoyCons(List<InputDevice> result)
    {
        result.Clear();
        SelectConnectedJoyCons();
        foreach (InputDevice device in InputSystem.devices)
        {
            if (selectedDeviceIds.Contains(device.deviceId) && IsJoyConDevice(device))
                result.Add(device);
        }
    }

    static bool HasSide(List<InputDevice> devices, Side side)
    {
        for (int i = 0; i < devices.Count; i++)
            if (GetSide(devices[i]) == side) return true;
        return false;
    }

    static void ReadVerticalRightButtons(InputDevice device,
        ref bool nextPressed, ref bool prevPressed, ref bool confirmPressed, ref bool backPressed)
    {
        foreach (InputControl control in device.allControls)
        {
            if (!(control is ButtonControl button) || !button.isPressed) continue;
            string name = control.name ?? "";
            string displayName = control.displayName ?? "";
            if (MatchesButton(name, displayName, "buttonEast", "A")) nextPressed = true;
            else if (MatchesButton(name, displayName, "buttonWest", "Y")) prevPressed = true;
            else if (MatchesButton(name, displayName, "buttonSouth", "B")) backPressed = true;
            else if (MatchesButton(name, displayName, "buttonNorth", "X")) confirmPressed = true;
        }
    }

    static void ReadSingleHorizontalButtons(InputDevice device,
        ref bool nextPressed, ref bool prevPressed, ref bool confirmPressed, ref bool backPressed)
    {
        Side side = GetSide(device);
        if (side == Side.Left)
        {
            // 左 Joy-Con 逆時針旋轉 90°（SL/SR 朝上、搖桿在左手、四顆方向鍵在右手）：
            // 右(▼ dpad/down)=下一個、左(▲ dpad/up)=上一個、上(▶ dpad/right)=確認、下(◀ dpad/left)=返回
            foreach (InputControl control in device.allControls)
            {
                if (!(control is ButtonControl button) || !button.isPressed) continue;
                if (control.path.IndexOf("dpad", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string dpadName = (control.name ?? "").ToLowerInvariant();
                    if (dpadName == "down" || dpadName == "south") nextPressed = true;
                    else if (dpadName == "up" || dpadName == "north") prevPressed = true;
                    else if (dpadName == "right" || dpadName == "east") confirmPressed = true;
                    else if (dpadName == "left" || dpadName == "west") backPressed = true;
                    continue;
                }

                // 若系統驅動已將單側左 Joy-Con 橫握按鈕映射為標準 buttonEast/West/South/North，直接對應。
                string name = control.name ?? "";
                string displayName = control.displayName ?? "";
                if (MatchesButton(name, displayName, "buttonEast", "A")) nextPressed = true;
                else if (MatchesButton(name, displayName, "buttonWest", "Y")) prevPressed = true;
                else if (MatchesButton(name, displayName, "buttonSouth", "B")) backPressed = true;
                else if (MatchesButton(name, displayName, "buttonNorth", "X")) confirmPressed = true;
            }
            return;
        }

        if (side == Side.Right)
        {
            // 右 Joy-Con 順時針旋轉 90°（SL/SR 朝上、搖桿在左手、A/B/X/Y 在右手）：
            // 右(X buttonNorth)=下一個、左(B buttonSouth)=上一個、上(Y buttonWest)=確認、下(A buttonEast)=返回
            foreach (InputControl control in device.allControls)
            {
                if (!(control is ButtonControl button) || !button.isPressed) continue;
                string name = control.name ?? "";
                string displayName = control.displayName ?? "";
                if (MatchesButton(name, displayName, "buttonNorth", "X")) nextPressed = true;
                else if (MatchesButton(name, displayName, "buttonSouth", "B")) prevPressed = true;
                else if (MatchesButton(name, displayName, "buttonWest", "Y")) confirmPressed = true;
                else if (MatchesButton(name, displayName, "buttonEast", "A")) backPressed = true;
            }
            return;
        }

        ReadVerticalRightButtons(device, ref nextPressed, ref prevPressed, ref confirmPressed, ref backPressed);
    }

    static bool MatchesButton(string controlName, string displayName, string expectedControlName, string expectedLabel)
    {
        return controlName.Equals(expectedControlName, StringComparison.OrdinalIgnoreCase) ||
            displayName.Equals(expectedLabel, StringComparison.OrdinalIgnoreCase);
    }
    static List<Selectable> GetTopCanvasSelectables()
    {
        var candidates = new List<Selectable>();
        Selectable[] selectables = Selectable.allSelectablesArray;
        if (selectables == null) return candidates;
        int modalOrder = GetTopModalOrder();
        if (modalOrder < 0)
        {
            foreach (Selectable selectable in selectables)
                if (IsNavigable(selectable)) candidates.Add(selectable);
            return candidates;
        }

        int topOrder = int.MinValue;
        int topRenderOrder = int.MinValue;
        foreach (Selectable candidate in selectables)
        {
            if (!IsNavigable(candidate)) continue;
            GetCanvasPriority(candidate, out int order, out int renderOrder);
            if (order != modalOrder) continue;
            if (order > topOrder || (order == topOrder && renderOrder > topRenderOrder))
            {
                topOrder = order;
                topRenderOrder = renderOrder;
                candidates.Clear();
                candidates.Add(candidate);
            }
            else if (order == topOrder && renderOrder == topRenderOrder)
            {
                candidates.Add(candidate);
            }
        }
        return candidates;
    }

    static int GetTopModalOrder()
    {
        int topOrder = -1;
        MonoBehaviour[] components = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
        foreach (MonoBehaviour component in components)
        {
            if (component == null || !component.enabled || !component.gameObject.activeInHierarchy ||
                !component.gameObject.scene.IsValid()) continue;
            IJoyConBackHandler handler = component as IJoyConBackHandler;
            if (handler == null || !handler.IsJoyConBackAvailable || handler.JoyConBackPriority < 0) continue;
            if (handler.JoyConBackPriority > topOrder) topOrder = handler.JoyConBackPriority;
        }
        return topOrder;
    }

    static bool IsNavigable(Selectable selectable)
    {
        return selectable != null && selectable.isActiveAndEnabled && selectable.IsInteractable() &&
            selectable.gameObject.activeInHierarchy;
    }

    static void GetCanvasPriority(Selectable selectable, out int order, out int renderOrder)
    {
        Canvas canvas = selectable.GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            order = 0;
            renderOrder = 0;
            return;
        }
        order = canvas.overrideSorting ? canvas.sortingOrder : canvas.rootCanvas.sortingOrder;
        renderOrder = canvas.rootCanvas.renderOrder;
    }

    static void MoveUISelection(int delta)
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null) return;
        List<Selectable> selectables = GetTopCanvasSelectables();
        if (selectables.Count == 0) return;

        Selectable current = eventSystem.currentSelectedGameObject != null
            ? eventSystem.currentSelectedGameObject.GetComponent<Selectable>() : null;
        int index = selectables.IndexOf(current);
        index = index < 0
            ? (delta > 0 ? 0 : selectables.Count - 1)
            : (index + delta + selectables.Count) % selectables.Count;
        eventSystem.SetSelectedGameObject(selectables[index].gameObject);
    }

    static void SubmitUISelection()
    {
        EventSystem eventSystem = EventSystem.current;
        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        if (selected == null || !selected.activeInHierarchy) return;
        ExecuteEvents.Execute(selected, new BaseEventData(eventSystem), ExecuteEvents.submitHandler);
    }

    static void CloseTopPopup()
    {
        MonoBehaviour[] components = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
        IJoyConBackHandler bestHandler = null;
        foreach (MonoBehaviour component in components)
        {
            if (component == null || !component.enabled || !component.gameObject.activeInHierarchy ||
                !component.gameObject.scene.IsValid()) continue;
            IJoyConBackHandler handler = component as IJoyConBackHandler;
            if (handler == null || !handler.IsJoyConBackAvailable) continue;
            if (bestHandler == null || handler.JoyConBackPriority > bestHandler.JoyConBackPriority)
            {
                bestHandler = handler;
            }
        }
        if (bestHandler != null && bestHandler.HandleJoyConBack()) return;

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem != null && eventSystem.currentSelectedGameObject != null)
            ExecuteEvents.Execute(eventSystem.currentSelectedGameObject, new BaseEventData(eventSystem), ExecuteEvents.cancelHandler);
    }

    static void RefreshFocusFrame()
    {
        EventSystem eventSystem = EventSystem.current;
        Selectable selected = eventSystem != null && eventSystem.currentSelectedGameObject != null
            ? eventSystem.currentSelectedGameObject.GetComponent<Selectable>() : null;
        if (!IsNavigable(selected))
        {
            if (selected != null && eventSystem != null) eventSystem.SetSelectedGameObject(null);
            if (focusFrame != null) focusFrame.SetActive(false);
            framedSelectable = null;
            return;
        }

        if (focusFrame == null) CreateFocusFrame();
        if (framedSelectable != selected || focusFrame.transform.parent != selected.transform)
        {
            focusFrame.transform.SetParent(selected.transform, false);
            RectTransform rect = (RectTransform)focusFrame.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-4f, -4f);
            rect.offsetMax = new Vector2(4f, 4f);
            focusFrame.transform.SetAsLastSibling();
            framedSelectable = selected;
        }
        focusFrame.SetActive(true);
    }

    static void CreateFocusFrame()
    {
        focusFrame = new GameObject("JoyConGoldFocusFrame", typeof(RectTransform));
        RectTransform root = (RectTransform)focusFrame.transform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = new Vector2(-4f, -4f);
        root.offsetMax = new Vector2(4f, 4f);
        AddFocusEdge(root, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 6f), new Vector2(0f, 3f));
        AddFocusEdge(root, "Bottom", Vector2.zero, new Vector2(1f, 0f), new Vector2(0f, 6f), new Vector2(0f, -3f));
        AddFocusEdge(root, "Left", Vector2.zero, new Vector2(0f, 1f), new Vector2(6f, 0f), new Vector2(-3f, 0f));
        AddFocusEdge(root, "Right", new Vector2(1f, 0f), Vector2.one, new Vector2(6f, 0f), new Vector2(3f, 0f));
        focusFrame.SetActive(false);
    }

    static void AddFocusEdge(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 size, Vector2 position)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)go.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        Image image = go.GetComponent<Image>();
        image.color = FocusGold;
        image.raycastTarget = false;
    }

    public static List<InputDevice> GetConnectedDevices()
    {
        var result = new List<InputDevice>();
        foreach (InputDevice device in InputSystem.devices)
        {
            if (IsJoyConDevice(device))
                result.Add(device);
        }
        return result;
    }

    public static string GetDisplayName(InputDevice device)
    {
        string layout = device != null ? device.layout ?? "" : "";
        if (device != null && !string.IsNullOrWhiteSpace(device.description.product)) return device.description.product;
        if (layout.IndexOf("Left", System.StringComparison.OrdinalIgnoreCase) >= 0) return "Joy-Con (L)";
        if (layout.IndexOf("Right", System.StringComparison.OrdinalIgnoreCase) >= 0) return "Joy-Con (R)";
        return device != null ? device.displayName : "Joy-Con";
    }

    public static bool IsSelected(InputDevice device)
    {
        SelectConnectedJoyCons();
        return device != null && selectedDeviceIds.Contains(device.deviceId);
    }

    public static void SetSelected(InputDevice device, bool selected)
    {
        if (device == null) return;
        if (selected)
        {
            deselectedDeviceIds.Remove(device.deviceId);
            selectedDeviceIds.Add(device.deviceId);
        }
        else
        {
            selectedDeviceIds.Remove(device.deviceId);
            deselectedDeviceIds.Add(device.deviceId);
        }
    }

    public static Vector2 ReadMoveDirection()
    {
        CollectSelectedJoyCons(selectedDevicesBuffer);
        if (selectedDevicesBuffer.Count == 0) return Vector2.zero;

        if (selectedDevicesBuffer.Count == 1)
        {
            // 單側橫握（SL/SR 朝上）：僅由搖桿控制方向，四顆按鈕改作為右側手把的選單鍵。
            InputDevice singleDevice = selectedDevicesBuffer[0];
            Vector2 direction = ReadStickDirection(singleDevice);
            Side side = GetSide(singleDevice);
            if (side == Side.Left)
                direction = new Vector2(-direction.y, direction.x);
            else if (side == Side.Right)
                direction = new Vector2(direction.y, -direction.x);

            if (direction.magnitude < 0.18f) return Vector2.zero;
            return Vector2.ClampMagnitude(direction, 1f);
        }

        // 雙側模式：左側手把控制方向（搖桿與方向鍵皆可用，不旋轉）。
        bool hasLeft = HasSide(selectedDevicesBuffer, Side.Left);
        Vector2 strongest = Vector2.zero;
        for (int i = 0; i < selectedDevicesBuffer.Count; i++)
        {
            InputDevice device = selectedDevicesBuffer[i];
            if (hasLeft && GetSide(device) != Side.Left) continue;

            Vector2 direction = ReadStickDirection(device);
            Vector2 dpadDirection = ReadDpad(device);
            if (dpadDirection.sqrMagnitude > direction.sqrMagnitude)
                direction = dpadDirection;
            if (direction.sqrMagnitude > strongest.sqrMagnitude)
                strongest = direction;
        }

        if (strongest.magnitude < 0.18f) return Vector2.zero;
        return Vector2.ClampMagnitude(strongest, 1f);
    }

    static Vector2 ReadStickDirection(InputDevice device)
    {
        Vector2 direction = Vector2.zero;
        if (device is Gamepad gamepad)
        {
            direction = gamepad.leftStick.ReadValue();
            Vector2 rightStick = gamepad.rightStick.ReadValue();
            if (rightStick.sqrMagnitude > direction.sqrMagnitude) direction = rightStick;
        }
        else if (device is Joystick joystick)
        {
            direction = joystick.stick.ReadValue();
        }

        // Joy-Con custom layouts and generated HID layouts may expose a named stick
        // even when Unity doesn't classify the device as a Gamepad or Joystick.
        foreach (InputControl control in device.allControls)
        {
            if (!(control is StickControl stick)) continue;
            Vector2 stickValue = stick.ReadValue();
            if (stickValue.sqrMagnitude > direction.sqrMagnitude) direction = stickValue;
        }
        return direction;
    }

    static Vector2 ReadDpad(InputDevice device)
    {
        Vector2 direction = Vector2.zero;
        foreach (InputControl control in device.allControls)
        {
            if (!(control is ButtonControl button) ||
                control.path.IndexOf("dpad", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                !button.isPressed) continue;

            string name = control.name.ToLowerInvariant();
            if (name == "up" || name == "north") direction.y += 1f;
            else if (name == "down" || name == "south") direction.y -= 1f;
            else if (name == "left" || name == "west") direction.x -= 1f;
            else if (name == "right" || name == "east") direction.x += 1f;
        }
        return Vector2.ClampMagnitude(direction, 1f);
    }

}
