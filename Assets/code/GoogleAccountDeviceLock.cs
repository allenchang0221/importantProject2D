using System;
using System.Collections;
using System.Globalization;
#if UNITY_EDITOR || UNITY_STANDALONE
using System.IO;
using System.Net;
#endif
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Firebase lease stored alongside the existing leaderboard player row, so no new database rules are required.
/// </summary>
public static class GoogleAccountDeviceLock
{
    public const long LeaseDurationMilliseconds = 90000L;
    public const float RenewalIntervalSeconds = 20f;
    const int RequestTimeoutSeconds = 12;
    const int SyncReleaseTimeoutMs = 1500;
    const long TicksToUnixMsOffset = 62135596800000L;
    const long MaxReasonableUnixMs = 10000000000000L;
    const string DeviceIdPrefsKey = "google_auth_device_lock_device_v1";
    const string LeaseFieldName = "deviceLock";
    const string LockOnlyFieldName = "accountLockOnly";

    [Serializable]
    sealed class Lease
    {
        public string deviceId;
        public string sessionId;
        public long expiresUtcMs;
    }

    public sealed class Result
    {
        public bool success;
        public bool lockLost;
        public string error;
        public long expiresUtcMs;
        public long leaseRemainingMs;
    }

    sealed class Snapshot
    {
        public bool success;
        public string error;
        public string etag;
        public long nowUtcMs;
        public JObject playerEntry;
        public Lease lease;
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

    public static IEnumerator Acquire(string googleSub, string deviceId, string sessionId, Action<Result> onComplete)
    {
        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out string configError);
        if (string.IsNullOrEmpty(url))
        {
            onComplete?.Invoke(Failure(configError));
            yield break;
        }

        for (int attempt = 0; attempt < 4; attempt++)
        {
            Snapshot snapshot = null;
            yield return Read(url, value => snapshot = value);
            if (snapshot == null || !snapshot.success)
            {
                onComplete?.Invoke(Failure(snapshot != null ? snapshot.error : "無法確認此帳號的裝置登入狀態。"));
                yield break;
            }

            long now = snapshot.nowUtcMs;
            if (snapshot.lease != null && snapshot.lease.expiresUtcMs > now &&
                !string.Equals(snapshot.lease.deviceId, deviceId, StringComparison.Ordinal))
            {
                onComplete?.Invoke(Failure("此 Google 帳號目前已在其他裝置登入，請先在該裝置登出後再試。"));
                yield break;
            }

            Lease next = new Lease
            {
                deviceId = deviceId,
                sessionId = sessionId,
                expiresUtcMs = now + LeaseDurationMilliseconds
            };
            JObject row = snapshot.playerEntry != null
                ? NormalizeRowTimestamps((JObject)snapshot.playerEntry.DeepClone())
                : CreateLockOnlyPlayerRow(playerId, now);
            row[LeaseFieldName] = JObject.FromObject(next);
            long statusCode = 0;
            string error = null;
            yield return ConditionalWrite(url, snapshot.etag, row.ToString(Formatting.None), false,
                (code, message) => { statusCode = code; error = message; });

            if (statusCode >= 200 && statusCode < 300)
            {
                onComplete?.Invoke(new Result
                {
                    success = true,
                    expiresUtcMs = next.expiresUtcMs,
                    leaseRemainingMs = LeaseDurationMilliseconds
                });
                yield break;
            }
            if (statusCode == 412) continue;
            onComplete?.Invoke(Failure(error ?? "無法建立帳號裝置登入鎖，請確認網路與 Firebase 權限。"));
            yield break;
        }

        onComplete?.Invoke(Failure("此帳號的裝置登入狀態剛有變更，請稍後再試。"));
    }

    public static IEnumerator Renew(string googleSub, string deviceId, string sessionId, Action<Result> onComplete)
    {
        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out string configError);
        if (string.IsNullOrEmpty(url))
        {
            onComplete?.Invoke(Failure(configError));
            yield break;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Snapshot snapshot = null;
            yield return Read(url, value => snapshot = value);
            if (snapshot == null || !snapshot.success)
            {
                onComplete?.Invoke(Failure(snapshot != null ? snapshot.error : "無法更新帳號裝置登入鎖。"));
                yield break;
            }

            if (snapshot.lease == null ||
                !string.Equals(snapshot.lease.deviceId, deviceId, StringComparison.Ordinal) ||
                !string.Equals(snapshot.lease.sessionId, sessionId, StringComparison.Ordinal))
            {
                onComplete?.Invoke(new Result
                {
                    success = false,
                    lockLost = true,
                    error = "此帳號的裝置登入權已轉移至其他裝置或已解除。"
                });
                yield break;
            }

            Lease next = new Lease
            {
                deviceId = deviceId,
                sessionId = sessionId,
                expiresUtcMs = snapshot.nowUtcMs + LeaseDurationMilliseconds
            };
            JObject row = NormalizeRowTimestamps((JObject)snapshot.playerEntry.DeepClone());
            row[LeaseFieldName] = JObject.FromObject(next);
            long statusCode = 0;
            string error = null;
            yield return ConditionalWrite(url, snapshot.etag, row.ToString(Formatting.None), false,
                (code, message) => { statusCode = code; error = message; });

            if (statusCode >= 200 && statusCode < 300)
            {
                onComplete?.Invoke(new Result
                {
                    success = true,
                    expiresUtcMs = next.expiresUtcMs,
                    leaseRemainingMs = LeaseDurationMilliseconds
                });
                yield break;
            }
            if (statusCode == 412) continue;
            onComplete?.Invoke(Failure(error ?? "無法更新帳號裝置登入鎖。"));
            yield break;
        }

        onComplete?.Invoke(Failure("帳號裝置登入鎖更新時發生衝突。"));
    }

    public static IEnumerator Release(string googleSub, string deviceId, string sessionId, Action<Result> onComplete)
    {
        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out string configError);
        if (string.IsNullOrEmpty(url))
        {
            onComplete?.Invoke(Failure(configError));
            yield break;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Snapshot snapshot = null;
            yield return Read(url, value => snapshot = value);
            if (snapshot == null || !snapshot.success)
            {
                onComplete?.Invoke(Failure(snapshot != null ? snapshot.error : "無法解除帳號裝置登入鎖。"));
                yield break;
            }

            if (snapshot.lease == null ||
                !string.Equals(snapshot.lease.deviceId, deviceId, StringComparison.Ordinal) ||
                !string.Equals(snapshot.lease.sessionId, sessionId, StringComparison.Ordinal))
            {
                onComplete?.Invoke(new Result { success = true });
                yield break;
            }

            bool deletePlaceholder = snapshot.playerEntry[LockOnlyFieldName]?.Value<bool>() == true;
            JObject row = NormalizeRowTimestamps((JObject)snapshot.playerEntry.DeepClone());
            row.Remove(LeaseFieldName);
            long statusCode = 0;
            string error = null;
            yield return ConditionalWrite(url, snapshot.etag,
                deletePlaceholder ? null : row.ToString(Formatting.None), deletePlaceholder,
                (code, message) => { statusCode = code; error = message; });
            if (statusCode >= 200 && statusCode < 300)
            {
                onComplete?.Invoke(new Result { success = true });
                yield break;
            }
            if (statusCode == 412) continue;
            onComplete?.Invoke(Failure(error ?? "無法解除帳號裝置登入鎖。"));
            yield break;
        }

        onComplete?.Invoke(Failure("帳號裝置登入鎖已由另一個工作階段更新。"));
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    /// <summary>
    /// 供 Unity Editor 停止播放或桌面版強制結束時做短逾時同步釋放，避免其他裝置多等 90 秒。
    /// </summary>
    public static void ReleaseSyncBestEffort(string googleSub, string deviceId, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(googleSub) || string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(sessionId))
            return;

        string playerId = LeaderboardManager.BuildGooglePlayerId(googleSub);
        string url = BuildUrl(playerId, out _);
        if (string.IsNullOrEmpty(url)) return;

        try
        {
            string etag;
            string body;
            var getReq = (HttpWebRequest)WebRequest.Create(url);
            getReq.Method = "GET";
            getReq.Timeout = SyncReleaseTimeoutMs;
            getReq.ReadWriteTimeout = SyncReleaseTimeoutMs;
            getReq.Headers.Add("X-Firebase-ETag", "true");
            using (var res = (HttpWebResponse)getReq.GetResponse())
            {
                etag = res.Headers["ETag"];
                using (var reader = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                    body = reader.ReadToEnd();
            }

            if (string.IsNullOrWhiteSpace(etag) || string.IsNullOrWhiteSpace(body) ||
                string.Equals(body.Trim(), "null", StringComparison.OrdinalIgnoreCase))
                return;

            JObject row = JObject.Parse(body);
            JToken leaseToken = row[LeaseFieldName];
            if (leaseToken == null || leaseToken.Type == JTokenType.Null) return;
            Lease lease = leaseToken.ToObject<Lease>();
            if (lease == null ||
                !string.Equals(lease.deviceId, deviceId, StringComparison.Ordinal) ||
                !string.Equals(lease.sessionId, sessionId, StringComparison.Ordinal))
                return;

            bool deletePlaceholder = row[LockOnlyFieldName]?.Value<bool>() == true;
            var writeReq = (HttpWebRequest)WebRequest.Create(url);
            writeReq.Method = deletePlaceholder ? "DELETE" : "PUT";
            writeReq.Timeout = SyncReleaseTimeoutMs;
            writeReq.ReadWriteTimeout = SyncReleaseTimeoutMs;
            writeReq.Headers.Add("If-Match", etag);
            if (!deletePlaceholder)
            {
                row = NormalizeRowTimestamps(row);
                row.Remove(LeaseFieldName);
                byte[] payload = Encoding.UTF8.GetBytes(row.ToString(Formatting.None));
                writeReq.ContentType = "application/json; charset=UTF-8";
                writeReq.ContentLength = payload.Length;
                using (Stream stream = writeReq.GetRequestStream())
                    stream.Write(payload, 0, payload.Length);
            }
            using (writeReq.GetResponse()) { }
        }
        catch
        {
            // 最佳努力釋放失敗時由 90 秒租約自動到期接手。
        }
    }
#endif

    static IEnumerator Read(string url, Action<Snapshot> onComplete)
    {
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = RequestTimeoutSeconds;
            req.SetRequestHeader("X-Firebase-ETag", "true");
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                onComplete?.Invoke(new Snapshot { success = false, error = FormatError("讀取帳號裝置登入狀態失敗", req) });
                yield break;
            }

            string etag = req.GetResponseHeader("ETag");
            if (string.IsNullOrWhiteSpace(etag))
            {
                onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 未提供條件式寫入所需的 ETag，無法安全確認裝置登入狀態。" });
                yield break;
            }

            long nowUtcMs = ResolveNowUtcMs(req.GetResponseHeader("Date"));
            JObject row = null;
            Lease lease = null;
            string body = req.downloadHandler != null ? req.downloadHandler.text : "";
            if (!string.IsNullOrWhiteSpace(body) && !string.Equals(body.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            {
                bool hasLeaseToken = false;
                try
                {
                    row = JObject.Parse(body);
                    JToken leaseToken = row[LeaseFieldName];
                    hasLeaseToken = leaseToken != null && leaseToken.Type != JTokenType.Null;
                    if (hasLeaseToken)
                        lease = leaseToken.ToObject<Lease>();
                }
                catch (Exception)
                {
                    onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 中的排行榜帳號資料格式無效。" });
                    yield break;
                }
                if (row == null || string.IsNullOrWhiteSpace(row["playerId"]?.ToString()) ||
                    string.IsNullOrWhiteSpace(row["nickname"]?.ToString()) || row["correctCount"] == null ||
                    row["answeredCount"] == null || row["updatedUtcMs"] == null)
                {
                    onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 中的排行榜帳號資料不完整，無法安全建立裝置登入鎖。" });
                    yield break;
                }
                if (hasLeaseToken && lease == null)
                {
                    onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 中的帳號裝置登入資料格式無效。" });
                    yield break;
                }
                if (lease != null)
                {
                    lease.expiresUtcMs = NormalizeTimestampMs(lease.expiresUtcMs);
                    if (string.IsNullOrWhiteSpace(lease.deviceId) ||
                        string.IsNullOrWhiteSpace(lease.sessionId) || lease.expiresUtcMs <= 0)
                    {
                        onComplete?.Invoke(new Snapshot { success = false, error = "Firebase 中的帳號裝置登入資料不完整。" });
                        yield break;
                    }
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
                onComplete?.Invoke(req.responseCode, FormatError(delete ? "解除帳號裝置登入鎖失敗" : "建立帳號裝置登入鎖失敗", req));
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
            ["nickname"] = "登入中",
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
        // 相容舊版以 DateTime.UtcNow.Ticks / TicksPerMillisecond 寫入的時間戳，避免換算成 2000 年後永久鎖定。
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
            error = "尚未設定 Firebase Realtime Database，無法確認同一帳號是否已在其他裝置登入。";
            if (!string.IsNullOrWhiteSpace(reason)) error += " " + reason;
            return null;
        }
        if (string.IsNullOrWhiteSpace(playerId))
        {
            error = "缺少 Google 帳號識別碼，無法建立裝置登入鎖。";
            return null;
        }
        return config.BuildPlayerUrl(playerId);
    }

    static Result Failure(string error) => new Result { success = false, error = error };

    static string FormatError(string prefix, UnityWebRequest req)
    {
        string suffix = req.responseCode == 401 || req.responseCode == 403
            ? "Firebase 權限不足，請確認排行榜玩家資料路徑的讀寫安全性規則。"
            : req.responseCode == 404
                ? "找不到 Firebase Realtime Database，請確認資料庫網址。"
                : !string.IsNullOrWhiteSpace(req.error) ? req.error : "HTTP " + req.responseCode;
        return prefix + "。" + suffix;
    }
}
