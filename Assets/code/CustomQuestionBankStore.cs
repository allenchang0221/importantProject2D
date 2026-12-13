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

    static string PersistentPath => Path.Combine(Application.persistentDataPath, "customQuestionText.json");

    /// <summary>取得裝置匯入的題庫原始資料，供存檔代碼搬移。</summary>
    public static string ReadPersistentDataJson()
    {
        try { return File.Exists(PersistentPath) ? File.ReadAllText(PersistentPath, Encoding.UTF8) : ""; }
        catch (Exception e)
        {
            Debug.LogWarning("讀取裝置自訂題庫供存檔失敗：" + e.Message);
            throw;
        }
    }

    public static bool IsValidPersistentDataJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            Wrapper wrapper = JsonUtility.FromJson<Wrapper>(json);
            return wrapper != null && wrapper.questions != null;
        }
        catch { return false; }
    }

    public static int CountPersistentQuestions(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            Wrapper wrapper = JsonUtility.FromJson<Wrapper>(json);
            return wrapper != null && wrapper.questions != null ? wrapper.questions.Length : 0;
        }
        catch { return 0; }
    }

    public static int CountPersistentBanks(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            Wrapper wrapper = JsonUtility.FromJson<Wrapper>(json);
            return wrapper == null || wrapper.questions == null
                ? 0
                : wrapper.questions.Where(question => question != null && !string.IsNullOrEmpty(question.bankId))
                    .Select(question => question.bankId).Distinct().Count();
        }
        catch { return 0; }
    }

    /// <summary>合併匯入的題庫資料；相同題目 ID 更新，既有題目不刪除。</summary>
    public static void RestorePersistentDataJson(string json)
    {
        if (!IsValidPersistentDataJson(json))
            throw new InvalidDataException("存檔代碼中的自訂題庫資料格式不正確。");

        string path = PersistentPath;
        var questionsById = new Dictionary<string, QuestionBank.Question>();
        if (File.Exists(path))
        {
            string currentJson = File.ReadAllText(path, Encoding.UTF8);
            if (!IsValidPersistentDataJson(currentJson))
                throw new InvalidDataException("本機自訂題庫資料格式不正確，為避免覆蓋，沒有匯入存檔代碼。");
            Wrapper current = string.IsNullOrWhiteSpace(currentJson) ? null : JsonUtility.FromJson<Wrapper>(currentJson);
            if (current != null && current.questions != null)
                foreach (QuestionBank.Question question in current.questions)
                    if (question != null && !string.IsNullOrEmpty(question.id)) questionsById[question.id] = question;
        }

        if (!string.IsNullOrWhiteSpace(json))
        {
            Wrapper incoming = JsonUtility.FromJson<Wrapper>(json);
            foreach (QuestionBank.Question question in incoming.questions)
                if (question != null && !string.IsNullOrEmpty(question.id)) questionsById[question.id] = question;
        }

        if (questionsById.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(new Wrapper { questions = questionsById.Values.ToArray() }, true), new UTF8Encoding(false));
        }
        QuestionBank.Reload();
    }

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

            string path = PersistentPath;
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
