using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>將裝置匯入的自訂題庫保存到 persistentDataPath，重開遊戲仍可使用。</summary>
public static class CustomQuestionBankStore
{
    [Serializable]
    sealed class Wrapper { public QuestionBank.Question[] questions; }

    public static string GetBankId(string bankName)
    {
        return CustomQuestionHtmlParser.SafeBankId(bankName);
    }

    public static bool HasBankName(string name, string exceptBankId = null)
    {
        return QuestionBank.CustomBanks.Any(bank => bank.id != exceptBankId &&
            string.Equals(bank.name, name, StringComparison.CurrentCultureIgnoreCase));
    }

    public static bool ImportHtml(string html, string fileName, string bankName, out string bankId, out int added, out int updated, out string error)
    {
        bankId = GetBankId(bankName);
        added = 0;
        updated = 0;
        error = "";
        try
        {
            List<QuestionBank.Question> imported = CustomQuestionHtmlParser.Parse(html, fileName, bankId, bankName);
            if (imported.Count == 0)
            {
                error = "找不到可匯入的題目，請確認檔案是題庫匯出的 HTML，且每題有四個選項和答案標記。";
                return false;
            }

            var byId = new Dictionary<string, QuestionBank.Question>();
            foreach (string id in QuestionBank.CustomIds)
            {
                QuestionBank.Question existing = QuestionBank.Get(id);
                if (existing != null) byId[id] = existing;
            }

            foreach (QuestionBank.Question question in imported)
            {
                if (byId.ContainsKey(question.id)) updated++;
                else added++;
                byId[question.id] = question;
            }

            string path = Path.Combine(Application.persistentDataPath, "customQuestionText.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(new Wrapper { questions = byId.Values.ToArray() }, true), new UTF8Encoding(false));
            QuestionBank.Reload();
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            Debug.LogException(e);
            return false;
        }
    }
}
