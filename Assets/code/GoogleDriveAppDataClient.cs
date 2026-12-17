using System;
using System.Collections;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Google Drive v3 appDataFolder 存取用戶端（免自建伺服器）。
/// 每個 Google 帳號只會存取自己隱藏的 appDataFolder 內的遊戲存檔，不會動到使用者其他雲端硬碟檔案。
/// </summary>
public static class GoogleDriveAppDataClient
{
    public const string SaveFileName = "blade_of_quiz_save_v1.json";
    const string FilesApiBase = "https://www.googleapis.com/drive/v3/files";
    const string UploadApiBase = "https://www.googleapis.com/upload/drive/v3/files";
    const int TimeoutSeconds = 15;

    public sealed class DriveResult<T>
    {
        public bool ok;
        public bool unauthorized;
        public bool insufficientScope;
        public long statusCode;
        public string error;
        public T value;
    }

    public static IEnumerator FindSaveFile(string accessToken, Action<DriveResult<string>> onComplete)
    {
        string query = Uri.EscapeDataString($"name='{SaveFileName}' and trashed=false");
        string url = $"{FilesApiBase}?spaces=appDataFolder&q={query}&fields=files(id,name,modifiedTime)&orderBy=modifiedTime+desc&pageSize=5";

        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<string> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                res.error = FormatError("查詢雲端存檔失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            try
            {
                JObject json = JObject.Parse(req.downloadHandler.text);
                JArray files = json["files"] as JArray;
                string fileId = files != null && files.Count > 0 ? files[0]?["id"]?.ToString() : null;
                res.ok = true;
                res.value = string.IsNullOrWhiteSpace(fileId) ? null : fileId;
            }
            catch (Exception ex)
            {
                res.error = "解析雲端存檔清單失敗：" + ex.Message;
            }
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator DownloadSave(string accessToken, string fileId, Action<DriveResult<string>> onComplete)
    {
        string url = $"{FilesApiBase}/{Uri.EscapeDataString(fileId)}?alt=media";
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<string> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.responseCode == 404)
            {
                res.ok = true;
                res.value = null;
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                res.error = FormatError("下載雲端存檔失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            res.ok = true;
            res.value = req.downloadHandler.text;
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator UploadSave(string accessToken, string existingFileId, string jsonContent, Action<DriveResult<string>> onComplete)
    {
        if (string.IsNullOrWhiteSpace(existingFileId))
        {
            yield return CreateSaveFile(accessToken, jsonContent, onComplete);
            yield break;
        }

        string url = $"{UploadApiBase}/{Uri.EscapeDataString(existingFileId)}?uploadType=media&fields=id";
        byte[] body = Encoding.UTF8.GetBytes(jsonContent ?? "{}");
        using (var req = new UnityWebRequest(url, "PATCH"))
        {
            req.timeout = TimeoutSeconds;
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            req.SetRequestHeader("Content-Type", "application/json; charset=UTF-8");
            yield return req.SendWebRequest();

            if (req.responseCode == 404)
            {
                // 檔案可能被使用者清除，自動改為新建檔案
                yield return CreateSaveFile(accessToken, jsonContent, onComplete);
                yield break;
            }

            var res = new DriveResult<string> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                res.error = FormatError("更新雲端存檔失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            res.ok = true;
            res.value = ParseFileId(req.downloadHandler.text, existingFileId);
            onComplete?.Invoke(res);
        }
    }

    static IEnumerator CreateSaveFile(string accessToken, string jsonContent, Action<DriveResult<string>> onComplete)
    {
        string boundary = "bladeofquiz_" + Guid.NewGuid().ToString("N");
        string metadata = "{\"name\":\"" + SaveFileName + "\",\"parents\":[\"appDataFolder\"]}";
        var sb = new StringBuilder();
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Type: application/json; charset=UTF-8\r\n\r\n");
        sb.Append(metadata).Append("\r\n");
        sb.Append("--").Append(boundary).Append("\r\n");
        sb.Append("Content-Type: application/json; charset=UTF-8\r\n\r\n");
        sb.Append(jsonContent ?? "{}").Append("\r\n");
        sb.Append("--").Append(boundary).Append("--\r\n");

        byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
        string url = $"{UploadApiBase}?uploadType=multipart&fields=id";

        using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.timeout = TimeoutSeconds;
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            req.SetRequestHeader("Content-Type", "multipart/related; boundary=" + boundary);
            yield return req.SendWebRequest();

            var res = new DriveResult<string> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                res.error = FormatError("建立雲端存檔失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            res.ok = true;
            res.value = ParseFileId(req.downloadHandler.text, null);
            onComplete?.Invoke(res);
        }
    }

    static string ParseFileId(string responseText, string fallback)
    {
        try
        {
            JObject json = JObject.Parse(responseText);
            string id = json["id"]?.ToString();
            return string.IsNullOrWhiteSpace(id) ? fallback : id;
        }
        catch
        {
            return fallback;
        }
    }

    static string FormatError(string prefix, UnityWebRequest req, out bool insufficientScope)
    {
        insufficientScope = false;
        string detail = "";
        try
        {
            string body = req.downloadHandler?.text;
            if (!string.IsNullOrWhiteSpace(body))
            {
                JObject json = JObject.Parse(body);
                detail = json["error"]?["message"]?.ToString() ?? "";
                insufficientScope = req.responseCode == 403 &&
                    (body.Contains("ACCESS_TOKEN_SCOPE_INSUFFICIENT") ||
                     detail.IndexOf("insufficient authentication scopes", StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }
        catch { }

        if (insufficientScope) return "尚未授權 Google 雲端存檔，請重新登入。";

        if (!string.IsNullOrWhiteSpace(detail))
            return $"{prefix}（HTTP {req.responseCode}）：{detail}";
        return $"{prefix}：{req.error}";
    }
}
