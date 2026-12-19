using UnityEditor;
using UnityEngine;

/// <summary>
/// 一鍵套用本專案建議的 WebGL Player Settings（Gzip + Decompression Fallback、全視窗自訂模板、背景執行與 16:9 畫布）。
/// </summary>
public static class WebGLBuildSettingsMenu
{
    [MenuItem("Tools/WebGL/套用建議 WebGL 匯出設定")]
    public static void ApplyRecommendedSettings()
    {
        PlayerSettings.defaultWebScreenWidth = 1280;
        PlayerSettings.defaultWebScreenHeight = 720;
        PlayerSettings.runInBackground = true;

        PlayerSettings.WebGL.template = "PROJECT:BladeOfQuiz";
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.dataCaching = true;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
        PlayerSettings.WebGL.nameFilesAsHashes = false;

        AssetDatabase.SaveAssets();
        Debug.Log("[WebGL] 已套用建議 WebGL 設定：Gzip + Decompression Fallback、PROJECT:BladeOfQuiz 全視窗模板、Run In Background = true。");
        EditorUtility.DisplayDialog(
            "WebGL 設定已套用",
            "已套用建議的 WebGL 設定：\n" +
            "• Compression Format：Gzip\n" +
            "• Decompression Fallback：開啟（相容 GitHub Pages / 本機伺服器）\n" +
            "• WebGL Template：PROJECT:BladeOfQuiz（全視窗 + 自動持久化自訂題庫）\n" +
            "• 預設解析度：1280 × 720\n" +
            "• Run In Background：開啟（支援 Google 登入彈窗）\n\n" +
            "現在可直接到 File > Build Settings 選擇 WebGL 匯出！",
            "確定");
    }
}
