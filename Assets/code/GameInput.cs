using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

/// <summary>
/// 統一封裝 Unity 新版 Input System 的鍵盤、滑鼠、觸控、手把、IME 與 EventSystem 工具，
/// 讓專案可將 Active Input Handling 設為 Input System Package (New) 而無需依賴舊版 Input Manager。
/// </summary>
public static class GameInput
{
    public static bool ImeEnabled { get; private set; } = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterSceneHook()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        UpgradeLegacyEventSystems();
    }

    /// <summary>
    /// 確保場景中有使用 InputSystemUIInputModule 的 EventSystem，並將任何殘留的 StandaloneInputModule 升級。
    /// </summary>
    public static EventSystem EnsureEventSystem()
    {
        UpgradeLegacyEventSystems();
        EventSystem es = Object.FindObjectOfType<EventSystem>();
        if (es != null) return es;

        var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        return go.GetComponent<EventSystem>();
    }

    static void UpgradeLegacyEventSystems()
    {
        StandaloneInputModule[] legacyModules = Object.FindObjectsOfType<StandaloneInputModule>(true);
        for (int i = 0; i < legacyModules.Length; i++)
        {
            StandaloneInputModule legacy = legacyModules[i];
            if (legacy == null) continue;
            GameObject go = legacy.gameObject;
            Object.Destroy(legacy);
            if (go.GetComponent<InputSystemUIInputModule>() == null)
                go.AddComponent<InputSystemUIInputModule>();
        }
    }

    public static void SetImeEnabled(bool enabled)
    {
        ImeEnabled = enabled;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
            keyboard.SetIMEEnabled(enabled);
    }

    public static bool AnyKeyboardKeyDown
    {
        get
        {
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.anyKey.wasPressedThisFrame;
        }
    }

    public static bool AnyKeyboardKey
    {
        get
        {
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.anyKey.isPressed;
        }
    }

    public static bool TouchSupported =>
        Touchscreen.current != null || SystemInfo.deviceType == DeviceType.Handheld;

    public static bool HasActiveTouch
    {
        get
        {
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen == null) return false;
            if (touchscreen.primaryTouch.press.isPressed || touchscreen.primaryTouch.press.wasPressedThisFrame)
                return true;
            var touches = touchscreen.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                if (touches[i].press.isPressed || touches[i].press.wasPressedThisFrame)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 滑鼠左鍵放開或主觸控點放開（取代舊版依賴 simulateMouseWithTouches 的 Input.GetMouseButtonUp(0)）。
    /// </summary>
    public static bool PrimaryPointerReleasedThisFrame
    {
        get
        {
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasReleasedThisFrame) return true;
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen != null && touchscreen.primaryTouch.press.wasReleasedThisFrame) return true;
            return false;
        }
    }

    public static Vector2 MousePosition
    {
        get
        {
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.position.ReadValue() : Vector2.zero;
        }
    }

    public static bool HasMouseActivity(ref Vector3 lastMousePos, ref bool hasMousePos)
    {
        Mouse mouse = Mouse.current;
        if (mouse == null) return false;

        if (mouse.leftButton.wasPressedThisFrame || mouse.leftButton.isPressed ||
            mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame)
            return true;

        if (mouse.scroll.ReadValue().sqrMagnitude > 0.001f)
            return true;

        Vector2 pos = mouse.position.ReadValue();
        Vector3 mp = new Vector3(pos.x, pos.y, 0f);
        if (!hasMousePos)
        {
            lastMousePos = mp;
            hasMousePos = true;
            return false;
        }

        if ((mp - lastMousePos).sqrMagnitude > 9f)
        {
            lastMousePos = mp;
            return true;
        }
        return false;
    }

    public static bool HasGamepadActivity()
    {
        var gamepads = Gamepad.all;
        for (int i = 0; i < gamepads.Count; i++)
        {
            Gamepad pad = gamepads[i];
            if (pad == null) continue;
            if (pad.leftStick.ReadValue().sqrMagnitude > 0.04f ||
                pad.rightStick.ReadValue().sqrMagnitude > 0.04f ||
                pad.dpad.ReadValue().sqrMagnitude > 0.04f)
                return true;

            if (pad.buttonSouth.isPressed || pad.buttonEast.isPressed ||
                pad.buttonWest.isPressed || pad.buttonNorth.isPressed ||
                pad.startButton.isPressed || pad.selectButton.isPressed ||
                pad.leftShoulder.isPressed || pad.rightShoulder.isPressed)
                return true;
        }
        return false;
    }

    public static bool GetKeyDown(KeyCode keyCode)
    {
        if (keyCode == KeyCode.JoystickButton7)
            return IsAnyGamepadStartPressedThisFrame();

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return false;
        KeyControl control = GetKeyControl(keyboard, keyCode);
        return control != null && control.wasPressedThisFrame;
    }

    public static bool GetKey(KeyCode keyCode)
    {
        if (keyCode == KeyCode.JoystickButton7)
            return IsAnyGamepadStartHeld();

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return false;
        KeyControl control = GetKeyControl(keyboard, keyCode);
        return control != null && control.isPressed;
    }

    static bool IsAnyGamepadStartPressedThisFrame()
    {
        var gamepads = Gamepad.all;
        for (int i = 0; i < gamepads.Count; i++)
        {
            if (gamepads[i] != null && gamepads[i].startButton.wasPressedThisFrame)
                return true;
        }
        return false;
    }

    static bool IsAnyGamepadStartHeld()
    {
        var gamepads = Gamepad.all;
        for (int i = 0; i < gamepads.Count; i++)
        {
            if (gamepads[i] != null && gamepads[i].startButton.isPressed)
                return true;
        }
        return false;
    }

    static KeyControl GetKeyControl(Keyboard keyboard, KeyCode keyCode)
    {
        if (!TryMapKeyCode(keyCode, out Key key))
            return null;
        return keyboard[key];
    }

    static bool TryMapKeyCode(KeyCode keyCode, out Key key)
    {
        if (keyCode >= KeyCode.A && keyCode <= KeyCode.Z)
        {
            key = Key.A + (keyCode - KeyCode.A);
            return true;
        }
        if (keyCode >= KeyCode.Alpha0 && keyCode <= KeyCode.Alpha9)
        {
            key = keyCode == KeyCode.Alpha0
                ? Key.Digit0
                : Key.Digit1 + (keyCode - KeyCode.Alpha1);
            return true;
        }
        if (keyCode >= KeyCode.Keypad0 && keyCode <= KeyCode.Keypad9)
        {
            key = Key.Numpad0 + (keyCode - KeyCode.Keypad0);
            return true;
        }
        if (keyCode >= KeyCode.F1 && keyCode <= KeyCode.F12)
        {
            key = Key.F1 + (keyCode - KeyCode.F1);
            return true;
        }

        switch (keyCode)
        {
            case KeyCode.Escape: key = Key.Escape; return true;
            case KeyCode.Return: key = Key.Enter; return true;
            case KeyCode.KeypadEnter: key = Key.NumpadEnter; return true;
            case KeyCode.Space: key = Key.Space; return true;
            case KeyCode.Tab: key = Key.Tab; return true;
            case KeyCode.Backspace: key = Key.Backspace; return true;
            case KeyCode.Delete: key = Key.Delete; return true;
            case KeyCode.LeftArrow: key = Key.LeftArrow; return true;
            case KeyCode.RightArrow: key = Key.RightArrow; return true;
            case KeyCode.UpArrow: key = Key.UpArrow; return true;
            case KeyCode.DownArrow: key = Key.DownArrow; return true;
            case KeyCode.LeftShift: key = Key.LeftShift; return true;
            case KeyCode.RightShift: key = Key.RightShift; return true;
            case KeyCode.LeftControl: key = Key.LeftCtrl; return true;
            case KeyCode.RightControl: key = Key.RightCtrl; return true;
            case KeyCode.LeftAlt: key = Key.LeftAlt; return true;
            case KeyCode.RightAlt: key = Key.RightAlt; return true;
            case KeyCode.Home: key = Key.Home; return true;
            case KeyCode.End: key = Key.End; return true;
            case KeyCode.PageUp: key = Key.PageUp; return true;
            case KeyCode.PageDown: key = Key.PageDown; return true;
            case KeyCode.Insert: key = Key.Insert; return true;
            case KeyCode.Minus: key = Key.Minus; return true;
            case KeyCode.Equals: key = Key.Equals; return true;
            case KeyCode.LeftBracket: key = Key.LeftBracket; return true;
            case KeyCode.RightBracket: key = Key.RightBracket; return true;
            case KeyCode.Semicolon: key = Key.Semicolon; return true;
            case KeyCode.Quote: key = Key.Quote; return true;
            case KeyCode.Comma: key = Key.Comma; return true;
            case KeyCode.Period: key = Key.Period; return true;
            case KeyCode.Slash: key = Key.Slash; return true;
            case KeyCode.Backslash: key = Key.Backslash; return true;
            case KeyCode.BackQuote: key = Key.Backquote; return true;
            default:
                key = Key.None;
                return false;
        }
    }
}
