---
name: run-involver
description: 在本機啟動 Involver 網站、用不同身分登入並在瀏覽器驗證，結束後釋放資源。涵蓋 dev server 啟動方式（Claude 的 preview_start 或 dotnet watch）、本機 SQL Server、開發用免密碼登入、測試帳號（Tools/DevSeed）、找頁面網址與權限（Tools/PageInventory），以及停止伺服器與 dotnet build-server shutdown。Use whenever you need to run the app, log in as a role, or check a page in the browser.
---

# 啟動與驗證 Involver

## 前置條件

- 本機 SQL Server Express：`.\SQLEXPRESS`，資料庫 `Involver`。
- schema 要是最新的：`dotnet ef database update --project DataAccess --startup-project Involver`。
- 沒有 user secrets（SendGrid、外部登入等）也可以啟動；缺少的功能會停用。
- **在 git worktree 裡**（例如 `.claude/worktrees/` 底下）：`Involver/appsettings.json` 與 `appsettings.Development.json` 被 gitignore，不在版控裡。
  - Claude Code 建立的 worktree（桌面版的平行 session、`claude --worktree`、`isolation: worktree` 的 subagent）會依根目錄的 `.worktreeinclude` 自動從主目錄複製這兩個檔案，不用自己處理。讀的是主目錄工作區裡的 `.worktreeinclude`，不是新 worktree 分支上的版本，所以主目錄要 pull 到含有這個檔案的 master。
  - 用其他方式建立的 worktree（直接 `git worktree add`、其他 Agent）不會讀 `.worktreeinclude`，worktree 裡沒有這兩個檔案，要從主目錄手動複製過來（不會進 commit）。少了 `appsettings.Development.json`，用 Visual Studio、`dotnet run` 或 `dotnet ef` 會報「尚未初始化 ConnectionString 屬性」。
  - 用 `.claude/dev-server.mjs` 啟動時不讀檔案裡的連線字串，它會自己設定（見下一節）。
- **用 `.claude/dev-server.mjs` 啟動時，連哪個資料庫由它決定**：預設是共用的 `Involver`；worktree 根目錄的 `.claude/dev-database.local`（gitignore）寫了副本名稱，就連那個副本。啟動時第一行會印出 `資料庫：<名稱>`，先確認連對了。不要在 `.claude/launch.json` 設定連線字串，那會讓每個 worktree 都連到同一個資料庫。

## 啟動

兩種方式都透過 `.claude/dev-server.mjs` 啟動 `dotnet watch --non-interactive`（支援 Hot Reload）。它只開 HTTP，**port 不寫死**：5000 被占用時自動改用下一個空的 port，所以多個 worktree／session 可以同時跑，不必處理 port 衝突。

- **Claude Code（桌面版）**：用 `preview_start`，名稱 `involver`（設定在 `.claude/launch.json`，`autoPort: true`）。回傳的 `port` 就是這次的網址，例如 `http://localhost:5001`，不一定是 5000。
- **其他 Agent 或終端機**（在儲存庫或 worktree 的根目錄，背景執行）：
  ```
  node .claude/dev-server.mjs
  ```
  第一行會印出 `[dev-server] http://localhost:<port>`，用這個網址。要指定 port 就設 `PORT` 環境變數。
- **port 被占用不是錯誤，也不要結束別人的行程**：其他 session 或 worktree 的 server 照常跑，你的會自動換 port。只有直接用 `dotnet run --launch-profile Involver`（Visual Studio 的設定，固定 5000／5001）才會衝突，Agent 不要用這個方式。
- **啟動後要等編譯完成才連得上**（第一次約一分鐘）。這段時間開頁面會顯示連線失敗，那不是權限問題。先輪詢到有回應再開頁面（`<port>` 換成你的 port）：
  ```
  curl -s -o /dev/null -w "%{http_code}" http://localhost:<port>/
  ```
  回傳 `200` 或 `302` 就可以繼續；回傳 `000` 代表還沒好，等幾秒再試。
  - 環境是 `Development`，會啟用開發用登入。
  - 用 `dotnet watch` 啟動時，改 `.cshtml`、`.css` 與大部分 C# 會直接套用（Hot Reload），瀏覽器重新整理就看得到。Hot Reload 無法套用的修改（例如改 `Program.cs`、新增類別成員），`--non-interactive` 會自動重新編譯並重啟，期間連線會短暫失敗，照上面的方式輪詢到有回應即可。
  - 用 `dotnet run` 啟動時（例如使用者在 Visual Studio 跑），改任何檔案都要重新啟動（Razor 執行階段編譯在 .NET 10 已過時，專案已移除）。

## 在 worktree 用資料庫副本

本機的 `Involver` 是所有 session 與 worktree 共用的。在 worktree 裡做下面這些事時，**一律用自己的資料庫副本**，不要動共用的 `Involver`：

- 新增或套用 migration（其他分支的程式不認得新欄位，寫入時可能失敗）
- 執行會大量寫入或清除資料的工具或 SQL（`Tools/RecommendationSimulator`、手動回填、刪除資料）

只是讀資料、用 `Tools/DevSeed` 建測試帳號、在頁面上新增幾筆測試內容，用共用的 `Involver` 就好。

步驟（`<編號>` 用 issue 編號，例如 `295`）：

1. 建副本：
   ```
   cd Tools/DbSnapshot
   dotnet run dbsnap.cs -- backup before-<編號>
   dotnet run dbsnap.cs -- restore before-<編號> --as Involver_<編號>
   ```
2. 在 **worktree 根目錄**做兩件事，兩個檔案都被 gitignore，不會進 commit：
   - 建立 `.claude/dev-database.local`，內容只有一行 `Involver_<編號>`。之後 `preview_start` 與 `node .claude/dev-server.mjs` 都會連到副本，不用改 `.claude/launch.json`。
   - 把 `Involver/appsettings.Development.json` 連線字串裡的 `Database=Involver` 改成 `Database=Involver_<編號>`（PowerShell）：
     ```
     (Get-Content Involver/appsettings.Development.json -Raw) -replace 'Database=Involver;', 'Database=Involver_<編號>;' | Set-Content Involver/appsettings.Development.json -Encoding utf8 -NoNewline
     Select-String 'Database=' Involver/appsettings.Development.json
     ```
     這個檔案是從主目錄複製過來的（見「前置條件」），原本連共用的 `Involver`。Visual Studio、`dotnet run`、`dotnet ef` 不經過 dev-server，讀的是這個檔案；不改的話，用這些方式啟動或下 migration 指令會連到共用的 `Involver`。第二行確認改到了；沒有印出 `Involver_<編號>`，代表你的連線字串寫法不同（例如 `Initial Catalog=`），直接編輯檔案。只改 worktree 裡的檔案，主目錄的不要動。
3. migration 與其他 `dotnet ef` 指令還是明確指定副本（萬一上一步漏改，也不會寫到共用的 `Involver`）：
   ```
   dotnet ef database update --project DataAccess --startup-project Involver --connection "Server=.\SQLEXPRESS;Database=Involver_<編號>;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
   ```
   `Tools/` 底下的工具各有自己的環境變數，預設都連共用的 `Involver`：`DevSeed` 用 `INVOLVER_DEV_CONNECTION`、`RecommendationSimulator` 用 `INVOLVER_SIM_CONNECTION`（完整連線字串），`DbSnapshot` 用 `INVOLVER_SQL_DATABASE`（資料庫名稱）。
4. 開完 PR、不再需要時清掉，並告訴使用者已經刪除：
   ```
   dotnet run dbsnap.cs -- drop Involver_<編號>
   dotnet run dbsnap.cs -- delete before-<編號>
   ```
   `.claude/dev-database.local` 與 worktree 裡的 `appsettings.Development.json` 會跟著 worktree 一起刪掉，不用另外處理。刪掉副本後還要繼續用這個 worktree，就刪掉 `.claude/dev-database.local`，並把 `appsettings.Development.json` 的資料庫改回 `Involver`。

PR 合併後，共用的 `Involver` 由使用者（或主 session）從 master 執行 `dotnet ef database update` 套用。

## 用不同身分登入

1. **建立測試帳號**（第一次，或想重設資料時）：
   ```
   cd Tools/DevSeed
   dotnet run devseed.cs -- seed
   ```
   帳號已經存在就不用重跑，直接登入即可。`seed` 會先清除舊資料；若因外鍵失敗（SQL Error 547），通常是其他工具在測試帳號的作品底下掛了資料（例如留言壓力測試），先用那個工具的 `clean`。

   `list` 會列出帳號與 ID：

   | 使用者 ID | 身分 |
   |---|---|
   | `00000000-de00-0000-0000-000000000001` | 讀者（1000 虛擬 In 幣、追蹤作者、留過言） |
   | `00000000-de00-0000-0000-000000000002` | 作者（4 部小說，其中兩部是同一個系列的主線與支線；2 篇文章） |
   | `00000000-de00-0000-0000-000000000003` | 特約作家 |
   | `00000000-de00-0000-0000-000000000004` | 被封鎖 |
   | `00000000-de00-0000-0000-000000000005` | 總管理員（所有 *Administrators） |
   | `00000000-de00-0000-0000-000000000006` | 管理者（所有 *Managers） |
   | `00000000-de00-0000-0000-000000000007` | 新會員 |

2. **登入**：開啟 `/Identity/Account/Login`，在「以使用者 ID 登入」欄位（只在 Development 顯示）貼上 ID 送出。要換身分，先登出再登入。
3. **推薦演算法的測試人物**（`00000000-0238-` 開頭）由 `Tools/RecommendationSimulator` 建立，用法寫在 `recsim.cs` 開頭。

## 找頁面與需要的身分

```
cd Tools/PageInventory
dotnet run pages.cs -- --filter <關鍵字>
```

會列出路由、需要的登入、policy 或角色，以及 handler 名稱。注意：

- 沒有標 `[AllowAnonymous]` 的頁面都需要登入。
- `/Admin` 底下依 policy 細分：總管理員帳號可以看到全部，管理者帳號只能看到一部分，適合用來測試權限。

## 驗證畫面

依 `ui-change` 的第 4 節：依改了什麼決定要看淺色、深色、375 px 的哪幾種，以及要不要執行 `Tools/UiAudit/ui-audit.js`。也要看瀏覽器 console，以及伺服器輸出有沒有錯誤。

## 收尾（一定要做）

驗證完、回報之前就要做，不要等使用者提醒：

1. 停掉**自己啟動的** dev server。在 Claude Code 用 `preview_stop`；其他情況結束 `node .claude/dev-server.mjs` 的行程（它會連同 dotnet watch 與網站一起結束）。其他 worktree 的 server 不要動。
2. 關閉瀏覽器分頁。
3. `dotnet build-server shutdown` **只在這個 session 的工作都做完時執行一次**（開完 PR、使用者說收工，或確定不會再 build）。它關掉的是這台機器上 .NET SDK 的所有 build server，不只是自己的：每次驗證完就執行，自己下一次 build 要重新暖機，其他 worktree 正在跑的 `dotnet watch` 也會被拖慢。還要繼續改程式、等使用者回覆要不要調整時，不要執行。
4. 不認得的 `dotnet`／`VBCSCompiler` 行程可能是使用者的 IDE 在用，不要自己 kill。

在 Claude Code 裡，`.claude/hooks/check-dev-server.mjs` 會在回合結束時檢查**這個 session 所在 worktree** 的 server 是否還在跑（用 dotnet watch 命令列裡的 csproj 完整路徑分辨），還在跑的話會提醒一次。
