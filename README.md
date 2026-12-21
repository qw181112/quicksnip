# ✂️ QuickSnip（v1.0.0）

> **100% Free, Zero-Dependency Windows 11 Screenshot & Long-Capture Suite** — compiled from a single C# 5.0 source file via built-in .NET Framework `csc.exe`, featuring pixel-exact scrolling long capture, PerMonitorV2 high-DPI WYSIWYG dark annotation editor, and always-on-top desktop pin.

[![CI](https://github.com/qw181112/quicksnip/actions/workflows/ci.yml/badge.svg)](https://github.com/qw181112/quicksnip/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/qw181112/quicksnip?style=flat-square&color=60cdff&label=Release)](https://github.com/qw181112/quicksnip/releases)
[![C# 5.0](https://img.shields.io/badge/C%23%205.0-.NET%20Framework%204.x-512bd4?style=flat-square)](build.bat)
[![Zero Dependencies](https://img.shields.io/badge/Dependencies-Zero-10b981?style=flat-square)](QuickSnip.cs)
[![License](https://img.shields.io/badge/License-MIT-f59e0b?style=flat-square)](LICENSE)

---

## 🖼️ 介面預覽

![QuickSnip 深色高 DPI 標註編輯器](assets/editor_preview.png)

> **極簡雙層深色標註介面**：8 類核心工具搭配分段膠囊上下文次工具列（`[□|○]` 形狀、`[──|--]` 實線／虛線），支援 PerMonitorV2 高 DPI、平滑縮放平移與全透明所見即所得文字輸入。

---

## ✨ 為什麼做這個工具？（Problem & Solution）

日常在 Windows 11 截圖、做教學標註或擷取長報表時，常會遇到 3 個痛點：
1. **內建剪取工具功能受限**：不支援自動捲動長截圖與桌面釘選貼圖，高頻操作步驟偏多。
2. **第三方截圖工具多半閉源或過度肥大**：截圖軟體常需背景常駐、全域鍵盤監聽甚至管理員權限，閉源執行檔在注重資安的環境不易審計；基於 Electron 或大型框架的工具則吃資源。
3. **長截圖底部容易重複拼接、高 DPI 游標模糊**：一般長截圖在捲到底剩餘小段位移或遇到右側固定側欄時容易誤判接縫。

**QuickSnip** 以「**單檔原始碼、零外部相依、100% 離線可審計**」解決上述問題：
- 不需安裝 Visual Studio 或 .NET SDK，使用 Windows 內建 `.NET Framework 4.x` 的 `csc.exe` 2 秒即可編譯出 ~93 KB 的原生執行檔。
- 內建像素級精準對齊的捲動長截圖引擎（多候選點高密度精搜 + 避開固定導覽列與右側 sticky 元件）、PerMonitorV2 高 DPI 深色標註編輯器與全透明所見即所得文字輸入。

---

## 🚀 功能特色

- **系統列常駐與單一執行個體**：以 `Mutex` 防止重複開啟，平時待機在系統列，幾乎不佔用 CPU 與記憶體。
- **雙模式截圖**
  - **一般框選截圖（`F1`）**：拖曳完成後自動複製到剪貼簿並儲存 PNG，同時播放 Windows 通知音效與右下角不搶焦點預覽卡片。
  - **滾動長截圖（`Shift+F1`，或在 `F1` 框選時再按一次 `F1` 切換）**：自動慢速向下捲動並以全重疊區逐像素（`shift += 1`）搭配多候選點高密度精搜對齊拼接，支援自動偵測置頂固定導覽列、自動避開右側 sticky 元件與底部視窗邊框線，並保留 `long_capture_log.txt` 除錯記錄。
- **原生硬體十字標游標**：以 `GetIconInfo` + `CreateIconIndirect` 建立「白心黑框、中心留空」的 Windows 11 風格原生游標（支援 DPI 縮放），在淺色與深色背景上皆清晰，並保有零延遲硬體游標手感。
- **右下角預覽通知卡片**：截圖完成後自動顯示，可一鍵進入編輯器或直接釘選到桌面。
- **深色高 DPI 標註編輯器（PerMonitorV2）**
  - 8 類精簡標註工具（搭配極簡分段膠囊上下文次工具列）：畫線（Pen）、直線（Line，`Shift` 吸附水平／垂直／45°）、箭頭（Arrow，`Shift` 吸附）、形狀（次工具列切換 `[□|○]` 矩形／橢圓）、螢光筆（Highlighter）、步驟編號（StepNumber）、馬賽克（Mosaic）、全透明所見即所得文字（Text，隨內容自動貼合寬高、支援中文 IME 游標跟隨、等比例縮放、拖曳移動、雙擊重編與 `Delete` 刪除）。
  - 畫線、直線、箭頭與形狀皆支援次工具列 `[──|--]` **實線／虛線**樣式切換。
  - 支援復原（`Ctrl+Z`）、儲存並複製（`Ctrl+S`），以及平滑縮放與平移（滑鼠滾輪以游標為中心縮放、右鍵／中鍵／`Space + 左鍵` 拖曳平移、`Ctrl+1` 100%、`Ctrl+0` 適合視窗）。
- **桌面釘選貼圖（Always-on-top）**：無邊框置頂視窗，支援拖曳移動、滾輪縮放、`Ctrl + 滾輪` 調整透明度，右鍵選單提供複製、重設大小／透明度與關閉（或按 `Esc`／雙擊關閉）。
- **系統管理員啟動支援**：可透過工作排程器（`QuickSnip_Admin`）無 UAC 提示以管理員權限常駐，方便擷取工作管理員等高權限視窗。

---

## ⌨️ 快捷鍵與操作

| 操作 / 快捷鍵 | 說明 |
| :--- | :--- |
| `F1` | 啟動框選截圖（框選畫面中再按一次 `F1` 可切換一般／長截圖模式） |
| `Shift+F1` | 直接啟動滾動長截圖 |
| `Esc` / 滑鼠右鍵 | 取消框選；長截圖執行中為停止並拼接已完成段落（會補拍最後停穩畫面） |
| `Ctrl+Z` | 編輯器中復原上一步標註 |
| `Ctrl+S` | 編輯器中儲存並複製 |
| `Ctrl+Enter` / 點框外 | 文字標註確認完成（`Esc` 取消） |
| 滑鼠滾輪 / `Ctrl+0` / `Ctrl+1` | 編輯器中縮放畫面、適合視窗、重設為 100% |
| 右鍵 / 中鍵 / `Space + 左鍵` | 編輯器中拖曳平移畫布 |
| `Esc` / 雙擊 | 關閉桌面釘選貼圖 |
| `Ctrl + 滑鼠滾輪` | 調整桌面釘選貼圖透明度 |

---

## 📁 專案檔案結構

| 檔案 | 用途 |
| :--- | :--- |
| `QuickSnip.cs` | 主程式原始碼（C# 5.0 單檔架構） |
| `build.bat` | 自動產生圖示並呼叫 `csc.exe` 編譯並啟動 `QuickSnip.exe` |
| `make_icon.ps1` | 應用程式多尺寸圖示產生腳本（編譯時自動生成 `app.ico`） |
| `app.manifest` | 高 DPI（PerMonitorV2）與應用程式清單設定 |
| `enable_admin_startup.bat` | 啟用工作排程器管理員自動啟動 |
| `disable_admin_startup.bat` | 停用工作排程器管理員自動啟動 |
| `setup_admin_task.ps1` | 建立 `QuickSnip_Admin` 排程工作之 PowerShell 腳本 |
| `tests/LongCaptureTests.cs` | 零依賴長截圖拼接演算法自動化驗證測試 |
| `.github/workflows/ci.yml` | GitHub Actions 自動編譯與測試品質門檻（CI Quality Gate） |
| `.github/workflows/release.yml` | 推送 `v*` 標籤時自動編譯、驗測並發佈 Release 與 SHA256 |
| `assets/editor_preview.png` | 深色標註編輯器實機介面預覽圖 |
| `LICENSE` | MIT 授權條款 |

> 本機編譯／執行後產生的 `QuickSnip.exe`、`app.ico` 與 `long_capture_log.txt` 皆已列入 `.gitignore`，不納入版控。

---

## 🛠️ 快速下載或自行編譯

### 方式一：直接下載（最快速）
前往 [Releases 頁面](https://github.com/qw181112/quicksnip/releases) 下載最新版的 `QuickSnip.exe`（附 `SHA256SUMS.txt` 校驗檔），免安裝直接雙擊執行即可常駐系統列。

### 方式二：本機零依賴自行編譯
> **零外部依賴**：不需安裝 Visual Studio 或 .NET SDK，Windows 10 / 11 內建 `.NET Framework 4.x` 即可直接編譯。

1. 若已有舊版執行中，先從系統列右鍵「結束」執行中的 `QuickSnip.exe`（若以管理員權限常駐，需先結束或以系統管理員身分執行 `build.bat`，避免出現 `error CS0016` 檔案鎖定錯誤）。
2. 執行 `build.bat` 重新編譯產生 `QuickSnip.exe` 並自動啟動。
3. 若平常使用管理員開機自動啟動，重新編譯後再執行一次 `enable_admin_startup.bat` 即可。

### 執行自動化測試（本機）

```powershell
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /utf8output /codepage:65001 /target:exe /out:LongCaptureTests.exe /reference:System.Drawing.dll tests\LongCaptureTests.cs
.\LongCaptureTests.exe .\QuickSnip.exe
```

---

## 💡 長截圖使用小提醒

- **避開右側捲軸與浮動桌寵**：框選時稍微往左縮約 `15px` 避開瀏覽器捲軸，並盡量避開固定漂浮在畫面上的桌面寵物或對話氣泡，拼接邊緣會最乾淨。
- **框選下緣拉到視窗底部**：確保網頁捲到底時頁尾落在框選範圍內；程式會自動預留底部 `12px` 避免瀏覽器下邊框黑線被接進圖中，並在收尾時補回最後一段底端。
- **預設輸出路徑**：`%USERPROFILE%\Pictures\Screenshots\Screenshot_yyyy-MM-dd_HHmmss.png`（可從系統列右鍵「變更儲存路徑...」調整）。

---

## 📄 License

本專案採用 [MIT License](LICENSE) 授權。
