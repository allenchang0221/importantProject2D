package com.importantproject2d.googleauth;

import android.app.Activity;
import android.accounts.Account;
import android.content.Intent;
import android.os.Bundle;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.CustomCredential;
import androidx.credentials.exceptions.GetCredentialException;
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;
import com.google.android.gms.auth.api.identity.Identity;
import com.google.android.gms.auth.api.identity.AuthorizationRequest;
import com.google.android.gms.auth.api.identity.AuthorizationResult;
import com.google.android.gms.common.api.Scope;
import java.util.Collections;
import org.json.JSONObject;

public class GoogleCredentialActivity extends Activity {
    private static final int AUTHORIZE = 4312;
    private static final String DRIVE_SCOPE = "https://www.googleapis.com/auth/drive.appdata";
    private String receiver, callback, error, email;
    private boolean completed;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        receiver = getIntent().getStringExtra("receiver");
        callback = getIntent().getStringExtra("callback");
        error = getIntent().getStringExtra("error");
        email = getIntent().getStringExtra("email");
        if (state != null) {
            email = state.getString("email");
            return;
        }
        if (getIntent().getBooleanExtra("refresh", false)) {
            authorize(false);
            return;
        }
        try {
            String webId = getIntent().getStringExtra("webId");
            GetSignInWithGoogleOption option = new GetSignInWithGoogleOption.Builder(webId).build();
            GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
            CredentialManager.create(this).getCredentialAsync(this, request, null, androidx.core.content.ContextCompat.getMainExecutor(this),
                new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                    @Override public void onResult(GetCredentialResponse response) {
                        try {
                            if (!(response.getCredential() instanceof CustomCredential))
                                throw new IllegalStateException("Unexpected credential");
                            CustomCredential credential = (CustomCredential) response.getCredential();
                            if (!GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(credential.getType()))
                                throw new IllegalStateException("Unexpected credential type");
                            email = GoogleIdTokenCredential.createFrom(credential.getData()).getId();
                            authorize(true);
                        } catch (Exception e) { fail("無法讀取 Google 帳號，請重試。"); }
                    }
                    @Override public void onError(GetCredentialException e) {
                        fail("Google 登入已取消或失敗：" + e.getType());
                    }
                });
        } catch (Exception e) { fail("無法啟動 Google 登入。"); }
    }

    private void authorize(boolean interactive) {
        if (email == null || email.isEmpty()) { fail("請重新登入 Google。"); return; }
        try {
            AuthorizationRequest request = AuthorizationRequest.builder()
                .setAccount(new Account(email, "com.google"))
                .setRequestedScopes(Collections.singletonList(new Scope(DRIVE_SCOPE)))
                .build();
            Identity.getAuthorizationClient(this).authorize(request)
                .addOnSuccessListener(result -> {
                    if (result.hasResolution()) {
                        if (!interactive) { fail("drive_permission_required"); return; }
                        try { startIntentSenderForResult(result.getPendingIntent().getIntentSender(), AUTHORIZE, null, 0, 0, 0); }
                        catch (Exception e) { fail("無法開啟 Google 雲端授權。"); }
                    } else complete(result);
                })
                .addOnFailureListener(e -> fail("Google 雲端授權失敗，請重試。"));
        } catch (Exception e) { fail("Google 雲端授權失敗。"); }
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("email", email);
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != AUTHORIZE) return;
        if (result != RESULT_OK || data == null) { fail("已取消 Google 雲端授權。"); return; }
        try { complete(Identity.getAuthorizationClient(this).getAuthorizationResultFromIntent(data)); }
        catch (Exception e) { fail("無法取得 Google 雲端授權。"); }
    }

    private void complete(AuthorizationResult result) {
        if (!result.getGrantedScopes().contains(DRIVE_SCOPE)) {
            fail("drive_permission_required"); return;
        }
        if (result.getAccessToken() == null || result.getAccessToken().isEmpty()) {
            fail("未取得 Google 存取權杖，請重新登入。"); return;
        }
        try {
            JSONObject payload = new JSONObject();
            payload.put("access_token", result.getAccessToken());
            payload.put("scope", android.text.TextUtils.join(" ", result.getGrantedScopes()));
            payload.put("email", email);
            GoogleAuthBridge.sendUnityMessage(receiver, callback, payload.toString());
            completed = true;
            finish();
        } catch (Exception e) { fail("無法回傳 Google 登入結果。"); }
    }

    private void fail(String message) {
        if (completed) return;
        completed = true;
        GoogleAuthBridge.sendUnityMessage(receiver, error, message);
        finish();
    }
}
