using UnityEditor;
using UnityEngine;

/// <summary>
/// Unity Editor 測試選單：不用等 60 秒或 30 分鐘即可測試掛機提醒與休息限制。
/// </summary>
public static class StudyGuardTestMenu
{
    [MenuItem("Tools/專心與休息/立即測試掛機提示 (!)")]
    static void TriggerIdle()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog("提示", "請先按下 Play 進入遊戲後再測試。", "確定");
            return;
        }
        studyGuard.DebugTriggerIdle();
    }

    [MenuItem("Tools/專心與休息/立即觸發 5 分鐘休息")]
    static void TriggerRest()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog("提示", "請先按下 Play 進入遊戲後再測試。", "確定");
            return;
        }
        studyGuard.DebugTriggerRest(300f);
    }

    [MenuItem("Tools/專心與休息/立即測試 10 秒短休息")]
    static void TriggerShortRest()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog("提示", "請先按下 Play 進入遊戲後再測試。", "確定");
            return;
        }
        studyGuard.DebugTriggerRest(10f);
    }

    [MenuItem("Tools/專心與休息/重設掛機與 30 分鐘計時")]
    static void ResetAll()
    {
        if (Application.isPlaying)
        {
            studyGuard.DebugResetAll();
        }
        else
        {
            PlayerPrefs.DeleteKey("sg_play_elapsed");
            PlayerPrefs.DeleteKey("sg_last_utc");
            PlayerPrefs.DeleteKey("sg_rest_until_utc");
            PlayerPrefs.Save();
        }
    }
}
