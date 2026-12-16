package com.importantproject2d.googleauth;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;

public class GoogleAuthRedirectActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        handleIntent(getIntent());
        bringUnityToFront();
        finish();
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        handleIntent(intent);
        bringUnityToFront();
        finish();
    }

    private void handleIntent(Intent intent) {
        if (intent == null) {
            GoogleAuthBridge.sendError("未收到 Google 登入回傳資料。");
            return;
        }
        Uri data = intent.getData();
        if (data != null) {
            GoogleAuthBridge.deliverRedirect(data.toString());
        } else {
            GoogleAuthBridge.sendError("Google 登入已取消或未回傳授權碼。");
        }
    }

    private void bringUnityToFront() {
        Activity unity = GoogleAuthBridge.getUnityActivity();
        if (unity == null) return;
        try {
            Intent resume = new Intent(this, unity.getClass());
            resume.addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
            startActivity(resume);
        } catch (Exception ignored) {
        }
    }
}
