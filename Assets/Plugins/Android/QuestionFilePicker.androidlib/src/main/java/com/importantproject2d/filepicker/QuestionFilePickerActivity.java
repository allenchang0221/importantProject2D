package com.importantproject2d.filepicker;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;

public final class QuestionFilePickerActivity extends Activity {
    private static final int PICK_HTML = 48173;
    private String receiver;
    private String pathCallback;
    private String errorCallback;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        receiver = getIntent().getStringExtra("receiver");
        pathCallback = getIntent().getStringExtra("pathCallback");
        errorCallback = getIntent().getStringExtra("errorCallback");

        Intent picker = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        picker.addCategory(Intent.CATEGORY_OPENABLE);
        picker.setType("text/html");
        picker.putExtra(Intent.EXTRA_MIME_TYPES, new String[] {
                "text/html", "application/xhtml+xml", "application/octet-stream"
        });
        picker.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            startActivityForResult(picker, PICK_HTML);
        } catch (Exception e) {
            sendError("無法開啟檔案總管：" + e.getMessage());
            finish();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != PICK_HTML) return;
        if (resultCode != RESULT_OK || data == null || data.getData() == null) {
            sendPath("");
            finish();
            return;
        }

        try {
            Uri uri = data.getData();
            String name = displayName(uri);
            String lower = name.toLowerCase(java.util.Locale.ROOT);
            if (!lower.endsWith(".html") && !lower.endsWith(".htm")) {
                sendError("請選擇 .html 或 .htm 檔案。");
                finish();
                return;
            }

            File out = new File(getCacheDir(), name.replaceAll("[\\\\/:*?\"<>|]", "_"));
            try (InputStream in = getContentResolver().openInputStream(uri);
                 FileOutputStream stream = new FileOutputStream(out)) {
                if (in == null) throw new IllegalStateException("無法讀取所選檔案。");
                byte[] buffer = new byte[8192];
                int read;
                while ((read = in.read(buffer)) >= 0) stream.write(buffer, 0, read);
            }
            sendPath(out.getAbsolutePath());
        } catch (Exception e) {
            sendError("讀取檔案失敗：" + e.getMessage());
        }
        finish();
    }

    private String displayName(Uri uri) {
        String name = "question-bank.html";
        try (Cursor cursor = getContentResolver().query(uri, null, null, null, null)) {
            if (cursor != null && cursor.moveToFirst()) {
                int index = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                if (index >= 0 && cursor.getString(index) != null) name = cursor.getString(index);
            }
        } catch (Exception ignored) {}
        return name;
    }

    private void sendPath(String path) {
        QuestionFilePicker.sendUnityMessage(receiver, pathCallback, path == null ? "" : path);
    }

    private void sendError(String message) {
        QuestionFilePicker.sendUnityMessage(receiver, errorCallback, message == null ? "檔案選取失敗。" : message);
    }
}
