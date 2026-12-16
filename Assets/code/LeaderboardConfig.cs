using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Firebase Realtime Database 排行榜設定（REST API，免裝 Firebase SDK）。
/// 讀取順序（比照 GoogleAuthConfig）：
/// 1. 專案根目錄 leaderboard_config.local.json（僅 Editor / 電腦版，不進 Git）
/// 2. 專案根目錄 leaderboard_config.enc（AES 加密檔，可安全提交 Git 跨裝置同步）
/// 3. 打包時暫存嵌入的 Assets/Resources/leaderboard_cfg.bytes（全平台通用，打包後自動刪除）
/// </summary>
[Serializable]
public sealed class LeaderboardConfig
{
    public const string EncryptedFileName = "leaderboard_config.enc";
    public const string LocalOverrideFileName = "leaderboard_config.local.json";
    public const string BundledResourceName = "leaderboard_cfg";
    public const string BundledAssetPath = "Assets/Resources/" + BundledResourceName + ".bytes";
    public const string DefaultNodePath = "leaderboard/players";

    [Tooltip("Firebase Realtime Database 網址，例如 https://your-project-default-rtdb.asia-southeast1.firebasedatabase.app")]
    public string databaseUrl = "";

    [Tooltip("資料庫節點路徑（預設 leaderboard/players）")]
    public string nodePath = DefaultNodePath;

    [Tooltip("選填：若資料庫有啟用 legacy secret / auth 權杖可填於此，一般使用安全性規則可留空")]
    public string authToken = "";

    static LeaderboardConfig cached;

    public static void InvalidateCache() => cached = null;

    public static LeaderboardConfig Load()
    {
        if (cached != null) return cached;

        LeaderboardConfig config = null;

#if UNITY_EDITOR || UNITY_STANDALONE
        config = TryLoadFromProjectRoot();
#endif

        if (config == null)
            config = TryLoadFromBundledResource();

        if (config == null)
            config = new LeaderboardConfig();

        config.Normalize();
        cached = config;
        return cached;
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    public static LeaderboardConfig TryLoadFromProjectRoot()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        try
        {
            string localPath = Path.Combine(root, LocalOverrideFileName);
            if (File.Exists(localPath))
            {
                string localJson = File.ReadAllText(localPath, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(localJson))
                {
                    LeaderboardConfig parsed = JsonUtility.FromJson<LeaderboardConfig>(localJson);
                    if (parsed != null) return parsed;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Leaderboard] 讀取本機覆寫設定檔失敗：" + ex.Message);
        }

        try
        {
            string encPath = Path.Combine(root, EncryptedFileName);
            if (File.Exists(encPath))
            {
                string encrypted = File.ReadAllText(encPath, Encoding.UTF8);
                string decrypted = GeminiKeyEncryption.Decrypt(encrypted);
                if (!string.IsNullOrWhiteSpace(decrypted))
                {
                    LeaderboardConfig parsed = JsonUtility.FromJson<LeaderboardConfig>(decrypted);
                    if (parsed != null) return parsed;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Leaderboard] 解密 leaderboard_config.enc 失敗：" + ex.Message);
        }

        return null;
    }
#endif

    static LeaderboardConfig TryLoadFromBundledResource()
    {
        try
        {
            TextAsset asset = Resources.Load<TextAsset>(BundledResourceName);
            if (asset == null || asset.bytes == null || asset.bytes.Length == 0) return null;
            string encoded = Encoding.UTF8.GetString(asset.bytes);
            string decrypted = GeminiKeyEncryption.Decrypt(encoded);
            return string.IsNullOrWhiteSpace(decrypted) ? null : JsonUtility.FromJson<LeaderboardConfig>(decrypted);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Leaderboard] 讀取打包內嵌設定失敗：" + ex.Message);
            return null;
        }
    }

    public static string EncryptToText(LeaderboardConfig config)
    {
        if (config == null) config = new LeaderboardConfig();
        config.Normalize();
        string json = JsonUtility.ToJson(config, false);
        return GeminiKeyEncryption.Encrypt(json, GeminiKeyEncryption.ProductPassphrase);
    }

    public void Normalize()
    {
        databaseUrl = (databaseUrl ?? "").Trim().TrimEnd('/');
        nodePath = (nodePath ?? "").Trim().Trim('/');
        if (string.IsNullOrWhiteSpace(nodePath)) nodePath = DefaultNodePath;
        authToken = (authToken ?? "").Trim();
    }

    public bool IsConfigured(out string reason)
    {
        Normalize();
        if (string.IsNullOrWhiteSpace(databaseUrl))
        {
            reason = "尚未設定 Firebase Realtime Database 網址（請在 Unity 選單開啟 Tools > 排行榜 > 設定與教學）。";
            return false;
        }

        if (!Uri.TryCreate(databaseUrl, UriKind.Absolute, out Uri uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            reason = "Firebase 資料庫網址格式不正確，應以 https:// 開頭。";
            return false;
        }

        reason = "";
        return true;
    }

    public string BuildCollectionUrl()
    {
        Normalize();
        string url = $"{databaseUrl}/{nodePath}.json";
        if (!string.IsNullOrWhiteSpace(authToken))
            url += "?auth=" + Uri.EscapeDataString(authToken);
        return url;
    }

    public string BuildPlayerUrl(string playerId)
    {
        Normalize();
        string safeId = Uri.EscapeDataString(string.IsNullOrWhiteSpace(playerId) ? "unknown" : playerId.Trim());
        string url = $"{databaseUrl}/{nodePath}/{safeId}.json";
        if (!string.IsNullOrWhiteSpace(authToken))
            url += "?auth=" + Uri.EscapeDataString(authToken);
        return url;
    }
}
