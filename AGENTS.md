# Involver.tw 程式碼風格與開發指南

目標： 確保程式碼清晰、易讀、一致，提升團隊協作效率，並利於 AI 夥伴（如 Claude Code、Antigravity、Copilot）學習與遵循。Agent 的工作流程、skills 與開發工具見第 9 節。

這份文件只寫這個專案特有的規定，以及每次都要遵守的規則。做法的細節放在 skill（第 9 節的表），需要時再讀。

## 1. 檔案與資料夾結構

  * 頁面：放在 `Pages/<功能>/`（例如 `Pages/Novels/`），每個頁面由 `.cshtml` 和對應的 `.cshtml.cs` 組成。
  * 帳號管理：相關頁面放在 `Areas/Identity`。
  * 共用視圖：共用的頁面區塊（導覽列、頁尾、partial）放在 `Pages/Shared`。
  * 共用元件：View Component 放在 `Views/Shared/Components/{名稱}/`。
  * 模型：強型別模型放在 `Models`，和頁面模型 `PageModel` 分開；只為特定 View 設計的資料模型放在 `Models/ViewModels`。

## 2. C# 程式碼風格 (後端邏輯)

  * 資料處理優先在 C# 完成：查詢、篩選、排序、計算放在 PageModel，不要寫在 Razor 或 JavaScript 裡。
  * 命名：私有變數用 `_` 開頭的 `camelCase`（`_context`）；類別、方法、公有屬性用 `PascalCase`；非同步方法以 `Async` 結尾。
  * `OnGet`／`OnPost` 保持精簡，主要處理資料獲取、綁定和重導向。
  * 表單提交的資料用 `[BindProperty]`，跨請求的臨時資料用 `[TempData]`；避免 `ViewData` 和 `ViewBag`，優先使用強型別模型。
  * 新的函式、類別、方法以及 Model 參數都要有清楚的 XML 註解。
  * 格式、命名、CancellationToken 與 XML 註解由 `Tools/FormatCheck` 檢查改到的行。

## 3. Razor 標記 (在 `.cshtml` 檔案中)

  * 每個頁面的頂部定義強型別模型：`@model involver.Pages.Articles.IndexModel`。
  * 保持 Razor 檔案簡潔，避免複雜的 C# 邏輯。
  * HTML 渲染要使用 `@Html.AntiXssRaw`。
  * 優先使用 Tag Helper（`asp-for`、`asp-validation-for` 等），不用傳統的 HTML 輔助方法。
  * 重複出現的 UI（小說卡片、作者簡介區塊）做成 partial view；需要後端邏輯或從資料庫取資料的（側邊欄、使用者選單、留言）用 View Component。

## 4. 資料存取

  * 非同步操作：一律使用 `async/await` 搭配 `CancellationToken`。
  * 唯讀查詢使用 `AsNoTracking()`。
  * 查詢語句分行對齊：
    ```csharp
    var items = await _context.Posts
        .Where(p => p.IsPublished)
        .OrderByDescending(p => p.CreatedAt)
        .AsNoTracking()
        .ToListAsync(cancellationToken);
    ```
  * 使用 Code First 的方式開發（migration 的流程見 `ef-migration` skill）。

## 5. API 設計

  * RESTful 風格：路由是 `/api/v1/<複數資源>`（例如 `/api/v1/articles`、`/api/v1/articles/{id}`），用 `GET`、`POST`、`PUT`、`DELETE` 對應讀取、新增、更新、刪除。
  * 長內容 String 要用 `CustomHtmlSanitizer.SanitizeHtml` 消毒。

## 6. 單元測試

  * 測試類別：`[待測類別名稱]Tests`，例如 `StringExtensionsTests`。
  * 測試方法：`[測試方法名稱]_[情境]_[預期結果]`，例如 `Roll_WithValidInput_ReturnsSuccess`、`GetTimePeriod_WhenTimeIsNull_ThrowsArgumentNullException`。
  * Mock data：放在 `InvolverTest/TestData/<測試類別名稱>/`，例如 `InvolverTest/TestData/DiceHelperTests/valid-dice-rolls.json`。

-----

## 7. 前端開發規範

這裡只列每次都要記得的規則。畫面與 CSS 的寫法、驗證方式見 `ui-change` skill；用 Vue 做互動區塊見 `vue-view-component` skill。

  * UI/UX 設計：
      * 設計原則參考 [Material Design 3](https://m3.material.io/)，但不引入 Material 元件庫。實作沿用 Bootstrap 5.3 與 `site.css` 的主題變數。
      * 不要寫死顏色。新樣式優先用 M3 色彩角色 `--md-*`，底色與 `--md-on-*` 前景色成對使用；所有角色與對比可在 `/Theme` 頁檢查。
      * 先找現有的共用元件再新增（清單見 `ui-change`）。
      * 選中、滑鼠移過等狀態用平面的角色色加狀態層，不用漸層。品牌漸層 `--brand-gradient` 只用在頂部導覽列（`.navbar-themed`）與首頁的 `.home-cta`。
      * 無障礙：鍵盤焦點要看得見（`:focus-visible`）、觸控目標至少 40～48 px 高、只有圖示的按鈕要有 `aria-label`、顏色對比在淺色與深色模式都要足夠。
      * 修改 UI 都要在瀏覽器確認。要看淺色、深色、手機寬度（375 px）的哪幾種，依改了什麼決定（`ui-change` 第 4 節的表）；判斷不了就三種都看。

  * 瀏覽器支援與 Modern Web Guidance：
      * **Browser Support:** This project's Baseline target is **Baseline Widely available**. 比這個新的功能要依 guide 提供 fallback；fallback 只寫輕量的自訂程式（約 20 行以內），不引入 npm 套件或 polyfill 套件。
      * 與 Bootstrap 的取捨：Bootstrap 已有的元件（modal、dropdown、tooltip、collapse、offcanvas、表單樣式）沿用 Bootstrap，維持全站一致；Bootstrap 沒有的功能才採用原生 API 或 CSS。
      * 要用原生 API（dialog、popover、表單驗證 API 等）、比較新的 CSS 功能，或做載入效能、無障礙的改善時，先用 `modern-web-guidance` skill 查詢做法。套用 Bootstrap 元件或既有的 class、改文字、調間距不必查。
      * 原生功能必須同時支援 `site.css` 的主題變數與 `[data-bs-theme="dark"]`。

  * CSS：類別用 BEM 命名；用類別而不是 ID 選擇元素；每個區塊內的屬性依字母順序排列；樣式放進 `site.css` 對應的章節（章節順序見 `ui-change`）。

  * JavaScript：
      * 語法：優先使用 `const`，需要重新賦值才用 `let`，嚴禁使用 `var`；字串拼接用模板字面量 (`` ` ``)；比較用 `===` / `!==`。
      * 函式：回呼與行內函式用箭頭函式 `=>`。具名的頂層函式用 `function` 宣告或 `const` 箭頭函式都可以，同一個檔案保持一致。
      * 格式：2 個空格縮排，不使用 Tab；陳述式結尾加分號 `;`；字串一律使用單引號 `'`。
      * 命名：變數與函式用 `camelCase`（`novelCount`），類別用 `PascalCase`（`NovelService`），常數用 `UPPER_SNAKE_CASE`（`MAX_LIMIT`）。
      * 非同步函式一律以 `Async` 結尾，呼叫 API 的函式也一樣，並依 HTTP 方法決定開頭：
          * GET：`get`，例如 `getUserProfileAsync`。
          * POST：`create` 或 `add`，例如 `createArticleAsync`。
          * PUT/PATCH：`update`，例如 `updateUserProfileAsync`。
          * DELETE：`delete` 或 `remove`，例如 `deleteCommentAsync`。
      * 註解：公開的函式和類別使用 JSDoc，說明用途、參數 (`@param`) 和返回值 (`@returns`)。
        ```javascript
        /**
         * 根據小說ID取得小說詳細資訊
         * @param {string} novelId - 小說的唯一ID
         * @returns {Promise<Object>} 包含小說標題和內容的物件
         */
        async function getNovelDetailsAsync(novelId) {
          // ...
        }
        ```
      * 模組與位置：
          * 新的 JS 檔一律用 ES module（`import`/`export`，以 `<script type="module">` 載入）。頁面專屬的 JavaScript 放在頁面底部，避免阻擋頁面渲染。
          * 全站共用的功能寫在 `wwwroot/js/site.js`。它是每一頁都載入的一般腳本，不是 module，裡面不能用 `import`/`export`；要讓其他 module 匯入的共用程式另外放成 module（例如 `/js/api-client.js`）。

  * Vue.js：互動性高的區塊（留言、投票、追蹤按鈕）用 View Component＋Vue 3（Options API）增強，透過 import map 直接載入 ES module，不用打包工具。一律 `import { createApp } from 'vue'`，不依賴 `window.Vue`；Vue 的 `@click` 在 Razor 檔案中要寫成 `@@click`。檔案結構、`data-*` 傳值、屬性順序與 API 呼叫見 `vue-view-component` skill。

## 8. 相容性與相依性

  * .NET 版本：以 .Net 10 規格撰寫 C# 程式碼。
  * Bootstrap 版本：v5.3.9。
  * 外部相依性：除非絕對必要，否則避免引入新的外部相依性。若有需要，必須在團隊中提出討論並說明原因。

### 先用現有的套件與 Helper

寫新的函式、解析器或工具類別前，先看下表；表上沒有的，再搜尋 `Involver/Helpers/`、`Involver/Services/`、`Involver/Extensions/`、`Involver/wwwroot/js/`。已經有的就沿用，不要另寫一份。

  * **要讀回的格式不手寫解析**：Markdown、HTML、JSON、CSV 這類要從文字解析回結構的，一律用下表的套件，不用 regex 或逐行比對。手寫的解析容易漏掉例外情況（例如長文字裡的 `---`），regex 也可能被特意構造的內容拖到 O(n²)。只**產生**這些格式的可以用 `StringBuilder`，但使用者的內容要跳脫。
  * 新增套件或全站共用的 Helper 時，同一個 PR 更新這張表。

| 要做的事 | 用這個 | 範例（路徑從 `Involver/` 算起） |
|---|---|---|
| 解析 Markdown、Markdown → HTML | Markdig | `Pages/Functions/MarkdownToHtml.cshtml.cs` |
| HTML → Markdown | ReverseMarkdown | `Helpers/MarkdownExportHelper.cs` |
| 解析或改寫 HTML（取純文字、摘要、找標題） | HtmlAgilityPack | `Extensions/StringExtensions.cs`（`StripHTML`、`ToPlainTextPreview`）、`Helpers/TableOfContentsHelper.cs` |
| 純文字 → HTML 段落 | `StringExtensions.PlainTextToHtml` | `Extensions/StringExtensions.cs` |
| HTML 消毒 | `CustomHtmlSanitizer.SanitizeHtml`（HtmlSanitizer） | `Helpers/CustomHtmlSanitizer.cs` |
| JSON 序列化與解析 | `System.Text.Json` | |
| 匯出 CSV | `CsvHelper` | `Helpers/CsvHelper.cs` |
| 產生圖片 | 瀏覽器的 Canvas（不在伺服器繪圖，正式環境只有一顆核心） | `wwwroot/js/tools/create-cover.js` |
| 前端呼叫 API、帶 anti-forgery token | `sendJsonAsync`、`getCsrfHeaders` | `wwwroot/js/api-client.js` |
| 圖表 | Chart.js＋`createChart`（套用主題色與深色模式） | `wwwroot/js/charts/chart-theme.js` |
| 標籤輸入 | Tagify | `wwwroot/js/components/tag-input.js` |
| 富文字編輯器 | CKEditor 5 | `wwwroot/js/ckeditor-setup.js` |
| modal、dropdown、tooltip 等 UI 元件 | Bootstrap 5.3（見第 7 節） | |

## 9. Agent 工作流程

這一節適用於所有 AI Agent（Claude Code、Antigravity、Copilot 等）。

### 一定要遵守的規則

  * **實作前先列出理解，等使用者確認才動手**：會改檔案的任務，在改第一個檔案之前，用下面三段回覆使用者，然後停下來等確認。使用者修正後，照修正的內容重列有變動的段落。
      * **目標**：我理解要達成什麼、做完的樣子是什麼。
      * **做法**：會改哪些檔案或區塊、大致步驟。
      * **假設**：需求沒寫明、由我自己判斷的地方，包含範圍外不做的事；沒有就寫「無」。

    每段簡單扼要，只寫使用者需要檢查的內容。以下情況不必列：只回答問題或讀檔、改錯字或措辭、使用者已經指定改哪裡與怎麼改的單一修改、依剛確認過的內容繼續做的下一步、排程或背景執行而沒有人可以確認的 session。讀檔、搜尋這類不改檔案的探索可以先做，再列出理解。
  * **master 只能透過 PR 修改**：commit 前確認目前分支（`git rev-parse --abbrev-ref HEAD`）；在 master 上要先建立 `feature/`、`fix/`、`debug/`、`refactor/` 分支。
  * **commit 前要先取得使用者同意**：告訴使用者分支、檔案與 commit 訊息，等確認後才 commit。
  * **程式碼變更超過 200 行，或風險等級有 `High`／`Critical` 的區塊，commit 前先 code review**：行數只算 `.cs`、`.cshtml`、`.js`、`.css` 的新增＋刪除，不算測試（`InvolverTest/`）；風險等級在 commit 前就要判斷（見下一節），只改文字（`.md`）的 `Agent`、`文件` 區塊不必 review。算法、review 等級與方式見 `issue-to-pr` skill。
  * **開完 PR 只回報連結，CI 交給監看功能**：CI 跑得慢，不要自己查詢、輪詢或回報 CI 狀態。Claude 桌面版開完 PR 後開啟這個 PR 的 Auto-fix，CI 失敗時由 app 叫醒 session 來修；其他 Agent 等使用者說 CI 失敗再處理（做法見 `issue-to-pr` skill）。
  * **先用現有的套件與 Helper，要讀回的格式不手寫解析**：寫新的函式或解析器前先看第 8 節的對照表，PR 的「變更」寫出沿用了哪些。
  * **用繁體中文回覆**；程式碼識別名稱維持原樣。
  * **驗證完要釋放資源**：停掉自己的 dev server、關閉瀏覽器分頁。`dotnet build-server shutdown` 只在這個 session 的工作都做完時執行一次（它會關掉整台機器的 build server，拖慢其他 worktree）。不認得的 `dotnet`／`VBCSCompiler` 行程可能是使用者 IDE 的，不要擅自結束。
  * **手寫 migration SQL 一律包 `EXEC(N'...')`**，部署前跑 `Tools/MigrationCheck`（原因見 `ef-migration` skill）。
  * **實體 In 幣（綠界儲值）尚未上線**：`ECPay:Enabled` 預設必須維持 `false`，金流程式不要當成已上線的功能。
  * 會寫入資料的工具與測試只能連本機資料庫。
  * **worktree 裡沒有 `Involver/appsettings.json` 與 `appsettings.Development.json` 時，從主目錄複製過來**：這兩個檔案被 gitignore。Claude Code 建立的 worktree 會依 `.worktreeinclude` 自動複製；Antigravity 等其他工具或手動 `git worktree add` 不會，少了它們用 Visual Studio、`dotnet run`、`dotnet ef` 會報「尚未初始化 ConnectionString 屬性」（見 `run-involver` skill）。
  * **worktree 要改 schema 或大量改資料時，用自己的資料庫副本**：本機的 `Involver` 是所有 session 共用的。副本名稱寫進 worktree 的 `.claude/dev-database.local`，worktree 裡 `Involver/appsettings.Development.json` 的資料庫也改成副本（Visual Studio、`dotnet run`、`dotnet ef` 讀這個檔案），不要改 `.claude/launch.json`。開完 PR 後刪掉副本與快照（步驟見 `run-involver` skill）。
  * **PR 要標明風險等級並附驗收證據**：讓使用者依等級決定要看多深，不必每個 PR 都從頭重現（等級見下一節，PR 模板見 `issue-to-pr` skill）。
  * **在自己的 server 上截圖驗證**：能在瀏覽器看到的變更，在自己的分支或 worktree 啟動 dev server，打開改到的頁面截圖，截圖就是 PR 驗收證據的依據（做法見 `issue-to-pr` skill）。

### PR 風險等級

人工驗收是產出速度的瓶頸，所以依風險決定使用者要花多少注意力。風險寫成 `<等級> - <範圍>`，例如 `Low - 外觀`、`High - Agent`、`Critical - 資料`：等級說要花多少注意力，範圍說改到什麼，兩者各自判斷。

**等級**：看出錯的代價。

| 等級 | 判斷 | 使用者驗收方式 |
|---|---|---|
| `None` | 不改變任何行為 | 看摘要與 CI 結果 |
| `Low` | 出錯容易發現，影響單一頁面或單一步驟，還原就好 | 看截圖或 diff |
| `Medium` | 影響一個完整功能或全站共用的部分，但可以還原 | 照驗收重點操作，或看驗收證據 |
| `High` | 會寫入資料、改變計算結果，或改變之後所有 Agent 的做事方式；出錯不容易發現 | 讀驗收重點列出的關鍵檔案或措辭（最多 3 個） |
| `Critical` | 不可逆或攸關安全 | 逐行讀，必要時實際操作 |

**範圍**：固定用這 8 個詞。下表的常見等級只是起點，依實際改到的行為判斷，和常見等級不同時在 PR 寫一句理由。

| 範圍 | 包含 | 常見等級 |
|---|---|---|
| `文件` | `README`、`docs/`、程式碼註解 | `None` |
| `外觀` | CSS、文字、版面、不送出資料的前端互動 | 單一頁面 `Low`；全站共用的版面（`_Layout.cshtml`、全域的 `site.css`、共用 partial）`Medium` |
| `功能` | 頁面邏輯、讀取的查詢、不涉及權限的 API、View Component | `Medium`；只改一個查詢條件或排序 `Low` |
| `資料` | 寫入流程、虛擬 In 幣與成就、統計與排行、封鎖、後台的批次工具、migration 與資料回填、實體 In 幣與金流 | `High`；migration、回填、永久刪除資料（例如刪除帳號）、實體 In 幣與金流 `Critical` |
| `安全` | 登入與權限（`Areas/Identity`）、HTML 消毒、Data Protection 與秘密設定、安全性事件與監控的記錄條件 | 記錄條件 `High`；其他 `Critical`。在 Identity 頁面只改顯示的連結算 `Low - 外觀` |
| `部署` | `Program.cs` 的中介軟體與服務註冊、`appsettings`、`.github/workflows`、`infra/` 的 Bicep | `Critical`；只加新設定值且有預設值 `Medium` |
| `工具` | `Tools/`、測試 | `None`；會寫入資料庫的工具 `Low` |
| `Agent` | `AGENTS.md`、`CLAUDE.md`、`.agents/skills/`、`.claude/` 的 hooks 與設定 | 措辭與錯字 `Low`；調整流程細節 `Medium`；新增或改變必守的規則、改 hook 的阻擋條件 `High`；放寬安全相關的 hook 或權限 `Critical` |

  * **規模加級**：程式碼變更（算法同 code review 的 200 行門檻，同樣不算測試）超過 1,000 行，至少算 `Medium`。
  * **分區標示**：PR 有兩個以上的區塊時，每個區塊各寫一行 `<等級> - <範圍>`，整體等級取最高的，讓使用者只細看高等級的部分。只有一個區塊時只寫一行。判斷不了就選高一級。

### Skills

共用的 skill 放在 `.agents/skills/`（Antigravity 等 Agent 直接讀取）。Claude Code 透過本機 junction `.claude/skills` 讀取同一份；clone 後執行一次 `cd Tools/AgentSkills && dotnet run skills.cs` 建立。不支援 skills 的 Agent，請依下表直接讀對應的 `SKILL.md`。

| Skill | 什麼時候用 |
|---|---|
| `issue-to-pr` | 開始做 issue、建立分支、commit、開 PR |
| `ef-migration` | 新增或修改 Entity、schema、資料搬移 |
| `ui-change` | 修改畫面、CSS、深色模式、手機版、無障礙 |
| `vue-view-component` | 用 View Component＋Vue 做互動區塊 |
| `dependency-upgrade` | 升級 NuGet、LibMan 套件或修弱點 |
| `dev-tool` | 在 `Tools/` 新增開發工具 |
| `run-involver` | 啟動網站、用不同身分登入、在瀏覽器驗證 |
| `deploy-check` | 部署到正式環境前：上次部署之後的 migration、infra、設定值，以及要勾的部署選項 |

另外安裝在各 Agent 的使用者層級（不放進 repo）：

  * Modern Web Guidance（Google Chrome 團隊）：前端寫法查詢，規則見第 7 節「瀏覽器支援與 Modern Web Guidance」。
  * Microsoft Learn MCP（`https://learn.microsoft.com/api/mcp`）：查 .NET 10、ASP.NET Core、EF Core 的官方文件。比訓練資料新的 API 一律先查再寫。

本機需要的命令列工具：

  * GitHub CLI（`gh`）：issue、PR 與 GitHub API（`issue-to-pr` skill、`Tools/OpsReport`）。
  * Azure CLI（`az`）：查詢正式環境的 Azure 資源與設定（`deploy-check` skill、`Tools/DeployCheck`）。`docs/*.ps1` 用的是 Az PowerShell 模組（`Connect-AzAccount`），安裝方式見各腳本開頭。
  * Bicep CLI（`winget install -e --id Microsoft.Bicep`）：`infra/` 的 Azure 基礎設施宣告。Portal 改了設定要同步改 Bicep，並用 `infra/whatif.ps1` 確認沒有差異（見 `infra/README.md`）。

### 開發工具

工具都在 `Tools/`（用法見 `Tools/README.md`），skill 會在對應步驟提到：

  * 開發用測試帳號：`Tools/DevSeed`
  * 本機資料庫快照：`Tools/DbSnapshot`
  * migration 部署前檢查：`Tools/MigrationCheck`
  * 部署前檢查（上次部署之後的 migration、部署相關檔案、新設定在 Azure 有沒有設）：`Tools/DeployCheck`
  * 頁面路由與權限清單：`Tools/PageInventory`
  * C# 格式、命名、CancellationToken 與 XML 註解檢查：`Tools/FormatCheck`（CI 也會檢查 PR 改到的行）
  * 前端規範檢查：`Tools/FrontendLint`
  * 瀏覽器 UI 檢查：`Tools/UiAudit`
  * 只跑受影響的測試：`Tools/AffectedTests`
  * 開發維運報告：`Tools/OpsReport`（`.github/workflows/ops-*.yml` 每週執行，issue「開發維運排程報告」的內文是最新結果，有要處理的事才留言）
  * 推薦演算法模擬：`Tools/RecommendationSimulator`（在本機資料庫灌入模擬的作品與讀者行為，比較推薦權重、測試防灌設定）

Claude Code 另有專案 hooks（`.claude/settings.json`）：

  * 在 master 上 commit 或 push 到 master 會被擋下。
  * commit 的程式碼變更超過 200 行、暫存內容還沒有記錄 code review 時會被擋下（記錄方式見 `issue-to-pr` skill）。hook 只看行數，`High`／`Critical` 的 review 要 Agent 自己遵守。
  * 回合結束時，這個 session 所在 worktree 的 dev server 還在執行會提醒停掉。

dev server 一律用 `.claude/dev-server.mjs` 啟動（`preview_start` 的 `involver` 也是）：port 被占用時自動換一個，多個 worktree 可以同時跑，連哪個資料庫也由它決定（見 `run-involver` skill）。
