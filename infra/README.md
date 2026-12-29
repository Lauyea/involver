# Azure 基礎設施（Bicep）

正式環境資源群組 `Involver` 的宣告。目前**只用來跑 what-if**，比對 Azure 現況和這份宣告的差異，還沒有用它部署。

## 檔案

| 檔案 | 內容 |
|---|---|
| `main.bicep` | 進入點，串起五個模組 |
| `main.bicepparam` | 正式環境的參數；個人資料與帳號 ID 用環境變數帶入，不放進 repo |
| `modules/monitoring.bicep` | Application Insights、可用性測試、Action Group、警示規則（#1～#12） |
| `modules/resource-alerts.bicep` | 資料庫與 App Service 方案的用量警示（#14～#17） |
| `modules/web.bicep` | 網站（Linux 容器）與排程 Function App、方案、自訂網域（`involver.tw` 與轉址用的 `www.involver.tw`） |
| `modules/data.bicep` | Azure SQL、Storage（媒體與 Functions 用） |
| `modules/security.bicep` | Key Vault、Data Protection 金鑰、Container Registry、角色指派 |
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
- 警示的門檻同時寫在 `docs/azure-alerts.md`、`docs/azure-alerts.ps1` 和 Bicep（`modules/monitoring.bicep`，用量警示在 `modules/resource-alerts.bicep`），改的時候三處要一起改。
- 秘密值、Email、IP、訂閱與物件 ID 不寫進 Bicep。這個 repo 是公開的，需要的值由 `whatif.ps1` 從 Azure 查出，用環境變數帶入 `main.bicepparam`。
- 角色指派的名稱沿用 Azure 上現有的 GUID。principal ID 用參數帶入，不用 `reference()`，因為 what-if 解析不了 `reference()`。
- 照 `issue-to-pr` skill 的風險等級，改 `infra/` 算 `Critical - 部署`。

## 時區

程式用 `DateTime.Now` 記錄與比較時間，所以網站和排程都要跑在台灣時間。兩邊的作業系統不同，時區名稱也不同：

| | 作業系統 | 時區名稱 |
|---|---|---|
| 網站 | Linux 容器 | `Asia/Taipei` |
| 排程 Function App | Windows | `Taipei Standard Time` |

- 名稱寫錯不會報錯，網站會直接用 UTC，所以改完要看實際的時間，不能只看設定值。
- 應用程式設定 `WEBSITE_TIME_ZONE` 會蓋過 Bicep 的 `websiteTimeZone`，而且不在 Bicep 的範圍內，兩邊要一起改。
- 網站另外要有應用程式設定 `TZ`，值和 `WEBSITE_TIME_ZONE` 相同：.NET 在 Linux 只讀 `TZ`，而 App Service 的文件沒有保證會替自訂容器把 `WEBSITE_TIME_ZONE` 轉成 `TZ`。

第一次從 UTC 改成台灣時間時，migration `ShiftEpisodeReadsToTaiwanTime` 會把舊的讀完時間加 8 小時。它和時區設定只要有一邊先生效，依讀完時間計算的資料就會差 8 小時，所以中間要停站：

1. 停止網站。
2. 改 `WEBSITE_TIME_ZONE`、`TZ` 與 `websiteTimeZone`。
3. 部署，勾選 `run_migration` 與 `deploy_web`。
4. 部署成功後啟動網站，並用下面的指令確認時區。

確認網站實際的時區：`/Functions/Preview` 的「有效期限」預設是伺服器時間加 7 天。時和分與 UTC 差 8 小時就是台灣時間，相同就是 UTC。

```powershell
$r = Invoke-WebRequest https://involver.tw/Functions/Preview -UseBasicParsing; "UTC：$($r.Headers.Date)"; "伺服器（+7 天）：" + [regex]::Match($r.Content, 'name="Input.ExpiresAt"[^>]*value="([^"]*)"').Groups[1].Value
```

## 沒有納入的項目

| 項目 | 原因 |
|---|---|
| App Settings、連線字串、Key Vault 的秘密值 | 含秘密 |
| 網站的容器映像標籤 | 每次部署都會變，由 `.github/workflows` 管理 |
| SQL 管理員帳號、開發者的連線 IP 防火牆規則 | 個人資料，而且常常變動 |
| Functions 的函式、部署紀錄、自動建立的診斷資料表 | 由程式碼或平台產生 |
| 每日資料量上限、每月預算 | 不在這個資源群組（workspace 在 `DefaultResourceGroup-SEA`，預算在訂閱層級），仍由 `docs/azure-alerts.ps1` 設定 |

## 之後的步驟

1. 讓 what-if 在 CI 或 `Tools/OpsReport` 每週執行，有差異時留言。
2. 第一次真的部署前，先在測試用的網站確認 `sites/config` 的 PUT 不會清掉 `linuxFxVersion`（容器映像由 GitHub Actions 管理，Bicep 沒有宣告）。
3. 確定 what-if 長期維持乾淨後，再考慮由 Bicep 部署（先從警示開始，取代 `docs/azure-alerts.ps1` 的建立步驟）。
