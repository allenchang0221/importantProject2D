using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
#if UNITY_EDITOR || UNITY_STANDALONE
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
#endif
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>
/// 跨平台 Google 帳號登入與 Google Drive AppData 自動雲端存檔管理員。
/// - 支援 Windows / macOS / Linux / Unity Editor（本機迴圈 PKCE）、Android、iOS、WebGL。
/// - 每個 Google 帳號在本機與雲端皆獨立保存資料，切換帳號不會混用紀錄。
/// - 登入後仍允許玩家自訂遊戲暱稱，並完整相容手動存檔代碼遷移。
/// </summary>
public sealed class GoogleAccountManager : MonoBehaviour
{
    public enum SyncState
    {
        Idle,
        Syncing,
        Synced,
        OfflinePending,
        Error
    }

    [Serializable]
    public sealed class GoogleUserSession
    {
        public string sub;
        public string email;
        public string googleName;
        public string pictureUrl;
        public string accessToken;
        public string refreshToken;
        public long accessTokenExpiresUtcTicks;
        public string driveFileId;
        public bool driveAppDataGranted;
    }

    [Serializable]
    public sealed class CloudSaveEnvelope
    {
        public int schemaVersion = 1;
        public string googleSub;
        public long updatedUtcTicks;
        public string updatedIso;
        public saveCode.SaveData data;
    }

    const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    const string UserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";
    const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
    const string DriveScope = "https://www.googleapis.com/auth/drive.appdata";
    const string OAuthScopes = "openid email profile " + DriveScope;
    const string DrivePermissionHint = "請重新登入，勾選 Google 雲端硬碟的應用程式設定資料權限後再繼續。";
    const string SessionEncryptionPassphrase = "bladeofquiz#google_session_v1";
    const string WebSessionPrefsKey = "google_auth_session_enc_v1";
    const string WebOwnerPrefsKey = "google_auth_active_owner_v1";
    const string WebProfilePrefix = "google_auth_profile_v1_";
    const float AutoSyncDebounceSeconds = 3.0f;

    static readonly string[] LiveGamePrefKeys =
    {
        "lan_battle_nickname",
        "monster_dex",
        "question_history",
        questionHistory.TotalCorrectSaveKey,
        questionHistory.TotalAnsweredSaveKey,
        "backpack_monsters",
        petSystem.SaveKey,
        "question_subjects",
        "question_subject",
        InfinitePracticeMode.CoinSaveKey,
        "custom_question_bank_profile",
        "outdoor_hunt_active",
        "outdoor_hunt_question",
        "outdoor_hunt_answer",
        "outdoor_hunt_monster",
        "outdoor_hunt_x",
        "outdoor_hunt_y"
    };

    static GoogleAccountManager instance;
    public static GoogleAccountManager Instance => EnsureInstance();

    static bool HasLocalSession => instance != null && instance.session != null && !string.IsNullOrWhiteSpace(instance.session.sub);
    public static bool IsSignedIn => HasLocalSession && instance.session.driveAppDataGranted && instance.accountLockHeld && GoogleAccountDeviceLock.UtcNowMilliseconds() < instance.accountLockLocalExpiresUtcMs;
    public static bool IsBusy => instance != null && (instance.isSigningIn || instance.isSigningOut);
    public static bool IsSigningIn => instance != null && instance.isSigningIn;
    public static SyncState CurrentSyncState => instance != null ? instance.syncState : SyncState.Idle;
    public static string LastStatusMessage => instance != null ? instance.statusMessage : "";
    public static string LastErrorMessage => instance != null ? instance.errorMessage : "";
    public static GoogleUserSession CurrentSession => instance != null ? instance.session : null;
    public static string CurrentEmail => IsSignedIn ? instance.session.email : "";
    public static string CurrentGoogleName => IsSignedIn ? instance.session.googleName : "";
    public static string CurrentSub => IsSignedIn ? instance.session.sub : "";

    public static event Action StateChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        EnsureInstance();
    }

    public static GoogleAccountManager EnsureInstance()
    {
        if (instance != null) return instance;
        var go = new GameObject("[GoogleAccountManager]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GoogleAccountManager>();
        return instance;
    }

    GoogleUserSession session;
    SyncState syncState = SyncState.Idle;
    string statusMessage = "";
    string errorMessage = "";
    bool isSigningIn;
    bool isSigningOut;
    bool isApplyingCloudData;
    bool isSyncingNow;
    string accountLockDeviceId;
    string accountLockSessionId;
    string accountLockSub;
    long accountLockLocalExpiresUtcMs;
    float nextAccountLockRenewalTime = -1f;
    bool accountLockHeld;
    bool accountLockRequestInProgress;
    bool accountLockReleasePending;
    bool lockLostNoticePending;
    bool hasPendingUpload;
    int localChangeVersion;
    bool quitRequested, quitFailed, allowQuit;
    CloudSyncOverlay syncOverlay;
    float nextAutoSyncTime = -1f;
    long localUpdatedUtcTicks;

    // 進行中的 OAuth PKCE 狀態
    string pendingCodeVerifier;
    string pendingState;
    string pendingRedirectUri;
    string pendingClientId;
    string pendingClientSecret;

    // 電腦版 / Editor 迴圈監聽器
#if UNITY_EDITOR || UNITY_STANDALONE
    HttpListener loopbackListener;
    CancellationTokenSource loopbackCts;
#endif
    readonly object callbackLock = new object();
    string queuedRedirectUrl;
    string queuedRedirectError;

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern void GoogleAuthStartIOS(string receiver, string callbackMethod, string errorMethod, string authUrl, string callbackScheme);

    [DllImport("__Internal")]
    static extern void GoogleAuthCancelIOS();
#elif UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern void GoogleAuthStartWebGL(string receiver, string tokenCallback, string errorCallback, string clientId, string scope, string prompt);

    [DllImport("__Internal")]
    static extern void GoogleAuthRevokeWebGL(string token);
#endif

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);

        accountLockDeviceId = GoogleAccountDeviceLock.GetOrCreateDeviceId();
        accountLockSessionId = Guid.NewGuid().ToString("N");
        SceneManager.sceneLoaded += OnSceneLoaded;
        Application.wantsToQuit += HandleWantsToQuit;
        RestoreSavedSession();
    }

    void OnDestroy()
    {
        if (instance == this)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.wantsToQuit -= HandleWantsToQuit;
            StopLoopbackListener();
            instance = null;
        }
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (IsSignedIn && syncState != SyncState.Syncing && hasPendingUpload && !isSyncingNow && !isSigningIn && !isSigningOut)
            StartCoroutine(SyncWithCloudCoroutine(uploadOnlyIfDirty: true));
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused && accountLockHeld && !accountLockRequestInProgress && !accountLockReleasePending)
            StartCoroutine(RenewAccountLockCoroutine());
        if (!IsSignedIn || !hasPendingUpload) return;
        if (paused)
        {
            SaveCurrentAccountLocalCache();
            if (syncState != SyncState.Syncing && !isSyncingNow && !isSigningIn && !isSigningOut)
                StartCoroutine(SyncWithCloudCoroutine(uploadOnlyIfDirty: true));
        }
        else if (!isSyncingNow && !isSigningIn && !isSigningOut)
            nextAutoSyncTime = Time.unscaledTime + 0.25f;
    }

    static string PendingKey(string sub) => "google_cloud_pending_v1_" + ShortHash(sub);

    void SetPendingUpload(bool pending)
    {
        hasPendingUpload = pending;
        if (!HasLocalSession) return;
        PlayerPrefs.SetInt(PendingKey(session.sub), pending ? 1 : 0);
        PlayerPrefs.Save();
    }

    bool HandleWantsToQuit()
    {
        if (allowQuit || !IsSignedIn) return true;
        if (!quitRequested)
        {
            quitRequested = true;
            quitFailed = false;
            SaveCurrentAccountLocalCache();
            StartCoroutine(SyncBeforeQuit());
        }
        return false;
    }

    IEnumerator SyncBeforeQuit()
    {
        float deadline = Time.realtimeSinceStartup + 60f;
        while (IsSignedIn && (isSyncingNow || syncState == SyncState.Syncing || isSigningIn || isSigningOut))
        {
            if (Time.realtimeSinceStartup >= deadline)
            {
                quitFailed = true;
                yield break;
            }
            yield return null;
        }
        if (IsSignedIn && hasPendingUpload)
            yield return SyncWithCloudCoroutine(uploadOnlyIfDirty: true);

        bool syncFinished = !IsSignedIn || (!hasPendingUpload && !isSyncingNow && syncState != SyncState.Syncing);
        if (syncFinished)
        {
            if (accountLockHeld)
                yield return ReleaseAccountLockCoroutine();
            allowQuit = true;
            Application.Quit();
        }
        else
        {
            SaveCurrentAccountLocalCache();
            quitFailed = true;
        }
    }

    void AdoptAccountLock(string sub, string sessionId, long leaseRemainingMs)
    {
        accountLockSub = sub;
        accountLockSessionId = sessionId;
        accountLockLocalExpiresUtcMs = GoogleAccountDeviceLock.UtcNowMilliseconds() + Math.Max(1000L, leaseRemainingMs);
        accountLockHeld = true;
        accountLockReleasePending = false;
        lockLostNoticePending = false;
        nextAccountLockRenewalTime = Time.realtimeSinceStartup + GoogleAccountDeviceLock.RenewalIntervalSeconds;
    }

    IEnumerator RenewAccountLockCoroutine()
    {
        if (!accountLockHeld || accountLockRequestInProgress || accountLockReleasePending) yield break;
        if (session == null || !string.Equals(session.sub, accountLockSub, StringComparison.Ordinal))
        {
            DropSessionAfterAccountLockLoss("此帳號的裝置登入權已失效，請重新登入。");
            yield break;
        }

        string renewSub = accountLockSub;
        string renewSessionId = accountLockSessionId;
        accountLockRequestInProgress = true;
        GoogleAccountDeviceLock.Result result = null;
        yield return GoogleAccountDeviceLock.Renew(renewSub, accountLockDeviceId, renewSessionId,
            value => result = value);
        accountLockRequestInProgress = false;

        if (!accountLockHeld || accountLockReleasePending ||
            !string.Equals(accountLockSessionId, renewSessionId, StringComparison.Ordinal))
            yield break;

        if (result != null && result.success)
        {
            accountLockLocalExpiresUtcMs = GoogleAccountDeviceLock.UtcNowMilliseconds() + Math.Max(1000L, result.leaseRemainingMs);
            nextAccountLockRenewalTime = Time.realtimeSinceStartup + GoogleAccountDeviceLock.RenewalIntervalSeconds;
            yield break;
        }

        if (result != null && result.lockLost)
        {
            DropSessionAfterAccountLockLoss(!string.IsNullOrWhiteSpace(result.error)
                ? result.error
                : "此帳號已在其他裝置登入，已自動登出此裝置。");
            yield break;
        }

        nextAccountLockRenewalTime = Time.realtimeSinceStartup + 5f;
        if (GoogleAccountDeviceLock.UtcNowMilliseconds() >= accountLockLocalExpiresUtcMs)
            DropSessionAfterAccountLockLoss("帳號裝置登入鎖已逾期，為避免同一帳號在多台裝置同時使用，已登出此裝置。請重新登入。" +
                (result != null && !string.IsNullOrWhiteSpace(result.error) ? " " + result.error : ""));
    }

    IEnumerator ReleaseAccountLockCoroutine(Action<bool> onComplete = null)
    {
        if (!accountLockHeld)
        {
            while (accountLockReleasePending) yield return null;
            onComplete?.Invoke(true);
            yield break;
        }

        string sub = accountLockSub;
        string deviceId = accountLockDeviceId;
        string sessionId = accountLockSessionId;
        accountLockReleasePending = true;
        accountLockHeld = false;
        accountLockSub = null;
        accountLockLocalExpiresUtcMs = 0;
        nextAccountLockRenewalTime = -1f;

        while (accountLockRequestInProgress) yield return null;

        accountLockRequestInProgress = true;
        GoogleAccountDeviceLock.Result result = null;
        yield return GoogleAccountDeviceLock.Release(sub, deviceId, sessionId, value => result = value);
        accountLockRequestInProgress = false;
        accountLockReleasePending = false;
        onComplete?.Invoke(result != null && result.success);
    }

    void DropSessionAfterAccountLockLoss(string message)
    {
        if (HasLocalSession)
        {
            string sub = session.sub;
            SaveCurrentAccountLocalCache();
            session = null;
            DeleteSavedSession();
            // 保留目前畫面與本機進度，登出鎖失效不應清除玩家資料。
            if (hasPendingUpload) PlayerPrefs.SetInt(PendingKey(sub), 1);
            PlayerPrefs.Save();
        }
        accountLockHeld = false;
        accountLockReleasePending = false;
        accountLockSub = null;
        accountLockLocalExpiresUtcMs = 0;
        nextAccountLockRenewalTime = -1f;
        accountLockRequestInProgress = false;
        isSyncingNow = false;
        syncState = SyncState.Error;
        statusMessage = "";
        errorMessage = message;
        lockLostNoticePending = !isSigningOut && SceneManager.GetActiveScene().name != "start";
        NotifyStateChanged();
    }

    void GoToStartAfterLockLoss()
    {
        lockLostNoticePending = false;
        if (syncOverlay != null) syncOverlay.Hide();
        if (SceneManager.GetActiveScene().name != "start")
            SceneManager.LoadScene("start");
    }

    void DismissLockLossNotice()
    {
        lockLostNoticePending = false;
        if (syncOverlay != null) syncOverlay.Hide();
    }

    void RetryQuitSync()
    {
        quitFailed = false;
        StartCoroutine(SyncBeforeQuit());
    }

    void CancelQuitSync()
    {
        quitRequested = false;
        quitFailed = false;
    }

    void LateUpdate()
    {
        bool inStart = SceneManager.GetActiveScene().name == "start";
        if (inStart && lockLostNoticePending) lockLostNoticePending = false;

        bool startSync = inStart && syncState == SyncState.Syncing;
        if (!quitRequested && !startSync && !lockLostNoticePending)
        {
            if (syncOverlay != null) syncOverlay.Hide();
            return;
        }
        if (syncOverlay == null) syncOverlay = CloudSyncOverlay.Create(transform);
        if (quitRequested && quitFailed)
            syncOverlay.Show("雲端同步尚未完成", "進度已保留在本機。請確認網路後重試。", RetryQuitSync, CancelQuitSync);
        else if (quitRequested || startSync)
            syncOverlay.Show(quitRequested ? "正在同步後離開…" : "正在同步雲端…", "請稍候，完成後即可繼續。");
        else if (lockLostNoticePending)
            syncOverlay.Show(
                "Google 帳號已登出",
                (string.IsNullOrWhiteSpace(errorMessage) ? "此帳號的裝置登入權已失效。" : errorMessage) +
                "\n目前本機進度已保留，請返回登入畫面重新登入。",
                GoToStartAfterLockLoss,
                DismissLockLossNotice,
                "返回登入畫面",
                "留在此畫面");
    }

    void OnApplicationQuit()
    {
        StopLoopbackListener();
        if (IsSignedIn && hasPendingUpload)
            SaveCurrentAccountLocalCache();
#if UNITY_EDITOR || UNITY_STANDALONE
        if (accountLockHeld)
        {
            string sub = accountLockSub;
            string deviceId = accountLockDeviceId;
            string sessionId = accountLockSessionId;
            accountLockHeld = false;
            accountLockSub = null;
            accountLockLocalExpiresUtcMs = 0;
            GoogleAccountDeviceLock.ReleaseSyncBestEffort(sub, deviceId, sessionId);
        }
#endif
    }

    void Update()
    {
        if (accountLockHeld && !accountLockReleasePending && !accountLockRequestInProgress)
        {
            if (GoogleAccountDeviceLock.UtcNowMilliseconds() >= accountLockLocalExpiresUtcMs)
                DropSessionAfterAccountLockLoss("帳號裝置登入鎖已逾期，為避免同一帳號在多台裝置同時使用，已登出此裝置。請重新登入。");
            else if (nextAccountLockRenewalTime > 0f && Time.realtimeSinceStartup >= nextAccountLockRenewalTime)
                StartCoroutine(RenewAccountLockCoroutine());
        }

        string redirectUrl = null;
        string redirectError = null;
        lock (callbackLock)
        {
            if (queuedRedirectUrl != null)
            {
                redirectUrl = queuedRedirectUrl;
                queuedRedirectUrl = null;
            }
            if (queuedRedirectError != null)
            {
                redirectError = queuedRedirectError;
                queuedRedirectError = null;
            }
        }

        if (redirectError != null)
            HandleAuthFailure(redirectError);
        else if (redirectUrl != null)
            HandleRedirectCallbackUrl(redirectUrl);

        if (IsSignedIn && hasPendingUpload && !isSyncingNow && !isSigningIn && !isSigningOut &&
            nextAutoSyncTime < 0f && (syncState == SyncState.OfflinePending || syncState == SyncState.Error))
            nextAutoSyncTime = Time.unscaledTime + 20f;

        if (IsSignedIn && hasPendingUpload && !isSyncingNow && !isSigningIn && !isSigningOut &&
            nextAutoSyncTime > 0f && Time.unscaledTime >= nextAutoSyncTime)
        {
            nextAutoSyncTime = -1f;
            StartCoroutine(SyncWithCloudCoroutine(uploadOnlyIfDirty: true));
        }
    }

    // ───────────── 對外 API ─────────────

    public static void SignIn()
    {
        EnsureInstance().BeginSignIn(forceAccountChooser: true);
    }

    public static void CancelSignIn()
    {
        if (instance == null || !instance.isSigningIn) return;
        instance.StopLoopbackListener();
#if UNITY_IOS && !UNITY_EDITOR
        GoogleAuthCancelIOS();
#endif
        instance.ClearQueuedCallbacks();
        instance.ClearPendingAuth();
        instance.isSigningIn = false;
        instance.statusMessage = "已取消 Google 登入。";
        instance.errorMessage = "";
        NotifyStateChanged();
    }

    public static void SignOut()
    {
        if (instance == null || !IsSignedIn || instance.isSigningOut) return;
        instance.StartCoroutine(instance.SignOutCoroutine(reSignInAfter: false));
    }

    public static void SwitchAccount()
    {
        EnsureInstance();
        if (instance.isSigningIn || instance.isSigningOut) return;
        if (IsSignedIn)
            instance.StartCoroutine(instance.SignOutCoroutine(reSignInAfter: true));
        else
            instance.BeginSignIn(forceAccountChooser: true);
    }

    public static void SyncNow()
    {
        if (instance == null || !IsSignedIn || instance.isSigningIn || instance.isSigningOut || instance.isSyncingNow) return;
        instance.StartCoroutine(instance.SyncWithCloudCoroutine(uploadOnlyIfDirty: false));
    }

    /// <summary>當本機遊戲資料變更（圖鑑、背包、紀錄、金幣、題庫、暱稱）時呼叫，觸發自動備份與雲端同步。</summary>
    public static void NotifyLocalDataChanged(bool immediate = false)
    {
        if (instance == null || instance.isApplyingCloudData || !IsSignedIn) return;

        instance.localUpdatedUtcTicks = Math.Max(DateTime.UtcNow.Ticks, instance.localUpdatedUtcTicks + 1);
        instance.localChangeVersion++;
        instance.SetPendingUpload(true);
        instance.SaveCurrentAccountLocalCache();
        instance.nextAutoSyncTime = Time.unscaledTime + (immediate ? 0.25f : AutoSyncDebounceSeconds);
        if (instance.syncState != SyncState.Syncing)
            instance.syncState = SyncState.OfflinePending;
        NotifyStateChanged();
    }

    /// <summary>供 saveCode.ClearRecords 使用：清除本機紀錄時同步登出本機階段，但不刪除雲端備份。</summary>
    public static void OnLocalRecordsClearedBySaveCode()
    {
        if (instance == null) return;
        if (instance.accountLockHeld)
            instance.StartCoroutine(instance.ReleaseAccountLockCoroutine());
        instance.StopLoopbackListener();
        instance.ClearQueuedCallbacks();
        instance.ClearPendingAuth();
        instance.isSigningIn = false;
        instance.isSigningOut = false;
        instance.isSyncingNow = false;
        instance.hasPendingUpload = false;
        instance.nextAutoSyncTime = -1f;
        instance.session = null;
        instance.syncState = SyncState.Idle;
        instance.statusMessage = "已清除本機紀錄並登出本機帳號（雲端既有備份不受影響）。";
        instance.errorMessage = "";
        instance.DeleteSavedSession();
        instance.WriteActiveOwnerSub("");
        NotifyStateChanged();
    }

    public static string GetSyncBadgeText()
    {
        if (!IsSignedIn) return "";
        switch (CurrentSyncState)
        {
            case SyncState.Syncing: return "雲端同步中…";
            case SyncState.Synced: return "雲端已同步";
            case SyncState.OfflinePending: return "待同步至雲端";
            case SyncState.Error: return "雲端同步異常";
            default: return "Google 帳號已登入";
        }
    }

    // ───────────── 啟動還原階段 ─────────────

    void RestoreSavedSession()
    {
        GoogleUserSession loaded = LoadSavedSession();
        if (loaded == null || string.IsNullOrWhiteSpace(loaded.sub))
            return;

        session = loaded;
        if (IsSignedIn) RestoreSessionProfile();
        statusMessage = "正在確認 Google 雲端存檔權限…";
        syncState = SyncState.Syncing;
        NotifyStateChanged();
        StartCoroutine(StartupRefreshAndSyncCoroutine());
    }

    void RestoreSessionProfile()
    {
        hasPendingUpload = PlayerPrefs.GetInt(PendingKey(session.sub), 0) == 1;
        CloudSaveEnvelope cached = LoadLocalProfileCache(session.sub);
        if (cached != null && cached.updatedUtcTicks > 0)
            localUpdatedUtcTicks = cached.updatedUtcTicks;

        string activeOwner = ReadActiveOwnerSub();
        if (!string.Equals(activeOwner, session.sub, StringComparison.Ordinal))
        {
            if (cached != null && cached.data != null)
                ApplyEnvelopeToLiveLocal(cached);
            WriteActiveOwnerSub(session.sub);
        }
    }

    IEnumerator StartupRefreshAndSyncCoroutine()
    {
        // 等待第一幀完成，確保所有 RuntimeInitialize 子系統建立完畢
        yield return null;

        if (!HasLocalSession) yield break;

        bool tokenReady = false;
        yield return EnsureValidAccessTokenCoroutine(ok => tokenReady = ok);
        if (!HasLocalSession || isSigningIn) yield break;
        if (!tokenReady)
        {
            session = null;
            syncState = SyncState.Error;
            statusMessage = "";
            errorMessage = "目前無法連線確認 Google 帳號與裝置登入狀態，請連線後重新登入。";
            NotifyStateChanged();
            yield break;
        }

        string startupSub = session.sub;
        string verifiedSub = null;
        using (var req = UnityWebRequest.Get(UserInfoEndpoint))
        {
            req.timeout = 15;
            req.SetRequestHeader("Authorization", "Bearer " + session.accessToken);
            yield return req.SendWebRequest();
            if (!HasLocalSession || isSigningIn || !string.Equals(session.sub, startupSub, StringComparison.Ordinal))
                yield break;
            if (req.result != UnityWebRequest.Result.Success)
            {
                session = null;
                syncState = SyncState.Error;
                statusMessage = "";
                errorMessage = "無法確認已儲存 Google 帳號的身分，請連線後重新登入。";
                NotifyStateChanged();
                yield break;
            }
            try { verifiedSub = JObject.Parse(req.downloadHandler.text)["sub"]?.ToString(); }
            catch (Exception) { }
        }

        if (!string.Equals(verifiedSub, startupSub, StringComparison.Ordinal))
        {
            session = null;
            DeleteSavedSession();
            syncState = SyncState.Error;
            statusMessage = "";
            errorMessage = "已儲存的 Google 登入資料與目前帳號不符，請重新登入。";
            NotifyStateChanged();
            yield break;
        }

        statusMessage = "正在確認此帳號是否已在其他裝置登入…";
        syncState = SyncState.Syncing;
        errorMessage = "";
        NotifyStateChanged();
        string acquireSessionId = Guid.NewGuid().ToString("N");
        GoogleAccountDeviceLock.Result lockResult = null;
        yield return GoogleAccountDeviceLock.Acquire(startupSub, accountLockDeviceId, acquireSessionId,
            result => lockResult = result);
        if (!HasLocalSession || isSigningIn || !string.Equals(session.sub, startupSub, StringComparison.Ordinal))
        {
            if (lockResult != null && lockResult.success)
                StartCoroutine(GoogleAccountDeviceLock.Release(startupSub, accountLockDeviceId, acquireSessionId, null));
            yield break;
        }
        if (lockResult == null || !lockResult.success)
        {
            session = null;
            syncState = SyncState.Error;
            statusMessage = "";
            errorMessage = lockResult != null ? lockResult.error : "無法確認此帳號的裝置登入狀態。";
            NotifyStateChanged();
            yield break;
        }
        AdoptAccountLock(startupSub, acquireSessionId, lockResult.leaseRemainingMs);

        // 舊版登入紀錄未保存授權範圍。先用唯讀查詢確認，不必重設玩家資料。
        if (!session.driveAppDataGranted)
        {
            GoogleDriveAppDataClient.DriveResult<string> check = null;
            yield return GoogleDriveAppDataClient.FindSaveFile(session.accessToken, result => check = result);
            if (check == null || !check.ok)
            {
                yield return ReleaseAccountLockCoroutine();
                session = null;
                syncState = SyncState.Error;
                statusMessage = "";
                errorMessage = check != null && check.insufficientScope ? DrivePermissionHint :
                    "尚未確認雲端存檔權限，請連線後重新登入 Google。";
                NotifyStateChanged();
                yield break;
            }
            session.driveAppDataGranted = true;
            session.driveFileId = check.value ?? "";
            SaveSession(session);
        }

        RestoreSessionProfile();
        yield return SyncWithCloudCoroutine(uploadOnlyIfDirty: false);
    }

    // ───────────── OAuth 登入流程 ─────────────

    void BeginSignIn(bool forceAccountChooser)
    {
        if (IsSignedIn || isSigningIn || isSigningOut || syncState == SyncState.Syncing) return;

        GoogleAuthConfig.InvalidateCache();
        GoogleAuthConfig config = GoogleAuthConfig.Load();
        if (!config.IsConfiguredForCurrentPlatform(out string reason))
        {
            errorMessage = reason;
            statusMessage = "";
            NotifyStateChanged();
            return;
        }

        ClearQueuedCallbacks();
        isSigningIn = true;
        errorMessage = "";
        statusMessage = "正在開啟 Google 登入畫面…";
        NotifyStateChanged();

#if UNITY_WEBGL && !UNITY_EDITOR
        pendingClientId = config.webClientId;
        GoogleAuthStartWebGL(gameObject.name, nameof(OnWebAuthToken), nameof(OnMobileAuthError),
            config.webClientId, OAuthScopes, forceAccountChooser ? "select_account consent" : "consent");
#elif UNITY_ANDROID && !UNITY_EDITOR
        StartAndroidCredentialSignIn(config.webClientId);
#elif UNITY_IOS && !UNITY_EDITOR
        StartMobilePkceAuth(config.iosClientId, isIos: true, forceAccountChooser);
#else
        StartDesktopLoopbackAuth(config.desktopClientId, config.desktopClientSecret, forceAccountChooser);
#endif
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    void StartDesktopLoopbackAuth(string clientId, string clientSecret, bool forceAccountChooser)
    {
        try
        {
            StopLoopbackListener();

            int port = GetFreeLoopbackPort();
            string redirectUri = $"http://127.0.0.1:{port}/";

            pendingClientId = clientId;
            pendingClientSecret = clientSecret;
            pendingRedirectUri = redirectUri;
            pendingCodeVerifier = GenerateRandomUrlSafeToken(32);
            pendingState = GenerateRandomUrlSafeToken(20);

            string challenge = ComputeSha256Base64Url(pendingCodeVerifier);
            string authUrl = BuildAuthorizationUrl(clientId, redirectUri, challenge, pendingState, forceAccountChooser);

            loopbackListener = new HttpListener();
            loopbackListener.Prefixes.Add(redirectUri);
            loopbackListener.Start();
            loopbackCts = new CancellationTokenSource();
            CancellationToken ct = loopbackCts.Token;

            Task.Run(() => ListenForLoopbackCallbackAsync(loopbackListener, ct), ct);

            statusMessage = "已在瀏覽器開啟 Google 登入頁，請完成登入後回到遊戲…";
            NotifyStateChanged();
            Application.OpenURL(authUrl);
        }
        catch (Exception ex)
        {
            HandleAuthFailure("無法啟動本機 Google 登入監聽：" + ex.Message);
        }
    }

    async Task ListenForLoopbackCallbackAsync(HttpListener listener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext context = await listener.GetContextAsync().ConfigureAwait(false);
                string rawUrl = context.Request.Url != null ? context.Request.Url.ToString() : "";

                // 忽略瀏覽器自動請求（例如 favicon.ico 或非授權回呼探測），只處理含 code 或 error 的 OAuth 回呼
                bool hasCode = rawUrl.IndexOf("code=", StringComparison.OrdinalIgnoreCase) >= 0;
                bool hasError = rawUrl.IndexOf("error=", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!hasCode && !hasError)
                {
                    context.Response.StatusCode = 204;
                    context.Response.Close();
                    continue;
                }

                WriteLoopbackHtmlResponse(context.Response, !hasError);

                lock (callbackLock)
                {
                    queuedRedirectUrl = rawUrl;
                }
                break;
            }
        }
        catch (ObjectDisposedException) { }
        catch (HttpListenerException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                lock (callbackLock)
                {
                    queuedRedirectError = "接收 Google 登入回呼時發生錯誤：" + ex.Message;
                }
            }
        }
        finally
        {
            try { if (listener.IsListening) listener.Stop(); } catch { }
        }
    }

    static void WriteLoopbackHtmlResponse(HttpListenerResponse response, bool success)
    {
        try
        {
            string title = success ? "請回到遊戲確認授權" : "Google 登入未完成";
            string bodyText = success
                ? "已收到 Google 回應。請關閉這個分頁，回到遊戲查看雲端存檔權限的確認結果。"
                : "登入已取消或失敗，請關閉這個分頁並回到遊戲查看訊息。";
            string html = "<!DOCTYPE html><html lang=\"zh-Hant\"><head><meta charset=\"utf-8\">" +
                          "<title>" + title + "</title>" +
                          "<style>body{font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif;background:#24160d;color:#faeac9;" +
                          "display:flex;align-items:center;justify-content:center;height:100vh;margin:0;}" +
                          ".card{background:#4c301c;border:2px solid #a8522e;border-radius:12px;padding:32px 40px;max-width:460px;text-align:center;}" +
                          "h1{margin:0 0 12px;font-size:24px;}p{margin:0;line-height:1.6;color:#d6be9a;}</style></head>" +
                          "<body><div class=\"card\"><h1>" + title + "</h1><p>" + bodyText + "</p></div></body></html>";
            byte[] buffer = Encoding.UTF8.GetBytes(html);
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }
        catch { }
    }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
    void StartAndroidCredentialSignIn(string webClientId)
    {
        if (string.IsNullOrWhiteSpace(webClientId))
        {
            HandleAuthFailure("請設定 Google 網頁應用程式 Client ID，並重新打包 Android。");
            return;
        }
        try
        {
            using (var bridge = new AndroidJavaClass("com.importantproject2d.googleauth.GoogleAuthBridge"))
                bridge.CallStatic("startCredential", gameObject.name, nameof(OnAndroidCredential), nameof(OnMobileAuthError), webClientId, "", false);
        }
        catch (Exception e) { HandleAuthFailure("啟動 Google 登入失敗：" + e.Message); }
    }

    string androidRefreshPayload;
    bool androidRefreshFinished;

    public void OnAndroidCredential(string payload)
    {
        if (!isSigningIn) return;
        try
        {
            JObject json = JObject.Parse(payload);
            string token = json["access_token"]?.ToString();
            string email = json["email"]?.ToString();
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(email))
            {
                HandleAuthFailure("Google 登入資料不完整。");
                return;
            }
            StartCoroutine(CompleteSignInWithTokenCoroutine(token, "", 3600, json["scope"]?.ToString(), email));
        }
        catch (Exception) { HandleAuthFailure("無法解析 Google 登入資料。"); }
    }

    public void OnAndroidRefresh(string payload)
    {
        androidRefreshPayload = payload;
        androidRefreshFinished = true;
    }

    public void OnAndroidRefreshError(string message)
    {
        if (!androidRefreshFinished && message == "drive_permission_required")
            RequireDrivePermission();
        androidRefreshPayload = null;
        androidRefreshFinished = true;
    }

    IEnumerator RefreshAndroidAccessToken(Action<bool> onResult)
    {
        if (session == null || string.IsNullOrWhiteSpace(session.email))
        {
            onResult?.Invoke(false);
            yield break;
        }
        androidRefreshFinished = false;
        androidRefreshPayload = null;
        try
        {
            using (var bridge = new AndroidJavaClass("com.importantproject2d.googleauth.GoogleAuthBridge"))
                bridge.CallStatic("startCredential", gameObject.name, nameof(OnAndroidRefresh), nameof(OnAndroidRefreshError), "", session.email, true);
        }
        catch (Exception) { androidRefreshFinished = true; }
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!androidRefreshFinished && Time.realtimeSinceStartup < deadline)
            yield return null;
        string token = null;
        if (androidRefreshFinished && !string.IsNullOrEmpty(androidRefreshPayload))
        {
            try
            {
                JObject json = JObject.Parse(androidRefreshPayload);
                string refreshedScopes = json["scope"]?.ToString();
                if (!string.IsNullOrWhiteSpace(refreshedScopes) && !HasDriveScope(refreshedScopes))
                    RequireDrivePermission();
                else if (string.Equals(json["email"]?.ToString(), session.email, StringComparison.OrdinalIgnoreCase))
                    token = json["access_token"]?.ToString();
            }
            catch (Exception) { }
        }
        if (string.IsNullOrWhiteSpace(token)) { onResult?.Invoke(false); yield break; }
        session.accessToken = token;
        session.accessTokenExpiresUtcTicks = DateTime.UtcNow.AddMinutes(55).Ticks;
        SaveSession(session);
        onResult?.Invoke(true);
    }
#endif
    void StartMobilePkceAuth(string clientId, bool isIos, bool forceAccountChooser)
    {
        string redirectUri = GoogleAuthConfig.BuildMobileRedirectUri(clientId);
        string scheme = GoogleAuthConfig.BuildReverseClientIdScheme(clientId);
        if (string.IsNullOrEmpty(redirectUri) || string.IsNullOrEmpty(scheme))
        {
            HandleAuthFailure("行動端 Google OAuth Client ID 格式不正確，應以 .apps.googleusercontent.com 結尾。");
            return;
        }

        pendingClientId = clientId;
        pendingClientSecret = "";
        pendingRedirectUri = redirectUri;
        pendingCodeVerifier = GenerateRandomUrlSafeToken(32);
        pendingState = GenerateRandomUrlSafeToken(20);

        string challenge = ComputeSha256Base64Url(pendingCodeVerifier);
        string authUrl = BuildAuthorizationUrl(clientId, redirectUri, challenge, pendingState, forceAccountChooser);

        statusMessage = "請在系統瀏覽器中完成 Google 登入…";
        NotifyStateChanged();

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var bridge = new AndroidJavaClass("com.importantproject2d.googleauth.GoogleAuthBridge"))
                bridge.CallStatic("startAuth", gameObject.name, nameof(OnMobileAuthRedirect), nameof(OnMobileAuthError), authUrl);
        }
        catch (Exception ex)
        {
            HandleAuthFailure("啟動 Android Google 登入失敗：" + ex.Message);
        }
#elif UNITY_IOS && !UNITY_EDITOR
        GoogleAuthStartIOS(gameObject.name, nameof(OnMobileAuthRedirect), nameof(OnMobileAuthError), authUrl, scheme);
#endif
    }

    // UnitySendMessage 回呼（Android / iOS）
    public void OnMobileAuthRedirect(string redirectUrl)
    {
        HandleRedirectCallbackUrl(redirectUrl);
    }

    // UnitySendMessage 回呼（Android / iOS / WebGL）
    public void OnMobileAuthError(string message)
    {
        if (!isSigningIn) return;
        if (message == "drive_permission_required") message = DrivePermissionHint;
        HandleAuthFailure(string.IsNullOrWhiteSpace(message) ? "Google 登入已取消或失敗。" : message);
    }

    // UnitySendMessage 回呼（WebGL GIS）
    public void OnWebAuthToken(string tokenJson)
    {
        if (!isSigningIn) return;
        try
        {
            JObject obj = JObject.Parse(tokenJson);
            string accessToken = obj["access_token"]?.ToString();
            int expiresIn = obj["expires_in"]?.Value<int>() ?? 3600;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                HandleAuthFailure("未取得 Google 存取權杖。");
                return;
            }
            StartCoroutine(CompleteSignInWithTokenCoroutine(accessToken, "", expiresIn, obj["scope"]?.ToString()));
        }
        catch (Exception ex)
        {
            HandleAuthFailure("解析 WebGL Google 權杖失敗：" + ex.Message);
        }
    }

    void HandleRedirectCallbackUrl(string url)
    {
        StopLoopbackListener();
        if (!isSigningIn) return;

        Dictionary<string, string> query = ParseQueryString(url);
        if (query.TryGetValue("error", out string oauthError) && !string.IsNullOrWhiteSpace(oauthError))
        {
            string friendly = oauthError == "access_denied"
                ? "已取消 Google 登入授權。"
                : "Google 授權失敗：" + oauthError;
            HandleAuthFailure(friendly);
            return;
        }

        if (!query.TryGetValue("state", out string returnedState) || returnedState != pendingState)
        {
            HandleAuthFailure("安全驗證（state）不符，請重新登入。");
            return;
        }

        if (!query.TryGetValue("code", out string code) || string.IsNullOrWhiteSpace(code))
        {
            HandleAuthFailure("未收到 Google 授權碼，請重新嘗試。");
            return;
        }

        StartCoroutine(ExchangeCodeForTokensCoroutine(code));
    }

    IEnumerator ExchangeCodeForTokensCoroutine(string authorizationCode)
    {
        statusMessage = "正在驗證 Google 帳號…";
        NotifyStateChanged();

        var form = new WWWForm();
        form.AddField("code", authorizationCode);
        form.AddField("client_id", pendingClientId ?? "");
        if (!string.IsNullOrWhiteSpace(pendingClientSecret))
            form.AddField("client_secret", pendingClientSecret);
        form.AddField("redirect_uri", pendingRedirectUri ?? "");
        form.AddField("code_verifier", pendingCodeVerifier ?? "");
        form.AddField("grant_type", "authorization_code");

        using (var req = UnityWebRequest.Post(TokenEndpoint, form))
        {
            req.timeout = 15;
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = ExtractOAuthError(req.downloadHandler?.text) ?? req.error;
                HandleAuthFailure("交換 Google 權杖失敗：" + detail);
                yield break;
            }

            string accessToken;
            string grantedScopes;
            string refreshToken;
            int expiresIn;
            try
            {
                JObject json = JObject.Parse(req.downloadHandler.text);
                accessToken = json["access_token"]?.ToString();
                grantedScopes = json["scope"]?.ToString();
                refreshToken = json["refresh_token"]?.ToString() ?? "";
                expiresIn = json["expires_in"]?.Value<int>() ?? 3600;
            }
            catch (Exception ex)
            {
                HandleAuthFailure("解析 Google 權杖回應失敗：" + ex.Message);
                yield break;
            }

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                HandleAuthFailure("Google 回應中缺少 access_token。");
                yield break;
            }

            yield return CompleteSignInWithTokenCoroutine(accessToken, refreshToken, expiresIn, grantedScopes);
        }
    }

    void RequireDrivePermission()
    {
        if (HasLocalSession)
        {
            session.driveAppDataGranted = false;
            SaveSession(session);
        }
        if (accountLockHeld)
            StartCoroutine(ReleaseAccountLockCoroutine());
        statusMessage = "";
        errorMessage = DrivePermissionHint;
        syncState = SyncState.Error;
        NotifyStateChanged();
    }

    static bool HasDriveScope(string grantedScopes)
    {
        return !string.IsNullOrWhiteSpace(grantedScopes) &&
            Array.IndexOf(grantedScopes.Split(' '), DriveScope) >= 0;
    }

    IEnumerator CompleteSignInWithTokenCoroutine(string accessToken, string refreshToken, int expiresInSeconds,
        string grantedScopes, string expectedEmail = null)
    {
        if (!isSigningIn) yield break;
        // 僅接受 Google 實際核准的範圍，未授權前不切換帳號或讀寫存檔。
        if (!string.IsNullOrWhiteSpace(grantedScopes) && !HasDriveScope(grantedScopes))
        {
            HandleAuthFailure(DrivePermissionHint);
            yield break;
        }
        if (string.IsNullOrWhiteSpace(grantedScopes))
        {
            GoogleDriveAppDataClient.DriveResult<string> permissionCheck = null;
            yield return GoogleDriveAppDataClient.FindSaveFile(accessToken, result => permissionCheck = result);
            if (permissionCheck == null || !permissionCheck.ok)
            {
                string message = permissionCheck != null && permissionCheck.insufficientScope
                    ? DrivePermissionHint
                    : "暫時無法確認 Google 雲端存檔授權。請確認網路後重新登入。";
                HandleAuthFailure(message);
                yield break;
            }
        }

        statusMessage = "正在取得 Google 帳號資料…";
        NotifyStateChanged();

        string sub = null, email = null, googleName = null, picture = null;
        using (var req = UnityWebRequest.Get(UserInfoEndpoint))
        {
            req.timeout = 15;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                HandleAuthFailure("取得 Google 使用者資料失敗：" + req.error);
                yield break;
            }

            try
            {
                JObject info = JObject.Parse(req.downloadHandler.text);
                sub = info["sub"]?.ToString();
                email = info["email"]?.ToString() ?? "";
                googleName = info["name"]?.ToString() ?? "";
                picture = info["picture"]?.ToString() ?? "";
            }
            catch (Exception ex)
            {
                HandleAuthFailure("解析 Google 使用者資料失敗：" + ex.Message);
                yield break;
            }
        }

        if (!isSigningIn) yield break;
        if (!string.IsNullOrEmpty(expectedEmail) && !string.Equals(email, expectedEmail, StringComparison.OrdinalIgnoreCase))
        {
            HandleAuthFailure("Google 授權帳號與所選帳號不一致，請重新登入。");
            yield break;
        }
        if (string.IsNullOrWhiteSpace(sub))
        {
            HandleAuthFailure("無法取得 Google 帳號識別碼（sub）。");
            yield break;
        }

        statusMessage = "正在確認此帳號是否已在其他裝置登入…";
        errorMessage = "";
        NotifyStateChanged();
        string acquireSessionId = Guid.NewGuid().ToString("N");
        GoogleAccountDeviceLock.Result lockResult = null;
        yield return GoogleAccountDeviceLock.Acquire(sub, accountLockDeviceId, acquireSessionId,
            result => lockResult = result);
        if (!isSigningIn)
        {
            if (lockResult != null && lockResult.success)
                StartCoroutine(GoogleAccountDeviceLock.Release(sub, accountLockDeviceId, acquireSessionId, null));
            yield break;
        }
        if (lockResult == null || !lockResult.success)
        {
            HandleAuthFailure(lockResult != null ? lockResult.error : "無法確認此帳號的裝置登入狀態。");
            yield break;
        }
        AdoptAccountLock(sub, acquireSessionId, lockResult.leaseRemainingMs);

        // 若原本已有其他 Google 帳號正在使用，先保留其本機快取並清理工作區
        string previousOwner = ReadActiveOwnerSub();
        bool hadLegacyLocalData = string.IsNullOrEmpty(previousOwner) && HasMeaningfulLiveLocalData();

        if (!string.IsNullOrEmpty(previousOwner) && !string.Equals(previousOwner, sub, StringComparison.Ordinal))
        {
            SaveProfileSnapshotForSub(previousOwner);
            ResetActiveLocalGameData();
        }
        else if (hadLegacyLocalData)
        {
            // 先備份一份未綁定前的舊本機資料，避免任何意外遺失
            SaveProfileSnapshotForSub("guest_backup");
        }

        // 保留既有同一帳號的 refresh_token（若 Google 本次沒有重發）
        string effectiveRefresh = refreshToken;
        if (string.IsNullOrWhiteSpace(effectiveRefresh) && session != null && session.sub == sub)
            effectiveRefresh = session.refreshToken;

        session = new GoogleUserSession
        {
            sub = sub,
            email = email,
            googleName = googleName,
            pictureUrl = picture,
            accessToken = accessToken,
            refreshToken = effectiveRefresh ?? "",
            accessTokenExpiresUtcTicks = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresInSeconds - 60)).Ticks,
            driveAppDataGranted = true,
            driveFileId = (session != null && session.sub == sub) ? session.driveFileId : ""
        };
        SaveSession(session);
        ClearPendingAuth();
        isSigningIn = false;

        statusMessage = "正在同步 Google 雲端存檔…";
        syncState = SyncState.Syncing;
        NotifyStateChanged();

        yield return ReconcileOnSignInCoroutine(previousOwner, hadLegacyLocalData);
    }

    IEnumerator ReconcileOnSignInCoroutine(string previousOwner, bool hadLegacyLocalData)
    {
        string sub = session.sub;
        CloudSaveEnvelope localCache = LoadLocalProfileCache(sub);
        CloudSaveEnvelope cloudEnvelope = null;
        string cloudError = null;

        yield return FetchCloudSaveCoroutine((env, err) =>
        {
            cloudEnvelope = env;
            cloudError = err;
        });

        if (!IsSignedIn) yield break;
        bool cloudValid = cloudEnvelope != null && cloudEnvelope.data != null;
        bool localValid = localCache != null && localCache.data != null;

        if (cloudValid && (!localValid || cloudEnvelope.updatedUtcTicks >= localCache.updatedUtcTicks))
        {
            // 雲端存檔較新（或本機沒有此帳號快取）→ 還原雲端存檔
            ApplyEnvelopeToLiveLocal(cloudEnvelope);
            WriteActiveOwnerSub(sub);
            SaveLocalProfileCache(sub, cloudEnvelope);
            localUpdatedUtcTicks = cloudEnvelope.updatedUtcTicks;
            SetPendingUpload(false);
            syncState = SyncState.Synced;
            statusMessage = "已從 Google 雲端載入存檔。";
            errorMessage = "";
            NotifyStateChanged();
            yield break;
        }

        if (localValid)
        {
            // 本機快取較新（例如先前離線遊玩）→ 套用並上傳雲端
            ApplyEnvelopeToLiveLocal(localCache);
            WriteActiveOwnerSub(sub);
            localUpdatedUtcTicks = localCache.updatedUtcTicks;
            SetPendingUpload(true);
            if (cloudError == null)
            {
                yield return UploadLiveToCloudCoroutine();
                NotifyStateChanged();
            }
            else
            {
                syncState = SyncState.OfflinePending;
                statusMessage = "已載入本機帳號存檔，連線恢復後將自動同步雲端。";
                errorMessage = cloudError;
                NotifyStateChanged();
            }
            yield break;
        }

        // 此 Google 帳號在雲端與本機快取皆為全新帳號
        if (string.IsNullOrEmpty(previousOwner) && hadLegacyLocalData)
        {
            // 承接未登入前既有的本機進度到這個新綁定的 Google 帳號
            WriteActiveOwnerSub(sub);
            localUpdatedUtcTicks = DateTime.UtcNow.Ticks;
            SetPendingUpload(true);
            SaveCurrentAccountLocalCache();
            if (cloudError == null)
            {
                yield return UploadLiveToCloudCoroutine();
                if (syncState == SyncState.Synced)
                    statusMessage = "已將原本的本機遊戲進度綁定並備份至 Google 雲端。";
            }
            else
            {
                syncState = SyncState.OfflinePending;
                statusMessage = "已綁定本機進度，將於連線後自動備份至雲端。";
                errorMessage = cloudError;
            }
            NotifyStateChanged();
            yield break;
        }

        // 全新帳號且無舊資料 → 保持乾淨狀態，由玩家自行設定自訂暱稱
        ResetActiveLocalGameData();
        WriteActiveOwnerSub(sub);
        localUpdatedUtcTicks = 0;
        hasPendingUpload = false;
        syncState = cloudError == null ? SyncState.Synced : SyncState.OfflinePending;
        statusMessage = cloudError == null
            ? "Google 登入成功！請設定你的玩家暱稱後開始遊戲。"
            : "Google 登入成功（雲端暫時無法連線，稍後會自動同步）。";
        errorMessage = cloudError ?? "";
        NotifyStateChanged();
    }

    // ───────────── 雲端同步 ─────────────

    IEnumerator SyncWithCloudCoroutine(bool uploadOnlyIfDirty)
    {
        if (!IsSignedIn || isSyncingNow) yield break;
        isSyncingNow = true;
        syncState = SyncState.Syncing;
        NotifyStateChanged();

        bool tokenOk = false;
        yield return EnsureValidAccessTokenCoroutine(ok => tokenOk = ok);
        if (!tokenOk)
        {
            isSyncingNow = false;
            if (!IsSignedIn) yield break;
            syncState = SyncState.OfflinePending;
            errorMessage = "Google 授權已過期或離線，請重新登入以繼續雲端同步。";
            NotifyStateChanged();
            yield break;
        }

        if (uploadOnlyIfDirty)
        {
            if (hasPendingUpload)
                yield return UploadLiveToCloudCoroutine();
            else
                syncState = SyncState.Synced;
            isSyncingNow = false;
            NotifyStateChanged();
            yield break;
        }

        // 雙向比對：先抓雲端時間戳
        CloudSaveEnvelope cloudEnvelope = null;
        string fetchErr = null;
        yield return FetchCloudSaveCoroutine((env, err) =>
        {
            cloudEnvelope = env;
            fetchErr = err;
        });

        if (!IsSignedIn)
        {
            isSyncingNow = false;
            yield break;
        }
        if (fetchErr != null)
        {
            isSyncingNow = false;
            syncState = SyncState.Error;
            errorMessage = fetchErr;
            NotifyStateChanged();
            yield break;
        }

        bool cloudHasData = cloudEnvelope != null && cloudEnvelope.data != null;
        bool localHasData = HasMeaningfulLiveLocalData();

        if (cloudHasData && (!hasPendingUpload || cloudEnvelope.updatedUtcTicks > localUpdatedUtcTicks))
        {
            if (cloudEnvelope.updatedUtcTicks > localUpdatedUtcTicks)
            {
                ApplyEnvelopeToLiveLocal(cloudEnvelope);
                SaveLocalProfileCache(session.sub, cloudEnvelope);
                localUpdatedUtcTicks = cloudEnvelope.updatedUtcTicks;
                SetPendingUpload(false);
                statusMessage = "已從 Google 雲端更新至最新存檔。";
            }
            else
            {
                statusMessage = "雲端存檔已是最新狀態。";
            }
            syncState = SyncState.Synced;
            errorMessage = "";
        }
        else if (hasPendingUpload || (!cloudHasData && localHasData))
        {
            yield return UploadLiveToCloudCoroutine();
        }
        else
        {
            syncState = SyncState.Synced;
            statusMessage = "雲端存檔已是最新狀態。";
            errorMessage = "";
        }

        isSyncingNow = false;
        NotifyStateChanged();
    }

    IEnumerator FetchCloudSaveCoroutine(Action<CloudSaveEnvelope, string> onDone)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string fileId = session.driveFileId;
            if (string.IsNullOrWhiteSpace(fileId))
            {
                GoogleDriveAppDataClient.DriveResult<string> findRes = null;
                yield return GoogleDriveAppDataClient.FindSaveFile(session.accessToken, r => findRes = r);
                if (findRes.unauthorized && attempt == 0)
                {
                    bool refreshed = false;
                    yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                    if (refreshed) continue;
                }
                if (!findRes.ok)
                {
                    if (findRes.insufficientScope) RequireDrivePermission();
                    onDone?.Invoke(null, findRes.error);
                    yield break;
                }
                fileId = findRes.value;
                if (!string.IsNullOrWhiteSpace(fileId))
                {
                    session.driveFileId = fileId;
                    SaveSession(session);
                }
            }

            if (string.IsNullOrWhiteSpace(fileId))
            {
                onDone?.Invoke(null, null);
                yield break;
            }

            GoogleDriveAppDataClient.DriveResult<string> dlRes = null;
            yield return GoogleDriveAppDataClient.DownloadSave(session.accessToken, fileId, r => dlRes = r);
            if (dlRes.unauthorized && attempt == 0)
            {
                bool refreshed = false;
                yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                if (refreshed) continue;
            }
            if (!dlRes.ok)
            {
                if (dlRes.insufficientScope) RequireDrivePermission();
                onDone?.Invoke(null, dlRes.error);
                yield break;
            }
            if (string.IsNullOrWhiteSpace(dlRes.value))
            {
                session.driveFileId = "";
                SaveSession(session);
                onDone?.Invoke(null, null);
                yield break;
            }

            try
            {
                CloudSaveEnvelope envelope = JsonConvert.DeserializeObject<CloudSaveEnvelope>(dlRes.value);
                onDone?.Invoke(envelope, null);
            }
            catch (Exception ex)
            {
                onDone?.Invoke(null, "雲端存檔格式解析失敗：" + ex.Message);
            }
            yield break;
        }
    }

    IEnumerator UploadLiveToCloudCoroutine()
    {
        if (!IsSignedIn) yield break;

        int uploadedVersion = localChangeVersion;
        CloudSaveEnvelope envelope;
        try
        {
            envelope = BuildCurrentEnvelope();
        }
        catch (Exception ex)
        {
            syncState = SyncState.Error;
            errorMessage = "整理存檔資料失敗：" + ex.Message;
            NotifyStateChanged();
            yield break;
        }

        string json = JsonConvert.SerializeObject(envelope);
        SaveLocalProfileCache(session.sub, envelope);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            GoogleDriveAppDataClient.DriveResult<string> upRes = null;
            yield return GoogleDriveAppDataClient.UploadSave(session.accessToken, session.driveFileId, json, r => upRes = r);
            if (upRes.unauthorized && attempt == 0)
            {
                bool refreshed = false;
                yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                if (refreshed) continue;
            }

            if (!upRes.ok)
            {
                if (upRes.insufficientScope) RequireDrivePermission();
                if (!IsSignedIn) yield break;
                syncState = SyncState.OfflinePending;
                errorMessage = upRes.error;
                NotifyStateChanged();
                yield break;
            }

            if (!string.IsNullOrWhiteSpace(upRes.value) && upRes.value != session.driveFileId)
            {
                session.driveFileId = upRes.value;
                SaveSession(session);
            }

            if (localChangeVersion == uploadedVersion)
            {
                localUpdatedUtcTicks = envelope.updatedUtcTicks;
                SetPendingUpload(false);
                syncState = SyncState.Synced;
                statusMessage = "已自動備份至 Google 雲端。";
            }
            else
            {
                SetPendingUpload(true);
                nextAutoSyncTime = Time.unscaledTime + AutoSyncDebounceSeconds;
                syncState = SyncState.OfflinePending;
                statusMessage = "遊戲進度已更新，等待下一次同步。";
            }
            errorMessage = "";
            NotifyStateChanged();
            yield break;
        }
    }

    // ───────────── 登出與切換帳號 ─────────────

    IEnumerator SignOutCoroutine(bool reSignInAfter)
    {
        isSigningOut = true;
        bool accountLockReleased = true;
        statusMessage = "正在儲存並登出…";
        errorMessage = "";
        NotifyStateChanged();

        if (IsSignedIn)
        {
            SaveCurrentAccountLocalCache();
            if (hasPendingUpload)
            {
                bool tokenOk = false;
                yield return EnsureValidAccessTokenCoroutine(ok => tokenOk = ok);
                if (tokenOk)
                    yield return UploadLiveToCloudCoroutine();
            }

            string tokenToRevoke = session != null ? session.accessToken : null;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!string.IsNullOrWhiteSpace(tokenToRevoke))
                GoogleAuthRevokeWebGL(tokenToRevoke);
#endif
        }

        if (accountLockHeld)
            yield return ReleaseAccountLockCoroutine(ok => accountLockReleased = ok);

        hasPendingUpload = false;
        nextAutoSyncTime = -1f;
        session = null;
        DeleteSavedSession();
        ResetActiveLocalGameData();
        WriteActiveOwnerSub("");

        isSigningOut = false;
        syncState = SyncState.Idle;
        statusMessage = reSignInAfter ? "準備切換 Google 帳號…" :
            accountLockReleased ? "已登出 Google 帳號。" : "已登出 Google 帳號，裝置登入鎖將在 90 秒內自動解除。";
        errorMessage = accountLockReleased ? "" : "目前無法連線解除雲端裝置登入鎖，其他裝置可能需稍後再試。";
        NotifyStateChanged();

        if (reSignInAfter)
            BeginSignIn(forceAccountChooser: true);
    }

    // ───────────── Token 刷新 ─────────────

    IEnumerator EnsureValidAccessTokenCoroutine(Action<bool> onResult)
    {
        if (!HasLocalSession)
        {
            onResult?.Invoke(false);
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(session.accessToken) &&
            DateTime.UtcNow.Ticks < session.accessTokenExpiresUtcTicks)
        {
            onResult?.Invoke(true);
            yield break;
        }

        yield return ForceRefreshAccessTokenCoroutine(onResult);
    }

    IEnumerator ForceRefreshAccessTokenCoroutine(Action<bool> onResult)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        yield return RefreshAndroidAccessToken(onResult);
        yield break;
#endif
        if (!HasLocalSession || string.IsNullOrWhiteSpace(session.refreshToken))
        {
            onResult?.Invoke(false);
            yield break;
        }

        GoogleAuthConfig config = GoogleAuthConfig.Load();
        string clientId = config.GetActiveClientId();
        string clientSecret = config.GetActiveClientSecret();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            onResult?.Invoke(false);
            yield break;
        }

        var form = new WWWForm();
        form.AddField("client_id", clientId);
        if (!string.IsNullOrWhiteSpace(clientSecret))
            form.AddField("client_secret", clientSecret);
        form.AddField("refresh_token", session.refreshToken);
        form.AddField("grant_type", "refresh_token");

        using (var req = UnityWebRequest.Post(TokenEndpoint, form))
        {
            req.timeout = 12;
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                if (req.responseCode == 400 && IsInvalidGrant(req.downloadHandler?.text))
                    RequireDrivePermission();
                Debug.LogWarning("[GoogleAuth] 刷新權杖失敗：" + req.error);
                onResult?.Invoke(false);
                yield break;
            }

            try
            {
                JObject json = JObject.Parse(req.downloadHandler.text);
                string newToken = json["access_token"]?.ToString();
                int expiresIn = json["expires_in"]?.Value<int>() ?? 3600;
                if (string.IsNullOrWhiteSpace(newToken))
                {
                    onResult?.Invoke(false);
                    yield break;
                }

                // 更新權杖時 Google 可省略未變動的範圍。若有回傳，必須仍包含存檔權限。
                if (json["scope"] != null && !HasDriveScope(json["scope"].ToString()))
                {
                    RequireDrivePermission();
                    onResult?.Invoke(false);
                    yield break;
                }
                session.accessToken = newToken;
                session.accessTokenExpiresUtcTicks = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)).Ticks;
                SaveSession(session);
                onResult?.Invoke(true);
            }
            catch
            {
                onResult?.Invoke(false);
            }
        }
    }

    // ───────────── 本機遊戲資料套用與清理 ─────────────

    CloudSaveEnvelope BuildCurrentEnvelope()
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        if (localUpdatedUtcTicks > 0) nowTicks = localUpdatedUtcTicks;
        return new CloudSaveEnvelope
        {
            schemaVersion = 1,
            googleSub = session != null ? session.sub : "",
            updatedUtcTicks = nowTicks,
            updatedIso = new DateTime(nowTicks, DateTimeKind.Utc).ToString("o"),
            data = saveCode.Collect()
        };
    }

    void ApplyEnvelopeToLiveLocal(CloudSaveEnvelope envelope)
    {
        if (envelope == null || envelope.data == null) return;
        isApplyingCloudData = true;
        try
        {
            saveCode.SaveData d = envelope.data;
            InfinitePracticeMode.ClearOutdoorHunt();
            createMonster.monstersPos.Clear();

            CustomQuestionBankStore.ReplacePersistentDataJson(d.customQuestions ?? "");
            PlayerPrefs.SetInt(InfinitePracticeMode.CoinSaveKey, Mathf.Max(0, d.coins));
            PlayerPrefs.SetString("question_subjects", string.IsNullOrWhiteSpace(d.subjectSelection) ? "全部科目" : d.subjectSelection);
            PlayerPrefs.SetString("question_subject", string.IsNullOrWhiteSpace(d.legacySubjectSelection) ? (d.subjectSelection ?? "全部科目") : d.legacySubjectSelection);
            PlayerPrefs.SetString("monster_dex", d.dex ?? "");
            PlayerPrefs.SetString("question_history", d.history ?? "");
            questionHistory.CountFromHistoryString(d.history ?? "", out int historyCorrect, out int historyAnswered);
            int restoredCorrect = Mathf.Max(Mathf.Max(0, d.totalCorrect), historyCorrect);
            int restoredAnswered = Mathf.Max(Mathf.Max(0, d.totalAnswered), Mathf.Max(historyAnswered, restoredCorrect));
            PlayerPrefs.SetInt(questionHistory.TotalCorrectSaveKey, restoredCorrect);
            PlayerPrefs.SetInt(questionHistory.TotalAnsweredSaveKey, restoredAnswered);
            PlayerPrefs.SetString("backpack_monsters", d.backpack ?? "");
            PlayerPrefs.SetString(petSystem.SaveKey, d.pet ?? "");

            if (!string.IsNullOrWhiteSpace(d.nickname))
                PlayerNickname.TrySave(d.nickname, out _);
            else
                PlayerNickname.Clear();

            PlayerPrefs.Save();
            backpack.ReloadFromPrefs();
            questionHistory.ReloadFromPrefs();
            monsterBook.ReloadFromPrefs();
            petSystem.ReloadFromPrefs();
            homeSubjectSelector.ResetForPlayerDataClear();
            startScreen.ClearPlayerInputs();
        }
        finally
        {
            isApplyingCloudData = false;
        }
    }

    void ResetActiveLocalGameData()
    {
        isApplyingCloudData = true;
        try
        {
            CustomQuestionBankStore.ClearForPlayerReset();
            InfinitePracticeMode.ClearOutdoorHunt();
            foreach (string key in LiveGamePrefKeys)
                PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();

            PlayerNickname.NotifyCleared();
            homeSubjectSelector.ResetForPlayerDataClear();
            backpack.ReloadFromPrefs();
            questionHistory.ReloadFromPrefs();
            monsterBook.ReloadFromPrefs();
            petSystem.ReloadFromPrefs();
            createMonster.monstersPos.Clear();
            startScreen.ClearPlayerInputs();
        }
        finally
        {
            isApplyingCloudData = false;
        }
    }

    static bool HasMeaningfulLiveLocalData()
    {
        if (!string.IsNullOrEmpty(PlayerNickname.Current)) return true;
        if (!string.IsNullOrEmpty(PlayerPrefs.GetString("monster_dex", ""))) return true;
        if (!string.IsNullOrEmpty(PlayerPrefs.GetString("question_history", ""))) return true;
        if (!string.IsNullOrEmpty(PlayerPrefs.GetString("backpack_monsters", ""))) return true;
        if (PlayerPrefs.HasKey(InfinitePracticeMode.CoinSaveKey) &&
            PlayerPrefs.GetInt(InfinitePracticeMode.CoinSaveKey, 1000) != 1000) return true;
        try
        {
            string customJson = CustomQuestionBankStore.ReadPersistentDataJson();
            if (CustomQuestionBankStore.CountPersistentQuestions(customJson) > 0) return true;
        }
        catch { }
        return false;
    }

    void SaveCurrentAccountLocalCache()
    {
        if (!HasLocalSession) return;
        SaveProfileSnapshotForSub(session.sub);
    }

    void SaveProfileSnapshotForSub(string sub)
    {

        if (string.IsNullOrWhiteSpace(sub)) return;
        try
        {
            CloudSaveEnvelope env = BuildCurrentEnvelope();
            env.googleSub = sub;
            SaveLocalProfileCache(sub, env);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 寫入本機帳號快取失敗：" + ex.Message);
        }
    }

    // ───────────── 檔案／Prefs 持久化 ─────────────

    static string AccountsDir => Path.Combine(Application.persistentDataPath, "google_accounts");
    static string SessionFilePath => Path.Combine(AccountsDir, "session.dat");
    static string ActiveOwnerFilePath => Path.Combine(AccountsDir, "active_owner.txt");

    static string ProfileCachePath(string sub) =>
        Path.Combine(AccountsDir, "profile_" + ShortHash(sub) + ".json");

    /// <summary>讀取本機快取過的所有 Google 帳號存檔（供排行榜離線／本機模式參考）。</summary>
    public static List<CloudSaveEnvelope> LoadAllLocalProfileCaches()
    {
        var list = new List<CloudSaveEnvelope>();
#if !(UNITY_WEBGL && !UNITY_EDITOR)
        try
        {
            if (!Directory.Exists(AccountsDir)) return list;
            foreach (string file in Directory.GetFiles(AccountsDir, "profile_*.json"))
            {
                try
                {
                    string json = File.ReadAllText(file, Encoding.UTF8);
                    if (string.IsNullOrWhiteSpace(json)) continue;
                    CloudSaveEnvelope env = JsonConvert.DeserializeObject<CloudSaveEnvelope>(json);
                    if (env != null && env.data != null && !string.IsNullOrWhiteSpace(env.googleSub) &&
                        !string.Equals(env.googleSub, "guest_backup", StringComparison.Ordinal))
                    {
                        list.Add(env);
                    }
                }
                catch { }
            }
        }
        catch { }
#endif
        return list;
    }

    void SaveSession(GoogleUserSession s)
    {
        if (s == null) return;
        string json = JsonConvert.SerializeObject(s);
        string encrypted = GeminiKeyEncryption.Encrypt(json, SessionEncryptionPassphrase);
#if UNITY_WEBGL && !UNITY_EDITOR
        PlayerPrefs.SetString(WebSessionPrefsKey, encrypted);
        PlayerPrefs.Save();
#else
        Directory.CreateDirectory(AccountsDir);
        File.WriteAllText(SessionFilePath, encrypted, new UTF8Encoding(false));
#endif
    }

    GoogleUserSession LoadSavedSession()
    {
        try
        {
            string encrypted;
#if UNITY_WEBGL && !UNITY_EDITOR
            encrypted = PlayerPrefs.GetString(WebSessionPrefsKey, "");
#else
            if (!File.Exists(SessionFilePath)) return null;
            encrypted = File.ReadAllText(SessionFilePath, Encoding.UTF8);
#endif
            if (string.IsNullOrWhiteSpace(encrypted)) return null;
            string json = DecryptWithPassphrase(encrypted, SessionEncryptionPassphrase);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonConvert.DeserializeObject<GoogleUserSession>(json);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 讀取已儲存的 Google 登入階段失敗：" + ex.Message);
            return null;
        }
    }

    void DeleteSavedSession()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        PlayerPrefs.DeleteKey(WebSessionPrefsKey);
        PlayerPrefs.Save();
#else
        try { if (File.Exists(SessionFilePath)) File.Delete(SessionFilePath); } catch { }
#endif
    }

    void SaveLocalProfileCache(string sub, CloudSaveEnvelope envelope)
    {
        if (string.IsNullOrWhiteSpace(sub) || envelope == null) return;
        string json = JsonConvert.SerializeObject(envelope);
#if UNITY_WEBGL && !UNITY_EDITOR
        PlayerPrefs.SetString(WebProfilePrefix + ShortHash(sub), json);
        PlayerPrefs.Save();
#else
        Directory.CreateDirectory(AccountsDir);
        File.WriteAllText(ProfileCachePath(sub), json, new UTF8Encoding(false));
#endif
    }

    CloudSaveEnvelope LoadLocalProfileCache(string sub)
    {

        if (string.IsNullOrWhiteSpace(sub)) return null;
        try
        {
            string json;
#if UNITY_WEBGL && !UNITY_EDITOR
            json = PlayerPrefs.GetString(WebProfilePrefix + ShortHash(sub), "");
#else
            string path = ProfileCachePath(sub);
            if (!File.Exists(path)) return null;
            json = File.ReadAllText(path, Encoding.UTF8);
#endif
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonConvert.DeserializeObject<CloudSaveEnvelope>(json);
        }
        catch
        {
            return null;
        }
    }

    string ReadActiveOwnerSub()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return PlayerPrefs.GetString(WebOwnerPrefsKey, "");
#else
        try { return File.Exists(ActiveOwnerFilePath) ? File.ReadAllText(ActiveOwnerFilePath, Encoding.UTF8).Trim() : ""; }
        catch { return ""; }
#endif
    }

    void WriteActiveOwnerSub(string sub)
    {
#if UNITY_WEBGL && !UNITY_EDITOR

        if (string.IsNullOrWhiteSpace(sub)) PlayerPrefs.DeleteKey(WebOwnerPrefsKey);
        else PlayerPrefs.SetString(WebOwnerPrefsKey, sub.Trim());
        PlayerPrefs.Save();
#else
        try
        {
            Directory.CreateDirectory(AccountsDir);
            File.WriteAllText(ActiveOwnerFilePath, (sub ?? "").Trim(), new UTF8Encoding(false));
        }
        catch { }
#endif
    }

    // ───────────── 工具方法 ─────────────

    void HandleAuthFailure(string message)
    {
        StopLoopbackListener();
        ClearPendingAuth();
        isSigningIn = false;
        errorMessage = message ?? "Google 登入失敗。";
        statusMessage = "";
        NotifyStateChanged();
    }

    void ClearQueuedCallbacks()
    {
        lock (callbackLock)
        {
            queuedRedirectUrl = null;
            queuedRedirectError = null;
        }
    }

    void ClearPendingAuth()
    {
        pendingCodeVerifier = null;
        pendingState = null;
        pendingRedirectUri = null;
        pendingClientId = null;
        pendingClientSecret = null;
    }

    void StopLoopbackListener()
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        try { loopbackCts?.Cancel(); } catch { }
        try { loopbackCts?.Dispose(); } catch { }
        loopbackCts = null;
        try { loopbackListener?.Stop(); } catch { }
        try { loopbackListener?.Close(); } catch { }
        loopbackListener = null;
#endif
    }

    static string BuildAuthorizationUrl(string clientId, string redirectUri, string codeChallenge, string state, bool forceAccountChooser)
    {
        var sb = new StringBuilder(AuthEndpoint);
        sb.Append("?client_id=").Append(Uri.EscapeDataString(clientId));
        sb.Append("&redirect_uri=").Append(Uri.EscapeDataString(redirectUri));
        sb.Append("&response_type=code");
        sb.Append("&scope=").Append(Uri.EscapeDataString(OAuthScopes));
        sb.Append("&code_challenge=").Append(Uri.EscapeDataString(codeChallenge));
        sb.Append("&code_challenge_method=S256");
        sb.Append("&state=").Append(Uri.EscapeDataString(state));
        sb.Append("&access_type=offline");
        sb.Append("&prompt=").Append(Uri.EscapeDataString(forceAccountChooser ? "select_account consent" : "consent"));
        return sb.ToString();
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    static int GetFreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
#endif

    static string GenerateRandomUrlSafeToken(int byteCount)
    {
        byte[] bytes = new byte[byteCount];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(bytes);
        return Base64UrlEncode(bytes);
    }

    static string ComputeSha256Base64Url(string input)
    {
        using (var sha = SHA256.Create())
            return Base64UrlEncode(sha.ComputeHash(Encoding.ASCII.GetBytes(input)));
    }

    static string Base64UrlEncode(byte[] data)
    {
        return Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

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

    static Dictionary<string, string> ParseQueryString(string url)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(url)) return dict;
        int q = url.IndexOf('?');
        if (q < 0 || q >= url.Length - 1) return dict;
        string query = url.Substring(q + 1);
        int hash = query.IndexOf('#');
        if (hash >= 0) query = query.Substring(0, hash);

        foreach (string pair in query.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            string k = Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '));
            string v = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            dict[k] = v;
        }
        return dict;
    }

    static bool IsInvalidGrant(string responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText)) return false;
        try { return JObject.Parse(responseText)["error"]?.ToString() == "invalid_grant"; }
        catch (JsonException) { return false; }
    }

    static string ExtractOAuthError(string responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText)) return null;
        try
        {
            JObject obj = JObject.Parse(responseText);
            string desc = obj["error_description"]?.ToString();
            string err = obj["error"]?.ToString();
            if (!string.IsNullOrWhiteSpace(desc)) return desc;
            if (!string.IsNullOrWhiteSpace(err)) return err;
        }
        catch { }
        return null;
    }

    static string DecryptWithPassphrase(string encoded, string passphrase)
    {
        return GeminiKeyEncryption.Decrypt(encoded, passphrase);
    }

    static void NotifyStateChanged()
    {
        StateChanged?.Invoke();
    }
}
