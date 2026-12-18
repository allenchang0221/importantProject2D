using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Google Drive v3 appDataFolder 存取用戶端（免自建伺服器）。
/// 每個 Google 帳號只會存取自己隱藏的 appDataFolder 內的遊戲存檔，不會動到使用者其他雲端硬碟檔案。
/// 支援多裝置同步所需的檔案版本中繼資料、重複檔案合併清理與修訂版本檢索。
/// </summary>
public static class GoogleDriveAppDataClient
{
    public const string SaveFileName = "blade_of_quiz_save_v1.json";
    const string FilesApiBase = "https://www.googleapis.com/drive/v3/files";
    const string UploadApiBase = "https://www.googleapis.com/upload/drive/v3/files";
    const string MetaFields = "id,name,version,headRevisionId,createdTime,modifiedTime";
    const int TimeoutSeconds = 15;

    public sealed class DriveFileMeta
    {
        public string id;
        public long version;
        public string headRevisionId;
        public string createdTime;
        public string modifiedTime;
    }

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
        DriveResult<List<DriveFileMeta>> listRes = null;
        yield return FindSaveFiles(accessToken, r => listRes = r);
        var res = new DriveResult<string>
        {
            ok = listRes != null && listRes.ok,
            unauthorized = listRes != null && listRes.unauthorized,
            insufficientScope = listRes != null && listRes.insufficientScope,
            statusCode = listRes != null ? listRes.statusCode : 0,
            error = listRes != null ? listRes.error : "查詢雲端存檔失敗。",
            value = listRes != null && listRes.ok && listRes.value != null && listRes.value.Count > 0
                ? listRes.value[0].id
                : null
        };
        onComplete?.Invoke(res);
    }

    /// <summary>
    /// 查詢 appDataFolder 內所有同名的存檔檔案，依建立時間與 ID 決定唯一主檔順序（所有裝置一致）。
    /// </summary>
    public static IEnumerator FindSaveFiles(string accessToken, Action<DriveResult<List<DriveFileMeta>>> onComplete)
    {
        string query = Uri.EscapeDataString($"name='{SaveFileName}' and trashed=false");
        string fields = Uri.EscapeDataString($"files({MetaFields})");
        string url = $"{FilesApiBase}?spaces=appDataFolder&q={query}&fields={fields}&orderBy=createdTime+asc&pageSize=20";

        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<List<DriveFileMeta>> { statusCode = req.responseCode };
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
                var list = new List<DriveFileMeta>();
                JObject json = JObject.Parse(req.downloadHandler.text);
                JArray files = json["files"] as JArray;
                if (files != null)
                {
                    foreach (JToken token in files)
                    {
                        DriveFileMeta meta = ParseFileMeta(token as JObject, null);
                        if (meta != null && !string.IsNullOrWhiteSpace(meta.id))
                            list.Add(meta);
                    }
                }
                // 固定排序（建立時間最舊優先，其次以 fileId 字典序），確保多裝置同時建檔時選出同一主檔。
                list.Sort((a, b) =>
                {
                    int cmp = string.CompareOrdinal(a.createdTime ?? "", b.createdTime ?? "");
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.id ?? "", b.id ?? "");
                });
                res.ok = true;
                res.value = list;
            }
            catch (Exception ex)
            {
                res.error = "解析雲端存檔清單失敗：" + ex.Message;
            }
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator GetFileMetadata(string accessToken, string fileId, Action<DriveResult<DriveFileMeta>> onComplete)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            onComplete?.Invoke(new DriveResult<DriveFileMeta> { ok = true, value = null });
            yield break;
        }

        string fields = Uri.EscapeDataString(MetaFields);
        string url = $"{FilesApiBase}/{Uri.EscapeDataString(fileId)}?fields={fields}";
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<DriveFileMeta> { statusCode = req.responseCode };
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
                res.error = FormatError("讀取雲端存檔資訊失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            try
            {
                res.value = ParseFileMeta(JObject.Parse(req.downloadHandler.text), fileId);
                res.ok = true;
            }
            catch (Exception ex)
            {
                res.error = "解析雲端存檔資訊失敗：" + ex.Message;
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
        DriveResult<DriveFileMeta> metaRes = null;
        yield return UploadSaveWithMeta(accessToken, existingFileId, jsonContent, r => metaRes = r);
        onComplete?.Invoke(new DriveResult<string>
        {
            ok = metaRes != null && metaRes.ok,
            unauthorized = metaRes != null && metaRes.unauthorized,
            insufficientScope = metaRes != null && metaRes.insufficientScope,
            statusCode = metaRes != null ? metaRes.statusCode : 0,
            error = metaRes != null ? metaRes.error : "更新雲端存檔失敗。",
            value = metaRes != null && metaRes.value != null ? metaRes.value.id : existingFileId
        });
    }

    public static IEnumerator UploadSaveWithMeta(string accessToken, string existingFileId, string jsonContent,
        Action<DriveResult<DriveFileMeta>> onComplete)
    {
        if (string.IsNullOrWhiteSpace(existingFileId))
        {
            yield return CreateSaveFile(accessToken, jsonContent, onComplete);
            yield break;
        }

        string fields = Uri.EscapeDataString(MetaFields);
        string url = $"{UploadApiBase}/{Uri.EscapeDataString(existingFileId)}?uploadType=media&fields={fields}";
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

            var res = new DriveResult<DriveFileMeta> { statusCode = req.responseCode };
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
            res.value = ParseFileMetaFromText(req.downloadHandler.text, existingFileId);
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator DeleteFile(string accessToken, string fileId, Action<DriveResult<bool>> onComplete)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            onComplete?.Invoke(new DriveResult<bool> { ok = true, value = true });
            yield break;
        }

        string url = $"{FilesApiBase}/{Uri.EscapeDataString(fileId)}";
        using (var req = UnityWebRequest.Delete(url))
        {
            req.timeout = TimeoutSeconds;
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<bool> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.responseCode == 404 || req.result == UnityWebRequest.Result.Success)
            {
                res.ok = true;
                res.value = true;
                onComplete?.Invoke(res);
                yield break;
            }

            res.error = FormatError("清理重複雲端存檔失敗", req, out res.insufficientScope);
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator ListRecentRevisionIds(string accessToken, string fileId, Action<DriveResult<List<string>>> onComplete)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            onComplete?.Invoke(new DriveResult<List<string>> { ok = true, value = new List<string>() });
            yield break;
        }

        string url = $"{FilesApiBase}/{Uri.EscapeDataString(fileId)}/revisions?fields=revisions(id)&pageSize=20";
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            var res = new DriveResult<List<string>> { statusCode = req.responseCode };
            if (req.responseCode == 401)
            {
                res.unauthorized = true;
                res.error = "存取權杖已過期。";
                onComplete?.Invoke(res);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                res.error = FormatError("讀取修訂清單失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            try
            {
                var ids = new List<string>();
                JObject json = JObject.Parse(req.downloadHandler.text);
                JArray revs = json["revisions"] as JArray;
                if (revs != null)
                {
                    foreach (JToken t in revs)
                    {
                        string id = t?["id"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(id)) ids.Add(id);
                    }
                }
                res.ok = true;
                res.value = ids;
            }
            catch (Exception ex)
            {
                res.error = "解析修訂清單失敗：" + ex.Message;
            }
            onComplete?.Invoke(res);
        }
    }

    public static IEnumerator DownloadRevision(string accessToken, string fileId, string revisionId, Action<DriveResult<string>> onComplete)
    {
        string url = $"{FilesApiBase}/{Uri.EscapeDataString(fileId)}/revisions/{Uri.EscapeDataString(revisionId)}?alt=media";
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
                res.error = FormatError("下載修訂版本失敗", req, out res.insufficientScope);
                onComplete?.Invoke(res);
                yield break;
            }

            res.ok = true;
            res.value = req.downloadHandler.text;
            onComplete?.Invoke(res);
        }
    }

    static IEnumerator CreateSaveFile(string accessToken, string jsonContent, Action<DriveResult<DriveFileMeta>> onComplete)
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
        string fields = Uri.EscapeDataString(MetaFields);
        string url = $"{UploadApiBase}?uploadType=multipart&fields={fields}";

        using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.timeout = TimeoutSeconds;
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            req.SetRequestHeader("Content-Type", "multipart/related; boundary=" + boundary);
            yield return req.SendWebRequest();

            var res = new DriveResult<DriveFileMeta> { statusCode = req.responseCode };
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
            res.value = ParseFileMetaFromText(req.downloadHandler.text, null);
            onComplete?.Invoke(res);
        }
    }

    static DriveFileMeta ParseFileMetaFromText(string responseText, string fallbackId)
    {
        try
        {
            return ParseFileMeta(JObject.Parse(responseText), fallbackId);
        }
        catch
        {
            return new DriveFileMeta { id = fallbackId };
        }
    }

    static DriveFileMeta ParseFileMeta(JObject obj, string fallbackId)
    {
        if (obj == null) return new DriveFileMeta { id = fallbackId };
        string id = obj["id"]?.ToString();
        long version = 0;
        JToken verToken = obj["version"];
        if (verToken != null)
            long.TryParse(verToken.ToString(), out version);
        return new DriveFileMeta
        {
            id = string.IsNullOrWhiteSpace(id) ? fallbackId : id,
            version = version,
            headRevisionId = obj["headRevisionId"]?.ToString() ?? "",
            createdTime = obj["createdTime"]?.ToString() ?? "",
            modifiedTime = obj["modifiedTime"]?.ToString() ?? ""
        };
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
