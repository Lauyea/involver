# Azure 基礎設施（Bicep）

正式環境資源群組 `Involver` 的宣告。目前**只用來跑 what-if**，比對 Azure 現況和這份宣告的差異，還沒有用它部署。

## 檔案

| 檔案 | 內容 |
|---|---|
| `main.bicep` | 進入點，串起四個模組 |
| `main.bicepparam` | 正式環境的參數；個人資料與帳號 ID 用環境變數帶入，不放進 repo |
| `modules/monitoring.bicep` | Application Insights、可用性測試、Action Group、警示規則（#1～#12） |
| `modules/web.bicep` | 網站（Linux 容器）與排程 Function App、方案、自訂網域 |
| `modules/data.bicep` | Azure SQL、Storage（媒體與 Functions 用） |
| `modules/security.bicep` | Key Vault、Data Protection 金鑰、Container Registry、受控識別、角色指派 |
| `whatif.ps1` | 查出參數後執行 what-if，列出差異 |

## 檢查 Azure 有沒有被改過

```powershell
Install-Module Az.Accounts, Az.Resources -Scope CurrentUser
winget install -e --id Microsoft.Bicep
Connect-AzAccount
./infra/whatif.ps1
```

結果最後一行是「一致」就沒事；有差異時，what-if 會列出每個屬性從什麼變成什麼：

- 在 Portal 刻意改的設定：改 Bicep，讓 repo 跟上。
- 不該有的變更：在 Azure 改回來。

`-ShowNoise` 會連沒有變更的資源一起列出。腳本會略過 what-if 已知的雜訊（`Microsoft.Web/sites` 的 `siteConfig` 預設值、App Service 方案的 `freeOfferExpirationTime`），清單在 `whatif.ps1` 的 `$noisePaths`。

## 修改的規則

- 在 Portal 改了設定，同一個 PR 要改 Bicep，並在 PR 附上 `whatif.ps1` 最後的結論與差異的屬性名稱。不要貼完整輸出，因為裡面有訂閱 ID 和 principal ID。
- 警示的門檻同時寫在 `docs/azure-alerts.md`、`docs/azure-alerts.ps1` 和 `modules/monitoring.bicep`，改的時候三處要一起改。
- 秘密值、Email、IP、訂閱與物件 ID 不寫進 Bicep。這個 repo 是公開的，需要的值由 `whatif.ps1` 從 Azure 查出，用環境變數帶入 `main.bicepparam`。
- 角色指派的名稱沿用 Azure 上現有的 GUID。principal ID 用參數帶入，不用 `reference()`，因為 what-if 解析不了 `reference()`。
- 照 AGENTS.md 的風險等級，改 `infra/` 算「高」。

## 沒有納入的項目

| 項目 | 原因 |
|---|---|
| App Settings、連線字串、Key Vault 的秘密值 | 含秘密 |
| 網站的容器映像標籤 | 每次部署都會變，由 `.github/workflows` 管理 |
| SQL 管理員帳號、開發者的連線 IP 防火牆規則 | 個人資料，而且常常變動 |
| Functions 的函式、部署紀錄、自動建立的診斷資料表 | 由程式碼或平台產生 |
| 每日資料量上限、每月預算 | 不在這個資源群組（workspace 在 `DefaultResourceGroup-SEA`，預算在訂閱層級），仍由 `docs/azure-alerts.ps1` 設定 |
| 舊的 `Failure Anomalies - involver_insights`、空的 `Involver-SoutheastAsiawebspace-*` 憑證、Portal 儀表板 | 已經沒在用，待清理 |

## 之後的步驟

1. 讓 what-if 在 CI 或 `Tools/OpsReport` 每週執行，有差異時留言。
2. 第一次真的部署前，先在測試用的網站確認 `sites/config` 的 PUT 不會清掉 `linuxFxVersion`（容器映像由 GitHub Actions 管理，Bicep 沒有宣告）。
3. 確定 what-if 長期維持乾淨後，再考慮由 Bicep 部署（先從警示開始，取代 `docs/azure-alerts.ps1` 的建立步驟）。
