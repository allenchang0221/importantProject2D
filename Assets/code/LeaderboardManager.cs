using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 跨玩家答題排行榜同步管理員（Firebase Realtime Database REST API + 離線／本機多帳號退回模式）。
/// - 每次答題、改名或 Google 雲端存檔還原後，會自動將目前玩家的累計答對題數上傳至 Firebase。
/// - 開啟排行榜時會同步自己最新成績並擷取全體玩家排行；無網路或尚未設定 Firebase 時自動顯示快取與本機帳號排行。
/// </summary>
public sealed class LeaderboardManager : MonoBehaviour
{
    public enum SourceMode
    {
        Idle,
        CloudSynced,
        OfflineFallback,
        LocalOnly
    }

    [Serializable]
    public sealed class LeaderboardEntry
    {
        public string playerId;
        public string nickname;
        public int correctCount;
        public int answeredCount;
        public long updatedUtcMs;

        [JsonIgnore] public bool isLocalPlayer;
        [JsonIgnore] public int rank;
        [JsonIgnore] public int AccuracyPercent =>
            answeredCount <= 0 ? 0 : Mathf.Clamp(Mathf.RoundToInt(correctCount * 100f / answeredCount), 0, 100);
    }

    [Serializable]
    sealed class LocalCacheEnvelope
    {
        public long fetchedUtcMs;
        public List<LeaderboardEntry> entries = new List<LeaderboardEntry>();
    }

    const int RequestTimeoutSeconds = 12;
    const float AutoUploadDebounceSeconds = 1.8f;
    const int MaxDisplayedEntries = 100;
    const string WebCachePrefsKey = "leaderboard_cache_v1";

    static LeaderboardManager instance;
    public static LeaderboardManager Instance => EnsureInstance();

    public static bool IsLoading => instance != null && instance.isFetching;
    public static bool IsUploading => instance != null && instance.isUploading;
    public static SourceMode CurrentSource => instance != null ? instance.sourceMode : SourceMode.Idle;
    public static string LastStatusMessage => instance != null ? instance.statusMessage : "";
    public static string LastErrorMessage => instance != null ? instance.errorMessage : "";
    public static IReadOnlyList<LeaderboardEntry> Entries => instance != null ? instance.entries : Array.Empty<LeaderboardEntry>();
    public static LeaderboardEntry LocalPlayerEntry => instance != null ? instance.localEntry : null;

    public static event Action Updated;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        EnsureInstance();
    }

    public static LeaderboardManager EnsureInstance()
    {
        if (instance != null) return instance;
        var go = new GameObject("[LeaderboardManager]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LeaderboardManager>();
        return instance;
    }

    readonly List<LeaderboardEntry> entries = new List<LeaderboardEntry>();
    LeaderboardEntry localEntry;
    SourceMode sourceMode = SourceMode.Idle;
    string statusMessage = "";
    string errorMessage = "";
    bool isFetching;
    bool isUploading;
    bool hasPendingUpload;
    float nextUploadTime = -1f;
    string lastUploadedSignature = "";
    string lastKnownSignedInSub = "";
    bool cleanedDeviceLocalInCloud;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);

        GoogleAccountManager.EnsureInstance();

        questionHistory.StatsChanged += OnLocalPlayerStatsOrProfileChanged;
        PlayerNickname.Changed += OnNicknameChanged;
        GoogleAccountManager.StateChanged += OnGoogleAccountStateChanged;

        if (GoogleAccountManager.IsSignedIn)
            lastKnownSignedInSub = GoogleAccountManager.CurrentSub;

        RebuildLocalPreview();
        if (CanUploadCurrentPlayer())
            ScheduleUpload(immediate: false);
    }

    void OnDestroy()
    {
        if (instance != this) return;
        questionHistory.StatsChanged -= OnLocalPlayerStatsOrProfileChanged;
        PlayerNickname.Changed -= OnNicknameChanged;
        GoogleAccountManager.StateChanged -= OnGoogleAccountStateChanged;
        instance = null;
    }

    void OnApplicationPause(bool paused)
    {
        if (paused && hasPendingUpload && !isUploading && CanUploadCurrentPlayer())
            StartCoroutine(UploadCurrentPlayerCoroutine(force: false, onComplete: null));
    }

    void Update()
    {
        if (hasPendingUpload && !isUploading && !isFetching &&
            nextUploadTime > 0f && Time.unscaledTime >= nextUploadTime &&
            CanUploadCurrentPlayer())
        {
            nextUploadTime = -1f;
            StartCoroutine(UploadCurrentPlayerCoroutine(force: false, onComplete: null));
        }
    }

    // ───────────── 對外 API ─────────────

    public static void NotifyLocalScoreChanged(bool immediate = false)
    {
        EnsureInstance().ScheduleUpload(immediate);
    }

    public static void RefreshLeaderboard(bool pushLocalFirst = true)
    {
        EnsureInstance().BeginRefresh(pushLocalFirst);
    }

    public static string GetCurrentPlayerId()
    {
        if (GoogleAccountManager.IsSignedIn && !string.IsNullOrWhiteSpace(GoogleAccountManager.CurrentSub))
            return BuildGooglePlayerId(GoogleAccountManager.CurrentSub);
        return GetDeviceLocalPlayerId();
    }

    public static string GetDeviceLocalPlayerId()
    {
        return "local_" + ShortHash(SystemInfo.deviceUniqueIdentifier);
    }

    public static string BuildGooglePlayerId(string googleSub)
    {
        return "g_" + ShortHash((googleSub ?? "").Trim());
    }

    static bool IsGooglePlayerId(string playerId)
    {
        return !string.IsNullOrWhiteSpace(playerId) && playerId.StartsWith("g_", StringComparison.Ordinal);
    }

    static bool IsLocalPlayerId(string playerId)
    {
        return !string.IsNullOrWhiteSpace(playerId) && playerId.StartsWith("local_", StringComparison.Ordinal);
    }

    static bool CanUploadCurrentPlayer()
    {
        return GoogleAccountManager.IsSignedIn &&
               !string.IsNullOrWhiteSpace(GoogleAccountManager.CurrentSub) &&
               !GoogleAccountManager.IsBusy &&
               GoogleAccountManager.CurrentSyncState != GoogleAccountManager.SyncState.Syncing;
    }

    public static LeaderboardEntry BuildCurrentPlayerEntry()
    {
        string nick = PlayerNickname.Current;
        if (string.IsNullOrWhiteSpace(nick))
            nick = PlayerNickname.Normalize(GoogleAccountManager.CurrentGoogleName);
        if (string.IsNullOrWhiteSpace(nick))
            nick = "未命名玩家";

        int correct = Mathf.Max(0, questionHistory.TotalCorrectCount);
        int answered = Mathf.Max(correct, questionHistory.TotalAnsweredCount);

        return new LeaderboardEntry
        {
            playerId = GetCurrentPlayerId(),
            nickname = nick,
            correctCount = correct,
            answeredCount = answered,
            updatedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            isLocalPlayer = true
        };
    }

    // ───────────── 事件回呼 ─────────────

    void OnNicknameChanged(string _)
    {
        OnLocalPlayerStatsOrProfileChanged();
    }

    void OnGoogleAccountStateChanged()
    {
        if (GoogleAccountManager.IsBusy ||
            GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing)
            return;

        if (!GoogleAccountManager.IsSignedIn || string.IsNullOrWhiteSpace(GoogleAccountManager.CurrentSub))
        {
            lastKnownSignedInSub = "";
            lastUploadedSignature = "";
            hasPendingUpload = false;
            nextUploadTime = -1f;
            RebuildLocalPreview();
            return;
        }

        string currentSub = GoogleAccountManager.CurrentSub;
        bool accountChanged = !string.Equals(lastKnownSignedInSub, currentSub, StringComparison.Ordinal);
        if (accountChanged)
        {
            lastKnownSignedInSub = currentSub;
            lastUploadedSignature = "";
        }

        if (accountChanged ||
            hasPendingUpload ||
            GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Synced)
        {
            RebuildLocalPreview();
            ScheduleUpload(immediate: false);
        }
    }

    void OnLocalPlayerStatsOrProfileChanged()
    {
        if (GoogleAccountManager.IsBusy ||
            GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing)
        {
            hasPendingUpload = true;
            nextUploadTime = -1f;
            return;
        }

        RebuildLocalPreview();
        if (CanUploadCurrentPlayer())
            ScheduleUpload(immediate: false);
    }

    void ScheduleUpload(bool immediate)
    {
        if (!GoogleAccountManager.IsSignedIn || string.IsNullOrWhiteSpace(GoogleAccountManager.CurrentSub))
        {
            hasPendingUpload = false;
            nextUploadTime = -1f;
            return;
        }

        hasPendingUpload = true;
        if (GoogleAccountManager.IsBusy ||
            GoogleAccountManager.CurrentSyncState == GoogleAccountManager.SyncState.Syncing)
        {
            nextUploadTime = -1f;
            return;
        }

        nextUploadTime = Time.unscaledTime + (immediate ? 0.2f : AutoUploadDebounceSeconds);
    }

    void BeginRefresh(bool pushLocalFirst)
    {
        if (isFetching) return;
        StartCoroutine(RefreshLeaderboardCoroutine(pushLocalFirst));
    }

    // ───────────── 雲端同步核心 ─────────────

    IEnumerator RefreshLeaderboardCoroutine(bool pushLocalFirst)
    {
        isFetching = true;
        errorMessage = "";
        statusMessage = "正在讀取排行榜資料…";
        NotifyUpdated();

        LeaderboardConfig.InvalidateCache();
        LeaderboardConfig config = LeaderboardConfig.Load();

        if (!config.IsConfigured(out string configReason))
        {
            ApplyFallbackEntries(SourceMode.LocalOnly,
                "本機排行模式（尚未設定 Firebase 資料庫網址）",
                configReason);
            isFetching = false;
            NotifyUpdated();
            yield break;
        }

        string uploadWarning = null;
        if (pushLocalFirst)
        {
            yield return UploadCurrentPlayerCoroutine(force: true, err => uploadWarning = err);
        }

        string url = config.BuildCollectionUrl();
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = RequestTimeoutSeconds;
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = FormatHttpError("讀取雲端排行榜失敗", req);
                ApplyFallbackEntries(SourceMode.OfflineFallback,
                    "離線模式 · 顯示上次快取與本機玩家紀錄",
                    detail);
                isFetching = false;
                NotifyUpdated();
                yield break;
            }

            List<LeaderboardEntry> parsed;
            try
            {
                parsed = ParseFirebaseCollection(req.downloadHandler.text);
            }
            catch (Exception ex)
            {
                ApplyFallbackEntries(SourceMode.OfflineFallback,
                    "解析雲端排行榜資料失敗，暫時顯示快取紀錄",
                    ex.Message);
                isFetching = false;
                NotifyUpdated();
                yield break;
            }

            string deviceLocalId = GetDeviceLocalPlayerId();
            bool hasDeviceLocalInCloud = parsed.Any(e => e != null && string.Equals(e.playerId, deviceLocalId, StringComparison.Ordinal));
            if (hasDeviceLocalInCloud && CanUploadCurrentPlayer())
            {
                yield return DeleteLegacyLocalEntryCoroutine(config);
            }

            // 雲端排行榜只保留已綁定 Google 帳號（g_*）的紀錄，避免舊版未登入裝置產生的 local_* 重複列上榜
            parsed.RemoveAll(e => e == null || IsLocalPlayerId(e.playerId));

            LeaderboardEntry current = BuildCurrentPlayerEntry();
            bool shouldIncludeSelf = CanUploadCurrentPlayer() && ShouldPublishEntry(current);
            if (shouldIncludeSelf)
            {
                LeaderboardEntry existing = parsed.FirstOrDefault(e => e.playerId == current.playerId);
                if (existing == null)
                {
                    parsed.Add(current);
                }
                else
                {
                    // 若本次上傳失敗但本機分數較新，於畫面中優先顯示本機最新分數
                    if (current.correctCount > existing.correctCount ||
                        (current.correctCount == existing.correctCount && current.answeredCount >= existing.answeredCount))
                    {
                        existing.correctCount = current.correctCount;
                        existing.answeredCount = current.answeredCount;
                    }
                    if (!string.IsNullOrWhiteSpace(PlayerNickname.Current))
                        existing.nickname = current.nickname;
                }
            }

            SaveLocalCache(parsed);
            ApplyRankedEntries(parsed, current);

            sourceMode = SourceMode.CloudSynced;
            statusMessage = GoogleAccountManager.IsGuest
                ? $"雲端排行榜已更新 · 共 {entries.Count} 位玩家（訪客模式不上傳成績）"
                : $"雲端排行榜已更新 · 共 {entries.Count} 位玩家";
            errorMessage = string.IsNullOrWhiteSpace(uploadWarning) ? "" : uploadWarning;
            isFetching = false;
            NotifyUpdated();
        }
    }

    IEnumerator UploadCurrentPlayerCoroutine(bool force, Action<string> onComplete)
    {
        if (isUploading)
        {
            onComplete?.Invoke(null);
            yield break;
        }

        if (!CanUploadCurrentPlayer())
        {
            if (!GoogleAccountManager.IsSignedIn || string.IsNullOrWhiteSpace(GoogleAccountManager.CurrentSub))
                hasPendingUpload = false;
            onComplete?.Invoke(null);
            yield break;
        }

        LeaderboardConfig config = LeaderboardConfig.Load();
        if (!config.IsConfigured(out _))
        {
            hasPendingUpload = false;
            onComplete?.Invoke(null);
            yield break;
        }

        LeaderboardEntry current = BuildCurrentPlayerEntry();
        if (!ShouldPublishEntry(current))
        {
            hasPendingUpload = false;
            onComplete?.Invoke(null);
            yield break;
        }

        string signature = $"{current.playerId}|{current.nickname}|{current.correctCount}|{current.answeredCount}";
        if (!force && signature == lastUploadedSignature)
        {
            hasPendingUpload = false;
            onComplete?.Invoke(null);
            yield break;
        }

        isUploading = true;
        string url = config.BuildPlayerUrl(current.playerId);
        string uploadError = null;
        bool uploaded = false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            // 先讀取 Firebase 現有列與 ETag，進行單調合併後條件式寫入，避免多台裝置同時上傳時把高分蓋回低分或覆蓋 syncWriteLock。
            string etag = null;
            JObject existingRow = null;
            using (var getReq = UnityWebRequest.Get(url))
            {
                getReq.timeout = RequestTimeoutSeconds;
                getReq.SetRequestHeader("X-Firebase-ETag", "true");
                yield return getReq.SendWebRequest();

                if (getReq.result != UnityWebRequest.Result.Success)
                {
                    uploadError = FormatHttpError("讀取個人雲端成績失敗", getReq);
                    break;
                }

                etag = getReq.GetResponseHeader("ETag");
                string existingText = getReq.downloadHandler != null ? getReq.downloadHandler.text : "";
                if (!string.IsNullOrWhiteSpace(existingText) &&
                    !string.Equals(existingText.Trim(), "null", StringComparison.OrdinalIgnoreCase))
                {
                    try { existingRow = JObject.Parse(existingText); }
                    catch { existingRow = null; }
                }
            }

            int existingCorrect = existingRow != null ? Mathf.Max(0, existingRow["correctCount"]?.Value<int>() ?? 0) : 0;
            int existingAnswered = existingRow != null ? Mathf.Max(existingCorrect, existingRow["answeredCount"]?.Value<int>() ?? existingCorrect) : 0;
            long existingUpdated = existingRow != null ? (existingRow["updatedUtcMs"]?.Value<long>() ?? 0L) : 0L;
            string existingNick = existingRow != null ? PlayerNickname.Normalize(existingRow["nickname"]?.ToString()) : "";
            bool existingIsPlaceholder = existingRow != null && existingRow["accountLockOnly"]?.Value<bool>() == true;

            int mergedCorrect = Mathf.Max(existingCorrect, current.correctCount);
            int mergedAnswered = Mathf.Max(Mathf.Max(existingAnswered, current.answeredCount), mergedCorrect);
            bool keepExistingNick = !existingIsPlaceholder &&
                                    !string.IsNullOrWhiteSpace(existingNick) &&
                                    existingNick != "未命名玩家" &&
                                    existingNick != "登入中" &&
                                    existingNick != "同步中" &&
                                    existingUpdated > current.updatedUtcMs &&
                                    existingCorrect > current.correctCount;
            string mergedNick = keepExistingNick ? existingNick : current.nickname;
            long mergedUpdated = Math.Max(existingUpdated, current.updatedUtcMs);

            JObject nextRow = existingRow != null ? (JObject)existingRow.DeepClone() : new JObject();
            nextRow["playerId"] = current.playerId;
            nextRow["nickname"] = mergedNick;
            nextRow["correctCount"] = mergedCorrect;
            nextRow["answeredCount"] = mergedAnswered;
            nextRow["updatedUtcMs"] = mergedUpdated;
            nextRow["accountLockOnly"] = false;
            nextRow.Remove("deviceLock");

            byte[] body = Encoding.UTF8.GetBytes(nextRow.ToString(Formatting.None));
            bool useConditionalPut = !string.IsNullOrWhiteSpace(etag);
            using (var req = new UnityWebRequest(url, useConditionalPut ? UnityWebRequest.kHttpVerbPUT : "PATCH"))
            {
                req.timeout = RequestTimeoutSeconds;
                req.uploadHandler = new UploadHandlerRaw(body);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json; charset=UTF-8");
                if (useConditionalPut)
                    req.SetRequestHeader("If-Match", etag);
                yield return req.SendWebRequest();

                if (req.responseCode == 412 && attempt < 2)
                    continue;

                if (req.result == UnityWebRequest.Result.Success)
                {
                    uploaded = true;
                    break;
                }

                uploadError = FormatHttpError("上傳個人成績失敗", req);
                break;
            }
        }

        if (uploaded)
        {
            lastUploadedSignature = signature;
            hasPendingUpload = false;
            if (!cleanedDeviceLocalInCloud)
                yield return DeleteLegacyLocalEntryCoroutine(config);
            isUploading = false;
            onComplete?.Invoke(null);
        }
        else
        {
            isUploading = false;
            string err = string.IsNullOrWhiteSpace(uploadError) ? "上傳個人成績時發生同步衝突，將於稍後重試。" : uploadError;
            Debug.LogWarning("[Leaderboard] " + err);
            onComplete?.Invoke(err);
        }
    }

    IEnumerator DeleteLegacyLocalEntryCoroutine(LeaderboardConfig config)
    {
        if (config == null || !config.IsConfigured(out _)) yield break;
        string localId = GetDeviceLocalPlayerId();
        string url = config.BuildPlayerUrl(localId);
        using (var delReq = UnityWebRequest.Delete(url))
        {
            delReq.timeout = RequestTimeoutSeconds;
            yield return delReq.SendWebRequest();
            if (delReq.result == UnityWebRequest.Result.Success || delReq.responseCode == 404)
                cleanedDeviceLocalInCloud = true;
        }
    }

    static bool ShouldPublishEntry(LeaderboardEntry entry)
    {
        if (entry == null || !IsGooglePlayerId(entry.playerId)) return false;
        bool hasCustomNickname = !string.IsNullOrWhiteSpace(PlayerNickname.Current);
        bool hasProgress = entry.correctCount > 0 || entry.answeredCount > 0;
        return hasCustomNickname || hasProgress;
    }

    // ───────────── 資料解析、合併與排序 ─────────────

    static List<LeaderboardEntry> ParseFirebaseCollection(string jsonText)
    {
        var list = new List<LeaderboardEntry>();
        if (string.IsNullOrWhiteSpace(jsonText)) return list;
        string trimmed = jsonText.Trim();
        if (trimmed == "null" || trimmed == "{}") return list;

        JToken token = JToken.Parse(trimmed);
        if (!(token is JObject root)) return list;

        foreach (JProperty prop in root.Properties())
        {
            if (!(prop.Value is JObject obj)) continue;
            if (obj["accountLockOnly"]?.Value<bool>() == true) continue;
            string pid = obj["playerId"]?.ToString();
            if (string.IsNullOrWhiteSpace(pid)) pid = prop.Name;
            string nick = PlayerNickname.Normalize(obj["nickname"]?.ToString());
            if (string.IsNullOrWhiteSpace(nick)) nick = "未命名玩家";

            int correct = Mathf.Max(0, obj["correctCount"]?.Value<int>() ?? 0);
            int answered = Mathf.Max(correct, obj["answeredCount"]?.Value<int>() ?? correct);
            long updated = obj["updatedUtcMs"]?.Value<long>() ?? 0L;

            list.Add(new LeaderboardEntry
            {
                playerId = pid,
                nickname = nick,
                correctCount = correct,
                answeredCount = answered,
                updatedUtcMs = updated
            });
        }
        return list;
    }

    void RebuildLocalPreview()
    {
        LeaderboardEntry current = BuildCurrentPlayerEntry();
        var merged = CollectFallbackEntries(current);
        ApplyRankedEntries(merged, current);
        if (sourceMode == SourceMode.Idle)
        {
            LeaderboardConfig config = LeaderboardConfig.Load();
            sourceMode = config.IsConfigured(out _) ? SourceMode.OfflineFallback : SourceMode.LocalOnly;
        }
    }

    void ApplyFallbackEntries(SourceMode mode, string status, string error)
    {
        LeaderboardEntry current = BuildCurrentPlayerEntry();
        List<LeaderboardEntry> merged = CollectFallbackEntries(current);
        ApplyRankedEntries(merged, current);
        sourceMode = mode;
        statusMessage = status;
        errorMessage = error ?? "";
    }

    List<LeaderboardEntry> CollectFallbackEntries(LeaderboardEntry current)
    {
        var byId = new Dictionary<string, LeaderboardEntry>(StringComparer.Ordinal);

        // 1. 先放入上次從雲端抓到的快取紀錄（略過舊版未登入裝置的 local_* 重複項）
        foreach (LeaderboardEntry cached in LoadLocalCache())
        {
            if (cached == null || string.IsNullOrWhiteSpace(cached.playerId)) continue;
            if (IsLocalPlayerId(cached.playerId)) continue;
            byId[cached.playerId] = CloneEntry(cached);
        }

        // 2. 掃描此裝置曾登入過的 Google 帳號本機快取
        foreach (GoogleAccountManager.CloudSaveEnvelope env in GoogleAccountManager.LoadAllLocalProfileCaches())
        {
            if (env == null || env.data == null || string.IsNullOrWhiteSpace(env.googleSub)) continue;
            string pid = BuildGooglePlayerId(env.googleSub);
            questionHistory.CountFromHistoryString(env.data.history, out int histCorrect, out int histAnswered);
            int correct = Mathf.Max(Mathf.Max(0, env.data.totalCorrect), histCorrect);
            int answered = Mathf.Max(Mathf.Max(0, env.data.totalAnswered), Mathf.Max(histAnswered, correct));
            string nick = PlayerNickname.Normalize(env.data.nickname);
            if (string.IsNullOrWhiteSpace(nick)) nick = "未命名玩家";
            long updatedMs = env.updatedUtcTicks > 0
                ? new DateTimeOffset(new DateTime(env.updatedUtcTicks, DateTimeKind.Utc)).ToUnixTimeMilliseconds()
                : 0L;

            if (byId.TryGetValue(pid, out LeaderboardEntry existing))
            {
                if (correct >= existing.correctCount)
                {
                    existing.correctCount = correct;
                    existing.answeredCount = Mathf.Max(answered, correct);
                    existing.nickname = nick;
                    if (updatedMs > existing.updatedUtcMs) existing.updatedUtcMs = updatedMs;
                }
            }
            else
            {
                byId[pid] = new LeaderboardEntry
                {
                    playerId = pid,
                    nickname = nick,
                    correctCount = correct,
                    answeredCount = answered,
                    updatedUtcMs = updatedMs
                };
            }
        }

        // 3. 放入目前正在遊玩的玩家即時成績（僅限已登入的 Google 帳號，或無任何帳號快取時的本機預覽）
        if (current != null && !string.IsNullOrWhiteSpace(current.playerId))
        {
            if (IsGooglePlayerId(current.playerId) || byId.Count == 0)
                byId[current.playerId] = CloneEntry(current);
        }

        return byId.Values.ToList();
    }

    void ApplyRankedEntries(List<LeaderboardEntry> source, LeaderboardEntry current)
    {
        string myId = current != null ? current.playerId : GetCurrentPlayerId();
        var deduped = new Dictionary<string, LeaderboardEntry>(StringComparer.Ordinal);
        foreach (LeaderboardEntry item in source)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.playerId)) continue;
            if (deduped.TryGetValue(item.playerId, out LeaderboardEntry existing))
            {
                bool takeNew = item.correctCount > existing.correctCount ||
                               (item.correctCount == existing.correctCount && item.answeredCount > existing.answeredCount) ||
                               (item.correctCount == existing.correctCount && item.answeredCount == existing.answeredCount && item.updatedUtcMs >= existing.updatedUtcMs);
                if (takeNew) deduped[item.playerId] = item;
            }
            else
            {
                deduped[item.playerId] = item;
            }
        }

        var sorted = deduped.Values
            .OrderByDescending(e => e.correctCount)
            .ThenByDescending(e => e.AccuracyPercent)
            .ThenByDescending(e => e.answeredCount)
            .ThenBy(e => e.updatedUtcMs <= 0 ? long.MaxValue : e.updatedUtcMs)
            .ThenBy(e => e.nickname ?? "", StringComparer.Ordinal)
            .ToList();

        entries.Clear();
        localEntry = null;

        for (int i = 0; i < sorted.Count; i++)
        {
            LeaderboardEntry e = sorted[i];
            e.rank = i + 1;
            e.isLocalPlayer = string.Equals(e.playerId, myId, StringComparison.Ordinal);
            if (e.isLocalPlayer) localEntry = e;
            if (i < MaxDisplayedEntries)
                entries.Add(e);
        }

        if (localEntry == null && current != null)
        {
            localEntry = CloneEntry(current);
            localEntry.isLocalPlayer = true;
            localEntry.rank = 0;
        }
    }

    static LeaderboardEntry CloneEntry(LeaderboardEntry src)
    {
        return new LeaderboardEntry
        {
            playerId = src.playerId,
            nickname = string.IsNullOrWhiteSpace(src.nickname) ? "未命名玩家" : src.nickname,
            correctCount = Mathf.Max(0, src.correctCount),
            answeredCount = Mathf.Max(Mathf.Max(0, src.correctCount), src.answeredCount),
            updatedUtcMs = src.updatedUtcMs
        };
    }

    // ───────────── 本機快取讀寫 ─────────────

    static string CacheFilePath => Path.Combine(Application.persistentDataPath, "leaderboard_cache.json");

    static void SaveLocalCache(List<LeaderboardEntry> list)
    {
        try
        {
            var envelope = new LocalCacheEnvelope
            {
                fetchedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                entries = list ?? new List<LeaderboardEntry>()
            };
            string json = JsonConvert.SerializeObject(envelope);
#if UNITY_WEBGL && !UNITY_EDITOR
            PlayerPrefs.SetString(WebCachePrefsKey, json);
            PlayerPrefs.Save();
#else
            File.WriteAllText(CacheFilePath, json, new UTF8Encoding(false));
#endif
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Leaderboard] 儲存本機排行榜快取失敗：" + ex.Message);
        }
    }

    static List<LeaderboardEntry> LoadLocalCache()
    {
        try
        {
            string json;
#if UNITY_WEBGL && !UNITY_EDITOR
            json = PlayerPrefs.GetString(WebCachePrefsKey, "");
#else
            if (!File.Exists(CacheFilePath)) return new List<LeaderboardEntry>();
            json = File.ReadAllText(CacheFilePath, Encoding.UTF8);
#endif
            if (string.IsNullOrWhiteSpace(json)) return new List<LeaderboardEntry>();
            LocalCacheEnvelope env = JsonConvert.DeserializeObject<LocalCacheEnvelope>(json);
            return env != null && env.entries != null ? env.entries : new List<LeaderboardEntry>();
        }
        catch
        {
            return new List<LeaderboardEntry>();
        }
    }

    // ───────────── 工具方法 ─────────────

    static string ShortHash(string value)
    {
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""));
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }

    static string FormatHttpError(string prefix, UnityWebRequest req)
    {
        string detail = "";
        try
        {
            string body = req.downloadHandler?.text;
            if (!string.IsNullOrWhiteSpace(body))
            {
                JObject obj = JObject.Parse(body);
                detail = obj["error"]?.ToString() ?? "";
            }
        }
        catch { }

        if (req.responseCode == 401 || req.responseCode == 403)
            return $"{prefix}（權限不足 HTTP {req.responseCode}）：請檢查 Firebase Realtime Database 的安全性規則是否允許讀寫排行榜節點。";

        if (req.responseCode == 404)
            return $"{prefix}（HTTP 404）：找不到 Firebase 資料庫，請確認網址是否正確。";

        if (!string.IsNullOrWhiteSpace(detail))
            return $"{prefix}（HTTP {req.responseCode}）：{detail}";

        return $"{prefix}：{req.error}";
    }

    static void NotifyUpdated()
    {
        Updated?.Invoke();
    }
}
