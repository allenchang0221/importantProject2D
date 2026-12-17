# 跨玩家答題排行榜（Firebase Realtime Database）設定教學

> **免裝 SDK、免費方案即可使用、3 分鐘完成！**  
> 你可以直接沿用先前建立 Google 登入時用的同一個 Google Cloud 專案，或新建一個免費 Firebase 專案。  
> 尚未設定前，遊戲中的排行榜符文柱仍可正常開啟，會先以「本機排行模式」顯示同裝置曾登入過的玩家成績。

---

## 步驟 1：建立或綁定 Firebase 專案

1. 用瀏覽器打開 [Firebase Console](https://console.firebase.google.com/) 並登入你的 Google 帳號。
2. 點 **「建立專案（Create a project）」**（或 **「新增專案」**）：
   - 可以直接從下拉選單選取之前建立 Google 登入用的專案（例如 `blade-of-quiz`），或輸入新的專案名稱。
   - Google Analytics 可依需求關閉，等待建立完成後點 **「繼續」**。

---

## 步驟 2：啟用 Realtime Database

1. 在左側選單點 **「建構（Build）」→「Realtime Database」**。
2. 點 **「建立資料庫（Create Database）」**。
3. 資料庫位置建議選擇 **`Singapore (asia-southeast1)`**（台灣連線速度最快）。
4. 安全性規則可先選 **「以鎖定模式啟動（Start in locked mode）」** → 點 **「啟用（Enable）」**。

---

## 步驟 3：貼上排行榜安全性規則

1. 在 Realtime Database 頁面上方切換到 **「規則（Rules）」** 分頁。
2. 將內容替換為以下規則（只允許讀寫 `leaderboard/players` 並驗證欄位格式，其他路徑保持鎖定）：

```json
{
  "rules": {
    "leaderboard": {
      "players": {
        ".read": true,
        ".indexOn": ["correctCount"],
        "$playerId": {
          ".write": true,
          ".validate": "newData.hasChildren(['playerId', 'nickname', 'correctCount', 'answeredCount', 'updatedUtcMs']) && newData.child('playerId').isString() && newData.child('playerId').val() == $playerId && newData.child('nickname').isString() && newData.child('nickname').val().length > 0 && newData.child('nickname').val().length <= 24 && newData.child('correctCount').isNumber() && newData.child('correctCount').val() >= 0 && newData.child('answeredCount').isNumber() && newData.child('answeredCount').val() >= newData.child('correctCount').val() && newData.child('updatedUtcMs').isNumber()"
        }
      }
    }
  }
}
```

3. 點右上角 **「發布（Publish）」**。

裝置登入限制會把短效鎖定資訊存到既有的 `leaderboard/players/{playerId}` 玩家資料列，因此不必新增 Firebase 規則。鎖定包含隨機裝置識別碼、工作階段識別碼與到期時間，會隨排行榜資料公開讀取。所有要套用限制的遊戲裝置都需更新到支援此欄位的版本。

---

## 步驟 4：將資料庫網址填入 Unity

1. 切回 Realtime Database 的 **「資料（Data）」** 分頁，複製頂端顯示的資料庫網址，例如：
   ```text
   https://blade-of-quiz-default-rtdb.asia-southeast1.firebasedatabase.app
   ```
2. 回到 Unity 上方選單打開 **`Tools > 排行榜 > 設定與教學`**。
3. 把網址貼進 **`Firebase Database URL`**（節點路徑保持預設 `leaderboard/players` 即可）。
4. 點 **「測試 Firebase 連線」**，確認顯示 **`連線成功！（HTTP 200）`**。
5. 點 **「加密儲存至專案（leaderboard_config.enc）」**：
   - 設定會以 AES 加密存進專案根目錄的 `leaderboard_config.enc`（可安心推送至 Git 供其他裝置共用）。
   - 打包 PC / Android / iOS / WebGL 時，`LeaderboardBuildProcessor` 會自動將設定嵌入成品並在打包結束後清理暫存檔。

---

## 遊戲內使用方式

- 在主畫面（`home` 場景）下方兩座石像中間有一座發光的符文柱（`PF Props - Rune Pillar X2`），遠處會顯示 **「排行榜」** 標籤。
- 操控角色走近符文柱，點擊 **「查看排行榜」**（或按 `E` / `Enter`）即可開啟排行榜視窗。
- 排行依各玩家的 **「累計答對題數」** 由高到低排序（同分時比較答對率與達成時間），每次答題、改名或開啟排行榜時都會自動同步至雲端。
