<#
.SYNOPSIS
    Issue #259：用 Azure PowerShell 建立 Involver 的 Azure Monitor 警示（內容與 docs/azure-alerts.md 一致）。

.DESCRIPTION
    依 -Phase 分階段執行，前三個建議依序跑：

      Check         只讀取，不修改任何東西：列出 App Insights 的角色名稱、確認 Function App 的連線字串、
                    保留天數、網站的 Log 等級覆寫。先跑這個，確認 -WebRoleName / -FunctionRoleName。
      BeforeDeploy  建立 Action Group、Availability test 與警示、不依賴新程式碼的 Log 警示（#2、#4～#8、#10）、
                    每日資料量上限與每月預算。
      AfterDeploy   PR 部署後才執行：設定網站的 Monitoring__AppInsightsResourceId、
                    建立依賴新 EventId 的警示（#3、#9、#11、#12）。
      Resources     資料庫與 App Service 方案的用量警示（#14～#17）。需要已經有 Action Group，其他階段不用先跑。

    所有建立的動作都是「建立或更新」，重跑會覆蓋成這份腳本的設定。
    在 Portal 改過門檻時，請同步改這份腳本與 docs/azure-alerts.md，否則重跑會改回來。

    需要的模組：
      Install-Module Az.Accounts, Az.Monitor, Az.ApplicationInsights, Az.OperationalInsights, Az.Resources, Az.Websites -Scope CurrentUser

.EXAMPLE
    Connect-AzAccount
    ./docs/azure-alerts.ps1 -Phase Check -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> -FunctionAppName <func>

.EXAMPLE
    ./docs/azure-alerts.ps1 -Phase BeforeDeploy -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> `
        -FunctionAppName <func> -WebRoleName <web 角色> -FunctionRoleName <排程角色> -AlertEmail <你的 Email> -MonthlyBudget 30

.EXAMPLE
    ./docs/azure-alerts.ps1 -Phase Resources -ResourceGroupName <rg> -AppInsightsName <ai> -WebAppName <web> `
        -FunctionAppName <func> -SqlServerName <sql> -SqlDatabaseName <db> -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    # 執行階段
    [Parameter(Mandatory)]
    [ValidateSet('Check', 'BeforeDeploy', 'AfterDeploy', 'Resources')]
    [string] $Phase,

    # App Insights、網站、Function App 所在的資源群組
    [Parameter(Mandatory)]
    [string] $ResourceGroupName,

    # 網站使用的 Application Insights 資源名稱
    [Parameter(Mandatory)]
    [string] $AppInsightsName,

    # 網站的 App Service 名稱
    [Parameter(Mandatory)]
    [string] $WebAppName,

    # InvolverRoutineWork 的 Function App 名稱
    [Parameter(Mandatory)]
    [string] $FunctionAppName,

    # 網站在 App Insights 的 cloud_RoleName（-Phase Check 會列出）
    [string] $WebRoleName,

    # Function App 在 App Insights 的 cloud_RoleName（-Phase Check 會列出）
    [string] $FunctionRoleName,

    # 收通知的 Email（Action Group 的 Email 與 Azure 手機 App 推播都用這個帳號）
    [string] $AlertEmail,

    # 資料庫所在的 SQL Server 名稱（-Phase Resources 使用）
    [string] $SqlServerName,

    # 資料庫名稱（-Phase Resources 使用）
    [string] $SqlDatabaseName,

    # 每月預算（訂閱的計費幣別）；0 表示不建立預算
    [decimal] $MonthlyBudget = 0,

    # Log Analytics workspace 的每日資料量上限（GB）
    [double] $DailyCapGb = 0.5,

    # Availability test 檢查的網址
    [string] $SiteUrl = 'https://involver.tw/',

    # Action Group 名稱
    [string] $ActionGroupName = 'involver-alerts'
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# 共用
# ---------------------------------------------------------------------------

$context = Get-AzContext
if (-not $context) {
    throw '請先執行 Connect-AzAccount。'
}
# 先看清楚是哪個訂閱，避免建到別的訂閱（要切換：Set-AzContext -Subscription <名稱或 ID>）
Write-Host "目前的訂閱：$($context.Subscription.Name)（$($context.Subscription.Id)）"

$appInsights = Get-AzApplicationInsights -ResourceGroupName $ResourceGroupName -Name $AppInsightsName
$appInsightsId = $appInsights.Id
$location = $appInsights.Location

<#
.SYNOPSIS
    確認必要的參數有值
#>
function Assert-Parameter {
    param([string] $Name, [string] $Value)
    if ([string]::IsNullOrWhiteSpace($Value)) {
        throw "-$Name 必須指定（先執行 -Phase Check 確認）。"
    }
}

<#
.SYNOPSIS
    取得 App Insights 連結的 Log Analytics workspace（workspace-based App Insights）
#>
function Get-InvolverWorkspace {
    if ([string]::IsNullOrWhiteSpace($appInsights.WorkspaceResourceId)) {
        Write-Warning 'App Insights 不是 workspace-based：角色名稱請在 Portal 的 Logs 查詢，每日上限與保留天數請在 App Insights → Usage and estimated costs 設定。'
        return $null
    }

    # /subscriptions/{訂閱}/resourceGroups/{資源群組}/providers/Microsoft.OperationalInsights/workspaces/{名稱}
    $parts = $appInsights.WorkspaceResourceId -split '/'
    if ($parts[2] -ne $context.Subscription.Id) {
        Write-Warning "Log Analytics workspace 在另一個訂閱（$($parts[2])），請切換到那個訂閱後在 Portal 確認與設定。"
        return $null
    }

    return Get-AzOperationalInsightsWorkspace -ResourceGroupName $parts[4] -Name $parts[8]
}

<#
.SYNOPSIS
    建立或更新一條 Log search alert（docs/azure-alerts.md 的表格）
#>
function Set-InvolverLogAlert {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $Query,
        [Parameter(Mandatory)] [int] $Severity,
        [Parameter(Mandatory)] [TimeSpan] $Frequency,
        [Parameter(Mandatory)] [TimeSpan] $Window,
        [Parameter(Mandatory)] [ValidateSet('GreaterThan', 'GreaterThanOrEqual', 'LessThan', 'LessThanOrEqual')] [string] $Operator,
        [Parameter(Mandatory)] [double] $Threshold,
        [string] $TimeAggregation = 'Count',
        [string] $MetricMeasureColumn,
        [TimeSpan] $Mute = [TimeSpan]::Zero,
        # 查詢範圍比期間長時使用（最多 2 天），例如心跳警示在 KQL 自己用 ago() 過濾
        [TimeSpan] $QueryTimeRange = [TimeSpan]::Zero,
        [string] $Description
    )

    # -WhatIf 時不會建立 Action Group，只列出會做的事
    if (-not $script:actionGroupId -and -not $WhatIfPreference) {
        throw '沒有 Action Group，警示建立後不會通知任何人。'
    }

    $conditionArgs = @{
        Query                                 = $Query
        TimeAggregation                       = $TimeAggregation
        Operator                              = $Operator
        Threshold                             = $Threshold
        FailingPeriodNumberOfEvaluationPeriod = 1
        FailingPeriodMinFailingPeriodsToAlert = 1
    }
    if ($MetricMeasureColumn) {
        $conditionArgs.MetricMeasureColumn = $MetricMeasureColumn
    }
    $condition = New-AzScheduledQueryRuleConditionObject @conditionArgs

    $ruleArgs = @{
        Name                  = $Name
        ResourceGroupName     = $ResourceGroupName
        Location              = $location
        DisplayName           = $Name
        Description           = $Description
        Scope                 = $appInsightsId
        Severity              = $Severity
        EvaluationFrequency   = $Frequency
        WindowSize            = $Window
        CriterionAllOf        = $condition
        ActionGroupResourceId = $script:actionGroupId
        Enabled               = $true
    }
    # 「抑制」與「自動解除」不能同時開啟；評估頻率超過 12 小時的規則也不能自動解除
    if ($Mute -gt [TimeSpan]::Zero -or $Frequency -gt [TimeSpan]::FromHours(12)) {
        if ($Mute -gt [TimeSpan]::Zero) {
            $ruleArgs.MuteActionsDuration = $Mute
        }
        $ruleArgs.AutoMitigate = $false
    }
    else {
        $ruleArgs.AutoMitigate = $true
    }
    if ($QueryTimeRange -gt [TimeSpan]::Zero) {
        $ruleArgs.OverrideQueryTimeRange = $QueryTimeRange
    }

    if ($PSCmdlet.ShouldProcess($Name, '建立或更新 Log search alert')) {
        # 這個 cmdlet 的錯誤是非終止錯誤，不加 -ErrorAction Stop 會繼續印出「已建立」
        New-AzScheduledQueryRule @ruleArgs -ErrorAction Stop | Out-Null
        Write-Host "  已建立：$Name"
    }
}

<#
.SYNOPSIS
    建立或更新一條資源用量的 metric 警示：指標（百分比）超過門檻時通知
#>
function Set-InvolverUsageAlert {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $ResourceId,
        [Parameter(Mandatory)] [string] $MetricNamespace,
        [Parameter(Mandatory)] [string] $MetricName,
        [Parameter(Mandatory)] [ValidateSet('Average', 'Maximum')] [string] $TimeAggregation,
        [Parameter(Mandatory)] [double] $Threshold,
        [Parameter(Mandatory)] [int] $Severity,
        [Parameter(Mandatory)] [TimeSpan] $Frequency,
        [Parameter(Mandatory)] [TimeSpan] $Window,
        [Parameter(Mandatory)] [string] $Description
    )

    $criteria = New-AzMetricAlertRuleV2Criteria -MetricNamespace $MetricNamespace -MetricName $MetricName `
        -TimeAggregation $TimeAggregation -Operator GreaterThan -Threshold $Threshold

    if ($PSCmdlet.ShouldProcess($Name, '建立或更新 metric 警示')) {
        Add-AzMetricAlertRuleV2 -Name $Name -ResourceGroupName $ResourceGroupName -TargetResourceId $ResourceId `
            -Condition $criteria -WindowSize $Window -Frequency $Frequency -Severity $Severity `
            -ActionGroupId $script:actionGroupId -Description $Description -ErrorAction Stop | Out-Null
        Write-Host "  已建立：$Name"
    }
}

<#
.SYNOPSIS
    取得 Action Group 的 Resource ID（BeforeDeploy 建立，AfterDeploy 沿用）
#>
function Get-InvolverActionGroupId {
    $group = Get-AzActionGroup -ResourceGroupName $ResourceGroupName -Name $ActionGroupName -ErrorAction SilentlyContinue
    if (-not $group) {
        throw "找不到 Action Group $ActionGroupName，請先執行 -Phase BeforeDeploy。"
    }
    return $group.Id
}

# ---------------------------------------------------------------------------
# Check：只讀取
# ---------------------------------------------------------------------------

if ($Phase -eq 'Check') {
    Write-Host '== App Insights 的角色名稱（近 1 天）=='
    $workspace = Get-InvolverWorkspace
    if ($workspace) {
        $roles = Invoke-AzOperationalInsightsQuery -WorkspaceId $workspace.CustomerId -Timespan (New-TimeSpan -Days 1) -Query @'
union AppRequests, AppTraces, AppExceptions
| summarize Count = count() by AppRoleName, Type
| order by AppRoleName asc
'@
        $roles.Results | Format-Table -AutoSize

        Write-Host "== 保留天數：$($workspace.RetentionInDays) 天；每日上限：$($workspace.WorkspaceCapping.DailyQuotaGb) GB（-1 表示沒有上限）"

        Write-Host '== 每日計費資料量（近 30 天，用來決定 -DailyCapGb）=='
        $usage = Invoke-AzOperationalInsightsQuery -WorkspaceId $workspace.CustomerId -Timespan (New-TimeSpan -Days 30) -Query @'
Usage
| where IsBillable == true
| summarize GB = sum(Quantity) / 1024 by Day = bin(TimeGenerated, 1d)
| summarize AvgGB = round(avg(GB), 3), MaxGB = round(max(GB), 3), Days = count()
'@
        $usage.Results | Format-Table -AutoSize

        Write-Host '== Function App 的執行紀錄（近 2 天）=='
        $runs = Invoke-AzOperationalInsightsQuery -WorkspaceId $workspace.CustomerId -Timespan (New-TimeSpan -Days 2) -Query @'
AppRequests
| where Name startswith "Involver"
| summarize Count = count(), Failed = countif(Success == false), Last = max(TimeGenerated) by Name, AppRoleName
'@
        $runs.Results | Format-Table -AutoSize
        # Results 是列舉物件，沒有資料時本身也不是 $null，要用筆數判斷
        if (@($runs.Results).Count -eq 0) {
            Write-Warning '查不到排程的執行紀錄：排程的失敗與心跳警示不會動作，請先確認 Function App 有送資料到 App Insights。'
        }
    }

    Write-Host '== Function App 送資料到哪個 App Insights =='
    # Function App 也是 App Service，用 Get-AzWebApp 讀設定（Az.Functions 在 Windows PowerShell 會跳出 Invoke-WebRequest 的安全性提示）
    $functionApp = Get-AzWebApp -ResourceGroupName $ResourceGroupName -Name $FunctionAppName
    $functionSettings = @{}
    foreach ($setting in $functionApp.SiteConfig.AppSettings) {
        $functionSettings[$setting.Name] = $setting.Value
    }
    # 只比對 InstrumentationKey，不把連線字串印出來
    $functionKey = [regex]::Match([string]$functionSettings['APPLICATIONINSIGHTS_CONNECTION_STRING'], 'InstrumentationKey=([^;]+)').Groups[1].Value
    if (-not $functionKey) {
        $functionKey = [string]$functionSettings['APPINSIGHTS_INSTRUMENTATIONKEY']
    }

    if (-not $functionKey) {
        Write-Warning '  Function App 沒有設定 APPLICATIONINSIGHTS_CONNECTION_STRING，排程的 Log 不會送進 App Insights。'
    }
    elseif ($functionKey -eq $appInsights.InstrumentationKey) {
        Write-Host "  和網站相同：$AppInsightsName"
    }
    else {
        $target = Get-AzApplicationInsights | Where-Object { $_.InstrumentationKey -eq $functionKey } | Select-Object -First 1
        if ($target) {
            Write-Warning "  Function App 送到另一個 App Insights：$($target.Name)（資源群組 $($target.ResourceGroupName)）。排程的警示（#5～#9）要建在那個資源上。"
        }
        else {
            Write-Warning '  Function App 的 InstrumentationKey 不屬於這個訂閱裡的任何 App Insights。'
        }
    }

    Write-Host '== 網站的 Log 等級覆寫（不應該有 Debug 或 Trace）=='
    $webApp = Get-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName
    $webApp.SiteConfig.AppSettings |
        Where-Object { $_.Name -like 'Logging__*' -or $_.Name -like 'Monitoring__*' } |
        Format-Table Name, Value -AutoSize

    Write-Host '== 訂閱上個月的實際費用（用來決定 -MonthlyBudget）=='
    # Cost Management 的查詢 API（POST，但只讀取）。timeframe 的 TheLastMonth 目前不支援，改用自訂的上個月範圍
    $thisMonth = (Get-Date -Day 1).Date
    $costBody = @{
        type       = 'ActualCost'
        timeframe  = 'Custom'
        timePeriod = @{
            from = $thisMonth.AddMonths(-1).ToString("yyyy-MM-dd'T'00:00:00'Z'")
            to   = $thisMonth.AddDays(-1).ToString("yyyy-MM-dd'T'23:59:59'Z'")
        }
        dataset    = @{
            granularity = 'None'
            aggregation = @{ totalCost = @{ name = 'Cost'; function = 'Sum' } }
        }
    } | ConvertTo-Json -Depth 5
    $cost = Invoke-AzRestMethod -Method POST -Payload $costBody `
        -Path "/subscriptions/$($context.Subscription.Id)/providers/Microsoft.CostManagement/query?api-version=2023-03-01"
    if ($cost.StatusCode -eq 200) {
        $costResult = $cost.Content | ConvertFrom-Json
        $row = @($costResult.properties.rows)[0]
        if ($row) {
            # 欄位順序：Cost、Currency
            Write-Host ("  上個月：{0:N2} {1}" -f $row[0], $row[1])
        }
        else {
            Write-Host '  上個月沒有費用資料'
        }
    }
    else {
        Write-Warning "  查不到費用（HTTP $($cost.StatusCode)），請到 Cost Management → Cost analysis 查看。"
    }

    Write-Host "App Insights Resource ID（AfterDeploy 會設定到網站）：$appInsightsId"
    return
}

# ---------------------------------------------------------------------------
# Resources：資料庫與 App Service 方案的用量警示
# ---------------------------------------------------------------------------

if ($Phase -eq 'Resources') {
    if (-not $SqlServerName -or -not $SqlDatabaseName) {
        throw '-Phase Resources 必須指定 -SqlServerName 與 -SqlDatabaseName。'
    }

    $script:actionGroupId = Get-InvolverActionGroupId
    # 找不到時 Get-AzResource 不一定會報錯，所以自己檢查
    $databaseId = (Get-AzResource -ResourceGroupName $ResourceGroupName -ResourceType 'Microsoft.Sql/servers/databases' `
            -Name "$SqlServerName/$SqlDatabaseName" -ErrorAction SilentlyContinue).ResourceId
    if (-not $databaseId) {
        throw "找不到資料庫 $SqlServerName/$SqlDatabaseName。"
    }
    $webPlanId = (Get-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName -ErrorAction Stop).ServerFarmId

    Write-Host '== 資料庫與 App Service 方案的用量警示 =='
    $databaseMetric = @{ ResourceId = $databaseId; MetricNamespace = 'Microsoft.Sql/servers/databases' }

    Set-InvolverUsageAlert @databaseMetric -Name 'involver-db-storage' -Severity 2 -Description '#14 資料庫容量超過上限的 60%' `
        -MetricName 'storage_percent' -TimeAggregation Maximum -Threshold 60 `
        -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Hours 1)

    # 警示觸發後要等解除才會再通知，所以快滿時另外用一條提醒
    Set-InvolverUsageAlert @databaseMetric -Name 'involver-db-storage-critical' -Severity 1 -Description '#15 資料庫容量超過上限的 85%，滿了就不能寫入' `
        -MetricName 'storage_percent' -TimeAggregation Maximum -Threshold 85 `
        -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Hours 1)

    Set-InvolverUsageAlert @databaseMetric -Name 'involver-db-dtu' -Severity 2 -Description '#16 資料庫 DTU 的 15 分鐘平均超過 80%' `
        -MetricName 'dtu_consumption_percent' -TimeAggregation Average -Threshold 80 `
        -Frequency (New-TimeSpan -Minutes 5) -Window (New-TimeSpan -Minutes 15)

    # 平時就在 77% 左右，偶爾短暫到 100%，所以看 15 分鐘平均
    Set-InvolverUsageAlert -Name 'involver-plan-memory' -Severity 2 -Description '#17 App Service 方案記憶體的 15 分鐘平均超過 90%' `
        -ResourceId $webPlanId -MetricNamespace 'Microsoft.Web/serverfarms' -MetricName 'MemoryPercentage' `
        -TimeAggregation Average -Threshold 90 `
        -Frequency (New-TimeSpan -Minutes 5) -Window (New-TimeSpan -Minutes 15)
    return
}

# ---------------------------------------------------------------------------
# BeforeDeploy
# ---------------------------------------------------------------------------

Assert-Parameter -Name 'WebRoleName' -Value $WebRoleName
Assert-Parameter -Name 'FunctionRoleName' -Value $FunctionRoleName

if ($Phase -eq 'BeforeDeploy') {
    Assert-Parameter -Name 'AlertEmail' -Value $AlertEmail

    Write-Host '== 1. Action Group =='
    $emailReceiver = New-AzActionGroupEmailReceiverObject -Name 'email' -EmailAddress $AlertEmail -UseCommonAlertSchema $true
    $pushReceiver = New-AzActionGroupAzureAppPushReceiverObject -Name 'push' -EmailAddress $AlertEmail
    if ($PSCmdlet.ShouldProcess($ActionGroupName, '建立或更新 Action Group')) {
        $group = New-AzActionGroup -Name $ActionGroupName -ResourceGroupName $ResourceGroupName -Location 'Global' `
            -GroupShortName 'involver' -Enabled -EmailReceiver $emailReceiver -AzureAppPushReceiver $pushReceiver
        $script:actionGroupId = $group.Id
        Write-Host "  已建立：$ActionGroupName（Azure 手機 App 要用同一個帳號登入才收得到推播）"
    }
    elseif (-not $WhatIfPreference) {
        # 確認提示回答「否」時沿用既有的 Action Group；沒有的話 Get-InvolverActionGroupId 會停止
        $script:actionGroupId = Get-InvolverActionGroupId
    }

    Write-Host '== 2. Availability test（#1 網站掛掉）=='
    $webTestName = 'involver-home'
    $geoLocations = @(
        'apac-hk-hkn-azr',   # East Asia
        'apac-sg-sin-azr',   # Southeast Asia
        'apac-jp-kaw-edge'   # Japan East
    ) | ForEach-Object { New-AzApplicationInsightsWebTestGeolocationObject -Location $_ }

    if ($PSCmdlet.ShouldProcess($webTestName, '建立或更新 Availability test 與警示')) {
        $webTest = New-AzApplicationInsightsWebTest -ResourceGroupName $ResourceGroupName -Name $webTestName -Location $location `
            -Tag @{ "hidden-link:$appInsightsId" = 'Resource' } `
            -TestName $webTestName -Kind 'standard' -RequestUrl $SiteUrl -RequestHttpVerb 'GET' `
            -RuleExpectedHttpStatusCode 200 -RuleSslCheck -RuleSslCertRemainingLifetimeCheck 7 `
            -Frequency 900 -Timeout 30 -Enabled -RetryEnabled -GeoLocation $geoLocations

        $criteria = New-AzMetricAlertRuleV2Criteria -WebTest -WebTestId $webTest.Id -ApplicationInsightsId $appInsightsId -FailedLocationCount 2
        Add-AzMetricAlertRuleV2 -Name 'involver-availability' -ResourceGroupName $ResourceGroupName `
            -TargetResourceScope $webTest.Id, $appInsightsId -Condition $criteria `
            -WindowSize (New-TimeSpan -Minutes 15) -Frequency (New-TimeSpan -Minutes 1) -Severity 1 `
            -ActionGroupId $script:actionGroupId -Description '#1 網站掛掉：2 個以上地點檢查首頁失敗' | Out-Null
        Write-Host '  已建立：involver-home（Availability test）與 involver-availability（警示）'
    }

    Write-Host '== 3. Log search alerts（不依賴新程式碼）=='
    Set-InvolverLogAlert -Name 'involver-5xx' -Severity 1 -Description '#2 15 分鐘內 5 次以上 5xx' `
        -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThanOrEqual -Threshold 5 -Query @"
requests
| where cloud_RoleName == "$WebRoleName"
| where toint(resultCode) >= 500
"@

    Set-InvolverLogAlert -Name 'involver-sql-failure' -Severity 1 -Description '#4 資料庫連線失敗或逾時（不含讀者離開、請求 499 時被取消的查詢）' `
        -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThanOrEqual -Threshold 3 `
        -Mute (New-TimeSpan -Minutes 30) -Query @"
dependencies
| where cloud_RoleName == "$WebRoleName"
| where type == "SQL"
| where success == false
| join kind=leftanti (
    requests
    | where cloud_RoleName == "$WebRoleName"
    | where resultCode == "499"
    | project operation_Id
) on operation_Id
"@

    Set-InvolverLogAlert -Name 'involver-routine-failure' -Severity 2 -Description '#5 每日、每週、每月排程失敗' `
        -Frequency (New-TimeSpan -Hours 1) -Window (New-TimeSpan -Hours 1) -Operator GreaterThan -Threshold 0 -Query @"
requests
| where cloud_RoleName == "$FunctionRoleName"
| where name in ("InvolverDailyWork", "InvolverWeeklyWork", "InvolverMonthlyWork")
| where success == false
"@

    Set-InvolverLogAlert -Name 'involver-recommendation-failure' -Severity 2 -Description '#6 推薦排程失敗（每小時執行，抑制 6 小時）' `
        -Frequency (New-TimeSpan -Hours 1) -Window (New-TimeSpan -Hours 1) -Operator GreaterThan -Threshold 0 `
        -Mute (New-TimeSpan -Hours 6) -Query @"
requests
| where cloud_RoleName == "$FunctionRoleName"
| where name == "InvolverRecommendationWork"
| where success == false
"@

    # 期間只能選固定的值（沒有 26 小時），所以查詢範圍放寬到 2 天，再用 ago(26h) 過濾
    Set-InvolverLogAlert -Name 'involver-daily-heartbeat' -Severity 2 -Description '#7 26 小時內每日排程沒有成功執行' `
        -Frequency (New-TimeSpan -Hours 1) -Window (New-TimeSpan -Hours 1) -QueryTimeRange (New-TimeSpan -Days 2) `
        -Operator LessThan -Threshold 1 -Mute (New-TimeSpan -Hours 24) -Query @"
requests
| where timestamp > ago(26h)
| where cloud_RoleName == "$FunctionRoleName"
| where name == "InvolverDailyWork"
| where success == true
"@

    Set-InvolverLogAlert -Name 'involver-recommendation-heartbeat' -Severity 2 -Description '#8 3 小時內推薦排程沒有成功執行' `
        -Frequency (New-TimeSpan -Hours 1) -Window (New-TimeSpan -Hours 3) -Operator LessThan -Threshold 1 `
        -Mute (New-TimeSpan -Hours 6) -Query @"
requests
| where cloud_RoleName == "$FunctionRoleName"
| where name == "InvolverRecommendationWork"
| where success == true
"@

    Set-InvolverLogAlert -Name 'involver-slow-response' -Severity 3 -Description '#10 P95 回應時間超過 3 秒' `
        -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThan -Threshold 3000 `
        -TimeAggregation 'Maximum' -MetricMeasureColumn 'P95' -Mute (New-TimeSpan -Hours 1) -Query @"
requests
| where cloud_RoleName == "$WebRoleName"
| summarize P95 = percentile(duration, 95)
"@

    Write-Host '== 4. 費用 =='
    $workspace = Get-InvolverWorkspace
    if ($workspace -and $PSCmdlet.ShouldProcess($workspace.Name, "設定每日上限 $DailyCapGb GB")) {
        # Set-AzOperationalInsightsWorkspace 的 -DailyQuotaGb 是整數，0.5 會變成 0 而被拒絕，所以改用 REST API
        $capBody = @{ properties = @{ workspaceCapping = @{ dailyQuotaGb = $DailyCapGb } } } |
            ConvertTo-Json -Depth 4
        $capResponse = Invoke-AzRestMethod -Method PATCH -Payload $capBody `
            -Path "$($workspace.ResourceId)?api-version=2022-10-01"
        if ($capResponse.StatusCode -ge 300) {
            throw "設定每日上限失敗（HTTP $($capResponse.StatusCode)）：$($capResponse.Content)"
        }
        Write-Host "  已設定 $($workspace.Name) 每日上限 $DailyCapGb GB（這個 workspace 的所有資料共用這個上限）"
    }

    if ($MonthlyBudget -gt 0) {
        # New-AzConsumptionBudget 只支援 EA 合約，改用 REST API
        $subscriptionId = $context.Subscription.Id
        $budgetPath = "/subscriptions/$subscriptionId/providers/Microsoft.Consumption/budgets/involver-monthly?api-version=2023-05-01"

        # 已經有預算時沿用原本的開始日期：重跑時改成新的月份可能被拒絕
        $existing = Invoke-AzRestMethod -Method GET -Path $budgetPath
        if ($existing.StatusCode -eq 200) {
            $startDate = ($existing.Content | ConvertFrom-Json).properties.timePeriod.startDate
        }
        else {
            $startDate = (Get-Date -Day 1).Date.ToString("yyyy-MM-dd'T'00:00:00'Z'")
        }
        $notification = {
            param([int] $Threshold)
            @{
                enabled       = $true
                operator      = 'GreaterThanOrEqualTo'
                threshold     = $Threshold
                thresholdType = 'Actual'
                contactEmails = @($AlertEmail)
                contactGroups = @($script:actionGroupId)
                locale        = 'zh-tw'
            }
        }
        $body = @{
            properties = @{
                category      = 'Cost'
                amount        = $MonthlyBudget
                timeGrain     = 'Monthly'
                timePeriod    = @{ startDate = $startDate }
                notifications = @{
                    actual80  = & $notification 80
                    actual100 = & $notification 100
                }
            }
        } | ConvertTo-Json -Depth 6

        if ($PSCmdlet.ShouldProcess('involver-monthly', "建立或更新每月預算 $MonthlyBudget")) {
            $response = Invoke-AzRestMethod -Method PUT -Payload $body -Path $budgetPath
            if ($response.StatusCode -ge 300) {
                throw "建立預算失敗（HTTP $($response.StatusCode)）：$($response.Content)"
            }
            Write-Host "  已建立每月預算 involver-monthly：$MonthlyBudget，80% 與 100% 時通知"
        }
    }

    Write-Host '完成。部署 PR 後再執行 -Phase AfterDeploy。'
    return
}

# ---------------------------------------------------------------------------
# AfterDeploy
# ---------------------------------------------------------------------------

$script:actionGroupId = Get-InvolverActionGroupId

Write-Host '== 1. 網站設定 Monitoring__AppInsightsResourceId =='
# Set-AzWebApp -AppSettings 會整批取代，所以先讀出現有的設定再加上這一筆
$webApp = Get-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName
$settings = @{}
foreach ($setting in $webApp.SiteConfig.AppSettings) {
    $settings[$setting.Name] = $setting.Value
}
if ($settings['Monitoring__AppInsightsResourceId'] -ne $appInsightsId) {
    $settings['Monitoring__AppInsightsResourceId'] = $appInsightsId
    if ($PSCmdlet.ShouldProcess($WebAppName, '新增應用程式設定 Monitoring__AppInsightsResourceId（網站會重新啟動）')) {
        Set-AzWebApp -ResourceGroupName $ResourceGroupName -Name $WebAppName -AppSettings $settings | Out-Null
        Write-Host '  已設定（網站會重新啟動）'
    }
}
else {
    Write-Host '  已經設定過'
}

Write-Host '== 2. 確認新的 EventId 有送進 App Insights =='
$workspace = Get-InvolverWorkspace
if ($workspace) {
    $eventIds = Invoke-AzOperationalInsightsQuery -WorkspaceId $workspace.CustomerId -Timespan (New-TimeSpan -Days 1) -Query @'
union AppTraces, AppExceptions
| where isnotempty(Properties.EventId)
| summarize Count = count() by EventId = tostring(Properties.EventId), Type
| order by EventId asc
'@
    $eventIds.Results | Format-Table -AutoSize
    if (@($eventIds.Results).Count -eq 0) {
        Write-Warning '還查不到帶 EventId 的紀錄（部署後要等有事件發生）。下面的警示照樣建立，但請之後再確認一次。'
    }
}

Write-Host '== 3. Log search alerts（依賴新的 EventId）=='
Set-InvolverLogAlert -Name 'involver-email-failure' -Severity 1 -Description '#3 寄信失敗（EventId 1001）' `
    -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThan -Threshold 0 `
    -Mute (New-TimeSpan -Hours 1) -Query @"
union traces, exceptions
| where cloud_RoleName == "$WebRoleName"
| where tostring(customDimensions.EventId) == "1001"
"@

Set-InvolverLogAlert -Name 'involver-unconfirmed-ratio' -Severity 2 -Description '#9 註冊後未驗證比例偏高（每日排程寫的 Warning）' `
    -Frequency (New-TimeSpan -Days 1) -Window (New-TimeSpan -Days 1) -Operator GreaterThan -Threshold 0 -Query @"
traces
| where cloud_RoleName == "$FunctionRoleName"
| where message has "have not confirmed their email"
"@

Set-InvolverLogAlert -Name 'involver-login-failure-spike' -Severity 3 -Description '#11 15 分鐘內登入失敗 30 次以上' `
    -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThanOrEqual -Threshold 30 `
    -Mute (New-TimeSpan -Hours 1) -Query @"
traces
| where cloud_RoleName == "$WebRoleName"
| where tostring(customDimensions.EventId) in ("1230", "1231")
"@

Set-InvolverLogAlert -Name 'involver-security-spike' -Severity 3 -Description '#12 15 分鐘內安全性事件 50 次以上（機器人）' `
    -Frequency (New-TimeSpan -Minutes 15) -Window (New-TimeSpan -Minutes 15) -Operator GreaterThanOrEqual -Threshold 50 `
    -Mute (New-TimeSpan -Hours 1) -Query @"
union traces, exceptions
| where cloud_RoleName == "$WebRoleName"
| where toint(customDimensions.EventId) between (1201 .. 1220)
"@

Write-Host '完成。實際觸發一條警示確認收得到通知（例如把 involver-5xx 的門檻暫時改成 1）。'
