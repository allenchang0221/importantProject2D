#if UNITY_ANDROID || UNITY_IOS
using System;
using System.Collections;
using UnityEngine;
using Unity.Notifications;
#if UNITY_ANDROID
using Unity.Notifications.Android;
#elif UNITY_IOS
using Unity.Notifications.iOS;
#endif

/// <summary>玩家重新開啟遊戲時重新計時，連續 24 小時未開啟便每日提醒。</summary>
public sealed class DailyStudyNotification : MonoBehaviour
{
    const int ReminderId = 2640820;
    const string ChannelId = "daily_study_reminder";
    const string PermissionAskedKey = "daily_study_notification_permission_asked";

    static DailyStudyNotification instance;
    bool reminderScheduled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void InitializeForMobile()
    {
#if !UNITY_EDITOR
        if (instance != null) return;
        var root = new GameObject("[DailyStudyNotification]");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<DailyStudyNotification>();
#endif
    }

    void Start()
    {
        try
        {
            NotificationCenter.Initialize(new NotificationCenterArgs
            {
                PresentationOptions = NotificationPresentation.Alert | NotificationPresentation.Sound,
                AndroidChannelId = ChannelId,
                AndroidChannelName = "每日學習提醒",
                AndroidChannelDescription = "連續一天沒有開啟遊戲時提醒做題"
            });
            StartCoroutine(RequestPermissionAndSchedule());
        }
        catch (Exception e)
        {
            Debug.LogWarning("每日提醒初始化失敗：" + e.Message);
        }
    }

    IEnumerator RequestPermissionAndSchedule()
    {
        // 讓遊戲先顯示開始畫面，再詢問系統通知權限。
        yield return new WaitForSecondsRealtime(2f);

        if (HasNotificationPermission())
        {
            ScheduleReminder();
            yield break;
        }

        if (PlayerPrefs.GetInt(PermissionAskedKey, 0) != 0)
            yield break;

        var request = NotificationCenter.RequestPermission();
        yield return request;
        PlayerPrefs.SetInt(PermissionAskedKey, 1);
        PlayerPrefs.Save();
        if (request.Status == NotificationsPermissionStatus.Granted)
            ScheduleReminder();
    }

    static bool HasNotificationPermission()
    {
#if UNITY_ANDROID
        return AndroidNotificationCenter.UserPermissionToPost == PermissionStatus.Allowed;
#elif UNITY_IOS
        var status = iOSNotificationCenter.GetNotificationSettings().AuthorizationStatus;
        return status == AuthorizationStatus.Authorized ||
               status == AuthorizationStatus.Provisional ||
               status == AuthorizationStatus.Ephemeral;
#else
        return false;
#endif
    }

    void ScheduleReminder()
    {
        NotificationCenter.CancelScheduledNotification(ReminderId);
        NotificationCenter.CancelDeliveredNotification(ReminderId);
        Notification notification = new Notification
        {
            Identifier = ReminderId,
            Title = "Blade of Quiz",
            Text = "今天還沒有做題 快打開Blade of Quiz 吧!",
            ShowInForeground = false
        };
        NotificationCenter.ScheduleNotification(
            notification,
            new NotificationIntervalSchedule(TimeSpan.FromDays(1), true));
        reminderScheduled = true;
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused && reminderScheduled)
            ScheduleReminder();
    }
}
#endif
