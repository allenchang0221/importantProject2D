package com.importantproject2d.filepicker;

import android.app.Activity;
import android.content.Intent;

public final class QuestionFilePicker {
    private QuestionFilePicker() {}

    public static void pick(String receiver, String pathCallback, String errorCallback) {
        try {
            Class<?> unityPlayer = Class.forName("com.unity3d.player.UnityPlayer");
            Activity activity = (Activity) unityPlayer.getField("currentActivity").get(null);
            if (activity == null) throw new IllegalStateException("無法開啟目前的應用程式視窗。");
            Intent intent = new Intent(activity, QuestionFilePickerActivity.class);
            intent.putExtra("receiver", receiver);
            intent.putExtra("pathCallback", pathCallback);
            intent.putExtra("errorCallback", errorCallback);
            activity.runOnUiThread(() -> activity.startActivity(intent));
        } catch (Exception e) {
            sendUnityMessage(receiver, errorCallback, "無法開啟檔案總管：" + e.getMessage());
        }
    }

    static void sendUnityMessage(String receiver, String callback, String message) {
        try {
            Class<?> unityPlayer = Class.forName("com.unity3d.player.UnityPlayer");
            unityPlayer.getMethod("UnitySendMessage", String.class, String.class, String.class)
                    .invoke(null, receiver, callback, message);
        } catch (Exception ignored) {}
    }
}
