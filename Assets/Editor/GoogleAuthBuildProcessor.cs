using System;
using System.IO;
using System.Text;

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

/// <summary>
/// 打包時自動處理 Google OAuth 設定：
/// 1. 從 google_auth.local.json / google_auth.enc 加密嵌入暫存檔 Assets/Resources/google_auth_cfg.bytes，打包完成立刻刪除（絕不進入 Git）。

/// 2. iOS：自動將 URL Scheme 與 AuthenticationServices.framework 加入 Xcode 專案。
/// </summary>
[InitializeOnLoad]
public sealed class GoogleAuthBuildProcessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{

    public int callbackOrder => 10;

    static GoogleAuthBuildProcessor()
    {
        EditorApplication.delayCall += () =>
        {
            if (!BuildPipeline.isBuildingPlayer)
                CleanupBundledAsset();
        };
    }

    // 僅複製登入所需的欄位，避免把桌面版密鑰一併放入 APK 或網頁版。
    internal static GoogleAuthConfig ForPlayer(BuildTarget platform, GoogleAuthConfig source)
    {
        switch (platform)
        {
            case BuildTarget.StandaloneWindows64:
                return new GoogleAuthConfig
                {
                    desktopClientId = source.desktopClientId,
                    desktopClientSecret = source.desktopClientSecret
                };
            case BuildTarget.Android:
                return new GoogleAuthConfig { androidClientId = source.androidClientId, webClientId = source.webClientId };
            case BuildTarget.WebGL:
                return new GoogleAuthConfig { webClientId = source.webClientId };
            default:
                return source;
        }
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        CleanupBundledAsset();
        GoogleAuthConfig.InvalidateCache();
        GoogleAuthConfig config = ForPlayer(report.summary.platform, GoogleAuthConfig.Load());

        string encrypted = GoogleAuthConfig.EncryptToText(config);
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", GoogleAuthConfig.BundledAssetPath));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes(encrypted));
        AssetDatabase.ImportAsset(GoogleAuthConfig.BundledAssetPath, ImportAssetOptions.ForceUpdate);

        if (report.summary.platform == BuildTarget.Android)
        {

            if (string.IsNullOrWhiteSpace(config.androidClientId))
                Debug.LogWarning("[GoogleAuth] 尚未設定 Android Client ID，Android 版的 Google 登入將無法使用。請至 Tools > Google 登入 > 設定與教學 填入。");
            if (string.IsNullOrWhiteSpace(config.webClientId))
                Debug.LogWarning("[GoogleAuth] Android 版也需要 Web Client ID，供 Google Credential Manager 取得帳號。請設定 Web Client ID 後重新打包。");
        }
        else if (report.summary.platform == BuildTarget.iOS && string.IsNullOrWhiteSpace(config.iosClientId))
        {
            Debug.LogWarning("[GoogleAuth] 尚未設定 iOS Client ID，iOS 版的 Google 登入將無法使用。請至 Tools > Google 登入 > 設定與教學 填入。");
        }
        else if (report.summary.platform == BuildTarget.WebGL && string.IsNullOrWhiteSpace(config.webClientId))
        {
            Debug.LogWarning("[GoogleAuth] 尚未設定 WebGL Client ID，WebGL 版的 Google 登入將無法使用。請至 Tools > Google 登入 > 設定與教學 填入。");
        }
        else if ((report.summary.platform == BuildTarget.StandaloneWindows ||
                  report.summary.platform == BuildTarget.StandaloneWindows64 ||
                  report.summary.platform == BuildTarget.StandaloneOSX ||
                  report.summary.platform == BuildTarget.StandaloneLinux64) &&
                 string.IsNullOrWhiteSpace(config.desktopClientId))
        {
            Debug.LogWarning("[GoogleAuth] 尚未設定 Desktop Client ID，電腦版的 Google 登入將無法使用。請至 Tools > Google 登入 > 設定與教學 填入。");
        }
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        try
        {
#if UNITY_IOS
            if (report.summary.platform == BuildTarget.iOS)
            {
                GoogleAuthConfig.InvalidateCache();
                GoogleAuthConfig config = GoogleAuthConfig.Load();
                string outputPath = report.summary.outputPath;

                string pbxPath = PBXProject.GetPBXProjectPath(outputPath);
                if (File.Exists(pbxPath))
                {
                    var project = new PBXProject();
                    project.ReadFromFile(pbxPath);
                    string targetGuid = project.GetUnityFrameworkTargetGuid();
                    if (string.IsNullOrEmpty(targetGuid)) targetGuid = project.GetUnityMainTargetGuid();
                    project.AddFrameworkToProject(targetGuid, "AuthenticationServices.framework", false);
                    project.WriteToFile(pbxPath);
                }

                string scheme = GoogleAuthConfig.BuildReverseClientIdScheme(config.iosClientId);
                if (!string.IsNullOrEmpty(scheme))
                {
                    string plistPath = Path.Combine(outputPath, "Info.plist");
                    if (File.Exists(plistPath))
                    {
                        var plist = new PlistDocument();
                        plist.ReadFromFile(plistPath);
                        PlistElementDict root = plist.root;
                        PlistElementArray urlTypes = root["CFBundleURLTypes"] as PlistElementArray ?? root.CreateArray("CFBundleURLTypes");

                        bool alreadyExists = false;
                        foreach (PlistElement elem in urlTypes.values)
                        {
                            PlistElementDict dict = elem as PlistElementDict;
                            PlistElementArray schemes = dict?["CFBundleURLSchemes"] as PlistElementArray;
                            if (schemes == null) continue;
                            foreach (PlistElement s in schemes.values)
                            {
                                if (string.Equals(s.AsString(), scheme, StringComparison.OrdinalIgnoreCase))
                                {
                                    alreadyExists = true;
                                    break;
                                }
                            }
                        }

                        if (!alreadyExists)
                        {
                            PlistElementDict entry = urlTypes.AddDict();
                            entry.SetString("CFBundleTypeRole", "Editor");
                            entry.SetString("CFBundleURLName", "google-oauth");
                            PlistElementArray schemes = entry.CreateArray("CFBundleURLSchemes");
                            schemes.AddString(scheme);
                            plist.WriteToFile(plistPath);
                        }
                    }
                }
            }
#endif
        }
        finally
        {
            CleanupBundledAsset();
        }
    }

    static void CleanupBundledAsset()
    {
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", GoogleAuthConfig.BundledAssetPath));
        bool existed = File.Exists(fullPath) || File.Exists(fullPath + ".meta");
        if (!existed) return;

        if (!AssetDatabase.DeleteAsset(GoogleAuthConfig.BundledAssetPath))
        {
            if (File.Exists(fullPath)) File.Delete(fullPath);
            if (File.Exists(fullPath + ".meta")) File.Delete(fullPath + ".meta");
            AssetDatabase.Refresh();
        }
    }

}
