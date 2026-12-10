using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityJoyCon;

public static class JoyConSupport
{
    static readonly HashSet<int> selectedDeviceIds = new HashSet<int>();

    public static List<InputDevice> GetConnectedDevices()
    {
        var result = new List<InputDevice>();
        foreach (InputDevice device in InputSystem.devices)
        {
            if (device is SwitchJoyConLeftHID || device is SwitchJoyConRightHID)
                result.Add(device);
        }
        return result;
    }

    public static string GetDisplayName(InputDevice device)
    {
        if (device is SwitchJoyConLeftHID) return "Joy-Con (L)";
        if (device is SwitchJoyConRightHID) return "Joy-Con (R)";
        return device != null ? device.displayName : "Joy-Con";
    }

    public static bool IsSelected(InputDevice device)
    {
        return device != null && selectedDeviceIds.Contains(device.deviceId);
    }

    public static void SetSelected(InputDevice device, bool selected)
    {
        if (device == null) return;
        if (selected) selectedDeviceIds.Add(device.deviceId);
        else selectedDeviceIds.Remove(device.deviceId);
    }

    public static Vector2 ReadMoveDirection()
    {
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
            }

            if (direction.sqrMagnitude > strongest.sqrMagnitude)
                strongest = direction;
        }

        if (strongest.magnitude < 0.18f) return Vector2.zero;
        return Vector2.ClampMagnitude(strongest, 1f);
    }
}