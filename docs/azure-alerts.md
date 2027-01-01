# Azure Monitor 警示設定

Issue #259 的警示規則、KQL 與設定值。這份文件只是紀錄，網站和 Azure 都不會讀它。警示被刪掉、換訂閱或重建資源時，照這份文件在 Portal 重新建立。

在 Portal 改了設定（門檻、頻率、收件人），請同步更新這份文件、`docs/azure-alerts.ps1` 與 Bicep（`infra/modules/monitoring.bicep`，#14～#17 在 `infra/modules/resource-alerts.bicep`），並用 `infra/whatif.ps1` 確認沒有差異。

## 用 PowerShell 建立

`docs/azure-alerts.ps1` 會建立這份文件裡的所有設定（建立或更新，可以重跑）。前三個階段依序執行，`Resources` 不依賴其他階段的程式碼，有 Action Group 之後隨時可以跑：

```powershell
Connect-AzAccount
./docs/azure-alerts.ps1 -Phase Check -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> -FunctionAppName <func>
./docs/azure-alerts.ps1 -Phase BeforeDeploy -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> -FunctionAppName <func> -WebRoleName <網站角色> -FunctionRoleName <排程角色> -AlertEmail <Email> -MonthlyBudget <金額>
./docs/azure-alerts.ps1 -Phase AfterDeploy -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> -FunctionAppName <func> -WebRoleName <網站角色> -FunctionRoleName <排程角色>
./docs/azure-alerts.ps1 -Phase Resources -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> -FunctionAppName <func> -SqlServerName <sql> -SqlDatabaseName <db>
```

- `Check` 只讀取：列出角色名稱、Function App 的執行紀錄與連線字串、保留天數、網站的 Log 等級覆寫。
- `BeforeDeploy`：Action Group、Availability test、不依賴新程式碼的警示、每日上限與預算。
- `AfterDeploy`：PR 部署後才執行，設定網站的 `Monitoring__AppInsightsResourceId`（網站會重新啟動），並建立依賴新 EventId 的警示。
- `Resources`：資料庫與 App Service 方案的用量警示（#14～#17）。
- 加上 `-WhatIf` 可以只列出會做的事，不實際建立。

## 前提

| 名稱 | 說明 |
|---|---|
| `<網站 App Insights>` | 網站使用的 Application Insights 資源。下面的 KQL 都在這個資源的 **Logs** 執行 |
| `<網站角色名稱>` | 網站在 App Insights 的 `cloud_RoleName`（通常是 App Service 名稱） |
| `<排程角色名稱>` | `InvolverRoutineWork`（Function App）的 `cloud_RoleName` |
| `<Action Group>` | 收通知的 Action Group，建立方式見下一節 |

先在 Logs 執行下面的查詢，確認角色名稱和 `EventId` 欄位：

```kusto
union requests, traces, exceptions
| where timestamp > ago(1d)
| summarize count() by cloud_RoleName, itemType
```

```kusto
union traces, exceptions
| where timestamp > ago(7d)
| where isnotempty(customDimensions.EventId)
| project timestamp, itemType, cloud_RoleName, EventId = tostring(customDimensions.EventId), message, customDimensions
| take 20
```

網站用 OpenTelemetry（`UseAzureMonitor()`）送 Log，`ILogger` 的 EventId 會放在 `customDimensions.EventId`。帶有例外的 Log 會進 `exceptions` 表，不在 `traces`，所以查 EventId 時兩張表都要查。

如果網站與排程共用同一個 App Insights，每條規則都要用 `cloud_RoleName` 分開；分成兩個資源時，排程的規則建在 Function App 的 App Insights 上。

## Action Group

| 設定 | 值 |
|---|---|
| 名稱 | `involver-alerts` |
| 通知方式 | Email（個人 Gmail）＋ Azure mobile app push |
| 備註 | 通知由 Microsoft 寄出，不依賴 SendGrid，SendGrid 出問題時仍收得到 |

## EventId 對照

程式定義在 `Involver/Common/LogEventIds.cs` 與 `InvolverRoutineWork/Common/RoutineLogEventIds.cs`。分類範圍在 `DataAccess/Services/ImportantEventRecorder.cs` 的 `ImportantEventIds`。

| 範圍 | 分類 | 已定義 |
|---|---|---|
| 1000～1099 | 寄信 | 1001 `EmailSendFailed` |
| 1100～1199 | 排程工作 | 1101～1103 未驗證帳號清除、1104 `UnconfirmedRatioHigh`、1105 `ImportantEventsPurged`、1106 `PreviewsPurged`、1110 `StepFailed`、1111 `FunctionFailed` |
| 1200～1299 | 安全性 | 1201 `RecaptchaFailed`、1202 `RecaptchaUnavailable`、1210 `RateLimitExceeded`、1220 `RegistrationClosedRejected`、1230 `LoginFailed`（Information）、1231 `AccountLockedOut` |
| 1300～1399 | 資料庫 | 1301 `PreviewStorageFull` |
| 1400～1499 | 金流 | （保留） |
| 1500～1599 | 站內連結 | 1501 `BrokenInternalLink` |

## 警示規則

除了 Availability test、費用和用量警示（#14～#17），都是 **Log search alert**（Monitor → Alerts → Create → Alert rule → Signal：Custom log search）。

共通設定：Measurement 用 **Table rows**，Aggregation granularity 和 Evaluation frequency 依下表，Action 選 `<Action Group>`。

| # | 優先度 | 警示 | 頻率／期間 | 條件 | 嚴重度 | 抑制 |
|---|---|---|---|---|---|---|
| 1 | 高 | 網站掛掉 | 測試 15 分／警示 15 分 | 2 個以上地點失敗 | Sev 1 | 無 |
| 2 | 高 | 5xx 暴增 | 15 分／15 分 | 筆數 ≥ 5 | Sev 1 | 無 |
| 3 | 高 | 寄信失敗 | 15 分／15 分 | 筆數 > 0 | Sev 1 | 1 小時 |
| 4 | 高 | 資料庫連線失敗或逾時 | 15 分／15 分 | 筆數 ≥ 3 | Sev 1 | 30 分 |
| 5 | 中 | 每日、每週、每月排程失敗 | 1 小時／1 小時 | 筆數 > 0 | Sev 2 | 無 |
| 6 | 中 | 推薦排程失敗 | 1 小時／1 小時 | 筆數 > 0 | Sev 2 | 6 小時 |
| 7 | 中 | 每日排程沒有執行（心跳） | 1 小時／1 小時（查詢範圍 2 天，KQL 過濾 26 小時） | 筆數 < 1 | Sev 2 | 24 小時 |
| 8 | 中 | 推薦排程沒有執行（心跳） | 1 小時／3 小時 | 筆數 < 1 | Sev 2 | 6 小時 |
| 9 | 中 | 註冊後未驗證比例偏高 | 1 天／1 天 | 筆數 > 0 | Sev 2 | 無 |
| 10 | 低 | 回應變慢 | 15 分／15 分 | P95 > 3000 ms | Sev 3 | 1 小時 |
| 11 | 低 | 登入失敗暴增 | 15 分／15 分 | 筆數 ≥ 30 | Sev 3 | 1 小時 |
| 12 | 低 | 安全性事件暴增（機器人） | 15 分／15 分 | 筆數 ≥ 50 | Sev 3 | 1 小時 |
| 13 | 低 | App Insights 費用 | 每日 | 每日上限／預算 | — | — |
| 14 | 中 | 資料庫容量偏高 | 15 分／1 小時 | 最大值 > 60% | Sev 2 | 無 |
| 15 | 高 | 資料庫快滿了 | 15 分／1 小時 | 最大值 > 85% | Sev 1 | 無 |
| 16 | 中 | 資料庫 DTU 偏高 | 5 分／15 分 | 平均 > 80% | Sev 2 | 無 |
| 17 | 中 | App Service 方案記憶體偏高 | 5 分／15 分 | 平均 > 90% | Sev 2 | 無 |

門檻是初始值，誤報太多或太少時再調整，並更新這張表。

Log 警示依執行頻率收費，每 5 分鐘一次的費用是每 15 分鐘的 3 倍（一條約 NT$45 對 NT$15／月），超過 15 分鐘也不會更便宜，所以頻率最短用 15 分鐘。

### 1. 網站掛掉（Availability test）

Application Insights → Availability → Add Standard test。

| 設定 | 值 |
|---|---|
| URL | `https://involver.tw/` |
| 頻率 | 15 分鐘 |
| 測試地點 | 3 個：East Asia（香港）、Southeast Asia（新加坡）、Japan East |
| 成功條件 | HTTP 200，逾時 30 秒 |
| 警示 | 開啟，失敗地點 ≥ 2，期間 15 分鐘 |

建立後到 Alerts 把這條警示的 Action 設成 `<Action Group>`，並把警示的期間（Window size）改成 15 分鐘，涵蓋一次完整的測試間隔。

Standard test 依執行次數收費（每個地點每次約 NT$0.02），是 Azure Monitor 最大的費用：5 個地點每 5 分鐘一個月約 NT$830，3 個地點每 15 分鐘約 NT$165。代價是網站掛掉最慢約 15 分鐘才收到通知。增加地點或縮短間隔前，先估算費用。

### 2. 5xx 暴增

```kusto
requests
| where cloud_RoleName == "<網站角色名稱>"
| where toint(resultCode) >= 500
```

### 3. 寄信失敗

```kusto
union traces, exceptions
| where cloud_RoleName == "<網站角色名稱>"
| where tostring(customDimensions.EventId) == "1001"
```

只抓得到 SendGrid API 回錯誤或連不上的情況。SendGrid 帳號審查時 API 照樣回 202，信件在 SendGrid 那邊才被擋下，要靠 #9「註冊後未驗證比例偏高」和 SendGrid 自己的 Usage Limit 警示發現。

### 4. 資料庫連線失敗或逾時

```kusto
dependencies
| where cloud_RoleName == "<網站角色名稱>"
| where type == "SQL"
| where success == false
| join kind=leftanti (
    requests
    | where cloud_RoleName == "<網站角色名稱>"
    | where resultCode == "499"
    | project operation_Id
) on operation_Id
```

排除回 499 的請求裡的查詢：讀者（或爬蟲）等不及關掉連線時，`RequestAborted` 會取消正在跑的查詢，SqlClient 丟出 `SqlException: Operation cancelled by user.`，dependency 一樣記成失敗，但資料庫其實沒事。這種情況通常是頁面變慢引起的，由 #10「回應變慢」負責；大量爬蟲由 #12 抓。請求的紀錄以開始時間為準，開始時間早於 15 分鐘查詢範圍的請求不會被排除，偶爾還是可能誤報。

### 5. 每日、每週、每月排程失敗

```kusto
requests
| where cloud_RoleName == "<排程角色名稱>"
| where name in ("InvolverDailyWork", "InvolverWeeklyWork", "InvolverMonthlyWork")
| where success == false
```

失敗的步驟也會寫進網站後台的「重要事件」（分類：排程工作），可以從那裡看是哪個步驟。

### 6. 推薦排程失敗

```kusto
requests
| where cloud_RoleName == "<排程角色名稱>"
| where name == "InvolverRecommendationWork"
| where success == false
```

每小時執行一次，持續失敗時會一直觸發，所以抑制 6 小時。

### 7. 每日排程沒有執行（心跳）

```kusto
requests
| where timestamp > ago(26h)
| where cloud_RoleName == "<排程角色名稱>"
| where name == "InvolverDailyWork"
| where success == true
```

條件設成 **筆數 < 1**（26 小時內沒有任何一次成功）。Function App 停掉、部署壞掉、設定錯誤時不會有「失敗」紀錄，只會安靜地不執行，要靠這條發現。

期間（Aggregation granularity）只能選固定的值，沒有 26 小時，所以期間設 1 小時，在 Advanced options 把 **Override query time range** 設成 2 天（平台上限），由 KQL 的 `ago(26h)` 決定實際範圍。

### 8. 推薦排程沒有執行（心跳）

```kusto
requests
| where cloud_RoleName == "<排程角色名稱>"
| where name == "InvolverRecommendationWork"
| where success == true
```

條件 **筆數 < 1**，期間 3 小時。

### 9. 註冊後未驗證比例偏高

每日排程計算近 7 天（不含最近一小時）註冊的帳號，至少 5 個帳號而且未驗證超過一半時，寫一筆 Warning（EventId 1104），同時寫進後台的重要事件。

```kusto
traces
| where cloud_RoleName == "<排程角色名稱>"
| where message has "have not confirmed their email"
```

排程的 Log 是經由 Functions host 轉送到 App Insights，`customDimensions` 不一定有 `EventId`，所以這條用訊息文字比對。目前暫停開放註冊（#273），新帳號很少，這條不太會觸發。

評估頻率超過 12 小時的規則不能開「Automatically resolve alerts」，所以這條要關掉自動解除，觸發後在 Portal 手動關閉警示。

### 10. 回應變慢

```kusto
requests
| where cloud_RoleName == "<網站角色名稱>"
| summarize P95 = percentile(duration, 95)
```

Measurement 改用 **P95** 欄位（Aggregation：Maximum），條件 > 3000。

### 11. 登入失敗暴增

```kusto
traces
| where cloud_RoleName == "<網站角色名稱>"
| where tostring(customDimensions.EventId) in ("1230", "1231")
```

1230 是帳號或密碼錯誤（Information 等級，不寫進後台的重要事件），1231 是帳號鎖定（Warning 等級，會寫進後台的重要事件）：連續輸錯密碼達到 `Program.cs` 設定的次數時，以及鎖定期間再嘗試登入時都會記錄。

### 12. 安全性事件暴增（機器人）

```kusto
union traces, exceptions
| where cloud_RoleName == "<網站角色名稱>"
| where toint(customDimensions.EventId) between (1201 .. 1220)
```

包含 reCAPTCHA 沒通過、超過送出次數（429）、暫停註冊期間的註冊。429 同一個 IP 每分鐘只記一次（未登入流量的全域限流會擋下爬蟲，每個請求都記的話會吃滿每天的收集上限），所以次數是「被擋的 IP × 分鐘」，不是被擋的請求數。後台的重要事件也會累計次數，但不會即時通知。想看是哪一種事件，在 Logs 加上 `| summarize count() by tostring(customDimensions.EventId)`。

### 13. App Insights 費用

| 位置 | 設定 |
|---|---|
| Log Analytics workspace → Usage and estimated costs → Daily cap | 先設 0.5 GB/天，超過時停止收集到隔天 |
| 網站的 Log 等級 | `Involver/appsettings.Production.json`：`Microsoft.*` 只收 Warning 以上，否則每個請求與每句 SQL 都會送出，占掉一半以上的收集量。查錯時可以暫時在 App Service 加 `Logging__LogLevel__Microsoft=Information` 覆寫，查完要拿掉。名稱有句點的分類（例如 `Microsoft.EntityFrameworkCore`）不能這樣設：Linux 容器會把句點換成底線，要改這個檔案再部署 |
| Cost Management → Budgets | 依每月預算建立，80% 與 100% 時通知 `<Action Group>` |

### 14～17. 資料庫與方案的用量

這四條是 **metric 警示**（Signal 直接選資源的指標，不查 Log）。它依監看的指標數收費，和頻率無關，每個訂閱每月前 10 個免費。觸發後不會重複通知，降回門檻以下時自動解除並再通知一次。

| # | 警示名稱 | 資源 | 指標 |
|---|---|---|---|
| 14 | `involver-db-storage` | 資料庫 | Data space used percent（`storage_percent`） |
| 15 | `involver-db-storage-critical` | 資料庫 | 同上 |
| 16 | `involver-db-dtu` | 資料庫 | DTU percentage（`dtu_consumption_percent`） |
| 17 | `involver-plan-memory` | 網站的 App Service 方案 | Memory Percentage（`MemoryPercentage`） |

門檻依 2026-11-29～12-29 的用量決定：

- **容量**：上限 500 MB，這段期間從 13% 增加到 19%。小說試閱自己的上限是 100 MB（20%），試閱全滿也不會單獨觸發 #14。
- **DTU**：15 分鐘平均最高 4%，短暫的尖峰有到 89%，所以看平均。
- **記憶體**：平時約 77%，15 分鐘平均最高 83%。偶爾有幾分鐘的尖峰，最高 100%（見下面的說明），所以看平均。門檻低於 85% 容易誤報。

記憶體的尖峰最可能是 Azure 主機自己的每日工作，不是網站或排程造成的（2026-12-29 用近 90 天的數據查的，看不到是哪個程式）：

- 9 月底到 12-21 幾乎每天出現，時段會隨 Azure 更換主機而移動，和部署的時間無關。12-22 起沒有再出現，原因不明，換主機後可能再有。
- 查過的幾次，尖峰時網站的記憶體沒有增加。排程在另一個方案執行，時間也對不上。
- 尖峰的那幾分鐘網站會變慢（P95 約 1.6 秒，平時約 0.24 秒），但沒有 5xx，也沒有重新啟動。

收到通知時：

- **容量**：先看是哪張資料表變大（在資料庫執行下面的查詢）。是正常成長的話，調高資料庫的 Max data size：S0 方案的費用已經包含 250 GB，調高不加價。同一個 PR 要改 `infra/modules/data.bicep` 的 `maxSizeBytes`。
- **DTU**：Portal 的資料庫 → Query Performance Insight，看是哪個查詢。
- **記憶體**：對照網站的 Memory working set。網站本身沒有變大就先觀察；持續上升時重新啟動網站，並找最近一次部署改了什麼。

```sql
SELECT TOP (10) OBJECT_NAME(object_id) AS TableName,
    SUM(reserved_page_count) * 8 / 1024 AS ReservedMB
FROM sys.dm_db_partition_stats
GROUP BY object_id
ORDER BY SUM(reserved_page_count) DESC;
```

## 不即時警示的項目

- **站內連結壞掉**（EventId 1501）：每個路徑在後台的重要事件存一筆，定期看就好。想每天收到摘要的話，可以建一條每天評估一次的規則：

  ```kusto
  traces
  | where cloud_RoleName == "<網站角色名稱>"
  | where tostring(customDimensions.EventId) == "1501"
  | summarize Count = count() by Path = tostring(customDimensions.Path)
  ```

- **爬蟲試探的 404**（`/wp-login.php`、`.php`、`/.env` 等）：網站已經不送進 App Insights（`Involver/Services/Monitoring/ScannerPaths.cs`）。

## 網站設定

| App Service 應用程式設定 | 用途 |
|---|---|
| `Monitoring__AppInsightsResourceId` | 後台「重要事件」的「在 App Insights 查看」連結。值是 App Insights 的 Resource ID（資源頁面 → JSON View → Resource ID，格式 `/subscriptions/.../providers/microsoft.insights/components/<名稱>`）。沒有設定時只顯示 TraceId |
