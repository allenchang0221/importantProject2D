using System;
using System.IO;
using UnityEditor;

// 只檢查 Build Settings 的兩個建置按鈕。既有的快速匯出直接呼叫 BuildPipeline。
internal static class PlayerBuildTargets
{
    [InitializeOnLoadMethod]
    static void Register()
    {
        BuildPlayerWindow.RegisterBuildPlayerHandler(Build);
    }

    internal static bool IsSupported(BuildPlayerOptions options)
    {
        string extension = Path.GetExtension(options.locationPathName);
        switch (options.target)
        {
            case BuildTarget.StandaloneWindows64:
                return options.subtarget == (int)StandaloneBuildSubtarget.Player &&
                       string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase);
            case BuildTarget.Android:
                return !EditorUserBuildSettings.buildAppBundle &&
                       !EditorUserBuildSettings.exportAsGoogleAndroidProject &&
                       string.Equals(extension, ".apk", StringComparison.OrdinalIgnoreCase);
            default:
                return false;
        }
    }

    static void Build(BuildPlayerOptions options)
    {
        if (!IsSupported(options))
        {
            EditorUtility.DisplayDialog("請確認匯出平台",
                "請選擇 Windows Intel 64-bit 桌面版 (.exe) 或 Android (.apk)。\n" +
                "匯出 APK 時，請關閉 Build App Bundle 和 Export Project。", "確定");
            return;
        }

        BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
    }
}
