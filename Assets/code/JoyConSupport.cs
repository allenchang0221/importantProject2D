using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityJoyCon;

public static class JoyConSupport
{
    static readonly HashSet<int> selectedDeviceIds = new HashSet<int>();
    static readonly HashSet<int> deselectedDeviceIds = new HashSet<int>();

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
        if (device is SwitchJoyConLeftHID || device is SwitchJoyConRightHID) return true;

        string product = device.description.product ?? "";
        if (string.IsNullOrEmpty(product)) product = device.displayName ?? "";
        string manufacturer = device.description.manufacturer ?? "";
        if (product.IndexOf("Joy-Con", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            product.IndexOf("Joycon", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        // Nintendo Joy-Con (L/R) USB product IDs: 0x2006 / 0x2007.
        string capabilities = device.description.capabilities ?? "";
        bool nintendo = manufacturer.IndexOf("Nintendo", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            capabilities.Contains("1406") || capabilities.IndexOf("0x057e", System.StringComparison.OrdinalIgnoreCase) >= 0;
        return nintendo && (capabilities.Contains("8198") || capabilities.Contains("8199") ||
            capabilities.IndexOf("0x2006", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            capabilities.IndexOf("0x2007", System.StringComparison.OrdinalIgnoreCase) >= 0);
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
        if (device is SwitchJoyConLeftHID) return "Joy-Con (L)";
        if (device is SwitchJoyConRightHID) return "Joy-Con (R)";
        if (device != null && !string.IsNullOrWhiteSpace(device.description.product)) return device.description.product;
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
        SelectConnectedJoyCons();
        Vector2 strongest = Vector2.zero;
        foreach (InputDevice device in InputSystem.devices)
        {
            if (!selectedDeviceIds.Contains(device.deviceId)) continue;

            Vector2 direction = Vector2.zero;
            if (device is SwitchJoyConLeftHID left)
            {
                direction = left.leftStick.ReadValue();
                Vector2 dpad = new Vector2(
                    (left.dpad.right.IsPressed() ? 1f : 0f) - (left.dpad.left.IsPressed() ? 1f : 0f),
                    (left.dpad.up.IsPressed() ? 1f : 0f) - (left.dpad.down.IsPressed() ? 1f : 0f));
                if (dpad.sqrMagnitude > direction.sqrMagnitude) direction = dpad;
            }
            else if (device is SwitchJoyConRightHID right)
            {
                direction = right.rightStick.ReadValue();
                Vector2 faceButtons = new Vector2(
                    (right.buttonEast.IsPressed() ? 1f : 0f) - (right.buttonWest.IsPressed() ? 1f : 0f),
                    (right.buttonNorth.IsPressed() ? 1f : 0f) - (right.buttonSouth.IsPressed() ? 1f : 0f));
                if (faceButtons.sqrMagnitude > direction.sqrMagnitude) direction = faceButtons;
            }
            else if (device is Joystick joystick)
            {
                direction = joystick.stick.ReadValue();
            }
            else if (device is Gamepad gamepad)
            {
                direction = gamepad.leftStick.ReadValue();
            }
            else
            {
                foreach (InputControl control in device.allControls)
                    if (control is StickControl stick)
                    {
                        direction = stick.ReadValue();
                        break;
                    }
            }

            Vector2 dpadDirection = ReadDpad(device);
            if (dpadDirection.sqrMagnitude > direction.sqrMagnitude)
                direction = dpadDirection;
            Vector2 faceButtonDirection = ReadFaceButtons(device);
            if (faceButtonDirection.sqrMagnitude > direction.sqrMagnitude)
                direction = faceButtonDirection;

            if (direction.sqrMagnitude > strongest.sqrMagnitude)
                strongest = direction;
        }

        if (strongest.magnitude < 0.18f) return Vector2.zero;
        return Vector2.ClampMagnitude(strongest, 1f);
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

    static Vector2 ReadFaceButtons(InputDevice device)
    {
        Vector2 direction = Vector2.zero;
        foreach (InputControl control in device.allControls)
        {
            if (!(control is ButtonControl button) || !button.isPressed) continue;
            string name = control.name.ToLowerInvariant();
            if (name.Contains("north") || name == "buttonup") direction.y += 1f;
            else if (name.Contains("south") || name == "buttondown") direction.y -= 1f;
            else if (name.Contains("west") || name == "buttonleft") direction.x -= 1f;
            else if (name.Contains("east") || name == "buttonright") direction.x += 1f;
        }
        return Vector2.ClampMagnitude(direction, 1f);
    }
}
