# Involver.tw 程式碼風格與開發指南

目標： 確保程式碼清晰、易讀、一致，提升團隊協作效率，並利於 AI 夥伴（如 Claude Code、Antigravity、Copilot）學習與遵循。Agent 的工作流程、skills 與開發工具見第 9 節。

## 1. 檔案與資料夾結構

  * 頁面檔案：每個頁面應由 `.cshtml` 和對應的 `.cshtml.cs` 檔案組成。
  * 頁面分組：依據功能或業務邏輯將頁面組織在 `Pages` 資料夾下的子資料夾中。
      * 範例：
        ```
        /Pages
        ├── Articles
        │   ├── Create.cshtml
        │   ├── Create.cshtml.cs
        │   ├── Index.cshtml
        │   └── Index.cshtml.cs
        └── Novels
             ├── Create.cshtml
             ├── Create.cshtml.cs
             ├── Index.cshtml
             └── Index.cshtml.cs
        ```
  * 帳號管理：相關頁面應放在 `Areas/Identity` 資料夾中。
  * 共用視圖：共用的頁面區塊（如導覽列、頁尾）應放置在 `Pages/Shared` 資料夾中。
  * 共用元件：共用的視圖元件 View Components 應放置在 `Views/Shared` 資料夾中。
  * 模型 (Models)：
      * 強型別模型：應放在 `Models` 資料夾中，與頁面模型 `PageModel` 區分開來。
      * ViewModels：可以建立一個 `Models/ViewModels` 資料夾，專門存放為特定 View 所設計的資料模型。這有助於區分資料庫實體模型和純粹為 UI 顯示服務的模型。

## 2. C# 程式碼風格 (後端邏輯)

  * 核心原則：資料處理優先在 C# 完成。盡量將所有資料的查詢、篩選、排序、計算等邏輯放在 PageModel 中處理。避免在 Razor 或 JavaScript 中執行複雜的業務邏輯。

  * 命名：

      * 類別名稱 (PageModel, Model)：使用 `PascalCase`，例如 `ArticleModel`。
      * 方法名稱：使用 `PascalCase`，例如 `OnGetAsync`。
      * 私有變數：使用 `_` 開頭的 `camelCase`，例如 `_context`。
      * 公有屬性：使用 `PascalCase`，例如 `public Article Article { get; set; }`。

  * 方法：

      * `OnGet` 或 `OnPost` 方法應保持精簡，主要用於處理資料獲取、綁定和重導向。
      * 所有非同步方法都應該以 `Async` 結尾。

  * 屬性：

      * 使用 `[BindProperty]` 屬性來綁定表單提交的資料。
      * 使用 `[TempData]` 來在不同請求間傳遞臨時資料。
      * 應避免使用 `ViewData` 和 `ViewBag`，優先使用強型別模型。

  * 註解：確保所有新的函式、類別、方法以及 Model 參數都有清楚的 XML 註解。

## 3. Razor 標記 (在 `.cshtml` 檔案中)

  * 頁面模型：每個頁面的頂部應定義強型別模型：`@model involver.Pages.Articles.IndexModel`。
  * 程式碼區塊：使用 `@` 符號來標記程式碼。盡量保持 Razor 檔案的簡潔，避免複雜的 C# 邏輯。
  * HTML 渲染：要使用 `@Html.AntiXssRaw`。
  * 標籤協助器 (Tag Helpers)：優先使用標籤協助器來替代傳統的 HTML 輔助方法，以增加程式碼的可讀性。
      * 範例：
        ```html
        <form method="post">
            <input asp-for="Article.Title" />
            <span asp-validation-for="Article.Title"></span>
            <button type="submit">送出</button>
        </form>
        ```
  * 部分視圖 (Partial Views)：對於重複出現的 UI 元件（如小說卡片、作者簡介區塊），應建立成部分視圖來提高重用性。
  * 視圖元件 (View Components)：對於需要後端邏輯處理的、可重複使用的 UI 元件（例如，需要從資料庫取得資料的側邊欄、使用者選單、留言），應優先使用 View Component。這有助於將 UI 元件的邏輯與頁面本身分離，提高模組化與可測試性。

## 4. 資料存取

  * 非同步操作：一律使用 `async/await` 搭配 `CancellationToken`。
  * EF Core 查詢：
      * 對於唯讀操作，使用 `AsNoTracking()` 以提升效能。
      * 查詢語句應分行對齊，提升可讀性。
      * 範例：
        ```csharp
        var items = await _context.Posts
            .Where(p => p.IsPublished)
            .OrderByDescending(p => p.CreatedAt)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        ```
  * 開發模式：使用 Code First 的方式進行開發。

## 5. API 設計

  * RESTful 風格：API 端點應遵循 RESTful 設計原則，使用 `GET`, `POST`, `PUT`, `DELETE` 等 HTTP 方法來對應資源的操作。
  * 長內容 String 應該用 `CustomHtmlSanitizer.SanitizeHtml` 消毒。
  * 路由前綴：所有 API Controller 路由應以 `/api` 作為統一前綴，以區分前端頁面路由。
  * 版本控制：在路由中加入版本號，例如 `/api/v1/...`，方便未來 API 的升級與管理。
  * 資源命名：使用複數名詞來表示資源集合，例如 `/api/v1/articles`, `/api/v1/users`。
  * HTTP 方法對應：
    * GET `/api/v1/articles`：獲取所有文章。
    * GET `/api/v1/articles/{id}`：獲取單篇文章。
    * POST `/api/v1/articles`：新增文章。
    * PUT `/api/v1/articles/{id}`：更新文章。
    * DELETE `/api/v1/articles/{id}`：刪除文章。

## 6. 單元測試

1.  測試類別命名：
    * 格式：`[待測類別名稱]Tests`
    * 範例：`StringExtensions` 的測試類別應命名為 `StringExtensionsTests`。

2.  測試方法命名：
    * 格式：`[測試方法名稱]_[情境]_[預期結果]`
    * 範例：
        * 測試 `DiceHelper` 的 `Roll` 方法在有效輸入下的成功情境：`Roll_WithValidInput_ReturnsSuccess`
        * 測試 `TimePeriodHelper` 的 `GetTimePeriod` 方法在輸入為 null 時的例外情境：`GetTimePeriod_WhenTimeIsNull_ThrowsArgumentNullException`

3.  Mock Data 放置位置：
    * 在 `InvolverTest` 專案下建立一個名為 `TestData` 的資料夾。
    * 在此資料夾中，根據不同的測試類別，再建立對應的子資料夾，用於存放相關的 mock data 檔案。
    * 範例：`InvolverTest/TestData/DiceHelperTests/valid-dice-rolls.json`

-----

## 7. 前端開發規範

  * UI/UX 設計：
      * 一律參考 [Material Design 3](https://m3.material.io/)：元件的用途與行為（Tabs、Chips、Cards、Lists、Buttons、Dialogs、Snackbar）、狀態層（滑鼠移過約 8%、焦點與按下約 12%）、以 4/8 px 為單位的間距、字級層級、空狀態（圖示＋一句說明＋下一步按鈕）。
      * 只借用設計原則，不引入 Material 元件庫（Material Web、MUI、Materialize 等）。實作沿用 Bootstrap 5.3 與 `site.css` 的主題變數，不要寫死顏色。新樣式優先用 M3 色彩角色 `--md-*`（底色與 `--md-on-*` 前景色成對使用，例如 `--md-primary`／`--md-on-primary`、`--md-surface-container`／`--md-on-surface`；實心按鈕、選中狀態等填滿的主色用 `--md-primary-fill`／`--md-on-primary-fill`）；舊變數（`--primary-accent`、`--card-bg-color`、`--border-color`、`--text-color` 等）是這些角色的別名，可以沿用。Bootstrap 的 `--bs-*` 已對應到 M3 角色（info 對應 tertiary、danger 對應 error），所有角色與對比可在 `/Theme` 頁檢查。
      * 先找現有的共用元件再新增：分頁標籤 `_FeedTabsPartial`、篩選 chip `.category-chip`（`_CategoryPickerPartial`）、作品卡片 `_ContentCardPartial`、空狀態 `.feed-empty`。
      * 選中、滑鼠移過等狀態用平面的角色色加狀態層，不用漸層（漸層上的文字對比無法保證）。品牌漸層 `--brand-gradient` 只用在頂部導覽列（`.navbar-themed`）與首頁的 `.home-cta`。
      * `site.css` 會給 `.container` 裡的 `<nav>` 加上圓角，新的 `<nav>` 元件不要圓角時要自行覆寫。
      * 無障礙：鍵盤焦點要看得見（`:focus-visible`）、觸控目標至少 40～48 px 高、只有圖示的按鈕要有 `aria-label`、顏色對比在淺色與深色模式都要足夠。
      * 每次修改 UI 都要在瀏覽器確認淺色、深色模式，以及手機寬度（375 px）沒有水平捲動。

  * 瀏覽器支援與 Modern Web Guidance：
      * **Browser Support:** This project's Baseline target is **Baseline Widely available**. 比這個新的功能要依 guide 提供 fallback；fallback 只寫輕量的自訂程式（約 20 行以內），不引入 npm 套件或 polyfill 套件。
      * 寫 HTML、CSS、前端 JS（dialog、popover、表單驗證、版面、動畫、效能、無障礙）前，先用 `modern-web-guidance` skill 查詢做法。
      * 與 Bootstrap 的取捨：Bootstrap 已有的元件（modal、dropdown、tooltip、collapse、offcanvas、表單樣式）沿用 Bootstrap，維持全站一致；Bootstrap 沒有的功能才採用原生 API 或 CSS。
      * 原生功能必須同時支援 `site.css` 的主題變數與 `[data-bs-theme="dark"]`。

  * CSS：
  
      * 使用 BEM (Block, Element, Modifier) 等命名規範來組織 CSS 類別。
      * 盡量使用 CSS 類別而非 ID 來選擇元素，以利於樣式覆寫與重用。
      * 屬性排序：為了提升可讀性，將每個區塊內的 CSS 屬性依照字母順序排列。
      * 結構：
          1.  根變數 (Root Variables)：定義了淺色與深色模式下的主題色彩。
          2.  基礎與全域樣式 (Base & Global Styles)：設定 `html`、`body` 的基本樣式。
          3.  佈局 (Layout)：包含頁尾、背景圖片等區塊。
          4.  導覽列 (Navbar)：所有與 Navbar 相關的樣式。
          5.  卡片 (Cards)：卡片的背景、圖片與互動效果。
          6.  按鈕 (Buttons)：主要按鈕、社群媒體按鈕及連結按鈕的樣式。
          7.  元件 (Components)：對 Bootstrap 元件的樣式覆寫，如分頁、下拉選單、提示等。
          8.  自訂功能樣式 (Custom Feature Styles)：針對特定功能的樣式，如留言區、擲骰、標籤雲等。
          9.  通用類別 (Utility Classes)：功能性的輔助類別，如邊框、陰影、漸層背景等。
          10. 動畫 (Animations)：Keyframes 動畫定義。

  * JavaScript (通用規範)：

      * 語法：
          * 使用 ES6+ 語法 (`let`, `const`, `class`, `arrow function`, `async/await`)。
          * 優先使用 `const`，除非變數需要被重新賦值才用 `let`。嚴禁使用 `var`。
          * 優先使用箭頭函式 `=>`，特別是在回呼函數中。
          * 使用模板字面量 (`` ` ``) 進行字串拼接。
          * 使用嚴格相等運算子 `===` / `!==`。
      * 格式：
          * 使用 2 個空格 進行縮排，不使用 Tab。
          * 每行陳述式結尾必須使用分號 `;`。
          * 字串一律使用單引號 `'`。
      * 命名：
          * 變數與函式：使用 `camelCase` (例如: `novelCount`)。
          * 類別與建構函式：使用 `PascalCase` (例如: `NovelService`)。
          * 常數：使用 `UPPER_SNAKE_CASE` (例如: `MAX_LIMIT`)。
      * 註解：
          * 公開的函數和類別需使用 JSDoc 格式註解，說明其用途、參數 (`@param`) 和返回值 (`@returns`)。
            ```javascript
            /**
             * 根據小說ID取得小說詳細資訊
             * @param {string} novelId - 小說的唯一ID
             * @returns {Promise<Object>} 包含小說標題和內容的物件
             */
            async function fetchNovelDetailsAsync(novelId) {
              // ...
            }
            ```
      * 模組化：
          * 一律使用 ES module (`import`/`export`)。
      * 位置：
          * 頁面專屬的 JavaScript 應放在頁面底部，以避免阻擋頁面渲染。
		  * 功能共用的 JavaScript 應寫在 `wwwroot\js\site.js` 裡。

  * JS Function 命名：
    *  非同步函式：所有非同步函式，特別是與 API 互動的函式，應以 `async` 關鍵字開頭，並在結尾加上 `Async` 後綴，以清楚表明其非同步特性。
        * 範例：`async function getUserProfileAsync(userId) { ... }`

    *  API 呼叫函式：
        * GET：以 `get` 開頭，例如 `getUserProfile`。
        * POST：以 `create` 或 `add` 開頭，例如 `createNewArticle`。
        * PUT/PATCH：以 `update` 開頭，例如 `updateUserProfile`。
        * DELETE：以 `delete` 或 `remove` 開頭，例如 `deleteComment`。

  * Vue.js 開發規範 (Options API)
    * 模組化語法：
        * 一律使用 `import { createApp } from 'vue'` 開頭。
        * 禁止依賴全域變數 (如 `window.Vue`)。
    * 初始化與掛載：
        * 每個 View Component 對應一個獨立的 Vue App 實體。
        * 在 JS 檔末尾執行 `app.mount('#component-id')`。
    * 資料傳遞 (C# -> Vue)：
        * 推薦方式：使用 HTML `data-*` 屬性 (Dataset) 傳遞初始化設定與簡單資料。
        * 讀取時機：在 Vue 的 `mounted()` 生命週期中，透過 `document.getElementById(...).dataset` 讀取並轉型。
    * Razor 語法衝突處理：
        * Vue 的事件綁定 `@click` 在 Razor 檔案中必須寫成 `@@click` 以進行跳脫。
        * Vue 的動態參數 `:id` 或 `v-bind:id` 可直接使用，不會衝突。
    * 程式碼風格與順序 (Options API)
    為保持一致性，Vue 實體內的屬性順序如下：
        1. `data()`: 必須是函式，回傳元件狀態。
        2. `watch`: 監聽資料變動。
        3. `computed`: 計算屬性。
        4. `mounted()`: 執行 DOM 相關初始化 (讀取 dataset、綁定編輯器等)。
        5. `methods`: 業務邏輯函式。
            * API 呼叫方法建議使用 `Async` 結尾 (如 `getCommentsAsync`)。
            * 複雜邏輯應加上 JSDoc 註解。
  * Vue.js + View Components + Import Maps
    * Razor Pages 作為主要架構，在互動性較高的區塊（如留言板、即時更新區）使用 Vue.js 進行增強。使用 Import Maps 技術直接在瀏覽器中載入 ES Modules，無需額外的前端打包工具 (Webpack/Vite)。
    * 檔案結構：採用 View Components 封裝 UI 與邏輯，將 C# 後端邏輯、HTML 結構與 Vue 前端互動邏輯分離。
  	    * 後端邏輯 (C# ViewComponent)
            * 位置：`ViewComponents/` 或 `Views/Shared/Components/{ComponentName}/`
            * 職責：處理資料庫查詢、權限驗證，並建立 ViewModel。
            * 範例：`CommentSectionViewComponent.cs`
        * 視圖樣板 (Razor View)
            * 位置：`Views/Shared/Components/{ComponentName}/Default.cshtml`
            * 職責：
                1. 定義 Vue 的掛載點 (Mount Point) 與 HTML 結構。
                2. 利用 Razor 語法 (`@Model`) 將後端資料轉換為 `data-*` 屬性 (Dataset)。
                3. 引用對應的 JS 模組 (`<script type="module" src="...">`)。
        * 前端邏輯 (Vue ES Module)
            * 位置：`wwwroot/js/components/{component-name}.js` (或依功能分類)
            * 職責：定義 Vue 實體、處理使用者互動、呼叫 API。
            * 範例：`comments.js`

## 8. 相容性與相依性

  * .NET 版本：以 .Net 10 規格撰寫 C# 程式碼。
  * Bootstrap 版本：v5.3.9。
  * 外部相依性：除非絕對必要，否則避免引入新的外部相依性。若有需要，必須在團隊中提出討論並說明原因。

## 9. Agent 工作流程

這一節適用於所有 AI Agent（Claude Code、Antigravity、Copilot 等）。

### 一定要遵守的規則

  * **master 只能透過 PR 修改**：commit 前確認目前分支（`git rev-parse --abbrev-ref HEAD`）；在 master 上要先建立 `feature/`、`fix/`、`debug/`、`refactor/` 分支。
  * **commit 前要先取得使用者同意**：告訴使用者分支、檔案與 commit 訊息，等確認後才 commit。
  * **程式碼變更超過 200 行，或風險等級有 `High`／`Critical` 的區塊，commit 前先 code review**：行數只算 `.cs`、`.cshtml`、`.js`、`.css` 的新增＋刪除；風險等級在 commit 前就要判斷（見下一節），只改文字（`.md`）的 `Agent`、`文件` 區塊不必 review。算法、review 等級與方式見 `issue-to-pr` skill。
  * **開完 PR 只回報連結**：CI 跑得慢，不要第一時間查詢或回報 CI 狀態。
  * **用繁體中文回覆**；程式碼識別名稱維持原樣。
  * **驗證完要釋放資源**：停掉 dev server、關閉瀏覽器分頁、執行 `dotnet build-server shutdown`。不認得的 `dotnet`／`VBCSCompiler` 行程可能是使用者 IDE 的，不要擅自結束。
  * **手寫 migration SQL 一律包 `EXEC(N'...')`**，部署前跑 `Tools/MigrationCheck`（原因見 `ef-migration` skill）。
  * **實體 In 幣（綠界儲值）尚未上線**：`ECPay:Enabled` 預設必須維持 `false`，金流程式不要當成已上線的功能。
  * 會寫入資料的工具與測試只能連本機資料庫。
  * **worktree 要改 schema 或大量改資料時，用自己的資料庫副本**：本機的 `Involver` 是所有 session 共用的。用 `Tools/DbSnapshot` 還原成 `Involver_<編號>`，名稱寫進 worktree 的 `.claude/dev-database.local`，dev server 就會連過去；不要改 `.claude/launch.json`。開完 PR 後刪掉副本與快照（步驟見 `run-involver` skill）。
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

  * **規模加級**：程式碼變更（算法同 code review 的 200 行門檻）超過 1,000 行，至少算 `Medium`。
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

Claude Code 另有專案 hooks（`.claude/settings.json`）：在 master 上 commit 或 push 到 master 會被擋下；commit 的程式碼變更超過 200 行時，要先 code review 並執行 `node .claude/hooks/guard-git.mjs --mark-reviewed` 記錄，暫存內容與記錄相符才放行，否則擋下（不會跳確認視窗，使用者在對話裡同意即可；hook 只看行數，`High`／`Critical` 的 review 要 Agent 自己遵守）；回合結束時若這個 session 所在 worktree 的 dev server 還在執行，會提醒停掉。dev server 一律用 `.claude/dev-server.mjs` 啟動（`preview_start` 的 `involver` 也是），port 被占用時自動換一個，多個 worktree 可以同時跑；連哪個資料庫也由它決定（預設 `Involver`，worktree 的 `.claude/dev-database.local` 可以指定副本）。
