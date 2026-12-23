# ✂️ QuickSnip

> **按一下 `F1` 就能搞定「框選截圖 → 網頁捲動長截圖 → 快速標註 → 釘選置頂對照」的免安裝 Windows 11 免費截圖工具**  
> 📦 **[點此前往 Releases 下載免安裝單檔 `QuickSnip.exe`（含 SHA256 校驗）](https://github.com/qw181112/quicksnip/releases)**

[![CI](https://github.com/qw181112/quicksnip/actions/workflows/ci.yml/badge.svg)](https://github.com/qw181112/quicksnip/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/qw181112/quicksnip?style=flat-square&color=60cdff&label=Release)](https://github.com/qw181112/quicksnip/releases)
[![C# 5.0](https://img.shields.io/badge/C%23%205.0-.NET%20Framework%204.x-512bd4?style=flat-square)](build.bat)
[![Zero Dependencies](https://img.shields.io/badge/Dependencies-Zero-10b981?style=flat-square)](QuickSnip.cs)
[![License](https://img.shields.io/badge/License-MIT-f59e0b?style=flat-square)](LICENSE)

---

## 🖼️ 介面預覽

![QuickSnip 深色高 DPI 標註編輯器](assets/editor_preview.png)

> **極簡雙層深色標註介面**：8 類常用工具搭配分段膠囊上下文次工具列（`[□|○]` 形狀、`[──|--]` 實線／虛線），支援 4K 高 DPI 清晰顯示、滾輪縮放平移與全透明中文即時文字標註。

---

## ✨ 為什麼做這個工具？

日常在 Windows 11 截圖、做操作教學或擷取長報表時，內建剪取工具不支援自動捲動長截圖與桌面釘選，而市面上功能完整的截圖工具多半閉源、過度肥大，在注重資安的環境不易放心常駐。

**QuickSnip** 專為「**打開就能用、完全免費、100% 離線透明可審計**」打造：

* **一站式日常截圖工作流**：
  * **一般框選截圖（`F1`）**：拖曳放開即自動複製到剪貼簿並存檔，右下角跳出不搶焦點的預覽卡片，可一鍵進編輯或釘選。
  * **自動捲動長截圖（`Shift+F1` ／ `Alt+F1` 一鍵整頁）**：支援手動框選或按 `Alt+F1` 免框選直接抓目前前景瀏覽器內容區、自動回頁首並一路捲到底（上限提升至 `65,000px`），捲到底不重複、不吃頁尾。
  * **貼網址秒拍完整網頁（系統匣選單）**：直接呼叫本機 Edge／Chrome 無頭模式（CDP），不靠捲動、零接縫 2–4 秒拍出整頁完整原圖（支援自動帶入剪貼簿網址與切換桌面／手機版寬度），再長都不怕漏掉最尾巴。
  * **深色標註編輯器**：內建畫線、直線、箭頭、框／圓形狀（實線／虛線切換）、螢光筆、步驟序號、馬賽克與全透明所見即所得文字標註（支援繁中注音／IME 游標跟隨）。
  * **桌面釘選置頂（Pin）**：把截圖變成無邊框浮動便條釘在最上層，寫程式或比對資料時支援滾輪縮放與 `Ctrl + 滾輪` 調透明度。
* **完全零依賴、~93 KB 單檔原生架構**：
  * 整個軟體由單一 C# 5.0 原始碼檔（`QuickSnip.cs`）構成，不需安裝 Visual Studio、.NET SDK 或任何第三方套件，使用 Windows 內建 `.NET Framework 4.x` 的 `csc.exe` 2 秒即可編譯出約 **93 KB** 的原生執行檔。
  * 針對 Windows 11 實戰細節深度調校：原生硬體十字標游標（`CreateIconIndirect`）、`PerMonitorV2` + `GetDpiForMonitor` 即時 4K 高 DPI 適配（開機自啟或切換顯示器不縮水）、多候選點長截圖精搜演算法（自動避開置頂導覽列與右側 sticky 欄），以及免 UAC 的系統管理員開機排程支援。
* **自動化測試與 CI/CD 品質把關**：
  * 內建零依賴長截圖拼接演算法自動化測試（`tests/LongCaptureTests.cs`），涵蓋一般捲動、底部小位移、右側固定側欄與游標閃爍不誤判等邊界情境。
  * 透過 GitHub Actions 建立 **CI Quality Gate**（每次 Push 自動編譯並跑完測試）與 **自動化 Release 管線**（推送版本標籤即自動雲端編譯、驗測並發佈執行檔與 `SHA256SUMS.txt`）。

---

## ⌨️ 快捷鍵與操作速查

| 操作 / 快捷鍵 | 說明 |
| :--- | :--- |
| `F1` | 啟動框選截圖（框選畫面中再按一次 `F1` 可切換一般／長截圖模式） |
| `Shift+F1` | 啟動手動框選滾動長截圖 |
| `Alt+F1` | 一鍵前景視窗整頁長截圖（免框選、自動回頁首並捲到底） |
| 系統匣「貼網址秒拍完整網頁...」 | 透過本機 Edge／Chrome 無頭模式直接拍整頁原圖（不靠捲動、零接縫） |
| `Esc` / 滑鼠右鍵 | 取消框選；長截圖執行中為提前停止並完成拼接 |
| `Ctrl+Z` / `Ctrl+S` | 編輯器中復原上一步標註 ／ 儲存並複製到剪貼簿 |
| `Ctrl+Enter` / 點框外 | 文字標註確認完成（`Esc` 取消、雙擊既有文字可重新編輯、`Delete` 刪除） |
| 滑鼠滾輪 / `Ctrl+0` / `Ctrl+1` | 編輯器中以游標為中心縮放、適合視窗、重設為 100% |
| 右鍵 / 中鍵 / `Space + 左鍵` | 編輯器中拖曳平移畫布 |
| `Esc` / 雙擊 | 關閉桌面釘選貼圖 |
| `Ctrl + 滑鼠滾輪` | 調整桌面釘選貼圖透明度 |

---

## 🛠️ 快速開始（下載或自行編譯）

### 方式一：直接下載（最快速）
前往 [Releases 頁面](https://github.com/qw181112/quicksnip/releases) 下載最新版的 `QuickSnip.exe`（附 `SHA256SUMS.txt` 校驗檔），免安裝直接雙擊執行即可常駐系統列。

### 方式二：本機零依賴自行編譯
> 不需安裝 Visual Studio 或 .NET SDK，Windows 10 / 11 內建 `.NET Framework 4.x` 即可直接編譯。

1. 若已有舊版執行中，先從系統列右鍵「結束」執行中的 `QuickSnip.exe`（若以管理員權限常駐，需先結束或對 `build.bat` 按右鍵「以系統管理員身分執行」，避免檔案鎖定）。
2. 執行 `build.bat` 即可自動產生圖示、編譯 `QuickSnip.exe` 並啟動。
3. 若需要在工作管理員等高權限視窗前也能觸發 `F1` 熱鍵，執行一次 `enable_admin_startup.bat` 即可建立免 UAC 的開機排程（隨時可用 `disable_admin_startup.bat` 移除）。

### 本機執行自動化測試

```powershell
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /utf8output /codepage:65001 /target:exe /out:LongCaptureTests.exe /reference:System.Drawing.dll tests\LongCaptureTests.cs
.\LongCaptureTests.exe .\QuickSnip.exe
```

---

## 💡 長截圖使用小提醒

- **避開右側捲軸與浮動桌寵**：框選時稍微往左縮約 `15px` 避開瀏覽器捲軸，並避開固定漂浮的氣泡或桌寵，拼接邊緣最乾淨。
- **框選下緣拉到視窗底部**：確保網頁捲到底時頁尾落在框選範圍內；程式會自動預留底部 `12px` 避免瀏覽器下邊框黑線被接進圖中，並在收尾時補回最後一段底端。
- **預設存檔位置**：`%USERPROFILE%\Pictures\Screenshots\Screenshot_yyyy-MM-dd_HHmmss.png`（可從系統列右鍵「變更儲存路徑...」自訂）。

---

## 📁 專案檔案結構

| 檔案 | 用途 |
| :--- | :--- |
| `QuickSnip.cs` | 主程式原始碼（C# 5.0 單檔架構） |
| `build.bat` | 自動產生圖示、呼叫 `csc.exe` 編譯並啟動 `QuickSnip.exe` |
| `make_icon.ps1` | 應用程式多尺寸圖示產生腳本（編譯時自動生成 `app.ico`） |
| `app.manifest` | 高 DPI（PerMonitorV2）應用程式資訊清單 |
| `enable_admin_startup.bat` / `disable_admin_startup.bat` | 一鍵啟用／停用管理員免 UAC 開機自啟排程 |
| `setup_admin_task.ps1` | 建立與移除 `QuickSnip_Admin` 工作排程之 PowerShell 腳本 |
| `tests/LongCaptureTests.cs` | 零依賴長截圖拼接演算法自動化測試 |
| `.github/workflows/ci.yml` | GitHub Actions 自動編譯與測試品質門檻（CI Quality Gate） |
| `.github/workflows/release.yml` | 推送 `v*` 標籤時自動編譯、驗測並發佈 Release 與 SHA256 |
| `assets/editor_preview.png` | 深色標註編輯器實機介面預覽圖 |
| `LICENSE` | MIT 授權條款 |

> 本機編譯／執行後產生的 `QuickSnip.exe`、`app.ico` 與 `long_capture_log.txt` 皆已列入 `.gitignore`，不納入版控。

---

## 📄 License

本專案採用 [MIT License](LICENSE) 授權。
