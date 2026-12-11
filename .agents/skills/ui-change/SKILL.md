---
name: ui-change
description: Involver 的 UI 修改流程：改 .cshtml 版面、site.css／feed.css／home.css、Bootstrap 元件、Material Design 3 風格、深色模式、手機版、無障礙、載入效能（PageSpeed、LCP、圖片、第三方腳本）時使用。涵蓋先找現有共用元件、CSS 規範（主題變數、BEM、屬性字母排序）、效能規則、Modern Web Guidance 與 Bootstrap 的取捨，以及淺色／深色／375 px 的瀏覽器驗證與自動檢查。Use for any visual or layout change to Razor pages, partials, view components or CSS, and for page-load performance work.
---

# UI 修改

設計原則參考 [Material Design 3](https://m3.material.io/)：元件的用途與行為（Tabs、Chips、Cards、Lists、Buttons、Dialogs、Snackbar）、狀態層、以 4／8 px 為單位的間距、字級層級、空狀態。只借用設計原則，不引入 Material 元件庫（Material Web、MUI、Materialize 等）；實作沿用 Bootstrap 5.3 與 `site.css` 的主題變數。這個 skill 是寫法、動手的順序與驗證方法；AGENTS.md「前端開發規範」只列摘要。

## 1. 先找現有的元件

新增之前，先搜尋有沒有可以直接用或擴充的元件：

| 需求 | 現有元件 |
|---|---|
| 分頁標籤 | `Involver/Pages/Shared/_FeedTabsPartial.cshtml` |
| 篩選 chip | `.category-chip`（`_CategoryPickerPartial.cshtml`） |
| 作品卡片 | `Involver/Pages/Shared/_ContentCardPartial.cshtml` |
| 空狀態 | `.feed-empty`（圖示＋一句說明＋下一步按鈕） |
| 需要後端資料的區塊 | `Involver/Views/Shared/Components/*`（View Component）；要加 Vue 互動時用 `vue-view-component` skill |

搜尋方式：`grep -rn "class=\"<關鍵字>" Involver/Pages Involver/Views`，以及 `Involver/wwwroot/css/*.css`。

**從畫面找原始碼**：畫面上的文字可能是 Razor 組出來的（例如「30 天」在程式裡是 `@days 天`），直接搜尋文字會找不到。先用 `Tools/PageInventory` 找到頁面檔，再看它用到的 partial；或在瀏覽器看元素的 class，再搜尋 class。

## 2. 寫法

- **顏色**一律用變數，新樣式優先用 M3 色彩角色 `--md-*`，底色與前景色成對使用（`--md-primary`／`--md-on-primary`、`--md-secondary-container`／`--md-on-secondary-container`、`--md-surface-container`／`--md-on-surface`；實心按鈕、選中狀態用 `--md-primary-fill`／`--md-on-primary-fill`）。舊變數 `--primary-accent`、`--card-bg-color`、`--border-color`、`--text-color` 是別名，可以沿用。Bootstrap 的 `--bs-*` 已對應到 M3 角色（info 對應 tertiary、danger 對應 error）。色值定義在 `site.css` 開頭，深色模式寫在 `[data-bs-theme="dark"]` 區塊；新顏色先加變數，淺色與深色都要給值，再到 `/Theme` 頁看即時對比。
- **狀態**：選中用平面的角色色，滑鼠移過、按下用 `color-mix(in oklab, <前景色> 8%／12%, transparent)` 疊狀態層，不要用漸層。品牌漸層 `--brand-gradient` 只用在頂部導覽列與首頁的 `.home-cta`。
- **CSS 類別**用 BEM（`.feed-card__title--muted`），不要用 ID 選擇器。每個區塊內的屬性**依字母排序**，並放進 `site.css` 對應的章節。章節順序：根變數 → 基礎與全域樣式 → 佈局 → 導覽列 → 卡片 → 按鈕 → 元件（對 Bootstrap 元件的覆寫）→ 自訂功能樣式（留言區、擲骰、標籤雲等）→ 通用類別 → 動畫（keyframes）。
- **`<nav>`**：`site.css` 會給 `.container` 裡的 `<nav>` 加上圓角，新的 `<nav>` 元件不要圓角時要自己覆寫。
- **Razor**：用 Tag Helper；輸出 HTML 用 `@Html.AntiXssRaw`；資料查詢與計算放在 PageModel，不要寫在 .cshtml 裡。
- **無障礙**：
  - 焦點要看得見（`:focus-visible`）
  - 觸控目標至少 40～48 px
  - 只有圖示的按鈕要有 `aria-label`
  - 圖片要有 `alt`
  - 淺色與深色模式的對比都要足夠
- **間距**以 4／8 px 為單位（Bootstrap 的 `gap-2`、`p-3` 等）。狀態層：滑鼠移過約 8%、焦點與按下約 12%。

### 效能

這些規則來自 PageSpeed Insights 對首頁的報告（#358），都是寫法造成、以後還會再犯的問題。`Tools/FrontendLint` 會檢查其中可以自動判斷的部分。

- **`<head>` 不要再加會阻斷算繪的資源**（FrontendLint：`html-render-blocking`）。`_Layout.cshtml` 和 `@section Head`／`Styles` 的內容每次載入都要先下載完才會畫出畫面。
  - 外部腳本加 `defer`、`async` 或用 `type="module"`。
  - 第三方的 CSS 不是首屏必要的，改用 `rel="preload" as="style"` 加 `onload`，並附 `<noscript>` 備援（寫法見 `_Layout` 的 Noto Sans TC）。
  - 真的必須在第一次繪製前載入的（Bootstrap、Font Awesome、深色模式切換），在上一行加 `@* felint-ignore html-render-blocking：原因 *@`。
- **第三方腳本只在用到的地方載入**：不要放進每一頁都會載入的 `site.js` 或 `_Layout`。只有某些頁面用到的，放在那一頁的 `@section Scripts`（例如 Facebook SDK 只在有分享按鈕的頁面）。藏在選單裡的，等使用者打開時才載入（例如頁首的 Google 自訂搜尋，見 `site.js` 的 `initSiteSearch`）。
- **只有部分頁面用到的 CSS、JS 不要放進 `_Layout`**，放在該頁的 `@section Styles`／`Scripts`。
- **圖片**（FrontendLint：`html-img-loading`）：
  - 每個 `<img>` 都寫明 `loading`。首屏的主要圖片用 `loading="eager"`，最大的那張（LCP）再加 `fetchpriority="high"`；其他用 `loading="lazy"`。
  - 外部圖床的圖片在小尺寸位置（卡片、列表、頭像）要用縮圖：Imgur 用 `ImageThumbnail.Imgur()`。原圖寬度超過顯示寬度×裝置像素比的 1.5 倍，UiAudit 會列在 `oversizedImages`。
  - 加上 `width`／`height` 或 CSS 的 `aspect-ratio`，避免圖片載入後版面位移（CLS）。
- **裝飾用的文字**（浮水印、大號的步驟編號）用偽元素的 `content` 顯示，不要放成頁面文字，否則對比檢查會把淡色的裝飾當成內文。
- **新增第三方服務前先想清楚**：每多一個網域，手機就多一次 DNS＋TLS 連線（慢速 4G 約 0.5～1 秒）。能用網站自己的檔案就不要加新網域。

### 修改範圍

- **只修使用者要求的問題**。檢查時看到其他既有的問題（例如旁邊的按鈕對比也不足），不要順手修，在回報時列出來讓使用者決定。順手修會讓 PR 變大，也可能改到使用者不想動的設計。
- **改到共用樣式**（`.btn-primary`、主題變數等）時，影響的是全站。回報時說明還有哪些地方跟著變，並至少再看一個用到它的頁面。
- **同一個問題在另一個主題也不合格時要先講**。例如深色模式的對比修好了，但淺色模式原本也只有 2.92：在回報的最前面說明，並問使用者要不要一起修，不要只報修好的那一半。

## 3. Modern Web Guidance

先看 Bootstrap 有沒有，再決定要不要查：

- **Bootstrap 已有的元件**（modal、dropdown、tooltip、collapse、offcanvas、表單樣式），沿用 Bootstrap，維持全站一致。這種情況不必查 `modern-web-guidance`；套用既有的 class、改文字、調間距也不必查。
- **Bootstrap 沒有的功能**，才採用原生 API 或 CSS。要用原生 API（dialog、popover、表單驗證 API 等）、比較新的 CSS 功能（container query、anchor positioning、view transition、`color-mix` 等），或是做載入效能、無障礙的改善時，先用 `modern-web-guidance` skill 查最新做法再寫。
- 目標是 **Baseline Widely available**。比這個新的功能要依 guide 提供 fallback；fallback 只寫輕量的自訂程式（約 20 行以內），不引入 npm 套件或 polyfill 套件。
- 原生功能必須同時支援 `site.css` 的主題變數與 `[data-bs-theme="dark"]`。

## 4. 驗證（依改了什麼決定要看幾種情況）

每次修改都要在瀏覽器看過，但要看的情況依變更決定，不必每次都做全套：

| 改了什麼 | 要看的情況 | 自動檢查（第 5 步） |
|---|---|---|
| 只改文字或圖示，版面不變 | 一種情況截一張圖。文字變長、可能換行或撐開版面時，加看 375 px | 不必跑 |
| 顏色、邊框、陰影、滑鼠移過等狀態 | 淺色＋深色 | 兩種都跑（看對比） |
| 版面、間距、尺寸、新增或移除元素 | 桌面寬度＋375 px；有用到顏色變數以外的新顏色時，再加另一個主題 | 兩種都跑（看水平捲動、觸控目標） |
| 新元件、共用樣式（主題變數、`.btn-*`、`_Layout`、共用 partial），或判斷不了 | 淺色、深色、375 px 三種都看 | 三種都跑 |

在回報與 PR 的驗收證據寫出看了哪幾種情況；沒看的情況寫在「未驗證」並說明為什麼不受影響（例如「只改文字，沒有看深色模式」）。

1. **啟動網站並登入**：用 `run-involver` skill。要測哪個身分，就用 `Tools/DevSeed` 的測試帳號。
2. **找頁面網址與需要的身分**：
   ```
   cd Tools/PageInventory
   dotnet run pages.cs -- --filter <關鍵字>
   ```
3. **要修的是量得出來的問題時，改之前先量一次、截一張圖**：對比不足、觸控目標太小、水平捲動、載入效能這類問題，在要修的那個情況（例如深色模式）跑第 5 步的自動檢查並截圖，記下修改前的數字。少了這一步，就沒辦法證明是這次修好的，也分不出哪些問題原本就有。新增功能、改文字或調整版面不必先量。
4. **改完後依上表檢查**：

   | 情況 | 怎麼切換 |
   |---|---|
   | 淺色、桌面寬度 | `localStorage.setItem('theme', 'light'); location.reload();` |
   | 深色、桌面寬度 | `localStorage.setItem('theme', 'dark'); location.reload();` |
   | 手機寬度 375 px | Claude Code 用 `resize_window`（寬 375、高 812）；其他環境用 DevTools 的裝置模式。不能有水平捲動 |

   - 網站預設的主題是 `auto`（跟著系統），所以要看淺色或深色時都要明確指定，不要假設一開始是淺色。
   - 驗證完用 `localStorage.removeItem('theme')` 還原主題，並把視窗改回桌面大小。
5. **自動檢查**：第一次把 `Tools/UiAudit/ui-audit.js` 的完整內容交給瀏覽器執行。它會把自己存進 sessionStorage，同一個分頁之後（重新整理後也可以）只要執行：
   ```
   eval(sessionStorage.getItem('uiAudit'))
   ```
   - 回傳 `error`（viewport 是 0×0）代表瀏覽器面板被隱藏，量到的數字都不能用。先顯示面板或用 `resize_window` 設定大小，再重跑。
   - 正常時回傳水平捲動、缺 aria-label、觸控目標過小、缺 alt、表單欄位缺 label、label for 對不到、重複 id、對比不足的清單。新出現的問題要修掉；既有的問題依「修改範圍」處理。
   - `performance` 是這次載入的請求數、傳輸量、阻斷算繪的資源、第三方網域、過大圖片、首屏內 `loading="lazy"` 的圖片。只反映重新整理後的那一次載入，而且 dev server 是 Development 環境，所以只比較修改前後的差異；前後都要停用快取或強制重新整理（`cachedRequests` 是 0），否則快取命中的請求傳輸量是 0。改到 `_Layout`、共用 partial 或新增腳本、圖片時，把前後的數字寫進 PR 的驗收證據。
6. **截圖**：修改後的畫面給使用者看；第 3 步有截修改前的圖時，一起給。
7. **前端規範檢查**（顏色寫死、屬性排序、單引號、`var`、import map，以及 `.cshtml` 的阻斷算繪資源與 `<img loading>`）：
   ```
   cd Tools/FrontendLint
   dotnet run felint.cs
   ```
8. **收尾**：停掉 dev server、關閉瀏覽器分頁（見 `run-involver` 的「收尾」）。

## 5. 看 PageSpeed Insights 報告

使用者給 PageSpeed 報告（`pagespeed.web.dev` 的連結）要求改善時：

1. **手機與桌面都要看**：同一個連結加 `?form_factor=mobile`／`desktop`。不帶 API key 的 PageSpeed API 沒有配額，用瀏覽器開報告頁，展開各項稽核讀細節。
2. **每一項先分類**：
   - **一次性的設定**（HTML 壓縮、HTTP/2、快取標頭、安全標頭）：修掉就好，改在 `Program.cs` 或 `infra/` 的 Bicep，不用寫進 skill。這類變更的風險範圍是「部署」。
   - **寫法造成、以後會再犯的**：修掉之後，把規則補進上面的「效能」；能用程式判斷的，再加進 `Tools/FrontendLint` 或 `Tools/UiAudit`。
3. **正式站要部署後才會變**：合併 PR 不等於上線。修改前後的比較在本機用 UiAudit 的 `performance`，上線後再請使用者重跑 PageSpeed。
