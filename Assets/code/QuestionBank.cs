using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 題目文字資料：Resources/questionText.json、自訂題庫資源與裝置匯入檔。
/// 沒有文字資料的題目會照舊顯示整張題目圖。
/// </summary>
public static class QuestionBank
{
    [Serializable]
    public class Question
    {
        public string id;              // 題目圖檔名（不含副檔名），例如「中_ch6+歷屆+1+D」
        public string stem;            // 題幹（TextMeshPro 格式，可用 <sub> <sup>）
        public string[] options;       // A~D 選項文字
        public string figure;          // 題目的圖表：Resources/electronicFig/<figure>.png，沒有就空字串
        public string[] optionFigures; // 選項是圖時：A~D 各自的圖檔名（Resources/electronicFig），沒有就空陣列
        public string source;          // Source label
        public string topic;
        public string answer;
        public string figureUrl;          // 匯入 HTML 題庫的題目圖片網址
        public string[] optionFigureUrls; // 匯入 HTML 題庫的選項圖片網址
        public string bankId;             // 自訂題庫識別碼
        public string bankName;           // 自訂題庫顯示名稱
    }

    public class CustomBankInfo
    {
        public string id;
        public string name;
        public int count;
    }

    [Serializable]
    class Wrapper { public Question[] questions; }

    static Dictionary<string, Question> map;
    static Dictionary<string, Texture2D> remoteFigures;

    static Dictionary<string, Question> Map
    {
        get
        {
            if (map == null)
            {
                map = new Dictionary<string, Question>();
                AddResource("questionText");
                AddResource("customQuestionText");
                string persistentPath = Path.Combine(Application.persistentDataPath, "customQuestionText.json");
                try
                {
                    if (File.Exists(persistentPath)) AddJson(File.ReadAllText(persistentPath, Encoding.UTF8), "裝置自訂題庫");
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("讀取裝置自訂題庫失敗：" + e.Message);
                }
            }
            return map;
        }
    }

    static void AddResource(string resourceName)
    {
        TextAsset ta = Resources.Load<TextAsset>(resourceName);
        if (ta == null) return;
        AddJson(ta.text, resourceName);
    }

    static void AddJson(string json, string sourceName)
    {
        try
        {
            Wrapper w = JsonUtility.FromJson<Wrapper>(json);
            if (w != null && w.questions != null)
                foreach (Question q in w.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id)) map[q.id] = q;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("讀取題庫資料失敗（" + sourceName + "）：" + e.Message);
        }
    }

    /// <summary>匯入新題目後讓下一次查詢讀取最新的資源與裝置題庫。</summary>
    public static void Reload()
    {
        map = null;
    }

    /// <summary>取得題目的文字資料；沒有就回傳 null。</summary>
    public static Question Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        Question q;
        return Map.TryGetValue(id, out q) ? q : null;
    }

    public static string FormatForDisplay(Question q)
    {
        if (q == null) return "";
        var text = new StringBuilder(q.stem ?? "");
        if (q.options != null)
        {
            for (int i = 0; i < q.options.Length && i < 4; i++)
            {
                if (text.Length > 0) text.Append("\n\n");
                string option = q.options[i] ?? "";
                bool hasImage = (q.optionFigures != null && i < q.optionFigures.Length && !string.IsNullOrEmpty(q.optionFigures[i])) ||
                    (q.optionFigureUrls != null && i < q.optionFigureUrls.Length && !string.IsNullOrEmpty(q.optionFigureUrls[i]));
                text.Append((char)('A' + i)).Append(". ").Append(string.IsNullOrWhiteSpace(option) && hasImage ? "（圖片選項）" : option);
            }
        }
        return text.ToString();
    }

    public static bool Has(string id) => Get(id) != null;

    public static IEnumerable<string> Ids => Map.Keys;

    /// <summary>已匯入的自訂題目名稱。</summary>
    public static IEnumerable<string> CustomIds
    {
        get
        {
            foreach (Question q in Map.Values)
                if (q != null && q.id.StartsWith("custom_", System.StringComparison.OrdinalIgnoreCase))
                    yield return q.id;
        }
    }

    /// <summary>自訂題庫清單；同一 bankId 的題目歸在同一題庫。</summary>
    public static List<CustomBankInfo> CustomBanks
    {
        get
        {
            var banks = new Dictionary<string, CustomBankInfo>();
            foreach (Question q in Map.Values)
            {
                if (q == null || string.IsNullOrEmpty(q.id) || !q.id.StartsWith("custom_", System.StringComparison.OrdinalIgnoreCase)) continue;
                string id = !string.IsNullOrEmpty(q.bankId) ? q.bankId : InferCustomBankId(q.id);
                if (string.IsNullOrEmpty(id)) id = "legacy";
                string name = !string.IsNullOrWhiteSpace(q.bankName) ? q.bankName : id;
                CustomBankInfo bank;
                if (!banks.TryGetValue(id, out bank))
                {
                    bank = new CustomBankInfo { id = id, name = name, count = 0 };
                    banks[id] = bank;
                }
                bank.count++;
                if (string.IsNullOrWhiteSpace(bank.name) && !string.IsNullOrWhiteSpace(name)) bank.name = name;
            }
            return new List<CustomBankInfo>(banks.Values).OrderBy(bank => bank.name, System.StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    public static string GetCustomBankIdForQuestion(string id)
    {
        Question q = Get(id);
        return q == null ? "" : !string.IsNullOrEmpty(q.bankId) ? q.bankId : InferCustomBankId(q.id);
    }

    static string InferCustomBankId(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.StartsWith("custom_", System.StringComparison.OrdinalIgnoreCase)) return "";
        string rest = id.Substring("custom_".Length);
        int last = rest.LastIndexOf('_');
        if (last > 0 && last + 1 < rest.Length)
        {
            bool numeric = true;
            for (int i = last + 1; i < rest.Length; i++) if (!char.IsDigit(rest[i])) { numeric = false; break; }
            if (numeric) rest = rest.Substring(0, last);
        }
        return rest;
    }

    public static Texture2D LoadFigure(string name)
    {
        return string.IsNullOrEmpty(name) ? null : Resources.Load<Texture2D>("electronicFig/" + name);
    }

    /// <summary>取得已下載的 HTML 題庫圖片快取，供作答及結果畫面重用。</summary>
    public static Texture2D LoadCachedRemoteFigure(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        Texture2D cached;
        if (remoteFigures != null && remoteFigures.TryGetValue(url, out cached)) return cached;

        string path = RemoteFigurePath(url);
        if (!File.Exists(path)) return null;
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes))
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            if (remoteFigures == null) remoteFigures = new Dictionary<string, Texture2D>();
            remoteFigures[url] = texture;
            return texture;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("讀取題目圖片快取失敗：" + e.Message);
            return null;
        }
    }

    /// <summary>下載並快取匯入題目引用的圖片；下載失敗時保留文字題目照常作答。</summary>
    public static System.Collections.IEnumerator LoadRemoteFigure(string url, System.Action<Texture2D> onLoaded)
    {
        Texture2D cached = LoadCachedRemoteFigure(url);
        if (cached != null)
        {
            if (onLoaded != null) onLoaded(cached);
            yield break;
        }
        if (string.IsNullOrEmpty(url) || !(url.StartsWith("https://", System.StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", System.StringComparison.OrdinalIgnoreCase)))
        {
            if (onLoaded != null) onLoaded(null);
            yield break;
        }

        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(url))
        {
            request.timeout = 12;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("下載自訂題目圖片失敗：" + request.error);
                if (onLoaded != null) onLoaded(null);
                yield break;
            }

            Texture2D texture = DownloadHandlerTexture.GetContent(request);
            if (texture != null)
            {
                if (remoteFigures == null) remoteFigures = new Dictionary<string, Texture2D>();
                remoteFigures[url] = texture;
                try
                {
                    string path = RemoteFigurePath(url);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, request.downloadHandler.data);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("保存自訂題目圖片快取失敗：" + e.Message);
                }
            }
            if (onLoaded != null) onLoaded(texture);
        }
    }

    static string RemoteFigurePath(string url)
    {
        using (var md5 = MD5.Create())
        {
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(url));
            var name = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) name.Append(b.ToString("x2"));
            return Path.Combine(Application.persistentDataPath, "custom_question_images", name.ToString() + ".img");
        }
    }
}
