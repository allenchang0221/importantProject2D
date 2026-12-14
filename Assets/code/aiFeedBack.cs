using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 呼叫 Google Gemini 產生題目解析。
/// - 每個模型會自動重試（網路錯誤、逾時、429、5xx），採指數退避並遵守 Retry-After。
/// - 一個模型失敗（重試用完、找不到模型、沒有回傳文字）就換下一個備用模型。
/// - API 金鑰無效 / 沒權限 這種換模型也沒用的錯誤會直接停止。
/// </summary>
public class aiFeedBack : MonoBehaviour
{
    [Header("模型（由上到下依序嘗試）")]
    public List<string> models = new List<string>
    {
        "gemini-3.5-flash-lite",   // 實測約 2～4 秒
        "gemini-3.1-flash-lite",   // 備用，實測約 3～4 秒
        "gemini-flash-lite-latest",
    };

    [Header("重試設定")]
    [Min(1)] public int attemptsPerModel = 2;
    [Min(0.1f)] public float baseDelaySeconds = 1f;
    [Min(0.1f)] public float maxDelaySeconds = 4f;
    [Min(5)] public int requestTimeoutSeconds = 10;

    [Header("API 金鑰與安全連線")]
    [Tooltip("會先讀取這個環境變數（電腦測試用）。")]
    public string environmentVariable = "GEMINI_API_KEY";
    [Tooltip("僅供 Unity Editor 本機暫時測試；打包手機版時會自動忽略，避免金鑰外洩進安裝檔或 Git。")]
    public string apiKeyOverride = "";
    [Tooltip("選用：自架代理伺服器網址（例如 https://your-worker.workers.dev）。設定後不需在裝置端放金鑰。")]
    public string proxyBaseUrl = "";

    [Header("圖片")]
    [Min(256)] public int maxImageSide = 1280;

    public const string LocalKeyFileName = "gemini_key.local.txt";
    public const string BundledResourceName = "gemini_cfg";

    const string Endpoint = "https://generativelanguage.googleapis.com/v1beta/models/";
    const int NonceLength = 16;
    static readonly byte[] BundlePepper = Encoding.UTF8.GetBytes("importantProject2D#GeminiCfg#v1");

    enum Outcome { Success, Retry, NextModel, Fatal }

    static string cachedBundledKey;
    static bool bundledChecked;

    // ───────────── 打包金鑰混淆／還原（非 UI、不進 Git） ─────────────

    public static byte[] EncodeBundledKey(string plainKey)
    {
        if (string.IsNullOrWhiteSpace(plainKey)) return null;
        byte[] plain = Encoding.UTF8.GetBytes(plainKey.Trim());
        byte[] nonce = new byte[NonceLength];
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            rng.GetBytes(nonce);

        byte[] output = new byte[NonceLength + plain.Length];
        Buffer.BlockCopy(nonce, 0, output, 0, NonceLength);
        for (int i = 0; i < plain.Length; i++)
        {
            byte mask = (byte)(nonce[i % NonceLength] ^ BundlePepper[i % BundlePepper.Length] ^ ((i * 37 + 19) & 0xFF));
            output[NonceLength + i] = (byte)(plain[i] ^ mask);
        }
        return output;
    }

    public static string DecodeBundledKey(byte[] blob)
    {
        if (blob == null || blob.Length <= NonceLength) return null;
        int len = blob.Length - NonceLength;
        byte[] plain = new byte[len];
        for (int i = 0; i < len; i++)
        {
            byte mask = (byte)(blob[i % NonceLength] ^ BundlePepper[i % BundlePepper.Length] ^ ((i * 37 + 19) & 0xFF));
            plain[i] = (byte)(blob[NonceLength + i] ^ mask);
        }
        string decoded = Encoding.UTF8.GetString(plain).Trim();
        return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
    }

    static string LoadBundledKey()
    {
        if (bundledChecked) return cachedBundledKey;
        bundledChecked = true;
        TextAsset ta = Resources.Load<TextAsset>(BundledResourceName);
        if (ta != null)
            cachedBundledKey = DecodeBundledKey(ta.bytes);
        return cachedBundledKey;
    }

    public static string LoadLocalKeyFile()
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        try
        {
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", LocalKeyFileName));
            string encryptedPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "gemini_key.enc"));
            if (System.IO.File.Exists(encryptedPath))
            {
                string encrypted = GeminiKeyEncryption.Decrypt(System.IO.File.ReadAllText(encryptedPath, Encoding.UTF8));
                if (!string.IsNullOrWhiteSpace(encrypted)) return encrypted.Trim();
            }
            if (System.IO.File.Exists(path))
            {
                foreach (string line in System.IO.File.ReadAllLines(path, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.Length > 0 && !s.StartsWith("#")) return s;
                }
            }
        }
        catch (Exception) { }
#endif
        return null;
    }

    static string NormalizeProxyInput(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        string u = url.Trim();
        if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return u;
        if (u.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) ||
            u.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase))
            return u;
        return null;
    }

    public string ResolveApiKey()
    {
        // 統一以專案根目錄的 gemini_key.local.txt 為唯一來源（Editor/電腦直接讀，手機打包時自動混淆嵌入）
        string key = LoadLocalKeyFile();
        if (!string.IsNullOrEmpty(key)) return key;

        key = LoadBundledKey();
        if (!string.IsNullOrEmpty(key)) return key;

        return null;
    }

    static string BuildRequestUrl(string proxy, string model)
    {
        if (string.IsNullOrEmpty(proxy))
            return Endpoint + model + ":generateContent";
        string clean = proxy.TrimEnd('/');
        if (clean.EndsWith(":generateContent", StringComparison.OrdinalIgnoreCase))
            return clean;
        if (clean.IndexOf("/models", StringComparison.OrdinalIgnoreCase) >= 0)
            return clean + "/" + model + ":generateContent";
        return clean + "/v1beta/models/" + model + ":generateContent";
    }

    /// <param name="onStatus">進度訊息（例如「第 2 次重試」）</param>
    /// <param name="onSuccess">Gemini 回傳的原始文字（Markdown）</param>
    /// <param name="onFail">所有模型都失敗時的錯誤說明</param>
    public IEnumerator Explain(string prompt, byte[] jpg,
        Action<string> onStatus, Action<string> onSuccess, Action<string> onFail)
    {
        string proxy = NormalizeProxyInput(proxyBaseUrl);
        string key = string.IsNullOrEmpty(proxy) ? ResolveApiKey() : null;
        if (string.IsNullOrEmpty(proxy) && key == null)
        {
#if UNITY_EDITOR
            onFail?.Invoke("找不到 Gemini API 金鑰。\n請把金鑰貼進專案根目錄的 " + LocalKeyFileName + "。");
#else
            onFail?.Invoke("AI 解析服務目前無法使用，請稍後再試。");
#endif
            yield break;
        }

        byte[] body = Encoding.UTF8.GetBytes(BuildBody(prompt, jpg));
        string lastError = "沒有可用的模型";
        bool first = true;
        onStatus?.Invoke("Gemini 解析中…"); // 重試、換模型的細節只寫在 Console

        foreach (string rawModel in models)
        {
            string model = rawModel == null ? "" : rawModel.Trim();
            if (model.Length == 0) continue;
            if (!first) Debug.Log("[Gemini] 改用備用模型 " + model);
            first = false;

            for (int attempt = 1; attempt <= attemptsPerModel; attempt++)
            {
                Debug.Log("[Gemini] 呼叫 " + model + "，第 " + attempt + " 次");

                Outcome outcome;
                string text, err;
                float retryAfter;

                using (var req = new UnityWebRequest(BuildRequestUrl(proxy, model), "POST"))
                {
                    req.uploadHandler = new UploadHandlerRaw(body);
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "application/json");
                    if (!string.IsNullOrEmpty(key))
                        req.SetRequestHeader("x-goog-api-key", key);
                    req.timeout = requestTimeoutSeconds;

                    yield return req.SendWebRequest();
                    outcome = Classify(req, out text, out err, out retryAfter);
                }

                if (outcome == Outcome.Success)
                {
                    onSuccess?.Invoke(text);
                    yield break;
                }

                lastError = model + "：" + err;
                Debug.LogWarning("[Gemini] " + lastError);

                if (outcome == Outcome.Fatal)
                {
#if UNITY_EDITOR
                    onFail?.Invoke(err);
#else
                    onFail?.Invoke("AI 解析服務目前無法使用，請稍後再試。");
#endif
                    yield break;
                }
                if (outcome == Outcome.NextModel || attempt == attemptsPerModel)
                    break;

                float delay = retryAfter > 0f
                    ? retryAfter
                    : baseDelaySeconds * Mathf.Pow(2f, attempt - 1);
                delay = Mathf.Min(maxDelaySeconds, delay) * UnityEngine.Random.Range(0.85f, 1.15f);
                Debug.Log("[Gemini] " + Mathf.CeilToInt(delay) + " 秒後重試");
                yield return new WaitForSecondsRealtime(delay);
            }
        }

        onFail?.Invoke("所有模型目前都無法回應，請稍後再試。\n最後的錯誤：" + lastError);
    }

    Outcome Classify(UnityWebRequest req, out string text, out string err, out float retryAfter)
    {
        text = null;
        err = null;
        retryAfter = 0f;
        string resp = req.downloadHandler != null ? req.downloadHandler.text : "";

        if (req.result == UnityWebRequest.Result.Success)
        {
            string reason;
            text = ExtractText(resp, out reason);
            if (!string.IsNullOrWhiteSpace(text)) return Outcome.Success;
            err = "模型沒有回傳文字（" + (reason ?? "原因不明") + "）";
            return Outcome.NextModel;
        }

        long code = req.responseCode;
        if (req.result == UnityWebRequest.Result.ConnectionError || code == 0)
        {
            err = "網路連線失敗或逾時（" + req.error + "）";
            return Outcome.Retry;
        }

        string apiMsg = ExtractError(resp);
        string header = req.GetResponseHeader("Retry-After");
        if (!string.IsNullOrEmpty(header))
            float.TryParse(header, NumberStyles.Float, CultureInfo.InvariantCulture, out retryAfter);

        switch (code)
        {
            case 429:
                err = "請求太頻繁或額度已用完（429）";
                return Outcome.Retry;
            case 408:
            case 500:
            case 502:
            case 503:
            case 504:
                err = "伺服器忙碌（" + code + "）";
                return Outcome.Retry;
            case 404:
                err = "找不到這個模型（404）";
                return Outcome.NextModel;
            case 401:
            case 403:
                err = "API 金鑰沒有權限（" + code + "）：" + apiMsg;
                return Outcome.Fatal;
            case 400:
                if (apiMsg.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    err = "API 金鑰無效（400）";
                    return Outcome.Fatal;
                }
                err = "請求格式不被這個模型接受（400）：" + apiMsg;
                return Outcome.NextModel;
            default:
                err = "HTTP " + code + "：" + apiMsg;
                return Outcome.NextModel;
        }
    }

    static string BuildBody(string prompt, byte[] jpg)
    {
        var parts = new JArray { new JObject { ["text"] = prompt } };
        if (jpg != null && jpg.Length > 0)
        {
            parts.Add(new JObject
            {
                ["inline_data"] = new JObject
                {
                    ["mime_type"] = "image/jpeg",
                    ["data"] = Convert.ToBase64String(jpg),
                }
            });
        }

        var body = new JObject
        {
            ["contents"] = new JArray { new JObject { ["role"] = "user", ["parts"] = parts } },
            ["generationConfig"] = new JObject { ["temperature"] = 0.4 },
        };
        return body.ToString(Formatting.None);
    }

    static string ExtractText(string json, out string reason)
    {
        reason = null;
        try
        {
            JObject root = JObject.Parse(json);
            string block = (string)root.SelectToken("promptFeedback.blockReason");
            if (!string.IsNullOrEmpty(block)) { reason = "被擋下：" + block; return null; }

            JToken cand = root["candidates"]?.First;
            if (cand == null) { reason = "沒有候選回答"; return null; }
            reason = (string)cand["finishReason"];

            var sb = new StringBuilder();
            JToken parts = cand.SelectToken("content.parts");
            if (parts != null)
            {
                foreach (JToken p in parts)
                {
                    if ((bool?)p["thought"] == true) continue; // 跳過思考過程
                    string t = (string)p["text"];
                    if (t != null) sb.Append(t);
                }
            }
            return sb.ToString();
        }
        catch (Exception e)
        {
            reason = "回應解析失敗：" + e.Message;
            return null;
        }
    }

    static string ExtractError(string json)
    {
        if (string.IsNullOrEmpty(json)) return "";
        try
        {
            string msg = (string)JObject.Parse(json).SelectToken("error.message");
            if (!string.IsNullOrEmpty(msg)) return msg;
        }
        catch (Exception) { }
        return json.Length > 200 ? json.Substring(0, 200) : json;
    }

    // ---------- 工具 ----------

    /// <summary>把任何 Texture2D（就算不是 Read/Write）縮圖後轉成 JPG。</summary>
    public static byte[] EncodeToJpg(Texture2D src, int maxSide, int quality = 85)
    {
        if (src == null) return null;
        float scale = Mathf.Min(1f, (float)maxSide / Mathf.Max(src.width, src.height));
        int w = Mathf.Max(1, Mathf.RoundToInt(src.width * scale));
        int h = Mathf.Max(1, Mathf.RoundToInt(src.height * scale));

        RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture prev = RenderTexture.active;
        // 先鋪白底，透明 PNG 才不會變黑
        RenderTexture.active = rt;
        GL.Clear(true, true, Color.white);
        Graphics.Blit(src, rt);
        var copy = new Texture2D(w, h, TextureFormat.RGB24, false);
        copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        copy.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);

        byte[] bytes = copy.EncodeToJPG(quality);
        Destroy(copy);
        return bytes;
    }

    /// <summary>避免文字中的 &lt; 被 TextMeshPro 當成標籤。</summary>
    public static string EscapeRich(string s)
    {
        return string.IsNullOrEmpty(s) ? s : s.Replace("<", "<noparse><</noparse>");
    }

    /// <summary>把 Gemini 常用的 Markdown 轉成 TextMeshPro 的 Rich Text。</summary>
    public static string ToRichText(string md)
    {
        if (string.IsNullOrEmpty(md)) return md;
        string s = EscapeRich(md.Replace("\r\n", "\n").Trim());

        // 簡單的 LaTeX 清理（提示詞已要求不要用，但以防萬一）
        s = s.Replace("\\Omega", "Ω").Replace("\\times", "×").Replace("\\cdot", "·")
             .Replace("\\mu", "μ").Replace("\\pi", "π").Replace("\\approx", "≈")
             .Replace("\\leq", "≤").Replace("\\geq", "≥")
             .Replace("\\le", "≤").Replace("\\ge", "≥").Replace("\\rightarrow", "→");
        s = Regex.Replace(s, @"\\frac\{([^{}]*)\}\{([^{}]*)\}", "($1)/($2)");
        s = s.Replace("$", "");

        var lines = s.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            Match h = Regex.Match(line, @"^\s*#{1,6}\s*(.+)$");
            if (h.Success)
            {
                lines[i] = "<size=115%>" + h.Groups[1].Value.Trim() + "</size>";
                continue;
            }
            if (Regex.IsMatch(line, @"^\s*(-{3,}|\*{3,})\s*$")) { lines[i] = ""; continue; }
            lines[i] = Regex.Replace(line, @"^(\s*)[\*\-]\s+", "$1• ");
        }
        s = string.Join("\n", lines);
        s = Regex.Replace(s, @"\n[ \t]*(\n[ \t]*)+", "\n\n"); // 多個空行合併成一個

        s = Regex.Replace(s, @"\*\*(.+?)\*\*", "$1");
        s = Regex.Replace(s, @"__(.+?)__", "$1");
        s = Regex.Replace(s, @"`([^`]+)`", "$1");
        return s;
    }
}
