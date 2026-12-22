---
name: issue-to-pr
description: Involver 從 GitHub issue 到 Pull Request 的完整流程：開始做一個 issue、建立分支、commit、開 PR、寫 PR 說明時使用。涵蓋分支命名、master 保護、commit 前取得同意、測試與檢查工具、風險等級的判斷標準、code review 條件（超過 200 行或風險 High／Critical）、commit 前比對 issue 內文與留言有沒有變動、修改 PR 前讀 review 留言、PR 模板（摘要／風險等級／驗收重點／變更／假設／驗收證據、Closes #N），以及開完 PR 不查 CI、CI 失敗時怎麼修。Use when starting work on an issue, committing, pushing, or opening/describing a PR.
---

# Issue → PR

## 1. 開始之前

- 讀 issue 的完整內容與討論：
  ```
  gh issue view <編號> --json title,body,state,labels,comments,updatedAt
  ```
  用 `--json`，因為 `--comments` 在非互動的環境可能沒有輸出。做的過程中內文和留言可能被修改或新增，所以同時記下修改時間，commit 前用它判斷有沒有變（見第 4 節「issue 與 PR 的留言」）：
  ```
  gh api "repos/{owner}/{repo}/issues/<編號>" --jq '.updated_at'
  gh api "repos/{owner}/{repo}/issues/<編號>/comments" --paginate --jq '.[] | [.id, .updated_at] | @tsv'
  ```
  第一行是 issue 最後變動的時間（內文、留言、標籤等任何變動都會更新），第二行是每則留言的 ID 與修改時間（`{owner}/{repo}` 照寫，`gh` 會自己代入；jq 運算式不要用雙引號，PowerShell 會拆掉）。
- 檢查 issue 是否相依其他 issue（內文提到的 `#編號`，例如「接在 #237 的創作者中心上」）。每一個都要實際查，不要從資料夾結構猜：
  ```
  gh issue view <相依編號> --json state,title
  git log origin/master --oneline --grep "#<相依編號>"
  ```
  - 已關閉而且 master 找得到對應的 commit：可以做，並找出那個功能實際放在哪裡（例如創作者中心在 `Involver/Pages/Creator`），計畫要接在既有的程式上。
  - 還沒合併：先告訴使用者，不要自己先做一份骨架，之後合併會衝突。
- 範圍不清楚，或 issue 裡有多個階段時，先和使用者確認這次要做哪些。
- 讀完 issue 內文與留言、建立分支之前，依第 4 節「風險等級」預估等級，再照 AGENTS.md 第 9 節處理：`None`／`Low` 直接做；`Medium` 以上列出「目標／做法／假設」等使用者確認，issue 裡已經有使用者寫好或確認過的三段就不用再問。

## 2. 分支

master 有分支保護，**只能透過 PR 修改**。從最新的 master 開分支：

```
git fetch origin
git switch -c <前綴>/<簡短英文描述> origin/master
```

| 前綴 | 用途 |
|---|---|
| `feature/` | 新功能 |
| `fix/` | 修 bug |
| `debug/` | 調查或除錯 |
| `refactor/` | 重構 |

## 3. 實作中

- 寫新的函式、解析器或工具類別前，先看 AGENTS.md 第 8 節「先用現有的套件與 Helper」的對照表，表上沒有的再搜尋 `Helpers/`、`Services/`、`Extensions/`、`wwwroot/js/`。沿用了哪些要寫進 PR 的「變更」。要從文字解析回結構的（Markdown、HTML、JSON、CSV）不用 regex 或逐行比對手寫。
- 依工作內容使用其他 skill：
  - schema 變更：`ef-migration`
  - 畫面：`ui-change`
  - 互動元件：`vue-view-component`
  - 套件：`dependency-upgrade`
  - 開發工具：`dev-tool`
  - 啟動驗證：`run-involver`
- 快速跑受影響的測試：
  ```
  cd Tools/AffectedTests
  dotnet run affected.cs -- --run
  ```
- 金流相關：實體 In 幣（綠界儲值）尚未上線，`ECPay:Enabled` 預設必須維持 `false`。

## 4. Commit 前的檢查

```
dotnet build
dotnet test
cd Tools/FormatCheck && dotnet run fmtcheck.cs     # 改到的 C# 行：空白格式、命名、CancellationToken、XML 註解
cd Tools/FrontendLint && dotnet run felint.cs      # 改到的 CSS / JS 行
```

有 migration 時，再跑 `Tools/MigrationCheck`（見 `ef-migration`）。

只改文件（`.md`）時不需要 build 和 test，說明略過的原因即可。

### 在自己的 server 上截圖驗證

只要變更能在瀏覽器看到（頁面、CSS、View Component、後台、會改變頁面內容的 API 與查詢），commit 前都要：

1. 在**自己的分支或 worktree** 啟動 dev server（見 `run-involver`；port 會自動換，不要借用其他 session 的 server，那邊跑的不是你的程式碼）。
2. 用需要的身分打開改到的頁面並截圖。畫面變更依 `ui-change` 第 4 節的表決定要看淺色、深色、375 px 的哪幾種；後台或資料類的變更，截出畫面上的數字並與預期的值對照。
3. 這些截圖就是 PR「驗收證據」的依據：逐張寫出頁面、身分、模式、寬度與實際看到的結果。截圖沒辦法用 `gh` 附到 PR，要在對話中給使用者看。

改動在瀏覽器看不到時（只改 `Tools/`、測試、文件），可以不截圖，但要在「驗收證據」說明原因。

### issue 與 PR 的留言

做的過程中，使用者或其他人可能修改 issue 的內文、修改或新增留言。**詢問使用者是否 commit 前**，重跑第 1 節的兩行 `gh api`，和開始時記下的修改時間比對：

- **完全相同**：issue 沒有變，不必重讀，在詢問 commit 時寫一句「issue 內文與留言沒有變動」。
- **留言清單有不同**（某則留言的時間變了、多了或少了留言）：重讀留言，`gh issue view <編號> --json comments`。不要只看留言數量：留言可能是被編輯，而不是新增。
- **只有 issue 的時間變了**：可能是內文被修改，也可能只是加了標籤。重讀內文確認，`gh issue view <編號> --json body`。

**開 PR 前**：和 commit 在同一個回合連著做（例如使用者說「commit + push + 開 PR」）就不必再查；隔了一個回合以上才開 PR，再比對一次。

內容有變時：

- 只是補充、和目前做法一致：照做，並在詢問 commit 時說明看到了什麼。
- 有新的需求、範圍改變，或和目前做法衝突：先告訴使用者有哪些變動、打算怎麼處理，等確認後再 commit 或開 PR。

PR 開了之後，使用者要你回頭修改這個 PR（或你回到這個 PR 繼續做）時，先讀 PR 上的留言與 review，包括行內留言：

```
gh pr view <PR 編號> --json comments,reviews,updatedAt
gh api repos/{owner}/{repo}/pulls/<PR 編號>/comments
```

逐則處理或回覆，沒處理的要在回報裡說明原因。這不是要你開完 PR 就去查，「開完 PR 只回報連結」的規則不變。

### 風險等級

人工驗收是產出速度的瓶頸，所以依風險決定使用者要花多少注意力。實作前先預估，決定要不要等使用者確認才動手（見 AGENTS.md 第 9 節）；commit 前依實際的變更再判斷一次，因為它決定要不要 code review，也是之後 PR 要寫的等級。寫成 `<等級> - <範圍>`，例如 `Low - 外觀`、`High - Agent`、`Critical - 資料`：等級說要花多少注意力，範圍說改到什麼，兩者各自判斷。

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

- **規模加級**：程式碼變更（算法同下一節的 200 行門檻，不算測試）超過 1,000 行，至少算 `Medium`。
- **分區標示**：有兩個以上的區塊時，每個區塊各自判斷，整體等級取最高的，讓使用者只細看高等級的部分。
- 判斷不了就選高一級。commit 之後內容又改了，就重新判斷。

### Code review：超過 200 行或風險 High／Critical

符合下面任一條件，commit 前就先做一次 code review。變更越大、出錯的代價越高，越值得在 commit 前多看一次：commit 之後才發現要多一輪 PR 修改，而 High／Critical 的錯不容易被發現。

1. 先把要 commit 的檔案 `git add`，再算行數。只算程式碼，不算測試（`InvolverTest/`）、migration 的 Designer 與 snapshot、`wwwroot/lib`、文件：
   ```
   git diff --cached --numstat -- ':(top,glob)**/*.cs' ':(top,glob)**/*.cshtml' ':(top,glob)**/*.js' ':(top,glob)**/*.css' ':(top,exclude)InvolverTest' ':(top,exclude,glob)**/Migrations/*.Designer.cs' ':(top,exclude,glob)**/*ModelSnapshot.cs' ':(top,exclude)Involver/wwwroot/lib'
   ```
   `top` 讓路徑一律從儲存庫根目錄算，在子目錄執行結果也一樣。把每一行前兩欄（新增、刪除）加總。測試不算，是因為測試寫得越多越容易超過門檻，等於鼓勵少寫測試；`Tools/` 的程式照算。
2. 依上一節判斷風險等級。
3. 符合任一條件就 review：
   - 程式碼變更超過 200 行。
   - 有任何區塊是 `High` 或 `Critical`。例外：只改文字（`.md`）的 `Agent`、`文件` 區塊不必 review，`/code-review` 看不出措辭的問題，改在 PR 的驗收重點列出要讀的措辭。改到 hook 的程式（`.claude/hooks/*.mjs`）照樣要 review。

   review 的方式：
   - Claude Code：有 `Critical` 區塊時執行 `/code-review high`，其他情況執行 `/code-review medium`。一律寫出等級，因為不寫等級會沿用上次用過的等級。
   - 其他 Agent：用自己的 review 功能；沒有的話，逐檔重讀 `git diff --cached`，檢查正確性、遺漏的情況、權限檢查，以及是否符合 AGENTS.md（包括新寫的函式或解析是不是已經有現成的套件或 Helper）。有 `Critical` 區塊時逐行讀，特別看權限、資料寫入與不可逆的操作。
4. 修掉確定是問題的項目，重跑上面的檢查。沒有修的項目，在詢問使用者是否 commit 時一併列出原因。
5. 修正都 `git add` 之後，記錄 review（Claude Code 的 hook 會用到，其他 Agent 也可以執行）：
   ```
   node .claude/hooks/guard-git.mjs --mark-reviewed
   ```
   它記下目前暫存內容的 tree hash。之後再改程式碼並 `git add`，就要重新確認、重新記錄。hook 只檢查行數：沒超過 200 行的 High／Critical 變更不會被擋，要靠你自己遵守第 3 步。
6. 詢問 commit 時，告訴使用者變更行數、風險等級與 review 的結果。兩個條件都不符合就寫「未達 code review 門檻（N 行，<等級>）」。

## 5. Commit

- **commit 前要先取得使用者同意**：告訴使用者分支、要 commit 的檔案與 commit 訊息，以及第 4 節的變更行數、風險等級、review 結果與 issue 留言的比對結果，等使用者確認。
  - 實作前沒有等使用者確認的 `None`／`Low` 變更，這時列出「目標／做法／假設」，這是使用者第一次檢查方向的機會。
  - 一律在對話中詢問。使用者已經明確說可以 commit（例如「commit + push」）就不用再問一次。
  - 在 Claude Code 裡，`.claude/hooks/guard-git.mjs` 不會再跳確認視窗：使用者在對話裡同意就直接 commit。程式碼變更超過 200 行時，暫存內容要和 `--mark-reviewed` 記錄的相符才放行，否則 commit 會被擋下並說明原因。
  - hook 是在整行指令執行前判斷，所以 `git add`、`--mark-reviewed` 和 `git commit` 要分成不同的指令執行，不要用 `&&` 串在同一行。超過 200 行時也不要用 `git commit -a`。
- 先確認目前不在 master（`git rev-parse --abbrev-ref HEAD`）。
- commit 訊息用繁體中文，第一行一句話說明做了什麼，例如「修正造訪他人頁面時替別人跳成就」。需要時在空一行後補充細節。
- 依各 Agent 的規定附上 Co-Authored-By 署名。

## 6. 開 PR

```
git push -u origin <分支>
gh pr create --base master --title "<標題>" --body-file <暫存檔>
```

- **標題**：繁體中文。對應 issue 時寫成「Issue #<編號>：<內容>」。
- **內文模板**：

```markdown
Closes #<編號>

## 摘要

<一段話：為什麼改、改了什麼>

## 風險等級

<等級> - <範圍>：<一句話說明理由，例如「Critical - 資料：新增 migration 並回填既有資料」>

- <等級> - <範圍>：<區塊>（<關鍵檔案>）
- <等級> - <範圍>：<區塊>

## 驗收重點

- <請使用者看的地方，最多 3 點：哪個頁面、哪個操作、哪段程式碼>

## 變更

- **<區塊>**：<具體變更，提到重要的檔案或類別>
- **沿用的套件與 Helper**：<例如「Markdig 解析匯入的 Markdown」「`CsvHelper.Escape`」；新寫了解析器或通用的工具函式時，寫出為什麼現有的不適用；沒有新寫這類程式就省略這一行>

## 假設

- <需求沒寫明、由 Agent 自己判斷的地方，包含範圍外不做的事>

## 驗收證據

- 建置成功
- `dotnet test`：<通過數>
- 檢查工具：<FormatCheck／FrontendLint／MigrationCheck 的結果>
- 瀏覽器（自己的 server 上截圖）：<頁面 × 身分 × 看過的情況（淺色／深色／375 px），各自看到什麼；UiAudit 的結果>
- Code review：<超過 200 行或有 High／Critical 區塊時，寫觸發的條件、review 的等級與結果，沒修的項目與原因；否則寫「未達門檻（N 行，<等級>）」>
- 未驗證：<沒有驗證到的部分，誠實列出；不要寫「無」來帶過>

## 部署注意

<有 migration 時寫「部署時勾選 run_migration」；有新設定值時寫出設定名稱與預設值>
```

- **風險等級**：沿用第 4 節 commit 前判斷的等級。寫 PR 時才發現應該更高，而且升到 `High`／`Critical`，要先補做 code review 再開 PR。
  - 有兩個以上的區塊時，第一行寫整體（取最高的等級），下面每個區塊各一行；只有一個區塊時只寫第一行。例如第一行寫 `Critical - 資料：新增 migration 並回填既有資料`，下面列 `Critical - 資料：migration 與回填 SQL（Migrations/…_Flywheel.cs）`、`High - 功能：章節建立與投票結束的寫入流程`、`Medium - 功能：後台指標頁`。
  - 和範圍表上的常見等級不同時，理由要寫出為什麼，例如在 `Areas/Identity` 只改顯示的連結，要寫出沒碰到登入或權限。
  - 範圍是 `Agent` 時，理由要寫出 Agent 之後會有什麼不同的做法，例如「改 `infra/` 的 PR 會標成 `Critical - 部署`」。
- **驗收重點**：替使用者先想好要看哪裡，依等級給不同的內容：
  - `Critical`：列出要逐行讀的檔案，以及需要實際操作的步驟。
  - `High`：列出最多 3 個關鍵檔案或要讀的措辭，說明每個要確認什麼（例如「發幣的金額與次數」）。
  - `Medium`：寫出要點開的頁面與操作，讓使用者看證據就能判斷。
  - `Low`：指出要看哪幾張截圖或哪段 diff。
  - `None`：可以省略這一節。
- **假設**：實作前沒有等使用者確認的 `None`／`Low` 變更一定要寫，沒有就寫「無」；使用者已經確認過的可以省略這一節。「目標」與「做法」寫在「摘要」與「變更」，不必另外重複。
- **驗收證據**：寫實際跑過、看到的結果，不是預期的結果。證據要具體到使用者不必自己重現，例如「`/Novels/Create` 深色模式送出後顯示成功訊息，375 px 沒有水平捲動」，而不是「UI 正常」。
- 依各 Agent 的規定附上署名（例如「🤖 Generated with ...」）。

## 7. 開完 PR

- **只回報 PR 連結**。CI 跑得慢，開完 PR 時不要查 CI 狀態、不要輪詢，也不要在回覆裡提 CI 還沒跑完。只說「還沒跑完」卻沒有人等結果，對使用者沒有用。
- **Claude 桌面版：開啟 Auto-fix，讓 app 等 CI**。開完 PR 後：
  1. 用 `mcp__ccd_pr__get_status` 確認這個 PR 已經綁定到 session；沒有就用 `mcp__ccd_pr__bind_pr` 綁定。只看有沒有綁定，不要讀或回報它回傳的 CI 欄位。
  2. 用 `mcp__ccd_pr__set_monitor` 開啟這個 PR 的 `auto_fix`。這一條規則就是使用者的指示，不必每次再問；app 自己跳出的同意視窗由使用者決定。
  3. 回報 PR 連結時加一句「已開啟 Auto-fix」。開不成（例如 PR 不是使用者的帳號開的）就寫一句沒有開成和原因，不要改用輪詢。
- **CI 失敗時怎麼修**（Claude 桌面版被 `<ci-monitor-event>` 叫醒，或其他 Agent 在使用者說 CI 失敗時）：
  1. 找出失敗的檢查並讀記錄：
     ```
     gh pr checks <PR 編號>
     gh run view <run id> --log-failed
     ```
  2. 先判斷是不是這個 PR 造成的。master 本來就失敗、或重跑就會過的不穩定測試，不要硬改程式，回報使用者。
  3. 是這個 PR 造成的就修掉，並在本機跑對應的檢查（`dotnet test`、`Tools/FormatCheck` 等）確認。
  4. 告訴使用者失敗的原因與修法，依第 5 節取得同意後 commit 並 push。修完不要等 CI 重跑，下一次失敗 app 會再叫醒。
- 沒有監看功能的 Agent 不要自己排程或輪詢 CI，等使用者說 CI 失敗再照上面的步驟處理。
- 不要自己合併 PR，也不要開啟自動合併，除非使用者要求。
