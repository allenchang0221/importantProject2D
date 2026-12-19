using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 打包時自動處理 Firebase 排行榜設定：
/// 從 leaderboard_config.local.json / leaderboard_config.enc 加密嵌入暫存檔 Assets/Resources/leaderboard_cfg.bytes，
/// 打包完成後立即清理（不進入 Git），確保 PC / Android / iOS / WebGL 皆可讀取排行榜設定。
/// </summary>
[InitializeOnLoad]
public sealed class LeaderboardBuildProcessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    public int callbackOrder => 11;

    static LeaderboardBuildProcessor()
    {
        EditorApplication.delayCall += () =>
        {
            if (!BuildPipeline.isBuildingPlayer)
                CleanupBundledAsset();
        };
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        CleanupBundledAsset();
        LeaderboardConfig.InvalidateCache();
        LeaderboardConfig config = LeaderboardConfig.Load();

        if (!config.IsConfigured(out _))
        {
            Debug.LogWarning("[Leaderboard] 尚未設定 Firebase Realtime Database 網址，打包版本將以本機排行模式運作。請至 Tools > 排行榜 > 設定與教學 完成設定。");
        }

        string encrypted = LeaderboardConfig.EncryptToText(config);
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LeaderboardConfig.BundledAssetPath));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes(encrypted));
        AssetDatabase.ImportAsset(LeaderboardConfig.BundledAssetPath, ImportAssetOptions.ForceUpdate);
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        CleanupBundledAsset();
    }

    static void CleanupBundledAsset()
    {
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LeaderboardConfig.BundledAssetPath));
        bool existed = File.Exists(fullPath) || File.Exists(fullPath + ".meta");
        if (!existed) return;

        if (!AssetDatabase.DeleteAsset(LeaderboardConfig.BundledAssetPath))
        {
            if (File.Exists(fullPath)) File.Delete(fullPath);
            if (File.Exists(fullPath + ".meta")) File.Delete(fullPath + ".meta");
            AssetDatabase.Refresh();
        }
    }
}
