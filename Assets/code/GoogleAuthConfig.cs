using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Google OAuth 2.0 跨平台用戶端設定。
/// 讀取順序：
/// 1. 專案根目錄 google_auth.local.json（僅 Editor / 電腦版，不進 Git）
/// 2. 專案根目錄 google_auth.enc（AES 加密檔，可安全提交 Git 跨裝置同步）
/// 3. 打包時暫存嵌入的 Assets/Resources/google_auth_cfg.bytes（全平台通用，打包後自動刪除）
/// </summary>
[Serializable]
public sealed class GoogleAuthConfig
{
    public const string EncryptedFileName = "google_auth.enc";
    public const string LocalOverrideFileName = "google_auth.local.json";
    public const string BundledResourceName = "google_auth_cfg";
    public const string BundledAssetPath = "Assets/Resources/" + BundledResourceName + ".bytes";
    public const string LegacyResourceName = "google_auth_config";
    public const string LegacyResourceAssetPath = "Assets/Resources/" + LegacyResourceName + ".json";
    public const string DefaultRedirectPath = ":/oauth2redirect";
    public const string PlaceholderAndroidScheme = "com.googleusercontent.apps.unconfigured";

    [Tooltip("Windows / macOS / Linux 與 Unity Editor 使用的「電腦版應用程式」Client ID")]
    public string desktopClientId = "";

    [Tooltip("Google「電腦版應用程式」Client Secret（Google 交換 Token 時需要）")]
    public string desktopClientSecret = "";

    [Tooltip("Android 平台使用的「Android」OAuth Client ID")]
    public string androidClientId = "";

    [Tooltip("iOS 平台使用的「iOS」OAuth Client ID")]
    public string iosClientId = "";

    [Tooltip("WebGL 平台使用的「網頁應用程式」OAuth Client ID")]
    public string webClientId = "";

    static GoogleAuthConfig cached;

    public static void InvalidateCache() => cached = null;

    public static GoogleAuthConfig Load()
    {
        if (cached != null) return cached;

        GoogleAuthConfig config = null;

#if UNITY_EDITOR || UNITY_STANDALONE
        config = TryLoadFromProjectRoot();
#endif

        if (config == null)
            config = TryLoadFromBundledResource();

        if (config == null)
            config = TryLoadFromLegacyResource();

        if (config == null) config = new GoogleAuthConfig();
        config.Normalize();
        cached = config;
        return cached;
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    public static GoogleAuthConfig TryLoadFromProjectRoot()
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
                    GoogleAuthConfig parsed = JsonUtility.FromJson<GoogleAuthConfig>(localJson);
                    if (parsed != null) return parsed;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 讀取本機覆寫設定檔失敗：" + ex.Message);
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
                    GoogleAuthConfig parsed = JsonUtility.FromJson<GoogleAuthConfig>(decrypted);
                    if (parsed != null) return parsed;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 解密 google_auth.enc 失敗：" + ex.Message);
        }

        return null;
    }
#endif

    static GoogleAuthConfig TryLoadFromBundledResource()
    {
        try
        {
            TextAsset asset = Resources.Load<TextAsset>(BundledResourceName);
            if (asset == null || asset.bytes == null || asset.bytes.Length == 0) return null;
            string encoded = Encoding.UTF8.GetString(asset.bytes);
            string decrypted = GeminiKeyEncryption.Decrypt(encoded);
            return string.IsNullOrWhiteSpace(decrypted) ? null : JsonUtility.FromJson<GoogleAuthConfig>(decrypted);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 讀取打包內嵌設定失敗：" + ex.Message);
            return null;
        }
    }

    static GoogleAuthConfig TryLoadFromLegacyResource()
    {
        try
        {
            TextAsset asset = Resources.Load<TextAsset>(LegacyResourceName);
            if (asset == null || string.IsNullOrWhiteSpace(asset.text)) return null;
            return JsonUtility.FromJson<GoogleAuthConfig>(asset.text);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 解析舊版 google_auth_config.json 失敗：" + ex.Message);
            return null;
        }
    }

    public static string EncryptToText(GoogleAuthConfig config)
    {
        if (config == null) config = new GoogleAuthConfig();
        config.Normalize();
        string json = JsonUtility.ToJson(config, false);
        return GeminiKeyEncryption.Encrypt(json, GeminiKeyEncryption.ProductPassphrase);
    }

    public void Normalize()
    {
        desktopClientId = (desktopClientId ?? "").Trim();
        desktopClientSecret = (desktopClientSecret ?? "").Trim();
        androidClientId = (androidClientId ?? "").Trim();
        iosClientId = (iosClientId ?? "").Trim();
        webClientId = (webClientId ?? "").Trim();
    }

    public string GetActiveClientId()
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        return desktopClientId;
#elif UNITY_ANDROID
        return !string.IsNullOrWhiteSpace(androidClientId) ? androidClientId : webClientId;
#elif UNITY_IOS
        return iosClientId;
#elif UNITY_WEBGL
        return webClientId;
#else
        return desktopClientId;
#endif
    }

    public string GetActiveClientSecret()
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        return desktopClientSecret;
#else
        return "";
#endif
    }

    public bool IsConfiguredForCurrentPlatform(out string reason)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!string.IsNullOrWhiteSpace(webClientId) && !string.IsNullOrWhiteSpace(androidClientId))
        {
            reason = "";
            return true;
        }
        reason = string.IsNullOrWhiteSpace(webClientId)
            ? "Android 登入需要設定 Web Client ID，供 Google Credential Manager 取得帳號，請完成 Google 登入設定並重新打包。"
            : "Android 登入需要設定 Android Client ID，並在 Google Cloud Console 以此 APK 的套件名稱與簽章 SHA-1 建立 Android OAuth 用戶端，請完成設定並重新打包。";
        return false;
#else
        string clientId = GetActiveClientId();
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            reason = "";
            return true;
        }

#if UNITY_EDITOR || UNITY_STANDALONE
        reason = "尚未設定電腦版 Google OAuth Client ID。\n請在 Unity 選單開啟 Tools > Google 登入 > 設定與教學 完成設定。";
#elif UNITY_IOS
        reason = "尚未設定 iOS Google OAuth Client ID，請先完成 Google 登入設定並重新打包。";
#elif UNITY_WEBGL
        reason = "尚未設定 WebGL Google OAuth Client ID，請先完成 Google 登入設定並重新打包。";
#else
        reason = "尚未設定此平台的 Google OAuth Client ID。";
#endif
        return false;
#endif
    }

    /// <summary>
    /// 將 Google Client ID（例如 12345-abc.apps.googleusercontent.com）
    /// 轉換為 iOS 反向 Scheme（com.googleusercontent.apps.12345-abc）。
    /// </summary>
    public static string BuildReverseClientIdScheme(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId)) return "";
        string trimmed = clientId.Trim();
        const string suffix = ".apps.googleusercontent.com";
        if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            string prefix = trimmed.Substring(0, trimmed.Length - suffix.Length);
            if (!string.IsNullOrWhiteSpace(prefix))
                return "com.googleusercontent.apps." + prefix;
        }
        return "";
    }

    public static string BuildMobileRedirectUri(string clientId)
    {
        string scheme = BuildReverseClientIdScheme(clientId);
        return string.IsNullOrEmpty(scheme) ? "" : scheme + DefaultRedirectPath;
    }
}
