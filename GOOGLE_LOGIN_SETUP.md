# Google 帳號登入與雲端存檔 — 超詳細一步一步設定教學

> **先看重點**：你**不需要一次把 4 個平台都填完**！  
> 如果只想先在 **Unity Editor（按 Play 測試）** 或 **Windows 電腦版** 跑起來，只要做完 **步驟 1 ～ 步驟 4（只填第 1 區 Desktop）** 就能立刻登入測試；之後要打包 Android / iOS / WebGL 再回來補填對應平台即可。

---

## 步驟 1：建立 Google Cloud 專案

1. 用瀏覽器打開 [Google Cloud Console](https://console.cloud.google.com/) 並登入你的 Google 帳號。
2. 點選畫面**左上角**的「選取專案（Select a project）」下拉選單（在 Google Cloud 標誌右邊）。
3. 點右上角 **「新增專案（NEW PROJECT）」**。
4. 專案名稱隨意輸入（例如 `blade-of-quiz`），位置保持預設，點 **「建立（CREATE）」**。
5. 等右上角小鈴鐺顯示建立完成後，點 **「選取專案（SELECT PROJECT）」** 切換到這個新專案。

---

## 步驟 2：啟用 Google Drive API（雲端存檔必開）

1. 點畫面**左上角三條線選單 ☰** → **「API 和服務（APIs & Services）」** → **「程式庫（Library）」**。
2. 在搜尋框輸入 **`Google Drive API`**，點進去第一個結果（Google Drive API）。
3. 點藍色的 **「啟用（ENABLE）」** 按鈕（等幾秒完成）。

---

## 步驟 3：設定 OAuth 同意畫面（Google Auth Platform）

Google Cloud 新版介面叫做 **Google Auth Platform**（舊版叫 **OAuth 同意畫面**）：

1. 點左上角選單 **☰** → **「API 和服務」** → **「OAuth 同意畫面（OAuth consent screen）」**。
2. 如果看到「尚未設定 Google Auth Platform」與 **「開始使用（Get started）」** 按鈕，點它開始設定：
   - **應用程式名稱（App name）**：輸入 `blade of quiz`（玩家登入 Google 時會看到的遊戲名稱）。
   - **使用者支援電子郵件（User support email）**：下拉選擇你的 Gmail。
   - **對象（Audience）**：選擇 **「外部（External）」**（這樣任何 Gmail 帳號都能登入）。
   - **聯絡資訊（Contact Information）**：填入你的 Gmail。
   - 勾選同意政策 → 點 **「建立（Create）」**。
3. **新增權限範圍（Scopes）**（非常重要，沒加就不能存雲端！）：
   - 在左側選單點 **「資料存取權（Data Access）」** → 點 **「新增或移除範圍（Add or remove scopes）」**。
   - 在最下方 **「手動新增範圍（Manually add scopes）」** 輸入框貼上這 4 行：
     ```text
     openid
     email
     profile
     https://www.googleapis.com/auth/drive.appdata
     ```
   - 點 **「新增至表格（Add to table）」** → 點最下方 **「更新（Update）」** → 記得再點頁面底部的 **「儲存（Save）」**！
4. **加入測試使用者（Test users）**（不加的話登入會跳 `Error 403: access_denied`！）：
   - 在左側選單點 **「對象（Audience）」**。
   - 找到 **「測試使用者（Test users）」** → 點 **「+ Add users」**。
   - 輸入你要拿來測試遊戲登入的 Gmail 帳號（可加多個，自己和同學／測試者的都可以）→ 點 **「儲存（Save）」**。

---

## 步驟 4：建立「電腦版 & Unity Editor」用戶端（立刻可測！）

1. 在左側選單點 **「用戶端（Clients）」**（舊版在 **API 和服務 → 憑證**）。
2. 點上方 **「+ 建立用戶端（+ Create client）」**。
3. **應用程式類型（Application type）**：選擇 **「電腦版應用程式（Desktop app）」**。
4. **名稱（Name）**：隨便填，例如 `Unity Editor & PC`。
5. 點 **「建立（Create）」**。
6. 畫面會跳出視窗顯示兩串字：
   - **用戶端編號（Client ID）**：長得像 `1234567890-xxxxxxxx.apps.googleusercontent.com`
   - **用戶端密鑰（Client Secret）**：長得像 `GOCSPX-xxxxxxxxxxxxxxxx`
7. 回到 Unity 的 **`Google 登入設定`** 視窗（`Tools > Google 登入 > 設定與教學`）：
   - 把用戶端編號貼進 **`Desktop Client ID`**
   - 把用戶端密鑰貼進 **`Desktop Client Secret`**
8. 點 **「加密儲存至專案（google_auth.enc，可推送 Git）」**！
   - 設定會比照 `gemini_key.enc` 加密存進專案根目錄的 `google_auth.enc`，不會被 GitHub Secret Scanning 阻擋，打包時會自動嵌入各平台並在打包結束後清理暫存檔。
9. 在 Unity 打開 `Assets/Scenes/start.unity`，按 **Play ▶** → 點 **「使用 Google 帳號登入」**：
   - 會自動打開瀏覽器 → 選剛才加入測試使用者的 Gmail → 點「繼續」（若看到「Google 尚未驗證這個應用程式」點左下角「進階 → 前往 blade of quiz（不安全）」即可，因為目前在測試模式）→ 勾選允許存取應用程式資料 → 看到「登入成功！可以關閉分頁」→ 切回 Unity 就完成登入並自動同步雲端！

---

## 步驟 5：需要打包 Android 時再做（選做）

1. 先取得你的 **Android Debug SHA-1 憑證指紋**（在 Windows PowerShell 執行這行）：
   ```powershell
   & "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin\keytool.exe" -list -v -keystore "$env:USERPROFILE\.android\debug.keystore" -alias androiddebugkey -storepass android -keypass android
   ```
   - 從輸出中找到 `SHA1:` 後面那串（像 `AA:BB:CC:DD:...` 共 20 組十六進位）並複製。
   - *註：如果找不到 `debug.keystore`，先在 Unity 建置一次 Android APK，Unity 就會自動產生；若未來要上架 Google Play 使用正式簽署金鑰（Keystore），記得把正式 Keystore 的 SHA-1 也建一組或替換進去。*
2. 回到 Google Cloud Console → **用戶端 → + 建立用戶端**：
   - **應用程式類型**：選擇 **「Android」**
   - **名稱**：`Android`
   - **套件名稱（Package name）**：填 `com.allenchang.studyGame`（要跟 Unity 視窗上顯示的完全一樣）
   - **SHA-1 憑證指紋**：貼上剛剛複製的 `SHA1`
   - 點 **「建立」**。
3. 複製產生的 **Android Client ID**（Android 沒有 Client Secret）。
4. 貼到 Unity 設定視窗的 **`Android Client ID`**，此時下方「自動產生的 Redirect Scheme」會自動顯示 `com.googleusercontent.apps.xxxxx`。
5. 按 **「儲存至專案設定」**，系統會自動把 Scheme 寫進 `AndroidManifest.xml`，即可打包 APK 測試！

---

## 步驟 6：需要打包 iOS 時再做（選做）

1. Google Cloud Console → **用戶端 → + 建立用戶端**：
   - **應用程式類型**：選擇 **「iOS」**
   - **軟體包 ID（Bundle ID）**：填入你在 Unity `Player Settings > iOS > Bundle Identifier` 設定的 ID（例如 `com.allenchang.studyGame`）。
   - 點 **「建立」**。
2. 複製 **iOS Client ID**，貼進 Unity 設定視窗的 **`iOS Client ID`** → 按 **「儲存至專案設定」**。
3. Unity 建置 Xcode 專案時會自動幫你把 `AuthenticationServices.framework` 和 URL Scheme 寫進 `Info.plist`。

---

## 步驟 7：需要打包 WebGL 時再做（選做）

1. Google Cloud Console → **用戶端 → + 建立用戶端**：
   - **應用程式類型**：選擇 **「網頁應用程式（Web application）」**
   - **已授權的 JavaScript 來源（Authorized JavaScript origins）** → 點 **+ 新增 URI**：
     - 填入你部署 WebGL 的網址（例如 `https://yourname.github.io`；本機測試可加 `http://localhost:8000`；注意**結尾不要加斜線 `/`**）。
   - 點 **「建立」**。
2. 複製 **Web Client ID**，貼進 Unity 設定視窗的 **`Web Client ID`** → 按 **「儲存至專案設定」**。

---

## 常見問題排解

| 遇到的訊息 | 原因與解法 |
| --- | --- |
| `Error 403: access_denied`（應用程式目前僅供測試人員使用） | 步驟 3 的「測試使用者（Test users）」沒有把這個 Gmail 加進去，加入並儲存即可。 |
| 瀏覽器顯示「Google 尚未驗證這個應用程式」 | 測試階段的正常提示。點左下角 **「進階（Advanced）」→「前往 blade of quiz（不安全）」** 繼續即可。 |
| `Error 400: redirect_uri_mismatch` | 確認電腦版選的是 **「電腦版應用程式（Desktop app）」** 而不是「網頁應用程式」；Android 確認貼進 Unity 後有按「儲存至專案設定」並重新打包。 |
| 登入成功但雲端同步報 `403 Drive API has not been used` | 步驟 2 的 **Google Drive API** 還沒啟用，回程式庫點啟用後等 1 分鐘重試。 |
| 想讓所有人不用加測試名單就能登入 | 在 Google Cloud Console 的 **對象（Audience）** 點 **「發布應用程式（Publish app）」**（僅使用 `openid / email / profile / drive.appdata` 不需付費）。 |
