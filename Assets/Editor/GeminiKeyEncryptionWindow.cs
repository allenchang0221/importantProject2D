using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public class GeminiKeyEncryptionWindow : EditorWindow
{
    string passphrase = GeminiKeyEncryption.ProductPassphrase;
    string confirmation = GeminiKeyEncryption.ProductPassphrase;

    [MenuItem("Tools/Gemini/加密金鑰供跨裝置同步")]
    static void Open() { GetWindow<GeminiKeyEncryptionWindow>("Gemini Key Encryption"); }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("加密後請在 GitHub Desktop、VS Code 或其他 Git 用戶端加入並提交 gemini_key.enc，再推送供其他裝置同步。", MessageType.Info);
        passphrase = EditorGUILayout.PasswordField("同步密碼", passphrase);
        confirmation = EditorGUILayout.PasswordField("再次輸入", confirmation);
        using (new EditorGUI.DisabledScope(passphrase.Length < 8 || passphrase != confirmation))
        {
            if (GUILayout.Button("加密並移除本機明文檔")) Encrypt();
        }
    }

    void Encrypt()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string source = Path.Combine(root, aiFeedBack.LocalKeyFileName);
        string target = Path.Combine(root, "gemini_key.enc");
        try
        {
            if (!File.Exists(source)) throw new FileNotFoundException("找不到 " + aiFeedBack.LocalKeyFileName);
            string key = File.ReadAllText(source).Trim();
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("本機金鑰檔是空的。");
            File.WriteAllText(target, GeminiKeyEncryption.Encrypt(key, passphrase), new System.Text.UTF8Encoding(false));
            Environment.SetEnvironmentVariable("GEMINI_KEY_PASSPHRASE", passphrase, EnvironmentVariableTarget.Process);
            File.Delete(source);
            EditorUtility.DisplayDialog("完成", "已建立 gemini_key.enc 並移除本機明文檔。請在 Git 用戶端加入這個檔案，提交並推送變更；其他裝置同步專案後即可使用。", "確定");
            Close();
        }
        catch (Exception e) { EditorUtility.DisplayDialog("加密失敗", e.Message, "確定"); }
    }
}
