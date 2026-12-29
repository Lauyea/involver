---
name: deploy-check
description: Involver 部署到正式環境前的檢查：使用者說「準備部署」「要 Deploy 了」「部署前檢查」，或問上次部署之後有哪些 migration、infra 有沒有變、環境參數要不要新增時使用。用 Tools/DeployCheck 比較上次部署與這次要部署的 commit，再依結果跑 MigrationCheck、infra/whatif.ps1，讀新增設定的程式碼，最後告訴使用者 Deploy to production 要勾哪些選項、部署前要先做什麼。只讀取，不觸發部署、不修改 Azure。Use before running the Deploy to production workflow.
---

# 部署前檢查

正式環境的部署是 `.github/workflows/deploy.yml`（Actions → Deploy to production，手動觸發），有三個選項：`run_migration`、`deploy_web`、`deploy_functions`。部署由使用者自己觸發，這個 skill 只負責檢查。

## 規則

- **只讀取**：不觸發部署（不要執行 `gh workflow run`）、不修改 Azure 的設定、不 commit。
- **Azure 只看名稱，不讀值**：應用程式設定、連線字串、Key Vault 的秘密都只列名稱。需要新增或調整時，告訴使用者名稱與該放在哪裡，值由使用者自己設定。
- 部署的程式碼是 `origin/master`。使用者要部署其他分支時才用 `--target`。

## 需要的環境

- `gh`：已登入（查部署紀錄與 production Environment 的 variables）。
- `az`：已登入（`az account show`；沒登入時請使用者執行 `az login`）。沒有 `az` 也能跑，只是不會比對 Azure 上的設定，報告會註明。
- 有 `infra/` 變更時：Az PowerShell 與 Bicep CLI（見 `infra/README.md`），並且已執行 `Connect-AzAccount`。

## 步驟

1. **產生報告**：
   ```
   cd Tools/DeployCheck
   dotnet run deploycheck.cs
   ```
   結束代碼 0 表示沒有要先處理的事；1 表示報告開頭列了要先處理或確認的事（或無法產生報告，看錯誤訊息）。報告分成：部署選項、這次包含的 commit、Migration、部署相關檔案、設定值。
2. **依報告逐項確認**（下一節）。工具只做固定的比對，判斷要靠讀程式碼。
3. **回報使用者**（格式見最後一節）。
4. **釋放資源**：執行 `dotnet build-server shutdown`。MigrationCheck 會自己刪掉測試資料庫。

## 逐項確認

### Migration（報告建議勾 `run_migration` 時）

- 本機 HEAD 要是這次要部署的 commit，MigrationCheck 才是測這次的內容。報告有提醒 HEAD 不同時：
  - 在 master、工作區乾淨：`git pull --ff-only`。
  - 在其他分支或有未 commit 的變更：不要切換使用者的分支，改用 worktree 或先問使用者。
- 照報告給的指令跑 MigrationCheck（`--from` 是正式資料庫目前停在的 migration），要全部通過。
- 報告標出 `Sql`、`Drop*`、`Rename*`、`AlterColumn`、`DeleteData` 的 migration，要讀 `Up()`：
  - 手寫 SQL 要包 `EXEC(N'...')`（原因見 `ef-migration` skill）。
  - 刪除或改名的欄位、資料表，確認排程（`InvolverRoutineWork`）沒有還在用。這次如果只部署網站，排程會繼續跑舊的程式碼。
  - 會遺失資料的操作（Drop、縮小欄位長度），提醒使用者部署前先備份正式資料庫。

### 部署相關檔案

| 檔案 | 要確認什麼 |
|---|---|
| `infra/*.bicep` | `deploy.yml` 不會部署 Bicep。執行 `./infra/whatif.ps1`（PowerShell）：最後一行是「一致」就沒事；有差異時列出屬性名稱，說明這些要在 Azure 上手動套用（不要自己改 Azure）。what-if 的輸出有訂閱與 principal ID，不要整段貼給使用者 |
| `.github/workflows/deploy.yml` | 讀 diff。新增的 `vars.*`、`secrets.*` 要確認已經設好：`gh variable list --env production`、`gh secret list --env production`（只看名稱） |
| `Involver/Program.cs`、`InvolverRoutineWork/Program.cs` | 新的中介軟體或服務是否需要設定值、外部資源（例如 Storage、Key Vault 權限、受控識別的角色） |
| `appsettings.json` | 新增的 key 是預設值還是要在 Azure 覆寫的空值。`ECPay:Enabled` 必須維持 `false`（實體 In 幣尚未上線） |
| `*.csproj`、`Involver/Dockerfile` | `TargetFramework` 或 base image 的主版號變了，Function App 的執行階段也要跟著改 |
| `docs/azure-alerts.*` | 告警門檻要和 `infra/modules/monitoring.bicep`、`resource-alerts.bicep` 一致，實際有沒有套用看 what-if |

### 設定值

- 每個新增的 key 都要讀用到它的程式碼，確認**沒有設定時的行為**：
  - 啟動時丟例外或功能壞掉：一定要先在 Azure 設定，部署前告訴使用者。
  - 有退回的預設行為：說明退回後的差異（例如安全性變弱），讓使用者決定要不要設。
- Azure 欄顯示 ⚠️ 時，告訴使用者設定的名稱與位置：
  - 網站：App Service 的應用程式設定，`:` 寫成 `__`；秘密值放 Key Vault，名稱的 `:` 寫成 `--`。
  - 排程：Function App 的應用程式設定，`:` 寫成 `__`。
  - `DataAccess/` 的 key 網站與排程都可能用到，看呼叫端決定兩邊都要不要設。
- 工具用固定的寫法找 key，會漏掉用變數組出來的 key。讀一次 `git diff <比較基準> origin/master -- '*.cs'` 裡新增的 `IOptions<`、`Configure<`、`Configuration` 用法。
- 「程式碼不再用到的 key」不急，部署後再請使用者清掉 Azure 上對應的設定。

## 回報格式

用繁體中文，先寫結論：

1. **可不可以部署**，以及 Deploy to production 要勾的選項。
2. **部署前要先做的事**：在 Azure 新增的設定、要手動套用的 infra 差異、要備份的資料。沒有就寫「沒有」。
3. 細節：這次包含的 PR、migration 與 MigrationCheck 結果、infra 與 what-if 結果、設定值的確認結果。
4. **沒有檢查到的部分**：例如 az 沒登入、沒跑 what-if。不要用「無」帶過。
