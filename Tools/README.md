# Tools

開發用的工具，不屬於任何專案、不會部署。每個工具放在自己的資料夾，用 .NET 10 的單檔程式（`dotnet run xxx.cs`）執行，不需要另外建專案。用法都寫在各檔案的開頭；除非另外註明，請在工具自己的資料夾執行。

| 資料夾 | 用途 | 常用指令 |
|---|---|---|
| `AgentSkills` | 建立 `.claude/skills` → `.agents/skills` 的本機 junction，並檢查所有 skill 的格式與內文提到的檔案 | `dotnet run skills.cs` |
| `DevSeed` | 開發用測試帳號（讀者、作者、特約作家、被封鎖、總管理員、管理者、新會員）與少量作品，搭配登入頁的「以使用者 ID 登入」。另外建立一批被封鎖、已刪除、還沒發布的內容（帶有 `VIS-` 代碼），給 `AuthzProbe` 檢查可見性 | `dotnet run devseed.cs -- seed` |
| `DbSnapshot` | 本機 Involver 資料庫的備份與還原（還原成另一個資料庫或覆蓋原本的）、刪除還原出來的資料庫與快照；worktree 的資料庫副本也用它建立 | `dotnet run dbsnap.cs -- backup <名稱>` |
| `DeployCheck` | 部署前檢查：比較上次部署（網站、排程、migration 各自找）與 origin/master，列出要勾的部署選項、新的 migration、部署相關檔案的變更，以及新增的設定 key 在 Azure 上有沒有設定（只看名稱）。`deploy-check` skill 會用到 | `dotnet run deploycheck.cs` |
| `MigrationCheck` | 部署前模擬 deploy.yml 的 idempotent script：靜態檢查 EXEC 包裝，並在測試資料庫跑「已套用全部」與「停在前一版」兩個情境 | `dotnet run migcheck.cs` |
| `PageInventory` | 列出所有 Razor Pages 的路由、需要的登入、policy 或角色，以及 handler | `dotnet run pages.cs -- --filter Admin` |
| `ApiInventory` | 列出所有 API endpoint 的路由、HTTP 方法、驗證、anti-forgery、rate limit、參數，以及方法裡有沒有用到目前使用者；標出必須處理（漏掉 anti-forgery、`[Authorize]` 被類別的 `[AllowAnonymous]` 蓋過）與要人工確認的地方。安全檢查時當作攻擊面清單 | `dotnet run apis.cs -- --check` |
| `AuthzProbe` | 對本機的 dev server 實際發請求，檢查未登入、角色、CSRF、越權（用新會員去改讀者與作者的資源）、快取外洩、看不到的作品有沒有從任何讀取入口露出來或還能互動，以及被封鎖的會員能不能寫入；清單來自 `ApiInventory` 與 `PageInventory`，新增的入口沒有寫進期望表會被列成「未分類」。需要 DevSeed 的資料，建議在資料庫副本上跑（有洞時會改到測試資料） | `dotnet run probe.cs -- --base-url http://localhost:5000` |
| `PagePerf` | 自己啟動 dev server，逐頁送 GET，量每個請求的 SQL 查詢數、SQL 時間與回應大小（含 br 壓縮後），標出超過預算、查詢數隨資料量成長與重複的 SQL；可以存成 baseline 再比較。打開頁面會寫入觀看與閱讀紀錄，建議在資料庫副本上跑（`INVOLVER_SQL_DATABASE`） | `dotnet run pageperf.cs -- --budget 15` |
| `FormatCheck` | 只檢查改到的 C# 行：空白格式、命名規則（.editorconfig）、沒傳下去的 CancellationToken（CA2016），以及新增成員缺 XML 註解（XMLDOC）、新增或修改的 `…Async` 方法缺 CancellationToken 參數（ASYNCTOKEN）。CI 也會對 PR 執行；`--all` 檢查全部（不含 XMLDOC、ASYNCTOKEN） | `dotnet run fmtcheck.cs` |
| `FrontendLint` | 前端規範檢查：寫死的顏色、CSS 屬性排序、`var`、雙引號、`==`、全域 Vue、import map，以及 `.cshtml` 的阻斷算繪資源與 `<img loading>`。預設只檢查改到的行；CI 會對 PR 與 master 用 `--all` 檢查全部 | `dotnet run felint.cs` |
| `AffectedTests` | 從變更找出相關的測試類別，只跑那些測試 | `dotnet run affected.cs -- --run` |
| `UiAudit` | 在瀏覽器執行的 UI 檢查（水平捲動、aria-label、觸控目標、alt、表單 label、重複 id、對比）與這次載入的效能數據（請求數、傳輸量、阻斷算繪、第三方網域、過大圖片），不是 .NET 程式 | 把 `ui-audit.js` 的內容貼到 DevTools Console |
| `OpsReport` | 開發維運報告：套件與弱點、master 健康檢查、待部署的 migration、分支清理。`.github/workflows/ops-*.yml` 每週執行，更新 issue「開發維運排程報告」的內文，有要處理的事才留言；只讀取，不修改任何東西 | `dotnet run opsreport.cs -- packages` |
| `IssueWatch` | 比對 GitHub issue 從開始做到 commit 前有沒有變動：`start` 印出並記錄內文與留言，`check` 列出新增、修改、刪除的部分。記錄存在共用的 git 目錄，各 worktree 都找得到；只讀取 issue。`issue-to-pr` skill 會用到 | `dotnet run issuewatch.cs -- start <編號>` |
| `JudgeTrial` | 判定助手（`/Functions/JudgeHelper`）的試跑：比對《Fate/ if Somewhere》實際擲出的骰子與判定引擎、依劇本檔跑多輪對戰模擬，並建立一部用網站留言擲骰實際打一場的 `[DEV]` 試跑小說。對戰模擬用瀏覽器同一份 JS 引擎（`run-engine.mjs` 以 node 執行，需要 node 20 以上）；引擎、留言擲骰語法檢查（`wwwroot/js/dice-syntax.js`）與倒數計時（`wwwroot/js/countdown.js`）的測試在這個資料夾執行 `node --test` | `dotnet run judgetrial.cs -- seed scenarios/knight-vs-wolf.json` |
| `RecommendationSimulator` | 推薦演算法模擬器：在本機資料庫灌入模擬的作品與讀者行為，比較不同權重的推薦結果、測試防灌設定 | `dotnet run recsim.cs -- seed` |

注意：

- 會寫入資料的工具只能連本機資料庫。
- 模擬資料都有固定的識別方式（例如 ProfileID 開頭：`00000000-0238-` 是推薦模擬器、`00000000-de00-` 是 DevSeed；JudgeTrial 的小說標題開頭是 `[DEV] 判定助手試跑`），工具要提供清除模式。
- 不要在有 `.csproj` 的資料夾（例如 `Involver/`）執行 `dotnet run <路徑>/xxx.cs`，那樣會改成執行該專案。
- 新增工具的寫法見 `.agents/skills/dev-tool/SKILL.md`。
