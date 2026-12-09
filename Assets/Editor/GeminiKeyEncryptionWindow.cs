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
        EditorGUILayout.HelpBox("輸入一組長密碼。加密檔可安全同步；每台裝置都必須設定相同的 GEMINI_KEY_PASSPHRASE 環境變數。", MessageType.Info);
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
            EditorUtility.DisplayDialog("完成", "已建立 gemini_key.enc，並移除明文檔。請將加密檔提交到 Git，且在每台裝置設定 GEMINI_KEY_PASSPHRASE。", "確定");
            Close();
        }
        catch (Exception e) { EditorUtility.DisplayDialog("加密失敗", e.Message, "確定"); }
    }
}
