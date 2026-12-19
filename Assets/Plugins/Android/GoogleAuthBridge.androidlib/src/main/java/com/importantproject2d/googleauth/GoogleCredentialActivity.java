package com.importantproject2d.googleauth;

import android.accounts.Account;
import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.text.TextUtils;
import android.util.Log;
import android.view.View;
import android.view.Window;
import androidx.core.content.ContextCompat;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;
import androidx.credentials.exceptions.NoCredentialException;
import com.google.android.gms.auth.api.identity.AuthorizationRequest;
import com.google.android.gms.auth.api.identity.AuthorizationResult;
import com.google.android.gms.auth.api.identity.Identity;
import com.google.android.gms.common.api.ApiException;
import com.google.android.gms.common.api.CommonStatusCodes;
import com.google.android.gms.common.api.Scope;
import com.google.android.libraries.identity.googleid.GetGoogleIdOption;
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;
import java.util.Arrays;
import java.util.List;
import org.json.JSONObject;

public class GoogleCredentialActivity extends Activity {
    private static final String TAG = "GoogleAuth";
    private static final int AUTHORIZE = 4312;
    private static final String DRIVE_SCOPE = "https://www.googleapis.com/auth/drive.appdata";


    private String receiver, callback, error, email, idToken, displayName, pictureUrl;
    private boolean refreshMode;
    private boolean flowStarted;
    private boolean awaitingAuthorizeResult;
    private boolean completed;

    @Override
    public void onCreate(Bundle state) {
        super.onCreate(state);
        receiver = getIntent().getStringExtra("receiver");
        callback = getIntent().getStringExtra("callback");
        error = getIntent().getStringExtra("error");
        email = getIntent().getStringExtra("email");
        refreshMode = getIntent().getBooleanExtra("refresh", false);

        if (state != null) {
            email = state.getString("email", email);
            idToken = state.getString("idToken", "");
            displayName = state.getString("displayName", "");
            pictureUrl = state.getString("pictureUrl", "");
            awaitingAuthorizeResult = state.getBoolean("awaitingAuthorizeResult", false);
            if (awaitingAuthorizeResult) {
                flowStarted = true;
                return;
            }
        }

        if (refreshMode) {
            flowStarted = true;
            authorize(false);
            return;
        }

        scheduleCredentialSignIn();
    }

    private void scheduleCredentialSignIn() {
        if (flowStarted || completed) return;
        flowStarted = true;
        Window window = getWindow();
        View decor = window != null ? window.getDecorView() : null;
        if (decor != null) {
            decor.post(this::startCredentialSignIn);
        } else {
            startCredentialSignIn();
        }
    }

    private void startCredentialSignIn() {
        if (completed || isFinishing() || isDestroyed()) return;
        try {
            String webId = getIntent().getStringExtra("webId");
            if (webId == null || webId.trim().isEmpty()) {
                fail("未設定 Web Client ID，無法啟動 Android Google 登入。");
                return;
            }
            GetSignInWithGoogleOption option = new GetSignInWithGoogleOption.Builder(webId.trim()).build();
            GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
            requestCredential(request, webId.trim(), true);
        } catch (Exception e) {
            Log.e(TAG, "Failed to start CredentialManager sign-in", e);
            fail("無法啟動 Google 原生登入：" + describeException(e));
        }
    }

    private void requestCredential(GetCredentialRequest request, String webId, boolean allowAccountFallback) {
        if (completed || isFinishing() || isDestroyed()) return;
        try {
            CredentialManager.create(this).getCredentialAsync(
                this,
                request,
                null,
                ContextCompat.getMainExecutor(this),
                new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                    @Override
                    public void onResult(GetCredentialResponse response) {
                        if (completed) return;
                        try {
                            if (response == null || !(response.getCredential() instanceof CustomCredential))
                                throw new IllegalStateException("Google did not return a custom credential");
                            CustomCredential credential = (CustomCredential) response.getCredential();
                            if (!GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(credential.getType()))
                                throw new IllegalStateException("Unexpected credential type: " + credential.getType());
                            GoogleIdTokenCredential googleCred = GoogleIdTokenCredential.createFrom(credential.getData());
                            email = googleCred.getEmail();
                            idToken = googleCred.getIdToken() != null ? googleCred.getIdToken() : "";
                            displayName = googleCred.getDisplayName() != null ? googleCred.getDisplayName() : "";
                            pictureUrl = googleCred.getProfilePictureUri() != null
                                ? googleCred.getProfilePictureUri().toString()
                                : "";
                            authorize(true);
                        } catch (Exception e) {
                            Log.e(TAG, "Failed to parse GoogleIdTokenCredential", e);
                            fail("無法讀取 Google 帳號資料：" + describeException(e));
                        }
                    }

                    @Override
                    public void onError(GetCredentialException e) {
                        if (completed) return;
                        if (e instanceof GetCredentialCancellationException) {
                            fail("已取消 Google 登入。");
                            return;
                        }
                        if (allowAccountFallback && e instanceof NoCredentialException) {
                            Log.i(TAG, "No credential found for the explicit Google sign-in button; showing all device accounts.");
                            requestAnyGoogleAccount(webId);
                            return;
                        }
                        Log.e(TAG, "CredentialManager getCredential failed: " + e.getType(), e);
                        if (e instanceof NoCredentialException) {
                            fail("手機找不到可用的 Google 帳號。請先在 Android 設定加入 Google 帳號，並更新 Google Play 服務後重試。");
                        } else {
                            fail("Google 原生登入失敗（" + e.getType() + "）：" + describeException(e));
                        }
                    }
                });
        } catch (Exception e) {
            Log.e(TAG, "CredentialManager request failed", e);
            fail("無法啟動 Google 帳號選擇：" + describeException(e));
        }
    }

    private void requestAnyGoogleAccount(String webId) {
        if (completed || isFinishing() || isDestroyed()) return;
        try {
            GetGoogleIdOption option = new GetGoogleIdOption.Builder()
                .setFilterByAuthorizedAccounts(false)
                .setServerClientId(webId)
                .setAutoSelectEnabled(false)
                .build();
            GetCredentialRequest request = new GetCredentialRequest.Builder()
                .addCredentialOption(option)
                .build();
            requestCredential(request, webId, false);
        } catch (Exception e) {
            Log.e(TAG, "Failed to start Google account fallback", e);
            fail("無法列出手機上的 Google 帳號：" + describeException(e));
        }
    }

    private static boolean isCanceled(Exception e) {
        return e instanceof java.util.concurrent.CancellationException
            || (e instanceof ApiException && ((ApiException) e).getStatusCode() == CommonStatusCodes.CANCELED);
    }

    private void authorize(boolean interactive) {
        if (email == null || email.isEmpty()) {
            fail("請重新登入 Google。");
            return;
        }
        try {
            // 必須同時要求 openid / email / profile 與 drive.appdata，
            // 否則 Google userinfo 端點無法驗證身分與信箱。
            List<Scope> scopes = Arrays.asList(
                new Scope("openid"),
                new Scope("email"),
                new Scope("profile"),
                new Scope(DRIVE_SCOPE)
            );
            AuthorizationRequest request = AuthorizationRequest.builder()
                .setAccount(new Account(email, "com.google"))
                .setRequestedScopes(scopes)
                .build();
            Identity.getAuthorizationClient(this).authorize(request)
                .addOnSuccessListener(result -> {
                    if (result.hasResolution()) {
                        if (!interactive) {
                            fail("drive_permission_required");
                            return;
                        }
                        try {
                            awaitingAuthorizeResult = true;
                            startIntentSenderForResult(result.getPendingIntent().getIntentSender(), AUTHORIZE, null, 0, 0, 0);
                        } catch (Exception e) {
                            awaitingAuthorizeResult = false;
                            Log.e(TAG, "Failed to launch authorization resolution", e);
                            fail("無法開啟 Google 雲端授權：" + describeException(e));
                        }
                    } else {
                        complete(result);
                    }
                })
                .addOnCanceledListener(() -> fail("已取消 Google 雲端授權。"))
                .addOnFailureListener(e -> {
                    if (isCanceled(e)) {
                        fail("已取消 Google 雲端授權。");
                        return;
                    }
                    Log.e(TAG, "AuthorizationClient authorize failed", e);
                    if (interactive) {
                        fail("Google 雲端授權失敗：" + describeException(e));
                    } else {
                        fail("Google 雲端授權失敗：" + describeException(e));
                    }
                });
        } catch (Exception e) {
            Log.e(TAG, "AuthorizationClient request exception", e);
            if (interactive) {
                fail("Google 雲端授權例外：" + describeException(e));
            } else {
                fail("Google 雲端授權失敗：" + describeException(e));
            }
        }
    }

    @Override
    protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("email", email);
        state.putString("idToken", idToken);
        state.putString("displayName", displayName);
        state.putString("pictureUrl", pictureUrl);
        state.putBoolean("awaitingAuthorizeResult", awaitingAuthorizeResult);
    }

    @Override
    protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != AUTHORIZE || completed) return;
        awaitingAuthorizeResult = false;
        if (result == RESULT_CANCELED) {
            fail("已取消 Google 雲端授權。");
            return;
        }
        if (result != RESULT_OK || data == null) {
            fail("未收到 Google 雲端授權結果，請重試。");
            return;
        }
        try {
            complete(Identity.getAuthorizationClient(this).getAuthorizationResultFromIntent(data));
        } catch (Exception e) {
            if (isCanceled(e)) {
                fail("已取消 Google 雲端授權。");
                return;
            }
            Log.e(TAG, "getAuthorizationResultFromIntent failed", e);
            fail("無法取得 Google 雲端授權：" + describeException(e));
        }
    }

    @Override
    protected void onDestroy() {
        if (!completed && isFinishing()) {
            fail("已取消 Google 登入。");
        }
        super.onDestroy();
    }

    private void complete(AuthorizationResult result) {
        if (completed) return;
        if (result == null) {
            fail("未收到 Google 授權結果。");
            return;
        }
        List<String> granted = result.getGrantedScopes();
        if (granted == null || !granted.contains(DRIVE_SCOPE)) {
            fail("drive_permission_required");
            return;
        }
        if (result.getAccessToken() == null || result.getAccessToken().isEmpty()) {
            fail("未取得 Google 存取權杖。");
            return;
        }
        try {
            JSONObject payload = new JSONObject();
            payload.put("access_token", result.getAccessToken());
            payload.put("scope", TextUtils.join(" ", granted));
            payload.put("email", email != null ? email : "");
            if (idToken != null && !idToken.isEmpty()) payload.put("id_token", idToken);
            if (displayName != null && !displayName.isEmpty()) payload.put("name", displayName);
            if (pictureUrl != null && !pictureUrl.isEmpty()) payload.put("picture", pictureUrl);
            completed = true;
            GoogleAuthBridge.sendUnityMessage(receiver, callback, payload.toString());
            finish();
        } catch (Exception e) {
            Log.e(TAG, "Failed to build Unity auth payload", e);
            fail("無法回傳 Google 登入結果。");
        }
    }


    private void fail(String message) {
        if (completed) return;
        completed = true;
        GoogleAuthBridge.sendUnityMessage(receiver, error, message);
        if (!isFinishing()) finish();
    }

    private static String describeException(Exception e) {
        if (e == null) return "unknown";
        if (e instanceof ApiException) {
            ApiException api = (ApiException) e;
            if (api.getStatusCode() == CommonStatusCodes.DEVELOPER_ERROR) {
                return "Google Android 用戶端設定不符。請確認 Google Cloud Console 中 Android 用戶端的套件名稱與此 APK 簽章 SHA-1。";
            }
            return "code=" + api.getStatusCode() + " " + api.getMessage();
        }
        return e.getMessage() != null ? e.getMessage() : e.getClass().getSimpleName();
    }
}
