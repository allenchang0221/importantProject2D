using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 打包時自動把專案根目錄的 gemini_key.local.txt 混淆寫入暫存資源檔，打包完成立刻刪除。
/// - 任何裝置（Editor、電腦版、Android、iOS）統一使用 gemini_key.local.txt 的金鑰。
/// - gemini_key.local.txt 與暫存資源皆已列入 .gitignore，不會進入 Git 版本控制，使用者介面也完全看不到。
/// </summary>
[InitializeOnLoad]
public class GeminiBuildKeyInjector : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    const string BundledAssetPath = "Assets/Resources/" + aiFeedBack.BundledResourceName + ".bytes";

    public int callbackOrder => 0;

    static GeminiBuildKeyInjector()
    {
        // 若上次打包中斷或失敗，重載時清理殘留的暫存金鑰檔
        EditorApplication.delayCall += () =>
        {
            if (!BuildPipeline.isBuildingPlayer)
                CleanupBundledAsset();
        };
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        CleanupBundledAsset();

        string key = aiFeedBack.LoadLocalKeyFile();
        if (string.IsNullOrEmpty(key))
        {
            throw new BuildFailedException(
                "[Gemini] 找不到打包用的 API 金鑰。\n" +
                "請將 Gemini API Key 貼進專案根目錄的 " + aiFeedBack.LocalKeyFileName +
                "（此檔已加入 .gitignore，不會上傳到 Git）。");
        }

        byte[] encoded = aiFeedBack.EncodeBundledKey(key);
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", BundledAssetPath));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllBytes(fullPath, encoded);

        AssetDatabase.ImportAsset(BundledAssetPath, ImportAssetOptions.ForceUpdate);
        Debug.Log("[Gemini] 已從 " + aiFeedBack.LocalKeyFileName + " 混淆嵌入打包金鑰（打包結束後會自動清除暫存檔）。");
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        CleanupBundledAsset();
    }

    static void CleanupBundledAsset()
    {
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", BundledAssetPath));
        bool existed = File.Exists(fullPath) || File.Exists(fullPath + ".meta");
        if (!existed) return;

        if (!AssetDatabase.DeleteAsset(BundledAssetPath))
        {
            if (File.Exists(fullPath)) File.Delete(fullPath);
            if (File.Exists(fullPath + ".meta")) File.Delete(fullPath + ".meta");
            AssetDatabase.Refresh();
        }
    }

    [MenuItem("Tools/Gemini/檢查打包金鑰狀態")]
    static void CheckKeyStatus()
    {
        string key = aiFeedBack.LoadLocalKeyFile();
        if (!string.IsNullOrEmpty(key))
        {
            string masked = key.Length > 8
                ? key.Substring(0, 4) + "••••" + key.Substring(key.Length - 4)
                : new string('•', key.Length);
            EditorUtility.DisplayDialog(
                "Gemini 打包金鑰狀態",
                "已從 " + aiFeedBack.LocalKeyFileName + " 讀取金鑰\n金鑰遮罩：" + masked + "\n\n所有裝置（Editor 與打包後的手機／電腦）皆會使用此金鑰。",
                "確定");
        }
        else
        {
            string localPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", aiFeedBack.LocalKeyFileName));
            EditorUtility.DisplayDialog(
                "Gemini 打包金鑰狀態",
                "目前 " + aiFeedBack.LocalKeyFileName + " 尚未填入有效的金鑰。\n\n請將你的 API Key 貼進下列檔案：\n" + localPath,
                "確定");
        }
    }

    [MenuItem("Tools/Gemini/開啟或建立 gemini_key.local.txt")]
    static void OpenOrCreateLocalKeyFile()
    {
        string localPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", aiFeedBack.LocalKeyFileName));
        if (!File.Exists(localPath))
            File.WriteAllText(localPath, "", System.Text.Encoding.UTF8);
        EditorUtility.RevealInFinder(localPath);
    }
}
