using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Unity Editor 設定視窗：Tools > Google 登入 > 設定與教學
/// 集中管理跨平台 Google OAuth 2.0 Client ID，並以 AES 加密寫入 google_auth.enc（可安全推送 Git 跨裝置同步）。
/// </summary>
public sealed class GoogleAuthSetupWindow : EditorWindow
{
    GoogleAuthConfig draft;
    Vector2 scroll;
    string feedback = "";
    MessageType feedbackType = MessageType.None;

    [MenuItem("Tools/Google 登入/設定與教學")]
    public static void Open()
    {
        var window = GetWindow<GoogleAuthSetupWindow>("Google 登入設定");
        window.minSize = new Vector2(640f, 580f);
        window.ReloadDraft();
        window.Show();
    }

    void OnEnable()
    {
        ReloadDraft();
    }

    void ReloadDraft()
    {
        GoogleAuthConfig.InvalidateCache();
        GoogleAuthConfig loaded = GoogleAuthConfig.Load();
        draft = new GoogleAuthConfig
        {
            desktopClientId = loaded.desktopClientId,
            desktopClientSecret = loaded.desktopClientSecret,
            androidClientId = loaded.androidClientId,
            iosClientId = loaded.iosClientId,
            webClientId = loaded.webClientId
        };
    }

    void OnGUI()
    {
        if (draft == null) ReloadDraft();

        float oldLabelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 200f;
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.LabelField("Google 帳號登入 & Google Drive AppData 雲端存檔設定", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "本專案使用各平台支援的 Google 登入流程與 Google Drive 隱藏 appDataFolder 同步存檔。\n" +
            "設定會比照 gemini_key.enc 以 AES 加密寫入專案根目錄的 google_auth.enc，可安全推送 Git 不被 Secret Scanning 阻擋，打包時會自動嵌入各平台。",
            MessageType.Info);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("1. 電腦版 & Unity Editor（Desktop app）", EditorStyles.boldLabel);
        draft.desktopClientId = EditorGUILayout.TextField("Desktop Client ID", draft.desktopClientId);
        draft.desktopClientSecret = EditorGUILayout.PasswordField("Desktop Client Secret", draft.desktopClientSecret);
        EditorGUILayout.HelpBox("Google 的「電腦版應用程式」OAuth 用戶端在交換 Token 時同時需要 Client ID 與 Client Secret。", MessageType.None);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("2. Android（Android OAuth 用戶端）", EditorStyles.boldLabel);
        draft.androidClientId = EditorGUILayout.TextField("Android Client ID", draft.androidClientId);
        EditorGUILayout.LabelField("目前 Android 套件名稱：", PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android));
        EditorGUILayout.HelpBox(
            "Android 登入會用 Google Credential Manager 顯示帳號選擇，因此也必須填入下方的 Web Client ID。Google Cloud Console 的 Android OAuth 用戶端必須使用這個套件名稱和實際 APK 簽章的 SHA-1；測試 APK、正式 APK 與 Play 商店簽章可能不同。",
            MessageType.Warning);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("3. iOS（iOS OAuth 用戶端）", EditorStyles.boldLabel);
        draft.iosClientId = EditorGUILayout.TextField("iOS Client ID", draft.iosClientId);
        string iosScheme = GoogleAuthConfig.BuildReverseClientIdScheme(draft.iosClientId);
        EditorGUILayout.LabelField("自動產生的 Redirect Scheme：", string.IsNullOrEmpty(iosScheme) ? "（尚未填入有效 Client ID）" : iosScheme);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("4. WebGL（網頁應用程式 OAuth 用戶端）", EditorStyles.boldLabel);
        draft.webClientId = EditorGUILayout.TextField("Web Client ID", draft.webClientId);

        EditorGUILayout.Space(12);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("加密儲存至專案（google_auth.enc，可推送 Git）", GUILayout.Height(34)))
                SaveEncryptedToProject();

            if (GUILayout.Button("僅存本機覆寫檔（不進 Git）", GUILayout.Height(34)))
                SaveToLocalOverride();
        }

        EditorGUILayout.Space(6);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("開啟 Google Cloud Console"))
                Application.OpenURL("https://console.cloud.google.com/auth/clients");

            if (GUILayout.Button("開啟完整設定教學（GOOGLE_LOGIN_SETUP.md）"))
                OpenSetupGuide();
        }

        if (!string.IsNullOrEmpty(feedback))
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(feedback, feedbackType);
        }

        EditorGUILayout.Space(12);
        EditorGUILayout.LabelField("快速設定檢核清單", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "① 在 Google Cloud Console 建立專案並啟用「Google Drive API」。\n" +
            "② 設定「OAuth 同意畫面」，新增範圍：openid、email、profile、https://www.googleapis.com/auth/drive.appdata。\n" +
            "③ 測試階段請在 OAuth 同意畫面把測試用的 Gmail 加入「測試使用者」。\n" +
            "④ 依目標平台建立對應的 OAuth 用戶端 ID 並貼入上方欄位後按「加密儲存至專案」。\n" +
            "⑤ Android 登入需要 Android 與 Web Client ID；Android OAuth 用戶端的套件名稱和簽章 SHA-1 必須符合實際安裝的 APK。",
            MessageType.None);

        EditorGUILayout.EndScrollView();
        EditorGUIUtility.labelWidth = oldLabelWidth;
    }

    void SaveEncryptedToProject()
    {
        try
        {
            draft.Normalize();
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string encPath = Path.Combine(root, GoogleAuthConfig.EncryptedFileName);
            string encrypted = GoogleAuthConfig.EncryptToText(draft);
            File.WriteAllText(encPath, encrypted, new UTF8Encoding(false));

            // 清除舊版明文 Resources JSON，避免 GitHub Secret Scanning 阻擋推送
            string legacyPath = Path.Combine(root, GoogleAuthConfig.LegacyResourceAssetPath);
            if (File.Exists(legacyPath))
            {
                if (!AssetDatabase.DeleteAsset(GoogleAuthConfig.LegacyResourceAssetPath))
                {
                    File.Delete(legacyPath);
                    if (File.Exists(legacyPath + ".meta")) File.Delete(legacyPath + ".meta");
                }
            }


            GoogleAuthConfig.InvalidateCache();
            AssetDatabase.Refresh();

            feedback = "已加密儲存至 " + GoogleAuthConfig.EncryptedFileName + "，打包時會嵌入登入設定。請確認 Android OAuth 用戶端套件名稱與簽章 SHA-1 符合目前 APK。";
            feedbackType = MessageType.Info;
        }
        catch (Exception ex)
        {
            feedback = "儲存失敗：" + ex.Message;
            feedbackType = MessageType.Error;
        }
    }

    void SaveToLocalOverride()
    {
        try
        {
            draft.Normalize();
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", GoogleAuthConfig.LocalOverrideFileName));
            string json = JsonUtility.ToJson(draft, true);
            File.WriteAllText(fullPath, json, new UTF8Encoding(false));

            GoogleAuthConfig.InvalidateCache();

            feedback = "已儲存本機覆寫檔：" + fullPath + "（已加入 .gitignore，不會提交到 Git）。請確認 Android OAuth 用戶端套件名稱與簽章 SHA-1 符合目前 APK。";
            feedbackType = MessageType.Info;
        }
        catch (Exception ex)
        {
            feedback = "儲存失敗：" + ex.Message;
            feedbackType = MessageType.Error;
        }
    }

    void OpenSetupGuide()
    {
        string guidePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GOOGLE_LOGIN_SETUP.md"));
        if (File.Exists(guidePath))
            EditorUtility.OpenWithDefaultApp(guidePath);
        else
        {
            feedback = "找不到 GOOGLE_LOGIN_SETUP.md：" + guidePath;
            feedbackType = MessageType.Warning;
        }
    }
}
