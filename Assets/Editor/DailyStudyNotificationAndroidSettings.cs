using UnityEditor;
using Unity.Notifications;

/// <summary>Ensures Android restores scheduled study reminders after a device restart.</summary>
[InitializeOnLoad]
internal static class DailyStudyNotificationAndroidSettings
{
    static DailyStudyNotificationAndroidSettings()
    {
        EditorApplication.delayCall += EnableRescheduleAfterRestart;
    }

    static void EnableRescheduleAfterRestart()
    {
        if (!EditorApplication.isCompiling && !EditorApplication.isUpdating)
            NotificationSettings.AndroidSettings.RescheduleOnDeviceRestart = true;
    }
}
