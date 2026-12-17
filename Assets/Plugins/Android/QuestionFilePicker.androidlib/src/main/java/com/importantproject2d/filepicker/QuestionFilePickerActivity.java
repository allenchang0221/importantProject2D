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
    private static final int PICK_QUESTION_BANK = 48173;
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
        picker.setType("*/*");
        picker.putExtra(Intent.EXTRA_MIME_TYPES, new String[] {
                "text/html", "application/xhtml+xml", "application/json", "application/xml",
                "text/xml", "text/plain", "text/csv", "application/pdf", "application/octet-stream"
        });
        picker.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            startActivityForResult(picker, PICK_QUESTION_BANK);
        } catch (Exception e) {
            sendError("無法開啟檔案總管：" + e.getMessage());
            finish();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != PICK_QUESTION_BANK) return;
        if (resultCode != RESULT_OK || data == null || data.getData() == null) {
            sendPath("");
            finish();
            return;
        }

        try {
            Uri uri = data.getData();
            String name = displayName(uri);
            if (!isSupported(name)) {
                sendError("檔案格式不支援，請選擇 HTML、JSON、Moodle XML、GIFT/TXT、XHTML、CSV 或 PDF。");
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

    private boolean isSupported(String name) {
        String lower = name.toLowerCase(java.util.Locale.ROOT);
        return lower.endsWith(".html") || lower.endsWith(".htm") || lower.endsWith(".xhtml") ||
                lower.endsWith(".json") || lower.endsWith(".xml") || lower.endsWith(".txt") ||
                lower.endsWith(".gift") || lower.endsWith(".csv") || lower.endsWith(".pdf");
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
