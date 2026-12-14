using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>編輯器匯入只寫入本機玩家的題庫，不會隨遊戲打包。</summary>
public static class CustomQuestionImporter
{
    [MenuItem("題庫/匯入自訂題庫（HTML）")]
    static void ImportFromMenu()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        string path = EditorUtility.OpenFilePanel("選擇個人題庫匯出 HTML", Directory.Exists(downloads) ? downloads : Application.dataPath, "html");
        if (string.IsNullOrEmpty(path)) return;

        try
        {
            string html = File.ReadAllText(path, Encoding.UTF8);
            string name = Path.GetFileNameWithoutExtension(path);
            if (!CustomQuestionBankStore.ImportHtml(html, name, name, out _, out int added, out int updated, out string error))
            {
                EditorUtility.DisplayDialog("匯入失敗", error, "確定");
                return;
            }

            EditorUtility.DisplayDialog("匯入完成", $"新增 {added} 題，更新 {updated} 題。\n題庫只保存在編輯器的本機玩家設定檔，遊戲打包時不會帶入。", "確定");
            Debug.Log("自訂題庫匯入完成：新增 " + added + " 題，更新 " + updated + " 題。來源：" + path);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorUtility.DisplayDialog("匯入失敗", e.Message, "確定");
        }
    }
}
