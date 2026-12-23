# QuickSnip 專案記憶總帳（PROJECT_MEMORY.md）

> 本文件為 **QuickSnip** 專案的單一真相來源（SSOT），記錄專案定位、核心架構、建置與排程方式、關鍵決策與演進紀錄。每次重大定案後須同步更新。

---

## 1. 專案定位與核心特色

- **名稱**：QuickSnip（Windows 輕量截圖與長截圖標註工具）
- **核心特色**：
  - 零外部相依，純 C#（.NET Framework 4.x WinForms + GDI+ + Win32 API）單檔編譯為獨立 `.exe`。
  - 系統匣常駐、單實例保護（`QuickSnip_SingleInstance_Mutex_v1`）。
  - 全域快捷鍵：`F1` 觸發一般區域截圖、`Shift+F1` 觸發框選捲動長截圖、`Alt+F1` 一鍵前景視窗整頁長截圖，並支援系統匣「貼網址秒拍完整網頁」（本機 Edge/Chrome CDP 無頭整頁截圖）。
  - 內建現代化深色主題標註編輯器、浮動釘選視窗（Pin）與操作提示 Toast。
  - 支援 PerMonitorV2 高 DPI 與免 UAC 系統管理員開機自啟排程（確保在管理員權限視窗前也能觸發全域熱鍵）。

---

## 2. 專案檔案結構

| 檔案 | 說明 | 是否納入版控 |
| --- | --- | --- |
| `QuickSnip.cs` | 主程式完整原始碼（約 4,587 行） | 是 |
| `app.manifest` | PerMonitorV2 高 DPI 應用程式資訊清單 | 是 |
| `make_icon.ps1` | 透過 PowerShell 動態產生 `app.ico` 圖示 | 是 |
| `build.bat` | 一鍵關閉舊程序、產生圖示、編譯並啟動 `QuickSnip.exe` | 是 |
| `setup_admin_task.ps1` | 建立／移除 `QuickSnip_Admin` 工作排程（登入免 UAC 以管理員啟動） | 是 |
| `enable_admin_startup.bat` | 一鍵啟用管理員開機自啟 | 是 |
| `disable_admin_startup.bat` | 一鍵停用管理員開機自啟 | 是 |
| `GEMINI.md` | 專案協作紀律、C# 5 避坑規範與收工檢查清單 | 是 |
| `PROJECT_MEMORY.md` | 本專案記憶總帳（SSOT） | 是 |
| `README.md` | 專案公開說明文件、快捷鍵與編譯指南 | 是 |
| `LICENSE` | MIT 開源授權條款（Copyright (c) 2026 qw181112） | 是 |
| `tests/LongCaptureTests.cs` | 零依賴長截圖拼接演算法自動化測試 | 是 |
| `.github/workflows/ci.yml` | GitHub Actions Windows 自動編譯與測試 CI | 是 |
| `.github/workflows/release.yml` | 推送 `v*` 標籤時自動編譯、驗測並發佈 Release 與 SHA256 | 是 |
| `assets/editor_preview.png` | README 用深色標註編輯器實機預覽圖 | 是 |
| `.gitignore` | 排除 `.exe`、Log、暫存檔與本機實驗目錄 | 是 |
| `QuickSnip.exe` | 編譯產出的主程式執行檔（由 `build.bat` 生成） | **否（不上傳）** |
| `app.ico` | 由 `make_icon.ps1` 生成的應用程式圖示 | **否（可重建）** |
| `long_capture_log.txt` | 長截圖除錯日誌 | **否（不上傳）** |

---

## 3. 核心模組架構（`QuickSnip.cs`）

| 類別 / 列舉 | 大約位置 | 職責說明 |
| --- | --- | --- |
| `UiHelper` | L15 | Win32 DWM 深色標題列設定、圓角矩形 `GraphicsPath` 繪製工具 |
| `Program` | L56 | 程式進入點、單實例 `Mutex` 保護、全域未處理例外攔截 |
| `HotkeyWindow` | L102 | 隱藏原生視窗，透過 `user32.dll` 註冊與監聽 `F1` / `Shift+F1` / `Alt+F1` 全域熱鍵 |
| `LongCaptureEngine` | L166 | 捲動長截圖核心引擎（前景視窗自動裁切、自動回頂部、自動捲動與無縫拼接） |
| `LongCaptureStatusForm` | L740 | 長截圖進行中的狀態浮動視窗 |
| `WebPageCaptureEngine` | L920 | 零依賴本機 Edge/Chrome 無頭模式 CDP 完整網頁截圖引擎 |
| `WebUrlCaptureDialog` | L1160 | 貼網址秒拍完整網頁之深色高 DPI 設定視窗（剪貼簿網址自動填入） |
| `TrayApplicationContext` | L1420 | 系統匣圖示、右鍵選單、截圖流程排程與生命週期管理 |
| `PinWindowForm` | L1251 | 截圖置頂釘選浮動視窗 |
| `CaptureToastForm` | L1384 | 截圖完成／複製剪貼簿等輕量通知提示 |
| `AnnotationTool` / `PillIconKind` / `ModernPillButton` / `ColorDotButton` / `SizeDotButton` / `AnnotationAction` / `SegmentedToggle` / `TextDragMode` / `ImeProxyTextBox` | L1554–2096 | 標註編輯器自繪 UI 元件、標註資料結構與透明 IME 組字代理層 |
| `EditorForm` | L2098 | 截圖標註編輯器主視窗（繪圖、透明 WYSIWYG 文字拖曳縮放、復原、存檔、釘選等） |
| `DoubleBufferedPanel` / `CaptureForm` | L3543–3793 | 全螢幕區域框選截圖覆蓋層（雙緩衝防閃爍） |

---

## 4. 建置與排程運作方式

- **建置指令**：執行 `build.bat`，依序執行：
  1. `taskkill /f /im QuickSnip.exe` 關閉執行中舊版。
  2. `make_icon.ps1` 生成 `app.ico`。
  3. 呼叫 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 編譯 `QuickSnip.cs` 為 `/target:winexe`（`/optimize+`、`UTF-8`、嵌入 `app.manifest` 與 `app.ico`）。
  4. 成功後刪除 `build_log.txt` 並自動啟動 `QuickSnip.exe`。
- **管理員開機自啟**：
  - `setup_admin_task.ps1` 會移除一般權限的 `HKCU\...\Run\QuickSnip` 機碼，改以 `RunLevel Highest` 註冊工作排程 `QuickSnip_Admin`（`AtLogOn`、`MultipleInstances IgnoreNew`、`ExecutionTimeLimit = 0`），並立即啟動。

---

## 5. 關鍵決策與踩坑紀錄

- **2026-12-22｜套用個人開發 SOP 與修復長截圖底部重複拼接**：
  - 建立 `GEMINI.md`、`PROJECT_MEMORY.md`、`README.md`、`LICENSE`（MIT）、`.gitignore`（`.exe` 編譯產物不進版控）。
  - 特別註記 `csc.exe`（.NET Framework 4.x）僅支援至 C# 5 語法，後續改版須避免誤用新版 C# 語法導致編譯失敗。
  - **修復長截圖底部重複拼接（Step 5 誤判）**：
    - 根因：`Run()` 主迴圈原先在 `noChangeStreak < 2` 時強鎖 `minShiftForStep = 30`，導致網頁捲到底只剩 `<30px` 時真實位移被排除，被迫在 `>=30px` 中選到高誤差假位移（如 `dy=127, diff=7.33`）；且粗搜僅取 `ovH / 16` 條掃描線、單一候選細搜、`xEnd = 0.88` 易沾右側 sticky 欄。
    - 解法：`FindScrollShift()` 改為 `xEnd = 0.84`、粗搜加密至 `ovH / 40` 並保留前 6 個最佳候選位移做高密度 `±2` 精搜；`Run()` 允許 `minShiftForStep = 2`，並對 `<30px` 小位移加嚴（`bestDiff < zeroDiff * 0.55` 且 `matchDiff < 8.0`），一般位移放行門檻由 `16.0` 收緊至 `12.0`。實測 GitHub 個人頁長截圖全程 6 步皆 `diff=0.00`。
  - **升級標註編輯器文字工具為全透明 WYSIWYG 與工具列精簡重構**：
    - 捨棄不透明實心灰底 `TextBox`，改以自訂 `ImeProxyTextBox` 專責承載鍵盤與繁中 IME 組字視窗：維持完整邏輯寬高與字體（避免 Windows 11 新注音退回螢幕 `(0,0)`），並透過 `SetWindowRgn(0,0,0,0)` 達成 100% 畫面隱形與滑鼠點擊穿透，搭配 `imm32.dll`（`ImmSetCompositionWindow` / `ImmSetCandidateWindow`）雙重鎖定組字與選字框於游標處；畫布改由 `DrawActiveTextOverlay()` 即時繪製全透明背景、圓角藍色虛線框、預覽文字與高對比閃爍游標，並新增 `AutoFitActiveTextRect()` 隨文字內容自動延展寬高，編輯與存檔採一致的 `GenericTypographic` 排版零跳動；角點縮放與字級按鈕改為等比例聯動（字體上限 `180px`），到達上下限時虛線框同步停住不再拉歪。
    - 主工具列將「框選」「圈選」合併為單一「形狀」按鈕，並在次工具列改用極簡視覺減法：移除重複文字標籤、以 `1px` 垂直分隔線分組、使用純圖示分段膠囊（`SegmentedToggle`：`[□|○]`、`[──|--]`）並將次工具列選中態降噪為低調亮灰底，拉出主次視覺層次。
- **2026-12-23｜修復 4K 高 DPI 環境開機自啟後介面縮水 50%**：
  - 根因：`LongCaptureStatusForm`、`CaptureToastForm`、`EditorForm` 與 `CaptureForm` 原先皆透過 `CreateGraphics().DpiX / 96f` 取得縮放比，但底層 `GetDeviceCaps(LOGPIXELSX)` 會永遠快取行程剛啟動時的系統 DPI；在 4K 200%（`192 DPI`）環境下透過 `QuickSnip_Admin` 排程於開機登入初期啟動時，若顯示器縮放尚未就緒，整個行程會鎖死在 `96 DPI`（`_dpi = 1.0f`），造成系統標題列正常 200% 但程式 UI 全面縮水一半。
  - 解法：在 `UiHelper` 新增 `GetDpiScale()` 與 `GetPrimaryScreenDpiScale()`，優先以 `user32.dll` `MonitorFromPoint` 搭配 `shcore.dll` `GetDpiForMonitor(MDT_EFFECTIVE_DPI)` 即時讀取目標螢幕真實 DPI（必要時依序退回 `GetDpiForWindow` 與 `CreateGraphics().DpiX`），並全面套用於上述 4 個視窗。
- **2026-12-23｜新增雙路線整頁網頁截圖（`Alt+F1` 一鍵整頁長截圖 ＋ 貼網址無頭 CDP 秒拍）**：
  - **一鍵前景視窗整頁長截圖（`Alt+F1`）**：透過 `GetForegroundWindow` + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` 自動偵測前景瀏覽器內容區並依即時 DPI 避開上方分頁／網址列與右側捲軸，開始前自動送出 `Ctrl+Home` 回頁首；並將長截圖上限放寬至 `maxFrames = 350`、`maxTotalHeight = 65,000px` 防止 4K 超長網頁漏截尾巴。
  - **貼網址秒拍完整網頁（本機無頭 Edge/Chrome CDP）**：零外部相依，純 `.NET 4.x` `ClientWebSocket` 呼叫本機瀏覽器 CDP（過濾 `"type":"page"` 避開 Edge 背景擴充頁、先以 `Emulation.setDeviceMetricsOverride` 鎖定視窗寬度、再以 `Page.captureScreenshot(captureBeyondViewport: true)` 零接縫擷取整頁），並於 `finally` 強制清理暫存程序與 profile 目錄。實測 6,360px 測試頁頁尾像素 100% 命中。

---

## 6. 版本演進與後續規劃

- **目前階段**：v1.1.0 正式發佈（新增 `Alt+F1` 一鍵前景視窗整頁長截圖、本機 Edge/Chrome CDP 貼網址秒拍完整網頁、4K 高 DPI 即時適配與新版 `README.md`，CI Quality Gate 綠燈與自動雲端編譯 Release 含 SHA256）。
- **待辦／可選方向**：
  - [ ] 視日常需求評估 v1.1 離線 OCR（Windows 內建 `Windows.Media.Ocr`）或自訂快捷鍵。
  - [ ] 後續新功能實驗統一放 `local_lab/` 驗證後再合入 `QuickSnip.cs`。
