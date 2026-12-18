using System;
using System.Collections;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 多裝置雲端存檔寫入協調鎖（非登入獨佔鎖）。
/// - 同一 Google 帳號可同時在任意多台裝置登入與遊玩。
/// - 僅在進行 Google Drive「讀取 → 三方合併 → 寫回」的 1~2 秒期間短暫取得寫入互斥權（TTL 15 秒），
///   防止兩台裝置同時 PATCH 覆蓋彼此變更；若 Firebase 未設定或暫時離線則安全退回 Drive 版本驗證。
/// </summary>
public static class GoogleAccountDeviceLock
{
    public const long WriteLockDurationMilliseconds = 15000L;
    const int RequestTimeoutSeconds = 8;
    const int MaxAcquireAttempts = 12;
    const float BusyRetryDelaySeconds = 0.35f;
    const long TicksToUnixMsOffset = 62135596800000L;
    const long MaxReasonableUnixMs = 10000000000000L;
    const string DeviceIdPrefsKey = "google_auth_device_lock_device_v1";
    const string WriteLockFieldName = "syncWriteLock";
    const string LegacyLeaseFieldName = "deviceLock";
    const string LockOnlyFieldName = "accountLockOnly";

    [Serializable]
    sealed class WriteLease
    {
        public string deviceId;
        public string token;
        public long expiresUtcMs;
    }

    public sealed class WriteLockResult
    {
        public bool acquired;
        public bool busy;
        public bool unavailable;
        public string token;
        public string error;
    }

    sealed class Snapshot
    {
        public bool success;
        public string error;
        public string etag;
        public long nowUtcMs;
        public JObject playerEntry;
        public WriteLease lease;
    }

    public static long UtcNowMilliseconds() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string GetOrCreateDeviceId()
    {
        string id = PlayerPrefs.GetString(DeviceIdPrefsKey, "");
        if (!string.IsNullOrWhiteSpace(id)) return id;
        id = Guid.NewGuid().ToString("N");
        PlayerPrefs.SetString(DeviceIdPrefsKey, id);
        PlayerPrefs.Save();
        return id;
    }

    /// <summary>
    /// 取得短暫的雲端同步寫入互斥鎖（僅用於序列化 Drive 合併寫入，不限制多裝置同時登入）。
    /// </summary>
    public static IEnumerator AcquireSyncWriteLock(string googleSub, string deviceId, Action<WriteLockResult> onComplete)
    {
        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out string configError);
        if (string.IsNullOrEmpty(url))
        {
            onComplete?.Invoke(new WriteLockResult { acquired = false, unavailable = true, error = configError });
            yield break;
        }

        string token = Guid.NewGuid().ToString("N");

        for (int attempt = 0; attempt < MaxAcquireAttempts; attempt++)
        {
            Snapshot snapshot = null;
            yield return Read(url, value => snapshot = value);
            if (snapshot == null || !snapshot.success)
            {
                onComplete?.Invoke(new WriteLockResult
                {
                    acquired = false,
                    unavailable = true,
                    error = snapshot != null ? snapshot.error : "無法連線至同步協調服務。"
                });
                yield break;
            }

            long now = snapshot.nowUtcMs;
            if (snapshot.lease != null && snapshot.lease.expiresUtcMs > now &&
                !string.Equals(snapshot.lease.token, token, StringComparison.Ordinal))
            {
                // 另一台裝置正在寫入 Drive，短暫等待後重試即可無衝突輪流合併。
                if (attempt + 1 < MaxAcquireAttempts)
                {
                    yield return new WaitForSecondsRealtime(BusyRetryDelaySeconds);
                    continue;
                }
                onComplete?.Invoke(new WriteLockResult
                {
                    acquired = false,
                    busy = true,
                    error = "其他裝置正在同步存檔，請稍候自動重試。"
                });
                yield break;
            }

            var next = new WriteLease
            {
                deviceId = deviceId ?? "",
                token = token,
                expiresUtcMs = now + WriteLockDurationMilliseconds
            };
            JObject row = snapshot.playerEntry != null
                ? NormalizeRowTimestamps((JObject)snapshot.playerEntry.DeepClone())
                : CreateLockOnlyPlayerRow(playerId, now);
            row.Remove(LegacyLeaseFieldName);
            row[WriteLockFieldName] = JObject.FromObject(next);

            long statusCode = 0;
            string error = null;
            yield return ConditionalWrite(url, snapshot.etag, row.ToString(Formatting.None), false,
                (code, message) => { statusCode = code; error = message; });

            if (statusCode >= 200 && statusCode < 300)
            {
                onComplete?.Invoke(new WriteLockResult { acquired = true, token = token });
                yield break;
            }
            if (statusCode == 412)
            {
                yield return new WaitForSecondsRealtime(0.15f);
                continue;
            }

            onComplete?.Invoke(new WriteLockResult
            {
                acquired = false,
                unavailable = true,
                error = error ?? "同步寫入鎖暫時不可用。"
            });
            yield break;
        }

        onComplete?.Invoke(new WriteLockResult
        {
            acquired = false,
            busy = true,
            error = "其他裝置正在同步存檔，將於稍後重試。"
        });
    }

    public static IEnumerator ReleaseSyncWriteLock(string googleSub, string token)
    {
        if (string.IsNullOrWhiteSpace(googleSub) || string.IsNullOrWhiteSpace(token)) yield break;
        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out _);
        if (string.IsNullOrEmpty(url)) yield break;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Snapshot snapshot = null;
            yield return Read(url, value => snapshot = value);
            if (snapshot == null || !snapshot.success || snapshot.playerEntry == null) yield break;
            if (snapshot.lease == null || !string.Equals(snapshot.lease.token, token, StringComparison.Ordinal))
                yield break;

            bool deletePlaceholder = snapshot.playerEntry[LockOnlyFieldName]?.Value<bool>() == true;
            JObject row = NormalizeRowTimestamps((JObject)snapshot.playerEntry.DeepClone());
            row.Remove(WriteLockFieldName);
            row.Remove(LegacyLeaseFieldName);

            long statusCode = 0;
            yield return ConditionalWrite(url, snapshot.etag,
                deletePlaceholder ? null : row.ToString(Formatting.None), deletePlaceholder,
                (code, _) => statusCode = code);

            if (statusCode >= 200 && statusCode < 300) yield break;
            if (statusCode == 412) continue;
            yield break;
        }
    }

    static IEnumerator Read(string url, Action<Snapshot> onComplete)
    {
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = RequestTimeoutSeconds;
            req.SetRequestHeader("X-Firebase-ETag", "true");
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                onComplete?.Invoke(new Snapshot { success = false, error = FormatError("讀取同步狀態失敗", req) });
                yield break;
            }

            string etag = req.GetResponseHeader("ETag");
            if (string.IsNullOrWhiteSpace(etag))
            {
                onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 未提供 ETag。" });
                yield break;
            }

            long nowUtcMs = ResolveNowUtcMs(req.GetResponseHeader("Date"));
            JObject row = null;
            WriteLease lease = null;
            string body = req.downloadHandler != null ? req.downloadHandler.text : "";
            if (!string.IsNullOrWhiteSpace(body) && !string.Equals(body.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    row = JObject.Parse(body);
                    JToken leaseToken = row[WriteLockFieldName];
                    if (leaseToken != null && leaseToken.Type == JTokenType.Object)
                    {
                        lease = leaseToken.ToObject<WriteLease>();
                        if (lease != null)
                            lease.expiresUtcMs = NormalizeTimestampMs(lease.expiresUtcMs);
                    }
                }
                catch
                {
                    onComplete?.Invoke(new Snapshot { success = false, error = "同步狀態資料格式無效。" });
                    yield break;
                }
            }

            onComplete?.Invoke(new Snapshot
            {
                success = true,
                etag = etag,
                nowUtcMs = nowUtcMs,
                playerEntry = row,
                lease = lease
            });
        }
    }

    static IEnumerator ConditionalWrite(string url, string etag, string body, bool delete,
        Action<long, string> onComplete)
    {
        using (var req = new UnityWebRequest(url, delete ? UnityWebRequest.kHttpVerbDELETE : UnityWebRequest.kHttpVerbPUT))
        {
            req.timeout = RequestTimeoutSeconds;
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("If-Match", string.IsNullOrWhiteSpace(etag) ? "null_etag" : etag);
            if (!delete)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body ?? "null"));
                req.SetRequestHeader("Content-Type", "application/json; charset=UTF-8");
            }
            yield return req.SendWebRequest();

            if (req.responseCode == 412)
            {
                onComplete?.Invoke(412, null);
                yield break;
            }
            if (req.result != UnityWebRequest.Result.Success)
            {
                onComplete?.Invoke(req.responseCode, FormatError("更新同步鎖失敗", req));
                yield break;
            }
            onComplete?.Invoke(req.responseCode, null);
        }
    }

    static JObject CreateLockOnlyPlayerRow(string playerId, long now)
    {
        return new JObject
        {
            ["playerId"] = playerId,
            ["nickname"] = "同步中",
            ["correctCount"] = 0,
            ["answeredCount"] = 0,
            ["updatedUtcMs"] = now,
            [LockOnlyFieldName] = true
        };
    }

    static JObject NormalizeRowTimestamps(JObject row)
    {
        if (row != null && row["updatedUtcMs"] != null &&
            (row["updatedUtcMs"].Type == JTokenType.Integer || row["updatedUtcMs"].Type == JTokenType.Float))
        {
            long updated = row["updatedUtcMs"].Value<long>();
            long normalized = NormalizeTimestampMs(updated);
            if (normalized != updated) row["updatedUtcMs"] = normalized;
        }
        return row;
    }

    static long NormalizeTimestampMs(long value)
    {
        if (value > MaxReasonableUnixMs)
            return value - TicksToUnixMsOffset;
        return value;
    }

    static long ResolveNowUtcMs(string httpDateHeader)
    {
        if (!string.IsNullOrWhiteSpace(httpDateHeader) &&
            DateTimeOffset.TryParse(httpDateHeader, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset serverTime))
        {
            return serverTime.ToUnixTimeMilliseconds();
        }
        return UtcNowMilliseconds();
    }

    static string BuildUrl(string playerId, out string error)
    {
        error = null;
        LeaderboardConfig config = LeaderboardConfig.Load();
        string reason = null;
        if (config == null || !config.IsConfigured(out reason))
        {
            error = reason;
            return null;
        }
        if (string.IsNullOrWhiteSpace(playerId))
        {
            error = "缺少 Google 帳號識別碼。";
            return null;
        }
        return config.BuildPlayerUrl(playerId);
    }

    static string FormatError(string prefix, UnityWebRequest req)
    {
        string suffix = !string.IsNullOrWhiteSpace(req.error) ? req.error : "HTTP " + req.responseCode;
        return prefix + "：" + suffix;
    }
}
