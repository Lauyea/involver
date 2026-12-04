<#
.SYNOPSIS
    比對 Azure 正式環境與 infra/main.bicep 的差異（what-if），不修改任何東西。

.DESCRIPTION
    用 ARM 的 what-if 列出「如果現在部署 main.bicep，Azure 會改什麼」。
    沒有差異表示 Azure 現況與 repo 的宣告一致；有差異時代表有人在 Portal 改過設定，
    或 Bicep 還沒跟上，要決定改 Bicep 還是改回 Azure。

    參數檔不放個人資料與帳號 ID，這支腳本會先從 Azure 查出下列值，用環境變數帶給 main.bicepparam：
      INVOLVER_ALERT_EMAIL          Action Group involver-alerts 目前的收件 Email
      INVOLVER_DEPLOY_PRINCIPAL_ID  GitHub Actions 部署用服務主體的 object ID
      INVOLVER_LOG_WORKSPACE_ID     Application Insights 連結的 Log Analytics workspace
      INVOLVER_APPINSIGHTS_KEY      Application Insights 的 instrumentation key（Function App 的連結標籤）
      INVOLVER_WEB_PRINCIPAL_ID     網站系統指派受控識別的 principal ID

    需要：
      Install-Module Az.Accounts, Az.Resources -Scope CurrentUser
      winget install -e --id Microsoft.Bicep

.EXAMPLE
    Connect-AzAccount
    ./infra/whatif.ps1

.EXAMPLE
    ./infra/whatif.ps1 -ShowNoise
#>
[CmdletBinding()]
param(
    # 資源群組名稱
    [string] $ResourceGroupName = 'Involver',

    # 部署用服務主體的顯示名稱
    [string] $DeployPrincipalName = 'github-involver-deploy',

    # 同時列出 what-if 判斷為「忽略」或「沒有變更」的資源
    [switch] $ShowNoise
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command bicep -ErrorAction SilentlyContinue)) {
    throw '找不到 Bicep CLI。請執行 winget install -e --id Microsoft.Bicep，再開一個新的終端機。'
}
if (-not (Get-AzContext)) {
    throw '尚未登入 Azure，請先執行 Connect-AzAccount。'
}

$whatIfParams = @{
    ResourceGroupName     = $ResourceGroupName
    TemplateFile          = Join-Path $PSScriptRoot 'main.bicep'
    TemplateParameterFile = Join-Path $PSScriptRoot 'main.bicepparam'
    ResultFormat          = 'FullResourcePayloads'
}
if (-not $ShowNoise) {
    $whatIfParams.ExcludeChangeType = @('Ignore', 'NoChange')
}

try {
    Write-Host '== 從 Azure 查詢不放進 repo 的參數'
    $actionGroup = Get-AzResource -ResourceGroupName $ResourceGroupName -ResourceType 'Microsoft.Insights/actionGroups' -Name 'involver-alerts' -ExpandProperties
    $env:INVOLVER_ALERT_EMAIL = $actionGroup.Properties.emailReceivers[0].emailAddress

    $deployPrincipal = @(Get-AzADServicePrincipal -DisplayName $DeployPrincipalName)
    if ($deployPrincipal.Count -ne 1) {
        throw "名稱為 $DeployPrincipalName 的服務主體有 $($deployPrincipal.Count) 個，應該剛好 1 個。"
    }
    $env:INVOLVER_DEPLOY_PRINCIPAL_ID = $deployPrincipal[0].Id

    $appInsights = Get-AzResource -ResourceGroupName $ResourceGroupName -ResourceType 'microsoft.insights/components' -Name 'involver-docker' -ExpandProperties
    $env:INVOLVER_LOG_WORKSPACE_ID = $appInsights.Properties.WorkspaceResourceId
    $env:INVOLVER_APPINSIGHTS_KEY = $appInsights.Properties.InstrumentationKey

    # 受控識別的 principal ID：Bicep 裡用 reference() 讀的話，what-if 解析不了，每筆角色指派都會被列成變更
    $webApp = Get-AzResource -ResourceGroupName $ResourceGroupName -ResourceType 'Microsoft.Web/sites' -Name 'involver-docker'
    $env:INVOLVER_WEB_PRINCIPAL_ID = $webApp.Identity.PrincipalId

    Write-Host '== 執行 what-if（只讀取，不會部署）'
    $result = Get-AzResourceGroupDeploymentWhatIfResult @whatIfParams
}
finally {
    Remove-Item Env:INVOLVER_ALERT_EMAIL, Env:INVOLVER_DEPLOY_PRINCIPAL_ID, Env:INVOLVER_LOG_WORKSPACE_ID, `
        Env:INVOLVER_APPINSIGHTS_KEY, Env:INVOLVER_WEB_PRINCIPAL_ID -ErrorAction SilentlyContinue
}

# what-if 已知的雜訊（不是真的差異），比對時略過這些屬性：
#   Microsoft.Web/sites 的 siteConfig：what-if 會替沒寫的 siteConfig 補預設值，實際設定由 sites/config 管理
#   Microsoft.Web/serverfarms 的 freeOfferExpirationTime：唯讀的試用到期時間
$noisePaths = @{
    'Microsoft.Web/sites'       = @('properties.siteConfig.*')
    'Microsoft.Web/serverfarms' = @('properties.freeOfferExpirationTime')
}

function Test-NoiseOnly {
    param($Change)
    if ($Change.ChangeType -ne 'Modify') { return $false }
    $type = ($Change.FullyQualifiedResourceId -split '/providers/')[-1] -replace '/[^/]+$', ''
    $patterns = $noisePaths[$type]
    if (-not $patterns) { return $false }
    foreach ($delta in $Change.Delta) {
        if ($delta.PropertyChangeType -eq 'NoEffect') { continue }
        if (-not ($patterns | Where-Object { $delta.Path -like $_ })) { return $false }
    }
    return $true
}

$changes = @($result.Changes | Where-Object { $_.ChangeType -notin 'Ignore', 'NoChange' -and -not (Test-NoiseOnly $_) })
$noise = @($result.Changes | Where-Object { Test-NoiseOnly $_ })
if ($noise.Count -gt 0) {
    Write-Host "== 略過 $($noise.Count) 個只有已知雜訊的資源：$(($noise | ForEach-Object { $_.FullyQualifiedResourceId -replace '^.*/', '' }) -join '、')"
}
# what-if 的屬性值是 JToken，直接轉成一行 JSON 字串
function Format-WhatIfValue {
    param($Value)
    if ($null -eq $Value) { return '(無)' }
    return ($Value.ToString() -replace '\s+', ' ')
}

# 只列出過濾後的差異；what-if 原始輸出的「Resource changes」會把已知雜訊也算進去
foreach ($change in $changes) {
    Write-Host ""
    Write-Host "$($change.ChangeType)  $($change.FullyQualifiedResourceId -replace '^/subscriptions/[^/]+/resourceGroups/[^/]+/providers/', '')"
    foreach ($delta in $change.Delta | Where-Object { $_.PropertyChangeType -ne 'NoEffect' }) {
        Write-Host "    $($delta.PropertyChangeType)  $($delta.Path): $(Format-WhatIfValue $delta.Before) => $(Format-WhatIfValue $delta.After)"
    }
}
Write-Host ""

if ($ShowNoise) {
    $unchanged = @($result.Changes | Where-Object { $_.ChangeType -in 'Ignore', 'NoChange' })
    Write-Host "== 沒有變更或被 what-if 忽略的資源（$($unchanged.Count) 個）"
    foreach ($change in $unchanged) {
        Write-Host "$($change.ChangeType)  $($change.FullyQualifiedResourceId -replace '^/subscriptions/[^/]+/resourceGroups/[^/]+/providers/', '')"
    }
    Write-Host ""
}

if ($changes.Count -eq 0) {
    Write-Host '== Azure 現況與 infra/main.bicep 一致' -ForegroundColor Green
    exit 0
}

Write-Host "== 有 $($changes.Count) 個資源與 Bicep 不一致，請決定要改 Bicep 還是改回 Azure" -ForegroundColor Yellow
exit 1
