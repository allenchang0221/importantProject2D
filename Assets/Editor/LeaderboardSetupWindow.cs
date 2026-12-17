using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Unity Editor 設定視窗：Tools > 排行榜 > 設定與教學
/// 管理 Firebase Realtime Database 排行榜網址，並以 AES 加密存進 leaderboard_config.enc（可推送 Git）。
/// </summary>
public sealed class LeaderboardSetupWindow : EditorWindow
{
    const string RecommendedRulesJson = @"{
  ""rules"": {
    ""leaderboard"": {
      ""players"": {
        "".read"": true,
        "".indexOn"": [""correctCount""],
        ""$playerId"": {
          "".write"": true,
          "".validate"": ""newData.hasChildren(['playerId', 'nickname', 'correctCount', 'answeredCount', 'updatedUtcMs']) && newData.child('playerId').isString() && newData.child('playerId').val() == $playerId && newData.child('nickname').isString() && newData.child('nickname').val().length > 0 && newData.child('nickname').val().length <= 24 && newData.child('correctCount').isNumber() && newData.child('correctCount').val() >= 0 && newData.child('answeredCount').isNumber() && newData.child('answeredCount').val() >= newData.child('correctCount').val() && newData.child('updatedUtcMs').isNumber()""
        }
      }
    }
  }
}";

    LeaderboardConfig draft;
    Vector2 scroll;
    string feedback = "";
    MessageType feedbackType = MessageType.None;
    UnityWebRequest activeTestRequest;

    [MenuItem("Tools/排行榜/設定與教學")]
    public static void Open()
    {
        var window = GetWindow<LeaderboardSetupWindow>("排行榜設定（Firebase）");
        window.minSize = new Vector2(640f, 540f);
        window.ReloadDraft();
        window.Show();
    }

    void OnEnable()
    {
        ReloadDraft();
    }

    void OnDisable()
    {
        StopActiveTest();
    }

    void ReloadDraft()
    {
        LeaderboardConfig.InvalidateCache();
        LeaderboardConfig loaded = LeaderboardConfig.Load();
        draft = new LeaderboardConfig
        {
            databaseUrl = loaded.databaseUrl,
            nodePath = loaded.nodePath,
            authToken = loaded.authToken
        };
    }

    void OnGUI()
    {
        if (draft == null) ReloadDraft();

        float oldLabelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 210f;
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.LabelField("Firebase Realtime Database 跨玩家答題排行榜設定", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "排行榜透過 Firebase Realtime Database REST API 同步各玩家的「累計答對題數」，無需安裝任何第三方 SDK。\n" +
            "同一 Google 帳號的裝置鎖保存在既有排行榜玩家資料列，不需新增 Firebase 規則；鎖定欄位會隨公開排行榜資料讀取。\n" +
            "設定會比照 google_auth.enc 以 AES 加密存為專案根目錄的 leaderboard_config.enc，打包時自動嵌入所有平台。\n" +
            "若尚未設定資料庫或玩家處於離線狀態，遊戲會拒絕 Google 登入以避免無法確認裝置鎖。",
            MessageType.Info);

        EditorGUILayout.Space(8);
        draft.databaseUrl = EditorGUILayout.TextField("Firebase Database URL", draft.databaseUrl);
        EditorGUILayout.HelpBox(
            "範例：https://your-project-default-rtdb.asia-southeast1.firebasedatabase.app\n" +
            "請從 Firebase Console > Build > Realtime Database 頁面頂端複製資料庫參考網址。",
            MessageType.None);

        EditorGUILayout.Space(4);
        draft.nodePath = EditorGUILayout.TextField("資料節點路徑（預設免改）", draft.nodePath);
        draft.authToken = EditorGUILayout.PasswordField("Auth Token / Secret（選填）", draft.authToken);

        EditorGUILayout.Space(10);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("加密儲存至專案（leaderboard_config.enc）", GUILayout.Height(34)))
                SaveEncryptedToProject();

            if (GUILayout.Button("僅存本機覆寫檔（不進 Git）", GUILayout.Height(34)))
                SaveToLocalOverride();
        }

        EditorGUILayout.Space(6);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUI.enabled = activeTestRequest == null;
            if (GUILayout.Button(activeTestRequest == null ? "測試 Firebase 連線" : "測試連線中…", GUILayout.Height(28)))
                StartConnectionTest();
            GUI.enabled = true;

            if (GUILayout.Button("複製建議安全性規則 JSON", GUILayout.Height(28)))
            {
                EditorGUIUtility.systemCopyBuffer = RecommendedRulesJson;
                feedback = "已複製建議的 Firebase Realtime Database 安全性規則，請貼到 Firebase Console > Realtime Database > Rules 並按 Publish。";
                feedbackType = MessageType.Info;
            }
        }

        EditorGUILayout.Space(6);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("開啟 Firebase Console"))
                Application.OpenURL("https://console.firebase.google.com/");

            if (GUILayout.Button("開啟完整設定教學（LEADERBOARD_SETUP.md）"))
                OpenSetupGuide();
        }

        if (!string.IsNullOrEmpty(feedback))
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(feedback, feedbackType);
        }

        EditorGUILayout.Space(12);
        EditorGUILayout.LabelField("建議的 Firebase Realtime Database 安全性規則", EditorStyles.boldLabel);
        var wrapAreaStyle = new GUIStyle(EditorStyles.textArea) { wordWrap = true };
        EditorGUILayout.TextArea(RecommendedRulesJson, wrapAreaStyle, GUILayout.Height(230), GUILayout.ExpandWidth(true));

        EditorGUILayout.EndScrollView();
        EditorGUIUtility.labelWidth = oldLabelWidth;
    }

    void SaveEncryptedToProject()
    {
        try
        {
            draft.Normalize();
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string encPath = Path.Combine(root, LeaderboardConfig.EncryptedFileName);
            string encrypted = LeaderboardConfig.EncryptToText(draft);
            File.WriteAllText(encPath, encrypted, new UTF8Encoding(false));
            LeaderboardConfig.InvalidateCache();

            feedback = "已加密儲存至 " + LeaderboardConfig.EncryptedFileName + "（可安心提交並推送至 GitHub）。";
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
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LeaderboardConfig.LocalOverrideFileName));
            string json = JsonUtility.ToJson(draft, true);
            File.WriteAllText(fullPath, json, new UTF8Encoding(false));
            LeaderboardConfig.InvalidateCache();

            feedback = "已儲存本機覆寫檔：" + fullPath + "（已加入 .gitignore，不會提交到 Git）。";
            feedbackType = MessageType.Info;
        }
        catch (Exception ex)
        {
            feedback = "儲存失敗：" + ex.Message;
            feedbackType = MessageType.Error;
        }
    }

    void StartConnectionTest()
    {
        draft.Normalize();
        if (!draft.IsConfigured(out string reason))
        {
            feedback = reason;
            feedbackType = MessageType.Warning;
            return;
        }

        StopActiveTest();
        string url = draft.BuildCollectionUrl();
        activeTestRequest = UnityWebRequest.Get(url);
        activeTestRequest.timeout = 10;
        activeTestRequest.SendWebRequest();
        feedback = "正在連線至 " + draft.databaseUrl + " …";
        feedbackType = MessageType.Info;
        EditorApplication.update += PollConnectionTest;
    }

    void PollConnectionTest()
    {
        if (activeTestRequest == null)
        {
            EditorApplication.update -= PollConnectionTest;
            return;
        }
        if (!activeTestRequest.isDone) return;

        EditorApplication.update -= PollConnectionTest;
        try
        {
            if (activeTestRequest.result == UnityWebRequest.Result.Success)
            {
                string body = activeTestRequest.downloadHandler?.text ?? "";
                bool empty = string.IsNullOrWhiteSpace(body) || body.Trim() == "null";
                feedback = empty
                    ? "連線成功！（HTTP 200）目前排行榜尚無玩家資料，進入遊戲答題或靠近符文柱即可寫入並查看排行。"
                    : "連線成功！（HTTP 200）已成功讀取排行榜節點資料。";
                feedbackType = MessageType.Info;
            }
            else
            {
                feedback = $"連線失敗（HTTP {activeTestRequest.responseCode}）：{activeTestRequest.error}\n{activeTestRequest.downloadHandler?.text}";
                feedbackType = MessageType.Error;
            }
        }
        finally
        {
            activeTestRequest.Dispose();
            activeTestRequest = null;
            Repaint();
        }
    }

    void StopActiveTest()
    {
        EditorApplication.update -= PollConnectionTest;
        if (activeTestRequest != null)
        {
            activeTestRequest.Dispose();
            activeTestRequest = null;
        }
    }

    void OpenSetupGuide()
    {
        string guidePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "LEADERBOARD_SETUP.md"));
        if (File.Exists(guidePath))
            EditorUtility.OpenWithDefaultApp(guidePath);
        else
        {
            feedback = "找不到 LEADERBOARD_SETUP.md：" + guidePath;
            feedbackType = MessageType.Warning;
        }
    }
}
