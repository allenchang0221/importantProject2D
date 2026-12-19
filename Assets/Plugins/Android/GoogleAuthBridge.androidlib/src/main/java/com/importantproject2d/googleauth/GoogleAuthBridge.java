package com.importantproject2d.googleauth;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import androidx.core.content.ContextCompat;
import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.exceptions.ClearCredentialException;

public final class GoogleAuthBridge {
    private static volatile String receiverObject = "";
    private static volatile String redirectCallback = "OnMobileAuthRedirect";
    private static volatile String errorCallback = "OnMobileAuthError";

    private GoogleAuthBridge() {}

    public static void startAuth(String receiver, String callbackMethod, String errorMethod, String authUrl) {
        receiverObject = receiver != null ? receiver : "";
        redirectCallback = callbackMethod != null ? callbackMethod : "OnMobileAuthRedirect";
        errorCallback = errorMethod != null ? errorMethod : "OnMobileAuthError";

        final Activity activity = getUnityActivity();
        if (activity == null) {
            sendError("找不到目前執行中的 Android Activity。");
            return;
        }

        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(authUrl));
                    // 啟用 Chrome Custom Tabs（若裝置支援），否則自動退回預設瀏覽器，無須額外 AndroidX 相依套件
                    Bundle extras = new Bundle();
                    extras.putBinder("android.support.customtabs.extra.SESSION", null);
                    intent.putExtras(extras);
                    intent.putExtra("android.support.customtabs.extra.TITLE_VISIBILITY", 1);
                    activity.startActivity(intent);
                } catch (Exception e) {
                    sendError("無法開啟瀏覽器進行 Google 登入：" + e.getMessage());
                }
            }
        });
    }

    public static void startCredential(final String receiver, final String callback, final String error,
                                       final String webId, final String email, final boolean refresh) {
        final Activity activity = getUnityActivity();
        if (activity == null) {
            sendUnityMessage(receiver, error, "找不到 Android Activity。");
            return;
        }
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    Intent intent = new Intent(activity, GoogleCredentialActivity.class);
                    intent.putExtra("receiver", receiver);
                    intent.putExtra("callback", callback);
                    intent.putExtra("error", error);
                    intent.putExtra("webId", webId);
                    intent.putExtra("email", email);
                    intent.putExtra("refresh", refresh);
                    activity.startActivity(intent);
                } catch (Exception e) {
                    sendUnityMessage(receiver, error, "fallback_pkce:無法啟動 Google 原生登入：" + e.getMessage());
                }
            }
        });
    }

    public static void clearCredentialState() {
        final Activity activity = getUnityActivity();
        if (activity == null) return;
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    CredentialManager.create(activity).clearCredentialStateAsync(
                        new ClearCredentialStateRequest(),
                        null,
                        ContextCompat.getMainExecutor(activity),
                        new CredentialManagerCallback<Void, ClearCredentialException>() {
                            @Override
                            public void onResult(Void result) {}

                            @Override
                            public void onError(ClearCredentialException e) {}
                        });
                } catch (Exception ignored) {
                }
            }
        });
    }
    static Activity getUnityActivity() {
        try {
            Class<?> unityPlayer = Class.forName("com.unity3d.player.UnityPlayer");
            return (Activity) unityPlayer.getField("currentActivity").get(null);
        } catch (Exception ignored) {
            return null;
        }
    }

    static void deliverRedirect(String url) {
        sendUnityMessage(receiverObject, redirectCallback, url != null ? url : "");
    }

    static void sendError(String message) {
        sendUnityMessage(receiverObject, errorCallback, message != null ? message : "Google 登入失敗。");
    }

    static void sendUnityMessage(String receiver, String method, String payload) {
        if (receiver == null || receiver.isEmpty()) return;
        try {
            Class<?> unityPlayer = Class.forName("com.unity3d.player.UnityPlayer");
            unityPlayer.getMethod("UnitySendMessage", String.class, String.class, String.class)
                    .invoke(null, receiver, method, payload);
        } catch (Exception ignored) {
        }
    }
}
