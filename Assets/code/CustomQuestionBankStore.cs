using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>自訂題庫隨本機玩家設定檔保存，改暱稱時沿用原題庫。</summary>
public static class CustomQuestionBankStore
{
    [Serializable]
    sealed class Wrapper { public QuestionBank.Question[] questions; }

    const string ProfileKey = "custom_question_bank_profile";
    const string LegacyProfile = "legacy";

    static string PersistentPath
    {
        get
        {
            string legacyPath = Path.Combine(Application.persistentDataPath, "customQuestionText.json");
            string profile = PlayerPrefs.GetString(ProfileKey, "");
            if (profile == LegacyProfile) return legacyPath;
            if (!Guid.TryParseExact(profile, "N", out _))
            {
                // 舊版只有一個共用檔。已有玩家才沿用，避免剛清除紀錄的新玩家接手舊題庫。
                bool useLegacy = !string.IsNullOrEmpty(PlayerNickname.Current) && File.Exists(legacyPath);
                profile = useLegacy ? LegacyProfile : Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(ProfileKey, profile);
                PlayerPrefs.Save();
                if (useLegacy) return legacyPath;
            }
            return Path.Combine(Application.persistentDataPath, "customQuestionText-" + profile + ".json");
        }
    }

    /// <summary>取得裝置匯入的題庫原始資料，供存檔代碼搬移。</summary>
    public static string ReadPersistentDataJson()
    {
        string path = PersistentPath;
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
    }

    /// <summary>玩家已複製包含題庫的存檔代碼後，清除這個設定檔的題庫。</summary>
    public static void ClearForPlayerReset()
    {
        string path = PersistentPath;
        if (File.Exists(path)) File.Delete(path);
        QuestionBank.ClearLanQuestions();
        QuestionBank.Reload();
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

        if (string.IsNullOrWhiteSpace(json)) return;
        MergeQuestions(JsonUtility.FromJson<Wrapper>(json).questions, out _, out _);
    }

    /// <summary>以雲端或帳號存檔完整替換本機自訂題庫，避免不同 Google 帳號的題庫互相殘留。</summary>
    public static void ReplacePersistentDataJson(string json)
    {
        if (!IsValidPersistentDataJson(json))
            throw new InvalidDataException("雲端存檔中的自訂題庫資料格式不正確。");

        string path = PersistentPath;
        if (string.IsNullOrWhiteSpace(json))
        {
            if (File.Exists(path)) File.Delete(path);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        QuestionBank.ClearLanQuestions();
        QuestionBank.Reload();
    }

    // 只合併目前玩家實際保存的題目，避免把暫時載入的其他題庫寫入存檔。
    static void MergeQuestions(IEnumerable<QuestionBank.Question> incoming, out int added, out int updated)
    {
        added = updated = 0;
        var byId = new Dictionary<string, QuestionBank.Question>();
        string json = ReadPersistentDataJson();
        if (!string.IsNullOrWhiteSpace(json))
        {
            Wrapper current = JsonUtility.FromJson<Wrapper>(json);
            if (current?.questions == null)
                throw new InvalidDataException("本機自訂題庫資料格式不正確，已停止匯入以免覆蓋原檔。");
            foreach (QuestionBank.Question question in current.questions)
                if (question != null && !string.IsNullOrEmpty(question.id)) byId[question.id] = question;
        }

        foreach (QuestionBank.Question question in incoming)
        {
            if (question == null || string.IsNullOrEmpty(question.id)) continue;
            if (byId.ContainsKey(question.id)) updated++;
            else added++;
            byId[question.id] = question;
        }
        if (added == 0 && updated == 0) return;
        string path = PersistentPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, JsonUtility.ToJson(new Wrapper { questions = byId.Values.ToArray() }, true), new UTF8Encoding(false));
        QuestionBank.Reload();
        GoogleAccountManager.NotifyLocalDataChanged();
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
        added = updated = 0;
        error = "";
        try
        {
            List<QuestionBank.Question> imported = CustomQuestionHtmlParser.Parse(html, fileName, bankId, bankName);
            return ImportQuestions(imported, bankName, out bankId, out added, out updated, out error);
        }
        catch (Exception e)
        {
            error = e.Message;
            Debug.LogException(e);
            return false;
        }
    }

    public static bool ImportQuestions(List<QuestionBank.Question> questions, string bankName,
        out string bankId, out int added, out int updated, out string error)
    {
        bankId = GetBankId(bankName);
        added = updated = 0;
        error = "";
        if (string.IsNullOrWhiteSpace(bankName))
        {
            error = "請輸入題庫名稱。";
            return false;
        }
        if (questions == null || questions.Count == 0)
        {
            error = "沒有找到可匯入的題目。";
            return false;
        }
        try
        {
            string safeName = CustomQuestionHtmlParser.SafeBankId(bankName);
            for (int i = 0; i < questions.Count; i++)
            {
                QuestionBank.Question question = questions[i];
                if (question == null || string.IsNullOrWhiteSpace(question.stem) ||
                    question.options == null || question.options.Length < 2 ||
                    string.IsNullOrWhiteSpace(question.answer))
                    continue;
                question.id = "custom_" + safeName + "_" + (i + 1).ToString("D4");
                question.bankId = safeName;
                question.bankName = bankName.Trim();
            }
            List<QuestionBank.Question> valid = questions.Where(q => q != null &&
                !string.IsNullOrWhiteSpace(q.id) && !string.IsNullOrWhiteSpace(q.stem) &&
                q.options != null && q.options.Length >= 2 &&
                !string.IsNullOrWhiteSpace(q.answer)).ToList();
            if (valid.Count == 0)
            {
                error = "題目缺少題幹、選項或正確答案，沒有匯入任何資料。";
                return false;
            }
            MergeQuestions(valid, out added, out updated);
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
