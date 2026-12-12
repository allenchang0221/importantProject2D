using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>在 Unity 編輯器將 HTML 題庫匯入 Resources，方便直接打包到其他裝置。</summary>
public static class CustomQuestionImporter
{
    const string OutputPath = "Assets/Resources/customQuestionText.json";

    [Serializable]
    sealed class Wrapper { public QuestionBank.Question[] questions; }

    [MenuItem("題庫/匯入自訂題庫（HTML）")]
    static void ImportFromMenu()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        string path = EditorUtility.OpenFilePanel("選擇個人題庫匯出 HTML", Directory.Exists(downloads) ? downloads : Application.dataPath, "html");
        if (string.IsNullOrEmpty(path)) return;

        try
        {
            string html = File.ReadAllText(path, Encoding.UTF8);
            List<QuestionBank.Question> imported = CustomQuestionHtmlParser.Parse(html, Path.GetFileNameWithoutExtension(path));
            if (imported.Count == 0)
            {
                EditorUtility.DisplayDialog("匯入失敗", "沒有找到可匯入的題目。請確認是題庫匯出的 HTML，且每題有標記正確答案。", "確定");
                return;
            }

            Wrapper existing = File.Exists(OutputPath)
                ? JsonUtility.FromJson<Wrapper>(File.ReadAllText(OutputPath, Encoding.UTF8))
                : null;
            var byId = new Dictionary<string, QuestionBank.Question>();
            if (existing != null && existing.questions != null)
                foreach (QuestionBank.Question q in existing.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id)) byId[q.id] = q;

            int added = 0, updated = 0;
            foreach (QuestionBank.Question q in imported)
            {
                if (byId.ContainsKey(q.id)) updated++;
                else added++;
                byId[q.id] = q;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
            File.WriteAllText(OutputPath, JsonUtility.ToJson(new Wrapper { questions = byId.Values.ToArray() }, true), new UTF8Encoding(false));
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("匯入完成", "新增 " + added + " 題，更新 " + updated + " 題。\n已匯入的題目會出現在「自訂題庫」科目，作答時會依檔案標記的答案判分。", "確定");
            Debug.Log("自訂題庫匯入完成：新增 " + added + " 題，更新 " + updated + " 題。來源：" + path);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorUtility.DisplayDialog("匯入失敗", e.Message, "確定");
        }
    }
}
