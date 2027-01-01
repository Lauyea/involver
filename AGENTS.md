# Involver.tw 程式碼風格與開發指南

這份文件每個 session 都會載入，只寫這個專案特有的規定，以及每次都要遵守的規則。做法的細節放在 skill（第 9 節的表），需要時再讀。修改這份文件時，先想「刪掉這一行，Agent 會不會做錯」：不會就不要寫，skill 或工具已經有的只留一句指向。

## 1. 檔案與資料夾結構

  * 頁面：`Pages/<功能>/`（例如 `Pages/Novels/`）；帳號管理的頁面在 `Areas/Identity`。
  * 共用的頁面區塊（導覽列、頁尾、partial）：`Pages/Shared`。
  * View Component：`Views/Shared/Components/{名稱}/`。
  * 模型：`Models`，和 `PageModel` 分開；只為特定 View 設計的放在 `Models/ViewModels`。

## 2. C# 程式碼風格 (後端邏輯)

  * 查詢、篩選、排序、計算放在 PageModel，不要寫在 Razor 或 JavaScript 裡。
  * 命名：私有變數用 `_` 開頭的 `camelCase`（`_context`）；非同步方法以 `Async` 結尾。
  * 表單提交的資料用 `[BindProperty]`，跨請求的臨時資料用 `[TempData]`；避免 `ViewData` 和 `ViewBag`，優先使用強型別模型。
  * 新的函式、類別、方法以及 Model 參數都要有清楚的 XML 註解。
  * 格式、命名、CancellationToken 與 XML 註解由 `Tools/FormatCheck` 檢查改到的行（CI 也會檢查）。

## 3. Razor 標記 (在 `.cshtml` 檔案中)

  * HTML 渲染要使用 `@Html.AntiXssRaw`。
  * 使用 Tag Helper（`asp-for`、`asp-validation-for` 等），不用傳統的 HTML 輔助方法。
  * 重複出現的 UI（小說卡片、作者簡介區塊）做成 partial view；需要後端邏輯或從資料庫取資料的（側邊欄、使用者選單、留言）用 View Component。

## 4. 資料存取

  * 非同步操作一律傳入 `CancellationToken`；唯讀查詢使用 `AsNoTracking()`。
  * 查詢語句分行對齊，每個方法一行：
    ```csharp
    var items = await _context.Posts
        .Where(p => p.IsPublished)
        .AsNoTracking()
        .ToListAsync(cancellationToken);
    ```
  * 使用 Code First（migration 的流程見 `ef-migration` skill）。

## 5. API 設計

  * 路由是 `/api/v1/<複數資源>`（例如 `/api/v1/articles/{id}`），用 `GET`、`POST`、`PUT`、`DELETE` 對應讀取、新增、更新、刪除。
  * 長內容 String 要用 `CustomHtmlSanitizer.SanitizeHtml` 消毒。

## 6. 單元測試

  * 測試類別：`[待測類別名稱]Tests`，例如 `StringExtensionsTests`。
  * 測試方法：`[測試方法名稱]_[情境]_[預期結果]`，例如 `Roll_WithValidInput_ReturnsSuccess`。
  * Mock data：放在 `InvolverTest/TestData/<測試類別名稱>/`。

## 7. 前端開發規範

改畫面或 CSS 前先讀 `ui-change` skill；用 Vue 做互動區塊前先讀 `vue-view-component` skill。這裡只列每次都要記得的規則。

  * UI/UX 設計：
      * 設計原則參考 Material Design 3，但不引入 Material 元件庫。實作沿用 Bootstrap 5.3 與 `site.css` 的主題變數；先找現有的共用元件再新增。
      * 不要寫死顏色。新樣式優先用 M3 色彩角色 `--md-*`，底色與 `--md-on-*` 前景色成對使用。
      * 選中、滑鼠移過等狀態不用漸層。品牌漸層 `--brand-gradient` 只用在頂部導覽列（`.navbar-themed`）與首頁的 `.home-cta`。
      * 無障礙：鍵盤焦點要看得見、觸控目標至少 40～48 px 高、只有圖示的按鈕要有 `aria-label`、淺色與深色模式的對比都要足夠。
      * 修改 UI 都要在瀏覽器確認。要看淺色、深色、手機寬度（375 px）的哪幾種，見 `ui-change` 第 4 節的表；判斷不了就三種都看。
  * 瀏覽器支援：
      * **Browser Support:** This project's Baseline target is **Baseline Widely available**. 比這個新的功能要提供 fallback；fallback 只寫輕量的自訂程式（約 20 行以內），不引入 npm 套件或 polyfill 套件。
      * Bootstrap 已有的元件（modal、dropdown、tooltip 等）沿用 Bootstrap；沒有的才用原生 API 或 CSS。
      * 要用原生 API、比較新的 CSS 功能，或改善載入效能、無障礙時，先用 `modern-web-guidance` skill 查做法。套用 Bootstrap 元件或既有的 class、改文字、調間距不必查。
      * 原生功能必須同時支援 `site.css` 的主題變數與 `[data-bs-theme="dark"]`。
  * CSS：類別用 BEM 命名；不用 ID 選擇元素；區塊內的屬性依字母順序排列；樣式放進 `site.css` 對應的章節。
  * JavaScript：
      * 語法：`const`／`let`，不用 `var`；`===`；模板字面量；回呼用箭頭函式；2 個空格縮排、分號、單引號。常數用 `UPPER_SNAKE_CASE`。
      * 非同步函式一律以 `Async` 結尾。呼叫 API 的函式依 HTTP 方法決定開頭：GET 用 `get`、POST 用 `create`／`add`、PUT/PATCH 用 `update`、DELETE 用 `delete`／`remove`，例如 `updateUserProfileAsync`。
      * 公開的函式和類別使用 JSDoc，說明用途、`@param` 和 `@returns`。
      * 新的 JS 檔一律用 ES module，以 `<script type="module">` 載入；頁面專屬的放在頁面底部。
      * 全站共用的功能寫在 `wwwroot/js/site.js`。它是一般腳本，不是 module，裡面不能用 `import`/`export`；要讓其他 module 匯入的共用程式另外放成 module（例如 `/js/api-client.js`）。
  * Vue.js：互動性高的區塊（留言、投票、追蹤按鈕）用 View Component＋Vue 3（Options API），透過 import map 載入，不用打包工具。一律 `import { createApp } from 'vue'`，不依賴 `window.Vue`；`@click` 在 Razor 檔案中要寫成 `@@click`。

## 8. 相容性與相依性

  * .NET 版本：.NET 10。
  * Bootstrap 版本：v5.3.9。
  * 外部相依性：除非絕對必要，否則不要引入新的外部相依性。若有需要，先提出討論並說明原因。

### 先用現有的套件與 Helper

寫新的函式、解析器或工具類別前，先看下表；表上沒有的，再搜尋 `Involver/Helpers/`、`Involver/Services/`、`Involver/Extensions/`、`Involver/wwwroot/js/`。已經有的就沿用，不要另寫一份，並在 PR 的「變更」寫出沿用了哪些。

  * **要讀回的格式不手寫解析**：Markdown、HTML、JSON、CSV 這類要從文字解析回結構的，一律用下表的套件，不用 regex 或逐行比對。手寫的解析容易漏掉例外情況（例如長文字裡的 `---`），regex 也可能被特意構造的內容拖到 O(n²)。只**產生**這些格式的可以用 `StringBuilder`，但使用者的內容要跳脫。
  * 新增套件或全站共用的 Helper 時，同一個 PR 更新這張表。

| 要做的事 | 用這個 | 範例（路徑從 `Involver/` 算起） |
|---|---|---|
| 解析 Markdown、Markdown → HTML | Markdig | `Pages/Functions/MarkdownToHtml.cshtml.cs` |
| HTML → Markdown | ReverseMarkdown | `Helpers/MarkdownExportHelper.cs` |
| HTML → 純文字、摘要 | `StringExtensions.ToPlainTextPreview`（AngleSharp 的分詞器） | `Extensions/StringExtensions.cs` |
| 章節與文章的內文（消毒、目錄、閱讀時間），結果有快取 | `RenderedContentCache`；要先通過可見性檢查才呼叫 | `Pages/Articles/Details.cshtml.cs` |
| 文章列表的內文預覽，不讀整篇內文 | `ArticlePreviewHelper.BuildAsync` | `Pages/Feed/FollowArticles.cshtml.cs` |
| 解析或改寫 HTML（找標題、移除元素） | HtmlAgilityPack，內容要先消毒 | `Helpers/TableOfContentsHelper.cs` |
| 純文字 → HTML 段落 | `StringExtensions.PlainTextToHtml` | `Extensions/StringExtensions.cs` |
| HTML 消毒 | `CustomHtmlSanitizer.SanitizeHtml`（HtmlSanitizer） | `Helpers/CustomHtmlSanitizer.cs` |
| 誰看得到、誰能互動、誰能發言（刪除、封鎖、私人房間與成員、排定發布） | `ContentVisibility` 的 `WhereReadable`、`WhereInteractable`、`WhereCommentable`，觀看者用 `User.ToContentViewer`，公開列表用 `ContentViewer.Anonymous`；不要自己組合 `IsDeleted`、`Block`、`Visibility`、`PublishAt` | `Pages/Episodes/Details.cshtml.cs` |
| 被封鎖的會員 | 全站的寫入預設擋下（`BannedMemberFilter`），不必自己檢查；要放行才標 `[AllowBannedMember]` | `Controllers/FollowsApiController.cs` |
| 存檔後的附帶工作（任務、通知、成就）失敗只記錄 | `TryFollowUpAsync` | `Extensions/FollowUpWorkExtensions.cs` |
| 登入成功後的處理（補建 Profile、登入時間、每日任務、成就、回到原本的頁面） | `ISignInCompletion.CompleteAsync`；新增登入方式時也要呼叫 | `Areas/Identity/Pages/Account/Login.cshtml.cs` |
| 會員寫入的次數上限 | 所有寫入 API 預設依會員 ID 限流（`MemberWriteLimiter`），不必自己檢查；會新增內容或自動送出紀錄的 API 要標 `[MemberWriteGroup]` | `Controllers/CommentsApiController.cs` |
| JSON 序列化與解析 | `System.Text.Json` | |
| 匯出 CSV | `CsvHelper` | `Helpers/CsvHelper.cs` |
| 產生圖片 | 瀏覽器的 Canvas（不在伺服器繪圖，正式環境只有一顆核心） | `wwwroot/js/tools/create-cover.js` |
| 前端呼叫 API、帶 anti-forgery token | `sendJsonAsync`、`getCsrfHeaders` | `wwwroot/js/api-client.js` |
| 倒數計時（伺服器給剩餘毫秒數，不受瀏覽器時區影響） | 伺服器 `CountdownHelper`；前端 `getCountdownEnd`、`getCountdownText`、`createCountdownTimer` | `Helpers/CountdownHelper.cs`、`wwwroot/js/countdown.js` |
| `datetime-local` 的預設值（伺服器當成台灣時間，不受瀏覽器時區影響） | `toTaiwanInputValue` | `wwwroot/js/taiwan-time.js` |
| 從一個 modal 接著打開另一個（Bootstrap 一次只支援一個） | `hideModalAsync` | `wwwroot/js/modal.js` |
| 圖表 | Chart.js＋`createChart`（套用主題色與深色模式） | `wwwroot/js/charts/chart-theme.js` |
| 標籤輸入 | Tagify | `wwwroot/js/components/tag-input.js` |
| 富文字編輯器 | CKEditor 5 | `wwwroot/js/ckeditor-setup.js` |
| modal、dropdown、tooltip 等 UI 元件 | Bootstrap 5.3（見第 7 節） | |

## 9. Agent 工作流程

這一節適用於所有 AI Agent（Claude Code、Antigravity、Copilot 等）。

### 一定要遵守的規則

  * **用繁體中文回覆**；程式碼識別名稱維持原樣。
  * **實作前先判斷要不要停下來等使用者確認**：會改檔案的任務，在改第一個檔案之前，依序看下面三項，照第一個符合的做。
      1. **工作很大**（例如新功能、有 migration、要改很多個頁面）：列出下面的「目標、做法、假設」，有疑問也在這時一起問，然後停下來等確認。需求看起來很清楚也要停，因為大型工作方向錯了，重做和重看都很花時間。issue 裡已經有使用者寫好或確認過的三段，而且打算照做，就不用再問；有新畫面但還沒確認過草圖時，只補草圖。
      2. **工作不大，但需求有不清楚的地方，而且猜錯會需要大幅重做**：只問那個問題，並附上建議的答案，然後停下來等回答。不必列出三段。
      3. **其他情況直接做**：小地方的猜測（例如按鈕文字）先自己決定，寫進假設。

    做到一半才發現符合第 1 或第 2 項，就停下來照那一項處理。實作前沒有列過三段的，在詢問 commit 時列出。

    三段都要簡單扼要，只寫使用者需要檢查的內容；使用者修正後，重列有變動的段落：
      * **目標**：我理解要達成什麼、做完的樣子是什麼。
      * **做法**：會改哪些檔案或區塊、大致步驟。有新的頁面、對話框或操作時，先讀 `ui-change` skill 第 1 節，照它的格式附上畫面草圖。
      * **假設**：需求沒寫明、由我自己判斷的地方，包含範圍外不做的事；沒有就寫「無」。

    不必停下來確認的情況：只回答問題或讀檔、改錯字或措辭、使用者已經指定改哪裡與怎麼改的單一修改、依剛確認過的內容繼續做的下一步、沒有人可以確認的排程或背景 session。不改檔案的探索可以先做。
  * **master 只能透過 PR 修改**：commit 前確認目前分支；在 master 上要先建立 `feature/`、`fix/`、`debug/`、`refactor/` 分支。
  * **commit 前要先取得使用者同意**：告訴使用者分支、檔案與 commit 訊息，等確認後才 commit。
  * **commit 或開 PR 前先讀 `issue-to-pr` skill**，不是從 issue 開始的工作也一樣。風險等級的判斷標準、code review 的算法與 PR 模板都在裡面。
  * **commit 前先判斷風險等級，PR 要標明等級並附驗收證據**：寫成 `<等級> - <範圍>`（例如 `Low - 外觀`、`Critical - 資料`），讓使用者依等級決定要看多深。判斷不了就選高一級。
  * **程式碼變更超過 200 行，或有 `High`／`Critical` 的區塊，commit 前先 code review**：行數只算 `.cs`、`.cshtml`、`.js`、`.css` 的新增＋刪除，不算測試；只改文字（`.md`）的 `Agent`、`文件` 區塊不必 review。Claude Code 的 hook 只擋行數，`High`／`Critical` 要自己遵守。
  * **開完 PR 只回報連結，不要查詢、輪詢或回報 CI 狀態**：Claude 桌面版開啟這個 PR 的 Auto-fix，CI 失敗時由 app 叫醒 session；其他 Agent 等使用者說 CI 失敗再處理。
  * **在自己的 server 上截圖驗證**：能在瀏覽器看到的變更，在自己的分支或 worktree 啟動 dev server，打開改到的頁面截圖，作為 PR 的驗收證據。一律用 `.claude/dev-server.mjs` 啟動（`preview_start` 的 `involver` 也是），port 被占用時會自動換一個。
  * **驗證完要釋放資源**：停掉自己的 dev server、關閉瀏覽器分頁。`dotnet build-server shutdown` 會影響整台機器，只在這個 session 的工作都做完時執行一次。不認得的 `dotnet`／`VBCSCompiler` 行程可能是使用者 IDE 的，不要擅自結束。
  * **手寫 migration SQL 一律包 `EXEC(N'...')`**，部署前跑 `Tools/MigrationCheck`（見 `ef-migration` skill）。
  * **實體 In 幣（綠界儲值）尚未上線**：`ECPay:Enabled` 預設必須維持 `false`，金流程式不要當成已上線的功能。
  * **會寫入資料的工具與測試只能連本機資料庫。**
  * **worktree 裡沒有 `Involver/appsettings.json` 與 `appsettings.Development.json` 時，從主目錄複製過來**：兩個檔案都被 gitignore，只有 Claude Code 建立的 worktree 會自動複製。
  * **worktree 要改 schema 或大量改資料時，用自己的資料庫副本**：本機的 `Involver` 是所有 session 共用的。副本名稱要寫進 worktree 的 `.claude/dev-database.local` 和 `Involver/appsettings.Development.json` 兩處，不要改 `.claude/launch.json`；開完 PR 後刪掉副本與快照（步驟見 `run-involver` skill）。

### Skills 與工具

共用的 skill 放在 `.agents/skills/`。Claude Code 透過本機 junction `.claude/skills` 讀取同一份；clone 後執行一次 `cd Tools/AgentSkills && dotnet run skills.cs` 建立。不支援 skills 的 Agent，請依下表直接讀對應的 `SKILL.md`。

| Skill | 什麼時候用 |
|---|---|
| `issue-to-pr` | 開始做 issue、建立分支、commit、開 PR |
| `ef-migration` | 新增或修改 Entity、schema、資料搬移 |
| `ui-change` | 修改畫面、CSS、深色模式、手機版、無障礙、載入效能 |
| `vue-view-component` | 用 View Component＋Vue 做互動區塊 |
| `dependency-upgrade` | 升級 NuGet、LibMan 套件或修弱點 |
| `dev-tool` | 在 `Tools/` 新增開發工具 |
| `run-involver` | 啟動網站、用不同身分登入、在瀏覽器驗證 |
| `deploy-check` | 部署到正式環境前的檢查 |

  * 開發工具都在 `Tools/`，清單與用法見 `Tools/README.md`。要測試帳號、資料庫快照、頁面路由、格式或 UI 檢查時，先看那裡，不要另寫腳本。
  * 裝在使用者層級、不在 repo 裡：`modern-web-guidance` skill（前端寫法），以及 Microsoft Learn MCP（`https://learn.microsoft.com/api/mcp`，.NET 10、ASP.NET Core、EF Core 的官方文件）。比訓練資料新的 .NET API 一律先查再寫。
  * 命令列工具：`gh`（issue、PR）、`az`（查詢正式環境）、Bicep CLI（`infra/`）。在 Azure Portal 改了設定要同步改 Bicep，並用 `infra/whatif.ps1` 確認沒有差異（見 `infra/README.md`）。
