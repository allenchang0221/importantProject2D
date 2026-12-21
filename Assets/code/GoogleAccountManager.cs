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
using UnityEngine.Scripting;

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
        public long driveFileVersion;
        public bool driveAppDataGranted;
    }

    [Serializable]
    public sealed class FieldTimestamps
    {
        public long nicknameTicks;
        public long petTicks;
        public long subjectTicks;
    }

    [Serializable]
    public sealed class CloudSaveEnvelope
    {
        public int schemaVersion = 2;
        public string googleSub;
        public long revision;
        public string lastWriterDeviceId;
        public string writeToken;
        public long updatedUtcTicks;
        public string updatedIso;
        public FieldTimestamps fieldTimestamps;
        public saveCode.SaveData data;
    }

    const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    const string UserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";
    const string DriveScope = "https://www.googleapis.com/auth/drive.appdata";
    const string OAuthScopes = "openid email profile " + DriveScope;
    const string DrivePermissionHint = "請重新登入，勾選 Google 雲端硬碟的應用程式設定資料權限後再繼續。";
    const string SessionEncryptionPassphrase = "bladeofquiz#google_session_v1";
    const string WebSessionPrefsKey = "google_auth_session_enc_v1";
    const string WebOwnerPrefsKey = "google_auth_active_owner_v1";
    const string WebGuestModePrefsKey = "google_auth_guest_mode_v1";
    const string WebProfilePrefix = "google_auth_profile_v1_";
    const string WebBasePrefix = "google_auth_base_v1_";
    const string GuestProfileId = "__guest__";
    const float AutoSyncDebounceSeconds = 2.0f;
    const float BackgroundPollIntervalSeconds = 12.0f;

    static readonly string[] LiveGamePrefKeys =
    {
        "lan_battle_nickname",
        "monster_dex",
        "question_history",
        questionHistory.CorrectCountsSaveKey,
        questionHistory.TotalCorrectSaveKey,
        questionHistory.TotalAnsweredSaveKey,
        PlayerNickname.AccountCreatedSaveKey,
        "backpack_monsters",
        backpack.PendingStampsKey,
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
    static bool HasLocalProfile => HasLocalSession && instance.session.driveAppDataGranted;
    public static bool NeedsWebSignIn
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return HasLocalSession && string.IsNullOrEmpty(instance.session.accessToken);
#else
            return false;
#endif
        }
    }
    public static bool IsSignedIn => HasLocalProfile && !NeedsWebSignIn;
    public static bool IsGuest => instance != null && instance.isGuestMode && !HasLocalSession;
    public static bool IsAccountReady => IsSignedIn || IsGuest;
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
    bool isGuestMode;
    SyncState syncState = SyncState.Idle;
    string statusMessage = "";
    string errorMessage = "";
    bool isSigningIn;
    int signInAttempt;
    bool isSigningOut;
    bool isStartingUp;
    bool isApplyingCloudData;
    bool isSyncingNow;
    string deviceId;
    CloudSaveEnvelope lastSyncedBase;
    FieldTimestamps localFieldTimestamps = new FieldTimestamps();
    string lastObservedNickname = "";
    string lastObservedPet = "";
    string lastObservedSubject = "";
    bool hasPendingUpload;
    int localChangeVersion;
    bool quitRequested, quitFailed, allowQuit;
    CloudSyncOverlay syncOverlay;
    float nextAutoSyncTime = -1f;
    float nextBackgroundPollTime = -1f;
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
    static extern void GoogleAuthCancelWebGL();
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

        deviceId = GoogleAccountDeviceLock.GetOrCreateDeviceId();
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
        if (IsSignedIn && !isStartingUp && !isSyncingNow && !isSigningIn && !isSigningOut)
            StartCoroutine(SyncWithCloudCoroutine(preserveActiveGameplayState: scene.name != "start", silentWhenUnchanged: !hasPendingUpload, forceFullFetch: false));
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && IsSignedIn && !isSyncingNow && !isSigningIn && !isSigningOut)
            nextBackgroundPollTime = Time.unscaledTime + 0.35f;
    }

    void OnApplicationPause(bool paused)
    {
        if (IsGuest)
        {
            if (paused) SaveProfileSnapshotForSub(GuestProfileId);
            return;
        }
        if (!IsSignedIn) return;
        if (paused)
        {
            if (hasPendingUpload) SaveCurrentAccountLocalCache();
            if (hasPendingUpload && !isSyncingNow && !isSigningIn && !isSigningOut)
                StartCoroutine(SyncWithCloudCoroutine(preserveActiveGameplayState: true, silentWhenUnchanged: false, forceFullFetch: true));
        }
        else if (!isSyncingNow && !isSigningIn && !isSigningOut)
        {
            if (hasPendingUpload) nextAutoSyncTime = Time.unscaledTime + 0.25f;
            nextBackgroundPollTime = Time.unscaledTime + 0.35f;
        }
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
        if (!hasPendingUpload && !isSyncingNow && syncState != SyncState.Syncing)
            return true;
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
            yield return SyncWithCloudCoroutine(preserveActiveGameplayState: true, silentWhenUnchanged: false, forceFullFetch: true);

        bool syncFinished = !IsSignedIn || (!hasPendingUpload && !isSyncingNow && syncState != SyncState.Syncing);
        if (syncFinished)
        {
            allowQuit = true;
            Application.Quit();
        }
        else
        {
            SaveCurrentAccountLocalCache();
            quitFailed = true;
        }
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
        bool startSync = inStart && syncState == SyncState.Syncing;
        if (!quitRequested && !startSync)
        {
            if (syncOverlay != null) syncOverlay.Hide();
            return;
        }
        if (syncOverlay == null) syncOverlay = CloudSyncOverlay.Create(transform);
        if (quitRequested && quitFailed)
            syncOverlay.Show("雲端同步尚未完成", "進度已保留在本機。請確認網路後重試。", RetryQuitSync, CancelQuitSync);
        else
            syncOverlay.Show(quitRequested ? "正在同步後離開…" : "正在同步雲端…", "請稍候，完成後即可繼續。");
    }

    void OnApplicationQuit()
    {
        StopLoopbackListener();
        if (IsSignedIn && hasPendingUpload)
            SaveCurrentAccountLocalCache();
        else if (IsGuest)
            SaveProfileSnapshotForSub(GuestProfileId);
    }

    void Update()
    {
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

        if (IsSignedIn && !isStartingUp && !isSyncingNow && !isSigningIn && !isSigningOut)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (DateTime.UtcNow.Ticks >= session.accessTokenExpiresUtcTicks)
            {
                RequireWebSignIn();
                return;
            }
#endif
            if (hasPendingUpload && nextAutoSyncTime < 0f &&
                (syncState == SyncState.OfflinePending || syncState == SyncState.Error))
                nextAutoSyncTime = Time.unscaledTime + 15f;

            if (hasPendingUpload && nextAutoSyncTime > 0f && Time.unscaledTime >= nextAutoSyncTime)
            {
                nextAutoSyncTime = -1f;
                StartCoroutine(SyncWithCloudCoroutine(preserveActiveGameplayState: true, silentWhenUnchanged: false, forceFullFetch: true));
            }
            else if (!hasPendingUpload && nextBackgroundPollTime > 0f && Time.unscaledTime >= nextBackgroundPollTime)
            {
                nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
                bool preserve = SceneManager.GetActiveScene().name != "start";
                StartCoroutine(SyncWithCloudCoroutine(preserveActiveGameplayState: preserve, silentWhenUnchanged: true, forceFullFetch: false));
            }
            else if (nextBackgroundPollTime < 0f)
            {
                nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
            }
        }
    }

    // ───────────── 對外 API ─────────────

    public static void SignIn()
    {
        EnsureInstance().BeginSignIn(forceAccountChooser: true);
    }

    public static void SignInAsGuest()
    {
        EnsureInstance().BeginGuestSession();
    }

    public static void CancelSignIn()
    {
        if (instance == null || !instance.isSigningIn) return;
        instance.StopLoopbackListener();
#if UNITY_IOS && !UNITY_EDITOR
        GoogleAuthCancelIOS();
#endif
        instance.signInAttempt++;
        instance.ClearQueuedCallbacks();
        instance.ClearPendingAuth();
        instance.isSigningIn = false;
        instance.statusMessage = "已取消 Google 登入。";
        instance.errorMessage = "";
        NotifyStateChanged();
    }

    public static void SignOut()
    {
        if (instance == null || instance.isSigningOut) return;
        if (IsGuest)
        {
            instance.ExitGuestModeInternal(reSignInAfter: false);
            return;
        }
        if (!IsSignedIn) return;
        instance.StartCoroutine(instance.SignOutCoroutine(reSignInAfter: false));
    }

    public static void SwitchAccount()
    {
        EnsureInstance();
        if (instance.isSigningIn || instance.isSigningOut) return;
        if (IsSignedIn)
            instance.StartCoroutine(instance.SignOutCoroutine(reSignInAfter: true));
        else if (IsGuest)
            instance.ExitGuestModeInternal(reSignInAfter: true);
        else
            instance.BeginSignIn(forceAccountChooser: true);
    }

    public static void SyncNow()
    {
        if (instance == null || !IsSignedIn || instance.isSigningIn || instance.isSigningOut || instance.isSyncingNow) return;
        bool preserve = SceneManager.GetActiveScene().name != "start";
        instance.StartCoroutine(instance.SyncWithCloudCoroutine(preserveActiveGameplayState: preserve, silentWhenUnchanged: false, forceFullFetch: true));
    }

    /// <summary>當本機遊戲資料變更（圖鑑、背包、紀錄、金幣、題庫、暱稱）時呼叫，觸發自動備份與雲端同步。</summary>
    public static void NotifyLocalDataChanged(bool immediate = false)
    {
        if (instance == null || instance.isApplyingCloudData) return;

        if (IsGuest)
        {
            long guestTicks = Math.Max(DateTime.UtcNow.Ticks, instance.localUpdatedUtcTicks + 1);
            instance.localUpdatedUtcTicks = guestTicks;
            instance.UpdateChangedFieldTimestamps(guestTicks);
            instance.localChangeVersion++;
            instance.SaveProfileSnapshotForSub(GuestProfileId);
            return;
        }

        // 網頁授權過期時仍要保存同一帳號的離線進度，重新登入後再合併。
        if (!HasLocalProfile) return;

        long nowTicks = Math.Max(DateTime.UtcNow.Ticks, instance.localUpdatedUtcTicks + 1);
        instance.localUpdatedUtcTicks = nowTicks;
        instance.UpdateChangedFieldTimestamps(nowTicks);
        instance.localChangeVersion++;
        instance.SetPendingUpload(true);
        instance.SaveCurrentAccountLocalCache();
        instance.nextAutoSyncTime = Time.unscaledTime + (immediate ? 0.25f : AutoSyncDebounceSeconds);
        if (!NeedsWebSignIn && instance.syncState != SyncState.Syncing)
            instance.syncState = SyncState.OfflinePending;
        NotifyStateChanged();
    }

    /// <summary>供 saveCode.ClearRecords 使用：清除本機紀錄時同步登出本機階段，但不刪除雲端備份。</summary>
    public static void OnLocalRecordsClearedBySaveCode()
    {
        if (instance == null) return;
        instance.StopLoopbackListener();
        instance.ClearQueuedCallbacks();
        instance.ClearPendingAuth();
        instance.isSigningIn = false;
        instance.isSigningOut = false;
        instance.isSyncingNow = false;
        instance.hasPendingUpload = false;
        instance.lastSyncedBase = null;
        instance.localFieldTimestamps = new FieldTimestamps();
        instance.lastObservedNickname = "";
        instance.lastObservedPet = "";
        instance.lastObservedSubject = "";
        instance.nextAutoSyncTime = -1f;
        instance.nextBackgroundPollTime = -1f;
        instance.session = null;
        instance.isGuestMode = false;
        instance.syncState = SyncState.Idle;
        instance.statusMessage = "已清除本機紀錄並登出本機帳號（雲端既有備份不受影響）。";
        instance.errorMessage = "";
        instance.DeleteSavedSession();
        instance.SetGuestModeActive(false);
        instance.DeleteLocalProfileCache(GuestProfileId);
        instance.WriteActiveOwnerSub("");
        NotifyStateChanged();
    }

    public static string GetSyncBadgeText()
    {
        if (IsGuest) return "僅儲存在本機（不同步雲端）";
        if (!IsSignedIn) return "";
        switch (CurrentSyncState)
        {
            case SyncState.Syncing: return "雲端同步中…";
            case SyncState.Synced: return "雲端已同步（支援多裝置）";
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
        {
            if (IsGuestModePersisted())
                RestoreGuestSession();
            return;
        }

        isGuestMode = false;
        SetGuestModeActive(false);
        session = loaded;
#if UNITY_WEBGL && !UNITY_EDITOR
        if (NeedsWebSignIn || DateTime.UtcNow.Ticks >= session.accessTokenExpiresUtcTicks)
        {
            // Keep the last saved account profile available offline after a browser reload.
            RestoreSessionProfile();
            RequireWebSignIn();
            return;
        }
#endif
        if (IsSignedIn) RestoreSessionProfile();
        statusMessage = "正在確認 Google 雲端存檔…";
        syncState = SyncState.Syncing;
        NotifyStateChanged();
        StartCoroutine(StartupRefreshAndSyncCoroutine());
    }

    void RestoreSessionProfile()
    {
        hasPendingUpload = PlayerPrefs.GetInt(PendingKey(session.sub), 0) == 1;
        CloudSaveEnvelope cached = LoadLocalProfileCache(session.sub);
        lastSyncedBase = LoadLocalBaseCache(session.sub);
        if (lastSyncedBase == null && cached != null && cached.data != null && !hasPendingUpload)
            lastSyncedBase = CloudSaveMerger.CloneEnvelope(cached);

        if (cached != null && cached.updatedUtcTicks > 0)
            localUpdatedUtcTicks = cached.updatedUtcTicks;

        string activeOwner = ReadActiveOwnerSub();
        if (!string.Equals(activeOwner, session.sub, StringComparison.Ordinal))
        {
            if (cached != null && cached.data != null)
                ApplyEnvelopeToLiveLocal(cached, preserveActiveGameplayState: false);
            WriteActiveOwnerSub(session.sub);
        }
        else
        {
            SyncObservedFieldsAndTimestampsFrom(cached);
        }
    }

    void RestoreGuestSession()
    {
        CloudSaveEnvelope cached = LoadLocalProfileCache(GuestProfileId);
        if (cached != null && cached.updatedUtcTicks > 0)
            localUpdatedUtcTicks = cached.updatedUtcTicks;

        string activeOwner = ReadActiveOwnerSub();
        if (!string.Equals(activeOwner, GuestProfileId, StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(activeOwner))
            {
                SaveProfileSnapshotForSub(activeOwner);
                ResetActiveLocalGameData();
            }
            if (cached != null && cached.data != null)
                ApplyEnvelopeToLiveLocal(cached, preserveActiveGameplayState: false);
            WriteActiveOwnerSub(GuestProfileId);
        }
        else
        {
            SyncObservedFieldsAndTimestampsFrom(cached);
        }

        session = null;
        isGuestMode = true;
        hasPendingUpload = false;
        lastSyncedBase = null;
        nextAutoSyncTime = -1f;
        nextBackgroundPollTime = -1f;
        syncState = SyncState.Idle;
        errorMessage = "";
        statusMessage = "目前為訪客模式，進度僅儲存在本機。";
        NotifyStateChanged();
    }

    void BeginGuestSession()
    {
        if (IsSignedIn || IsGuest || isSigningIn || isSigningOut || isStartingUp || syncState == SyncState.Syncing)
            return;

        string previousOwner = ReadActiveOwnerSub();
        if (HasLocalSession)
        {
            if (string.Equals(previousOwner, session.sub, StringComparison.Ordinal))
                SaveProfileSnapshotForSub(session.sub);
            session = null;
            DeleteSavedSession();
        }

        CloudSaveEnvelope guestCache = LoadLocalProfileCache(GuestProfileId);
        if (!string.IsNullOrEmpty(previousOwner) && !string.Equals(previousOwner, GuestProfileId, StringComparison.Ordinal))
        {
            SaveProfileSnapshotForSub(previousOwner);
            ResetActiveLocalGameData();
            if (guestCache != null && guestCache.data != null)
            {
                ApplyEnvelopeToLiveLocal(guestCache, preserveActiveGameplayState: false);
                localUpdatedUtcTicks = guestCache.updatedUtcTicks;
            }
            else
            {
                localUpdatedUtcTicks = 0;
                SyncObservedFieldsAndTimestampsFrom(null);
            }
        }
        else if (string.Equals(previousOwner, GuestProfileId, StringComparison.Ordinal))
        {
            if (guestCache != null && guestCache.updatedUtcTicks > 0)
                localUpdatedUtcTicks = guestCache.updatedUtcTicks;
            SyncObservedFieldsAndTimestampsFrom(guestCache);
        }
        else
        {
            if (guestCache != null && guestCache.data != null && !HasMeaningfulLiveLocalData())
            {
                ApplyEnvelopeToLiveLocal(guestCache, preserveActiveGameplayState: false);
                localUpdatedUtcTicks = guestCache.updatedUtcTicks;
            }
            else if (HasMeaningfulLiveLocalData())
            {
                localUpdatedUtcTicks = DateTime.UtcNow.Ticks;
                SyncObservedFieldsAndTimestampsFrom(guestCache);
            }
            else
            {
                ResetActiveLocalGameData();
                localUpdatedUtcTicks = 0;
                SyncObservedFieldsAndTimestampsFrom(null);
            }
        }

        isGuestMode = true;
        hasPendingUpload = false;
        lastSyncedBase = null;
        nextAutoSyncTime = -1f;
        nextBackgroundPollTime = -1f;
        syncState = SyncState.Idle;
        errorMessage = "";
        statusMessage = "已進入訪客模式，進度僅儲存在本機。";
        WriteActiveOwnerSub(GuestProfileId);
        SetGuestModeActive(true);
        SaveProfileSnapshotForSub(GuestProfileId);
        NotifyStateChanged();
    }

    void ExitGuestModeInternal(bool reSignInAfter)
    {
        if (!isGuestMode || isSigningIn || isSigningOut) return;

        SaveProfileSnapshotForSub(GuestProfileId);
        isGuestMode = false;
        SetGuestModeActive(false);
        hasPendingUpload = false;
        lastSyncedBase = null;
        localFieldTimestamps = new FieldTimestamps();
        lastObservedNickname = "";
        lastObservedPet = "";
        lastObservedSubject = "";
        nextAutoSyncTime = -1f;
        nextBackgroundPollTime = -1f;
        ResetActiveLocalGameData();
        WriteActiveOwnerSub("");

        syncState = SyncState.Idle;
        statusMessage = reSignInAfter ? "準備登入 Google 帳號…" : "已登出訪客模式（本機訪客進度已保留）。";
        errorMessage = "";
        NotifyStateChanged();

        if (reSignInAfter)
            BeginSignIn(forceAccountChooser: true);
    }

    IEnumerator StartupRefreshAndSyncCoroutine()
    {
        isStartingUp = true;
        // 等待第一幀完成，確保所有 RuntimeInitialize 子系統建立完畢
        yield return null;

        if (!HasLocalSession)
        {
            isStartingUp = false;
            yield break;
        }

        bool tokenReady = false;
        yield return EnsureValidAccessTokenCoroutine(ok => tokenReady = ok);
        if (!HasLocalSession || isSigningIn || NeedsWebSignIn)
        {
            isStartingUp = false;
            yield break;
        }
        if (!tokenReady)
        {
            isStartingUp = false;
            if (session.driveAppDataGranted)
            {
                // 已授權的帳號在暫時離線時仍可載入本機快取，恢復連線後自動三方合併同步。
                RestoreSessionProfile();
                syncState = SyncState.OfflinePending;
                statusMessage = "離線模式：已載入本機進度，恢復連線後將自動與雲端合併同步。";
                errorMessage = "";
                NotifyStateChanged();
                yield break;
            }
            session = null;
            syncState = SyncState.Error;
            statusMessage = "";
            errorMessage = "目前無法連線確認 Google 帳號權限，請連線後重新登入。";
            NotifyStateChanged();
            yield break;
        }

        string startupSub = session.sub;
        string verifiedSub = null;
        bool userInfoNetworkOk = false;
        using (var req = UnityWebRequest.Get(UserInfoEndpoint))
        {
            req.timeout = 15;
            req.SetRequestHeader("Authorization", "Bearer " + session.accessToken);
            yield return req.SendWebRequest();
            if (!HasLocalSession || isSigningIn || !string.Equals(session.sub, startupSub, StringComparison.Ordinal))
            {
                isStartingUp = false;
                yield break;
            }
            if (req.result == UnityWebRequest.Result.Success)
            {
                userInfoNetworkOk = true;
                try { verifiedSub = JObject.Parse(req.downloadHandler.text)["sub"]?.ToString(); }
                catch (Exception) { }
            }
            else if (req.responseCode == 401)
            {
                isStartingUp = false;
#if UNITY_WEBGL && !UNITY_EDITOR
                RequireWebSignIn();
#else
                session = null;
                DeleteSavedSession();
                syncState = SyncState.Error;
                statusMessage = "";
                errorMessage = "Google 登入授權已失效，請重新登入。";
                NotifyStateChanged();
#endif
                yield break;
            }
        }

        if (userInfoNetworkOk && !string.IsNullOrWhiteSpace(verifiedSub) &&
            !string.Equals(verifiedSub, startupSub, StringComparison.Ordinal))
        {
            isStartingUp = false;
            session = null;
            DeleteSavedSession();
            syncState = SyncState.Error;
            statusMessage = "";
            errorMessage = "已儲存的 Google 登入資料與目前帳號不符，請重新登入。";
            NotifyStateChanged();
            yield break;
        }

        // 舊版登入紀錄未保存授權範圍。先用唯讀查詢確認，不必重設玩家資料。
        if (!session.driveAppDataGranted)
        {
            GoogleDriveAppDataClient.DriveResult<string> check = null;
            yield return GoogleDriveAppDataClient.FindSaveFile(session.accessToken, result => check = result);
            if (check == null || !check.ok)
            {
                isStartingUp = false;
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
        isStartingUp = false;
        bool preserve = SceneManager.GetActiveScene().name != "start";
        yield return SyncWithCloudCoroutine(preserveActiveGameplayState: preserve, silentWhenUnchanged: false, forceFullFetch: true);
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
        signInAttempt++;
        isSigningIn = true;
        errorMessage = "";
        statusMessage = "正在開啟 Google 登入畫面…";
        NotifyStateChanged();

#if UNITY_WEBGL && !UNITY_EDITOR
        pendingClientId = config.webClientId;
        GoogleAuthStartWebGL(gameObject.name, nameof(OnWebAuthToken), nameof(OnMobileAuthError),
            config.webClientId, OAuthScopes, NeedsWebSignIn ? "select_account" : "select_account consent");
#elif UNITY_ANDROID && !UNITY_EDITOR
        StartAndroidCredentialSignIn(config.webClientId);
#elif UNITY_IOS && !UNITY_EDITOR
        StartIosPkceAuth(config.iosClientId, forceAccountChooser);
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

    [Preserve]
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
            StartCoroutine(CompleteSignInWithTokenCoroutine(
                token,
                "",
                3600,
                json["scope"]?.ToString(),
                email,
                json["id_token"]?.ToString(),
                json["name"]?.ToString(),
                json["picture"]?.ToString()));
        }
        catch (Exception) { HandleAuthFailure("無法解析 Google 登入資料。"); }
    }

    [Preserve]
    public void OnAndroidRefresh(string payload)
    {
        androidRefreshPayload = payload;
        androidRefreshFinished = true;
    }

    [Preserve]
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
#if UNITY_IOS && !UNITY_EDITOR
    void StartIosPkceAuth(string clientId, bool forceAccountChooser)
    {
        string redirectUri = GoogleAuthConfig.BuildMobileRedirectUri(clientId);
        string scheme = GoogleAuthConfig.BuildReverseClientIdScheme(clientId);
        if (string.IsNullOrEmpty(redirectUri) || string.IsNullOrEmpty(scheme))
        {
            HandleAuthFailure("iOS Google OAuth Client ID 格式不正確，應以 .apps.googleusercontent.com 結尾。");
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
        GoogleAuthStartIOS(gameObject.name, nameof(OnMobileAuthRedirect), nameof(OnMobileAuthError), authUrl, scheme);
    }
#endif

    // UnitySendMessage 回呼（Android / iOS）
    [Preserve]
    public void OnMobileAuthRedirect(string redirectUrl)
    {
        HandleRedirectCallbackUrl(redirectUrl);
    }

    // UnitySendMessage 回呼（Android / iOS / WebGL）
    [Preserve]
    public void OnMobileAuthError(string message)
    {
        if (!isSigningIn) return;

        if (message == "drive_permission_required") message = DrivePermissionHint;
        HandleAuthFailure(string.IsNullOrWhiteSpace(message) ? "Google 登入已取消或失敗。" : message);
    }

    // UnitySendMessage 回呼（WebGL GIS）
    [Preserve]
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
        string grantedScopes, string expectedEmail = null,
        string fallbackIdToken = null, string fallbackName = null, string fallbackPicture = null)
    {
        if (!isSigningIn) yield break;
        int attempt = signInAttempt;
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
            if (!isSigningIn || attempt != signInAttempt) yield break;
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
        string userInfoError = null;
        using (var req = UnityWebRequest.Get(UserInfoEndpoint))
        {
            req.timeout = 15;
            req.SetRequestHeader("Authorization", "Bearer " + accessToken);
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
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
                    userInfoError = "解析 Google 使用者資料失敗：" + ex.Message;
                }
            }
            else
            {
                userInfoError = "取得 Google 使用者資料失敗：" + req.error;
            }
        }

        // 若 Android 原生登入已提供驗證過的 ID Token，當 userinfo 缺少欄位或遭舊授權範圍阻擋時可直接補齊身分資訊。
        if (!string.IsNullOrWhiteSpace(fallbackIdToken) &&
            (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(email)))
        {
            if (TryExtractClaimsFromIdToken(fallbackIdToken, out string idSub, out string idEmail, out string idName, out string idPicture))
            {
                if (string.IsNullOrWhiteSpace(sub)) sub = idSub;
                if (string.IsNullOrWhiteSpace(email)) email = idEmail;
                if (string.IsNullOrWhiteSpace(googleName)) googleName = idName;
                if (string.IsNullOrWhiteSpace(picture)) picture = idPicture;
            }
        }
        if (string.IsNullOrWhiteSpace(googleName) && !string.IsNullOrWhiteSpace(fallbackName))
            googleName = fallbackName;
        if (string.IsNullOrWhiteSpace(picture) && !string.IsNullOrWhiteSpace(fallbackPicture))
            picture = fallbackPicture;
        if (string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(expectedEmail))
            email = expectedEmail;

        if (!isSigningIn || attempt != signInAttempt) yield break;
        if (string.IsNullOrWhiteSpace(sub))
        {
            HandleAuthFailure(!string.IsNullOrWhiteSpace(userInfoError) ? userInfoError : "無法取得 Google 帳號識別碼（sub）。");
            yield break;
        }
        if (!string.IsNullOrEmpty(expectedEmail) && !string.Equals(email, expectedEmail, StringComparison.OrdinalIgnoreCase))
        {
            HandleAuthFailure("Google 授權帳號與所選帳號不一致，請重新登入。");
            yield break;
        }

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

        isGuestMode = false;
        SetGuestModeActive(false);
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
            driveFileId = (session != null && session.sub == sub) ? session.driveFileId : "",
            driveFileVersion = (session != null && session.sub == sub) ? session.driveFileVersion : 0
        };
        SaveSession(session);
        ClearPendingAuth();
        isSigningIn = false;

        statusMessage = "正在同步 Google 雲端存檔…";
        syncState = SyncState.Syncing;
        NotifyStateChanged();

        yield return ReconcileOnSignInCoroutine(previousOwner, hadLegacyLocalData);
    }

    sealed class CloudFetchBundle
    {
        public CloudSaveEnvelope envelope;
        public GoogleDriveAppDataClient.DriveFileMeta canonicalMeta;
        public List<string> duplicateFileIds = new List<string>();
        public string error;
    }

    IEnumerator ReconcileOnSignInCoroutine(string previousOwner, bool hadLegacyLocalData)
    {
        string sub = session.sub;
        bool hadLocalPending = PlayerPrefs.GetInt(PendingKey(sub), 0) == 1;
        CloudSaveEnvelope localCache = LoadLocalProfileCache(sub);
        CloudSaveEnvelope savedBase = LoadLocalBaseCache(sub);

        CloudFetchBundle fetch = null;
        yield return FetchAllCloudFilesCoroutine(result => fetch = result);

        if (!IsSignedIn) yield break;
        CloudSaveEnvelope cloudEnvelope = fetch != null ? fetch.envelope : null;
        string cloudError = fetch != null ? fetch.error : null;
        bool cloudValid = cloudEnvelope != null && cloudEnvelope.data != null;
        bool localValid = localCache != null && localCache.data != null;

        if (cloudValid)
        {
            bool localHasOfflineEdits = localValid && (hadLocalPending || localCache.updatedUtcTicks > cloudEnvelope.updatedUtcTicks);
            if (localHasOfflineEdits)
            {
                // 本機有離線進度，先套用本機快取並設定 base，再交由標準三方合併流程與雲端合併上傳。
                ApplyEnvelopeToLiveLocal(localCache, preserveActiveGameplayState: false);
                WriteActiveOwnerSub(sub);
                lastSyncedBase = savedBase;
                localUpdatedUtcTicks = localCache.updatedUtcTicks;
                SetPendingUpload(true);
                yield return SyncWithCloudCoroutine(preserveActiveGameplayState: false, silentWhenUnchanged: false, forceFullFetch: true);
                yield break;
            }

            // 雲端存檔為最新（或此裝置首次登入此帳號）→ 直接載入雲端並同步基準快照。
            ApplyEnvelopeToLiveLocal(cloudEnvelope, preserveActiveGameplayState: false);
            WriteActiveOwnerSub(sub);
            lastSyncedBase = CloudSaveMerger.CloneEnvelope(cloudEnvelope);
            SaveLocalBaseCache(sub, lastSyncedBase);
            SaveLocalProfileCache(sub, cloudEnvelope);
            localUpdatedUtcTicks = cloudEnvelope.updatedUtcTicks;
            if (fetch.canonicalMeta != null)
            {
                session.driveFileId = fetch.canonicalMeta.id ?? "";
                session.driveFileVersion = fetch.canonicalMeta.version;
                SaveSession(session);
            }
            SetPendingUpload(false);
            if (fetch.duplicateFileIds != null && fetch.duplicateFileIds.Count > 0)
            {
                // 若有多餘同名檔，透過完整同步合併清理成單一主檔。
                yield return SyncWithCloudCoroutine(preserveActiveGameplayState: false, silentWhenUnchanged: false, forceFullFetch: true);
                yield break;
            }
            syncState = SyncState.Synced;
            statusMessage = "已從 Google 雲端載入存檔（支援多裝置同步）。";
            errorMessage = "";
            nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
            NotifyStateChanged();
            yield break;
        }

        if (localValid)
        {
            // 雲端尚無存檔，但本機已有此帳號快取 → 套用並上傳雲端
            ApplyEnvelopeToLiveLocal(localCache, preserveActiveGameplayState: false);
            WriteActiveOwnerSub(sub);
            lastSyncedBase = savedBase;
            localUpdatedUtcTicks = localCache.updatedUtcTicks;
            SetPendingUpload(true);
            if (cloudError == null)
            {
                yield return SyncWithCloudCoroutine(preserveActiveGameplayState: false, silentWhenUnchanged: false, forceFullFetch: true);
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
            lastSyncedBase = null;
            localUpdatedUtcTicks = DateTime.UtcNow.Ticks;
            UpdateChangedFieldTimestamps(localUpdatedUtcTicks);
            SetPendingUpload(true);
            SaveCurrentAccountLocalCache();
            if (cloudError == null)
            {
                yield return SyncWithCloudCoroutine(preserveActiveGameplayState: false, silentWhenUnchanged: false, forceFullFetch: true);
                if (syncState == SyncState.Synced)
                {
                    statusMessage = "已將原本的本機遊戲進度綁定並備份至 Google 雲端。";
                    NotifyStateChanged();
                }
            }
            else
            {
                syncState = SyncState.OfflinePending;
                statusMessage = "已綁定本機進度，將於連線後自動備份至雲端。";
                errorMessage = cloudError;
                NotifyStateChanged();
            }
            yield break;
        }

        // 全新帳號且無舊資料 → 保持乾淨狀態，由玩家自行設定自訂暱稱
        ResetActiveLocalGameData();
        WriteActiveOwnerSub(sub);
        lastSyncedBase = null;
        localUpdatedUtcTicks = 0;
        SetPendingUpload(false);
        syncState = cloudError == null ? SyncState.Synced : SyncState.OfflinePending;
        statusMessage = cloudError == null
            ? "Google 登入成功！請設定你的玩家暱稱後開始遊戲。"
            : "Google 登入成功（雲端暫時無法連線，稍後會自動同步）。";
        errorMessage = cloudError ?? "";
        nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
        NotifyStateChanged();
    }

    // ───────────── 多裝置無衝突雲端同步核心 ─────────────

    IEnumerator SyncWithCloudCoroutine(bool preserveActiveGameplayState, bool silentWhenUnchanged, bool forceFullFetch)
    {
        if (!IsSignedIn || isSyncingNow) yield break;
        isSyncingNow = true;
        bool announcedSyncing = false;
        string writeLockToken = null;
        string syncSub = session.sub;

        bool tokenOk = false;
        yield return EnsureValidAccessTokenCoroutine(ok => tokenOk = ok);
        if (!tokenOk)
        {
            isSyncingNow = false;
            if (!IsSignedIn) yield break;
            if (!silentWhenUnchanged || hasPendingUpload)
            {
                syncState = SyncState.OfflinePending;
                errorMessage = "Google 授權已過期或離線，將於恢復連線後自動同步。";
                NotifyStateChanged();
            }
            yield break;
        }

        // 背景靜默檢查：本機無未上傳變更時，先查輕量版本號；若與上次同步完全相同則直接結束，不中斷畫面。
        if (silentWhenUnchanged && !forceFullFetch && !hasPendingUpload && !string.IsNullOrWhiteSpace(session.driveFileId))
        {
            GoogleDriveAppDataClient.DriveFileMeta remoteMeta = null;
            bool metaChecked = false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                GoogleDriveAppDataClient.DriveResult<GoogleDriveAppDataClient.DriveFileMeta> metaRes = null;
                yield return GoogleDriveAppDataClient.GetFileMetadata(session.accessToken, session.driveFileId, r => metaRes = r);
                if (metaRes != null && metaRes.unauthorized && attempt == 0)
                {
                    bool refreshed = false;
                    yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                    if (refreshed) continue;
                }
                if (metaRes != null && metaRes.ok)
                {
                    remoteMeta = metaRes.value;
                    metaChecked = true;
                }
                else if (metaRes != null && metaRes.insufficientScope)
                {
                    RequireDrivePermission();
                }
                break;
            }

            if (!IsSignedIn || !string.Equals(session.sub, syncSub, StringComparison.Ordinal))
            {
                isSyncingNow = false;
                yield break;
            }
            if (metaChecked && remoteMeta != null && remoteMeta.version > 0 &&
                remoteMeta.version == session.driveFileVersion && !hasPendingUpload)
            {
                nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
                isSyncingNow = false;
                yield break;
            }
        }

        if (!silentWhenUnchanged || hasPendingUpload)
        {
            syncState = SyncState.Syncing;
            announcedSyncing = true;
            NotifyStateChanged();
        }

        // 若本機有待上傳變更，先向協調服務取得短暫（15 秒）寫入互斥鎖，序列化多裝置同時寫入。
        bool mayWrite = hasPendingUpload || string.IsNullOrWhiteSpace(session.driveFileId);
        if (mayWrite)
        {
            GoogleAccountDeviceLock.WriteLockResult lockRes = null;
            yield return GoogleAccountDeviceLock.AcquireSyncWriteLock(syncSub, deviceId, r => lockRes = r);
            if (!IsSignedIn || !string.Equals(session.sub, syncSub, StringComparison.Ordinal))
            {
                if (lockRes != null && lockRes.acquired)
                    StartCoroutine(GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, lockRes.token));
                isSyncingNow = false;
                yield break;
            }
            if (lockRes != null && lockRes.acquired)
            {
                writeLockToken = lockRes.token;
            }
            else if (lockRes != null && lockRes.busy)
            {
                // 另一台裝置正好在寫入，短暫退讓 1.5 秒後重試，不視為錯誤。
                nextAutoSyncTime = Time.unscaledTime + 1.5f;
                if (announcedSyncing)
                {
                    syncState = SyncState.OfflinePending;
                    statusMessage = "其他裝置正在同步，稍候自動合併…";
                    NotifyStateChanged();
                }
                isSyncingNow = false;
                yield break;
            }
        }

        // 1. 讀取雲端所有同名檔案並合併（自動修復同時建檔產生的重複檔案）
        CloudFetchBundle fetch = null;
        yield return FetchAllCloudFilesCoroutine(r => fetch = r);

        if (!IsSignedIn || !string.Equals(session.sub, syncSub, StringComparison.Ordinal))
        {
            if (writeLockToken != null)
                yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
            isSyncingNow = false;
            yield break;
        }
        if (fetch == null || fetch.error != null)
        {
            if (writeLockToken != null)
                yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
            isSyncingNow = false;
            if (!silentWhenUnchanged || hasPendingUpload)
            {
                syncState = hasPendingUpload ? SyncState.OfflinePending : SyncState.Error;
                errorMessage = fetch != null ? fetch.error : "讀取雲端存檔失敗。";
                NotifyStateChanged();
            }
            yield break;
        }

        // 若本來沒有搶寫入鎖，但發現重複檔案或雲端無檔而本機有資料，補搶短鎖再寫入。
        CloudSaveEnvelope cloudEnvelope = fetch.envelope;
        bool cloudValid = cloudEnvelope != null && cloudEnvelope.data != null;
        bool hadDuplicates = fetch.duplicateFileIds != null && fetch.duplicateFileIds.Count > 0;
        bool localHasData = HasMeaningfulLiveLocalData();

        int snapshotVersion = localChangeVersion;
        bool snapshotPending = hasPendingUpload;
        CloudSaveEnvelope localSnapshot = null;
        Exception snapshotError = null;
        try
        {
            localSnapshot = BuildCurrentEnvelope();
        }
        catch (Exception ex)
        {
            snapshotError = ex;
        }
        if (snapshotError != null)
        {
            if (writeLockToken != null)
                yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
            isSyncingNow = false;
            syncState = SyncState.Error;
            errorMessage = "整理存檔資料失敗：" + snapshotError.Message;
            NotifyStateChanged();
            yield break;
        }

        // 2. 三方無衝突合併（Base / Local / Cloud）
        bool treatLocalAsDirty = snapshotPending || (!cloudValid && localHasData);
        CloudSaveEnvelope merged = CloudSaveMerger.Merge(lastSyncedBase, localSnapshot, cloudEnvelope, treatLocalAsDirty, deviceId);

        if (merged == null || merged.data == null)
        {
            if (writeLockToken != null)
                yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
            syncState = SyncState.Synced;
            statusMessage = "雲端存檔已是最新狀態。";
            errorMessage = "";
            nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
            isSyncingNow = false;
            NotifyStateChanged();
            yield break;
        }

        bool needUpload = hadDuplicates || !cloudValid || !CloudSaveMerger.AreDataEquivalent(merged.data, cloudEnvelope.data);
        bool localNeedsApply = !CloudSaveMerger.AreDataEquivalent(localSnapshot.data, merged.data);

        if (needUpload && writeLockToken == null)
        {
            GoogleAccountDeviceLock.WriteLockResult lateLock = null;
            yield return GoogleAccountDeviceLock.AcquireSyncWriteLock(syncSub, deviceId, r => lateLock = r);
            if (lateLock != null && lateLock.acquired)
            {
                writeLockToken = lateLock.token;
                // 取得鎖後重新讀取雲端並重算合併，確保鎖內「讀→合併→寫」嚴格序列化。
                CloudFetchBundle refreshedFetch = null;
                yield return FetchAllCloudFilesCoroutine(r => refreshedFetch = r);
                if (!IsSignedIn || !string.Equals(session.sub, syncSub, StringComparison.Ordinal))
                {
                    yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
                    isSyncingNow = false;
                    yield break;
                }
                if (refreshedFetch != null && refreshedFetch.error == null)
                {
                    fetch = refreshedFetch;
                    cloudEnvelope = fetch.envelope;
                    cloudValid = cloudEnvelope != null && cloudEnvelope.data != null;
                    hadDuplicates = fetch.duplicateFileIds != null && fetch.duplicateFileIds.Count > 0;
                    snapshotVersion = localChangeVersion;
                    snapshotPending = hasPendingUpload;
                    localSnapshot = BuildCurrentEnvelope();
                    treatLocalAsDirty = snapshotPending || (!cloudValid && localHasData);
                    merged = CloudSaveMerger.Merge(lastSyncedBase, localSnapshot, cloudEnvelope, treatLocalAsDirty, deviceId);
                    needUpload = hadDuplicates || !cloudValid ||
                        (merged != null && merged.data != null && !CloudSaveMerger.AreDataEquivalent(merged.data, cloudEnvelope.data));
                    localNeedsApply = merged != null && merged.data != null &&
                        !CloudSaveMerger.AreDataEquivalent(localSnapshot.data, merged.data);
                }
            }
            else if (lateLock != null && lateLock.busy)
            {
                nextAutoSyncTime = Time.unscaledTime + 1.5f;
                isSyncingNow = false;
                if (announcedSyncing)
                {
                    syncState = SyncState.OfflinePending;
                    NotifyStateChanged();
                }
                yield break;
            }
        }

        if ((needUpload || localNeedsApply) && !announcedSyncing)
        {
            syncState = SyncState.Syncing;
            announcedSyncing = true;
            NotifyStateChanged();
        }

        // 3. 若需要上傳，寫回 Google Drive 並驗證版本號（未取得 Firebase 鎖時若遇同時寫入，自動讀回修訂版本再合併）
        GoogleDriveAppDataClient.DriveFileMeta finalMeta = fetch.canonicalMeta;
        if (needUpload)
        {
            bool uploadOk = false;
            string uploadErr = null;
            yield return UploadMergedWithVerificationCoroutine(
                merged,
                cloudEnvelope,
                fetch.canonicalMeta,
                (ok, finalEnv, meta, err) =>
                {
                    uploadOk = ok;
                    if (finalEnv != null) merged = finalEnv;
                    if (meta != null) finalMeta = meta;
                    uploadErr = err;
                });

            if (!IsSignedIn || !string.Equals(session.sub, syncSub, StringComparison.Ordinal))
            {
                if (writeLockToken != null)
                    yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
                isSyncingNow = false;
                yield break;
            }

            if (!uploadOk)
            {
                if (writeLockToken != null)
                    yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);
                isSyncingNow = false;
                syncState = SyncState.OfflinePending;
                errorMessage = uploadErr ?? "上傳雲端存檔失敗，將於稍後自動重試。";
                NotifyStateChanged();
                yield break;
            }

            // 清理已被合併的重複檔案，確保 appDataFolder 永遠只有單一主檔。
            if (hadDuplicates)
            {
                for (int i = 0; i < fetch.duplicateFileIds.Count; i++)
                {
                    string dupId = fetch.duplicateFileIds[i];
                    if (string.IsNullOrWhiteSpace(dupId) || (finalMeta != null && dupId == finalMeta.id)) continue;
                    yield return GoogleDriveAppDataClient.DeleteFile(session.accessToken, dupId, null);
                }
            }
        }

        if (finalMeta != null && !string.IsNullOrWhiteSpace(finalMeta.id))
        {
            session.driveFileId = finalMeta.id;
            if (finalMeta.version > 0) session.driveFileVersion = finalMeta.version;
            SaveSession(session);
        }

        // 4. 更新基準快照並安全套用至本機（若同步期間本機又產生新操作，精準保留該增量不覆蓋！）
        lastSyncedBase = CloudSaveMerger.CloneEnvelope(merged);
        SaveLocalBaseCache(syncSub, lastSyncedBase);

        if (localChangeVersion == snapshotVersion)
        {
            if (localNeedsApply || !CloudSaveMerger.AreDataEquivalent(localSnapshot.data, merged.data))
                ApplyEnvelopeToLiveLocal(merged, preserveActiveGameplayState);
            else
                SyncObservedFieldsAndTimestampsFrom(merged);

            localUpdatedUtcTicks = merged.updatedUtcTicks;
            SaveLocalProfileCache(syncSub, merged);
            SetPendingUpload(false);
            syncState = SyncState.Synced;
            statusMessage = needUpload
                ? "已與雲端完成同步。"
                : localNeedsApply
                    ? "已從其他裝置同步最新進度。"
                    : "雲端存檔已是最新狀態。";
            errorMessage = "";
        }
        else
        {
            // 同步傳輸途中玩家又在本機操作：以「開始同步時的 localSnapshot」為基準，
            // 把剛才本機新增的增量套回已同步的 merged 上，再立即排程下一輪同步。
            CloudSaveEnvelope liveNow = BuildCurrentEnvelope();
            CloudSaveEnvelope liveMerged = CloudSaveMerger.Merge(localSnapshot, liveNow, merged, localHasPendingChanges: true, deviceId);
            ApplyEnvelopeToLiveLocal(liveMerged, preserveActiveGameplayState: true);
            localUpdatedUtcTicks = liveMerged.updatedUtcTicks;
            SaveLocalProfileCache(syncSub, liveMerged);
            SetPendingUpload(true);
            nextAutoSyncTime = Time.unscaledTime + 1.0f;
            syncState = SyncState.OfflinePending;
            statusMessage = "已合併雲端進度，等待同步最新變更…";
            errorMessage = "";
        }

        nextBackgroundPollTime = Time.unscaledTime + BackgroundPollIntervalSeconds;
        if (writeLockToken != null)
            yield return GoogleAccountDeviceLock.ReleaseSyncWriteLock(syncSub, writeLockToken);

        isSyncingNow = false;
        NotifyStateChanged();
    }

    IEnumerator FetchAllCloudFilesCoroutine(Action<CloudFetchBundle> onDone)
    {
        var bundle = new CloudFetchBundle();
        for (int attempt = 0; attempt < 2; attempt++)
        {
            GoogleDriveAppDataClient.DriveResult<List<GoogleDriveAppDataClient.DriveFileMeta>> listRes = null;
            yield return GoogleDriveAppDataClient.FindSaveFiles(session.accessToken, r => listRes = r);
            if (listRes != null && listRes.unauthorized && attempt == 0)
            {
                bool refreshed = false;
                yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                if (refreshed) continue;
            }
            if (listRes == null || !listRes.ok)
            {
                if (listRes != null && listRes.insufficientScope) RequireDrivePermission();
                bundle.error = listRes != null ? listRes.error : "查詢雲端存檔失敗。";
                onDone?.Invoke(bundle);
                yield break;
            }

            List<GoogleDriveAppDataClient.DriveFileMeta> files = listRes.value;
            if (files == null || files.Count == 0)
            {
                session.driveFileId = "";
                session.driveFileVersion = 0;
                SaveSession(session);
                onDone?.Invoke(bundle);
                yield break;
            }

            bundle.canonicalMeta = files[0];
            CloudSaveEnvelope mergedCloud = null;

            for (int i = 0; i < files.Count; i++)
            {
                GoogleDriveAppDataClient.DriveFileMeta meta = files[i];
                if (i > 0) bundle.duplicateFileIds.Add(meta.id);

                string rawJson = null;
                string dlError = null;
                yield return DownloadDriveFileWithRetryCoroutine(meta.id, (text, err) =>
                {
                    rawJson = text;
                    dlError = err;
                });

                if (dlError != null)
                {
                    bundle.error = dlError;
                    onDone?.Invoke(bundle);
                    yield break;
                }
                if (string.IsNullOrWhiteSpace(rawJson)) continue;

                CloudSaveEnvelope parsed;
                try
                {
                    parsed = JsonConvert.DeserializeObject<CloudSaveEnvelope>(rawJson);
                }
                catch (Exception ex)
                {
                    if (i == 0 && files.Count == 1)
                    {
                        bundle.error = "雲端存檔格式解析失敗：" + ex.Message;
                        onDone?.Invoke(bundle);
                        yield break;
                    }
                    continue;
                }

                if (parsed == null || parsed.data == null) continue;
                if (mergedCloud == null)
                    mergedCloud = parsed;
                else
                    mergedCloud = CloudSaveMerger.Merge(null, parsed, mergedCloud, localHasPendingChanges: true, deviceId);
            }

            bundle.envelope = mergedCloud;
            onDone?.Invoke(bundle);
            yield break;
        }
    }

    IEnumerator DownloadDriveFileWithRetryCoroutine(string fileId, Action<string, string> onDone)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            GoogleDriveAppDataClient.DriveResult<string> dlRes = null;
            yield return GoogleDriveAppDataClient.DownloadSave(session.accessToken, fileId, r => dlRes = r);
            if (dlRes != null && dlRes.unauthorized && attempt == 0)
            {
                bool refreshed = false;
                yield return ForceRefreshAccessTokenCoroutine(ok => refreshed = ok);
                if (refreshed) continue;
            }
            if (dlRes == null || !dlRes.ok)
            {
                if (dlRes != null && dlRes.insufficientScope) RequireDrivePermission();
                onDone?.Invoke(null, dlRes != null ? dlRes.error : "下載雲端存檔失敗。");
                yield break;
            }
            onDone?.Invoke(dlRes.value, null);
            yield break;
        }
    }

    IEnumerator UploadMergedWithVerificationCoroutine(
        CloudSaveEnvelope envelope,
        CloudSaveEnvelope cloudBefore,
        GoogleDriveAppDataClient.DriveFileMeta beforeMeta,
        Action<bool, CloudSaveEnvelope, GoogleDriveAppDataClient.DriveFileMeta, string> onDone)
    {
        CloudSaveEnvelope currentEnvelope = envelope;
        CloudSaveEnvelope revisionBase = cloudBefore ?? lastSyncedBase;
        string targetFileId = beforeMeta != null ? beforeMeta.id : session.driveFileId;
        long expectedPrevVersion = beforeMeta != null ? beforeMeta.version : 0;
        string expectedPrevHeadRev = beforeMeta != null ? beforeMeta.headRevisionId : "";

        for (int round = 0; round < 3; round++)
        {
            string json = JsonConvert.SerializeObject(currentEnvelope);
            GoogleDriveAppDataClient.DriveFileMeta afterMeta = null;
            string uploadErr = null;
            bool ok = false;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                GoogleDriveAppDataClient.DriveResult<GoogleDriveAppDataClient.DriveFileMeta> upRes = null;
                yield return GoogleDriveAppDataClient.UploadSaveWithMeta(session.accessToken, targetFileId, json, r => upRes = r);
                if (upRes != null && upRes.unauthorized && attempt == 0)
                {
                    bool refreshed = false;
                    yield return ForceRefreshAccessTokenCoroutine(r => refreshed = r);
                    if (refreshed) continue;
                }
                if (upRes == null || !upRes.ok)
                {
                    if (upRes != null && upRes.insufficientScope) RequireDrivePermission();
                    uploadErr = upRes != null ? upRes.error : "更新雲端存檔失敗。";
                    break;
                }
                ok = true;
                afterMeta = upRes.value;
                break;
            }

            if (!ok)
            {
                onDone?.Invoke(false, currentEnvelope, afterMeta, uploadErr);
                yield break;
            }

            if (afterMeta != null && !string.IsNullOrWhiteSpace(afterMeta.id))
                targetFileId = afterMeta.id;

            // 檢查寫入後的 Drive 版本號：若跳號（afterVersion > expectedPrevVersion + 1），代表在沒有協調鎖的情況下
            // 有另一台裝置正好在我們的 GET 與 PATCH 之間寫入，立即讀回中間修訂版本合併再寫回，確保零遺失。
            bool concurrentWriteDetected = expectedPrevVersion > 0 && afterMeta != null &&
                afterMeta.version > expectedPrevVersion + 1 &&
                !string.IsNullOrWhiteSpace(targetFileId) && round < 2;

            if (!concurrentWriteDetected)
            {
                onDone?.Invoke(true, currentEnvelope, afterMeta, null);
                yield break;
            }

            GoogleDriveAppDataClient.DriveResult<List<string>> revListRes = null;
            yield return GoogleDriveAppDataClient.ListRecentRevisionIds(session.accessToken, targetFileId, r => revListRes = r);
            if (revListRes == null || !revListRes.ok || revListRes.value == null || revListRes.value.Count == 0)
            {
                onDone?.Invoke(true, currentEnvelope, afterMeta, null);
                yield break;
            }

            bool mergedMissedRevision = false;
            int startIndex = !string.IsNullOrWhiteSpace(expectedPrevHeadRev)
                ? revListRes.value.IndexOf(expectedPrevHeadRev) + 1
                : Math.Max(0, revListRes.value.Count - 4);
            if (startIndex < 0) startIndex = Math.Max(0, revListRes.value.Count - 4);

            for (int rIdx = startIndex; rIdx < revListRes.value.Count; rIdx++)
            {
                string revId = revListRes.value[rIdx];
                if (string.IsNullOrWhiteSpace(revId) ||
                    string.Equals(revId, afterMeta.headRevisionId, StringComparison.Ordinal))
                    continue;

                GoogleDriveAppDataClient.DriveResult<string> revDl = null;
                yield return GoogleDriveAppDataClient.DownloadRevision(session.accessToken, targetFileId, revId, r => revDl = r);
                if (revDl == null || !revDl.ok || string.IsNullOrWhiteSpace(revDl.value)) continue;

                try
                {
                    CloudSaveEnvelope missed = JsonConvert.DeserializeObject<CloudSaveEnvelope>(revDl.value);
                    if (missed != null && missed.data != null &&
                        !string.Equals(missed.writeToken, currentEnvelope.writeToken, StringComparison.Ordinal))
                    {
                        // 以 cloudBefore（尚未包含 missed 增量、但已包含先前雲端狀態的共同祖先）為基準，避免重複累加。
                        currentEnvelope = CloudSaveMerger.Merge(revisionBase, currentEnvelope, missed, localHasPendingChanges: true, deviceId);
                        revisionBase = missed;
                        mergedMissedRevision = true;
                    }
                }
                catch { }
            }

            if (!mergedMissedRevision)
            {
                onDone?.Invoke(true, currentEnvelope, afterMeta, null);
                yield break;
            }

            expectedPrevVersion = afterMeta.version;
            expectedPrevHeadRev = afterMeta.headRevisionId;
        }

        onDone?.Invoke(true, currentEnvelope, null, null);
    }

    // ───────────── 登出與切換帳號 ─────────────

    IEnumerator SignOutCoroutine(bool reSignInAfter)
    {
        isSigningOut = true;
        statusMessage = "正在同步並登出…";
        errorMessage = "";
        NotifyStateChanged();

        if (IsSignedIn)
        {
            float waitDeadline = Time.realtimeSinceStartup + 15f;
            while (isSyncingNow && Time.realtimeSinceStartup < waitDeadline)
                yield return null;

            SaveCurrentAccountLocalCache();
            if (hasPendingUpload)
                yield return SyncWithCloudCoroutine(preserveActiveGameplayState: true, silentWhenUnchanged: false, forceFullFetch: true);

            // 登出與切換帳號只清除本機登入狀態，不撤銷其他裝置的 Google 授權。
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var bridge = new AndroidJavaClass("com.importantproject2d.googleauth.GoogleAuthBridge"))
                    bridge.CallStatic("clearCredentialState");
            }
            catch { }
#endif
        }

        hasPendingUpload = false;
        lastSyncedBase = null;
        localFieldTimestamps = new FieldTimestamps();
        lastObservedNickname = "";
        lastObservedPet = "";
        lastObservedSubject = "";
        nextAutoSyncTime = -1f;
        nextBackgroundPollTime = -1f;
        session = null;
        DeleteSavedSession();
        ResetActiveLocalGameData();
        WriteActiveOwnerSub("");

        isSigningOut = false;
        syncState = SyncState.Idle;
        statusMessage = reSignInAfter ? "準備切換 Google 帳號…" : "已登出 Google 帳號。";
        errorMessage = "";
        NotifyStateChanged();

        if (reSignInAfter)
            BeginSignIn(forceAccountChooser: true);
    }

    // ───────────── Token 刷新 ─────────────

#if UNITY_WEBGL && !UNITY_EDITOR
    // GIS 的權杖到期或被拒絕後，必須等使用者再次點擊登入，不能從背景同步開啟彈窗。
    void RequireWebSignIn()
    {
        if (!HasLocalSession) return;
        if (!NeedsWebSignIn)
        {
            session.accessToken = "";
            session.accessTokenExpiresUtcTicks = 0;
            SaveSession(session);
        }
        nextAutoSyncTime = nextBackgroundPollTime = -1f;
        syncState = SyncState.Error;
        statusMessage = "";
        errorMessage = "Google 授權已失效。請重新登入原帳號，繼續同步本機進度。";
        NotifyStateChanged();
    }
#endif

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
        // 若是透過 Android 原生 Credential Manager 登入（無 refresh_token），由 Play Services 靜默刷新；
        // 若是透過瀏覽器 PKCE 登入（有 refresh_token），走下方標準 OAuth refresh_token 流程。
        if (HasLocalSession && string.IsNullOrWhiteSpace(session.refreshToken))
        {
            yield return RefreshAndroidAccessToken(onResult);
            yield break;
        }
#endif
        if (!HasLocalSession || string.IsNullOrWhiteSpace(session.refreshToken))
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            RequireWebSignIn();
#endif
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

    void UpdateChangedFieldTimestamps(long nowTicks)
    {
        if (localFieldTimestamps == null) localFieldTimestamps = new FieldTimestamps();
        string curNickname = PlayerNickname.Current ?? "";
        string curPet = PlayerPrefs.GetString(petSystem.SaveKey, "") ?? "";
        string curSubject = PlayerPrefs.HasKey("question_subjects")
            ? PlayerPrefs.GetString("question_subjects", "全部科目")
            : PlayerPrefs.GetString("question_subject", "全部科目");
        if (string.IsNullOrWhiteSpace(curSubject)) curSubject = "全部科目";

        if (!string.Equals(curNickname, lastObservedNickname, StringComparison.Ordinal))
        {
            localFieldTimestamps.nicknameTicks = nowTicks;
            lastObservedNickname = curNickname;
        }
        if (!string.Equals(curPet, lastObservedPet, StringComparison.Ordinal))
        {
            localFieldTimestamps.petTicks = nowTicks;
            lastObservedPet = curPet;
        }
        if (!string.Equals(curSubject, lastObservedSubject, StringComparison.Ordinal))
        {
            localFieldTimestamps.subjectTicks = nowTicks;
            lastObservedSubject = curSubject;
        }
    }

    void SyncObservedFieldsAndTimestampsFrom(CloudSaveEnvelope envelope)
    {
        lastObservedNickname = PlayerNickname.Current ?? "";
        lastObservedPet = PlayerPrefs.GetString(petSystem.SaveKey, "") ?? "";
        string curSubject = PlayerPrefs.HasKey("question_subjects")
            ? PlayerPrefs.GetString("question_subjects", "全部科目")
            : PlayerPrefs.GetString("question_subject", "全部科目");
        lastObservedSubject = string.IsNullOrWhiteSpace(curSubject) ? "全部科目" : curSubject;

        long fallbackTicks = envelope != null ? envelope.updatedUtcTicks : localUpdatedUtcTicks;
        FieldTimestamps src = envelope != null ? envelope.fieldTimestamps : null;
        localFieldTimestamps = new FieldTimestamps
        {
            nicknameTicks = src != null && src.nicknameTicks > 0 ? src.nicknameTicks : fallbackTicks,
            petTicks = src != null && src.petTicks > 0 ? src.petTicks : fallbackTicks,
            subjectTicks = src != null && src.subjectTicks > 0 ? src.subjectTicks : fallbackTicks
        };
    }

    CloudSaveEnvelope BuildCurrentEnvelope()
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        if (localUpdatedUtcTicks > 0) nowTicks = localUpdatedUtcTicks;
        if (localFieldTimestamps == null) localFieldTimestamps = new FieldTimestamps();
        return new CloudSaveEnvelope
        {
            schemaVersion = 2,
            googleSub = session != null ? session.sub : "",
            revision = lastSyncedBase != null ? lastSyncedBase.revision : 0,
            lastWriterDeviceId = deviceId ?? "",
            updatedUtcTicks = nowTicks,
            updatedIso = new DateTime(nowTicks, DateTimeKind.Utc).ToString("o"),
            fieldTimestamps = new FieldTimestamps
            {
                nicknameTicks = localFieldTimestamps.nicknameTicks > 0 ? localFieldTimestamps.nicknameTicks : nowTicks,
                petTicks = localFieldTimestamps.petTicks > 0 ? localFieldTimestamps.petTicks : nowTicks,
                subjectTicks = localFieldTimestamps.subjectTicks > 0 ? localFieldTimestamps.subjectTicks : nowTicks
            },
            data = saveCode.Collect()
        };
    }

    void ApplyEnvelopeToLiveLocal(CloudSaveEnvelope envelope, bool preserveActiveGameplayState = false)
    {
        if (envelope == null || envelope.data == null) return;
        isApplyingCloudData = true;
        try
        {
            saveCode.SaveData d = envelope.data;
            if (!preserveActiveGameplayState)
            {
                InfinitePracticeMode.ClearOutdoorHunt();
                createMonster.monstersPos.Clear();
                PlayerPrefs.DeleteKey(backpack.PendingStampsKey);
            }

            string incomingCustomJson = d.customQuestions ?? "";
            string currentCustomJson = CustomQuestionBankStore.ReadPersistentDataJson() ?? "";
            if (!string.Equals(incomingCustomJson, currentCustomJson, StringComparison.Ordinal))
                CustomQuestionBankStore.ReplacePersistentDataJson(incomingCustomJson);

            PlayerPrefs.SetInt(InfinitePracticeMode.CoinSaveKey, Mathf.Max(0, d.coins));
            string subj = string.IsNullOrWhiteSpace(d.subjectSelection) ? "全部科目" : d.subjectSelection;
            string legacySubj = string.IsNullOrWhiteSpace(d.legacySubjectSelection) ? subj : d.legacySubjectSelection;
            PlayerPrefs.SetString("question_subjects", subj);
            PlayerPrefs.SetString("question_subject", legacySubj);
            PlayerPrefs.SetString("monster_dex", d.dex ?? "");
            PlayerPrefs.SetString("question_history", d.history ?? "");
            if (!preserveActiveGameplayState)
                PlayerPrefs.DeleteKey(questionHistory.CorrectCountsSaveKey);
            questionHistory.CountFromHistoryString(d.history ?? "", out int historyCorrect, out int historyAnswered);
            int restoredCorrect = Mathf.Max(Mathf.Max(0, d.totalCorrect), historyCorrect);
            int restoredAnswered = Mathf.Max(Mathf.Max(0, d.totalAnswered), Mathf.Max(historyAnswered, restoredCorrect));
            PlayerPrefs.SetInt(questionHistory.TotalCorrectSaveKey, restoredCorrect);
            PlayerPrefs.SetInt(questionHistory.TotalAnsweredSaveKey, restoredAnswered);
            PlayerPrefs.SetString("backpack_monsters", d.backpack ?? "");
            PlayerPrefs.SetString(petSystem.SaveKey, d.pet ?? "");

            if (!string.IsNullOrWhiteSpace(d.nickname))
                PlayerNickname.TrySave(d.nickname, out _);
            else if (!preserveActiveGameplayState)
                PlayerNickname.Clear();
            PlayerNickname.RestoreAccountCreatedUtcTicks(d.version >= 5 ? d.accountCreatedUtcTicks : 0, d.history);

            PlayerPrefs.Save();
            InfinitePracticeMode.ReloadFromPrefs();
            backpack.ReloadFromPrefs();
            questionHistory.ReloadFromPrefs();
            monsterBook.ReloadFromPrefs();
            petSystem.ReloadFromPrefs();
            homeSubjectSelector.ReloadFromPrefs(closeMenus: !preserveActiveGameplayState);
            if (!preserveActiveGameplayState)
                startScreen.ClearPlayerInputs();
            SyncObservedFieldsAndTimestampsFrom(envelope);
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
    static string GuestModeFilePath => Path.Combine(AccountsDir, "guest_mode.txt");

    static string ProfileCachePath(string sub) =>
        Path.Combine(AccountsDir, "profile_" + ShortHash(sub) + ".json");

    static string BaseCachePath(string sub) =>
        Path.Combine(AccountsDir, "base_" + ShortHash(sub) + ".json");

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
                        !string.Equals(env.googleSub, "guest_backup", StringComparison.Ordinal) &&
                        !string.Equals(env.googleSub, GuestProfileId, StringComparison.Ordinal))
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

    void DeleteLocalProfileCache(string sub)
    {
        if (string.IsNullOrWhiteSpace(sub)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        PlayerPrefs.DeleteKey(WebProfilePrefix + ShortHash(sub));
        PlayerPrefs.Save();
#else
        try
        {
            string path = ProfileCachePath(sub);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
#endif
    }

    bool IsGuestModePersisted()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return PlayerPrefs.GetInt(WebGuestModePrefsKey, 0) == 1;
#else
        try { return File.Exists(GuestModeFilePath) && File.ReadAllText(GuestModeFilePath, Encoding.UTF8).Trim() == "1"; }
        catch { return false; }
#endif
    }

    void SetGuestModeActive(bool active)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (active) PlayerPrefs.SetInt(WebGuestModePrefsKey, 1);
        else PlayerPrefs.DeleteKey(WebGuestModePrefsKey);
        PlayerPrefs.Save();
#else
        try
        {
            if (active)
            {
                Directory.CreateDirectory(AccountsDir);
                File.WriteAllText(GuestModeFilePath, "1", new UTF8Encoding(false));
            }
            else if (File.Exists(GuestModeFilePath))
            {
                File.Delete(GuestModeFilePath);
            }
        }
        catch { }
#endif
    }

    void SaveLocalBaseCache(string sub, CloudSaveEnvelope envelope)
    {
        if (string.IsNullOrWhiteSpace(sub) || envelope == null) return;
        try
        {
            string json = JsonConvert.SerializeObject(envelope);
#if UNITY_WEBGL && !UNITY_EDITOR
            PlayerPrefs.SetString(WebBasePrefix + ShortHash(sub), json);
            PlayerPrefs.Save();
#else
            Directory.CreateDirectory(AccountsDir);
            File.WriteAllText(BaseCachePath(sub), json, new UTF8Encoding(false));
#endif
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[GoogleAuth] 寫入本機同步基準快取失敗：" + ex.Message);
        }
    }

    CloudSaveEnvelope LoadLocalBaseCache(string sub)
    {
        if (string.IsNullOrWhiteSpace(sub)) return null;
        try
        {
            string json;
#if UNITY_WEBGL && !UNITY_EDITOR
            json = PlayerPrefs.GetString(WebBasePrefix + ShortHash(sub), "");
#else
            string path = BaseCachePath(sub);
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
        signInAttempt++;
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
#if UNITY_WEBGL && !UNITY_EDITOR
        GoogleAuthCancelWebGL();
#endif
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

    static bool TryExtractClaimsFromIdToken(string jwt, out string sub, out string email, out string name, out string picture)
    {
        sub = email = name = picture = "";
        if (string.IsNullOrWhiteSpace(jwt)) return false;
        try
        {
            string[] parts = jwt.Split('.');
            if (parts.Length < 2) return false;
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            int mod = payload.Length % 4;
            if (mod == 2) payload += "==";
            else if (mod == 3) payload += "=";
            else if (mod != 0) return false;
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            JObject obj = JObject.Parse(json);
            sub = obj["sub"]?.ToString() ?? "";
            email = obj["email"]?.ToString() ?? "";
            name = obj["name"]?.ToString() ?? "";
            picture = obj["picture"]?.ToString() ?? "";
            return !string.IsNullOrWhiteSpace(sub);
        }
        catch
        {
            return false;
        }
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
